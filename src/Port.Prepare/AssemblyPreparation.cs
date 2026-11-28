using System.Security.Cryptography;
using Mono.Cecil;
using Port.Analysis;

namespace Port.Prepare;

public sealed record ReaderType(string Name, string Family);
public sealed record ReaderBinding(ReaderType Source, string? Identity);
public sealed record PreparationReport(AbiIssue[] Issues, RuntimeCandidate[] RuntimeCandidates,
    ReaderBinding[] ReaderBindings, AppliedPatch[] AppliedPatches);

public static class AssemblyPreparation
{
    public static PreparationReport Run(string original, string prepared, string[] assemblyPaths,
        string frameworkPath, string[] runtimePaths, string bridgePath, ReaderType[] readerTypes,
        PatchPlan? patchPlan, string? platform = null)
    {
        var targetPaths = new[] { frameworkPath, bridgePath }.Concat(runtimePaths).ToArray();
        var originalManifests = new Dictionary<string, string[]>(StringComparer.Ordinal);
        AppliedPatch[] applied = [];
        if (patchPlan is not null)
        {
            if (patchPlan.SchemaVersion != 1)
                throw new InvalidDataException($"Unsupported call patch schema: {patchPlan.SchemaVersion}");
            using var source = new AssemblyCatalog(targetPaths);
            var bridgeType = source.FindRuntimeType("Port.Bridge.FrameworkCompatibility");
            if (bridgeType?.Module.Assembly.Name.Name != "Port.Bridge")
                throw new InvalidDataException("The supplied target bridge has no framework compatibility implementation.");
            var friendConstructor = source.FindRuntimeType("System.Runtime.CompilerServices.InternalsVisibleToAttribute")?
                .Methods.SingleOrDefault(method => method.IsConstructor && method.Parameters.Count == 1 &&
                    method.Parameters[0].ParameterType.FullName == "System.String")
                ?? throw new InvalidDataException("The target runtime has no InternalsVisibleToAttribute.");
            var patches = new GuardedCallPatches(patchPlan, bridgeType.Module.Assembly, friendConstructor, platform);
            var originalAssemblies = assemblyPaths.Select(path =>
                source.Read(Join(original, path))).ToArray();
            foreach (var (assembly, relativePath) in originalAssemblies.Zip(assemblyPaths))
            {
                originalManifests.Add(relativePath, Manifest(assembly));
                patches.Apply(Join(original, relativePath), relativePath, assembly.MainModule);
            }
            applied = patches.Complete();
            foreach (var (assembly, relativePath) in originalAssemblies.Zip(assemblyPaths))
                Retarget(assembly, Join(prepared, relativePath), source);
        }

        using var target = new AssemblyCatalog(targetPaths);
        var outputs = assemblyPaths.Select(path => target.Read(Join(prepared, path))).ToArray();
        var abi = new AbiValidator(target);
        foreach (var (assembly, relativePath) in outputs.Zip(assemblyPaths))
        {
            if (patchPlan is not null && !originalManifests[relativePath].SequenceEqual(Manifest(assembly)))
                throw new InvalidDataException($"Retargeting changed assembly identity or embedded resources: {relativePath}");
            abi.Check(Join(prepared, relativePath), relativePath, assembly);
        }
        var readerBindings = readerTypes.Select(r => new ReaderBinding(r,
            BindReader(target, outputs, r)?.Module.Assembly.Name.FullName)).ToArray();
        return new(abi.Issues.ToArray(), abi.Runtime.ToArray(), readerBindings, applied);
    }

    private static string[] Manifest(AssemblyDefinition assembly)
    {
        var resources = assembly.MainModule.Resources.OfType<EmbeddedResource>().Select(resource =>
        {
            using var stream = resource.GetResourceStream();
            return $"{resource.Name}:{resource.Attributes}:{Convert.ToHexString(SHA256.HashData(stream))}";
        });
        return [assembly.Name.FullName, .. resources.Order(StringComparer.Ordinal)];
    }

