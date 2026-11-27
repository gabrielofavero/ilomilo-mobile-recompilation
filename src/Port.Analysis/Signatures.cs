using Mono.Cecil;

namespace Port.Analysis;

internal sealed class Signatures(AssemblyCatalog catalog)
{
    public string Method(IMethodSignature method, int arity, string[]? arguments = null) =>
        $"{Type(method.ReturnType, arguments)} ({string.Join(", ", method.Parameters.Select(p => Type(p.ParameterType, arguments)))}) " +
        $"[generic:{arity}; convention:{method.CallingConvention}; this:{method.HasThis}; explicitThis:{method.ExplicitThis}]";

    public string Type(TypeReference type, string[]? arguments = null)
    {
        string Key(TypeReference part) => Type(part, arguments);
        return type switch
        {
            GenericParameter { Type: GenericParameterType.Method } parameter => $"!!{parameter.Position}",
            GenericParameter parameter => arguments is not null && parameter.Position >= 0 && parameter.Position < arguments.Length
                ? arguments[parameter.Position] : $"!{parameter.Position}",
            GenericInstanceType generic => $"{Key(generic.ElementType)}<{string.Join(", ", generic.GenericArguments.Select(Key))}>",
            ArrayType { IsVector: true } array => $"{Key(array.ElementType)}[]",
            ArrayType array => $"{Key(array.ElementType)}[{string.Join(",", array.Dimensions.Select(d => $"{d.LowerBound}...{d.UpperBound}"))}]",
            ByReferenceType reference => $"{Key(reference.ElementType)}&",
            PointerType pointer => $"{Key(pointer.ElementType)}*",
            RequiredModifierType modifier => $"modreq({Key(modifier.ModifierType)}) {Key(modifier.ElementType)}",
            OptionalModifierType modifier => $"modopt({Key(modifier.ModifierType)}) {Key(modifier.ElementType)}",
            PinnedType pinned => $"pinned {Key(pinned.ElementType)}",
            SentinelType sentinel => $"sentinel {Key(sentinel.ElementType)}",
            FunctionPointerType function => $"fnptr {Method(function, 0, arguments)}",
            _ => NamedType(type)
        };
    }

    private string NamedType(TypeReference type)
    {
        var definition = catalog.FindType(type);
        var identity = definition?.Module.Assembly.Name.FullName ?? Scope(type);
        return $"{((definition?.IsValueType ?? type.IsValueType) ? "valuetype" : "class")} [{identity}]{type.FullName}";
    }

    public static string Scope(TypeReference type) => type.Scope switch
    {
        AssemblyNameReference name => name.FullName,
        ModuleDefinition module => module.Assembly.Name.FullName,
        _ => type.Scope?.Name ?? "<no scope>"
    };
}
