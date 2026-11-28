using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Port.Prepare;

// The catalog accepts the single-copy LIVE layout used by the verified Xbox 360 dumps.
internal sealed class StfsTextureArchive
{
    private const int BlockSize = 0x1000;
    private const int EndOfChain = 0xffffff;
    private const int BlocksPerTable = 170;
    private const int BlocksPerLevelTwo = BlocksPerTable * BlocksPerTable;

    private readonly Stream source;
    private readonly int dataOffset;
    private readonly Dictionary<string, Entry> files = new(StringComparer.OrdinalIgnoreCase);

    public StfsTextureArchive(Stream source)
    {
        this.source = source;
        Span<byte> header = stackalloc byte[0x381];
        ReadAt(0, header);
        if (!header[..4].SequenceEqual("LIVE"u8) || header[0x37b] != 1)
            throw new InvalidDataException("Unsupported Xbox 360 package layout.");
        var headerSize = BinaryPrimitives.ReadUInt32BigEndian(header[0x340..]);
        if (headerSize < header.Length || headerSize > 0x10000)
            throw new InvalidDataException("Invalid Xbox 360 package header size.");
        dataOffset = ((int)headerSize + BlockSize - 1) / BlockSize * BlockSize;
        var tableBlocks = BinaryPrimitives.ReadUInt16LittleEndian(header[0x37c..]);
        if (tableBlocks is 0 or > 128)
            throw new InvalidDataException("Invalid Xbox 360 file table size.");
        var block = ReadUInt24LittleEndian(header[0x37e..]);
        var table = new byte[BlockSize];
        var directory = new Dictionary<int, string>();
        var seen = new HashSet<int>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < tableBlocks; index++)
        {
            block = ReadBlock(block, table, seen);
            for (var offset = 0; offset < BlockSize; offset += 64)
            {
                var entry = table.AsSpan(offset, 64);
                if (entry[0] == 0)
                    break;
                var length = entry[0x28] & 0x3f;
                if (length is 0 or > 40)
                    throw new InvalidDataException("Invalid Xbox 360 file name length.");
                var name = Encoding.UTF8.GetString(entry[..length]);
                if (name is "." or ".." || name.AsSpan().ContainsAny('/', '\\', '\0'))
                    throw new InvalidDataException("Invalid Xbox 360 file path.");
                var parent = BinaryPrimitives.ReadUInt16BigEndian(entry[0x32..]);
                var path = name;
                if (parent != ushort.MaxValue)
                {
                    if (!directory.TryGetValue(parent, out var parentPath))
                        throw new InvalidDataException("Invalid Xbox 360 file table parent.");
                    path = parentPath + "/" + name;
                }
                if (!paths.Add(path))
                    throw new InvalidDataException($"Ambiguous Xbox 360 path: {path}.");
                if ((entry[0x28] & 0x80) != 0)
                    directory.Add((index * BlockSize + offset) / 64, path);
                else
                    files.Add(path, new(path, ReadUInt24LittleEndian(entry[0x2f..]),
                        BinaryPrimitives.ReadUInt32BigEndian(entry[0x34..]), ReadUInt24LittleEndian(entry[0x2c..])));
            }
        }
        if (block != EndOfChain)
            throw new InvalidDataException("Invalid Xbox 360 file table chain length.");
    }

    public byte[] Read(string path, int maxBytes)
    {
        if (!files.TryGetValue(path, out var entry) || entry.Path != path || entry.Length > maxBytes ||
            entry.Blocks != (entry.Length + BlockSize - 1) / BlockSize)
            throw new InvalidDataException($"Missing or invalid Xbox 360 member: {path}.");
        var result = new byte[(int)entry.Length];
        var table = new byte[BlockSize];
        var block = entry.Block;
        var seen = new HashSet<int>();
        for (var offset = 0; offset < result.Length; offset += BlockSize)
        {
            block = ReadBlock(block, table, seen);
            table.AsSpan(0, Math.Min(BlockSize, result.Length - offset)).CopyTo(result.AsSpan(offset));
        }
        if (block != EndOfChain)
            throw new InvalidDataException($"Invalid Xbox 360 member chain length: {path}.");
        return result;
    }

    private int ReadBlock(int block, Span<byte> data, HashSet<int> seen)
    {
        if (!seen.Add(block) || block >= source.Length / BlockSize || block == EndOfChain)
            throw new InvalidDataException("Invalid Xbox 360 block chain.");

        // Data blocks are interleaved with 170-entry hash tables and their parent tables.
        var physical = block + block / BlocksPerTable + 1;
        if (block >= BlocksPerTable)
            physical += block / BlocksPerLevelTwo + 1;
        if (block >= BlocksPerLevelTwo)
            physical++;
        var table = block < BlocksPerTable ? 0 :
            block / BlocksPerTable * (BlocksPerTable + 1) + block / BlocksPerLevelTwo + 1 +
            (block >= BlocksPerLevelTwo ? 1 : 0);
        Span<byte> hashEntry = stackalloc byte[24];
        ReadAt(dataOffset + (long)table * BlockSize + block % BlocksPerTable * hashEntry.Length, hashEntry);
        ReadAt(dataOffset + (long)physical * BlockSize, data);
        Span<byte> hash = stackalloc byte[20];
        SHA1.HashData(data, hash);
        if (!hash.SequenceEqual(hashEntry[..20]))
            throw new InvalidDataException("Xbox 360 data block fingerprint mismatch.");
        return hashEntry[21] << 16 | hashEntry[22] << 8 | hashEntry[23];
    }

    private void ReadAt(long offset, Span<byte> bytes)
    {
        source.Position = offset;
        source.ReadExactly(bytes);
    }

    private static int ReadUInt24LittleEndian(ReadOnlySpan<byte> value) => value[0] | value[1] << 8 | value[2] << 16;

    private sealed record Entry(string Path, int Block, uint Length, int Blocks);
}
