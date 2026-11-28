using System.Buffers.Binary;

namespace Port.Prepare;

internal static class SoundEffectXnb
{
    public static byte[] Convert(byte[] original, byte[] wave, int leadMilliseconds)
    {
        // Catalog fingerprints identify the uncompressed, single-reader phone SoundEffect XNBs.
        const int headerLength = 67;
        if (original.Length < headerLength + 10 || wave.Length < 44 ||
            !wave.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wave.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Unexpected sound effect container.");

        ReadOnlySpan<byte> format = [], data = [];
        for (var offset = 12; offset <= wave.Length - 8;)
        {
            var tag = wave.AsSpan(offset, 4);
            var length = BinaryPrimitives.ReadInt32LittleEndian(wave.AsSpan(offset + 4));
            offset += 8;
            if (length < 0 || length > wave.Length - offset)
                throw new InvalidDataException("Truncated sound effect WAV chunk.");
            if (tag.SequenceEqual("fmt "u8))
                format = wave.AsSpan(offset, length);
            else if (tag.SequenceEqual("data"u8))
                data = wave.AsSpan(offset, length);
            offset += length + (length & 1);
        }

        if (format.Length < 16 || BinaryPrimitives.ReadUInt16LittleEndian(format) != 1 ||
            BinaryPrimitives.ReadUInt16LittleEndian(format[14..]) != 16)
            throw new InvalidDataException("Expected 16-bit PCM for the sound effect.");
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(format[2..]);
        var rate = BinaryPrimitives.ReadInt32LittleEndian(format[4..]);
        var block = channels * sizeof(short);
        if (channels is < 1 or > 2 || channels != BinaryPrimitives.ReadUInt16LittleEndian(original.AsSpan(headerLength + 6)) ||
            rate is < 43000 or > 45000 || data.IsEmpty || data.Length % block != 0)
            throw new InvalidDataException("Incompatible sound effect sample layout.");
        var lead = (int)Math.Round(rate * leadMilliseconds / 1000.0);
        if (lead < 0 || lead >= data.Length / block)
            throw new InvalidDataException("Invalid sound effect start.");
        data = data[(lead * block)..];
        var samples = data.Length / block;
        var duration = (int)Math.Round(samples * 1000.0 / rate);

        // Reviewed effects play the whole file. Their upgraded loop spans the new sample count.
        using var output = new MemoryStream(headerLength + 38 + data.Length);
        using var writer = new BinaryWriter(output);
        writer.Write(original.AsSpan(0, headerLength));
        writer.Write(18);
        writer.Write(format[..16]);
        writer.Write((ushort)0);
        writer.Write(data.Length);
        writer.Write(data);
        writer.Write(0);
        writer.Write(samples);
        writer.Write(duration);
        var result = output.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(6), result.Length);
        return result;
    }
}
