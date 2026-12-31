using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class RecoveryStartupContextInspector
{
    private const string StartupType = "Veeam.EndPoint.CWimAdditionalFile";
    private const string StartupGetter = "get_Startup";
    private const string StartupField = "<Startup>k__BackingField";
    private const string CollectorSimpleName = "CBootFilesCollector";
    private static readonly string[] PathSemanticsTypes =
    {
        "Veeam.EndPoint.CDependencyFilesSearcher",
        "Veeam.EndPoint.CLibrary",
        "Veeam.EndPoint.JsonDependencyContainer",
        "Veeam.EndPoint.CPackage",
        "Veeam.EndPoint.CTarget",
        "Veeam.EndPoint.SDependencyPackageLocationProvider",
        "Veeam.EndPoint.CWimAdditionalFile",
        "Veeam.EndPoint.CCopyAdditionalFilesAction",
        "Veeam.EndPoint.CManualPublishAction"
    };

    private sealed class ModuleScan
    {
        internal string Path;
        internal string AssemblyName;
        internal int TypeCount;
        internal int MethodCount;
        internal int StartupConsumers;
    }

    private sealed class ConsumerHit
    {
        internal string Assembly;
        internal string AssemblyPath;
        internal string Type;
        internal string Method;
        internal string MethodKey;
        internal string IL;
    }

    private sealed class LambdaHit
    {
        internal string Assembly;
        internal string AssemblyPath;
        internal string Type;
        internal string Method;
        internal string MethodKey;
        internal string OuterType;
        internal string ParentMethod;
        internal string ParentMethodKey;
        internal string IL;
        internal List<string> Fields = new List<string>();
    }

    private sealed class TypeHit
    {
        internal string Kind;
        internal string Assembly;
        internal string AssemblyPath;
        internal string FullName;
    }

    private sealed class CallerHit
    {
        internal string TargetKey;
        internal string Assembly;
        internal string AssemblyPath;
        internal string Type;
        internal string Method;
        internal string MethodKey;
        internal string IL;
    }

    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine(
                "Usage: RecoveryStartupContextInspector.exe <VeeamRoot> <OutputReport>");
            return 2;
        }

        string root = Path.GetFullPath(args[0]);
        string outputPath = Path.GetFullPath(args[1]);
        if (!Directory.Exists(root))
        {
            Console.Error.WriteLine("ERROR: Veeam directory not found: " + root);
            return 2;
        }

        string[] files = Directory.GetFiles(root, "*.dll", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        var scans = new List<ModuleScan>();
        var consumers = new List<ConsumerHit>();
        var lambdas = new List<LambdaHit>();
        var typeHits = new List<TypeHit>();
        var collectorTypes = new List<TypeHit>();
        var skipped = new List<string>();

        foreach (string file in files)
        {
            try
            {
                using (ModuleDefinition module = ModuleDefinition.ReadModule(
                    file, new ReaderParameters { ReadingMode = ReadingMode.Immediate }))
                {
                    var scan = new ModuleScan
                    {
                        Path = file,
                        AssemblyName = module.Assembly == null
                            ? Path.GetFileNameWithoutExtension(file)
                            : module.Assembly.Name.Name
                    };
                    scans.Add(scan);

                    var types = AllTypes(module.Types).ToList();
                    scan.TypeCount = types.Count;

                    foreach (TypeReference typeRef in module.GetTypeReferences())
                    {
                        if (IsCollectorCandidate(typeRef.Name))
                        {
                            typeHits.Add(new TypeHit
                            {
                                Kind = "TypeReference",
                                Assembly = scan.AssemblyName,
                                AssemblyPath = file,
                                FullName = typeRef.FullName
                            });
                        }
                    }

                    foreach (TypeDefinition type in types)
                    {
                        if (IsCollectorCandidate(type.Name))
                        {
                            var hit = new TypeHit
                            {
                                Kind = "TypeDefinition",
                                Assembly = scan.AssemblyName,
                                AssemblyPath = file,
                                FullName = type.FullName
                            };
                            typeHits.Add(hit);
                            if (type.Name == CollectorSimpleName ||
                                type.FullName.EndsWith("." + CollectorSimpleName, StringComparison.Ordinal))
                                collectorTypes.Add(hit);
                        }

                        foreach (MethodDefinition method in type.Methods)
                        {
                            scan.MethodCount++;
                            if (!method.HasBody) continue;

                            bool referencesStartup = false;
                            foreach (Instruction instruction in method.Body.Instructions)
                            {
                                if (ReferencesStartup(instruction))
                                {
                                    referencesStartup = true;
                                    break;
                                }
                            }

                            if (referencesStartup)
                            {
                                scan.StartupConsumers++;
                                consumers.Add(new ConsumerHit
                                {
                                    Assembly = scan.AssemblyName,
                                    AssemblyPath = file,
                                    Type = type.FullName,
                                    Method = method.Name,
                                    MethodKey = MethodKey(method),
                                    IL = RenderIL(method, -1, -1)
                                });
                            }

                            if (IsTargetLambda(method))
                            {
                                TypeDefinition outer = OuterType(type);
                                MethodDefinition parent = FindParentMethod(outer, method);
                                lambdas.Add(new LambdaHit
                                {
                                    Assembly = scan.AssemblyName,
                                    AssemblyPath = file,
                                    Type = type.FullName,
                                    Method = method.Name,
                                    MethodKey = MethodKey(method),
                                    OuterType = outer == null ? "<not found>" : outer.FullName,
                                    ParentMethod = parent == null ? "<not found>" : parent.FullName,
                                    ParentMethodKey = parent == null ? "" : MethodKey(parent),
                                    IL = RenderIL(method, -1, -1),
                                    Fields = type.Fields.Select(
                                        field => field.FieldType.FullName + " " + field.Name).ToList()
                                });
                            }
                        }
                    }
                }
            }
            catch (BadImageFormatException)
            {
                skipped.Add(RelativePath(root, file) + " | native or invalid PE");
            }
            catch (Exception ex)
            {
                skipped.Add(RelativePath(root, file) + " | " +
                    ex.GetType().Name + ": " + ex.Message);
            }
        }

        var targetKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (LambdaHit lambda in lambdas)
        {
            targetKeys.Add(lambda.MethodKey);
            if (lambda.ParentMethodKey.Length > 0) targetKeys.Add(lambda.ParentMethodKey);
        }
        foreach (ConsumerHit consumer in consumers)
            targetKeys.Add(consumer.MethodKey);

        var callers = FindCallers(root, files, targetKeys, skipped);

        var report = new StringBuilder();
        report.AppendLine("RECOVERY STARTUP CONTEXT ANALYSIS");
        report.AppendLine("ROOT: " + root);
        report.AppendLine("MODE: STATIC MONO.CECIL METADATA/IL ANALYSIS");
        report.AppendLine("ASSEMBLIES LOADED OR EXECUTED: NO");
        report.AppendLine("DLL FILES DISCOVERED: " + files.Length);
        report.AppendLine("MANAGED MODULES SCANNED: " + scans.Count);
        report.AppendLine("NON-MANAGED OR SKIPPED: " + skipped.Count);
        report.AppendLine();

        report.AppendLine("=== MODULE SUMMARY ===");
        foreach (ModuleScan scan in scans)
        {
            report.AppendLine(string.Format(
                "{0} | types={1} methods={2} startupConsumers={3}",
                RelativePath(root, scan.Path), scan.TypeCount, scan.MethodCount,
                scan.StartupConsumers));
        }

        report.AppendLine();
        report.AppendLine("=== STARTUP PROPERTY CONSUMERS ===");
        report.AppendLine("Methods: " + consumers.Count);
        foreach (ConsumerHit consumer in consumers)
        {
            report.AppendLine();
            report.AppendLine("CONSUMER: " + consumer.Type + "." + consumer.Method);
            report.AppendLine("ASSEMBLY: " + consumer.Assembly);
            report.AppendLine("PATH: " + consumer.AssemblyPath);
            report.AppendLine(consumer.IL);
        }

        report.AppendLine();
        report.AppendLine("=== LAMBDA PARENT CONTEXT ===");
        report.AppendLine("Matching compiler lambdas: " + lambdas.Count);
        foreach (LambdaHit lambda in lambdas)
        {
            report.AppendLine();
            report.AppendLine("LAMBDA: " + lambda.Type + "." + lambda.Method);
            report.AppendLine("ASSEMBLY: " + lambda.Assembly);
            report.AppendLine("PATH: " + lambda.AssemblyPath);
            report.AppendLine("OUTER TYPE: " + lambda.OuterType);
            report.AppendLine("PARENT METHOD: " + lambda.ParentMethod);
            report.AppendLine("CLOSURE FIELDS:");
            if (lambda.Fields.Count == 0) report.AppendLine("  <none>");
            else foreach (string field in lambda.Fields) report.AppendLine("  " + field);
            report.AppendLine("LAMBDA IL:");
            report.AppendLine(lambda.IL);

            if (lambda.ParentMethodKey.Length > 0)
            {
                report.AppendLine();
                report.AppendLine("PARENT METHOD IL: " + lambda.ParentMethod);
                report.AppendLine(RenderMethodAtPath(lambda.AssemblyPath, lambda.ParentMethodKey, -1, -1));
                report.AppendLine();
                report.AppendLine("LAMBDA BINDING WINDOWS IN PARENT:");
                report.AppendLine(RenderReferenceWindows(
                    lambda.AssemblyPath, lambda.ParentMethodKey, lambda.MethodKey, 8));
            }
        }

        report.AppendLine();
        report.AppendLine("=== CALLERS OF LAMBDA OR PARENT METHODS ===");
        foreach (string targetKey in targetKeys.OrderBy(value => value, StringComparer.Ordinal))
        {
            var targetCallers = callers
                .Where(hit => hit.TargetKey == targetKey)
                .OrderBy(hit => hit.Assembly, StringComparer.OrdinalIgnoreCase)
                .ThenBy(hit => hit.MethodKey, StringComparer.Ordinal)
                .ToList();
            report.AppendLine();
            report.AppendLine("TARGET: " + targetKey);
            report.AppendLine("DIRECT CALLERS: " + targetCallers.Count);
            foreach (CallerHit caller in targetCallers)
            {
                report.AppendLine();
                report.AppendLine("CALLER: " + caller.Type + "." + caller.Method);
                report.AppendLine("ASSEMBLY: " + caller.Assembly);
                report.AppendLine("PATH: " + caller.AssemblyPath);
                report.AppendLine(caller.IL);
            }
        }

        report.AppendLine();
        report.AppendLine("=== CBOOTFILESCOLLECTOR SEARCH ===");
        report.AppendLine("Exact type definitions: " + collectorTypes.Count);
        foreach (TypeHit hit in collectorTypes)
        {
            report.AppendLine();
            report.AppendLine("TYPE DEFINITION: " + hit.FullName);
            report.AppendLine("ASSEMBLY: " + hit.Assembly);
            report.AppendLine("PATH: " + hit.AssemblyPath);
            report.AppendLine(RenderAllTypeMethods(hit.AssemblyPath, hit.FullName));
        }

        report.AppendLine();
        report.AppendLine("All collector-related definitions and references: " + typeHits.Count);
        foreach (TypeHit hit in typeHits
            .OrderBy(item => item.Assembly, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.FullName, StringComparer.Ordinal))
        {
            report.AppendLine(string.Format(
                "{0} | {1} | {2} | {3}",
                hit.Kind, hit.Assembly, hit.FullName, hit.AssemblyPath));
        }
        if (typeHits.Count == 0)
            report.AppendLine("NO TYPE DEFINITION OR TYPE REFERENCE FOUND.");

        report.AppendLine();
        report.AppendLine("=== RECOVERY PUBLISH PATH SEMANTICS ===");
        foreach (string typeName in PathSemanticsTypes)
        {
            var definitions = FindTypeDefinitions(scans, typeName);
            report.AppendLine();
            report.AppendLine("TYPE QUERY: " + typeName);
            report.AppendLine("DEFINITIONS: " + definitions.Count);
            foreach (TypeHit definition in definitions)
            {
                report.AppendLine("ASSEMBLY: " + definition.Assembly);
                report.AppendLine("PATH: " + definition.AssemblyPath);
                report.AppendLine(RenderAllTypeMethods(
                    definition.AssemblyPath, definition.FullName));
            }
        }

        report.AppendLine();
        report.AppendLine("=== SKIPPED FILES ===");
        if (skipped.Count == 0) report.AppendLine("<none>");
        else foreach (string item in skipped) report.AppendLine(item);

        report.AppendLine();
        report.AppendLine("=== ANALYSIS COMPLETE ===");

        string directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(outputPath, report.ToString(), new UTF8Encoding(false));
        Console.WriteLine("Report: " + outputPath);
        Console.WriteLine("Managed modules: " + scans.Count);
        Console.WriteLine("Startup consumers: " + consumers.Count);
        Console.WriteLine("Matching lambdas: " + lambdas.Count);
        Console.WriteLine("Collector type definitions: " + collectorTypes.Count);
        Console.WriteLine("Collector-related type hits: " + typeHits.Count);
        return 0;
    }

    private static List<CallerHit> FindCallers(
        string root, string[] files, HashSet<string> targetKeys, List<string> skipped)
    {
        var result = new List<CallerHit>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (string file in files)
        {
            try
            {
                using (ModuleDefinition module = ModuleDefinition.ReadModule(
                    file, new ReaderParameters { ReadingMode = ReadingMode.Immediate }))
                {
                    string assemblyName = module.Assembly == null
                        ? Path.GetFileNameWithoutExtension(file)
                        : module.Assembly.Name.Name;
                    foreach (TypeDefinition type in AllTypes(module.Types))
                    {
                        foreach (MethodDefinition method in type.Methods)
                        {
                            if (!method.HasBody) continue;
                            var referencedTargets = new HashSet<string>(StringComparer.Ordinal);
                            foreach (Instruction instruction in method.Body.Instructions)
                            {
                                MethodReference reference = MethodOperand(instruction);
                                if (reference == null) continue;
                                string key = MethodKey(reference);
                                if (targetKeys.Contains(key)) referencedTargets.Add(key);
                            }

                            foreach (string targetKey in referencedTargets)
                            {
                                string dedupe = targetKey + "\n" + file + "\n" + MethodKey(method);
                                if (!seen.Add(dedupe)) continue;
                                result.Add(new CallerHit
                                {
                                    TargetKey = targetKey,
                                    Assembly = assemblyName,
                                    AssemblyPath = file,
                                    Type = type.FullName,
                                    Method = method.Name,
                                    MethodKey = MethodKey(method),
                                    IL = RenderIL(method, -1, -1)
                                });
                            }
                        }
                    }
                }
            }
            catch (BadImageFormatException)
            {
                if (!skipped.Any(item => item.StartsWith(RelativePath(root, file) + " |", StringComparison.Ordinal)))
                    skipped.Add(RelativePath(root, file) + " | native or invalid PE");
            }
            catch (Exception ex)
            {
                if (!skipped.Any(item => item.StartsWith(RelativePath(root, file) + " |", StringComparison.Ordinal)))
                    skipped.Add(RelativePath(root, file) + " | " +
                        ex.GetType().Name + ": " + ex.Message);
            }
        }
        return result;
    }

    private static List<TypeHit> FindTypeDefinitions(
        IEnumerable<ModuleScan> scans, string typeFullName)
    {
        var result = new List<TypeHit>();
        foreach (ModuleScan scan in scans)
        {
            try
            {
                using (ModuleDefinition module = ModuleDefinition.ReadModule(
                    scan.Path, new ReaderParameters { ReadingMode = ReadingMode.Immediate }))
                {
                    foreach (TypeDefinition type in AllTypes(module.Types))
                    {
                        if (!string.Equals(
                            type.FullName, typeFullName, StringComparison.Ordinal))
                            continue;
                        result.Add(new TypeHit
                        {
                            Kind = "TypeDefinition",
                            Assembly = scan.AssemblyName,
                            AssemblyPath = scan.Path,
                            FullName = type.FullName
                        });
                    }
                }
            }
            catch
            {
                // The primary scan already records unreadable modules.
            }
        }
        return result;
    }

    private static string RenderAllTypeMethods(string path, string typeFullName)
    {
        try
        {
            using (ModuleDefinition module = ModuleDefinition.ReadModule(
                path, new ReaderParameters { ReadingMode = ReadingMode.Immediate }))
            {
                TypeDefinition type = AllTypes(module.Types)
                    .FirstOrDefault(item => item.FullName == typeFullName);
                if (type == null) return "<type could not be reopened>";
                var output = new StringBuilder();
                foreach (MethodDefinition method in type.Methods)
                {
                    output.AppendLine();
                    output.AppendLine("METHOD: " + method.FullName);
                    output.AppendLine(RenderIL(method, -1, -1));
                }
                return output.ToString();
            }
        }
        catch (Exception ex)
        {
            return "<error: " + ex.GetType().Name + ": " + ex.Message + ">";
        }
    }

    private static string RenderMethodAtPath(
        string path, string methodKey, int start, int end)
    {
        try
        {
            using (ModuleDefinition module = ModuleDefinition.ReadModule(
                path, new ReaderParameters { ReadingMode = ReadingMode.Immediate }))
            {
                MethodDefinition method = AllTypes(module.Types)
                    .SelectMany(type => type.Methods)
                    .FirstOrDefault(item => MethodKey(item) == methodKey);
                if (method == null) return "<method could not be reopened>";
                return RenderIL(method, start, end);
            }
        }
        catch (Exception ex)
        {
            return "<error: " + ex.GetType().Name + ": " + ex.Message + ">";
        }
    }

    private static string RenderReferenceWindows(
        string path, string methodKey, string referencedMethodKey, int radius)
    {
        try
        {
            using (ModuleDefinition module = ModuleDefinition.ReadModule(
                path, new ReaderParameters { ReadingMode = ReadingMode.Immediate }))
            {
                MethodDefinition method = AllTypes(module.Types)
                    .SelectMany(type => type.Methods)
                    .FirstOrDefault(item => MethodKey(item) == methodKey);
                if (method == null || !method.HasBody) return "<method could not be reopened>";

                var output = new StringBuilder();
                var instructions = method.Body.Instructions;
                for (int i = 0; i < instructions.Count; i++)
                {
                    MethodReference operand = MethodOperand(instructions[i]);
                    if (operand == null || MethodKey(operand) != referencedMethodKey) continue;
                    output.AppendLine("WINDOW AROUND IL_" +
                        instructions[i].Offset.ToString("X4") + ":");
                    int first = Math.Max(0, i - radius);
                    int last = Math.Min(instructions.Count - 1, i + radius);
                    output.AppendLine(RenderIL(method, first, last));
                }
                return output.Length == 0 ? "<no reference window found>" : output.ToString();
            }
        }
        catch (Exception ex)
        {
            return "<error: " + ex.GetType().Name + ": " + ex.Message + ">";
        }
    }

    private static string RenderIL(MethodDefinition method, int start, int end)
    {
        if (method == null || !method.HasBody) return "  <no method body>";
        var instructions = method.Body.Instructions;
        if (instructions.Count == 0) return "  <empty method body>";
        int first = start < 0 ? 0 : Math.Max(0, start);
        int last = end < 0 ? instructions.Count - 1 : Math.Min(instructions.Count - 1, end);
        var output = new StringBuilder();
        for (int i = first; i <= last; i++)
            output.AppendLine("  IL_" + instructions[i].Offset.ToString("X4") + ": " +
                instructions[i].ToString());
        return output.ToString();
    }

    private static bool ReferencesStartup(Instruction instruction)
    {
        MethodReference method = MethodOperand(instruction);
        if (method != null &&
            method.DeclaringType != null &&
            method.DeclaringType.FullName == StartupType &&
            method.Name == StartupGetter)
            return true;

        FieldReference field = instruction.Operand as FieldReference;
        return field != null &&
            field.DeclaringType != null &&
            field.DeclaringType.FullName == StartupType &&
            field.Name == StartupField;
    }

    private static bool IsTargetLambda(MethodDefinition method)
    {
        return method.DeclaringType != null &&
            method.DeclaringType.Name == "<>c" &&
            method.Name.StartsWith("<Do>b__", StringComparison.Ordinal);
    }

    private static bool IsCollectorCandidate(string name)
    {
        if (name == CollectorSimpleName) return true;
        return name.IndexOf("Boot", StringComparison.OrdinalIgnoreCase) >= 0 &&
            name.IndexOf("Collector", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static TypeDefinition OuterType(TypeDefinition type)
    {
        TypeDefinition current = type;
        while (current.DeclaringType != null) current = current.DeclaringType;
        return current;
    }

    private static MethodDefinition FindParentMethod(TypeDefinition outer, MethodDefinition lambda)
    {
        if (outer == null) return null;
        string name = lambda.Name;
        int first = name.IndexOf('<');
        int last = first < 0 ? -1 : name.IndexOf('>', first + 1);
        if (first < 0 || last <= first) return null;
        string parentName = name.Substring(first + 1, last - first - 1);
        return outer.Methods.FirstOrDefault(method => method.Name == parentName);
    }

    private static MethodReference MethodOperand(Instruction instruction)
    {
        MethodReference reference = instruction.Operand as MethodReference;
        if (reference != null) return reference;
        MethodSpecification specification = instruction.Operand as MethodSpecification;
        return specification == null ? null : specification.ElementMethod;
    }

    private static string MethodKey(MethodReference method)
    {
        if (method == null) return "<null>";
        string owner = method.DeclaringType == null ? "<no-type>" : method.DeclaringType.FullName;
        return owner + "::" + method.Name;
    }

    private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> types)
    {
        foreach (TypeDefinition type in types)
        {
            yield return type;
            foreach (TypeDefinition nested in AllTypes(type.NestedTypes))
                yield return nested;
        }
    }

    private static string RelativePath(string root, string path)
    {
        string prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? path.Substring(prefix.Length)
            : path;
    }
}
