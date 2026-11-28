using System.Buffers.Binary;

namespace Port.Prepare;

internal static class Bc1CharacterAtlas
{
    private const int BlockSize = 4;
    private const int BlockBytes = 8;

    internal sealed record Region(int Left, int Top, int Right, int Bottom);

    internal static void PreserveFace(ReadOnlySpan<byte> phone, Span<byte> enhanced,
        int width, int mipCount, Region region)
    {
        for (var mip = 0; mip < mipCount; mip++)
        {
            var targetLength = BinaryPrimitives.ReadInt32LittleEndian(enhanced);
            var target = enhanced.Slice(sizeof(int), targetLength);
            var sourceLength = BinaryPrimitives.ReadInt32LittleEndian(phone);
            var source = phone.Slice(sizeof(int), sourceLength);
            var targetRow = (Math.Max(1, width >> mip) + BlockSize - 1) / BlockSize;
            var sourceRow = mip == 0 ? targetRow / 2 : targetRow;
            var scale = mip == 0 ? 2 : 1;

            // The face bounds are in phone base-mip pixels. Round out to whole BC1 blocks.
            var blockExtent = BlockSize << mip;
            var left = 2 * region.Left / blockExtent;
            var top = 2 * region.Top / blockExtent;
            var right = (2 * region.Right + blockExtent - 1) / blockExtent;
            var bottom = (2 * region.Bottom + blockExtent - 1) / blockExtent;
            for (var y = top; y < bottom; y++)
            {
                for (var x = left; x < right; x++)
                {
                    var original = source.Slice((y / scale * sourceRow + x / scale) * BlockBytes, BlockBytes);
                    var replacement = target.Slice((y * targetRow + x) * BlockBytes, BlockBytes);
                    original.CopyTo(replacement);
                    if (mip == 0)
                        EnlargeQuadrant(original[4..], replacement[4..], x % 2 * 2, y % 2 * 2);
                }
            }

            enhanced = enhanced[(sizeof(int) + targetLength)..];
            // The donor adds one larger mip. Its second mip uses the phone base mip again.
            if (mip > 0)
                phone = phone[(sizeof(int) + sourceLength)..];
        }
    }

    private static void EnlargeQuadrant(ReadOnlySpan<byte> source, Span<byte> target, int left, int top)
    {
        // Keep the original color endpoints and expand each selector into a 2-by-2 group.
        var original = BinaryPrimitives.ReadUInt32LittleEndian(source);
        uint selectors = 0;
        for (var y = 0; y < BlockSize; y++)
        {
            for (var x = 0; x < BlockSize; x++)
            {
                var sourcePixel = (top + y / 2) * BlockSize + left + x / 2;
                var selector = (original >> (2 * sourcePixel)) & 3;
                selectors |= selector << (2 * (y * BlockSize + x));
            }
        }
        BinaryPrimitives.WriteUInt32LittleEndian(target, selectors);
    }
}
