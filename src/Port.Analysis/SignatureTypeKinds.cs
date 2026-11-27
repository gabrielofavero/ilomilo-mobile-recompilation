using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Port.Analysis;

// Signature table coverage follows the ABI audit in z0mb1es-rec0mp1led
// (src/Port.Analysis/AbiCheck.cs, GPL-2.0). A TypeRef itself carries no class/value tag.
internal sealed class SignatureTypeKinds(Action<int, bool> use) : ISignatureTypeProvider<bool, object?>
{
    public void Audit(MetadataReader reader)
    {
        foreach (var handle in reader.FieldDefinitions)
            reader.GetFieldDefinition(handle).DecodeSignature(this, null);
        foreach (var handle in reader.MethodDefinitions)
            reader.GetMethodDefinition(handle).DecodeSignature(this, null);
        foreach (var handle in reader.PropertyDefinitions)
            reader.GetPropertyDefinition(handle).DecodeSignature(this, null);
        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.GetKind() == MemberReferenceKind.Field)
                member.DecodeFieldSignature(this, null);
            else
                member.DecodeMethodSignature(this, null);
        }
        for (var row = 1; row <= reader.GetTableRowCount(TableIndex.TypeSpec); row++)
            reader.GetTypeSpecification(MetadataTokens.TypeSpecificationHandle(row)).DecodeSignature(this, null);
        for (var row = 1; row <= reader.GetTableRowCount(TableIndex.MethodSpec); row++)
            reader.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(row)).DecodeSignature(this, null);
        for (var row = 1; row <= reader.GetTableRowCount(TableIndex.StandAloneSig); row++)
        {
            var signature = reader.GetStandaloneSignature(MetadataTokens.StandaloneSignatureHandle(row));
            if (reader.GetBlobReader(signature.Signature).ReadSignatureHeader().Kind == SignatureKind.LocalVariables)
                signature.DecodeLocalSignature(this, null);
            else
                signature.DecodeMethodSignature(this, null);
        }
    }

    public bool GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        use(MetadataTokens.GetToken(handle), rawTypeKind == (byte)SignatureTypeKind.ValueType);
        return true;
    }

    public bool GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        use(MetadataTokens.GetToken(handle), rawTypeKind == (byte)SignatureTypeKind.ValueType);
        return true;
    }

    public bool GetTypeFromSpecification(MetadataReader reader, object? context, TypeSpecificationHandle handle, byte rawTypeKind)
        => reader.GetTypeSpecification(handle).DecodeSignature(this, context);

    // The decoder visits every nested type before invoking these callbacks.
    public bool GetArrayType(bool elementType, ArrayShape shape) => true;
    public bool GetByReferenceType(bool elementType) => true;
    public bool GetFunctionPointerType(MethodSignature<bool> signature) => true;
    public bool GetGenericInstantiation(bool genericType, ImmutableArray<bool> typeArguments) => true;
    public bool GetGenericMethodParameter(object? context, int index) => true;
    public bool GetGenericTypeParameter(object? context, int index) => true;
    public bool GetModifiedType(bool modifier, bool unmodifiedType, bool isRequired) => true;
    public bool GetPinnedType(bool elementType) => true;
    public bool GetPointerType(bool elementType) => true;
    public bool GetPrimitiveType(PrimitiveTypeCode typeCode) => true;
    public bool GetSZArrayType(bool elementType) => true;
}
