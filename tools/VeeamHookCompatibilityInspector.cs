using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class VeeamHookCompatibilityInspector
{
    private const string ExpectedVersion = "13.2.0.151";

    private sealed class FieldSpec
    {
        internal FieldSpec(string name, string fieldType)
        {
            Name = name;
            FieldType = fieldType;
        }

        internal string Name { get; }
        internal string FieldType { get; }
    }

    private sealed class TargetSpec
    {
        internal TargetSpec(string fullName, string assembly, string requiredConstructionHost, params FieldSpec[] fields)
        {
            FullName = fullName;
            Assembly = assembly;
            RequiredConstructionHost = requiredConstructionHost;
            Fields = fields;
        }

        internal string FullName { get; }
        internal string Assembly { get; }
        internal string RequiredConstructionHost { get; }
        internal FieldSpec[] Fields { get; }
    }

    private sealed class ModuleContext
    {
        internal string FileName;
        internal AssemblyDefinition Assembly;
    }

    private sealed class ConstructionSite
    {
        internal string Assembly;
        internal string TargetType;
        internal string HostType;
        internal string HostMethod;
    }

    private static readonly string[] VersionedBinaries =
    {
        "Veeam.Endpoint.Tray.exe",
        "Veeam.EndPoint.Backup.dll",
        "Veeam.EndPoint.Recovery.exe"
    };

    private static readonly string[] RuntimeConfigs =
    {
        "Veeam.Endpoint.Tray.runtimeconfig.json",
        "Veeam.EndPoint.Backup.runtimeconfig.json",
        "Veeam.Endpoint.RecoveryMedia.runtimeconfig.json",
        "Veeam.EndPoint.FLR.runtimeconfig.json",
        "Veeam.EndPoint.Recovery.runtimeconfig.json"
    };

    private static readonly TargetSpec[] Targets =
    {
        new TargetSpec(
            "Veeam.Backup.UI.Schedule.ScheduleComboBox",
            "Veeam.Backup.UI.Common.dll",
            "Veeam.EndPoint.Backup.UI.DesktopPeriodicallyScheduleCtrl"),
        new TargetSpec(
            "Veeam.EndPoint.Backup.UI.TimeUnitCtrl",
            "Veeam.EndPoint.Backup.dll",
            "Veeam.EndPoint.Backup.UI.DesktopEventsScheduleCtrl",
            new FieldSpec("_cmbTimeUnits", "Veeam.Backup.Common.DefComboBox")),
        new TargetSpec(
            "Veeam.EndPoint.Backup.UI.BackupModeCtrl",
            "Veeam.EndPoint.Backup.dll",
            "Veeam.EndPoint.Backup.UI.BackupWizard"),
        new TargetSpec(
            "Veeam.EndPoint.Backup.UI.BackupCtrl",
            "Veeam.EndPoint.Backup.dll",
            "Veeam.EndPoint.Backup.UI.JobAdvancedOptionsForm"),
        new TargetSpec(
            "Veeam.EndPoint.Backup.UI.DestinationTypeCtrl",
            "Veeam.EndPoint.Backup.dll",
            "Veeam.EndPoint.Backup.UI.BackupWizard"),
        new TargetSpec(
            "Veeam.EndPoint.Backup.UI.DesktopPeriodicallyScheduleCtrl",
            "Veeam.EndPoint.Backup.dll",
            "Veeam.EndPoint.Backup.UI.DesktopScheduleOptionsCtrl",
            new FieldSpec("_cmbDailyKind", "Veeam.Backup.UI.Schedule.ScheduleComboBox")),
        new TargetSpec(
            "Veeam.EndPoint.Backup.UI.StorageCtrl",
            "Veeam.EndPoint.Backup.dll",
            "Veeam.EndPoint.Backup.UI.JobAdvancedOptionsForm")
    };

    private static int Main(string[] args)
    {
        string root = args.Length > 0
            ? Path.GetFullPath(args[0])
            : @"C:\Program Files\Veeam\Endpoint Backup";
        string output = args.Length > 1 ? Path.GetFullPath(args[1]) : null;
        var failures = new List<string>();
        var report = new StringBuilder();
        var modules = new List<ModuleContext>();

        report.AppendLine("VEEAM 13.2 HOOK STATIC COMPATIBILITY");
        report.AppendLine("ROOT: " + root);
        report.AppendLine("MODE: STATIC MONO.CECIL METADATA/IL ANALYSIS");
        report.AppendLine("VEEAM ASSEMBLIES LOADED OR EXECUTED: NO");
        report.AppendLine("EXPECTED VERSION: " + ExpectedVersion);
        report.AppendLine();

        try
        {
            CheckVersions(root, report, failures);
            CheckRuntimeConfigs(root, report, failures);
            LoadModules(root, modules, report, failures);
            CheckTargets(root, modules, report, failures);
            CheckEntryPoints(root, modules, report, failures);
            CheckHookAssembly(root, report, failures);
            CheckRecoveryRuntimeConfig(root, report, failures);
        }
        catch (Exception ex)
        {
            failures.Add("Inspector failure: " + ex);
        }
        finally
        {
            foreach (ModuleContext module in modules)
            {
                try { module.Assembly.Dispose(); } catch { }
            }
        }

        report.AppendLine();
        if (failures.Count == 0)
        {
            report.AppendLine("RESULT: PASS");
        }
        else
        {
            report.AppendLine("RESULT: FAIL");
            foreach (string failure in failures)
                report.AppendLine("FAILURE: " + failure);
        }

        string text = report.ToString();
        if (output != null)
        {
            string directory = Path.GetDirectoryName(output);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(output, text, new UTF8Encoding(false));
        }
        Console.Write(text);
        return failures.Count == 0 ? 0 : 1;
    }

    private static void CheckVersions(string root, StringBuilder report, List<string> failures)
    {
        report.AppendLine("=== VERSIONED BINARIES ===");
        foreach (string fileName in VersionedBinaries)
        {
            string path = Path.Combine(root, fileName);
            if (!File.Exists(path))
            {
                Fail(report, failures, "Missing versioned binary: " + path);
                continue;
            }

            string version = FileVersionInfo.GetVersionInfo(path).FileVersion;
            report.AppendLine(fileName + " | version=" + version + " | bytes=" + new FileInfo(path).Length);
            if (!string.Equals(version, ExpectedVersion, StringComparison.Ordinal))
                Fail(report, failures, fileName + " version is " + version + ", expected " + ExpectedVersion);
        }
        report.AppendLine();
    }

    private static void CheckRuntimeConfigs(string root, StringBuilder report, List<string> failures)
    {
        report.AppendLine("=== DESKTOP RUNTIME CONFIGS ===");
        foreach (string fileName in RuntimeConfigs)
        {
            string path = Path.Combine(root, fileName);
            if (!File.Exists(path))
            {
                Fail(report, failures, "Missing runtime config: " + path);
                continue;
            }

            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            JsonElement runtimeOptions = document.RootElement.GetProperty("runtimeOptions");
            string tfm = runtimeOptions.TryGetProperty("tfm", out JsonElement tfmElement)
                ? tfmElement.GetString()
                : null;
            string startupHooks = ReadStartupHooks(runtimeOptions);
            bool startupDisabled = ReadBooleanProperty(runtimeOptions, "System.StartupHookProvider.IsSupported", true);
            report.AppendLine(fileName + " | tfm=" + (tfm ?? "<missing>") +
                " | STARTUP_HOOKS=" + (startupHooks ?? "<none>") +
                " | hookSupportDisabled=" + (!startupDisabled));

            if (tfm == null || !tfm.StartsWith("net10.0", StringComparison.Ordinal))
                Fail(report, failures, fileName + " does not target net10.0");
            if (!startupDisabled)
                Fail(report, failures, fileName + " explicitly disables startup hooks");
        }
        report.AppendLine();
    }

    private static void LoadModules(
        string root,
        List<ModuleContext> modules,
        StringBuilder report,
        List<string> failures)
    {
        report.AppendLine("=== VEEAM MANAGED ASSEMBLIES ===");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string path in Directory.GetFiles(root, "Veeam*.dll", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(
                    path,
                    new ReaderParameters
                    {
                        InMemory = true
                    });
                string name = assembly.Name.Name;
                if (!seen.Add(name))
                {
                    assembly.Dispose();
                    continue;
                }
                modules.Add(new ModuleContext { FileName = Path.GetFileName(path), Assembly = assembly });
            }
            catch (Exception ex)
            {
                report.AppendLine("SKIPPED: " + Path.GetFileName(path) + " | " + ex.GetType().Name);
            }
        }

        report.AppendLine("MANAGED VEEAM MODULES: " + modules.Count);
        report.AppendLine();
        if (modules.Count == 0)
            Fail(report, failures, "No managed Veeam assemblies could be read from " + root);
    }

    private static void CheckTargets(
        string root,
        List<ModuleContext> modules,
        StringBuilder report,
        List<string> failures)
    {
        report.AppendLine("=== HOOK DEPENDENCY TYPES ===");
        var located = new Dictionary<string, TypeDefinition>(StringComparer.Ordinal);
        foreach (TargetSpec target in Targets)
        {
            TypeDefinition definition = modules
                .SelectMany(module => module.Assembly.MainModule.GetTypes())
                .FirstOrDefault(type => type.FullName == target.FullName);
            if (definition == null)
            {
                Fail(report, failures, "Missing type: " + target.FullName);
                continue;
            }

            located[target.FullName] = definition;
            string actualAssembly = definition.Module.Assembly.Name.Name + ".dll";
            report.AppendLine("TYPE: " + target.FullName);
            report.AppendLine("  assembly=" + actualAssembly + " | public=" + definition.IsPublic +
                " | base=" + TypeName(definition.BaseType));

            if (!string.Equals(actualAssembly, target.Assembly, StringComparison.OrdinalIgnoreCase))
                Fail(report, failures, target.FullName + " moved from " + target.Assembly + " to " + actualAssembly);
            if (!definition.IsPublic)
                Fail(report, failures, target.FullName + " is no longer public");

            foreach (FieldSpec expected in target.Fields)
            {
                FieldDefinition field = definition.Fields.FirstOrDefault(item => item.Name == expected.Name);
                if (field == null)
                {
                    Fail(report, failures, target.FullName + " is missing field " + expected.Name);
                    continue;
                }

                report.AppendLine("  field=" + field.Name + ":" + TypeName(field.FieldType) +
                    " | private=" + field.IsPrivate);
                if (TypeName(field.FieldType) != expected.FieldType)
                    Fail(report, failures, target.FullName + "." + expected.Name + " type is " +
                        TypeName(field.FieldType) + ", expected " + expected.FieldType);
            }
        }

        CheckComboBoxInheritance(modules, located, report, failures);

        var sites = FindConstructionSites(modules);
        report.AppendLine();
        report.AppendLine("=== CONSTRUCTION SITES ===");
        foreach (TargetSpec target in Targets)
        {
            List<ConstructionSite> targetSites = sites
                .Where(site => site.TargetType == target.FullName)
                .OrderBy(site => site.Assembly, StringComparer.OrdinalIgnoreCase)
                .ThenBy(site => site.HostType, StringComparer.Ordinal)
                .ThenBy(site => site.HostMethod, StringComparer.Ordinal)
                .ToList();
            report.AppendLine("TYPE: " + target.FullName + " | newobjSites=" + targetSites.Count);
            foreach (ConstructionSite site in targetSites)
                report.AppendLine("  " + site.Assembly + " | " + site.HostType + "::" + site.HostMethod);

            if (!targetSites.Any(site =>
                    site.HostType.EndsWith(target.RequiredConstructionHost, StringComparison.Ordinal)))
            {
                Fail(report, failures, target.FullName + " is not constructed by expected host " +
                    target.RequiredConstructionHost);
            }
        }

        CheckAssemblyHash(root, Path.Combine("dist", "ChineseHook.dll"), report, failures);
        report.AppendLine();
    }

    private static void CheckComboBoxInheritance(
        List<ModuleContext> modules,
        Dictionary<string, TypeDefinition> located,
        StringBuilder report,
        List<string> failures)
    {
        var comboTypes = new[]
        {
            "Veeam.Backup.UI.Schedule.ScheduleComboBox",
            "Veeam.Backup.Common.DefComboBox"
        };
        var allTypes = modules
            .SelectMany(module => module.Assembly.MainModule.GetTypes())
            .Where(type => !string.IsNullOrEmpty(type.FullName))
            .GroupBy(type => type.FullName, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        report.AppendLine();
        report.AppendLine("=== COMBOBOX INHERITANCE ===");
        foreach (string typeName in comboTypes)
        {
            TypeDefinition definition;
            if (!located.TryGetValue(typeName, out definition))
                allTypes.TryGetValue(typeName, out definition);
            if (definition == null)
            {
                Fail(report, failures, "Missing ComboBox dependency type: " + typeName);
                continue;
            }

            var chain = new List<string>();
            TypeDefinition current = definition;
            bool isComboBox = false;
            while (current != null && chain.Count < 12)
            {
                chain.Add(current.FullName);
                if (current.FullName == "System.Windows.Forms.ComboBox")
                {
                    isComboBox = true;
                    break;
                }
                string baseName = current.BaseType?.FullName;
                if (baseName == "System.Windows.Forms.ComboBox")
                {
                    chain.Add(baseName);
                    isComboBox = true;
                    break;
                }
                current = baseName != null && allTypes.TryGetValue(baseName, out TypeDefinition baseType)
                    ? baseType
                    : null;
            }
            report.AppendLine(typeName + " | chain=" + string.Join(" -> ", chain));
            if (!isComboBox)
                Fail(report, failures, typeName + " no longer derives from System.Windows.Forms.ComboBox");
        }
    }

    private static List<ConstructionSite> FindConstructionSites(List<ModuleContext> modules)
    {
        var targetNames = new HashSet<string>(Targets.Select(target => target.FullName), StringComparer.Ordinal);
        var sites = new List<ConstructionSite>();
        foreach (ModuleContext module in modules)
        {
            foreach (TypeDefinition type in module.Assembly.MainModule.GetTypes())
            {
                foreach (MethodDefinition method in type.Methods)
                {
                    if (!method.HasBody) continue;
                    foreach (Instruction instruction in method.Body.Instructions)
                    {
                        if (instruction.OpCode.Code != Code.Newobj ||
                            instruction.Operand is not MethodReference constructor ||
                            !targetNames.Contains(constructor.DeclaringType.FullName))
                        {
                            continue;
                        }

                        sites.Add(new ConstructionSite
                        {
                            Assembly = module.FileName,
                            TargetType = constructor.DeclaringType.FullName,
                            HostType = type.FullName,
                            HostMethod = method.Name
                        });
                    }
                }
            }
        }
        return sites;
    }

    private static void CheckEntryPoints(
        string root,
        List<ModuleContext> modules,
        StringBuilder report,
        List<string> failures)
    {
        report.AppendLine("=== UI ENTRY POINTS ===");
        CheckEntryPoint(
            modules,
            "Veeam.Endpoint.Tray.dll",
            "Veeam.Endpoint.Tray.Program",
            "System.Windows.Application",
            report,
            failures);
        CheckEntryPoint(
            modules,
            "Veeam.EndPoint.Backup.dll",
            "Veeam.EndPoint.Backup.Program",
            "System.Windows.Forms.Application",
            report,
            failures);
        report.AppendLine();
    }

    private static void CheckEntryPoint(
        List<ModuleContext> modules,
        string assemblyName,
        string programType,
        string expectedApplicationType,
        StringBuilder report,
        List<string> failures)
    {
        ModuleContext module = modules.FirstOrDefault(item =>
            string.Equals(item.FileName, assemblyName, StringComparison.OrdinalIgnoreCase));
        MethodDefinition main = module?.Assembly.MainModule.GetTypes()
            .Where(type => type.FullName == programType)
            .SelectMany(type => type.Methods)
            .FirstOrDefault(method => method.Name == "Main" && method.HasBody);
        if (main == null)
        {
            Fail(report, failures, "Missing UI entry point: " + programType + "::Main");
            return;
        }

        var runCalls = main.Body.Instructions
            .Select(instruction => instruction.Operand)
            .OfType<MethodReference>()
            .Where(method => method.Name == "Run" &&
                method.DeclaringType.FullName.Contains("Application", StringComparison.Ordinal))
            .Select(method => method.DeclaringType.FullName + "::Run")
            .Distinct(StringComparer.Ordinal)
            .ToList();
        report.AppendLine(programType + "::Main | run=" +
            (runCalls.Count == 0 ? "<none>" : string.Join("; ", runCalls)));
        if (!runCalls.Any(call => call.StartsWith(expectedApplicationType + "::", StringComparison.Ordinal)))
            Fail(report, failures, programType + " no longer uses " + expectedApplicationType + "::Run");
    }

    private static void CheckHookAssembly(string root, StringBuilder report, List<string> failures)
    {
        string projectRoot = FindProjectRoot();
        string hookPath = projectRoot == null
            ? null
            : Path.Combine(projectRoot, "dist", "ChineseHook.dll");
        report.AppendLine("=== CHINESE HOOK ASSEMBLY ===");
        if (hookPath == null || !File.Exists(hookPath))
        {
            report.AppendLine("hook=<missing>");
            return;
        }

        using AssemblyDefinition hook = AssemblyDefinition.ReadAssembly(
            hookPath,
            new ReaderParameters { InMemory = true, ReadingMode = ReadingMode.Immediate });
        CustomAttribute framework = hook.CustomAttributes.FirstOrDefault(attribute =>
            attribute.AttributeType.FullName == "System.Runtime.Versioning.TargetFrameworkAttribute");
        string frameworkText = framework?.ConstructorArguments.Count > 0
            ? framework.ConstructorArguments[0].Value as string
            : null;
        string hash = HashFile(hookPath);
        report.AppendLine("path=" + hookPath);
        report.AppendLine("targetFramework=" + (frameworkText ?? "<missing>") + " | sha256=" + hash);
        if (frameworkText == null ||
            !frameworkText.StartsWith(".NETCoreApp,Version=v10.0", StringComparison.Ordinal))
        {
            Fail(report, failures, "ChineseHook.dll does not target .NET 10: " + frameworkText);
        }
        report.AppendLine();
    }

    private static void CheckRecoveryRuntimeConfig(string root, StringBuilder report, List<string> failures)
    {
        string path = Path.Combine(root, "Files", "x64", "Veeam.EndPoint.Recovery.runtimeconfig.json");
        report.AppendLine("=== RECOVERY RUNTIME CONFIG ===");
        if (!File.Exists(path))
        {
            Fail(report, failures, "Missing Recovery runtime config: " + path);
            report.AppendLine();
            return;
        }

        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        JsonElement runtimeOptions = document.RootElement.GetProperty("runtimeOptions");
        string tfm = runtimeOptions.TryGetProperty("tfm", out JsonElement tfmElement)
            ? tfmElement.GetString()
            : null;
        string startupHooks = ReadStartupHooks(runtimeOptions);
        report.AppendLine("path=" + path);
        report.AppendLine("tfm=" + (tfm ?? "<missing>") +
            " | includedFrameworks=" + ReadFrameworkNames(runtimeOptions) +
            " | STARTUP_HOOKS=" + (startupHooks ?? "<none>"));
        if (tfm == null || !tfm.StartsWith("net10.0", StringComparison.Ordinal))
            Fail(report, failures, "Recovery runtime config does not target net10.0");
        if (!runtimeOptions.TryGetProperty("includedFrameworks", out _))
            Fail(report, failures, "Recovery runtime config is no longer self-contained");
        report.AppendLine();
    }

    private static void CheckAssemblyHash(
        string root,
        string relativePath,
        StringBuilder report,
        List<string> failures)
    {
        string projectRoot = FindProjectRoot();
        if (projectRoot == null) return;
        string path = Path.Combine(projectRoot, relativePath);
        if (!File.Exists(path))
        {
            Fail(report, failures, "Missing generated Hook: " + path);
            return;
        }
        report.AppendLine("GENERATED HOOK: " + path + " | sha256=" + HashFile(path));
    }

    private static string ReadStartupHooks(JsonElement runtimeOptions)
    {
        if (!runtimeOptions.TryGetProperty("configProperties", out JsonElement properties) ||
            properties.ValueKind != JsonValueKind.Object ||
            !properties.TryGetProperty("STARTUP_HOOKS", out JsonElement hooks) ||
            hooks.ValueKind != JsonValueKind.String)
        {
            return null;
        }
        return hooks.GetString();
    }

    private static bool ReadBooleanProperty(JsonElement runtimeOptions, string name, bool defaultValue)
    {
        if (!runtimeOptions.TryGetProperty("configProperties", out JsonElement properties) ||
            properties.ValueKind != JsonValueKind.Object ||
            !properties.TryGetProperty(name, out JsonElement value))
        {
            return defaultValue;
        }
        return value.ValueKind == JsonValueKind.True
            || value.ValueKind == JsonValueKind.False && value.GetBoolean();
    }

    private static string ReadFrameworkNames(JsonElement runtimeOptions)
    {
        if (!runtimeOptions.TryGetProperty("includedFrameworks", out JsonElement frameworks) ||
            frameworks.ValueKind != JsonValueKind.Array)
        {
            return "<none>";
        }
        return string.Join(", ", frameworks.EnumerateArray()
            .Where(item => item.TryGetProperty("name", out _))
            .Select(item => item.GetProperty("name").GetString()));
    }

    private static string FindProjectRoot()
    {
        string current = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(current); i++)
        {
            if (Directory.Exists(Path.Combine(current, "src")) &&
                Directory.Exists(Path.Combine(current, "tools")))
            {
                return current;
            }
            current = Path.GetDirectoryName(current.TrimEnd(Path.DirectorySeparatorChar));
        }

        string cwd = Directory.GetCurrentDirectory();
        if (Directory.Exists(Path.Combine(cwd, "src")) &&
            Directory.Exists(Path.Combine(cwd, "tools")))
        {
            return cwd;
        }
        return null;
    }

    private static string HashFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string TypeName(TypeReference type)
    {
        return type == null ? "<none>" : type.FullName;
    }

    private static void Fail(StringBuilder report, List<string> failures, string message)
    {
        report.AppendLine("FAIL: " + message);
        failures.Add(message);
    }
}
