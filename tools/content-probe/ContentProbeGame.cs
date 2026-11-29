using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input.Touch;
using Microsoft.Xna.Framework.Media;
using GameMedia = Microsoft.Xna.Framework.Media.MediaPlayer;
using Port.Host;

namespace Port.Content;

internal sealed class ContentProbeGame : Game
{
    private readonly string root;
    private readonly string reportPath;
    private readonly PreparedAssemblies assemblies;
    private readonly string? inputArchiveSha256;
    private readonly string? build;
    private readonly Func<long>? peakResidentBytes;
    private readonly List<AssetResult> results = [];
    private readonly List<PlaybackResult> playback = [];
    private readonly List<object> interruptions = [];
    private readonly ConcurrentQueue<(string State, DateTimeOffset Time)> pendingInterruptions = new();
    private string[] assets = [];
    private string[] sidecars = [];
    private string[] songs = [];
    private ExactContentManager? source;
    private SceneProbe? scene;
    private SongPlaybackCheck? songCheck;
    private Song? replay;
    private Exception? error;
    private Exception? sceneError;
    private bool scanned;
    private bool finished;
    private int typeCount;
    private long peakWorkingSet;
    private long peakManagedBytes;
    private long? musicStartResidentBytes;

    public ContentProbeGame(string root, string reportPath, PreparedAssemblies assemblies,
        string? inputArchiveSha256 = null, string? build = null, Func<long>? peakResidentBytes = null)
    {
        this.root = root;
        this.reportPath = reportPath;
        this.assemblies = assemblies;
        this.inputArchiveSha256 = inputArchiveSha256;
        this.build = build;
        this.peakResidentBytes = peakResidentBytes;
        _ = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 960,
            PreferredBackBufferHeight = 540,
            SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight
        };
        Window.Title = "ilomilo content probe";
    }

    public event Action? Completed;
    private bool CheckMusicPlayback => OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();
    public bool Passed => finished && error is null && results.Count == 497 && results.All(result => result.Error is null) &&
        results.Count(result => result.Type == typeof(SoundEffect).FullName) == 60 &&
        (!CheckMusicPlayback || (playback.Count == 12 && playback.All(track => track.Error is null))) && scene?.Evidence is not null;

    protected override void LoadContent()
    {
        try
        {
            typeCount = assemblies.VerifyTypeLoading();
            OriginalLevelReader.Register(assemblies.Engine, assemblies.Skinning);
            source = new(Services, root);
            assets = source.Assets.ToArray();
            sidecars = source.Sidecars.ToArray();
        }
        catch (Exception failure)
        {
            error = failure;
        }
        WriteReport();
    }

    protected override void Update(GameTime gameTime)
    {
        while (pendingInterruptions.TryDequeue(out var interruption))
            RecordInterruption(interruption.State, interruption.Time);
        peakWorkingSet = Math.Max(peakWorkingSet, Environment.WorkingSet);
        peakManagedBytes = Math.Max(peakManagedBytes, GC.GetTotalMemory(forceFullCollection: false));
        if (finished)
        {
            if (Passed && TouchPanel.GetState().Any(touch => touch.State == TouchLocationState.Pressed))
                ToggleReplay();
            return;
        }

        if (!scanned)
        {
            ScanBatch();
            return;
        }
        if (playback.Count < songs.Length)
        {
            PlaySong();
            return;
        }
        if (scene?.Evidence is null && sceneError is null && scene is not null && !SceneTimedOut(gameTime))
            return;
        finished = true;
        WriteReport();
        Completed?.Invoke();
    }

    private TimeSpan? firstSceneFrame;

    private bool SceneTimedOut(GameTime gameTime)
    {
        firstSceneFrame ??= gameTime.TotalGameTime;
        if (gameTime.TotalGameTime - firstSceneFrame < TimeSpan.FromSeconds(4))
            return false;
        sceneError = new InvalidDataException("The animation never produced two distinct poses.");
        return true;
    }

    private void ScanBatch()
    {
        var end = Math.Min(results.Count + 8, assets.Length);
        while (results.Count < end)
            results.Add(ReadAsset(assets[results.Count]));

        scanned = results.Count == assets.Length;
        if (scanned || results.Count % 32 == 0)
            WriteReport();
        if (!scanned || error is not null)
            return;

        if (CheckMusicPlayback)
            songs = results.Where(result => result.Type == typeof(Song).FullName).Select(result => result.Name).ToArray();
        ExactContentManager? sceneContent = null;
        try
        {
            sceneContent = new(Services, root);
            scene = new SceneProbe(sceneContent, GraphicsDevice);
        }
        catch (Exception failure)
        {
            sceneContent?.Dispose();
            sceneError = failure;
        }
        musicStartResidentBytes = peakResidentBytes?.Invoke();
    }

    private AssetResult ReadAsset(string name)
    {
        string? hash = null;
        string? reader = null;
        try
        {
            using var stream = source!.OpenFile(name + ".xnb");
            hash = Convert.ToHexStringLower(SHA256.HashData(stream));
            stream.Position = 0;
            using var input = new BinaryReader(stream);
            if (new string(input.ReadChars(3)) != "XNB")
                throw new InvalidDataException("Invalid XNB header.");
            input.BaseStream.Position = 10;
            var readers = new string[input.Read7BitEncodedInt()];
            for (var i = 0; i < readers.Length; i++)
            {
                readers[i] = input.ReadString().Split(',')[0];
                _ = input.ReadInt32();
            }
            _ = input.Read7BitEncodedInt();
            reader = readers[input.Read7BitEncodedInt() - 1];

            var asset = source.Load<object>(name);
            object? details = asset switch
            {
                Texture2D texture => new { texture.Width, texture.Height, texture.LevelCount, Format = texture.Format.ToString() },
                TextureCube cube => new { cube.Size, cube.LevelCount, Format = cube.Format.ToString() },
                Model model => new
                {
                    Bones = model.Bones.Count,
                    Meshes = model.Meshes.Count,
                    Parts = model.Meshes.Sum(mesh => mesh.MeshParts.Count),
                    Tag = model.Tag?.GetType().FullName
                },
                SpriteFont font => new { Characters = font.Characters.Count, font.LineSpacing },
                SoundEffect sound => CheckSound(sound),
                Song song => new { Milliseconds = song.Duration.TotalMilliseconds },
                _ => null
            };
            return new(name, hash, reader, asset.GetType().FullName, details, null);
        }
        catch (Exception failure)
        {
            return new(name, hash, reader, null, null, failure.ToString());
        }
        finally
        {
            source!.Unload();
        }
    }

    private static object CheckSound(SoundEffect sound)
    {
        using var instance = sound.CreateInstance();
        instance.IsLooped = true;
        instance.Play();
        if (sound.Duration <= TimeSpan.Zero || instance.State != SoundState.Playing)
            throw new InvalidDataException("The sound effect did not start.");
        instance.Pause();
        if (instance.State != SoundState.Paused)
            throw new InvalidDataException("The sound effect did not pause.");
        instance.Resume();
        if (instance.State != SoundState.Playing)
            throw new InvalidDataException("The sound effect did not resume.");
        instance.Stop();
        if (instance.State != SoundState.Stopped)
            throw new InvalidDataException("The sound effect did not stop.");
        return new { Milliseconds = sound.Duration.TotalMilliseconds, LoopEnabled = instance.IsLooped, PlaybackPassed = true };
    }

    private void PlaySong()
    {
        var name = songs[playback.Count];
        PlaybackResult result;
        try
        {
            songCheck ??= new SongPlaybackCheck(source!.Load<Song>(name));
            var details = songCheck.CheckFrame();
            if (details is null)
                return;
            result = new(name, details, null);
        }
        catch (Exception failure)
        {
            result = new(name, null, failure.ToString());
        }

        GameMedia.Stop();
        GameMedia.IsRepeating = false;
        songCheck = null;
        source!.Unload();
        playback.Add(result);
        WriteReport();
    }

    private void ToggleReplay()
    {
        if (replay is null)
        {
            replay = source!.Load<Song>("audio/main_menu");
            GameMedia.IsRepeating = true;
            GameMedia.Play(replay);
        }
        else if (GameMedia.State == MediaState.Playing)
            GameMedia.Pause();
        else
            GameMedia.Resume();
    }

    public void QueueInterruption(string state) => pendingInterruptions.Enqueue((state, DateTimeOffset.UtcNow));

    public void RecordInterruption(string state) => RecordInterruption(state, DateTimeOffset.UtcNow);

    private void RecordInterruption(string state, DateTimeOffset time)
    {
        interruptions.Add(new { State = state, MediaState = GameMedia.State.ToString(),
            PlaybackSeconds = replay is null ? (double?)null : GameMedia.PlayPosition.TotalSeconds,
            Time = time, SampleTime = DateTimeOffset.UtcNow });
        WriteReport();
    }

    protected override void Draw(GameTime gameTime)
    {
        if (scene is not null && sceneError is null)
        {
            try
            {
                var status = !CheckMusicPlayback ? "Content rendering" : finished ?
                    (Passed ? "Checks passed - tap for music" : "Checks failed") : $"Music playback {playback.Count} / 12";
                scene.Draw(gameTime, status, Path.ChangeExtension(reportPath, ".png"));
                return;
            }
            catch (Exception failure)
            {
                sceneError = failure;
            }
        }
        GraphicsDevice.Clear(finished ? Color.DarkRed : Color.CornflowerBlue);
    }

    private void WriteReport()
    {
        var report = new
        {
            RuntimeInformation.RuntimeIdentifier,
            RuntimeInformation.OSDescription,
            MonoGame = typeof(Game).Assembly.GetName().FullName,
            Build = build,
            InputArchiveSha256 = inputArchiveSha256,
            LoadedGameTypes = typeCount,
            ExpectedXnbs = 497,
            Complete = finished,
            Passed,
            Error = error?.ToString(),
            Scene = scene?.Evidence,
            SceneError = sceneError?.ToString(),
            PeakWorkingSetBytes = peakWorkingSet,
            PeakResidentBytes = peakResidentBytes?.Invoke(),
            MusicStartResidentBytes = musicStartResidentBytes,
            PeakManagedBytes = peakManagedBytes,
            Interruptions = interruptions,
            MusicPlaybackRequired = CheckMusicPlayback,
            MusicPlayback = playback,
            Sidecars = sidecars,
            Assets = results
        };
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
        var temp = reportPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, reportPath, overwrite: true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (songCheck is not null || replay is not null)
                GameMedia.Stop();
            scene?.Dispose();
            source?.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed record AssetResult(string Name, string? Sha256, string? Reader, string? Type, object? Details, string? Error);
    private sealed record PlaybackResult(string Name, object? Details, string? Error);
}
