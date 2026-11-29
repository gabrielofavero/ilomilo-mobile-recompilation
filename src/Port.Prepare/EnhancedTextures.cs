using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Text.Json;
using static Port.Prepare.EnhancedTextureCatalog;

namespace Port.Prepare;

public sealed class EnhancedTextures
{
    private const int MaxTextureBytes = 2 * 1024 * 1024;
    private const int MaxSkyAtlasBytes = 12 * 1024 * 1024;
    private const string Receipt = "receipt.json";

    private readonly string destination;
    private readonly Dictionary<string, Upgrade> installed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Upgrade> pending = new(StringComparer.Ordinal);
    private readonly List<string> diagnostics = [];
    private readonly EnhancedAudio? audio;

    private EnhancedTextures(string support, string payload, Action<string, string>? convertMusic,
        Action<string, string>? convertEffect)
    {
        destination = Path.Combine(support, "EnhancedTextures-v1.zip");
        if (convertMusic is not null)
            audio = new EnhancedAudio(support, payload, convertMusic, convertEffect, diagnostics);
    }

    public IReadOnlyDictionary<string, byte[]> Content => installed.ToDictionary(pair => pair.Key,
        pair => pair.Value.Bytes, StringComparer.Ordinal);
    public IReadOnlyDictionary<string, byte[]> SoundEffects => audio?.Effects ?? ReadOnlyDictionary<string, byte[]>.Empty;
    public IReadOnlyList<string> Diagnostics => diagnostics;
    public IReadOnlyList<EnhancedSong> ImportedSongs => audio?.InstalledSongs ?? [];
    public int PendingTextureCount => pending.Count;
    public int PendingSongCount => audio?.PendingSongCount ?? 0;
    public int PendingEffectCount => audio?.PendingEffectCount ?? 0;
    public int PendingCount => PendingTextureCount + PendingSongCount + PendingEffectCount;
    public string PendingSources => string.Join(", ", Donors.Where(donor =>
            audio?.HasPending(donor) == true || pending.Values.Any(x => x.Donor == donor))
        .Select(donor => donor.Name));

    public static EnhancedTextures Inspect(string documents, string support, string payload,
        Action<string, string>? convertMusic = null, Action<string, string>? convertEffect = null,
        string? selectedDonor = null)
    {
        var result = new EnhancedTextures(support, payload, convertMusic, convertEffect);
        try
        {
            var originals = Matches.Select(match => (Match: match, Bytes: ReadOriginal(payload, match)))
                .Where(original => original.Bytes is not null)
                .ToDictionary(original => original.Match, original => original.Bytes!);
            result.OpenInstalled(originals);
            result.audio?.Open();
            result.FindPending(documents, selectedDonor, originals);
        }
        catch (Exception error) when (IsImportError(error))
        {
            result.diagnostics.Add($"Enhanced texture scan: {error.Message}");
        }
        return result;
    }

    public static string ValidatePackage(Stream source)
    {
        var donor = Donors.SingleOrDefault(candidate => candidate.Length == source.Length);
        if (donor is null || Hash(source) != donor.Fingerprint)
            throw new InvalidDataException("Choose a supported ilomilo Plus PC ZIP or Xbox 360 package.");
        return donor.Name;
    }

    public bool ImportPending()
    {
        var texturesImported = ImportTextures();
        var audioImported = audio?.Import() ?? true;
        return texturesImported && audioImported;
    }

    private bool ImportTextures()
    {
        if (pending.Count == 0)
            return true;

        try
        {
            WriteOverlay(installed.Concat(pending));
        }
        catch (Exception error) when (IsImportError(error))
        {
            diagnostics.Add($"Enhanced texture import failed: {error.Message}");
            return false;
        }

        foreach (var (path, upgrade) in pending)
        {
            installed.Add(path, upgrade);
            diagnostics.Add($"Imported enhanced texture: {path} from {upgrade.Donor.Name}.");
        }
        pending.Clear();
        return true;
    }

