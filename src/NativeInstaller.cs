using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml;

internal static class NativeInstaller
{
    private const string SupportedVersion = "13.1.2.812";
    private const string HookFileName = "ChineseHook.dll";
    private const string HookSimpleName = "ChineseHook";
    private const string BackupFolderName = "VeeamChineseBackup";

    private static readonly string DefaultVeeamRoot =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Veeam", "Endpoint Backup");

    private static readonly string[] DesktopRuntimeConfigs =
    {
        "Veeam.Endpoint.Tray.runtimeconfig.json",
        "Veeam.EndPoint.Backup.runtimeconfig.json",
        "Veeam.Endpoint.RecoveryMedia.runtimeconfig.json",
        "Veeam.EndPoint.FLR.runtimeconfig.json",
        "Veeam.EndPoint.Recovery.runtimeconfig.json"
    };

    private static readonly string RecoveryMediaXmlRel = Path.Combine("Files", "recovery_media_files.xml");
    private static readonly string RecoveryRuntimeConfigRel = Path.Combine("Files", "x64", "Veeam.EndPoint.Recovery.runtimeconfig.json");
    private static readonly string RecoveryDepsRel = Path.Combine("Files", "x64", "Veeam.EndPoint.Recovery.deps.json");

    private static string SourceHookPath
    {
        get { return Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), HookFileName); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string targetRoot = ResolveTargetRoot(args);
            string command = GetCommand(args);

