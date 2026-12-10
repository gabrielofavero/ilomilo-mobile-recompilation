using System.Runtime.InteropServices;
using Android.Content.Res;
using Port.Prepare;

namespace Port.AndroidPlayer;

internal sealed class AndroidImport(AssetManager assets, string files, string documents, bool importPendingUpgrades = false)
{
    private const string MusicExtension = ".wav";
    private static readonly object ImportLock = new();
    private readonly string configuration = Path.Combine(files, "Preparation");
    public StartupPackages Packages { get; } = new(files, Path.Combine(files, "Preparation"));

    public string? StageSelection(Func<Stream> openSelection, bool isXap)
    {
        lock (ImportLock)
        {
            WriteConfiguration();
            using var source = openSelection();
            if (!isXap)
                return Packages.CopyDonor(source);
            Packages.CopyXap(source);
            return null;
        }
    }

    public (StagedGame Game, EnhancedTextures Upgrades) Prepare(bool useSelection, Action<string> status)
    {
        lock (ImportLock)
            return PrepareCore(useSelection, status);
    }

    private (StagedGame Game, EnhancedTextures Upgrades) PrepareCore(bool useSelection, Action<string> status)
    {
        Directory.CreateDirectory(documents);
        WriteConfiguration();
        var selectedXap = useSelection ? Packages.SelectedXap ??
            throw new FileNotFoundException("Choose a game XAP before beginning the import.") : null;

        var abi = Path.Combine(configuration, "Abi");
        StagedGame game;
        try
        {
            game = StagedGame.Open(documents, files, configuration, "android",
                () => OpenImportAbi(abi), ConvertMusic, MusicExtension, OpenStagedPayload, selectedXap,
                () => status("Preparing ilomilo…"));
        }
        finally
        {
            if (Directory.Exists(abi))
                Directory.Delete(abi, recursive: true);
        }
        if (selectedXap is not null)
            Packages.ClearXap();

        var upgrades = EnhancedTextures.Inspect(documents, files, game.Payload, ConvertDonorAudio,
            ConvertDonorAudio, Packages.SelectedDonor, MusicExtension);
        if (game.FirstImport || useSelection || (importPendingUpgrades && upgrades.PendingCount > 0))
        {
            if (upgrades.PendingCount > 0)
                status("Importing enhanced content…");
            ImportUpgrades(upgrades);
        }
        return (game, upgrades);
    }

    public bool ImportUpgrades(EnhancedTextures upgrades)
    {
        lock (ImportLock)
        {
            if (!upgrades.ImportPending())
                return false;
            try
            {
                Packages.ClearDonor();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Android.Util.Log.Warn("PortAndroidPlayer", error.ToString());
            }
            return true;
        }
    }

    private void WriteConfiguration()
    {
        Directory.CreateDirectory(configuration);
        CopyAsset("Preparation/supported-versions.json", configuration);
        CopyAsset("Preparation/ilomilo-wp-1.2.0.0.json", configuration);
    }

    private StagedGame? OpenStagedPayload() =>
        StagedPayload.TryOpen(files, out var payload, out var fingerprint)
            ? new(payload, $"staged Android payload {fingerprint}")
            : null;

    private (string Framework, string Bridge, string[] Runtime) OpenImportAbi(string abi)
    {
        Directory.CreateDirectory(abi);
        var names = assets.List("Preparation/Abi") ?? [];
        foreach (var name in names)
            CopyAsset("Preparation/Abi/" + name, abi);
        return (Path.Combine(abi, "MonoGame.Framework.dll"), Path.Combine(abi, "Port.Bridge.dll"),
            names.Where(name => name is not ("MonoGame.Framework.dll" or "Port.Bridge.dll"))
                .Select(name => Path.Combine(abi, name)).ToArray());
    }

    private void CopyAsset(string asset, string destination)
    {
        using var input = assets.Open(asset);
        using var output = File.Create(Path.Combine(destination, Path.GetFileName(asset)));
        input.CopyTo(output);
    }

    private static void ConvertMusic(string source, string destination) =>
        CheckConversion(ConvertWma(source, destination), source, destination);

    private static void ConvertDonorAudio(string source, string destination)
    {
        try
        {
            CheckConversion(ConvertDonorWav(source, destination), source, destination);
        }
        catch (EntryPointNotFoundException error)
        {
            throw new InvalidDataException("The Android audio decoder needs to be rebuilt for enhanced audio.", error);
        }
    }

    private static void CheckConversion(int status, string source, string destination)
    {
        if (status != 0 || new FileInfo(destination).Length <= 44)
            throw new InvalidDataException($"Could not decode {Path.GetFileName(source)} to PCM (status {status}).");
    }

    [DllImport("IlomiloWma", EntryPoint = "ilomilo_convert_wma")]
    private static extern int ConvertWma([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);

    [DllImport("IlomiloWma", EntryPoint = "ilomilo_convert_donor_wav")]
    private static extern int ConvertDonorWav([MarshalAs(UnmanagedType.LPUTF8Str)] string source,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string destination);
}