    private static TypeDefinition? BindReader(AssemblyCatalog target, AssemblyDefinition[] game, ReaderType reader)
    {
        var name = reader.Name.Replace('+', '/');
        if (reader.Family is "framework" or "runtime")
        {
            var type = target.FindRuntimeType(name);
            return reader.Family == "runtime" || type?.Module.Assembly.Name.Name == "MonoGame.Framework" ? type : null;
        }

        return game.SingleOrDefault(a => a.Name.Name == reader.Family)?.MainModule.GetType(name);
    }

    private static void Retarget(AssemblyDefinition assembly, string output, AssemblyCatalog target)
    {
        var module = assembly.MainModule;
        if (assembly.Name.HasPublicKey || module.Attributes.HasFlag(ModuleAttributes.StrongNameSigned) ||
            assembly.Modules.Count != 1 || !module.Attributes.HasFlag(ModuleAttributes.ILOnly))
            throw new InvalidDataException($"Unsupported signed, mixed-mode or multi-module assembly: {assembly.Name.Name}");

        var originalScopes = module.AssemblyReferences.ToArray();
        var types = module.GetTypeReferences().ToArray();
        foreach (var type in types.Where(t => t.DeclaringType is null && t.Scope is AssemblyNameReference))
        {
            var scope = (AssemblyNameReference)type.Scope;
            if (!IsLegacyFramework(scope.Name))
                continue;
            var destination = target.FindRuntimeType(type.FullName);
            if (destination is null || !CanRetarget(scope, destination))
                continue;
            var name = destination.Module.Assembly.Name;
            var reference = module.AssemblyReferences.FirstOrDefault(r => r.FullName == name.FullName);
            if (reference is null)
            {
                reference = AssemblyNameReference.Parse(name.FullName);
                module.AssemblyReferences.Add(reference);
            }
            type.Scope = reference;
        }

        foreach (var scope in originalScopes.Where(s => IsLegacyFramework(s.Name)))
            if (!types.Any(t => ReferenceEquals(t.Scope, scope)) &&
                !module.ExportedTypes.Any(t => ReferenceEquals(t.Scope, scope)) &&
                !module.Resources.OfType<AssemblyLinkedResource>().Any(r => ReferenceEquals(r.Assembly, scope)))
                module.AssemblyReferences.Remove(scope);

        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        assembly.Write(output, new WriterParameters { DeterministicMvid = true, Timestamp = 0 });
    }

    private static bool IsXna(string name) =>
        name == "Microsoft.Xna.Framework" || name.StartsWith("Microsoft.Xna.Framework.", StringComparison.Ordinal);
    private static bool IsLegacyFramework(string name) =>
        IsXna(name) || name is "mscorlib" or "System" or "System.Core" or "Microsoft.Phone" or "Microsoft.Devices.Sensors";

    private static bool CanRetarget(AssemblyNameReference scope, TypeDefinition destination)
    {
        var assembly = destination.Module.Assembly.Name.Name;
        return scope.FullName switch
        {
            "Microsoft.Phone, Version=7.0.0.0, Culture=neutral, PublicKeyToken=24eec0d8c86cda1e" =>
                assembly == "Port.Bridge" && destination.Namespace is "Microsoft.Phone.Shell" or "Microsoft.Phone.Tasks",
            "Microsoft.Devices.Sensors, Version=7.0.0.0, Culture=neutral, PublicKeyToken=24eec0d8c86cda1e" =>
                assembly == "Port.Bridge" && destination.Namespace == "Microsoft.Devices.Sensors",
            "Microsoft.Xna.Framework.Game, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553" or
            "Microsoft.Xna.Framework.GamerServices, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553" =>
                assembly == "MonoGame.Framework" ||
                (assembly == "Port.Bridge" && destination.Namespace == "Microsoft.Xna.Framework.GamerServices"),
            _ => IsXna(scope.Name) ? assembly == "MonoGame.Framework" :
                scope.Name is "mscorlib" or "System" or "System.Core" && assembly is not ("MonoGame.Framework" or "Port.Bridge")
        };
    }

    private static string Join(string root, string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
}
