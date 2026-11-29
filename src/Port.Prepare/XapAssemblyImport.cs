using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Port.Prepare;

public static class XapAssemblyImport
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static ImportedAssemblies Prepare(string xapPath, string destination, string configuration,
        string frameworkPath, string bridgePath, string[] runtimePaths)
    {
        using var source = File.OpenRead(xapPath);
        return Prepare(source, destination, configuration, frameworkPath, bridgePath, runtimePaths);
    }

    public static ImportedAssemblies Prepare(Stream source, string destination, string configuration,
        string frameworkPath, string bridgePath, string[] runtimePaths, string? platform = null)
    {
        source.Position = 0;
        var hash = Convert.ToHexStringLower(SHA256.HashData(source));
        var version = FindVersion(configuration, hash);
        source.Position = 0;
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count != version.ZipEntries)
            throw new InvalidDataException("The XAP entry count does not match the supported version.");

        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        // Publish from the same filesystem, with the receipt alongside the verified output.
        var workspace = Path.Combine(parent, ".import-" + Guid.NewGuid().ToString("N"));
        try
        {
            var original = Path.Combine(workspace, "original");
            var payload = Path.Combine(workspace, "payload");
            var assemblies = OriginalAssemblies(version);
            var paths = assemblies.Keys.Order(StringComparer.Ordinal).ToArray();
            foreach (var path in paths)
            {
                var entry = archive.GetEntry(path) ?? throw new InvalidDataException($"Missing XAP assembly: {path}");
                var target = Path.Combine(original, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using (var input = entry.Open())
                using (var output = File.Create(target))
                    input.CopyTo(output);
                if (HashFile(target) != assemblies[path])
                    throw new InvalidDataException($"XAP assembly fingerprint mismatch: {path}");
            }

            var patches = Read<PatchPlan>(Path.Combine(configuration, version.Id + ".json"));
            var targetPlatform = platform ?? (OperatingSystem.IsAndroid() ? "android" :
                OperatingSystem.IsIOS() ? "ios" : null);
            var result = AssemblyPreparation.Run(original, payload, paths, frameworkPath,
                runtimePaths, bridgePath, [], patches, targetPlatform);
            if (result.Issues.Length != 0)
                throw new InvalidDataException($"Imported assemblies have {result.Issues.Length} ABI issues. " +
                    string.Join(Environment.NewLine, result.Issues.Take(8)));

            var receipt = new AssemblyImportReceipt(version.Id, hash, result.AppliedPatches.Length,
                paths.ToDictionary(path => path, path => HashFile(Path.Combine(payload, path)), StringComparer.Ordinal),
                targetPlatform);
            Directory.Delete(original, recursive: true);
            File.WriteAllText(Path.Combine(workspace, "receipt.json"), JsonSerializer.Serialize(receipt, JsonOptions));
            Directory.Move(workspace, destination);
            return new(Path.Combine(destination, "payload"), receipt);
        }
        finally
        {
            if (Directory.Exists(workspace))
                Directory.Delete(workspace, recursive: true);
        }
    }

    public static void Validate(Stream source, string configuration) =>
        FindVersion(configuration, Convert.ToHexStringLower(SHA256.HashData(source)));

    public static ImportedAssemblies Open(string destination, string configuration, string? requiredPlatform = null)
    {
        var receipt = Read<AssemblyImportReceipt>(Path.Combine(destination, "receipt.json"));
        var version = FindVersion(configuration, receipt.XapSha256);
        var paths = OriginalAssemblies(version).Keys;
        if (receipt.Version != version.Id || !paths.ToHashSet(StringComparer.Ordinal).SetEquals(receipt.Hashes.Keys))
            throw new InvalidDataException("The persisted assembly receipt does not match the supported XAP.");
        if (requiredPlatform is not null && receipt.Platform != requiredPlatform)
            throw new InvalidDataException("The stored XAP needs to be imported again to apply the current platform patches.");
        var payload = Path.Combine(destination, "payload");
        foreach (var path in paths)
            if (HashFile(Path.Combine(payload, path)) != receipt.Hashes[path])
                throw new InvalidDataException($"Persisted assembly fingerprint mismatch: {path}");
        return new(payload, receipt);
    }

    private static SupportedVersion FindVersion(string configuration, string hash)
    {
        var catalog = Read<SupportedVersions>(Path.Combine(configuration, "supported-versions.json"));
        if (catalog.SchemaVersion != 1)
            throw new InvalidDataException($"Unsupported XAP catalog schema: {catalog.SchemaVersion}");
        return catalog.Versions.SingleOrDefault(version => version.XapSha256 == hash)
            ?? throw new InvalidDataException("The XAP fingerprint is unsupported. Use the verified ilomilo v1.2.0.0 XAP.");
    }

    private static Dictionary<string, string> OriginalAssemblies(SupportedVersion version) =>
        version.Assemblies.Concat(version.SatelliteAssemblies).ToDictionary(StringComparer.Ordinal);

    private static T Read<T>(string path) where T : class => JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions)
        ?? throw new InvalidDataException($"Empty import configuration or receipt: {Path.GetFileName(path)}");

    private static string HashFile(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(input));
    }

    private sealed record SupportedVersions(int SchemaVersion, SupportedVersion[] Versions);
    private sealed record SupportedVersion(string Id, string XapSha256, int ZipEntries,
        Dictionary<string, string> Assemblies, Dictionary<string, string> SatelliteAssemblies);
}

public sealed record ImportedAssemblies(string Payload, AssemblyImportReceipt Receipt);
public sealed record AssemblyImportReceipt(string Version, string XapSha256, int AppliedPatches,
    Dictionary<string, string> Hashes, string? Platform = null);
