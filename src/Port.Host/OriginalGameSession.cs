using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
#if ILOMILO_QUEST
using Microsoft.Xna.Framework.Input;
#endif
using Port.Bridge;
using Port.Content;
using GameMediaPlayer = Microsoft.Xna.Framework.Media.MediaPlayer;

namespace Port.Host;

internal sealed class OriginalGameSession : IDisposable
{
    private readonly BridgeSession bridge;
    private readonly StreamWriter gameLog;
    private readonly GamePresentation? presentation;
    private readonly EventHandler<EventArgs>? originalMediaStateChanged;
    private readonly EventHandler<EventArgs>? originalActiveSongChanged;
    private Func<int>? screenReader;
    private GraphicsDevice? graphicsDevice;
    private IGraphicsDeviceService? androidGraphics;
    private bool musicSuspended;
    private bool disposed;

    public OriginalGameSession(string payload, string logPath, string savePath, bool desktop = false,
        string? probeOutput = null, bool traceTouches = false,
        Func<(double X, double Y, double Z)?>? readAccelerometer = null,
        Func<Game, Viewport, Rectangle>? readSafeArea = null,
        IReadOnlyDictionary<string, byte[]>? enhancedContent = null,
        bool enableEmulatedTouch = false, IEnumerable<string>? enhancedSongPaths = null
#if ILOMILO_QUEST
        , Func<string, string>? adaptEngine = null
#endif
        )
    {
        payload = Path.GetFullPath(payload);
        var contentRoot = Path.Combine(payload, "Content");
        var songPaths = enhancedSongPaths?.Select(Path.GetFullPath).ToHashSet(StringComparer.Ordinal);
        var assemblies = new PreparedAssemblies(payload
#if ILOMILO_QUEST
            , adaptEngine
#endif
            );
        OriginalLevelReader.Register(assemblies.Engine, assemblies.Skinning);
        var scaleToDisplay = OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();
        if (scaleToDisplay)
            ReadableBufferReaders.Register();
        if (OperatingSystem.IsAndroid())
            AndroidFileSongReader.Register();
        var entry = assemblies.Entry.GetType("WPGame.Game1", throwOnError: true)!;
        var engine = entry.BaseType!;
        var leaderboardScores = new OriginalLeaderboardScores(engine);
        var logField = engine.GetField("a2", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(engine.FullName, "a2");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logPath))!);
        Directory.CreateDirectory(savePath);
        gameLog = new GameLog(logPath) { AutoFlush = true };
        Action<string>? loadedTexture = null;
#if ILOMILO_QUEST
        loadedTexture = message =>
        {
            gameLog.WriteLine(message);
            Android.Util.Log.Info("IlomiloQuest", message);
        };
