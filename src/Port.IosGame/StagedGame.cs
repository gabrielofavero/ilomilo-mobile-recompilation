using System.IO.Compression;
using System.Security.Cryptography;

namespace Port.IosGame;

internal static class StagedGame
{
    private const string ArchiveName = "GamePayload.zip";

    public static string Open(string documents, string support, out bool recoveredPayload)
    {
        recoveredPayload = false;
        var package = Path.Combine(documents, ArchiveName);
        var versions = Path.Combine(support, "GamePayload");
        var current = Path.Combine(versions, "current");
        if (!File.Exists(package))
        {
            if (ReadCurrent(versions, current) is { } installed)
                return installed;
            throw new FileNotFoundException($"Copy {ArchiveName} into the app’s Documents and relaunch.");
        }

        try
        {
            return Stage(package, versions, current);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            var previous = ReadCurrent(versions, current);
            if (previous is null)
                throw;
            recoveredPayload = true;
            return previous;
        }
    }

    private static string Stage(string package, string versions, string current)
    {
        using var input = File.OpenRead(package);
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(input));
        var payload = VersionPath(versions, fingerprint);
        if (!Directory.Exists(payload))
        {
            Directory.CreateDirectory(versions);
            var staging = Path.Combine(versions, ".staging-" + Guid.NewGuid().ToString("N"));
            try
            {
                input.Position = 0;
                using var archive = new ZipArchive(input, ZipArchiveMode.Read);
                if (archive.Entries.Count > 1024 || archive.Entries.Sum(entry => entry.Length) > 64L * 1024 * 1024)
                    throw new InvalidDataException("The staged payload exceeds the supported archive size.");
                if (archive.Entries.Select(entry => entry.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() !=
                    archive.Entries.Count)
                    throw new InvalidDataException("The staged payload contains colliding paths.");
                archive.ExtractToDirectory(staging);
                if (!HasRequiredFiles(staging))
                    throw new InvalidDataException("The staged payload is missing the prepared assemblies or content.");
                Directory.Move(staging, payload);
            }
            finally
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, recursive: true);
            }
        }
        if (!HasRequiredFiles(payload))
            throw new InvalidDataException("The selected payload is missing the prepared assemblies or content.");

        if (!File.Exists(current) || File.ReadAllText(current) != fingerprint)
        {
            File.WriteAllText(current + ".tmp", fingerprint);
            File.Move(current + ".tmp", current, overwrite: true);
        }
        return payload;
    }

    private static string? ReadCurrent(string versions, string current)
    {
        if (!File.Exists(current))
            return null;
        try
        {
            var payload = VersionPath(versions, File.ReadAllText(current));
            return HasRequiredFiles(payload) ? payload : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static bool HasRequiredFiles(string path) =>
        File.Exists(Path.Combine(path, "WPGame.dll")) &&
        File.Exists(Path.Combine(path, "IloMilo.dll")) &&
        File.Exists(Path.Combine(path, "SkinnedModel.dll")) &&
        Directory.Exists(Path.Combine(path, "Content"));

    private static string VersionPath(string versions, string fingerprint)
    {
        if (fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("The staged payload fingerprint is invalid.");
        return Path.Combine(versions, fingerprint);
    }
}
