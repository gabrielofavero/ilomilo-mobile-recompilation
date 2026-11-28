using System.Buffers.Binary;

namespace Port.Prepare;

internal static class Bc3Texture
{
    public static byte[] DecodePremultiplied(ReadOnlySpan<byte> blocks, int width, int height)
    {
        if (width <= 0 || height <= 0 || width > 1024 || height > 1024 ||
            width % 4 != 0 || height % 4 != 0 || blocks.Length != width * height)
            throw new InvalidDataException("Unexpected BC3 texture size.");

        var rgba = new byte[width * height * 4];
        Span<int> alpha = stackalloc int[8];
        Span<int> colors = stackalloc int[12];
        for (var y = 0; y < height; y += 4)
        for (var x = 0; x < width; x += 4)
        {
            var block = blocks[..16];
            blocks = blocks[16..];
            alpha[0] = block[0];
            alpha[1] = block[1];
            var steps = alpha[0] > alpha[1] ? 7 : 5;
            for (var i = 1; i < steps; i++)
                alpha[i + 1] = ((steps - i) * alpha[0] + i * alpha[1]) / steps;
            if (steps == 5)
            {
                alpha[6] = 0;
                alpha[7] = 255;
            }
            Decode565(BinaryPrimitives.ReadUInt16LittleEndian(block[8..]), colors);
            Decode565(BinaryPrimitives.ReadUInt16LittleEndian(block[10..]), colors[3..]);
            for (var i = 0; i < 3; i++)
            {
                colors[6 + i] = (2 * colors[i] + colors[3 + i]) / 3;
                colors[9 + i] = (colors[i] + 2 * colors[3 + i]) / 3;
            }

            var alphaIndices = BinaryPrimitives.ReadUInt64LittleEndian(block) >> 16;
            var colorIndices = BinaryPrimitives.ReadUInt32LittleEndian(block[12..]);
            for (var i = 0; i < 16; i++)
            {
                var opacity = alpha[(int)(alphaIndices & 7)];
                var color = (int)(colorIndices & 3) * 3;
                var pixel = ((y + i / 4) * width + x + i % 4) * 4;
                for (var channel = 0; channel < 3; channel++)
                    rgba[pixel + channel] = (byte)((colors[color + channel] * opacity + 127) / 255);
                rgba[pixel + 3] = (byte)opacity;
                alphaIndices >>= 3;
                colorIndices >>= 2;
            }
        }
        return rgba;
    }

    private static void Decode565(int value, Span<int> color)
    {
        var red = value >> 11;
        var green = (value >> 5) & 63;
        var blue = value & 31;
        color[0] = (red << 3) | (red >> 2);
        color[1] = (green << 2) | (green >> 4);
        color[2] = (blue << 3) | (blue >> 2);
    }
}
