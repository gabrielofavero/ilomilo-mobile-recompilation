using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
#if ANDROID || IOS
using Microsoft.Xna.Framework.Input;
#endif
using Microsoft.Xna.Framework.Input.Touch;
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
#if ANDROID || IOS
    private readonly MobileGameClock gameClock;
#if !ILOMILO_QUEST
    private readonly GameplayFrameRate gameplayFps;
    private readonly MobileController mobileController;
#endif
    public MobileFrameRate FrameRate { get; }
    public Func<bool>? AllowMobileDraw { get; set; }
#endif

    public OriginalGameSession(string payload, string logPath, string savePath, bool desktop = false,
        string? probeOutput = null, bool traceTouches = false,
        Func<(double X, double Y, double Z)?>? readAccelerometer = null,
        Func<Game, Viewport, GameDisplayAreas>? readDisplayAreas = null,
        IReadOnlyDictionary<string, byte[]>? enhancedContent = null,
        bool enableEmulatedTouch = false, IEnumerable<string>? enhancedSongPaths = null, string? legacySavePath = null
#if ANDROID || IOS
        , MobileFrameRate? frameRate = null
#endif
        )
    {
        payload = Path.GetFullPath(payload);
        var contentRoot = Path.Combine(payload, "Content");
        var songPaths = enhancedSongPaths?.Select(Path.GetFullPath).ToHashSet(StringComparer.Ordinal);
        var assemblies = new PreparedAssemblies(payload
#if ANDROID || IOS
            , MobileGameAssembly.Adapt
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
#if ANDROID || IOS
        const bool quest =
#if ILOMILO_QUEST
            true;
#else
            false;
#endif
        FrameRate = frameRate ?? new MobileFrameRate(null, null);
        var optionsMenu = new MobileOptions(engine, FrameRate, quest);
#endif
        var leaderboardScores = new OriginalLeaderboardScores(engine);
        var logField = engine.GetField("a2", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new MissingFieldException(engine.FullName, "a2");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(logPath))!);
        Directory.CreateDirectory(savePath);
        gameLog = new GameLog(logPath) { AutoFlush = true };
#if (ANDROID || IOS) && !ILOMILO_QUEST
        gameplayFps = new("rendered frames", message =>
        {
            gameLog.WriteLine(message);
#if ANDROID
            Android.Util.Log.Info("PortAndroidPlayer", message);
#endif
        });
#endif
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
#if (ANDROID || IOS) && !ILOMILO_QUEST
        mobileController = new(new CameraZoom(engine), CancelGamePadActions, () => levelTouchReset?.Invoke());
#endif
#if ILOMILO_QUEST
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
            CancelImmersiveGamePad = CancelGamePadActions;
        }