    private void WriteOverlay(IEnumerable<KeyValuePair<string, Upgrade>> textures)
    {
        var entries = textures.ToArray();
        var temporary = destination + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using (var file = File.Create(temporary))
        {
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var receipt = archive.CreateEntry(Receipt).Open())
                    JsonSerializer.Serialize(receipt, entries.ToDictionary(x => x.Key, x => x.Value.Donor.Name));
                foreach (var (path, upgrade) in entries)
                {
                    var compression = upgrade.Bytes.Length > MaxTextureBytes ? CompressionLevel.Fastest : CompressionLevel.NoCompression;
                    using var entry = archive.CreateEntry(path, compression).Open();
                    entry.Write(upgrade.Bytes);
                }
            }
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, destination, overwrite: true);
    }

    private void OpenInstalled(Dictionary<TextureMatch, byte[]> originals)
    {
        if (!File.Exists(destination))
            return;
        var migratedSky = false;
        try
        {
            using var file = File.OpenRead(destination);
            if (file.Length > Matches.Sum(MaxOutputBytes) + 8192)
                throw new InvalidDataException("Stored enhanced textures exceed their size limit.");
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            using var receipt = RequireEntry(archive, Receipt, 4096).Open();
            var sources = JsonSerializer.Deserialize<Dictionary<string, string>>(receipt)
                ?? throw new InvalidDataException("Missing enhanced texture receipt.");
            if (sources.Count > Matches.Length || archive.Entries.Count != sources.Count + 1)
                throw new InvalidDataException("Unexpected enhanced texture archive entries.");

            foreach (var (path, source) in sources)
            {
                var match = Matches.SingleOrDefault(match => match.Path == path);
                var donor = Donors.SingleOrDefault(donor => donor.Name == source);
                if (match is null || donor is null || !donor.Offers(match))
                    throw new InvalidDataException($"Unknown stored enhanced texture or source: {path}.");
                if (!originals.TryGetValue(match, out var phone))
                    continue;
                var bytes = ReadEntry(RequireEntry(archive, path, MaxOutputBytes(match)));
                var hash = Hash(bytes);
                if (hash == match.LegacyOutputHash)
                {
                    if (match.FaceTiles is not null)
                    {
                        bytes = UpgradeLegacySky(match, phone, bytes);
                        migratedSky = true;
                        diagnostics.Add($"Resampled the stored enhanced sky texture: {path}.");
                    }
                    else
                    {
                        PreservePhoneFace(match, phone, bytes);
                        diagnostics.Add($"Restored the phone face in stored enhanced texture: {path}.");
                    }
                    hash = Hash(bytes);
                }
                if (hash != match.OutputHash)
                    throw new InvalidDataException($"Stored enhanced texture fingerprint mismatch: {path}.");
                installed.Add(path, new(bytes, donor));
            }
            migratedSky &= installed.Count == sources.Count;
        }
        catch (Exception error) when (IsImportError(error) || error is JsonException)
        {
            installed.Clear();
            diagnostics.Add($"Stored enhanced textures could not be opened: {error.Message}");
            return;
        }

        if (!migratedSky)
            return;
        try
        {
            WriteOverlay(installed);
        }
        catch (Exception error) when (IsImportError(error))
        {
            diagnostics.Add($"Repaired sky textures could not be saved: {error.Message}");
        }
    }

    private void FindPending(string documents, string? selectedDonor, Dictionary<TextureMatch, byte[]> originals)
    {
        if (originals.Count == installed.Count && !Donors.Any(donor => audio?.NeedsDonor(donor) == true))
            return;

        var packages = Directory.EnumerateFiles(documents).Order(StringComparer.Ordinal).ToList();
        if (selectedDonor is not null)
            packages.Insert(0, selectedDonor);
        foreach (var donor in Donors)
        {
            var matches = originals.Keys.Where(match => donor.Offers(match) &&
                !installed.ContainsKey(match.Path) && !pending.ContainsKey(match.Path)).ToArray();
            var checkAudio = audio?.NeedsDonor(donor) == true;
            if (matches.Length == 0 && !checkAudio)
                continue;
            foreach (var path in packages)
            {
                try
                {
                    if (new FileInfo(path).Length != donor.Length)
                        continue;
                    using var file = File.OpenRead(path);
                    if (file.Length != donor.Length || Hash(file) != donor.Fingerprint)
                    {
                        diagnostics.Add($"Ignored {Path.GetFileName(path)} because its {donor.Name} fingerprint differs.");
                        continue;
                    }
                    file.Position = 0;
                    if (matches.Length > 0)
                        ReadDonor(file, donor, matches, originals);
                    if (checkAudio)
                        audio!.Offer(donor, path);
                    break;
                }
                catch (Exception error) when (IsImportError(error))
                {
                    diagnostics.Add($"Ignored {Path.GetFileName(path)}: {error.Message}");
                }
            }
        }
    }

    private void ReadDonor(Stream file, TextureDonor donor, TextureMatch[] matches,
        Dictionary<TextureMatch, byte[]> originals)
    {
        if (donor.IsPc)
        {
            using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            ConvertMatches(match => ReadEntry(RequireEntry(archive, match.Pc, MaxTextureBytes)));
        }
        else
        {
            var stfs = new StfsTextureArchive(file);
            if (donor.Par is { } par)
            {
                using var bytes = new MemoryStream(stfs.Read(par, 8 * 1024 * 1024));
                using var archive = new ZipArchive(bytes, ZipArchiveMode.Read);
                ConvertMatches(match => ReadEntry(RequireEntry(archive, match.Xbox!, MaxTextureBytes)));
            }
            else
            {
                ConvertMatches(match => stfs.Read(match.Xbox!, MaxTextureBytes));
            }
        }

        void ConvertMatches(Func<TextureMatch, byte[]> read)
        {
            foreach (var match in matches)
            {
                try
                {
                    var bytes = ConvertTexture(match, originals[match], read(match));
                    pending.Add(match.Path, new(bytes, donor));
                }
                catch (Exception error) when (IsImportError(error))
                {
                    diagnostics.Add($"Skipped {match.Path} from {donor.Name}: {error.Message}");
                }
            }
        }
    }

    private static byte[]? ReadOriginal(string payload, TextureMatch match)
    {
        var path = Path.Combine(payload, match.Path);
        if (!File.Exists(path) || new FileInfo(path).Length > MaxTextureBytes)
            return null;
        var bytes = File.ReadAllBytes(path);
        return Hash(bytes) == match.PhoneHash ? bytes : null;
    }

    private static int MaxOutputBytes(TextureMatch match) => match.FaceTiles is null ? MaxTextureBytes : MaxSkyAtlasBytes;

    private static bool IsImportError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException;

    private sealed record Upgrade(byte[] Bytes, TextureDonor Donor);
}
