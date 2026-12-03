using System.IO.Compression;
using System.Text.Json;
using static Port.Prepare.EnhancedTextureCatalog;

namespace Port.Prepare;

internal sealed class EnhancedAudio(string support, string payload, Action<string, string> convertMusic,
    Action<string, string>? convertEffect, string musicExtension, List<string> diagnostics)
{
    private const int MaxWaveBankBytes = 48 * 1024 * 1024;
    private const int MaxOutputBytes = 32 * 1024 * 1024;
    private const int MaxPcmOutputBytes = 64 * 1024 * 1024;
    private const string Receipt = "receipt.json";

    private readonly string destination = Path.Combine(support, "EnhancedMusic-v2");
    private readonly Dictionary<AudioMatch, InstalledAudio> installed = [];
    private readonly Dictionary<AudioMatch, byte[]> originalEffects = [];
    private readonly Dictionary<string, byte[]> effects = new(StringComparer.Ordinal);
    private readonly Dictionary<AudioMatch, (TextureDonor Donor, string Path)> pending = [];

    public IReadOnlyList<EnhancedSong> InstalledSongs => installed.Where(entry => !entry.Key.IsEffect)
        .Select(entry => new EnhancedSong(entry.Key.Name, entry.Value.Path, entry.Value.Duration)).ToArray();
    public IReadOnlyDictionary<string, byte[]> Effects => effects;
    public int PendingSongCount => pending.Keys.Count(match => !match.IsEffect);
    public int PendingEffectCount => pending.Count - PendingSongCount;
    public bool HasPending(TextureDonor donor) => pending.Values.Any(source => source.Donor == donor);
    public bool NeedsDonor(TextureDonor donor) => Audio.Any(match => Supports(match, donor) &&
        !installed.ContainsKey(match) && !pending.ContainsKey(match));

    public void AddOverrides(Dictionary<string, byte[]> overrides)
    {
        foreach (var (path, bytes) in effects)
            overrides.Add(path, bytes);
        foreach (var song in InstalledSongs)
        {
            var asset = $"Content/audio/{song.Name}.xnb";
            var original = Path.Combine(payload, asset);
            try
            {
                var media = Path.GetRelativePath(Path.GetDirectoryName(original)!, song.Path);
                overrides.Add(asset, XapContent.RewriteInstalledSong(File.ReadAllBytes(original), song.Name,
                    media, song.DurationMilliseconds));
            }
            catch (Exception error) when (IsAudioError(error))
            {
                diagnostics.Add($"Could not select enhanced song {song.Name}: {error.Message}");
            }
        }
    }

    public void Offer(TextureDonor donor, string path)
    {
        foreach (var match in Audio.Where(match => Supports(match, donor) && !installed.ContainsKey(match)))
            pending.TryAdd(match, (donor, path));
    }

    private bool Supports(AudioMatch match, TextureDonor donor) =>
        match.Offers(donor) && (!match.IsEffect || originalEffects.ContainsKey(match));

    private bool OpenOriginalEffect(AudioMatch match)
    {
        if (convertEffect is null)
            return false;
        try
        {
            var path = Path.Combine(payload, match.EffectPath);
            if (!File.Exists(path) || new FileInfo(path).Length > MaxAudioInputBytes)
                return false;
            var bytes = File.ReadAllBytes(path);
            if (Hash(bytes) != match.PhoneHash)
                return false;
            originalEffects.Add(match, bytes);
            return true;
        }
        catch (Exception error) when (IsAudioError(error))
        {
            diagnostics.Add($"Original effect {match.Name} could not be opened: {error.Message}");
            return false;
        }
    }

    public void Open()
    {
        var legacy = Path.Combine(support, "EnhancedMusic-v1");
        Dictionary<string, string>? legacyHashes = null;
        try
        {
            if (musicExtension == ".m4a" && Directory.Exists(legacy))
                legacyHashes = ReadReceipt<Dictionary<string, string>>(legacy);
        }
        catch (Exception error) when (IsAudioError(error))
        {
            diagnostics.Add($"Stored PC music receipt could not be opened: {error.Message}");
        }

        foreach (var match in Audio)
        {
            if (match.IsEffect && !OpenOriginalEffect(match))
                continue;
            var directory = Path.Combine(destination, match.Name);
            try
            {
                if (Directory.Exists(directory))
                {
                    var receipt = ReadReceipt<AudioReceipt>(directory);
                    var donor = Donors.SingleOrDefault(donor => donor.Name == receipt.Source);
                    var path = Path.Combine(directory, AssetFile(match));
                    var validDuration = match.IsEffect || donor?.IsPc == true
                        ? receipt.Duration == match.Duration
                        : receipt.Duration is > 0 and <= 300_000;
                    if (donor is null || !Supports(match, donor) || !validDuration)
                        throw new InvalidDataException("Stored audio receipt does not match the asset.");
                    if (match.IsEffect)
                    {
                        var bytes = ReadEffect(path);
                        if (Hash(bytes) != receipt.Hash)
                            throw new InvalidDataException("Stored sound effect fingerprint mismatch.");
                        effects.Add(match.EffectPath, bytes);
                    }
                    else if (ReadTrackHash(path) != receipt.Hash)
                        throw new InvalidDataException("Stored song fingerprint mismatch.");
                    installed.Add(match, new(path, receipt.Duration));
                    continue;
                }
            }
            catch (Exception error) when (IsAudioError(error))
            {
                diagnostics.Add($"Stored enhanced audio {match.Name} could not be opened: {error.Message}");
            }

            if (match.IsEffect || match.Pc is null || legacyHashes?.TryGetValue(match.Name, out var hash) != true)
                continue;
            try
            {
                var path = Path.Combine(legacy, match.Name + ".m4a");
                if (ReadTrackHash(path) != hash)
                    throw new InvalidDataException("Stored music fingerprint mismatch.");
                installed.Add(match, new(path, match.Duration));
            }
            catch (Exception error) when (IsAudioError(error))
            {
                diagnostics.Add($"Stored PC song {match.Name} could not be opened: {error.Message}");
            }
        }
    }

    public bool Import()
    {
        foreach (var group in pending.ToArray().GroupBy(entry => entry.Value))
        {
            var (donor, path) = group.Key;
            try
            {
                using var file = File.OpenRead(path);
                if (donor.IsPc)
                {
                    if (file.Length > MaxPackageBytes)
                        throw new InvalidDataException("The source changed before the audio import.");
                    using var archive = new ZipArchive(file, ZipArchiveMode.Read);
                    foreach (var (match, _) in group)
                        ImportTrack(match, donor, () =>
                        {
                            var bytes = ReadEntry(RequireEntry(archive, match.Pc!, MaxAudioInputBytes));
                            if (Hash(bytes) != match.WavHash)
                                throw new InvalidDataException("Donor WAV fingerprint mismatch.");
                            return (bytes, match.Duration);
                        });
                }
                else
                {
                    if (!MatchesPackage(file, donor))
                        throw new InvalidDataException("The source changed before the audio import.");
                    file.Position = 0;
                    var archive = new StfsTextureArchive(file);
                    foreach (var bankGroup in group.GroupBy(entry => entry.Key.XboxBank!))
                    {
                        try
                        {
                            var bank = new XboxWaveBank(archive.Read(bankGroup.Key, MaxWaveBankBytes));
                            foreach (var (match, _) in bankGroup)
                                ImportTrack(match, donor, () => bank.ReadWave(match.XboxIndex));
                        }
                        catch (Exception error) when (IsAudioError(error))
                        {
                            diagnostics.Add($"Skipped wave bank {bankGroup.Key} from {donor.Name}: {error.Message}");
                        }
                    }
                }
            }
            catch (Exception error) when (IsAudioError(error))
            {
                diagnostics.Add($"Enhanced audio from {donor.Name} could not be opened: {error.Message}");
            }
        }
        return pending.Count == 0;
    }

    private void ImportTrack(AudioMatch match, TextureDonor donor, Func<(byte[] Bytes, int Duration)> read)
    {
        var directory = Path.Combine(destination, match.Name);
        var staged = directory + ".tmp";
        try
        {
            var (bytes, duration) = read();
            if (Directory.Exists(staged))
                Directory.Delete(staged, recursive: true);
            Directory.CreateDirectory(staged);
            var wav = Path.Combine(staged, "source.wav");
            var name = AssetFile(match);
            var output = Path.Combine(staged, name);
            File.WriteAllBytes(wav, bytes);
            byte[]? effect = null;
            if (match.IsEffect)
            {
                var decoded = Path.Combine(staged, "decoded.wav");
                convertEffect!(wav, decoded);
                effect = SoundEffectXnb.Convert(originalEffects[match], ReadEffect(decoded),
                    donor.IsPc ? 0 : match.XboxLeadMilliseconds);
                File.WriteAllBytes(output, effect);
                File.Delete(decoded);
            }
            else
                convertMusic(wav, output);
            File.Delete(wav);
            var receipt = new AudioReceipt(donor.Name, effect is null ? ReadTrackHash(output) : Hash(effect),
                effect is null ? duration : 0);
            using (var file = File.Create(Path.Combine(staged, Receipt)))
                JsonSerializer.Serialize(file, receipt);
            // A valid track is selected before the donor scan, so only an unusable entry can exist here.
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
            Directory.Move(staged, directory);
            installed.Add(match, new(Path.Combine(directory, name), receipt.Duration));
            if (effect is not null)
                effects.Add(match.EffectPath, effect);
            pending.Remove(match);
            var kind = match.IsEffect ? "sound effect" : "song";
            diagnostics.Add($"Imported enhanced {kind}: {match.Name} from {donor.Name}.");
        }
        catch (Exception error) when (IsAudioError(error))
        {
            diagnostics.Add($"Skipped audio {match.Name} from {donor.Name}: {error.Message}");
            try
            {
                if (Directory.Exists(staged))
                    Directory.Delete(staged, recursive: true);
            }
            catch (Exception cleanup) when (IsAudioError(cleanup))
            {
                diagnostics.Add($"Could not clear staged audio {match.Name}: {cleanup.Message}");
            }
        }
    }

    private static T ReadReceipt<T>(string directory)
    {
        using var receipt = File.OpenRead(Path.Combine(directory, Receipt));
        if (receipt.Length > 4096)
            throw new InvalidDataException("Stored audio receipt exceeds its size limit.");
        return JsonSerializer.Deserialize<T>(receipt) ?? throw new InvalidDataException("Missing stored audio receipt.");
    }

    private string AssetFile(AudioMatch match) => match.Name + (match.IsEffect ? ".xnb" : musicExtension);

    private static byte[] ReadEffect(string path)
    {
        if (new FileInfo(path).Length is 0 or > MaxAudioInputBytes)
            throw new InvalidDataException("Enhanced sound effect exceeds its size limit.");
        return File.ReadAllBytes(path);
    }

    private string ReadTrackHash(string path)
    {
        using var file = File.OpenRead(path);
        var limit = musicExtension == ".wav" ? MaxPcmOutputBytes : MaxOutputBytes;
        if (file.Length <= 0 || file.Length > limit)
            throw new InvalidDataException($"Unexpected enhanced music length: {Path.GetFileName(path)}.");
        return Hash(file);
    }

    private static bool IsAudioError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;

    private sealed record InstalledAudio(string Path, int Duration);
    private sealed record AudioReceipt(string Source, string Hash, int Duration);
}

public sealed record EnhancedSong(string Name, string Path, int DurationMilliseconds);
