using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Port.Bridge;

namespace Port.Content;

internal static class ReadableBufferReaders
{
    private const string XnaGraphics = ", Microsoft.Xna.Framework.Graphics, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553";

    public static void Register()
    {
        ContentTypeReaderManager.AddTypeCreator("Microsoft.Xna.Framework.Content.VertexBufferReader" + XnaGraphics,
            () => new Vertices());
        ContentTypeReaderManager.AddTypeCreator("Microsoft.Xna.Framework.Content.IndexBufferReader" + XnaGraphics,
            () => new Indices());
    }

    private static GraphicsDevice Device(ContentReader input) =>
        (input.ContentManager.ServiceProvider.GetService(typeof(IGraphicsDeviceService)) as IGraphicsDeviceService)
        ?.GraphicsDevice ?? throw new ContentLoadException("No graphics device for model content.");

    private static byte[] ReadBytes(ContentReader input, int count)
    {
        var data = input.ReadBytes(count);
        if (data.Length != count)
            throw new EndOfStreamException("The model buffer ends before its declared length.");
        return data;
    }

    private sealed class Vertices : ContentTypeReader<VertexBuffer>
    {
        protected override VertexBuffer Read(ContentReader input, VertexBuffer existingInstance)
        {
            var declaration = input.ReadRawObject<VertexDeclaration>();
            var count = checked((int)input.ReadUInt32());
            var data = ReadBytes(input, checked(count * declaration.VertexStride));
            var buffer = new VertexBuffer(Device(input), declaration, count, BufferUsage.None);
            if (data.Length != 0)
                buffer.SetData(data);
            ReadableBuffers.Remember(buffer, data);
            return buffer;
        }
    }

    private sealed class Indices : ContentTypeReader<IndexBuffer>
    {
        protected override IndexBuffer Read(ContentReader input, IndexBuffer existingInstance)
        {
            var shortIndices = input.ReadBoolean();
            var length = input.ReadInt32();
            var width = shortIndices ? 2 : 4;
            if (length < 0 || length % width != 0)
                throw new ContentLoadException("Invalid index buffer length.");
            var data = ReadBytes(input, length);
            var format = shortIndices ? IndexElementSize.SixteenBits : IndexElementSize.ThirtyTwoBits;
            var buffer = existingInstance ?? new IndexBuffer(Device(input), format, length / width, BufferUsage.None);
            if (length != 0)
                buffer.SetData(data);
            ReadableBuffers.Remember(buffer, data);
            return buffer;
        }
    }
}