#endif
        if (scaleToDisplay || probeOutput is not null)
        {
            var clock = probeOutput is null ? null : entry.GetField("clk", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(entry.FullName, "clk");
            presentation = new GamePresentation(scaleToDisplay,
                probeOutput, () => (int)clock!.GetValue(Game)!,
                screen is null ? null : GetScreen, readDisplayAreas, CancelOriginalTouches, gameLog.WriteLine);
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
#if ANDROID || IOS
            UpdateGameFrame = AdvanceMobileFrame,
            BeginGameFrame = BeginMobileDraw,
            BuildOptions = optionsMenu.Build,
            ResetOptions = optionsMenu.Reset,
            OptionsAction = optionsMenu.HandleAction,
            OptionsBack = optionsMenu.HandleBack,
#endif
#if (ANDROID || IOS) && !ILOMILO_QUEST
            EndDraw = game =>
            {
                presentation?.End(game);
                gameplayFps.Record(Screen == GamePresentation.GameplayScreen && game.IsActive, rendered: true);
            },
#else
            EndDraw = presentation is null ? null : presentation.End,
#endif
#if ILOMILO_QUEST
            SkipWindowPresent = () => presentation!.SkipWindowPresent,
            BeginUiLayer = presentation!.BeginUiLayer,
            EndUiLayer = presentation!.EndUiLayer,
            SceneClearColor = presentation!.SceneClearColor,
            HideTitleBackdrop = () => presentation!.IsTitle && presentation.TransparentBackground,
            ReadGamePad = player => player == PlayerIndex.One && presentation!.ReadImmersiveGamePad is { } read
                ? read() : GamePad.GetState(player),
#elif ANDROID || IOS
            ReadGamePad = player => player == PlayerIndex.One && Screen == GamePresentation.GameplayScreen
                ? mobileController.Sample(GamePad.GetState(player, GamePadDeadZone.None), TouchPanel.GetState())
                : GamePad.GetState(player),
            ReadTouches = mobileController.ReadTouches,
            TouchHudOpacity = () => Screen == GamePresentation.GameplayScreen ? mobileController.HudOpacity : 1f,
#endif
            PresentationTarget = presentation is null ? null : presentation.Target,
            OverrideView = presentation is null ? null : presentation.WorldView,
            ExpandWorldProjection = scaleToDisplay ? presentation!.ExpandWorldProjection : null,
            SpriteTransform = scaleToDisplay ? presentation!.SpriteTransform : null,
            SplashPadding = scaleToDisplay ? presentation!.SplashPadding : null,
            OffsetUiViewport = scaleToDisplay ? presentation!.OffsetUiViewport : null,
            MapTouches = scaleToDisplay ? MapTouches : null,
            IsOriginalTitleScreen = screen is null ? null : () => GetScreen() == GamePresentation.TitleScreen,
            TraceTouches = traceTouches
        };
        Game? game = null;
        try
        {
            if (legacySavePath is not null)
                bridge.MigrateSaves(legacySavePath);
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
#if ANDROID || IOS
            var update = entry.GetMethod(MobileGameAssembly.SimulationUpdate,
                BindingFlags.Instance | BindingFlags.NonPublic)?.CreateDelegate<Action<GameTime>>(Game)
                ?? throw new MissingMethodException(entry.FullName, MobileGameAssembly.SimulationUpdate);
            gameClock = new(() => Game.TargetElapsedTime, Game.MaxElapsedTime, update);
            Game.IsFixedTimeStep = false;
#endif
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

        TouchCollection MapTouches(TouchCollection touches)
        {
            var mapped = presentation!.MapTouches(touches);
#if (ANDROID || IOS) && !ILOMILO_QUEST
            if (Screen == GamePresentation.GameplayScreen)
                return mobileController.MapCamera(mapped);
#endif
            return mapped;
        }

#if ANDROID || IOS
        void CancelGamePadActions()
        {
            if (buttonStates?.GetValue(null) is Array states)
            {
                // A cancellation must clear actions that the engine fires on button release.
                Array.Clear(states, 210, 1); // Pick up or put down a box.
                Array.Clear(states, 212, 1); // Switch characters.
            }
        }
#endif

        void CancelOriginalTouches(int? currentScreen)
        {
            if (currentScreen == GamePresentation.TitleScreen && bridge!.CancelTitleTouch() &&
                buttonStates?.GetValue(null) is Array states)
                Array.Clear(states, 200, 1); // The original input loop's left-button slot.
            if (currentScreen == GamePresentation.GameplayScreen)
                levelTouchReset?.Invoke();
        }
    }

    public Game Game { get; }
    public int Screen => screenReader?.Invoke() ?? -1;
#if ANDROID || IOS
    private void AdvanceMobileFrame(GameTime time)
    {
        gameClock.Advance(time);
#if !ILOMILO_QUEST
        mobileController.Advance(time.ElapsedGameTime, Screen == GamePresentation.GameplayScreen);
#endif
    }

    private bool BeginMobileDraw()
    {
        if (AllowMobileDraw?.Invoke() == false)
            return false;
        gameClock.BeginDraw();
        return true;
    }

    public void ResetElapsedTime()
    {
        gameClock.ResetElapsedTime();
#if !ILOMILO_QUEST
        gameplayFps.Reset();
#endif
        Game.ResetElapsedTime();
    }
#endif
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
#if (ANDROID || IOS) && !ILOMILO_QUEST
        if (change == LifecycleEvent.Deactivate)
            mobileController.Reset();
#endif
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
