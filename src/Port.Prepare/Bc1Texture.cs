using System.Buffers.Binary;

namespace Port.Prepare;

internal static class Bc1Texture
{
    internal const int BlockSize = 4;
    internal const int BlockBytes = 8;

    internal static int ByteCount(int width, int height) =>
        ((width + BlockSize - 1) / BlockSize) * ((height + BlockSize - 1) / BlockSize) * BlockBytes;

    internal static byte[] Decode(ReadOnlySpan<byte> blocks, int width, int height)
    {
        var rgba = new byte[width * height * 4];
        Decode(blocks, width, height, rgba);
        return rgba;
    }

    internal static void Decode(ReadOnlySpan<byte> blocks, int width, int height, Span<byte> rgba)
    {
        if (blocks.Length != ByteCount(width, height))
            throw new InvalidDataException("Unexpected BC1 mip size.");

        Span<uint> palette = stackalloc uint[4];
        for (var y = 0; y < height; y += 4)
        for (var x = 0; x < width; x += 4)
        {
            var first = BinaryPrimitives.ReadUInt16LittleEndian(blocks);
            var second = BinaryPrimitives.ReadUInt16LittleEndian(blocks[2..]);
            var selectors = BinaryPrimitives.ReadUInt32LittleEndian(blocks[4..]);
            blocks = blocks[BlockBytes..];
            palette[0] = Expand565(first);
            palette[1] = Expand565(second);
            palette[2] = first > second ? Mix(palette[0], palette[1], 2, 3) : Mix(palette[0], palette[1], 1, 2);
            palette[3] = first > second ? Mix(palette[1], palette[0], 2, 3) : 0;
            for (var row = 0; row < Math.Min(4, height - y); row++)
            for (var column = 0; column < Math.Min(4, width - x); column++)
            {
                var selector = (int)((selectors >> (2 * (row * 4 + column))) & 3);
                var pixel = ((y + row) * width + x + column) * 4;
                BinaryPrimitives.WriteUInt32LittleEndian(rgba[pixel..], palette[selector]);
            }
        }
    }

    private static uint Expand565(uint value)
    {
        var r = value >> 11;
        var g = (value >> 5) & 63;
        var b = value & 31;
        return (r << 3 | r >> 2) | ((g << 2 | g >> 4) << 8) | ((b << 3 | b >> 2) << 16) | 0xff000000;
    }

    private static uint Mix(uint first, uint second, uint weight, uint divisor)
    {
        uint result = 0xff000000;
        for (var shift = 0; shift < 24; shift += 8)
        {
            var a = (first >> shift) & 255;
            var b = (second >> shift) & 255;
            result |= ((a * weight + b) / divisor) << shift;
        }
        return result;
    }
}
