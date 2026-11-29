using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using AssemblyDefinition = Mono.Cecil.AssemblyDefinition;
using CustomAttribute = Mono.Cecil.CustomAttribute;
using FieldDefinition = Mono.Cecil.FieldDefinition;
using GenericParameter = Mono.Cecil.GenericParameter;
using MethodDefinition = Mono.Cecil.MethodDefinition;
using ModuleDefinition = Mono.Cecil.ModuleDefinition;
using TypeReference = Mono.Cecil.TypeReference;

namespace Port.Prepare;

public sealed record CallPatch(string Id, string SourceMethod, string SourceScope, string Opcode,
    string Replacement, string Reason);
public sealed record PatchSite(string Patch, int Offset);
public sealed record DrawHookPatch(int ReturnOffset);
public sealed record BranchPatch(string Id, int Offset, int TargetOffset, string Reason);
public sealed record MethodPatch(int Token, string Method, string IlSha256, PatchSite[] Sites, DrawHookPatch? DrawHook,
    string? StorageHook, BranchPatch? MobileBranch);
public sealed record FieldAccessPatch(int Token, string Field);
public sealed record FriendAssemblyPatch(string Name, string Reason, FieldAccessPatch[] Fields);
public sealed record AssemblyPatch(string Path, string Sha256, MethodPatch[] Methods, FriendAssemblyPatch? Friend);
public sealed record PatchPlan(int SchemaVersion, CallPatch[] Rules, AssemblyPatch[] Assemblies);
public sealed record AppliedPatch(string Assembly, string Method, int Offset, string Rule);

