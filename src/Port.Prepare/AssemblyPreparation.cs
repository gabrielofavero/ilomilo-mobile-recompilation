using System.Security.Cryptography;
using Mono.Cecil;
using Port.Analysis;

namespace Port.Prepare;

public sealed record ReaderType(string Name, string Family);
public sealed record ReaderBinding(ReaderType Source, string? Identity);
public sealed record PreparationReport(AbiIssue[] Issues, RuntimeCandidate[] RuntimeCandidates, ReaderBinding[] ReaderBindings);

public static class AssemblyPreparation
{
    public static PreparationReport Run(string original, string prepared, string[] assemblyPaths,
        string frameworkPath, string[] runtimePaths, ReaderType[] readerTypes, bool rewrite)
    {
        var originalManifests = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (rewrite)
        {
            using var source = new AssemblyCatalog([frameworkPath, .. runtimePaths]);
            var originalAssemblies = assemblyPaths.Select(path =>
                source.Read(Join(original, path))).ToArray();
            foreach (var (assembly, relativePath) in originalAssemblies.Zip(assemblyPaths))
            {
                originalManifests.Add(relativePath, Manifest(assembly));
                Retarget(assembly, Join(prepared, relativePath), source);
            }
        }

        using var target = new AssemblyCatalog([frameworkPath, .. runtimePaths]);
        var outputs = assemblyPaths.Select(path => target.Read(Join(prepared, path))).ToArray();
        var abi = new AbiValidator(target);
        foreach (var (assembly, relativePath) in outputs.Zip(assemblyPaths))
        {
            if (rewrite && !originalManifests[relativePath].SequenceEqual(Manifest(assembly)))
                throw new InvalidDataException($"Retargeting changed assembly identity or embedded resources: {relativePath}");
            abi.Check(Join(prepared, relativePath), relativePath, assembly);
        }
        var readerBindings = readerTypes.Select(r => new ReaderBinding(r,
            BindReader(target, outputs, r)?.Module.Assembly.Name.FullName)).ToArray();
        return new(abi.Issues.ToArray(), abi.Runtime.ToArray(), readerBindings);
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
            if (destination is null ||
                (IsXna(scope.Name) != (destination.Module.Assembly.Name.Name == "MonoGame.Framework")))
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
    private static bool IsLegacyFramework(string name) => IsXna(name) || name is "mscorlib" or "System" or "System.Core";
    private static string Join(string root, string path) => Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
}
