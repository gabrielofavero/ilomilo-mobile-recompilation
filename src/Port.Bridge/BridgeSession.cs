using System.Collections.Concurrent;
using Microsoft.Devices.Sensors;
using Microsoft.Phone.Shell;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Bridge;

public enum LifecycleEvent
{
    Launch,
    Activate,
    Deactivate,
    Close
}

/// <summary>Host-owned compatibility state for one game instance. The host pumps on the game thread.</summary>
public sealed class BridgeSession : IDisposable
{
    private readonly int gameThread = Environment.CurrentManagedThreadId;
    private readonly ConcurrentQueue<LifecycleEvent> pending = new();
    private readonly Queue<Action> leaderboardCallbacks = new();
    private readonly object motionLock = new();
    private readonly object saveLock = new();
    private AccelerometerReadingEventArgs? motion;
    private bool acceptMotion;
    private OriginalSaveStore? saves;
    private static BridgeSession? current;
    private bool disposed;

    public BridgeSession(bool hasAccelerometer = false, StartupMode startupMode = StartupMode.Launch)
    {
        HasAccelerometer = hasAccelerometer;
        ApplicationService = new PhoneApplicationService(startupMode);
        if (Interlocked.CompareExchange(ref current, this, null) is not null)
            throw new InvalidOperationException("A game compatibility session already exists.");
    }

    internal static BridgeSession? Active => Volatile.Read(ref current);
    internal static BridgeSession Current => Active ??
        throw new InvalidOperationException("The host must open a BridgeSession on the game thread before constructing the game.");

    internal PhoneApplicationService ApplicationService { get; }
    internal bool HasAccelerometer { get; }
    internal bool SimulateTrialMode { get; set; }
    internal event EventHandler<AccelerometerReadingEventArgs>? Motion;

    public Func<IServiceProvider, string, ContentManager>? ContentFactory { get; init; }
    public Func<string, Stream>? OpenContent { get; init; }
    public Action<string>? Log { get; init; }
    public string? SaveDirectory { get; init; }
    public Func<int, long?>? ReadLocalLeaderboardScore { get; init; }
    internal OriginalSaveStore Saves
    {
        get
        {
            lock (saveLock)
                return saves ??= new OriginalSaveStore(
                    SaveDirectory ?? throw new InvalidOperationException("The host has no save directory."), Log);
        }
    }
    public void MigrateSaves(string legacyDirectory) => Saves.MigrateFrom(legacyDirectory);

    public bool? OfflineTrial { get; init; }
    public Action<Game>? BeginDraw { get; init; }
    public Action<Game>? EndDraw { get; init; }
    public Action<GameTime>? UpdateGameFrame { get; init; }
    public Func<bool>? BeginGameFrame { get; init; }
    public Action<object>? BuildOptions { get; init; }
    public Action<object>? ResetOptions { get; init; }
    public Func<object, string, bool>? OptionsAction { get; init; }
    public Func<object?, int, bool>? OptionsBack { get; init; }
    public Func<bool>? SkipWindowPresent { get; init; }
    public Action<bool>? BeginUiLayer { get; init; }
    public Action? EndUiLayer { get; init; }
    public Func<RenderTarget2D?>? PresentationTarget { get; init; }
    public Func<Effect, Matrix, Matrix>? OverrideView { get; init; }
    public Func<Matrix, Matrix>? ExpandWorldProjection { get; init; }
    public Func<Viewport, Matrix?>? SpriteTransform { get; init; }
    public Func<Vector2>? SplashPadding { get; init; }
    public Func<Viewport, Viewport>? OffsetUiViewport { get; init; }
    public Func<Color, Color>? SceneClearColor { get; init; }
    public Func<bool>? HideTitleBackdrop { get; init; }
    public Func<TouchCollection>? ReadTouches { get; init; }
    public Func<TouchCollection, TouchCollection>? MapTouches { get; init; }
    public Func<PlayerIndex, GamePadState>? ReadGamePad { get; init; }
    public Func<float>? TouchHudOpacity { get; init; }
    public Func<bool>? IsOriginalTitleScreen { get; init; }
    public bool TraceTouches { get; init; }
    internal bool TitleTouchDown { get; set; }
    public bool CancelTitleTouch()
    {
        CheckGameThread();
        var wasDown = TitleTouchDown;
        TitleTouchDown = false;
        return wasDown;
    }

    public void PostLifecycle(LifecycleEvent change) => pending.Enqueue(change);

    internal void QueueLeaderboardCallback(Action callback)
    {
        CheckGameThread();
        leaderboardCallbacks.Enqueue(callback);
    }

    // Sensors can publish faster than the game updates. Keep the most recent sample.
    public void PostAccelerometer(double x, double y, double z)
    {
        if (!HasAccelerometer || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            return;
        lock (motionLock)
        {
            if (acceptMotion)
                motion = new AccelerometerReadingEventArgs(x, y, z);
        }
    }

    public void DispatchLifecycle(LifecycleEvent change)
    {
        CheckGameThread();
        try
        {
            ApplicationService.Dispatch(change);
        }
        finally
        {
            lock (motionLock)
            {
                acceptMotion = !disposed && ApplicationService.IsActive;
                if (!acceptMotion)
                    motion = null;
            }
        }
    }

    public void Pump()
    {
        CheckGameThread();
        while (pending.TryDequeue(out var change))
            DispatchLifecycle(change);
        while (leaderboardCallbacks.TryDequeue(out var callback))
            callback();
        AccelerometerReadingEventArgs? reading;
        lock (motionLock)
        {
            reading = motion;
            motion = null;
        }
        if (reading is not null)
            Motion?.Invoke(this, reading);
    }

    internal void CheckGameThread()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Environment.CurrentManagedThreadId != gameThread)
            throw new InvalidOperationException("Phone lifecycle and sensor callbacks must run on the game thread.");
    }

    public void Dispose()
    {
        if (disposed)
            return;
        CheckGameThread();
        disposed = true;
        lock (motionLock)
        {
            acceptMotion = false;
            motion = null;
        }
        Motion = null;
        leaderboardCallbacks.Clear();
        Interlocked.CompareExchange(ref current, null, this);
    }
}

internal static class Unavailable
{
    internal static PlatformNotSupportedException Service(string member, string reason)
    {
        var message = $"{member} is unavailable. {reason}";
        // The original entry wrapper catches update exceptions without surfacing them.
        Console.Error.WriteLine(message);
        return new PlatformNotSupportedException(message);
    }
}
