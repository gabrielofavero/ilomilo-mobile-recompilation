using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Port.IosGame;

internal static class XapContent
{
    internal const string Cubemap = "Content/gfx/textures/skybox/rimlightmap.xnb";
    private const string ReaderNamespace = "Microsoft.Xna.Framework.Content.";

    public static void Prepare(Stream source, string payload, Action<string, string> convertMusic)
    {
        source.Position = 0;
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        var music = new List<string>();
        // The assembly importer fingerprints this archive before any content is extracted.
        foreach (var entry in archive.Entries)
        {
            if (!entry.FullName.StartsWith("Content/", StringComparison.Ordinal) || entry.Name.Length == 0)
                continue;
            var path = Path.GetFullPath(Path.Combine(payload, entry.FullName));
            if (!path.StartsWith(Path.Combine(payload, "Content") + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException("The XAP content path leaves the content directory.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
            if (Path.GetExtension(path) == ".wma")
                music.Add(path);
        }

        var cube = Path.Combine(payload, Cubemap);
        File.WriteAllBytes(cube, ConvertCubemap(File.ReadAllBytes(cube)));
        foreach (var sourcePath in music)
        {
            var song = Path.ChangeExtension(sourcePath, ".xnb");
            var audio = Path.ChangeExtension(sourcePath, ".m4a");
            var rewritten = RewriteSong(File.ReadAllBytes(song), Path.GetFileName(sourcePath), Path.GetFileName(audio));
            convertMusic(sourcePath, audio);
            File.WriteAllBytes(song, rewritten);
            File.Delete(sourcePath);
        }
    }

    public static void ConvertMusic(string source, string destination)
    {
        var status = ConvertWma(source, destination);
        if (status != 0 || new FileInfo(destination).Length == 0)
            throw new InvalidDataException($"Could not convert {Path.GetFileName(source)} to AAC (status {status}).");
    }

    [DllImport("__Internal", EntryPoint = "ilomilo_convert_wma")]
    private static extern int ConvertWma([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);

    public static void ConvertDonorMusic(string source, string destination)
    {
        var status = ConvertDonorWav(source, destination);
        if (status != 0 || new FileInfo(destination).Length == 0)
            throw new InvalidDataException($"Could not convert {Path.GetFileName(source)} to Apple Lossless (status {status}).");
    }

    [DllImport("__Internal", EntryPoint = "ilomilo_convert_donor_wav")]
    private static extern int ConvertDonorWav([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);

    public static void ConvertDonorEffect(string source, string destination)
    {
        var status = ConvertEffectWav(source, destination);
        if (status != 0 || new FileInfo(destination).Length == 0)
            throw new InvalidDataException($"Could not decode {Path.GetFileName(source)} to PCM (status {status}).");
    }

    [DllImport("__Internal", EntryPoint = "ilomilo_convert_effect_wav")]
    private static extern int ConvertEffectWav([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);

    internal static byte[] RewriteSong(byte[] data, string originalName, string newName, int? durationMilliseconds = null)
    {
        using var reader = new BinaryReader(new MemoryStream(data));
        var readers = ReadHeader(reader, ReaderNamespace + "SongReader");
        var start = (int)reader.BaseStream.Position;
        if (reader.ReadString() != originalName)
            throw new InvalidDataException($"Unexpected Song reference for {originalName}.");
        var duration = (int)reader.BaseStream.Position;
        var durationReader = reader.Read7BitEncodedInt() - 1;
        if (durationReader < 0 || durationReader >= readers.Length ||
            readers[durationReader] != ReaderNamespace + "Int32Reader" || reader.ReadInt32() <= 0 ||
            reader.BaseStream.Position != data.Length)
            throw new InvalidDataException($"Unexpected Song duration for {originalName}.");

        using var result = new MemoryStream();
        using var writer = new BinaryWriter(result);
        writer.Write(data.AsSpan(0, start));
        writer.Write(newName);
        if (durationMilliseconds is { } replacement)
        {
            writer.Write(data.AsSpan(duration, data.Length - duration - sizeof(int)));
            writer.Write(replacement);
        }
        else
        {
            writer.Write(data.AsSpan(duration));
        }
        return Finish(result);
    }

    private static byte[] ConvertCubemap(byte[] data)
    {
        using var reader = new BinaryReader(new MemoryStream(data));
        ReadHeader(reader, ReaderNamespace + "TextureCubeReader");
        var start = (int)reader.BaseStream.Position;
        if (reader.ReadInt32() != 4 || reader.ReadInt32() != 16 || reader.ReadInt32() != 5)
            throw new InvalidDataException("Unexpected BC1 cubemap layout.");

        using var result = new MemoryStream();
        using var writer = new BinaryWriter(result);
        writer.Write(data.AsSpan(0, start));
        writer.Write(0); // SurfaceFormat.Color
        writer.Write(16);
        writer.Write(5);
        for (var face = 0; face < 6; face++)
        {
            for (var size = 16; size >= 1; size /= 2)
            {
                var blocks = (size + 3) / 4;
                if (reader.ReadInt32() != blocks * blocks * 8)
                    throw new InvalidDataException("Unexpected BC1 mip size.");
                var pixels = new byte[size * size * 4];
                for (var y = 0; y < size; y += 4)
                    for (var x = 0; x < size; x += 4)
                        DecodeBlock(reader, pixels, size, x, y);
                writer.Write(pixels.Length);
                writer.Write(pixels);
            }
        }
        if (reader.BaseStream.Position != data.Length)
            throw new InvalidDataException("Unexpected data after the cubemap mips.");
        return Finish(result);
    }

    private static void DecodeBlock(BinaryReader reader, byte[] pixels, int size, int x, int y)
    {
        var first = reader.ReadUInt16();
        var second = reader.ReadUInt16();
        var indices = reader.ReadUInt32();
        Span<byte> palette = stackalloc byte[16];
        ExpandRgb565(first, palette);
        ExpandRgb565(second, palette[4..]);
        for (var channel = 0; channel < 4; channel++)
        {
            var a = palette[channel];
            var b = palette[channel + 4];
            palette[channel + 8] = (byte)(first > second ? (2 * a + b) / 3 : (a + b) / 2);
            palette[channel + 12] = (byte)(first > second ? (a + 2 * b) / 3 : 0);
        }
        for (var row = 0; row < Math.Min(4, size - y); row++)
        {
            for (var column = 0; column < Math.Min(4, size - x); column++)
            {
                var index = (int)((indices >> (2 * (4 * row + column))) & 3);
                palette.Slice(4 * index, 4).CopyTo(pixels.AsSpan(4 * ((y + row) * size + x + column), 4));
            }
        }
    }

    private static void ExpandRgb565(ushort color, Span<byte> output)
    {
        var red = color >> 11;
        var green = (color >> 5) & 63;
        var blue = color & 31;
        output[0] = (byte)((red << 3) | (red >> 2));
        output[1] = (byte)((green << 2) | (green >> 4));
        output[2] = (byte)((blue << 3) | (blue >> 2));
        output[3] = 255;
    }

    private static string[] ReadHeader(BinaryReader reader, string expectedReader)
    {
        if (!reader.ReadBytes(6).AsSpan().SequenceEqual("XNBm\x05\0"u8) ||
            reader.ReadInt32() != reader.BaseStream.Length)
            throw new InvalidDataException("Unsupported XNB header.");
        var readers = new string[reader.Read7BitEncodedInt()];
        for (var i = 0; i < readers.Length; i++)
        {
            readers[i] = reader.ReadString().Split(',', 2)[0];
            reader.ReadInt32();
        }
        var shared = reader.Read7BitEncodedInt();
        var root = reader.Read7BitEncodedInt() - 1;
        if (shared != 0 || root < 0 || root >= readers.Length || readers[root] != expectedReader)
            throw new InvalidDataException($"Unexpected XNB layout for {expectedReader}.");
        return readers;
    }

    private static byte[] Finish(MemoryStream stream)
    {
        var output = stream.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(6), output.Length);
        return output;
    }
}