internal sealed class GuardedCallPatches(PatchPlan plan, AssemblyDefinition bridge, MethodDefinition friendConstructor,
    string? platform)
{
    private readonly Dictionary<string, CallPatch> rules = plan.Rules.ToDictionary(rule => rule.Id, StringComparer.Ordinal);
    private readonly Dictionary<string, AssemblyPatch> assemblies = plan.Assemblies.ToDictionary(
        assembly => assembly.Path, StringComparer.Ordinal);
    private readonly HashSet<string> visited = new(StringComparer.Ordinal);
    private readonly List<AppliedPatch> applied = [];

    public AppliedPatch[] Complete()
    {
        if (!visited.SetEquals(assemblies.Keys) ||
            !rules.Keys.All(id => applied.Any(site => site.Rule == id)))
            throw new InvalidDataException("The call patch specification has unmatched assemblies or rules.");
        return [.. applied];
    }

    public void Apply(string original, string relativePath, ModuleDefinition module)
    {
        if (!assemblies.TryGetValue(relativePath, out var assembly))
            return;

        using var stream = File.OpenRead(original);
        if (!visited.Add(relativePath) || !HashMatches(stream, assembly.Sha256))
            throw new InvalidDataException($"Patch assembly fingerprint mismatch: {relativePath}");
        if (assembly.Friend is { } friend)
            ApplyFriend(module, friend);
        stream.Position = 0;
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var seen = new HashSet<(int Token, int Offset)>();
        foreach (var patch in assembly.Methods)
        {
            var location = $"{relativePath} {patch.Method}";
            if (module.LookupToken(patch.Token) is not MethodDefinition { HasBody: true } method ||
                method.FullName != patch.Method)
                throw new InvalidDataException($"Patch method signature mismatch: {location}");
            var handle = MetadataTokens.MethodDefinitionHandle((int)method.MetadataToken.RID);
            var body = pe.GetMethodBody(metadata.GetMethodDefinition(handle).RelativeVirtualAddress);
            var bytes = body.GetILBytes()!;
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(patch.IlSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Patch original IL fingerprint mismatch: {location}");

            foreach (var site in patch.Sites)
            {
                var callsite = $"{location} IL_{site.Offset:x4}";
                var instruction = method.Body.Instructions.SingleOrDefault(i => i.Offset == site.Offset);
                if (!seen.Add((patch.Token, site.Offset)) || !rules.TryGetValue(site.Patch, out var rule) ||
                    instruction?.OpCode.Name != rule.Opcode || instruction.Operand is not MethodReference source ||
                    source.FullName != rule.SourceMethod || source.DeclaringType.Scope is not AssemblyNameReference scope ||
                    scope.FullName != rule.SourceScope || (source.Name == ".ctor") != (rule.Opcode == "newobj"))
                    throw new InvalidDataException($"Patch call-site mismatch: {callsite} ({site.Patch})");

                var replacement = bridge.MainModule.GetType("Port.Bridge.FrameworkCompatibility")?.Methods
                    .SingleOrDefault(m => m.FullName == rule.Replacement);
                if (replacement is null || !PreservesStack(source, replacement))
                    throw new InvalidDataException($"Patch replacement signature mismatch: {callsite} ({site.Patch})");
                var destination = module.ImportReference(replacement);
                if (source is GenericInstanceMethod genericSource)
                {
                    var instance = new GenericInstanceMethod(destination);
                    foreach (var argument in genericSource.GenericArguments)
                        instance.GenericArguments.Add(argument);
                    destination = instance;
                }
                instruction.Operand = destination;
                instruction.OpCode = OpCodes.Call;
                applied.Add(new(relativePath, patch.Method, site.Offset, site.Patch));
            }
            if (patch.DrawHook is { } draw)
                ApplyDrawHook(module, method, draw);
            if (patch.StorageHook is { } storage)
                ApplyStorageHook(module, method, storage);
            if (platform is ("ios" or "android" or "android-arm64" or "android-x64") && patch.MobileBranch is { } branch)
            {
                var start = method.Body.Instructions.SingleOrDefault(i => i.Offset == branch.Offset);
                var target = method.Body.Instructions.SingleOrDefault(i => i.Offset == branch.TargetOffset);
                if (start is null || target is null || branch.Offset >= branch.TargetOffset ||
                    !seen.Add((patch.Token, branch.Offset)) || rules.ContainsKey(branch.Id))
                    throw new InvalidDataException($"Patch branch mismatch: {location} IL_{branch.Offset:x4} ({branch.Id})");

                method.Body.SimplifyMacros();
                start.OpCode = OpCodes.Br;
                start.Operand = target;
                method.Body.OptimizeMacros();
                applied.Add(new(relativePath, patch.Method, branch.Offset, branch.Id));
            }
        }
    }

    private void ApplyStorageHook(ModuleDefinition module, MethodDefinition method, string replacement)
    {
        var destination = bridge.MainModule.GetType("Port.Bridge.FrameworkCompatibility").Methods
            .SingleOrDefault(candidate => candidate.FullName == replacement);
        var result = method.ReturnType.Resolve();
        if (!method.IsStatic || result is not { IsEnum: true } ||
            result.Fields.Single(field => !field.IsStatic).FieldType.MetadataType != MetadataType.Int32 ||
            destination is not { IsStatic: true, IsPublic: true } ||
            destination.ReturnType.MetadataType != MetadataType.Int32 ||
            !method.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(
                destination.Parameters.Select(parameter => parameter.ParameterType.FullName), StringComparer.Ordinal))
            throw new InvalidDataException($"Storage hook shape mismatch: {method.FullName}");

        method.Body = new Mono.Cecil.Cil.MethodBody(method);
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Call, module.ImportReference(destination));
        il.Emit(OpCodes.Ret);
    }

    private void ApplyDrawHook(ModuleDefinition module, MethodDefinition method, DrawHookPatch patch)
    {
        var instructions = method.Body.Instructions;
        if (method.IsStatic || method.ReturnType.MetadataType != MetadataType.Void ||
            method.DeclaringType.BaseType.FullName != "Microsoft.Xna.Framework.Game" ||
            instructions.Count(instruction => instruction.OpCode == OpCodes.Ret) != 1 ||
            instructions.Last().OpCode != OpCodes.Ret || instructions.Last().Offset != patch.ReturnOffset)
            throw new InvalidDataException($"Draw hook shape mismatch: {method.FullName}");

        var compatibility = bridge.MainModule.GetType("Port.Bridge.FrameworkCompatibility");
        MethodReference Resolve(string name) => module.ImportReference(compatibility.Methods.Single(candidate =>
            candidate.IsStatic && candidate.IsPublic && candidate.Name == name &&
            candidate.ReturnType.MetadataType == MetadataType.Void && candidate.Parameters.Count == 1 &&
            candidate.Parameters[0].ParameterType.FullName == "Microsoft.Xna.Framework.Game"));

        var il = method.Body.GetILProcessor();
        var start = instructions[0];
        var end = instructions.Last();
        il.InsertBefore(start, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(start, il.Create(OpCodes.Call, Resolve("BeginOriginalDraw")));
        // Retarget every branch to the common epilogue by retaining the return instruction's identity.
        end.OpCode = OpCodes.Ldarg_0;
        var finish = il.Create(OpCodes.Call, Resolve("EndOriginalDraw"));
        il.InsertAfter(end, finish);
        il.InsertAfter(finish, il.Create(OpCodes.Ret));
    }

    private void ApplyFriend(ModuleDefinition module, FriendAssemblyPatch friend)
    {
        if (!assemblies.ContainsKey(friend.Name + ".dll") ||
            module.Assembly.CustomAttributes.Any(attribute => attribute.AttributeType.FullName ==
                friendConstructor.DeclaringType.FullName && attribute.ConstructorArguments.Count == 1 &&
                Equals(attribute.ConstructorArguments[0].Value, friend.Name)))
            throw new InvalidDataException($"Unexpected friend assembly declaration: {friend.Name}");

        foreach (var field in friend.Fields)
        {
            if (module.LookupToken(field.Token) is not FieldDefinition { IsPrivate: true } definition ||
                definition.FullName != field.Field)
                throw new InvalidDataException($"Patch field access mismatch: {field.Field}");
            definition.Attributes = (definition.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Assembly;
        }

        var attribute = new CustomAttribute(module.ImportReference(friendConstructor));
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, friend.Name));
        module.Assembly.CustomAttributes.Add(attribute);
    }

    private static bool HashMatches(Stream stream, string expected) =>
        Convert.ToHexString(SHA256.HashData(stream)).Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static bool PreservesStack(MethodReference source, MethodDefinition replacement)
    {
        var genericArity = source is GenericInstanceMethod instance ? instance.GenericArguments.Count : 0;
        var constructsObject = source.Name == ".ctor";
        var arguments = source.Parameters.Select(parameter => StackType(parameter.ParameterType));
        if (source.HasThis && !constructsObject)
        {
            // Calls on value types pass a managed pointer as the receiver.
            var receiver = source.DeclaringType.IsValueType
                ? source.DeclaringType.FullName + "&"
                : source.DeclaringType.FullName;
            arguments = arguments.Prepend(receiver);
        }
        var result = constructsObject ? source.DeclaringType.FullName : source.ReturnType.FullName;
        var convention = genericArity == 0 ? MethodCallingConvention.Default : MethodCallingConvention.Generic;
        return replacement.IsPublic && replacement.IsStatic &&
            replacement.GenericParameters.Count == genericArity &&
            source.GetElementMethod().GenericParameters.Count == genericArity && !source.ExplicitThis &&
            source.CallingConvention == convention && replacement.CallingConvention == convention &&
            replacement.ReturnType.FullName == result &&
            arguments.SequenceEqual(replacement.Parameters.Select(parameter => StackType(parameter.ParameterType)),
                StringComparer.Ordinal);
    }

    private static string StackType(TypeReference type) => type switch
    {
        GenericParameter { Type: GenericParameterType.Method } parameter => $"!!{parameter.Position}",
        ArrayType { IsVector: true } array => StackType(array.ElementType) + "[]",
        _ => type.FullName
    };
}
