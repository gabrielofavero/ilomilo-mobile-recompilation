using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Mono.Cecil;
using Mono.Cecil.Cil;
using AssemblyDefinition = Mono.Cecil.AssemblyDefinition;
using MemberReference = Mono.Cecil.MemberReference;
using FieldDefinition = Mono.Cecil.FieldDefinition;
using GenericParameter = Mono.Cecil.GenericParameter;
using TypeSpecification = Mono.Cecil.TypeSpecification;
using TypeReference = Mono.Cecil.TypeReference;
using TypeDefinition = Mono.Cecil.TypeDefinition;
using MethodDefinition = Mono.Cecil.MethodDefinition;
using ModuleDefinition = Mono.Cecil.ModuleDefinition;

namespace Port.Analysis;

public sealed record AbiIssue(string Assembly, string Kind, string Reference, string Reason);
public sealed record RuntimeCandidate(string Assembly, string Kind, string Site, string Target);

/// <summary>Checks the emitted metadata and IL operands without loading the game into the CLR.</summary>
public sealed class AbiValidator(AssemblyCatalog catalog)
{
    private readonly Signatures signatures = new(catalog);
    private readonly HashSet<AbiIssue> issues = [];
    private readonly HashSet<RuntimeCandidate> runtime = [];
    public IEnumerable<AbiIssue> Issues => issues.OrderBy(i => i.Assembly, StringComparer.Ordinal)
        .ThenBy(i => i.Kind, StringComparer.Ordinal).ThenBy(i => i.Reference, StringComparer.Ordinal)
        .ThenBy(i => i.Reason, StringComparer.Ordinal);
    public IEnumerable<RuntimeCandidate> Runtime => runtime.OrderBy(r => r.Assembly, StringComparer.Ordinal)
        .ThenBy(r => r.Kind, StringComparer.Ordinal).ThenBy(r => r.Site, StringComparer.Ordinal)
        .ThenBy(r => r.Target, StringComparer.Ordinal);

    public void Check(string path, string relativePath, AssemblyDefinition assembly)
    {
        var module = assembly.MainModule;
        void Issue(string kind, string reference, string reason) => issues.Add(new(relativePath, kind, reference, reason));
        foreach (var reference in module.AssemblyReferences.Where(r => !catalog.Contains(r)))
            Issue("assembly", reference.FullName, "Assembly identity is absent");
        foreach (var type in module.GetTypeReferences())
        {
            if (catalog.FindType(type) is null)
                Issue("type", $"{type.FullName} [{Signatures.Scope(type)}]", "Type is absent in its assembly scope");
        }
        foreach (var member in module.GetMemberReferences())
            CheckMember(member, Issue);

        // Inspect even metadata entries without an IL use and check instantiated arguments.
        using var pe = new PEReader(File.OpenRead(path));
        var reader = pe.GetMetadataReader();
        new SignatureTypeKinds((token, isValueType) =>
        {
            if (module.LookupToken(token) is TypeReference type &&
                catalog.FindType(type) is { } resolved && resolved.IsValueType != isValueType)
                Issue("type-kind", $"{type.FullName} [{Signatures.Scope(type)}]", "Signature class/value type differs from target");
        }).Audit(reader);
        for (var row = 1; row <= reader.GetTableRowCount(TableIndex.TypeSpec); row++)
            if (module.LookupToken(new MetadataToken(TokenType.TypeSpec, row)) is TypeReference type)
                CheckSignatureType(type, Issue);
        for (var row = 1; row <= reader.GetTableRowCount(TableIndex.MethodSpec); row++)
            if (module.LookupToken(new MetadataToken(TokenType.MethodSpec, row)) is GenericInstanceMethod method)
                CheckMember(method, Issue);

        foreach (var type in module.GetTypes())
        {
            void Relationship(TypeReference reference, bool isInterface)
            {
                CheckSignatureType(reference, Issue);
                var resolved = catalog.FindType(reference);
                if (resolved is null)
                    Issue("inheritance", $"{type.FullName} -> {reference.FullName}", "Base or interface type is absent");
                else if (resolved.IsInterface != isInterface || (!isInterface && resolved.IsSealed))
                    Issue("inheritance", $"{type.FullName} -> {reference.FullName}", "Invalid base class or interface kind");
            }

            if (type.BaseType is not null)
                Relationship(type.BaseType, false);
            foreach (var implementation in type.Interfaces)
                Relationship(implementation.InterfaceType, true);
            CheckConstraints(type, Issue);
            foreach (var field in type.Fields)
                CheckSignatureType(field.FieldType, Issue);
            foreach (var property in type.Properties)
            {
                CheckSignatureType(property.PropertyType, Issue);
                foreach (var parameter in property.Parameters)
                    CheckSignatureType(parameter.ParameterType, Issue);
            }
            foreach (var @event in type.Events)
                CheckSignatureType(@event.EventType, Issue);

            foreach (var method in type.Methods)
                CheckDefinition(method, relativePath, Issue);
        }
    }