#endif
        var screen = scaleToDisplay ? engine.GetField("ao", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(engine.FullName, "ao") : null;
        const BindingFlags staticGameMembers = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        var buttonStates = scaleToDisplay ? engine.GetField("a7", staticGameMembers)
            ?? throw new MissingFieldException(engine.FullName, "a7") : null;
        var levelTouchReset = scaleToDisplay ? assemblies.Engine.GetType("a.bt", throwOnError: true)!
            .GetMethod("c", staticGameMembers, Type.EmptyTypes)?.CreateDelegate<Action>()
            ?? throw new MissingMethodException("a.bt", "c") : null;
        int GetScreen() => Convert.ToInt32(screen!.GetValue(Game));
        screenReader = screen is null ? null : GetScreen;
#if ILOMILO_QUEST
        if (adaptEngine is not null)
        {
            var level = engine.GetField("ac", staticGameMembers)
                ?? throw new MissingFieldException(engine.FullName, "ac");
            var pause = level.FieldType.GetMethod("a2", BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic, Type.EmptyTypes) ?? throw new MissingMethodException(level.FieldType.FullName, "a2");
            RequestImmersivePause = () =>
            {
                if (level.GetValue(null) is { } activeLevel)
                    pause.Invoke(activeLevel, null);
            };
            CancelImmersiveGamePad = () =>
            {
                if (buttonStates?.GetValue(null) is Array states)
                {
                    // A controller disconnect or menu transition must not fire the engine's release actions.
                    Array.Clear(states, 210, 1); // Pick up or put down a box.
                    Array.Clear(states, 212, 1); // Switch characters.
                }
            };
        }
#endif
        if (scaleToDisplay || probeOutput is not null)
        {
            var clock = probeOutput is null ? null : entry.GetField("clk", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(entry.FullName, "clk");
            presentation = new GamePresentation(scaleToDisplay,
                probeOutput, () => (int)clock!.GetValue(Game)!,
                screen is null ? null : GetScreen, readSafeArea, CancelOriginalTouches, gameLog.WriteLine);
        }
        bridge = new BridgeSession(hasAccelerometer: readAccelerometer is not null)
        {
            OfflineTrial = false,
            ContentFactory = (services, root) => new ExactContentManager(services,
                root.Length == 0 ? payload : contentRoot, enhancedContent, root.Length == 0 ? "" : "Content/",
                LogOverride, songPaths, loadedTexture),
            OpenContent = path => OpenContentFile(payload, path, enhancedContent, LogOverride),
            Log = gameLog.WriteLine,
            SaveDirectory = Path.GetFullPath(savePath),
            ReadLocalLeaderboardScore = leaderboardScores.Read,
            BeginDraw = presentation is null ? null : presentation.Begin,
            EndDraw = presentation is null ? null : presentation.End,
#if ILOMILO_QUEST
            BeginUiLayer = presentation!.BeginUiLayer,
            EndUiLayer = presentation!.EndUiLayer,
            SceneClearColor = presentation!.SceneClearColor,
            HideTitleBackdrop = () => presentation!.IsTitle && presentation.TransparentBackground,
            ReadGamePad = player => player == PlayerIndex.One && presentation!.ReadImmersiveGamePad is { } read
                ? read() : GamePad.GetState(player),
#endif
            PresentationTarget = presentation is null ? null : presentation.Target,
            OverrideView = presentation is null ? null : presentation.WorldView,
            ExpandWorldProjection = scaleToDisplay ? presentation!.ExpandWorldProjection : null,
            SpriteTransform = scaleToDisplay ? presentation!.SpriteTransform : null,
            SplashPadding = scaleToDisplay ? presentation!.SplashPadding : null,
            OffsetUiViewport = scaleToDisplay ? presentation!.OffsetUiViewport : null,
            MapTouches = scaleToDisplay ? presentation!.MapTouches : null,
            IsOriginalTitleScreen = screen is null ? null : () => GetScreen() == GamePresentation.TitleScreen,
            TraceTouches = traceTouches
        };
        Game? game = null;
        try
        {
            logField.SetValue(null, gameLog);
            game = (Game)(Activator.CreateInstance(entry) ?? throw new InvalidOperationException("Game construction failed."));
            if (enableEmulatedTouch)
            {
                // The engine's Initialize method enables touch only if MonoGame detects a touchscreen.
                var touchMode = engine.GetField("ay", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new MissingFieldException(engine.FullName, "ay");
                touchMode.SetValue(game, true);
                gameLog.WriteLine("Enabled game touch controls for emulated touch.");
            }
            var oldContent = game.Content;
            game.Content = new ExactContentManager(game.Services, contentRoot, enhancedContent, "Content/",
                LogOverride, songPaths, loadedTexture);
            oldContent.Dispose();
            Game = game;
            if (scaleToDisplay)
            {
                // The Windows Phone handler immediately resumes any paused song.
                originalActiveSongChanged = OriginalMediaHandler("b");
                originalMediaStateChanged = OriginalMediaHandler("a");
                GameMediaPlayer.MediaStateChanged -= originalMediaStateChanged;
                GameMediaPlayer.MediaStateChanged += OnMediaStateChanged;
                Game.Window.OrientationChanged += OnOrientationChanged;
            }
            Game.Components.Add(new BridgeUpdate(Game, bridge, readAccelerometer));
            if (desktop)
            {
                Game.IsMouseVisible = true;
                var graphics = (GraphicsDeviceManager)Game.Services.GetService<IGraphicsDeviceManager>();
                graphics.IsFullScreen = false;
                graphics.ApplyChanges();
            }
            bridge.DispatchLifecycle(LifecycleEvent.Launch);
        }
        catch
        {
            ReleaseMediaHandlers();
            game?.Dispose();
            bridge.Dispose();
            gameLog.Dispose();
            throw;
        }

        EventHandler<EventArgs> OriginalMediaHandler(string name) =>
            (engine.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic,
                [typeof(object), typeof(EventArgs)]) ?? throw new MissingMethodException(engine.FullName, name))
            .CreateDelegate<EventHandler<EventArgs>>(Game);

        void LogOverride(string path) => gameLog.WriteLine($"Opened enhanced content: {path}.");

        void CancelOriginalTouches(int? currentScreen)
        {
            if (currentScreen == GamePresentation.TitleScreen && bridge!.CancelTitleTouch() &&
                buttonStates?.GetValue(null) is Array states)
                Array.Clear(states, 200, 1); // The original input loop's left-button slot.
            if (currentScreen == 11)
                levelTouchReset?.Invoke();
        }
    }

    public Game Game { get; }
    public int Screen => screenReader?.Invoke() ?? -1;
#if ILOMILO_QUEST
    public GamePresentation ImmersivePresentation => presentation!;
    public Action? RequestImmersivePause { get; }
    public Action? CancelImmersiveGamePad { get; }
#endif

    public void Run()
    {
        if (OperatingSystem.IsAndroid())
        {
            androidGraphics = Game.Services.GetService<IGraphicsDeviceService>();
            if (androidGraphics is not null)
                androidGraphics.DeviceReset += OnGraphicsReset;
        }
        Game.Run();
        if (OperatingSystem.IsIOS())
        {
            graphicsDevice = Game.GraphicsDevice;
            graphicsDevice.DeviceReset += OnGraphicsReset;
        }
    }

    public void DispatchLifecycle(LifecycleEvent change)
    {
        gameLog.WriteLine($"Lifecycle {change}.");
        bridge.DispatchLifecycle(change);
    }

    public void CancelTouches() => presentation?.CancelTouches();

    public void SetMusicSuspended(bool suspended) => musicSuspended = suspended;

    public void Record(string message) => gameLog.WriteLine(message);

    private void OnMediaStateChanged(object? sender, EventArgs args)
    {
        if (!musicSuspended)
            originalMediaStateChanged?.Invoke(sender, args);
    }

    private void OnOrientationChanged(object? sender, EventArgs args) => presentation?.CancelTouches();

    private void OnGraphicsReset(object? sender, EventArgs args) => presentation?.RefreshSurface();

    private void ReleaseMediaHandlers()
    {
        if (originalMediaStateChanged is not null)
            GameMediaPlayer.MediaStateChanged -= OnMediaStateChanged;
        if (originalActiveSongChanged is not null)
            GameMediaPlayer.ActiveSongChanged -= originalActiveSongChanged;
    }

    private static Stream OpenContentFile(string payload, string path,
        IReadOnlyDictionary<string, byte[]>? enhancedContent, Action<string> opened)
    {
        path = path.Replace('\\', '/');
        var fullPath = Path.GetFullPath(path, payload);
        if (!fullPath.StartsWith(Path.Combine(payload, "Content") + Path.DirectorySeparatorChar,
                StringComparison.Ordinal))
            throw new FileNotFoundException($"Content stream is outside the staged content: {path}");
        if (enhancedContent?.TryGetValue(path, out var bytes) == true)
        {
            opened(path);
            return new MemoryStream(bytes, writable: false);
        }
        return File.OpenRead(fullPath);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        try
        {
            bridge.DispatchLifecycle(LifecycleEvent.Close);
        }
        finally
        {
            ReleaseMediaHandlers();
            if (OperatingSystem.IsIOS() || OperatingSystem.IsAndroid())
                Game.Window.OrientationChanged -= OnOrientationChanged;
            if (graphicsDevice is not null)
                graphicsDevice.DeviceReset -= OnGraphicsReset;
            if (androidGraphics is not null)
                androidGraphics.DeviceReset -= OnGraphicsReset;
            presentation?.Dispose();
            Game.Dispose();
            bridge.Dispose();
            gameLog.Dispose();
        }
    }

    private sealed class GameLog(string path) : StreamWriter(path)
    {
        private readonly object sync = new();

        public override void WriteLine(string? value)
        {
            lock (sync)
                base.WriteLine(value);
        }
    }

    private sealed class BridgeUpdate(Game game, BridgeSession bridge,
        Func<(double X, double Y, double Z)?>? readAccelerometer) : GameComponent(game)
    {
        public override void Update(GameTime gameTime)
        {
            if (readAccelerometer?.Invoke() is { } reading)
                bridge.PostAccelerometer(reading.X, reading.Y, reading.Z);
            bridge.Pump();
        }
    }
}
