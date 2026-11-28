using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace Port.Bridge;

public static class ReadableBuffers
{
    private static readonly ConditionalWeakTable<GraphicsResource, byte[]> Copies = new();

    public static void Remember(GraphicsResource buffer, byte[] data) => Copies.AddOrUpdate(buffer, data);

    internal static bool TryRead<T>(GraphicsResource buffer, T[] data, int start, int count) where T : struct
    {
        if (!Copies.TryGetValue(buffer, out var source))
            return false;
        var target = MemoryMarshal.AsBytes(data.AsSpan(start, count));
        source.AsSpan(0, target.Length).CopyTo(target);
        return true;
    }
}