    private void CheckDefinition(MethodDefinition method, string assembly, Action<string, string, string> issue)
    {
        if (method.Name == ".cctor")
            runtime.Add(new(assembly, "static-constructor", method.FullName, method.DeclaringType.FullName));
        CheckMethodSignature(method, issue);
        CheckConstraints(method, issue);
        foreach (var implementation in method.Overrides)
        {
            CheckMember(implementation, issue);
            if (FindMethod(implementation) is { } slot &&
                (!slot.IsVirtual || slot.IsFinal ||
                 signatures.Method(method, method.GenericParameters.Count) !=
                 signatures.Method(implementation, implementation.GenericParameters.Count, Arguments(implementation.DeclaringType, null))))
                issue("override", $"{method.FullName} -> {implementation.FullName}", "Explicit override requires a compatible non-final virtual slot");
        }
        if (method.IsVirtual && !method.IsNewSlot && !method.HasOverrides &&
            !TypeChain(method.DeclaringType.BaseType, null, false)
                .SelectMany(baseType => baseType.Type.Methods.Where(m => m.IsVirtual &&
                    MatchesMethod(method, null, m, baseType.Arguments)))
                .Take(1).Any(m => !m.IsFinal))
            issue("override", method.FullName, "No matching non-final virtual base slot");

        if (!method.HasBody)
            return;
        foreach (var variable in method.Body.Variables)
            CheckSignatureType(variable.VariableType, issue);
        foreach (var handler in method.Body.ExceptionHandlers)
            if (handler.CatchType is not null)
                CheckSignatureType(handler.CatchType, issue);
        foreach (var instruction in method.Body.Instructions)
        {
            var site = $"{method.FullName} IL_{instruction.Offset:x4}";
            switch (instruction.Operand)
            {
                case TypeReference type:
                    CheckSignatureType(type, issue);
                    if (instruction.OpCode.Code == Code.Ldtoken)
                        runtime.Add(new(assembly, "type-token", site, type.FullName));
                    break;
                case MethodReference called:
                    CheckMember(called, issue);
                    var owner = called.DeclaringType.FullName;
                    if (owner.StartsWith("System.Reflection.", StringComparison.Ordinal) ||
                        owner is "System.Type" or "System.RuntimeTypeHandle" or "System.Activator" or "System.Resources.ResourceManager" ||
                        owner.StartsWith("Microsoft.Xna.Framework.Content.Content", StringComparison.Ordinal))
                        runtime.Add(new(assembly, "activation-call", site, called.FullName));
                    if (owner == "System.IO.IsolatedStorage.IsolatedStorageFile" ||
                        called.Name == "get_IsTrialMode")
                        runtime.Add(new(assembly, "platform-semantics", site, called.FullName));
                    break;
                case FieldReference field:
                    CheckMember(field, issue);
                    if (FindField(field) is { } target)
                    {
                        var isStatic = instruction.OpCode.Code is Code.Ldsfld or Code.Ldsflda or Code.Stsfld;
                        var isInstance = instruction.OpCode.Code is Code.Ldfld or Code.Ldflda or Code.Stfld;
                        if ((isStatic && !target.IsStatic) || (isInstance && target.IsStatic))
                            issue("field", field.FullName, "IL field access disagrees with target static flag");
                    }
                    break;
                case CallSite callSite:
                    CheckMethodSignature(callSite, issue);
                    break;
                case string literal when literal.Contains(", Version=", StringComparison.Ordinal):
                    runtime.Add(new(assembly, "assembly-qualified-literal", site, literal));
                    break;
            }
        }
    }

    private void CheckMember(MemberReference member, Action<string, string, string> issue)
    {
        if (member.DeclaringType is null)
            return;
        CheckSignatureType(member.DeclaringType, issue);
        switch (member)
        {
            case GenericInstanceMethod generic:
                foreach (var argument in generic.GenericArguments)
                    CheckSignatureType(argument, issue);
                if (generic.GenericArguments.Count != generic.ElementMethod.GenericParameters.Count)
                    issue("method-spec", generic.FullName, "Generic argument count differs");
                CheckMember(generic.ElementMethod, issue);
                break;
            case MethodReference method:
                CheckMethodSignature(method, issue);
                if (method is not MethodDefinition && !IsArrayIntrinsic(method) && FindMethod(method) is null)
                    issue("method", $"{method.FullName} [{Signatures.Scope(method.DeclaringType)}]",
                        catalog.FindType(method.DeclaringType) is null ? "Declaring type is absent" :
                        "No method with the same scoped signature, generic arity and calling convention");
                break;
            case FieldReference field:
                CheckSignatureType(field.FieldType, issue);
                if (field is not FieldDefinition && FindField(field) is null)
                    issue("field", $"{field.FullName} [{Signatures.Scope(field.DeclaringType)}]",
                        catalog.FindType(field.DeclaringType) is null ? "Declaring type is absent" :
                        "No field with the same scoped signature");
                break;
        }
    }

    private MethodDefinition? FindMethod(MethodReference method) =>
        TypeChain(method.DeclaringType, null, true, method.Name is not (".ctor" or ".cctor"))
            .SelectMany(owner => owner.Type.Methods.Where(candidate =>
                MatchesMethod(method, Arguments(method.DeclaringType, null), candidate, owner.Arguments)))
            .FirstOrDefault();

