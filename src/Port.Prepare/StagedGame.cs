using System.Security.Cryptography;

namespace Port.Prepare;

public sealed record StagedGame(string Payload, string Source, ImportedXap? Xap = null, bool FirstImport = false)
{
    // Increment when an import format changes in a way that requires preparing the XAP again.
    private const string ImportDirectory = "ImportedXap-v1";

    public static StagedGame Open(string documents, string support, string configuration, string platform,
        Func<(string Framework, string Bridge, string[] Runtime)> assemblyPaths,
        Action<string, string> convertMusic, string musicExtension, Func<StagedGame?> openLegacy,
        string? selectedXap = null, Action? onImportStarted = null)
    {
        var destination = Path.Combine(support, ImportDirectory);
        Exception? cacheError = null;
        if (Directory.Exists(destination))
        {
            try
            {
                // Previous Android receipts could contain assemblies prepared without the mobile patches.
                var cached = XapAssemblyImport.Open(destination, configuration,
                    requiredPlatform: platform == "android" ? platform : null);
                RequireContent(cached.Payload, musicExtension);
                return new(cached.Payload, "cached XAP");
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                cacheError = error;
            }
        }

        var packages = selectedXap is not null ? [selectedXap] : Directory.EnumerateFiles(documents)
            .Where(path => Path.GetExtension(path).Equals(".xap", StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        var previous = openLegacy();
        if (packages.Length == 0)
        {
            if (previous is not null)
                return previous;
            throw new FileNotFoundException(cacheError is null ? StartupPackages.MissingXap :
                "The installed game files could not be opened. Add or select your ilomilo .xap again.", cacheError);
        }
        if (packages.Length > 1)
            throw new InvalidDataException("Keep one ilomilo .xap in Documents or select the one you want to import.");

        onImportStarted?.Invoke();
        Directory.CreateDirectory(support);
        var staging = Path.Combine(support, "." + ImportDirectory + "-staging");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            using var source = File.OpenRead(packages[0]);
            var (framework, bridge, runtime) = assemblyPaths();
            var prepared = Path.Combine(staging, "prepared");
            var imported = XapAssemblyImport.Prepare(source, prepared, configuration, framework, bridge, runtime, platform);
            XapContent.Prepare(source, imported.Payload, convertMusic, musicExtension);
            RequireContent(imported.Payload, musicExtension);

            if (Directory.Exists(destination))
                Directory.Delete(destination, recursive: true);
            Directory.Move(prepared, destination);
            return new(Path.Combine(destination, "payload"), "new XAP import",
                selectedXap is null ? new(packages[0], imported.Receipt.XapSha256) : null,
                FirstImport: previous is null && cacheError is null);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    private static void RequireContent(string payload, string musicExtension)
    {
        if (!File.Exists(Path.Combine(payload, XapContent.Cubemap)) ||
            !File.Exists(Path.Combine(payload, "Content", "audio", "title" + musicExtension)))
            throw new InvalidDataException("The prepared XAP is missing game content.");
    }

    public static StagedGame? OpenLegacy(string support)
    {
        var versions = Path.Combine(support, "GamePayload");
        var current = Path.Combine(versions, "current");
        if (!File.Exists(current))
            return null;
        var fingerprint = File.ReadAllText(current);
        if (fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigitLower))
            return null;
        var payload = Path.Combine(versions, fingerprint);
        return File.Exists(Path.Combine(payload, "WPGame.dll")) &&
               File.Exists(Path.Combine(payload, "IloMilo.dll")) &&
               File.Exists(Path.Combine(payload, "SkinnedModel.dll")) &&
               Directory.Exists(Path.Combine(payload, "Content")) ? new(payload, "existing prepared content") : null;
    }
}

public sealed record ImportedXap(string Path, string Sha256)
{
    public void Delete()
    {
        try
        {
            using (var source = File.OpenRead(Path))
            {
                if (Convert.ToHexStringLower(SHA256.HashData(source)) != Sha256)
                    throw new IOException("The XAP changed after it was imported.");
            }
            File.Delete(Path);
        }
        catch (FileNotFoundException)
        {
            // The user already removed it.
        }
    }
}
