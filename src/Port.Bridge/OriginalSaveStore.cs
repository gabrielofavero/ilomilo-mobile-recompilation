using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Port.Bridge;

internal sealed class OriginalSaveStore(string directory, Action<string>? log)
{
    // The game writes its whole padded buffer and reads once into a buffer of at least this size.
    private const int OriginalBufferSize = 4096;
    private const int MaximumSaveSize = 1024 * 1024;
    private const string DocumentsMigrationMarker = ".migrated-to-documents";
    private static readonly string[] SaveNames = ["profile.imp", "savegame.ims"];
    private static ReadOnlySpan<byte> Header => "ILOMILO1"u8;
    private readonly object sync = new();

    public static bool IsSaveName(string name) => SaveNames.Contains(name);

    public void MigrateFrom(string legacyDirectory)
    {
        lock (sync)
        {
            var marker = Path.Combine(legacyDirectory, DocumentsMigrationMarker);
            if (!Directory.Exists(legacyDirectory) || File.Exists(marker))
                return;

            Directory.CreateDirectory(directory);
            foreach (var name in SaveNames)
            {
                var path = Path.Combine(directory, name);
                if (Read(path, name, allowLegacy: true) is not null || Read(path + ".previous", name) is not null)
                    continue;

                var legacyPath = Path.Combine(legacyDirectory, name);
                var previous = Read(legacyPath + ".previous", name);
                var data = Read(legacyPath, name, allowLegacy: true) ?? previous;
                if (data is null)
                    continue;

                Publish(path, data);
                if (previous is not null && !data.AsSpan().SequenceEqual(previous))
                    Publish(path + ".previous", previous);
                log?.Invoke($"Migrated {name} to Documents.");
            }

            // Keep the source intact and avoid restoring old progress if the user removes a public save later.
            using var completed = File.Create(marker);
        }
    }

    public Stream? OpenRead(string name)
    {
        lock (sync)
        {
            var path = Path.Combine(directory, name);
            var data = Read(path, name, allowLegacy: true);
            if (data is null && Read(path + ".previous", name) is { } previous)
            {
                log?.Invoke($"Recovered {name} from its previous save.");
                data = previous;
            }
            if (data is null)
                return null;
            log?.Invoke($"Opened {name} for reading.");
            return new MemoryStream(data, writable: false);
        }
    }

    public Stream OpenWrite(string name) => new SaveBuffer(data => Commit(name, data));

    private void Commit(string name, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
            return;
        if (!IsOriginalSave(name, data))
            throw new InvalidDataException($"The game wrote an invalid {name} buffer.");

        lock (sync)
        {
            var path = Path.Combine(directory, name);
            try
            {
                Directory.CreateDirectory(directory);
                if (Read(path, name, allowLegacy: true) is { } previous)
                {
                    if (data.SequenceEqual(previous))
                        return;
                    Publish(path + ".previous", previous);
                }
                Publish(path, data);
                log?.Invoke($"Committed {name}.");
            }
            catch (IOException error)
            {
                log?.Invoke($"Could not commit {name} ({error.GetType().Name}, 0x{error.HResult:X8}).");
                throw;
            }
        }
    }

    private byte[]? Read(string path, string name, bool allowLegacy = false)
    {
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length is >= OriginalBufferSize and <= MaximumSaveSize + 40)
            {
                var bytes = new byte[(int)input.Length];
                input.ReadExactly(bytes);
                if (bytes.AsSpan().StartsWith(Header))
                {
                    var payload = bytes.AsSpan(Header.Length + SHA256.HashSizeInBytes);
                    if (IsOriginalSave(name, payload) && SHA256.HashData(payload).AsSpan()
                        .SequenceEqual(bytes.AsSpan(Header.Length, SHA256.HashSizeInBytes)))
                        return payload.ToArray();
                }
                else if (allowLegacy && IsOriginalSave(name, bytes))
                    return bytes;
            }
            log?.Invoke($"Ignored corrupt {Path.GetFileName(path)}.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (EndOfStreamException)
        {
            log?.Invoke($"Ignored truncated {Path.GetFileName(path)}.");
        }
        return null;
    }

    private static bool IsOriginalSave(string name, ReadOnlySpan<byte> data) =>
        data.Length is >= OriginalBufferSize and <= MaximumSaveSize &&
        (name != "profile.imp" || BinaryPrimitives.ReadUInt32LittleEndian(data) is 23 or 24);

    private static void Publish(string path, ReadOnlySpan<byte> payload)
    {
        var temporary = path + ".pending";
        try
        {
            using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                output.Write(Header);
                output.Write(SHA256.HashData(payload));
                output.Write(payload);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private delegate void SaveCommit(ReadOnlySpan<byte> data);

    private sealed class SaveBuffer(SaveCommit commit) : MemoryStream(OriginalBufferSize)
    {
        private bool closed;

        protected override void Dispose(bool disposing)
        {
            try
            {
                if (disposing && !closed)
                {
                    closed = true;
                    commit(GetBuffer().AsSpan(0, (int)Length));
                }
            }
            finally
            {
                base.Dispose(disposing);
            }
        }
    }
}
