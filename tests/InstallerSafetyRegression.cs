using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;

internal static class InstallerSafetyRegression
{
    private static readonly string[] ManagedFiles =
    {
        "Veeam.Endpoint.Tray.runtimeconfig.json",
        "Veeam.EndPoint.Backup.runtimeconfig.json",
        "Veeam.Endpoint.RecoveryMedia.runtimeconfig.json",
        "Veeam.EndPoint.FLR.runtimeconfig.json",
        "Veeam.EndPoint.Recovery.runtimeconfig.json",
        Path.Combine("Files", "recovery_media_files.xml"),
        Path.Combine("Files", "x64", "Veeam.EndPoint.Recovery.runtimeconfig.json"),
        Path.Combine("Files", "x64", "Veeam.EndPoint.Recovery.deps.json"),
        Path.Combine("zh-CN", "Veeam.Endpoint.Tray.resources.dll"),
        "ChineseHook.dll"
    };

    private static readonly string[] SeedFiles =
    {
        "Veeam.Endpoint.Tray.exe",
        "Veeam.Endpoint.Tray.runtimeconfig.json",
        "Veeam.EndPoint.Backup.runtimeconfig.json",
        "Veeam.Endpoint.RecoveryMedia.runtimeconfig.json",
        "Veeam.EndPoint.FLR.runtimeconfig.json",
        "Veeam.EndPoint.Recovery.runtimeconfig.json",
        Path.Combine("Files", "recovery_media_files.xml"),
        Path.Combine("Files", "x64", "Veeam.EndPoint.Recovery.runtimeconfig.json"),
        Path.Combine("Files", "x64", "Veeam.EndPoint.Recovery.deps.json")
    };

    private static readonly string[] DesktopRuntimeConfigs =
    {
        "Veeam.Endpoint.Tray.runtimeconfig.json",
        "Veeam.EndPoint.Backup.runtimeconfig.json",
        "Veeam.Endpoint.RecoveryMedia.runtimeconfig.json",
        "Veeam.EndPoint.FLR.runtimeconfig.json",
        "Veeam.EndPoint.Recovery.runtimeconfig.json"
    };

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--hold-desktop-process")
        {
            Thread.Sleep(TimeSpan.FromSeconds(30));
            return 0;
        }

        if (args.Length != 1 || !Directory.Exists(args[0]))
        {
            Console.Error.WriteLine("Usage: InstallerSafetyRegression.exe <Veeam installation directory>");
            return 2;
        }

