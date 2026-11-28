using System.Buffers.Binary;

namespace Port.Prepare;

internal sealed class XboxWaveBank
{
    private readonly byte[] bank;
    private readonly int entries;
    private readonly uint count;
    private readonly int waves;
    private readonly uint waveBytes;

    public XboxWaveBank(byte[] bank)
    {
        this.bank = bank;
        if (bank.Length < 52 || !bank.AsSpan(0, 12).SequenceEqual("DNBW\0\0\0.\0\0\0,"u8))
            throw new InvalidDataException("Unsupported Xbox wave bank header.");
        var info = ReadOffset(12, 84);
        count = Read(info + 4);
        if (count is 0 or > 4096 || Read(info + 72) != 24 || Read(24) != count * 24)
            throw new InvalidDataException("Unsupported Xbox wave bank entry layout.");
        entries = ReadOffset(20, count * 24);
        waveBytes = Read(48);
        waves = ReadOffset(44, waveBytes);
    }

    public (byte[] Wav, int Duration) ReadWave(int index)
    {
        if (index < 0 || index >= count)
            throw new InvalidDataException("Xbox wave bank index is out of range.");
        var entry = entries + index * 24;
        var samples = Read(entry) >> 4;
        var format = Read(entry + 4);
        var offset = Read(entry + 8);
        var length = Read(entry + 12);
        var loopStart = Read(entry + 16);
        var loopLength = Read(entry + 20);
        var channels = (format >> 2) & 7;
        var rate = (format >> 5) & 0x3ffff;
        var codec = format & 3;
        if (codec > 1 || channels is < 1 or > 2 || rate is < 43000 or > 45000 ||
            samples == 0 || samples > rate * 300 || length is 0 or > 8 * 1024 * 1024 ||
            offset > waveBytes || length > waveBytes - offset ||
            loopStart > samples || loopLength > samples - loopStart)
            throw new InvalidDataException("Invalid Xbox wave bank entry.");

        var data = bank.AsSpan(waves + (int)offset, (int)length);
        var duration = (int)Math.Round(samples * 1000.0 / rate);
        if (codec == 0)
        {
            if (format >> 31 != 1 || length != samples * channels * 2)
                throw new InvalidDataException("Invalid Xbox PCM entry.");
            using var pcm = new MemoryStream(44 + (int)length);
            using var header = new BinaryWriter(pcm);
            header.Write("RIFF"u8);
            header.Write(length + 36);
            header.Write("WAVEfmt "u8);
            header.Write(16);
            header.Write((ushort)1);
            header.Write((ushort)channels);
            header.Write(rate);
            header.Write(rate * channels * 2);
            header.Write((ushort)(channels * 2));
            header.Write((ushort)16);
            header.Write("data"u8);
            header.Write(length);
            for (var offsetInWave = 0; offsetInWave < data.Length; offsetInWave += 2)
                header.Write(BinaryPrimitives.ReadInt16BigEndian(data[offsetInWave..]));
            return (pcm.ToArray(), duration);
        }
        if (length % 2048 != 0)
            throw new InvalidDataException("Unaligned Xbox XMA2 packets.");

        // The WAV header gives FFmpeg the XMA2 stream parameters stored separately in the bank.
        using var output = new MemoryStream(checked((int)length + 80));
        using var writer = new BinaryWriter(output);
        writer.Write("RIFF"u8);
        writer.Write(length + 72);
        writer.Write("WAVEfmt "u8);
        writer.Write(52);
        writer.Write((ushort)0x166);
        writer.Write((ushort)channels);
        writer.Write(rate);
        writer.Write((uint)((ulong)length * rate / samples));
        writer.Write((ushort)2048);
        writer.Write((ushort)16);
        writer.Write((ushort)34);
        writer.Write((ushort)1);
        writer.Write(channels == 2 ? 3u : 4u);
        writer.Write(samples);
        writer.Write(65536u);
        writer.Write(0u);
        writer.Write(samples);
        writer.Write(loopStart);
        writer.Write(loopLength);
        writer.Write((byte)0);
        writer.Write((byte)4);
        writer.Write((ushort)((length + 65535) / 65536));
        writer.Write("data"u8);
        writer.Write(length);
        writer.Write(data);
        return (output.ToArray(), duration);
    }

    private uint Read(int offset) => BinaryPrimitives.ReadUInt32BigEndian(bank.AsSpan(offset, 4));

    private int ReadOffset(int field, uint size)
    {
        var offset = Read(field);
        if (offset > bank.Length || size > bank.Length - offset)
            throw new InvalidDataException("Truncated Xbox wave bank segment.");
        return (int)offset;
    }
}
