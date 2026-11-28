using System.Runtime.InteropServices;

namespace Port.Prepare;

internal static class SkyAtlas
{
    private const int UvScale = 1_000_000;
    private const int SampleScale = 256;

    // The five phone sky models use the same inset UV bounds, rounded to millionths.
    private static readonly (int Min, int Max)[] Columns =
        [(1381, 330861), (335363, 664844), (669348, 998828)];
    private static readonly (int Min, int Max)[] Rows = [(2162, 496616), (503377, 997832)];

    internal static void Pack(ReadOnlySpan<byte> cube, int faceSize, int mipCount, int[] tiles,
        Span<byte> atlas, int width, int height)
    {
        if (mipCount is < 1 or > 10)
            throw new InvalidDataException("Unsupported BC1 cube mip count.");
        var faceStride = 0;
        for (var mip = 0; mip < mipCount; mip++)
            faceStride += Bc1Texture.ByteCount(faceSize >> mip, faceSize >> mip);
        if (cube.Length != faceStride * 6)
            throw new InvalidDataException("Unexpected BC1 cube size.");

        var oriented = new byte[faceSize * faceSize * 4];
        var orientedPixels = MemoryMarshal.Cast<byte, uint>(oriented.AsSpan());
        var faceBytes = Bc1Texture.ByteCount(faceSize, faceSize);
        for (var tile = 0; tile < tiles.Length; tile++)
        {
            var face = tiles[tile] / 8;
            var transform = tiles[tile] % 8;
            var pixels = Bc1Texture.Decode(cube.Slice(face * faceStride, faceBytes), faceSize, faceSize);
            var sourcePixels = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
            for (var y = 0; y < faceSize; y++)
            for (var x = 0; x < faceSize; x++)
            {
                var (sx, sy) = Orient(x, y, faceSize, transform);
                orientedPixels[y * faceSize + x] = sourcePixels[sy * faceSize + sx];
            }

            Resample(oriented, faceSize, atlas, width, height, tile);
        }
    }

    internal static void RepackLegacy(ReadOnlySpan<byte> blocks, Span<byte> atlas, int width, int height)
    {
        // The old converter repeated columns of BC1 blocks. It retained every block
        // from each oriented face, so the square faces can be recovered without the DDS.
        var faceSize = height / 2;
        var faceBlockWidth = faceSize / Bc1Texture.BlockSize;
        var atlasBlockWidth = width / Bc1Texture.BlockSize;
        var face = new byte[Bc1Texture.ByteCount(faceSize, faceSize)];
        for (var tile = 0; tile < 6; tile++)
        {
            var column = tile % 3;
            var left = ColumnStart(column, atlasBlockWidth);
            var tileWidth = ColumnStart(column + 1, atlasBlockWidth) - left;
            var top = tile / 3 * faceBlockWidth;
            for (var y = 0; y < faceBlockWidth; y++)
            for (var x = 0; x < tileWidth; x++)
            {
                var source = ((top + y) * atlasBlockWidth + left + x) * Bc1Texture.BlockBytes;
                var faceX = (2 * x + 1) * faceBlockWidth / (2 * tileWidth);
                var target = (y * faceBlockWidth + faceX) * Bc1Texture.BlockBytes;
                blocks.Slice(source, Bc1Texture.BlockBytes).CopyTo(face.AsSpan(target));
            }

            Resample(Bc1Texture.Decode(face, faceSize, faceSize), faceSize, atlas, width, height, tile);
        }
    }

    private static int ColumnStart(int column, int width) => (column * width + 1) / 3;

    private static void Resample(ReadOnlySpan<byte> face, int faceSize, Span<byte> atlas, int width, int height, int tile)
    {
        var column = tile % 3;
        var row = tile / 3;
        var left = ColumnStart(column, width);
        var right = ColumnStart(column + 1, width);
        var top = row * height / 2;
        var bottom = (row + 1) * height / 2;
        var xs = GetSamples(left, right, width, Columns[column], faceSize);
        var ys = GetSamples(top, bottom, height, Rows[row], faceSize);
        for (var y = top; y < bottom; y++)
        {
            var v = ys[y - top];
            for (var x = left; x < right; x++)
            {
                var u = xs[x - left];
                var p00 = (v.Start * faceSize + u.Start) * 4;
                var p01 = (v.Start * faceSize + u.End) * 4;
                var p10 = (v.End * faceSize + u.Start) * 4;
                var p11 = (v.End * faceSize + u.End) * 4;
                var target = (y * width + x) * 4;
                for (var channel = 0; channel < 4; channel++)
                {
                    var above = face[p00 + channel] * (SampleScale - u.Weight) + face[p01 + channel] * u.Weight;
                    var below = face[p10 + channel] * (SampleScale - u.Weight) + face[p11 + channel] * u.Weight;
                    var value = above * (SampleScale - v.Weight) + below * v.Weight;
                    atlas[target + channel] = (byte)((value + SampleScale * SampleScale / 2) / (SampleScale * SampleScale));
                }
            }
        }
    }

    private static Sample[] GetSamples(int start, int end, int extent, (int Min, int Max) bounds, int faceSize)
    {
        var samples = new Sample[end - start];
        for (var i = start; i < end; i++)
        {
            // Clamp the atlas gutter to this face so filtering cannot pick up its neighbor.
            var center = (2L * i + 1) * UvScale / (2 * extent);
            var position = (center - bounds.Min) * faceSize * SampleScale / (bounds.Max - bounds.Min) - SampleScale / 2;
            var sample = (int)Math.Clamp(position, 0, (faceSize - 1) * SampleScale);
            var texel = sample / SampleScale;
            samples[i - start] = new(texel, Math.Min(texel + 1, faceSize - 1), sample % SampleScale);
        }
        return samples;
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

    private readonly record struct Sample(int Start, int End, int Weight);
}