        string seedRoot = Path.GetFullPath(args[0]);
        try
        {
            RunCase(seedRoot, BaselineInstallUninstallAndReinstall);
            RunCase(seedRoot, ExistingHookIsRejectedWithoutWrites);
            RunCase(seedRoot, DriftBlocksUninstall);
            RunCase(seedRoot, FailedInstallRollsBack);
            RunCase(seedRoot, RecoveryDepsEntryOutsideMainPackageIsRejected);
            RunCase(seedRoot, BackupFromDifferentVersionIsRejected);
            RunCase(seedRoot, UninstallIsBlockedWhileDesktopProcessIsRunning);
            RunCase(seedRoot, InstalledHookIsUpdatedFromEmbeddedPayload);
            SupportedVersionWhitelistIsExact();

            Console.WriteLine("PASS: installer STARTUP_HOOKS safety regression");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL: " + ex);
            return 1;
        }
    }

    private static void RunCase(string seedRoot, Action<string> test)
    {
        string root = CreateTestRoot(seedRoot);
        try { test(root); }
        finally { TryDeleteTestRoot(root); }
    }

    private static void BaselineInstallUninstallAndReinstall(string root)
    {
        NativeInstaller.Install(root);
        AssertInstalledState(root);

        // Reinstalling from a complete state must not touch files Veeam may hold open.
        string recoveryXml = Path.Combine(root, "Files", "recovery_media_files.xml");
        using (new FileStream(recoveryXml, FileMode.Open, FileAccess.Read, FileShare.Read))
            NativeInstaller.Install(root);
        AssertInstalledState(root);

        NativeInstaller.Uninstall(root);
        AssertFilesMatch(Path.Combine(root, "expected-baseline"), root);
        AssertFalse(File.Exists(Path.Combine(root, "ChineseHook.dll")), "Uninstall did not remove ChineseHook.dll.");
        AssertTrue(
            File.Exists(Path.Combine(root, "VeeamChineseBackup", "manifest.txt")),
            "Uninstall should retain the original backup.");

        // A retained backup may be reused only while the current files still match it.
        NativeInstaller.Install(root);
        AssertInstalledState(root);
        NativeInstaller.Uninstall(root);
        Console.WriteLine("PASS: baseline install, reinstall, uninstall, and backup reuse");
    }

    private static void ExistingHookIsRejectedWithoutWrites(string root)
    {
        string config = Path.Combine(root, "Veeam.Endpoint.Tray.runtimeconfig.json");
        InsertStartupHook(config, "OtherCompany.Hook");
        var before = HashManagedFiles(root);

        ExpectException(delegate { NativeInstaller.Install(root); }, "existing non-ChineseHook STARTUP_HOOKS");

        AssertFalse(Directory.Exists(Path.Combine(root, "VeeamChineseBackup")),
            "Conflict preflight should stop before creating a backup.");
        AssertFalse(File.Exists(Path.Combine(root, "ChineseHook.dll")),
            "Conflict preflight should not install ChineseHook.dll.");
        AssertHashesEqual(before, HashManagedFiles(root), "Conflict preflight changed managed files.");
        Console.WriteLine("PASS: existing non-ChineseHook STARTUP_HOOKS rejected before writes");
    }

    private static void DriftBlocksUninstall(string root)
    {
        NativeInstaller.Install(root);
        string config = Path.Combine(root, "Veeam.Endpoint.Tray.runtimeconfig.json");
        string text = File.ReadAllText(config, Encoding.UTF8);
        string original = "\"System.Reflection.Metadata.MetadataUpdater.IsSupported\": false";
        string changed = "\"System.Reflection.Metadata.MetadataUpdater.IsSupported\": true";
        if (text.IndexOf(original, StringComparison.Ordinal) < 0)
            throw new InvalidOperationException("Drift fixture could not find the target setting.");
        File.WriteAllText(config, text.Replace(original, changed), new UTF8Encoding(false));

        ExpectException(delegate { NativeInstaller.Uninstall(root); }, "configuration drift");

        AssertTrue(File.ReadAllText(config, Encoding.UTF8).Contains(changed),
            "Drift-blocked uninstall should leave the modified file untouched.");
        AssertTrue(File.Exists(Path.Combine(root, "ChineseHook.dll")),
            "Drift-blocked uninstall should leave ChineseHook.dll installed.");
        Console.WriteLine("PASS: configuration drift blocks automatic uninstall");
    }

    private static void FailedInstallRollsBack(string root)
    {
        string deps = Path.Combine(root, "Files", "x64", "Veeam.EndPoint.Recovery.deps.json");
        File.WriteAllText(deps, "{}", new UTF8Encoding(false));
        var expectedBaseline = HashManagedFiles(root);

        ExpectException(delegate { NativeInstaller.Install(root); }, "broken Recovery deps fixture");

        AssertHashesEqual(expectedBaseline, HashManagedFiles(root),
            "Failed install did not restore the pre-install managed files.");
        AssertFalse(File.Exists(Path.Combine(root, "ChineseHook.dll")),
            "Failed install left ChineseHook.dll behind.");
        AssertFalse(File.Exists(Path.Combine(root, "VeeamChineseBackup", "installed-state.txt")),
            "Failed install should not record an installed state.");
        AssertTrue(HashManagedFiles(root)["ChineseHook.dll"] == null,
            "Unexpected Hook hash after rollback.");
        Console.WriteLine("PASS: failed install rolls back all managed files");
    }

    private static void RecoveryDepsEntryOutsideMainPackageIsRejected(string root)
    {
        string deps = Path.Combine(root, "Files", "x64", "Veeam.EndPoint.Recovery.deps.json");
        string json = File.ReadAllText(deps, Encoding.UTF8);
        string mainRuntimeEntry = "\"Veeam.EndPoint.Recovery.dll\": {}";
        int runtimeIndex = json.IndexOf(mainRuntimeEntry, StringComparison.Ordinal);
        if (runtimeIndex < 0)
            throw new InvalidOperationException("Recovery deps fixture lacks its main runtime entry.");
        json = json.Remove(runtimeIndex, mainRuntimeEntry.Length).Insert(
            runtimeIndex, "\"Veeam.EndPoint.Recovery.dll\": { \"fixture\": true }");

        string marker = "\"Veeam.EndPoint.Recovery/1.0.0\"";
        int markerIndex = json.IndexOf(marker, StringComparison.Ordinal);
        if (markerIndex < 0)
            throw new InvalidOperationException("Recovery deps fixture lacks its main package.");
        json = json.Insert(
            markerIndex,
            "\"Unrelated.Package/1.0.0\": { \"runtime\": { \"ChineseHook.dll\": {} } },"
            + Environment.NewLine);
        File.WriteAllText(deps, json, new UTF8Encoding(false));
        var expectedBaseline = HashManagedFiles(root);

        ExpectException(delegate { NativeInstaller.Install(root); }, "Recovery Hook outside main package");

        AssertHashesEqual(expectedBaseline, HashManagedFiles(root),
            "Invalid Recovery deps placement should leave managed files unchanged.");
        Console.WriteLine("PASS: Recovery Hook entry outside the main package is rejected");
    }

    private static void BackupFromDifferentVersionIsRejected(string root)
    {
        NativeInstaller.Install(root);
        string manifestPath = Path.Combine(root, "VeeamChineseBackup", "manifest.txt");
        string manifest = File.ReadAllText(manifestPath, Encoding.UTF8);
        const string currentVersion = "VEEAM_VERSION\t13.2.0.151";
        const string otherVersion = "VEEAM_VERSION\t13.1.2.812";
        if (!manifest.Contains(currentVersion))
            throw new InvalidOperationException("Version fixture could not find its manifest version.");
        File.WriteAllText(
            manifestPath,
            manifest.Replace(currentVersion, otherVersion),
            new UTF8Encoding(false));

        ExpectException(delegate { NativeInstaller.Uninstall(root); }, "different version backup");

        AssertTrue(File.Exists(Path.Combine(root, "ChineseHook.dll")),
            "Cross-version backup rejection should leave the installed Hook in place.");
        Console.WriteLine("PASS: backup from a different Veeam version is rejected");
    }

    private static void UninstallIsBlockedWhileDesktopProcessIsRunning(string root)
    {
        NativeInstaller.Install(root);
        var before = HashManagedFiles(root);
        string fixturePath = Path.Combine(root, "Veeam.EndPoint.Backup.exe");
        File.Copy(typeof(InstallerSafetyRegression).Assembly.Location, fixturePath, true);

        Process process = null;
        try
        {
            process = Process.Start(new ProcessStartInfo(fixturePath, "--hold-desktop-process")
            {
                WorkingDirectory = root,
                UseShellExecute = false
            });
            if (process == null)
                throw new InvalidOperationException("Could not start the desktop process fixture.");
            Thread.Sleep(400);

            Exception rejected = null;
            try
            {
                NativeInstaller.Uninstall(root);
            }
            catch (Exception ex)
            {
                rejected = ex;
            }

            AssertTrue(rejected != null, "Uninstall should be blocked while a Veeam desktop process is running.");
            AssertTrue(
                rejected.Message.Contains("完全退出 Veeam 主界面"),
                "Running-process rejection did not explain how to stop Veeam: " + rejected.Message);
            AssertHashesEqual(before, HashManagedFiles(root),
                "A blocked uninstall should leave all managed files unchanged.");
        }
        finally
        {
            if (process != null)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                        process.WaitForExit(5000);
                    }
                }
                catch { }
                process.Dispose();
            }
        }

        Console.WriteLine("PASS: uninstall is blocked before writes while a Veeam desktop process is running");
    }

    private static void InstalledHookIsUpdatedFromEmbeddedPayload(string root)
    {
        NativeInstaller.Install(root);
        string hookPath = Path.Combine(root, "ChineseHook.dll");
        string expectedHash = HashFile(hookPath);
        File.WriteAllText(hookPath, "stale embedded hook fixture", new UTF8Encoding(false));

        string statePath = Path.Combine(root, "VeeamChineseBackup", "installed-state.txt");
        string[] lines = File.ReadAllLines(statePath, Encoding.UTF8);
        bool stateUpdated = false;
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith("EXISTS\tChineseHook.dll\t", StringComparison.Ordinal))
                continue;
            lines[i] = "EXISTS\tChineseHook.dll\t" + HashFile(hookPath);
            stateUpdated = true;
            break;
        }
        if (!stateUpdated)
            throw new InvalidOperationException("Installed-state fixture lacks the ChineseHook.dll record.");
        File.WriteAllLines(statePath, lines, new UTF8Encoding(false));

        NativeInstaller.Install(root);

        AssertTrue(
            string.Equals(HashFile(hookPath), expectedHash, StringComparison.OrdinalIgnoreCase),
            "A changed installed Hook was not restored from the embedded payload.");
        Console.WriteLine("PASS: a changed installed Hook is updated from the embedded payload");
    }

    private static void SupportedVersionWhitelistIsExact()
    {
        AssertTrue(NativeInstaller.IsSupportedVersion("13.1.2.812"),
            "The original supported Veeam version was removed from the whitelist.");
        AssertTrue(NativeInstaller.IsSupportedVersion("13.2.0.151"),
            "The reviewed Veeam 13.2 version is missing from the whitelist.");
        AssertFalse(NativeInstaller.IsSupportedVersion("13.2.0.152"),
            "An unreviewed Veeam version must not be accepted.");
        AssertFalse(NativeInstaller.IsSupportedVersion("13.2.*"),
            "Version ranges must not be accepted.");
        Console.WriteLine("PASS: supported Veeam version whitelist is exact");
    }

    private static void AssertInstalledState(string root)
    {
        string hook = Path.Combine(root, "ChineseHook.dll");
        AssertTrue(File.Exists(hook), "ChineseHook.dll was not installed.");
        foreach (string rc in DesktopRuntimeConfigs)
            AssertStartupHook(Path.Combine(root, rc), hook);
        AssertStartupHook(
            Path.Combine(root, "Files", "x64", "Veeam.EndPoint.Recovery.runtimeconfig.json"),
            "ChineseHook");
        AssertRecoveryPublication(root);

        string manifest = Path.Combine(root, "VeeamChineseBackup", "manifest.txt");
        string state = Path.Combine(root, "VeeamChineseBackup", "installed-state.txt");
        AssertTrue(File.Exists(manifest), "Backup manifest is missing.");
        AssertTrue(File.Exists(state), "Installed-state manifest is missing.");
        AssertTrue(File.ReadAllText(manifest, Encoding.UTF8).Contains("VEEAMCHINESE-BACKUP\t2"),
            "Backup manifest format was not upgraded.");
        AssertTrue(File.ReadAllText(manifest, Encoding.UTF8).Contains("VEEAM_VERSION\t13.2.0.151"),
            "Backup manifest does not contain the Veeam version.");
    }

    private static void AssertRecoveryPublication(string root)
    {
        string xmlPath = Path.Combine(root, "Files", "recovery_media_files.xml");
        var xml = new XmlDocument();
        xml.Load(xmlPath);
        bool hookEntryFound = false;
        foreach (XmlNode node in xml.DocumentElement.ChildNodes)
        {
            if (node.NodeType != XmlNodeType.Element || node.Name != "File" ||
                node.InnerText.Trim() != "ChineseHook.dll")
                continue;
            hookEntryFound = true;
            var element = node as XmlElement;
            AssertTrue(element != null && element.GetAttributeNode("StartUp") == null,
                "ChineseHook.dll must be copied as a file, not executed as a Recovery startup application.");
        }
        AssertTrue(hookEntryFound, "recovery_media_files.xml does not include ChineseHook.dll.");

        string depsPath = Path.Combine(root, "Files", "x64", "Veeam.EndPoint.Recovery.deps.json");
        AssertRecoveryHookRuntime(depsPath);

        string published = Path.Combine(root, "VeeamRecovery");
        Directory.CreateDirectory(published);
        File.Copy(
            Path.Combine(root, "Files", "x64", "Veeam.EndPoint.Recovery.deps.json"),
            Path.Combine(published, "Veeam.EndPoint.Recovery.deps.json"),
            true);
        File.Copy(
            Path.Combine(root, "Files", "x64", "Veeam.EndPoint.Recovery.runtimeconfig.json"),
            Path.Combine(published, "Veeam.EndPoint.Recovery.runtimeconfig.json"),
            true);
        File.Copy(
            Path.Combine(root, "ChineseHook.dll"),
            Path.Combine(published, "ChineseHook.dll"),
            true);

        AssertStartupHook(
            Path.Combine(published, "Veeam.EndPoint.Recovery.runtimeconfig.json"),
            "ChineseHook");
        AssertRecoveryHookRuntime(Path.Combine(published, "Veeam.EndPoint.Recovery.deps.json"));
        AssertTrue(File.Exists(Path.Combine(published, "ChineseHook.dll")),
            "Simulated Recovery publication is missing ChineseHook.dll.");
    }

    private static void AssertRecoveryHookRuntime(string path)
    {
        var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        var root = serializer.DeserializeObject(File.ReadAllText(path, Encoding.UTF8))
            as IDictionary<string, object>;
        AssertTrue(root != null, "Recovery deps root is invalid: " + path);

        object targetsObject;
        var targets = root.TryGetValue("targets", out targetsObject)
            ? targetsObject as IDictionary<string, object>
            : null;
        AssertTrue(targets != null, "Recovery deps targets node is invalid: " + path);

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
            if (runtime != null &&
                runtime.ContainsKey("Veeam.EndPoint.Recovery.dll") &&
                runtime.ContainsKey("ChineseHook.dll"))
                return;
        }
        throw new InvalidOperationException(
            "Recovery main package runtime is missing ChineseHook.dll: " + path);
    }

    private static void AssertStartupHook(string path, string expected)
    {
        string json = File.ReadAllText(path, Encoding.UTF8);
        string escaped = expected.Replace("\\", "\\\\").Replace("\"", "\\\"");
        AssertTrue(json.Contains("\"STARTUP_HOOKS\": \"" + escaped + "\""),
            "STARTUP_HOOKS was not written correctly in " + path);
    }

    private static void InsertStartupHook(string path, string value)
    {
        string json = File.ReadAllText(path, Encoding.UTF8);
        string marker = "\"configProperties\": {";
        int index = json.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0) throw new InvalidOperationException("Could not find configProperties in " + path);
        string escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        string insert = Environment.NewLine + "      \"STARTUP_HOOKS\": \"" + escaped + "\",";
        File.WriteAllText(path, json.Insert(index + marker.Length, insert), new UTF8Encoding(false));
    }

    private static Dictionary<string, string> HashManagedFiles(string root)
    {
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string relPath in ManagedFiles)
        {
            string path = Path.Combine(root, relPath);
            hashes.Add(relPath, File.Exists(path) ? HashFile(path) : null);
        }
        return hashes;
    }

    private static void AssertHashesEqual(
        Dictionary<string, string> expected, Dictionary<string, string> actual, string message)
    {
        foreach (string relPath in ManagedFiles)
        {
            if (!string.Equals(expected[relPath], actual[relPath], StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(message + " File: " + relPath);
        }
    }

    private static void AssertFilesMatch(string expectedRoot, string actualRoot)
    {
        foreach (string relPath in ManagedFiles)
        {
            string expected = Path.Combine(expectedRoot, relPath);
            string actual = Path.Combine(actualRoot, relPath);
            if (!File.Exists(expected))
            {
                AssertFalse(File.Exists(actual), "Expected file to remain absent: " + relPath);
                continue;
            }
            AssertTrue(File.Exists(actual), "Expected restored file is missing: " + relPath);
            AssertTrue(
                string.Equals(HashFile(expected), HashFile(actual), StringComparison.OrdinalIgnoreCase),
                "Restored file hash differs: " + relPath);
        }
    }

    private static string HashFile(string path)
    {
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(path))
        {
            byte[] hash = sha.ComputeHash(stream);
            var builder = new StringBuilder(hash.Length * 2);
            foreach (byte value in hash) builder.Append(value.ToString("x2"));
            return builder.ToString();
        }
    }

    private static void ExpectException(Action action, string label)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            return;
        }
        throw new InvalidOperationException("Expected " + label + " to be rejected.");
    }

    private static string CreateTestRoot(string seedRoot)
    {
        string root = Path.Combine(
            Path.GetTempPath(), "VeeamChineseInstallerSafety", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        foreach (string relPath in SeedFiles)
        {
            string source = Path.Combine(seedRoot, relPath);
            if (!File.Exists(source))
                throw new FileNotFoundException("Missing Veeam test seed file.", source);
            string destination = Path.Combine(root, relPath);
            string directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.Copy(source, destination, false);
        }

        // The real Veeam root can already contain the Hook while its managed
        // files are still backed up. Seed the test from those originals so the
        // regression remains read-only against the live installation.
        string backupRoot = Path.Combine(seedRoot, "VeeamChineseBackup");
        if (File.Exists(Path.Combine(backupRoot, "manifest.txt")))
        {
            foreach (string relPath in ManagedFiles)
            {
                string destination = Path.Combine(root, relPath);
                string backup = Path.Combine(backupRoot, relPath);
                if (File.Exists(backup))
                {
                    string directory = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    File.Copy(backup, destination, true);
                }
                else if (File.Exists(destination))
                {
                    File.Delete(destination);
                }
            }
        }

        string baseline = Path.Combine(root, "expected-baseline");
        Directory.CreateDirectory(baseline);
        foreach (string relPath in ManagedFiles)
        {
            string source = Path.Combine(root, relPath);
            if (!File.Exists(source)) continue;
            string destination = Path.Combine(baseline, relPath);
            string directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.Copy(source, destination, false);
        }
        return root;
    }

    private static void TryDeleteTestRoot(string root)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(root).TrimEnd('\\') + Path.DirectorySeparatorChar;
        if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase)) return;
        try { Directory.Delete(root, true); }
        catch { }
    }

    private static void AssertTrue(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void AssertFalse(bool value, string message)
    {
        if (value) throw new InvalidOperationException(message);
    }
}
