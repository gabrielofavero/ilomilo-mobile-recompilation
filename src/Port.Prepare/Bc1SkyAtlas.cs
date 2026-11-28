using System.Buffers.Binary;

namespace Port.Prepare;

internal static class Bc1SkyAtlas
{
    private const int BlockBytes = 8;

    public static int ByteCount(int width, int height) => ((width + 3) / 4) * ((height + 3) / 4) * BlockBytes;

    // The phone mesh samples a three-by-two atlas in normalized UVs. Transfer the donor's
    // full-resolution faces without decoding or recompressing their BC1 colors.
    public static byte[] Pack(ReadOnlySpan<byte> cube, int faceSize, int mipCount, int[] tiles, int atlasWidth)
    {
        if (mipCount > 10)
            throw new InvalidDataException("Unsupported BC1 cube mip count.");
        var stride = 0;
        for (var mip = 0; mip < mipCount; mip++)
            stride += ByteCount(faceSize >> mip, faceSize >> mip);
        if (cube.Length != stride * 6)
            throw new InvalidDataException("Unexpected BC1 cube size.");

        var size = faceSize / 4;
        var rowBlocks = atlasWidth / 4;
        var output = new byte[ByteCount(atlasWidth, faceSize * 2)];
        for (var tile = 0; tile < tiles.Length; tile++)
        {
            var face = tiles[tile] / 8;
            var transform = tiles[tile] % 8;
            var column = tile % 3;
            var tileX = (column * rowBlocks + 1) / 3;
            var tileWidth = ((column + 1) * rowBlocks + 1) / 3 - tileX;
            var tileY = tile / 3 * size;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < tileWidth; x++)
                {
                    var (sx, sy) = Orient((2 * x + 1) * size / (2 * tileWidth), y, size, transform);
                    var source = cube.Slice(face * stride + (sy * size + sx) * BlockBytes, BlockBytes);
                    var target = output.AsSpan(((tileY + y) * rowBlocks + tileX + x) * BlockBytes, BlockBytes);
                    source.CopyTo(target);
                    if (transform != 0)
                        OrientSelectors(source[4..], target[4..], transform);
                }
            }
        }
        return output;
    }

    private static void OrientSelectors(ReadOnlySpan<byte> source, Span<byte> target, int transform)
    {
        var original = BinaryPrimitives.ReadUInt32LittleEndian(source);
        uint selectors = 0;
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var (sx, sy) = Orient(x, y, 4, transform);
                var selector = (original >> (2 * (sy * 4 + sx))) & 3;
                selectors |= selector << (2 * (y * 4 + x));
            }
        }
        BinaryPrimitives.WriteUInt32LittleEndian(target, selectors);
    }

    private static (int X, int Y) Orient(int x, int y, int size, int transform)
    {
        if ((transform & 4) != 0)
            x = size - 1 - x;
        return (transform & 3) switch
        {
            1 => (size - 1 - y, x),
            2 => (size - 1 - x, size - 1 - y),
            3 => (y, size - 1 - x),
            _ => (x, y)
        };
    }
}
