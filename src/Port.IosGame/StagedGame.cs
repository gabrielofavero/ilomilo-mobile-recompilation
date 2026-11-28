using System.Security.Cryptography;
using Microsoft.Xna.Framework;
using Port.Bridge;
using Port.Prepare;

namespace Port.IosGame;

internal sealed record StagedGame(string Payload, string Source, ImportedXap? Xap = null, bool FirstImport = false)
{
    // Increment when an import format changes in a way that requires preparing the XAP again.
    private const string ImportDirectory = "ImportedXap-v1";

    public static StagedGame Open(string documents, string support, string bundle, Action? onImportStarted = null)
    {
        var destination = Path.Combine(support, ImportDirectory);
        var configuration = Path.Combine(bundle, "Preparation");
        Exception? cacheError = null;
        if (Directory.Exists(destination))
        {
            try
            {
                var cached = XapAssemblyImport.Open(destination, configuration);
                RequireContent(cached.Payload);
                return new(cached.Payload, "cached XAP");
            }
            catch (Exception error) when (error is IOException or InvalidDataException or System.Text.Json.JsonException)
            {
                cacheError = error;
            }
        }

        var packages = Directory.EnumerateFiles(documents)
            .Where(path => Path.GetExtension(path).Equals(".xap", StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        var previous = OpenLegacy(support);
        if (packages.Length == 0)
        {
            if (previous is not null)
                return new(previous, "existing prepared content");
            throw new FileNotFoundException(
                "Copy your ilomilo v1.2.0.0 .xap into the app’s Documents, then tap Retry.\n" +
                "For optional texture and audio upgrades, add an Xbox 360 package or a ZIP of ilomilo plus (Windows) assets " +
                "to the same folder.", cacheError);
        }
        if (packages.Length > 1)
            throw new InvalidDataException("Keep one ilomilo .xap in the app’s Documents, then tap Retry.");

        onImportStarted?.Invoke();
        Directory.CreateDirectory(support);
        var staging = Path.Combine(support, "." + ImportDirectory + "-staging");
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        try
        {
            using var source = File.OpenRead(packages[0]);
            var runtimePaths = Directory.GetFiles(bundle, "*.dll").Where(path => Path.GetFileName(path) is
                "mscorlib.dll" or "netstandard.dll" or "System.dll" ||
                Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal) ||
                Path.GetFileName(path).StartsWith("Microsoft.", StringComparison.Ordinal)).ToArray();
            var prepared = Path.Combine(staging, "prepared");
            var imported = XapAssemblyImport.Prepare(source, prepared, configuration, typeof(Game).Assembly.Location,
                typeof(BridgeSession).Assembly.Location, runtimePaths);
            XapContent.Prepare(source, imported.Payload, XapContent.ConvertMusic);
            RequireContent(imported.Payload);

            if (Directory.Exists(destination))
                Directory.Delete(destination, recursive: true);
            Directory.Move(prepared, destination);
            return new(Path.Combine(destination, "payload"), "new XAP import",
                new(packages[0], imported.Receipt.XapSha256), FirstImport: previous is null && cacheError is null);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    private static void RequireContent(string payload)
    {
        if (!File.Exists(Path.Combine(payload, XapContent.Cubemap)) ||
            !File.Exists(Path.Combine(payload, "Content", "audio", "title.m4a")))
            throw new InvalidDataException("The prepared XAP is missing game content.");
    }

    private static string? OpenLegacy(string support)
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
               Directory.Exists(Path.Combine(payload, "Content")) ? payload : null;
    }
}

internal sealed record ImportedXap(string Path, string Sha256)
{
    public void Delete()
    {
        try
        {
            using var source = File.OpenRead(Path);
            if (Convert.ToHexStringLower(SHA256.HashData(source)) != Sha256)
                throw new IOException("The XAP changed after it was imported.");
            File.Delete(Path);
        }
        catch (FileNotFoundException)
        {
            // The user already removed it.
        }
    }
}