            if (command == "--check")
            {
                ValidateEnvironment(targetRoot, true);
                Console.WriteLine("PASS: environment, Veeam " + SupportedVersion + ", and " + HookFileName + " verified.");
                return 0;
            }
            if (command == "--install")
            {
                Install(targetRoot);
                Console.WriteLine("PASS: native Chinese localization installed to " + targetRoot);
                return 0;
            }
            if (command == "--uninstall")
            {
                Uninstall(targetRoot);
                Console.WriteLine("PASS: native Chinese localization uninstalled from " + targetRoot);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            RunGui(targetRoot);
            return 0;
        }
        catch (Exception ex)
        {
            if (args.Length > 0)
            {
                Console.Error.WriteLine("ERROR: " + ex.Message);
                return 1;
            }
            MessageBox.Show(ex.Message, "Veeam 原生汉化安装器", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static string ResolveTargetRoot(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--target") return args[i + 1];
        }
        return DefaultVeeamRoot;
    }

    private static string GetCommand(string[] args)
    {
        foreach (string arg in args)
        {
            if (arg == "--check" || arg == "--install" || arg == "--uninstall") return arg;
        }
        return null;
    }

    internal static void ValidateEnvironment(string root, bool requireHook)
    {
        string trayExe = Path.Combine(root, "Veeam.Endpoint.Tray.exe");
        if (!File.Exists(trayExe))
            throw new FileNotFoundException("未找到 Veeam 安装目录或主程序：" + trayExe);

        string version = FileVersionInfo.GetVersionInfo(trayExe).FileVersion;
        if (version != SupportedVersion)
            throw new InvalidOperationException("本汉化仅支持 Veeam Agent " + SupportedVersion + "，当前检测到版本为 " + version + "。为避免兼容性问题，已停止操作。");

        if (requireHook && !File.Exists(SourceHookPath))
            throw new FileNotFoundException("同目录下缺少 " + HookFileName + "，请勿单独移动安装器。");
    }

    internal static void Install(string root)
    {
        ValidateEnvironment(root, true);

        var targetsToBackup = new List<string>(DesktopRuntimeConfigs);
        targetsToBackup.Add(RecoveryMediaXmlRel);
        targetsToBackup.Add(RecoveryRuntimeConfigRel);
        targetsToBackup.Add(RecoveryDepsRel);

        foreach (string relPath in targetsToBackup)
        {
            string fullPath = Path.Combine(root, relPath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("缺少目标配置文件：" + fullPath);
            BackupOriginalIfNeeded(root, relPath);
        }

        // Remove legacy 23-string satellite resource test artifact if present.
        string legacyRes = Path.Combine(root, "zh-CN", "Veeam.Endpoint.Tray.resources.dll");
        if (File.Exists(legacyRes))
        {
            File.Delete(legacyRes);
            string zhDir = Path.GetDirectoryName(legacyRes);
            if (Directory.Exists(zhDir) && Directory.GetFileSystemEntries(zhDir).Length == 0)
                Directory.Delete(zhDir, false);
        }

        string installedHook = Path.Combine(root, HookFileName);
        File.Copy(SourceHookPath, installedHook, true);

        foreach (string rc in DesktopRuntimeConfigs)
        {
            PatchRuntimeConfig(Path.Combine(root, rc), installedHook);
        }

        PatchRecoveryMediaXml(Path.Combine(root, RecoveryMediaXmlRel));
        PatchRuntimeConfig(Path.Combine(root, RecoveryRuntimeConfigRel), HookSimpleName);
        PatchRecoveryDepsJson(Path.Combine(root, RecoveryDepsRel));
    }

    internal static void Uninstall(string root)
    {
        string backupRoot = Path.Combine(root, BackupFolderName);
        if (Directory.Exists(backupRoot))
        {
            foreach (string backupFile in Directory.GetFiles(backupRoot, "*", SearchOption.AllDirectories))
            {
                string rel = backupFile.Substring(backupRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string dest = Path.Combine(root, rel);
                string destDir = Path.GetDirectoryName(dest);
                if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                File.Copy(backupFile, dest, true);
            }
            Directory.Delete(backupRoot, true);
        }

        string installedHook = Path.Combine(root, HookFileName);
        if (File.Exists(installedHook)) File.Delete(installedHook);
    }

    private static void BackupOriginalIfNeeded(string root, string relPath)
    {
        string source = Path.Combine(root, relPath);
        string backup = Path.Combine(root, BackupFolderName, relPath);
        if (File.Exists(backup)) return;
        string dir = Path.GetDirectoryName(backup);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.Copy(source, backup, false);
    }

    private static void PatchRuntimeConfig(string path, string startupHookValue)
    {
        string original = File.ReadAllText(path, Encoding.UTF8);
        string escapedValue = EscapeJsonString(startupHookValue);
        string updated;

        var existingHook = new Regex("\"STARTUP_HOOKS\"\\s*:\\s*\"(?:\\\\.|[^\"\\\\])*\"", RegexOptions.Singleline);
        if (existingHook.IsMatch(original))
        {
            updated = existingHook.Replace(original, "\"STARTUP_HOOKS\": \"" + escapedValue + "\"", 1);
        }
        else
        {
            var propsMatch = new Regex("(\"configProperties\"\\s*:\\s*\\{)(.*?)(\\})", RegexOptions.Singleline);
            Match m = propsMatch.Match(original);
            if (!m.Success)
                throw new InvalidDataException("无法在 " + Path.GetFileName(path) + " 中定位 configProperties 节点。");

            string inner = m.Groups[2].Value;
            string indent = DetectPropertyIndent(inner, "      ");
            string trimmed = inner.TrimEnd();
            string prefix = string.IsNullOrWhiteSpace(trimmed) ? "" : trimmed + ",";
            string replacement = m.Groups[1].Value + prefix + Environment.NewLine + indent +
                                 "\"STARTUP_HOOKS\": \"" + escapedValue + "\"" + Environment.NewLine +
                                 DetectClosingIndent(inner, "    ") + m.Groups[3].Value;
            updated = original.Substring(0, m.Index) + replacement + original.Substring(m.Index + m.Length);
        }

        ValidateJson(updated, path);
        File.WriteAllText(path, updated, new UTF8Encoding(false));
    }

    private static void PatchRecoveryMediaXml(string path)
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.Load(path);

        XmlElement root = doc.DocumentElement;
        if (root == null) throw new InvalidDataException("无效的 recovery_media_files.xml。");

        foreach (XmlNode node in root.ChildNodes)
        {
            if (node.NodeType == XmlNodeType.Element && node.Name == "File" &&
                string.Equals(node.InnerText.Trim(), HookFileName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        XmlNode startupNode = null;
        foreach (XmlNode node in root.ChildNodes)
        {
            if (node.NodeType == XmlNodeType.Element && node.Name == "File" &&
                string.Equals(node.InnerText.Trim(), "Veeam.EndPoint.Recovery.exe", StringComparison.OrdinalIgnoreCase))
            {
                startupNode = node;
                break;
            }
        }

        XmlElement hookElement = doc.CreateElement("File");
        hookElement.InnerText = HookFileName;
        XmlWhitespace ws = doc.CreateWhitespace(Environment.NewLine + "    ");

        if (startupNode != null)
        {
            root.InsertAfter(hookElement, startupNode);
            root.InsertAfter(ws, startupNode);
        }
        else
        {
            root.AppendChild(ws);
            root.AppendChild(hookElement);
        }

        using (var writer = new XmlTextWriter(path, new UTF8Encoding(false)))
        {
            doc.Save(writer);
        }
    }

    private static void PatchRecoveryDepsJson(string path)
    {
        string original = File.ReadAllText(path, Encoding.UTF8);
        var pattern = new Regex(
            "(\"Veeam\\.EndPoint\\.Recovery/1\\.0\\.0\"\\s*:\\s*\\{.*?\"runtime\"\\s*:\\s*\\{)(\\s*\"Veeam\\.EndPoint\\.Recovery\\.dll\"\\s*:\\s*\\{\\s*\\})(\\s*\\})",
            RegexOptions.Singleline);
        Match m = pattern.Match(original);
        if (!m.Success)
        {
            if (original.IndexOf("\"Veeam.EndPoint.Recovery/1.0.0\"", StringComparison.Ordinal) >= 0 &&
                original.IndexOf("\"" + HookFileName + "\": {}", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ValidateJson(original, path);
                return;
            }
            throw new InvalidDataException("无法在 Veeam.EndPoint.Recovery.deps.json 中定位 runtime 节点。");
        }

        string runtimeEntry = m.Groups[2].Value;
        string indent = DetectPropertyIndent(runtimeEntry, "          ");
        string closingIndent = DetectClosingIndent(m.Groups[3].Value, "        ");
        string replacement = m.Groups[1].Value + runtimeEntry.TrimEnd() + "," + Environment.NewLine +
                             indent + "\"" + HookFileName + "\": {}" + Environment.NewLine +
                             closingIndent + "}";

        string updated = original.Substring(0, m.Index) + replacement + original.Substring(m.Index + m.Length);
        ValidateJson(updated, path);
        File.WriteAllText(path, updated, new UTF8Encoding(false));
    }

    private static string DetectPropertyIndent(string block, string fallback)
    {
        Match m = Regex.Match(block, "\n([ \t]+)\"");
        return m.Success ? m.Groups[1].Value : fallback;
    }

    private static string DetectClosingIndent(string block, string fallback)
    {
        Match m = Regex.Match(block, "\n([ \t]+)$");
        return m.Success ? m.Groups[1].Value : fallback;
    }

    private static string EscapeJsonString(string value)
    {
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static void ValidateJson(string json, string path)
    {
        try
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            serializer.DeserializeObject(json);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("修改后的 JSON 校验失败 (" + Path.GetFileName(path) + ")：" + ex.Message);
        }
    }

    private static bool IsDesktopHookInstalled(string root)
    {
        if (!File.Exists(Path.Combine(root, HookFileName))) return false;
        foreach (string rc in DesktopRuntimeConfigs)
        {
            string p = Path.Combine(root, rc);
            if (!File.Exists(p)) return false;
            if (File.ReadAllText(p, Encoding.UTF8).IndexOf("STARTUP_HOOKS", StringComparison.Ordinal) < 0) return false;
        }
        return true;
    }

    private static bool IsRecoveryHookInstalled(string root)
    {
        string xml = Path.Combine(root, RecoveryMediaXmlRel);
        string rc = Path.Combine(root, RecoveryRuntimeConfigRel);
        string deps = Path.Combine(root, RecoveryDepsRel);
        if (!File.Exists(xml) || !File.Exists(rc) || !File.Exists(deps)) return false;
        return File.ReadAllText(xml, Encoding.UTF8).IndexOf(HookFileName, StringComparison.OrdinalIgnoreCase) >= 0 &&
               File.ReadAllText(rc, Encoding.UTF8).IndexOf("STARTUP_HOOKS", StringComparison.Ordinal) >= 0 &&
               File.ReadAllText(deps, Encoding.UTF8).IndexOf(HookFileName, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void RunGui(string root)
    {
        var form = new Form
        {
            Text = "Veeam 原生汉化安装器 · " + SupportedVersion,
            ClientSize = new Size(620, 410),
            StartPosition = FormStartPosition.CenterScreen,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            Font = new Font("Microsoft YaHei UI", 10)
        };

        var title = new Label
        {
            Text = "Veeam Agent 原生中文界面安装器",
            AutoSize = true,
            Location = new Point(24, 20),
            Font = new Font("Microsoft YaHei UI", 13, FontStyle.Bold)
        };

        var desc = new Label
        {
            Text = "安装后可直接从开始菜单、桌面或托盘启动官方原版 Veeam，界面自动显示中文。\n同时将中文模块集成到恢复盘模板，后续创建的恢复启动盘也会自动汉化。\n不会修改任何原厂 EXE/DLL，不影响后台备份服务与数字签名。",
            Location = new Point(24, 58),
            Size = new Size(572, 68)
        };

        var statusBox = new Label
        {
            Location = new Point(24, 134),
            Size = new Size(572, 108),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.White,
            Padding = new Padding(10),
            Font = new Font("Microsoft YaHei UI", 9.5f)
        };

        Action refreshStatus = () =>
        {
            var sb = new StringBuilder();
            string tray = Path.Combine(root, "Veeam.Endpoint.Tray.exe");
            string ver = File.Exists(tray) ? FileVersionInfo.GetVersionInfo(tray).FileVersion : "未找到";
            bool desktopOk = IsDesktopHookInstalled(root);
            bool recoveryOk = IsRecoveryHookInstalled(root);
            bool hasBackup = Directory.Exists(Path.Combine(root, BackupFolderName));

            sb.AppendLine("安装目录：" + root);
            sb.AppendLine("软件版本：" + ver + (ver == SupportedVersion ? "（匹配）" : "（不匹配）"));
            sb.AppendLine("桌面端原生汉化：" + (desktopOk ? "已安装（5 个界面模块均已挂载）" : "未安装"));
            sb.AppendLine("恢复盘模板汉化：" + (recoveryOk ? "已集成（新创建的恢复盘将自动汉化）" : "未集成"));
            sb.Append("原版配置备份：" + (hasBackup ? "已保留在 VeeamChineseBackup，可随时无损还原" : "暂无"));
            statusBox.Text = sb.ToString();
        };

        var btnInstall = new Button
        {
            Text = "安装 / 更新原生汉化",
            Location = new Point(24, 260),
            Size = new Size(276, 44)
        };
        var btnUninstall = new Button
        {
            Text = "卸载并还原原版",
            Location = new Point(320, 260),
            Size = new Size(276, 44)
        };
        var btnLaunch = new Button
        {
            Text = "打开官方原版 Veeam 主界面",
            Location = new Point(24, 316),
            Size = new Size(572, 42)
        };

        var footer = new Label
        {
            Text = "提示：安装或卸载后，如果右下角托盘已有 Veeam 图标，请右键退出后再重新打开。",
            Location = new Point(24, 370),
            Size = new Size(572, 26),
            ForeColor = Color.DimGray
        };

        btnInstall.Click += (s, e) =>
        {
            try
            {
                Install(root);
                refreshStatus();
                MessageBox.Show(form,
                    "原生汉化安装成功！\n\n如果右下角托盘已有 Veeam 在运行，请先右键退出托盘，再从开始菜单打开官方原版 Veeam 即可看到中文界面。\n之后新创建的恢复启动盘也会自动带有中文界面。",
                    "安装成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(form, "安装失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnUninstall.Click += (s, e) =>
        {
            try
            {
                Uninstall(root);
                refreshStatus();
                MessageBox.Show(form,
                    "已卸载汉化并还原原版配置文件。\n请退出并重新打开 Veeam 界面以恢复原版英文界面。",
                    "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(form, "卸载失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnLaunch.Click += (s, e) =>
        {
            try
            {
                if (Process.GetProcessesByName("Veeam.Endpoint.Tray").Length > 0)
                {
                    MessageBox.Show(form,
                        "Veeam 主界面已经在运行中。\n如需让新安装的汉化生效，请先右键点击右下角托盘图标选择退出，再重新打开。",
                        "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Process.Start(new ProcessStartInfo(Path.Combine(root, "Veeam.Endpoint.Tray.exe"))
                {
                    WorkingDirectory = root,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(form, "启动失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        form.Controls.AddRange(new Control[] { title, desc, statusBox, btnInstall, btnUninstall, btnLaunch, footer });
        refreshStatus();
        Application.Run(form);
    }
}
