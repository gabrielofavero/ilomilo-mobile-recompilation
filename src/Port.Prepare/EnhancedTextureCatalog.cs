using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Port.Prepare;

internal static class EnhancedTextureCatalog
{
    // The fingerprinted phone textures share this uncompressed Texture2D reader header.
    private const int XnbHeader = 167;

    // Order determines the recorded source for equivalent textures offered in one scan.
    internal static readonly TextureDonor[] Donors =
    [
        new("PC", 234533413, "f24e876d4ffe4619ab4559050b43b11a2274bbf3c40e4529b15db8eda906c68b"),
        new("Xbox 360", 262086656, "768cb2b1cef283aa5793e63a84e52c181fb0a090ab510eaa5d7df7fd34153748"),
        new("Xbox 360 Autumn Tale", 15822848, "b56d98c33e6ea30bd054a12abbe825540b6c5ada19f60229fcd3707e553cf872",
            "dlc1.par")
    ];

    private static readonly AssetCatalog Catalog = ReadCatalog();

    internal static TextureMatch[] Matches => Catalog.Textures;
    internal static IEnumerable<AudioMatch> Audio => Catalog.Music.Concat(Catalog.Effects);

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string Hash(Stream stream) => Convert.ToHexStringLower(SHA256.HashData(stream));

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
        else if (match.FaceTiles is { } tiles)
        {
            var faceSize = ReadInt(dds, 16);
            var originalMips = ReadInt(phone, XnbHeader + 12);
            if (tiles.Length != 6 || tiles.Any(tile => tile is < 0 or >= 48) ||
                faceSize != 512 || ReadInt(dds, 12) != faceSize || ReadInt(dds, 112) != 0xfe00 ||
                width != 2 * originalWidth || height != 2 * originalHeight ||
                height != 2 * faceSize || mipCount != (originalMips == 1 ? 1 : originalMips + 1))
                throw new InvalidDataException($"Unexpected BC1 sky texture layout: {match.Path}.");
            // Keep the authored 2:1 atlas and its original smaller mips for the phone mesh and sampler.
            var atlas = Bc1SkyAtlas.Pack(dds.AsSpan(ddsHeader), faceSize, Math.Max(1, ReadInt(dds, 28)), tiles, width);
            writer.Write(atlas.Length);
            writer.Write(atlas);
            if (mipCount > 1)
                writer.Write(phone.AsSpan(XnbHeader + 16));
        }
        else
        {
            if (ReadInt(dds, 12) != height || ReadInt(dds, 16) != width || ReadInt(dds, 28) != mipCount ||
                ReadInt(dds, 112) != 0)
                throw new InvalidDataException($"Unexpected BC1 DDS dimensions: {match.Path}.");
            var offset = ddsHeader;
            for (var mip = 0; mip < mipCount; mip++)
            {
                var length = Bc1SkyAtlas.ByteCount(Math.Max(1, width >> mip), Math.Max(1, height >> mip));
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
        if (match.PhoneFaceRegion is not null)
            PreservePhoneFace(match, phone, result);
        if (Hash(result) != match.OutputHash)
            throw new InvalidDataException($"Converted XNB fingerprint mismatch: {match.Path}.");
        return result;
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
        bool PremultiplyBc3 = false, Bc1CharacterAtlas.Region? PhoneFaceRegion = null, string? LegacyOutputHash = null);

    internal sealed record AudioMatch(string Name, string? Pc, string? WavHash, int Duration,
        string? XboxBank, int XboxIndex, bool AutumnTale, string? PhoneHash, int XboxLeadMilliseconds)
    {
        internal bool IsEffect => PhoneHash is not null;
        internal string EffectPath => $"Content/audio/sfx/{Name}.xnb";
        internal bool Offers(TextureDonor donor) => donor.IsPc ? Pc is not null :
            XboxBank is not null && (donor.Par is not null) == AutumnTale;
    }

    internal sealed record TextureDonor(string Name, int Length, string Fingerprint, string? Par = null)
    {
        internal bool IsPc => Name == "PC";
        public bool Offers(TextureMatch match) => IsPc || (match.Xbox is not null && (Par is not null) == match.AutumnTale);
    }
}
