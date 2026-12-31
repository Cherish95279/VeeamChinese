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
    private static readonly string[] SupportedVersions =
    {
        "13.1.2.812",
        "13.2.0.151"
    };
    private static readonly string SupportedVersionsLabel = string.Join(" / ", SupportedVersions);
    private const string HookFileName = "ChineseHook.dll";
    private const string HookSimpleName = "ChineseHook";
    private const string EmbeddedHookResourceName = "VeeamChinese.ChineseHook.dll";
    private const string BackupFolderName = "VeeamChineseBackup";
    private const string BackupManifestFormat = "VEEAMCHINESE-BACKUP\t2";
    private const string BackupInstalledStateName = "installed-state.txt";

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

    private static readonly string[] DesktopProcessNames =
    {
        "Veeam.Endpoint.Tray",
        "Veeam.EndPoint.Backup",
        "Veeam.Endpoint.RecoveryMedia",
        "Veeam.EndPoint.FLR",
        "Veeam.EndPoint.Recovery"
    };

    private static readonly string RecoveryMediaXmlRel = Path.Combine("Files", "recovery_media_files.xml");
    private static readonly string RecoveryRuntimeConfigRel = Path.Combine("Files", "x64", "Veeam.EndPoint.Recovery.runtimeconfig.json");
    private static readonly string RecoveryDepsRel = Path.Combine("Files", "x64", "Veeam.EndPoint.Recovery.deps.json");

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string targetRoot = ResolveTargetRoot(args);
            string command = GetCommand(args);

            if (command == "--check")
            {
                string version = ValidateEnvironment(targetRoot, true);
                Console.WriteLine("PASS: environment, Veeam " + version + ", and " + HookFileName + " verified.");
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

    internal static string ValidateEnvironment(string root, bool requireHook)
    {
        string trayExe = Path.Combine(root, "Veeam.Endpoint.Tray.exe");
        if (!File.Exists(trayExe))
            throw new FileNotFoundException("未找到 Veeam 安装目录或主程序：" + trayExe);

        string version = FileVersionInfo.GetVersionInfo(trayExe).FileVersion;
        if (!IsSupportedVersion(version))
            throw new InvalidOperationException("本汉化仅支持 Veeam Agent " + SupportedVersionsLabel + "，当前检测到版本为 " + version + "。为避免兼容性问题，已停止操作。");

        if (requireHook && ReadEmbeddedHook() == null)
            throw new InvalidDataException(
                "安装器内部缺少 " + HookFileName + " 资源，发布文件可能已损坏，请重新下载。");
        return version;
    }

    internal static bool IsSupportedVersion(string version)
    {
        foreach (string supported in SupportedVersions)
        {
            if (string.Equals(version, supported, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    internal static void Install(string root)
    {
        string version = ValidateEnvironment(root, true);
        List<string> managedFiles = GetManagedFiles();
        foreach (string relPath in GetRequiredConfigFiles())
        {
            string requiredPath = Path.Combine(root, relPath);
            if (!File.Exists(requiredPath))
                throw new FileNotFoundException("缺少目标配置文件，未进行任何修改：" + requiredPath);
        }
        PreflightStartupHookConfiguration(root);
        EnsureOriginalBackup(root, managedFiles, version);
        ValidateOriginalBackup(root, managedFiles, version);
        bool matchesOriginal = CurrentMatchesOriginalBackup(root, managedFiles);
        bool matchesInstalled = CurrentMatchesInstalledState(root, managedFiles);
        if (!matchesOriginal && !matchesInstalled)
            throw new InvalidOperationException(
                "当前 Veeam 配置既不匹配已保存的原版备份，也不匹配上次成功安装后的状态。" +
                "为防止覆盖后来新增或修改的配置，安装已停止。请先人工核对 VeeamChineseBackup。");

        // Reinstalling an already complete installation must not touch vendor files.
        // Veeam services can hold Recovery templates open after the first install.
        if (matchesInstalled && IsDesktopHookInstalled(root) && IsRecoveryHookInstalled(root) &&
            InstalledHookMatchesEmbedded(root))
            return;

        EnsureDesktopProcessesStopped(root);

        string transactionRoot = Path.Combine(Path.GetTempPath(), "VeeamChineseInstall_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(transactionRoot);
        var existedBefore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            // Snapshot every file that this installation may replace or remove.
            foreach (string relPath in managedFiles)
            {
                string fullPath = Path.Combine(root, relPath);
                if (File.Exists(fullPath))
                {
                    string snapshot = Path.Combine(transactionRoot, relPath);
                    string snapshotDir = Path.GetDirectoryName(snapshot);
                    if (!string.IsNullOrEmpty(snapshotDir)) Directory.CreateDirectory(snapshotDir);
                    File.Copy(fullPath, snapshot, true);
                    existedBefore.Add(relPath);
                }
            }

            string legacyRes = Path.Combine(root, LegacyResourceRel);
            if (File.Exists(legacyRes)) File.Delete(legacyRes);
            string zhDir = Path.GetDirectoryName(legacyRes);
            if (Directory.Exists(zhDir) && Directory.GetFileSystemEntries(zhDir).Length == 0)
                Directory.Delete(zhDir, false);

            string installedHook = Path.Combine(root, HookFileName);
            byte[] embeddedHook = ReadEmbeddedHook();
            if (embeddedHook == null)
                throw new InvalidDataException("安装器内部缺少 " + HookFileName + " 资源。");
            AtomicWriteBytes(installedHook, embeddedHook);

            foreach (string rc in DesktopRuntimeConfigs)
                PatchRuntimeConfig(Path.Combine(root, rc), installedHook);

            PatchRecoveryMediaXml(Path.Combine(root, RecoveryMediaXmlRel));
            PatchRuntimeConfig(Path.Combine(root, RecoveryRuntimeConfigRel), HookSimpleName);
            PatchRecoveryDepsJson(Path.Combine(root, RecoveryDepsRel));

            if (!IsDesktopHookInstalled(root) || !IsRecoveryHookInstalled(root))
                throw new InvalidDataException("安装后的 Hook 配置完整性检查失败。");

            WriteInstalledState(root, managedFiles);
        }
        catch (Exception installError)
        {
            var rollbackErrors = new List<string>();
            foreach (string relPath in managedFiles)
            {
                string destination = Path.Combine(root, relPath);
                try
                {
                    if (existedBefore.Contains(relPath))
                    {
                        string snapshot = Path.Combine(transactionRoot, relPath);
                        if (!File.Exists(snapshot)) throw new FileNotFoundException("事务快照缺失", snapshot);
                        AtomicCopy(snapshot, destination);
                    }
                    else if (File.Exists(destination))
                    {
                        File.Delete(destination);
                    }
                }
                catch (Exception rollbackError)
                {
                    rollbackErrors.Add(relPath + "：" + rollbackError.Message);
                }
            }
            if (rollbackErrors.Count > 0)
                throw new InvalidOperationException(
                    "安装失败，且自动回滚未能完全完成。请勿继续启动 Veeam。" +
                    "最初失败原因：" + installError.Message +
                    "。需要人工恢复以下文件：" + string.Join("；", rollbackErrors.ToArray()),
                    installError);
            throw new InvalidOperationException("安装失败，已尝试恢复安装前的文件状态。原因：" + installError.Message, installError);
        }
        finally
        {
            try { if (Directory.Exists(transactionRoot)) Directory.Delete(transactionRoot, true); }
            catch { }
        }
    }

    internal static void Uninstall(string root)
    {
        // Never restore a backup over a different or upgraded Veeam installation.
        string version = ValidateEnvironment(root, false);
        EnsureDesktopProcessesStopped(root);
        List<string> managedFiles = GetManagedFiles();
        ValidateOriginalBackup(root, managedFiles, version);
        if (!CurrentMatchesInstalledState(root, managedFiles))
            throw new InvalidOperationException(
                "当前文件与上次成功安装后的状态不一致。可能有其他程序或用户修改了配置。" +
                "为避免覆盖这些变化，自动卸载已停止。请先人工核对 VeeamChineseBackup。");
        string backupRoot = Path.Combine(root, BackupFolderName);
        string transactionRoot = Path.Combine(Path.GetTempPath(), "VeeamChineseUninstall_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(transactionRoot);
        var existedBefore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string relPath in managedFiles)
            {
                string fullPath = Path.Combine(root, relPath);
                if (File.Exists(fullPath))
                {
                    string snapshot = Path.Combine(transactionRoot, relPath);
                    string snapshotDir = Path.GetDirectoryName(snapshot);
                    if (!string.IsNullOrEmpty(snapshotDir)) Directory.CreateDirectory(snapshotDir);
                    File.Copy(fullPath, snapshot, true);
                    existedBefore.Add(relPath);
                }
            }

            foreach (string relPath in managedFiles)
            {
                string original = Path.Combine(backupRoot, relPath);
                string destination = Path.Combine(root, relPath);
                if (File.Exists(original))
                    AtomicCopy(original, destination);
                else if (File.Exists(destination))
                    File.Delete(destination);
            }

            // Verify every restored file before reporting uninstall success.
            foreach (string relPath in managedFiles)
            {
                string original = Path.Combine(backupRoot, relPath);
                string restored = Path.Combine(root, relPath);
                if (File.Exists(original))
                {
                    if (!File.Exists(restored) || !string.Equals(HashFile(original), HashFile(restored), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("恢复后校验失败：" + relPath);
                }
                else if (File.Exists(restored))
                    throw new IOException("应删除的汉化文件仍然存在：" + relPath);
            }

            // Keep the verified original backup after uninstall. This permits a later
            // reinstall to reuse the same pristine baseline instead of backing up patched files.
        }
        catch (Exception uninstallError)
        {
            var rollbackErrors = new List<string>();
            foreach (string relPath in managedFiles)
            {
                string destination = Path.Combine(root, relPath);
                try
                {
                    if (existedBefore.Contains(relPath))
                    {
                        string snapshot = Path.Combine(transactionRoot, relPath);
                        if (!File.Exists(snapshot)) throw new FileNotFoundException("事务快照缺失", snapshot);
                        AtomicCopy(snapshot, destination);
                    }
                    else if (File.Exists(destination)) File.Delete(destination);
                }
                catch (Exception rollbackError) { rollbackErrors.Add(relPath + "：" + rollbackError.Message); }
            }
            if (rollbackErrors.Count > 0)
                throw new InvalidOperationException("卸载失败，且恢复卸载前状态未能完全完成：" + string.Join("；", rollbackErrors.ToArray()), uninstallError);
            throw new InvalidOperationException("卸载失败，已尝试恢复卸载前状态。原始备份目录保留未动。原因：" + uninstallError.Message, uninstallError);
        }
        finally
        {
            try { if (Directory.Exists(transactionRoot)) Directory.Delete(transactionRoot, true); }
            catch { }
        }
    }

    private static void EnsureDesktopProcessesStopped(string root)
    {
        string rootPrefix = Path.GetFullPath(root).TrimEnd('\\') + Path.DirectorySeparatorChar;
        var running = new List<string>();

        foreach (string processName in DesktopProcessNames)
        {
            Process[] processes = Process.GetProcessesByName(processName);
            foreach (Process process in processes)
            {
                try
                {
                    bool belongsToTarget;
                    try
                    {
                        string executable = process.MainModule.FileName;
                        belongsToTarget = executable.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        // A higher-integrity process may not expose its path. The
                        // Hook lock check below still catches a real occupied DLL.
                        belongsToTarget = false;
                    }

                    if (belongsToTarget)
                        running.Add(processName + "（PID " + process.Id + "）");
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        if (running.Count > 0)
            throw new InvalidOperationException(
                "请先完全退出 Veeam 主界面和系统托盘中的 Veeam 图标，再继续当前操作。" +
                "当前仍在运行的桌面进程：" + string.Join("、", running.ToArray()) +
                "。这些进程可能占用 " + HookFileName + "，Windows 无法安全替换或删除该文件。");

        string hookPath = Path.Combine(root, HookFileName);
        if (!File.Exists(hookPath)) return;
        try
        {
            using (File.Open(hookPath, FileMode.Open, FileAccess.Read, FileShare.None)) { }
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException(
                "请先完全退出 Veeam 主界面和系统托盘中的 Veeam 图标。" +
                HookFileName + " 当前正被运行中的程序占用，Windows 无法安全替换或删除该文件。", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InvalidOperationException(
                "无法验证 " + HookFileName + " 是否被占用。请确认安装器以管理员权限运行，" +
                "并先完全退出 Veeam 主界面和系统托盘程序。", ex);
        }
    }

    private const string LegacyResourceRel = "zh-CN\\Veeam.Endpoint.Tray.resources.dll";
    private const string BackupManifestName = "manifest.txt";

    private static List<string> GetRequiredConfigFiles()
    {
        var files = new List<string>(DesktopRuntimeConfigs);
        files.Add(RecoveryMediaXmlRel);
        files.Add(RecoveryRuntimeConfigRel);
        files.Add(RecoveryDepsRel);
        return files;
    }

    private static List<string> GetManagedFiles()
    {
        var files = GetRequiredConfigFiles();
        files.Add(LegacyResourceRel);
        files.Add(HookFileName);
        return files;
    }

    private static void EnsureOriginalBackup(string root, List<string> managedFiles, string version)
    {
        string backupRoot = Path.Combine(root, BackupFolderName);
        string manifest = Path.Combine(backupRoot, BackupManifestName);
        if (Directory.Exists(backupRoot))
        {
            if (!File.Exists(manifest))
                throw new InvalidOperationException("发现旧版或不完整的 VeeamChineseBackup（缺少 manifest.txt）。为避免覆盖或误用原版备份，已停止安装。请先人工检查该目录。 ");
            return;
        }

        string pending = Path.Combine(root, BackupFolderName + ".pending-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pending);
        try
        {
            var lines = new List<string>();
            lines.Add(BackupManifestFormat);
            lines.Add("VEEAM_VERSION\t" + version);
            foreach (string relPath in managedFiles)
            {
                string source = Path.Combine(root, relPath);
                if (File.Exists(source))
                {
                    string backup = Path.Combine(pending, relPath);
                    string dir = Path.GetDirectoryName(backup);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.Copy(source, backup, false);
                    lines.Add("EXISTS\t" + relPath + "\t" + HashFile(backup));
                }
                else lines.Add("ABSENT\t" + relPath + "\t-");
            }
            File.WriteAllLines(Path.Combine(pending, BackupManifestName), lines.ToArray(), new UTF8Encoding(false));
            Directory.Move(pending, backupRoot);
        }
        catch
        {
            try { if (Directory.Exists(pending)) Directory.Delete(pending, true); } catch { }
            throw;
        }
    }

    private static void ValidateOriginalBackup(string root, List<string> managedFiles, string version)
    {
        string backupRoot = Path.Combine(root, BackupFolderName);
        string manifestPath = Path.Combine(backupRoot, BackupManifestName);
        if (!File.Exists(manifestPath))
            throw new InvalidOperationException("找不到完整的原版备份清单。为避免留下无法恢复的配置，已拒绝卸载。请勿手动删除 Hook 或备份目录。");

        string[] lines = File.ReadAllLines(manifestPath, Encoding.UTF8);
        if (lines.Length < 2 || lines[0] != BackupManifestFormat)
            throw new InvalidDataException("原版备份清单版本过旧或格式不受支持。为避免误用，已拒绝操作。");
        string versionLine = "VEEAM_VERSION\t" + version;
        if (lines[1] != versionLine)
            throw new InvalidDataException("原版备份不是由当前检测到的 Veeam 版本创建的，已拒绝操作。");

        var records = ParseManagedFileRecords(lines, 2, managedFiles, "原版备份清单");

        foreach (string relPath in managedFiles)
        {
            string[] record = records[relPath].Split('\t');
            string backup = Path.Combine(backupRoot, relPath);
            if (record[0] == "EXISTS")
            {
                if (!File.Exists(backup) || !string.Equals(HashFile(backup), record[1], StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("原版备份缺失或校验失败：" + relPath);
            }
            else if (File.Exists(backup))
                throw new InvalidDataException("备份清单标记为原本不存在，但备份文件却存在：" + relPath);
        }
    }

    private static Dictionary<string, string> ParseManagedFileRecords(
        string[] lines, int startIndex, List<string> managedFiles, string description)
    {
        var records = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = startIndex; i < lines.Length; i++)
        {
            string[] parts = lines[i].Split('\t');
            if (parts.Length != 3 || (parts[0] != "EXISTS" && parts[0] != "ABSENT"))
                throw new InvalidDataException(description + "格式错误。");
            if (parts[0] == "EXISTS" && !Regex.IsMatch(parts[2], "^[0-9a-fA-F]{64}$"))
                throw new InvalidDataException(description + "中的 SHA-256 格式错误：" + parts[1]);
            if (parts[0] == "ABSENT" && parts[2] != "-")
                throw new InvalidDataException(description + "中的 ABSENT 记录无效：" + parts[1]);
            if (!managedFiles.Contains(parts[1]) || records.ContainsKey(parts[1]))
                throw new InvalidDataException(description + "包含未知或重复路径：" + parts[1]);
            records.Add(parts[1], parts[0] + "\t" + parts[2]);
        }
        if (records.Count != managedFiles.Count)
            throw new InvalidDataException(
                description + "不完整；预期 " + managedFiles.Count + " 项，实际 " + records.Count + " 项。");
        return records;
    }

    private static bool CurrentMatchesOriginalBackup(string root, List<string> managedFiles)
    {
        string backupRoot = Path.Combine(root, BackupFolderName);
        foreach (string relPath in managedFiles)
        {
            string backup = Path.Combine(backupRoot, relPath);
            string current = Path.Combine(root, relPath);
            if (File.Exists(backup) != File.Exists(current)) return false;
            if (File.Exists(backup) &&
                !string.Equals(HashFile(backup), HashFile(current), StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static void WriteInstalledState(string root, List<string> managedFiles)
    {
        var lines = new List<string>();
        foreach (string relPath in managedFiles)
        {
            string path = Path.Combine(root, relPath);
            if (File.Exists(path)) lines.Add("EXISTS\t" + relPath + "\t" + HashFile(path));
            else lines.Add("ABSENT\t" + relPath + "\t-");
        }
        string statePath = Path.Combine(root, BackupFolderName, BackupInstalledStateName);
        AtomicWrite(statePath, string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine);
    }

    private static bool CurrentMatchesInstalledState(string root, List<string> managedFiles)
    {
        string statePath = Path.Combine(root, BackupFolderName, BackupInstalledStateName);
        if (!File.Exists(statePath)) return false;
        string[] lines = File.ReadAllLines(statePath, Encoding.UTF8);
        var records = ParseManagedFileRecords(lines, 0, managedFiles, "已安装状态清单");
        foreach (string relPath in managedFiles)
        {
            string[] record = records[relPath].Split('\t');
            string current = Path.Combine(root, relPath);
            if (record[0] == "EXISTS")
            {
                if (!File.Exists(current) ||
                    !string.Equals(HashFile(current), record[1], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            else if (File.Exists(current))
                return false;
        }
        return true;
    }

    private static string HashFile(string path)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        using (var stream = File.OpenRead(path))
        {
            byte[] hash = sha.ComputeHash(stream);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    private static byte[] ReadEmbeddedHook()
    {
        using (Stream stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream(EmbeddedHookResourceName))
        {
            if (stream == null) return null;
            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }
    }

    private static string HashBytes(byte[] content)
    {
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(content);
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    private static bool InstalledHookMatchesEmbedded(string root)
    {
        string installedHook = Path.Combine(root, HookFileName);
        byte[] embeddedHook = ReadEmbeddedHook();
        if (embeddedHook == null || !File.Exists(installedHook)) return false;
        return string.Equals(
            HashFile(installedHook),
            HashBytes(embeddedHook),
            StringComparison.OrdinalIgnoreCase);
    }

    private static void AtomicCopy(string source, string destination)
    {
        string dir = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = destination + ".veeamchinese-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, temp, false);
            if (File.Exists(destination)) File.Replace(temp, destination, null);
            else File.Move(temp, destination);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void AtomicWriteBytes(string path, byte[] content)
    {
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = path + ".veeamchinese-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, content);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void AtomicWrite(string path, string content)
    {
        string temp = path + ".veeamchinese-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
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
        AtomicWrite(path, updated);
    }

    private static void PreflightStartupHookConfiguration(string root)
    {
        string desktopHook = Path.Combine(root, HookFileName);
        foreach (string rc in DesktopRuntimeConfigs)
            ValidateExistingStartupHook(Path.Combine(root, rc), desktopHook);
        ValidateExistingStartupHook(Path.Combine(root, RecoveryRuntimeConfigRel), HookSimpleName);
    }

    private static void ValidateExistingStartupHook(string path, string expectedValue)
    {
        string currentValue = ReadStartupHookValue(path);
        if (string.IsNullOrWhiteSpace(currentValue)) return;
        if (string.Equals(currentValue, expectedValue, StringComparison.OrdinalIgnoreCase)) return;
        throw new InvalidOperationException(
            "目标配置已设置其他 STARTUP_HOOKS：" + path +
            "。当前值为 \"" + currentValue + "\"。" +
            "为避免覆盖现有启动 Hook，安装已停止，未创建备份或修改文件。");
    }

    private static string ReadStartupHookValue(string path)
    {
        string json = File.ReadAllText(path, Encoding.UTF8);
        var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        IDictionary<string, object> root;
        try
        {
            root = serializer.DeserializeObject(json) as IDictionary<string, object>;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("无法解析目标配置 " + path + "：" + ex.Message);
        }
        if (root == null)
            throw new InvalidDataException("目标配置根节点无效：" + path);

        object runtimeObject;
        if (!root.TryGetValue("runtimeOptions", out runtimeObject))
            throw new InvalidDataException("目标配置缺少 runtimeOptions：" + path);
        var runtime = runtimeObject as IDictionary<string, object>;
        if (runtime == null)
            throw new InvalidDataException("目标配置中的 runtimeOptions 无效：" + path);

        object propertiesObject;
        if (!runtime.TryGetValue("configProperties", out propertiesObject))
            throw new InvalidDataException("目标配置缺少 configProperties：" + path);
        var properties = propertiesObject as IDictionary<string, object>;
        if (properties == null)
            throw new InvalidDataException("目标配置中的 configProperties 无效：" + path);

        object value;
        if (!properties.TryGetValue("STARTUP_HOOKS", out value) || value == null)
            return null;
        string text = value as string;
        if (text == null)
            throw new InvalidDataException("STARTUP_HOOKS 必须是字符串：" + path);
        return text;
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

        string temp = path + ".veeamchinese-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new XmlTextWriter(temp, new UTF8Encoding(false)))
                doc.Save(writer);
            var verify = new XmlDocument();
            verify.Load(temp);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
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
            if (RecoveryDepsContainsHookRuntime(original, path))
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
        if (!RecoveryDepsContainsHookRuntime(updated, path))
            throw new InvalidDataException(
                "修改后的 Veeam.EndPoint.Recovery.deps.json 未包含有效的 Recovery Hook runtime 条目。");
        AtomicWrite(path, updated);
    }

    private static bool RecoveryDepsContainsHookRuntime(string json, string path)
    {
        var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        IDictionary<string, object> root;
        try
        {
            root = serializer.DeserializeObject(json) as IDictionary<string, object>;
        }
        catch (Exception ex)
        {
            throw new InvalidDataException(
                "无法解析 Recovery deps 配置 " + path + "：" + ex.Message);
        }
        if (root == null)
            throw new InvalidDataException("Recovery deps 配置根节点无效：" + path);

        object targetsObject;
        var targets = root.TryGetValue("targets", out targetsObject)
            ? targetsObject as IDictionary<string, object>
            : null;
        if (targets == null)
            throw new InvalidDataException("Recovery deps 配置缺少 targets：" + path);

        foreach (object targetObject in targets.Values)
        {
            var target = targetObject as IDictionary<string, object>;
            if (target == null) continue;

            object packageObject;
            if (!target.TryGetValue("Veeam.EndPoint.Recovery/1.0.0", out packageObject))
                continue;
            var package = packageObject as IDictionary<string, object>;
            if (package == null) continue;

            object runtimeObject;
            var runtime = package.TryGetValue("runtime", out runtimeObject)
                ? runtimeObject as IDictionary<string, object>
                : null;
            if (runtime == null) continue;

            if (runtime.ContainsKey("Veeam.EndPoint.Recovery.dll") &&
                runtime.ContainsKey(HookFileName))
                return true;
        }
        return false;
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
        try
        {
            string expected = Path.Combine(root, HookFileName);
            foreach (string rc in DesktopRuntimeConfigs)
            {
                string p = Path.Combine(root, rc);
                if (!File.Exists(p) ||
                    !string.Equals(ReadStartupHookValue(p), expected, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }
        catch { return false; }
    }

    private static bool IsRecoveryHookInstalled(string root)
    {
        string xml = Path.Combine(root, RecoveryMediaXmlRel);
        string rc = Path.Combine(root, RecoveryRuntimeConfigRel);
        string deps = Path.Combine(root, RecoveryDepsRel);
        if (!File.Exists(xml) || !File.Exists(rc) || !File.Exists(deps)) return false;
        try
        {
            if (!string.Equals(ReadStartupHookValue(rc), HookSimpleName, StringComparison.OrdinalIgnoreCase))
                return false;

            var doc = new XmlDocument();
            doc.Load(xml);
            bool xmlFound = false;
            foreach (XmlNode node in doc.DocumentElement.ChildNodes)
            {
                if (node.NodeType == XmlNodeType.Element && node.Name == "File" &&
                    string.Equals(node.InnerText.Trim(), HookFileName, StringComparison.OrdinalIgnoreCase))
                {
                    xmlFound = true;
                    break;
                }
            }
            if (!xmlFound) return false;

            string depsJson = File.ReadAllText(deps, Encoding.UTF8);
            return RecoveryDepsContainsHookRuntime(depsJson, deps);
        }
        catch { return false; }
    }

    private static void RunGui(string root)
    {
        var form = new Form
        {
            Text = "Veeam 原生汉化安装器 · " + SupportedVersionsLabel,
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
            Text = "安装器已内置中文模块，单个 EXE 即可安装，无需额外下载 DLL。\n同时将中文模块集成到恢复盘模板，后续创建的恢复启动盘也会自动汉化。\n不修改原厂 EXE/DLL；如发现旧版汉化资源文件，会先备份再移除。",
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
            bool backupValid = false;
            if (hasBackup)
            {
                try { ValidateOriginalBackup(root, GetManagedFiles(), ver); backupValid = true; }
                catch { backupValid = false; }
            }

            sb.AppendLine("安装目录：" + root);
            sb.AppendLine("软件版本：" + ver + (IsSupportedVersion(ver) ? "（匹配）" : "（不匹配）"));
            sb.AppendLine("桌面端原生汉化：" + (desktopOk ? "已安装（5 个界面模块均已挂载）" : "未安装"));
            sb.AppendLine("恢复盘模板汉化：" + (recoveryOk ? "已集成（新创建的恢复盘将自动汉化）" : "未集成"));
            sb.Append("原版配置备份：" + (!hasBackup ? "暂无" : (backupValid ? "完整且校验通过（卸载后仍保留）" : "存在，但缺失或校验失败；禁止自动卸载")));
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
            Text = "提示：安装或卸载前，请先右键点击右下角 Veeam 托盘图标并完全退出。",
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
                    "原生汉化安装成功！\n\n请从开始菜单打开官方原版 Veeam 即可看到中文界面。\n之后新创建的恢复启动盘也会自动带有中文界面。",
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
                    "已卸载汉化并按已校验的原版备份恢复文件。\n原版备份保留在 VeeamChineseBackup，便于以后重新安装。\n请退出并重新打开 Veeam 界面。",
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