    private bool MatchesMethod(MethodReference reference, string[]? referenceArguments,
        MethodDefinition candidate, string[]? candidateArguments) =>
        reference.Name == candidate.Name &&
        signatures.Method(reference, reference.GenericParameters.Count, referenceArguments) ==
        signatures.Method(candidate, candidate.GenericParameters.Count, candidateArguments);

    private FieldDefinition? FindField(FieldReference field) =>
        TypeChain(field.DeclaringType, null, true)
            .SelectMany(owner => owner.Type.Fields.Where(candidate => candidate.Name == field.Name &&
                signatures.Type(candidate.FieldType, owner.Arguments) ==
                signatures.Type(field.FieldType, Arguments(field.DeclaringType, null))))
            .FirstOrDefault();

    private IEnumerable<(TypeDefinition Type, string[]? Arguments)> TypeChain(TypeReference? root,
        string[]? enclosingArguments, bool includeInterfaces, bool inherited = true)
    {
        var visited = new HashSet<TypeDefinition>();
        return Walk(root, enclosingArguments);

        IEnumerable<(TypeDefinition, string[]?)> Walk(TypeReference? reference, string[]? enclosing)
        {
            if (reference is null || catalog.FindType(reference) is not { } type || !visited.Add(type))
                yield break;
            var arguments = Arguments(reference, enclosing);
            yield return (type, arguments);
            if (!inherited)
                yield break;
            foreach (var item in Walk(type.BaseType, arguments))
                yield return item;
            if (includeInterfaces && type.IsInterface)
                foreach (var implementation in type.Interfaces)
                    foreach (var item in Walk(implementation.InterfaceType, arguments))
                        yield return item;
            visited.Remove(type);
        }
    }

    private string[]? Arguments(TypeReference type, string[]? enclosingArguments) =>
        type is GenericInstanceType generic
            ? generic.GenericArguments.Select(t => signatures.Type(t, enclosingArguments)).ToArray() : null;

    private bool IsArrayIntrinsic(MethodReference method)
    {
        if (method.DeclaringType is not ArrayType { IsVector: false } array ||
            !method.HasThis || method.ExplicitThis || method.CallingConvention != MethodCallingConvention.Default ||
            method.GenericParameters.Count != 0)
            return false;
        var parameters = method.Parameters.Select(p => signatures.Type(p.ParameterType)).ToArray();
        var element = signatures.Type(array.ElementType);
        var result = signatures.Type(method.ReturnType);
        var indices = parameters.Take(array.Rank).All(p => p == signatures.Type(array.Module.TypeSystem.Int32));
        var voidReturn = result == signatures.Type(array.Module.TypeSystem.Void);
        return indices && (method.Name switch
        {
            ".ctor" => voidReturn && (parameters.Length == array.Rank || (parameters.Length == 2 * array.Rank &&
                parameters.Skip(array.Rank).All(p => p == signatures.Type(array.Module.TypeSystem.Int32)))),
            "Get" => parameters.Length == array.Rank && result == element,
            "Set" => parameters.Length == array.Rank + 1 && parameters[^1] == element && voidReturn,
            "Address" => parameters.Length == array.Rank && result == element + "&",
            _ => false
        });
    }

    private void CheckMethodSignature(IMethodSignature method, Action<string, string, string> issue)
    {
        CheckSignatureType(method.ReturnType, issue);
        foreach (var parameter in method.Parameters)
            CheckSignatureType(parameter.ParameterType, issue);
    }

    private void CheckConstraints(IGenericParameterProvider owner, Action<string, string, string> issue)
    {
        foreach (var parameter in owner.GenericParameters)
            foreach (var constraint in parameter.Constraints)
                CheckSignatureType(constraint.ConstraintType, issue);
    }

    private void CheckSignatureType(TypeReference type, Action<string, string, string> issue)
    {
        switch (type)
        {
            case GenericParameter parameter:
                // Constraints belong to the definition. A signature occurrence may be self-referential.
                if (parameter.Position < 0)
                    issue("generic", type.FullName, "Invalid generic parameter position");
                return;
            case FunctionPointerType function:
                CheckMethodSignature(function, issue);
                return;
            case GenericInstanceType generic:
                foreach (var argument in generic.GenericArguments)
                    CheckSignatureType(argument, issue);
                if (catalog.FindType(generic) is { } definition &&
                    generic.GenericArguments.Count != definition.GenericParameters.Count)
                    issue("type-spec", generic.FullName, "Generic argument count differs");
                CheckSignatureType(generic.ElementType, issue);
                return;
            case IModifierType modifier:
                CheckSignatureType(modifier.ModifierType, issue);
                CheckSignatureType(modifier.ElementType, issue);
                return;
            case TypeSpecification specification:
                CheckSignatureType(specification.ElementType, issue);
                return;
        }
        var resolved = catalog.FindType(type);
        if (resolved is null)
            issue("type", $"{type.FullName} [{Signatures.Scope(type)}]", "Type is absent in its assembly scope");
    }
}
