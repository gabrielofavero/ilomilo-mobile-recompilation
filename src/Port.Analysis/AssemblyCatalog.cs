using Mono.Cecil;

namespace Port.Analysis;

/// <summary>Resolves metadata exclusively against the supplied target and game assemblies.</summary>
public sealed class AssemblyCatalog : IAssemblyResolver
{
    private readonly Dictionary<string, AssemblyDefinition> assemblies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TypeDefinition> runtimeTypes = new(StringComparer.Ordinal);
    private readonly HashSet<string> ambiguousRuntimeTypes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AssemblyDefinition> runtimeAssemblies = new(StringComparer.OrdinalIgnoreCase);

    public AssemblyCatalog(IEnumerable<string> runtimePaths)
    {
        try
        {
            foreach (var path in runtimePaths)
            {
                var assembly = Read(path);
                if (assembly.Name.HasPublicKey)
                    runtimeAssemblies.Add(assembly.Name.Name, assembly);
                foreach (var type in assembly.MainModule.GetTypes())
                {
                    if (!runtimeTypes.TryAdd(type.FullName, type))
                        ambiguousRuntimeTypes.Add(type.FullName);
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public AssemblyDefinition Read(string path)
    {
        var assembly = AssemblyDefinition.ReadAssembly(path, new ReaderParameters
        {
            AssemblyResolver = this,
            InMemory = true
        });
        if (!assemblies.TryAdd(assembly.Name.FullName, assembly))
        {
            assembly.Dispose();
            throw new InvalidDataException($"Duplicate assembly identity: {assembly.Name.FullName}");
        }
        return assembly;
    }

    public TypeDefinition? FindRuntimeType(string name) =>
        ambiguousRuntimeTypes.Contains(name) ? null : runtimeTypes.GetValueOrDefault(name);

    public bool Contains(AssemblyNameReference name) => assemblies.ContainsKey(name.FullName);

    public TypeDefinition? FindType(TypeReference reference)
    {
        var type = reference.GetElementType();
        if (type is TypeDefinition definition)
            return definition;
        // CLI primitive element codes carry no assembly scope. Cecil supplies a
        // synthetic scope for these codes based on the module's core library.
        if (type.MetadataType is MetadataType.Void or MetadataType.Boolean or MetadataType.Char or
            MetadataType.SByte or MetadataType.Byte or MetadataType.Int16 or MetadataType.UInt16 or
            MetadataType.Int32 or MetadataType.UInt32 or MetadataType.Int64 or MetadataType.UInt64 or
            MetadataType.Single or MetadataType.Double or MetadataType.String or MetadataType.IntPtr or
            MetadataType.UIntPtr or MetadataType.Object or MetadataType.TypedByReference)
            return FindRuntimeType(type.FullName);

        return type.Scope switch
        {
            AssemblyNameReference name => FindType(name, type.FullName),
            ModuleDefinition module => module.GetType(type.FullName),
            _ => null
        };
    }

    public TypeDefinition? FindType(AssemblyNameReference name, string fullName)
    {
        var scopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (scopes.Add(name.FullName) && FindAssembly(name) is { } assembly)
        {
            var module = assembly.MainModule;
            var definition = module.GetType(fullName);
            if (definition is not null)
                return definition;

            // Nested exported types travel with the enclosing type's forwarding entry.
            var separator = fullName.IndexOf('/');
            var root = separator < 0 ? fullName : fullName[..separator];
            var forward = module.ExportedTypes.FirstOrDefault(t => t.IsForwarder && t.FullName == root);
            if (forward?.Scope is not AssemblyNameReference destination)
                break;
            name = destination;
        }
        return null;
    }

    private AssemblyDefinition? FindAssembly(AssemblyNameReference name)
    {
        if (assemblies.TryGetValue(name.FullName, out var exact))
            return exact;
        // The pinned framework targets .NET 8. A destination shared framework may
        // satisfy its older runtime references with the same signed assembly at v10.
        if (runtimeAssemblies.TryGetValue(name.Name, out var runtime) &&
            name.Version.Major >= 8 && name.Version <= runtime.Name.Version &&
            name.Culture == runtime.Name.Culture &&
            name.PublicKeyToken.AsSpan().SequenceEqual(runtime.Name.PublicKeyToken))
            return runtime;
        return null;
    }

    public AssemblyDefinition Resolve(AssemblyNameReference name) => Resolve(name, new ReaderParameters());

    public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters) =>
        FindAssembly(name) ?? throw new AssemblyResolutionException(name);

    public void Dispose()
    {
        foreach (var assembly in assemblies.Values)
            assembly.Dispose();
    }
}
