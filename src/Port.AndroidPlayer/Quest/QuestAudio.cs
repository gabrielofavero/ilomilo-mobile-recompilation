using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;

namespace Port.AndroidPlayer.Quest;

internal sealed class QuestAudio(Action<string> log) : IDisposable
{
    private static readonly FieldInfo SongPath = typeof(Song).GetField("_filePath", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(Song).FullName, "_filePath");

    private readonly AudioListener listener = new();
    private readonly AudioEmitter emitter = new() { Position = new Vector3(0, 0, -2) };
    private Song? current;
    private PcmStream? pcm;
    private DynamicSoundEffectInstance? sound;
    private bool wasMuted;
    private bool ownsMute;

    public void Update(bool tracking, Quaternion rotation, Vector3 position)
    {
        var playing = MediaPlayer.State == MediaState.Playing ? MediaPlayer.Queue.ActiveSong : null;
        if (playing != current)
        {
            Stop();
            current = playing;
            if (playing is not null)
                Open(playing);
        }
        if (sound is null)
            return;
        if (!tracking)
        {
            if (sound.State == SoundState.Playing)
                sound.Pause();
            return;
        }

        try
        {
            listener.Position = position;
            listener.Forward = Vector3.Transform(Vector3.Forward, rotation);
            listener.Up = Vector3.Transform(Vector3.Up, rotation);
            sound.Volume = wasMuted ? 0 : MediaPlayer.Volume;
            FillBuffers();
            if (sound.PendingBufferCount != 0)
            {
                if (sound.State == SoundState.Paused)
                    sound.Resume();
                else if (sound.State == SoundState.Stopped)
                    sound.Play();
            }
            sound.Apply3D(listener, emitter);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or InstancePlayLimitException)
        {
            Stop();
            current = playing;
            log($"Quest spatial soundtrack stopped. {error.Message}");
        }
    }

    private void Open(Song song)
    {
        var source = (string?)SongPath.GetValue(song);
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || !uri.IsFile)
            return;
        try
        {
            pcm = new PcmStream(uri.LocalPath, MediaPlayer.PlayPosition);
            sound = new DynamicSoundEffectInstance(pcm.SampleRate, AudioChannels.Mono);
            wasMuted = MediaPlayer.IsMuted;
            MediaPlayer.IsMuted = true;
            ownsMute = true;
            log($"Quest spatial soundtrack: {song.Name}.");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
        {
            Stop();
            current = song;
            log($"Quest spatial soundtrack could not open {song.Name}. {error.Message}");
        }
    }

    private void FillBuffers()
    {
        while (sound!.PendingBufferCount < 3)
        {
            var bytes = pcm!.Read(MediaPlayer.IsRepeating);
            if (bytes == 0)
                break;
            sound.SubmitBuffer(pcm.Samples, 0, bytes);
        }
    }

    public void Stop()
    {
        sound?.Dispose();
        sound = null;
        pcm?.Dispose();
        pcm = null;
        current = null;
        if (ownsMute)
        {
            MediaPlayer.IsMuted = wasMuted;
            ownsMute = false;
        }
    }

    public void Dispose() => Stop();

    private sealed class PcmStream : IDisposable
    {
        private const int FramesPerBuffer = 4096;
        private readonly FileStream file;
        private readonly int channels;
        private readonly long dataStart;
        private readonly long dataEnd;
        private readonly byte[] stereo = new byte[FramesPerBuffer * 4];

        public int SampleRate { get; }
        public byte[] Samples { get; } = new byte[FramesPerBuffer * 2];

        public PcmStream(string path, TimeSpan playbackPosition)
        {
            file = File.OpenRead(path);
            try
            {
                using var wav = new BinaryReader(file, System.Text.Encoding.ASCII, leaveOpen: true);
                if (wav.ReadUInt32() != 0x46464952) // RIFF
                    throw new InvalidDataException("Import the original XAP to use the PCM soundtrack.");
                wav.ReadUInt32();
                if (wav.ReadUInt32() != 0x45564157) // WAVE
                    throw new InvalidDataException("Expected a WAVE file.");
                while (file.Length - file.Position >= 8)
                {
                    var chunk = wav.ReadUInt32();
                    var length = wav.ReadUInt32();
                    var end = file.Position + length;
                    if (end > file.Length)
                        throw new InvalidDataException("Truncated WAVE chunk.");
                    if (chunk == 0x20746d66 && length >= 16) // fmt
                    {
                        var format = wav.ReadUInt16();
                        channels = wav.ReadUInt16();
                        SampleRate = wav.ReadInt32();
                        wav.ReadUInt32(); // Average bytes per second.
                        var stride = wav.ReadUInt16();
                        var bits = wav.ReadUInt16();
                        if (format != 1 || channels is < 1 or > 2 || bits != 16 || stride != channels * 2 ||
                            SampleRate is < 8000 or > 48000)
                            throw new InvalidDataException("Expected 16-bit mono or stereo PCM.");
                    }
                    else if (chunk == 0x61746164 && SampleRate != 0 && length >= channels * 2) // data
                    {
                        dataStart = file.Position;
                        dataEnd = end - length % (channels * 2);
                        var frame = (long)(playbackPosition.TotalSeconds * SampleRate);
                        var frames = (dataEnd - dataStart) / (channels * 2);
                        file.Position += Math.Clamp(frame, 0, frames - 1) * channels * 2;
                        return;
                    }
                    file.Position = end + (length & 1);
                }
                throw new InvalidDataException("The WAVE file has no PCM data.");
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        public int Read(bool loop)
        {
            if (loop && file.Position == dataEnd)
                file.Position = dataStart;
            var frames = (int)Math.Min(FramesPerBuffer, (dataEnd - file.Position) / (channels * 2));
            var bytes = frames * 2;
            if (channels == 1)
            {
                file.ReadExactly(Samples.AsSpan(0, bytes));
                return bytes;
            }
            file.ReadExactly(stereo.AsSpan(0, bytes * 2));
            var input = MemoryMarshal.Cast<byte, short>(stereo);
            var output = MemoryMarshal.Cast<byte, short>(Samples.AsSpan());
            for (var i = 0; i < frames; i++)
                output[i] = (short)((input[i * 2] + input[i * 2 + 1]) / 2);
            return bytes;
        }

        public void Dispose() => file.Dispose();
    }
}
