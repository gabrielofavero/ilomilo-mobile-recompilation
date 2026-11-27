using System.IO.Compression;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

// Only the authored inspector is executed. Game bytes are parsed with PEReader;
// never Assembly.Load/LoadFrom, reflection activation, or resource deserialization.
if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: inspect_assembly <verified.xap> <generated/inspection/.../metadata.json> <expected-sha256>");
    return 2;
}
try
{
    var outputRoot = Path.GetFullPath(Path.Combine("generated", "inspection")) + Path.DirectorySeparatorChar;
    var output = Path.GetFullPath(args[1]);
    if (!output.StartsWith(outputRoot, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Metadata output must stay under generated/inspection (run from the workspace root).");
    var inputBytes = File.ReadAllBytes(args[0]);
    if (!string.Equals(Hash(inputBytes), args[2], StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("XAP changed after front-end verification; inspection rejected.");
    using var inputArchive = new MemoryStream(inputBytes);
    using var archive = new ZipArchive(inputArchive, ZipArchiveMode.Read);
    var assemblies = new List<object>();
    foreach (var entry in archive.Entries.Where(e => e.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.FullName, StringComparer.Ordinal))
    {
        using var bytes = new MemoryStream();
        using (var input = entry.Open()) input.CopyTo(bytes);
        bytes.Position = 0;
        assemblies.Add(Inspect(entry.FullName, bytes));
    }
    File.WriteAllText(args[1], JsonSerializer.Serialize(new { schemaVersion = 1, assemblies }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    return 0;
}
catch (Exception e) when (e is IOException or BadImageFormatException or InvalidOperationException)
{
    Console.Error.WriteLine("Metadata inspection failed: " + e.Message);
    return 1;
}

static object Inspect(string path, MemoryStream stream)
{
    using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
    var md = pe.GetMetadataReader();
    var names = new MetadataNames(md);
    var assembly = md.GetAssemblyDefinition();
    var methods = new List<object>();
    foreach (var h in md.MethodDefinitions)
    {
        var m = md.GetMethodDefinition(h);
        var instructions = new List<object>();
        var exceptions = new List<object>();
        string? ilHash = null;
        string? localSignature = null;
        int? maxStack = null;
        if (m.RelativeVirtualAddress != 0)
        {
            var body = pe.GetMethodBody(m.RelativeVirtualAddress);
            var il = body.GetILBytes()!;
            ilHash = Hash(il);
            maxStack = body.MaxStack;
            if (!body.LocalSignature.IsNil)
                localSignature = string.Join(", ", md.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(names, null));
            foreach (var instruction in Decode(il, md, names)) instructions.Add(instruction);
            foreach (var region in body.ExceptionRegions)
                exceptions.Add(new { kind = region.Kind.ToString(), region.TryOffset, region.TryLength, region.HandlerOffset, region.HandlerLength, region.FilterOffset, catchType = region.CatchType.IsNil ? null : names.Entity(region.CatchType) });
        }
        methods.Add(new { token = Token(h), signature = names.Member(h), rawSignature = Convert.ToHexString(md.GetBlobBytes(m.Signature)), attributes = m.Attributes.ToString(), implementation = m.ImplAttributes.ToString(), ilSha256 = ilHash, maxStack, localSignature, exceptions, instructions });
    }
    var resources = md.ManifestResources.Select(h =>
    {
        var r = md.GetManifestResource(h);
        int? size = null;
        string? sha256 = null;
        if (r.Implementation.IsNil)
        {
            var reader = pe.GetSectionData(pe.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress).GetReader((int)r.Offset, pe.PEHeaders.CorHeader.ResourcesDirectory.Size - (int)r.Offset);
            size = reader.ReadInt32();
            sha256 = Hash(reader.ReadBytes(size.Value));
        }
        return new { name = md.GetString(r.Name), attributes = r.Attributes.ToString(), offset = r.Offset, implementation = r.Implementation.IsNil ? "embedded" : Token(r.Implementation), size, sha256 };
    }).ToArray();
    return new
    {
        path, sha256 = Hash(stream.ToArray()), name = md.GetString(assembly.Name), version = assembly.Version.ToString(), culture = md.GetString(assembly.Culture), flags = assembly.Flags.ToString(), publicKey = Convert.ToHexString(md.GetBlobBytes(assembly.PublicKey)).ToLowerInvariant(),
        mvid = md.GetGuid(md.GetModuleDefinition().Mvid), managedEntryPoint = pe.PEHeaders.CorHeader!.EntryPointTokenOrRelativeVirtualAddress,
        references = md.AssemblyReferences.Select(h => { var r = md.GetAssemblyReference(h); return new { name = md.GetString(r.Name), version = r.Version.ToString(), culture = md.GetString(r.Culture), publicKeyOrToken = Convert.ToHexString(md.GetBlobBytes(r.PublicKeyOrToken)).ToLowerInvariant(), flags = r.Flags.ToString() }; }).ToArray(),
        types = md.TypeDefinitions.Select(h => { var t = md.GetTypeDefinition(h); return new { token = Token(h), name = names.Type(h), baseType = t.BaseType.IsNil ? null : names.Entity(t.BaseType), attributes = t.Attributes.ToString(), interfaces = t.GetInterfaceImplementations().Select(i => names.Entity(md.GetInterfaceImplementation(i).Interface)).ToArray(), methods = t.GetMethods().Select(m => Token(m)).ToArray() }; }).ToArray(),
        typeReferences = md.TypeReferences.Select(h => { var t = md.GetTypeReference(h); return new { token = Token(h), name = names.Type(h), scope = names.Scope(t.ResolutionScope) }; }).ToArray(),
        memberReferences = md.MemberReferences.Select(h => { var r = md.GetMemberReference(h); return new { token = Token(h), signature = names.Member(h), rawSignature = Convert.ToHexString(md.GetBlobBytes(r.Signature)), parent = names.Entity(r.Parent), scope = r.Parent.Kind == HandleKind.TypeReference ? names.Scope(md.GetTypeReference((TypeReferenceHandle)r.Parent).ResolutionScope) : r.Parent.Kind.ToString() }; }).ToArray(),
        fields = md.FieldDefinitions.Select(h => { var f = md.GetFieldDefinition(h); var c = f.GetDefaultValue(); return new { token = Token(h), signature = names.Entity(h), rawSignature = Convert.ToHexString(md.GetBlobBytes(f.Signature)), attributes = f.Attributes.ToString(), constant = c.IsNil ? null : Convert.ToHexString(md.GetBlobBytes(md.GetConstant(c).Value)) }; }).ToArray(),
        resources, methods
    };
}

static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
static string Token(EntityHandle handle) => $"0x{MetadataTokens.GetToken(handle):x8}";

static IEnumerable<object> Decode(byte[] bytes, MetadataReader md, MetadataNames names)
{
    var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => unchecked((ushort)o.Value));
    using var input = new BinaryReader(new MemoryStream(bytes));
    while (input.BaseStream.Position < bytes.Length)
    {
        var offset = (int)input.BaseStream.Position;
        ushort value = input.ReadByte();
        if (value == 0xfe) value = (ushort)(0xfe00 | input.ReadByte());
        if (!opcodes.TryGetValue(value, out var op)) throw new BadImageFormatException($"Unknown opcode at {offset}");
        object? operand = null;
        string? token = null;
        switch (op.OperandType)
        {
            case OperandType.InlineNone: break;
            case OperandType.ShortInlineI: operand = input.ReadSByte(); break;
            case OperandType.InlineI: operand = input.ReadInt32(); break;
            case OperandType.InlineI8: operand = input.ReadInt64(); break;
            case OperandType.ShortInlineR: operand = input.ReadSingle(); break;
            case OperandType.InlineR: operand = input.ReadDouble(); break;
            case OperandType.ShortInlineVar: operand = input.ReadByte(); break;
            case OperandType.InlineVar: operand = input.ReadUInt16(); break;
            case OperandType.ShortInlineBrTarget: { var delta = input.ReadSByte(); operand = (int)input.BaseStream.Position + delta; break; }
            case OperandType.InlineBrTarget: { var delta = input.ReadInt32(); operand = (int)input.BaseStream.Position + delta; break; }
            case OperandType.InlineSwitch:
            {
                var count = input.ReadInt32();
                var end = checked((int)input.BaseStream.Position + count * 4);
                if (count < 0 || end > bytes.Length) throw new BadImageFormatException("Invalid switch");
                operand = Enumerable.Range(0, count).Select(_ => end + input.ReadInt32()).ToArray();
                break;
            }
            case OperandType.InlineString:
            {
                var raw = input.ReadInt32(); token = $"0x{raw:x8}";
                operand = md.GetUserString(MetadataTokens.UserStringHandle(raw & 0x00ffffff)); break;
            }
            case OperandType.InlineField:
            case OperandType.InlineMethod:
            case OperandType.InlineSig:
            case OperandType.InlineTok:
            case OperandType.InlineType:
            {
                var raw = input.ReadInt32(); token = $"0x{raw:x8}";
                operand = names.Entity(MetadataTokens.EntityHandle(raw)); break;
            }
            default: throw new BadImageFormatException("Unsupported operand: " + op.OperandType);
        }
        yield return new { offset, opcode = op.Name, operand, token };
    }
}
