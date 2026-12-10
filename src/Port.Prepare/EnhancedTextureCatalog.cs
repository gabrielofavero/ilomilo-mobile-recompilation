using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Port.Prepare;

internal static class EnhancedTextureCatalog
{
    // The fingerprinted phone textures share this uncompressed Texture2D reader header.
    private const int XnbHeader = 167;
    private const int TextureHeader = XnbHeader + 4 * sizeof(int);
    internal const int MaxPackageBytes = 512 * 1024 * 1024;
    internal const int MaxTextureBytes = 2 * 1024 * 1024;
    internal const int MaxAudioInputBytes = 8 * 1024 * 1024;

    // Order determines the recorded source for equivalent textures offered in one scan.
    internal static readonly TextureDonor[] Donors =
    [
        new("PC"),
        new("Xbox 360", 262086656, "768cb2b1cef283aa5793e63a84e52c181fb0a090ab510eaa5d7df7fd34153748"),
        new("Xbox 360 Autumn Tale", 15822848, "b56d98c33e6ea30bd054a12abbe825540b6c5ada19f60229fcd3707e553cf872",
            "dlc1.par")
    ];

    private static readonly AssetCatalog Catalog = ReadCatalog();

    internal static TextureMatch[] Matches => Catalog.Textures;
    internal static IEnumerable<AudioMatch> Audio => Catalog.Music.Concat(Catalog.Effects);

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));

    internal static bool MatchesPackage(Stream source, TextureDonor donor)
    {
        source.Position = 0;
        if (!donor.IsPc)
            return source.Length == donor.Length && Hash(source) == donor.Fingerprint;

        if (source.Length is < 4 or > MaxPackageBytes)
            return false;
        Span<byte> signature = stackalloc byte[4];
        source.ReadExactly(signature);
        if (!signature.SequenceEqual("PK\x03\x04"u8))
            return false;

        source.Position = 0;
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        // Other ZIPs, including the phone XAP, can share Documents with the PC donor.
        if (archive.GetEntry(Matches[0].Pc) is null)
            return false;

        return Matches.All(match => Hash(ReadEntry(RequireEntry(archive, match.Pc, MaxTextureBytes))) == match.DdsHash) &&
            Audio.Where(match => match.Pc is not null).All(match =>
                Hash(ReadEntry(RequireEntry(archive, match.Pc!, MaxAudioInputBytes))) == match.WavHash);
    }

    internal static ZipArchiveEntry RequireEntry(ZipArchive zip, string path, int maxBytes)
    {
        var matches = zip.Entries.Where(entry => entry.FullName.Equals(path, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        if (matches.Length != 1 || matches[0].FullName != path || matches[0].Length > maxBytes)
            throw new InvalidDataException($"Missing, ambiguous or oversized ZIP member: {path}.");
        return matches[0];
    }

    internal static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        var bytes = new byte[checked((int)entry.Length)];
        using var source = entry.Open();
        source.ReadExactly(bytes);
        if (source.ReadByte() != -1)
            throw new InvalidDataException($"ZIP member length mismatch: {entry.FullName}.");
        return bytes;
    }

    internal static byte[] ConvertTexture(TextureMatch match, byte[] phone, byte[] dds)
    {
        const int ddsHeader = 128;
        const int dxt1 = 4;
        const int dxt5 = 6;
        var (width, height, mipCount) = (match.Width, match.Height, match.MipCount);
        if (Hash(phone) != match.PhoneHash || Hash(dds) != match.DdsHash ||
            !dds.AsSpan(0, 8).SequenceEqual("DDS \x7c\0\0\0"u8) ||
            ReadInt(dds, 76) != 32 || ReadInt(dds, 80) != 4 ||
            !dds.AsSpan(84, 4).SequenceEqual(match.PremultiplyBc3 ? "DXT5"u8 : "DXT1"u8) ||
            ReadInt(phone, XnbHeader) != (match.PremultiplyBc3 ? dxt5 : dxt1))
            throw new InvalidDataException($"Unexpected texture layout: {match.Path}.");

        var originalWidth = ReadInt(phone, XnbHeader + 4);
        var originalHeight = ReadInt(phone, XnbHeader + 8);
        if (width <= originalWidth || height <= originalHeight || width * originalHeight != height * originalWidth)
            throw new InvalidDataException($"Incompatible texture dimensions: {match.Path}.");

        if (match.FaceTiles is { } tiles)
        {
            var faceSize = ReadInt(dds, 16);
            var originalMips = ReadInt(phone, XnbHeader + 12);
            if (tiles.Length != 6 || tiles.Any(tile => tile is < 0 or >= 48) ||
                faceSize != 512 || ReadInt(dds, 12) != faceSize || ReadInt(dds, 112) != 0xfe00 ||
                width != 2 * originalWidth || height != 2 * originalHeight ||
                height != 2 * faceSize || mipCount != originalMips + 1)
                throw new InvalidDataException($"Unexpected BC1 sky texture layout: {match.Path}.");
            var sky = WriteSky(match, phone, dds.AsSpan(ddsHeader), Math.Max(1, ReadInt(dds, 28)));
            return VerifyOutput(match, sky);
        }

        if (!match.PremultiplyBc3 && (ReadInt(dds, 12) != height || ReadInt(dds, 16) != width ||
            ReadInt(dds, 28) != mipCount || ReadInt(dds, 112) != 0))
            throw new InvalidDataException($"Unexpected BC1 DDS dimensions: {match.Path}.");
        if (match.PhoneFaceRegion is not null)
            return VerifyOutput(match, WriteCharacterAtlas(match, phone, dds));

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(phone.AsSpan(0, XnbHeader));
        writer.Write(match.PremultiplyBc3 ? 0 : dxt1); // SurfaceFormat.Color for premultiplied UI art.
        writer.Write(width);
        writer.Write(height);
        writer.Write(mipCount);
        if (match.PremultiplyBc3)
        {
            if (ReadInt(dds, 12) != height || ReadInt(dds, 16) != width || ReadInt(dds, 112) != 0 ||
                mipCount != 1 || ReadInt(dds, 28) is < 0 or > 1)
                throw new InvalidDataException($"Unexpected BC3 DDS dimensions: {match.Path}.");
            var rgba = Bc3Texture.DecodePremultiplied(dds.AsSpan(ddsHeader), width, height);
            writer.Write(rgba.Length);
            writer.Write(rgba);
        }
        else
        {
            var offset = ddsHeader;
            for (var mip = 0; mip < mipCount; mip++)
            {
                var length = Bc1Texture.ByteCount(Math.Max(1, width >> mip), Math.Max(1, height >> mip));
                if (length > dds.Length - offset)
                    throw new InvalidDataException($"Truncated BC1 mip: {match.Path}.");
                writer.Write(length);
                writer.Write(dds.AsSpan(offset, length));
                offset += length;
            }
            if (offset != dds.Length)
                throw new InvalidDataException($"Unexpected data after BC1 mips: {match.Path}.");
        }
        var result = stream.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(6), result.Length);
        return VerifyOutput(match, result);
    }

    private static byte[] WriteCharacterAtlas(TextureMatch match, byte[] phone, byte[] dds)
    {
        const int ddsHeader = 128;
        var (width, height, mipCount) = (match.Width, match.Height, match.MipCount);
        var phoneSize = width / 2;
        var phonePixels = Bc1Texture.Decode(phone.AsSpan(TextureHeader + sizeof(int), ReadInt(phone, TextureHeader)),
            phoneSize, phoneSize);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(phone.AsSpan(0, XnbHeader));
        writer.Write(0); // SurfaceFormat.Color keeps the blended eye detail outside BC1 blocks.
        writer.Write(width);
        writer.Write(height);
        writer.Write(mipCount);
        byte[] previous = [];
        var offset = ddsHeader;
        for (var mip = 0; mip < mipCount; mip++)
        {
            var mipWidth = Math.Max(1, width >> mip);
            var mipHeight = Math.Max(1, height >> mip);
            var length = Bc1Texture.ByteCount(mipWidth, mipHeight);
            if (length > dds.Length - offset)
                throw new InvalidDataException($"Truncated character mip: {match.Path}.");
            var pixels = Bc1Texture.Decode(dds.AsSpan(offset, length), mipWidth, mipHeight);
            if (mip == 0)
                Bc1CharacterAtlas.BlendEyes(phonePixels, pixels, width);
            // At lower resolutions each eye occupies less than one texel.
            else if (mipWidth >= 32)
                Bc1CharacterAtlas.FilterEyeMip(previous, pixels, mipWidth, mip);
            writer.Write(pixels.Length);
            writer.Write(pixels);
            previous = pixels;
            offset += length;
        }
        if (offset != dds.Length)
            throw new InvalidDataException($"Unexpected data after character mips: {match.Path}.");
        var result = stream.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(6), result.Length);
        return result;
    }

    internal static byte[] UpgradeLegacySky(TextureMatch match, byte[] phone, byte[] enhanced)
    {
        var baseMip = enhanced.AsSpan(TextureHeader + sizeof(int), Bc1Texture.ByteCount(match.Width, match.Height));
        return VerifyOutput(match, WriteSky(match, phone, baseMip, null));
    }

    private static byte[] WriteSky(TextureMatch match, byte[] phone, ReadOnlySpan<byte> source, int? cubeMipCount)
    {
        var (width, height, mipCount) = (match.Width, match.Height, match.MipCount);
        var size = TextureHeader;
        for (var mip = 0; mip < mipCount; mip++)
            size += sizeof(int) + Math.Max(1, width >> mip) * Math.Max(1, height >> mip) * 4;
        var xnb = new byte[size];
        phone.AsSpan(0, XnbHeader).CopyTo(xnb);
        BinaryPrimitives.WriteInt32LittleEndian(xnb.AsSpan(6), size);
        // SurfaceFormat.Color (0) at XnbHeader.
        BinaryPrimitives.WriteInt32LittleEndian(xnb.AsSpan(XnbHeader + 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(xnb.AsSpan(XnbHeader + 8), height);
        BinaryPrimitives.WriteInt32LittleEndian(xnb.AsSpan(XnbHeader + 12), mipCount);
        var baseLength = width * height * 4;
        BinaryPrimitives.WriteInt32LittleEndian(xnb.AsSpan(TextureHeader), baseLength);
        var atlas = xnb.AsSpan(TextureHeader + sizeof(int), baseLength);
        if (cubeMipCount is { } count)
            SkyAtlas.Pack(source, height / 2, count, match.FaceTiles!, atlas, width, height);
        else
            SkyAtlas.RepackLegacy(source, atlas, width, height);

        // Preserve the authored phone mip chain below the new base level.
        var targetOffset = TextureHeader + sizeof(int) + baseLength;
        var phoneOffset = TextureHeader;
        for (var mip = 1; mip < mipCount; mip++)
        {
            var mipWidth = Math.Max(1, width >> mip);
            var mipHeight = Math.Max(1, height >> mip);
            var length = mipWidth * mipHeight * 4;
            BinaryPrimitives.WriteInt32LittleEndian(xnb.AsSpan(targetOffset), length);
            var target = xnb.AsSpan(targetOffset + sizeof(int), length);
            var phoneLength = ReadInt(phone, phoneOffset);
            Bc1Texture.Decode(phone.AsSpan(phoneOffset + sizeof(int), phoneLength), mipWidth, mipHeight, target);
            targetOffset += sizeof(int) + length;
            phoneOffset += sizeof(int) + phoneLength;
        }
        return xnb;
    }

    private static byte[] VerifyOutput(TextureMatch match, byte[] bytes)
    {
        if (Hash(bytes) != match.OutputHash)
            throw new InvalidDataException($"Converted XNB fingerprint mismatch: {match.Path}.");
        return bytes;
    }

    internal static void PreservePhoneFace(TextureMatch match, byte[] phone, byte[] enhanced)
    {
        var originalWidth = ReadInt(phone, XnbHeader + 4);
        var originalHeight = ReadInt(phone, XnbHeader + 8);
        if (match.PhoneFaceRegion is not { } region ||
            match.Width != 2 * originalWidth || match.Height != 2 * originalHeight ||
            match.Width % 8 != 0 || match.MipCount != ReadInt(phone, XnbHeader + 12) + 1 ||
            region.Left < 0 || region.Right <= region.Left || region.Right > originalWidth ||
            region.Top < 0 || region.Bottom <= region.Top || region.Bottom > originalHeight)
            throw new InvalidDataException($"Unexpected character atlas layout: {match.Path}.");

        Bc1CharacterAtlas.PreserveFace(phone.AsSpan(XnbHeader + 16), enhanced.AsSpan(XnbHeader + 16),
            match.Width, match.MipCount, region);
    }

    private static AssetCatalog ReadCatalog()
    {
        using var stream = typeof(EnhancedTextureCatalog).Assembly.GetManifestResourceStream("Port.Prepare.EnhancedAssets.json")
            ?? throw new InvalidOperationException("Missing enhanced asset catalog.");
        return JsonSerializer.Deserialize<AssetCatalog>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("Empty enhanced asset catalog.");
    }

    private static int ReadInt(byte[] bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));

    private sealed record AssetCatalog(TextureMatch[] Textures, AudioMatch[] Music, AudioMatch[] Effects);

    internal sealed record TextureMatch(string Path, string Pc, string? Xbox, bool AutumnTale, string PhoneHash,
        string DdsHash, string OutputHash, int Width, int Height, int MipCount, int[]? FaceTiles = null,
        bool PremultiplyBc3 = false, Bc1CharacterAtlas.Region? PhoneFaceRegion = null, string? LegacyOutputHash = null,
        string? PhoneFaceOutputHash = null);

    internal sealed record AudioMatch(string Name, string? Pc, string? WavHash, int Duration,
        string? XboxBank, int XboxIndex, bool AutumnTale, string? PhoneHash, int XboxLeadMilliseconds)
    {
        internal bool IsEffect => PhoneHash is not null;
        internal string EffectPath => $"Content/audio/sfx/{Name}.xnb";
        internal bool Offers(TextureDonor donor) => donor.IsPc ? Pc is not null :
            XboxBank is not null && (donor.Par is not null) == AutumnTale;
    }

    internal sealed record TextureDonor(string Name, int Length = 0, string? Fingerprint = null, string? Par = null)
    {
        internal bool IsPc => Name == "PC";
        public bool Offers(TextureMatch match) => IsPc || (match.Xbox is not null && (Par is not null) == match.AutumnTale);
    }
}
