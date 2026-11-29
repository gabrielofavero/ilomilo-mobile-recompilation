using Android.App;
using Android.Content.PM;
using Android.Hardware;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Port.Bridge;
using Port.Host;

namespace Port.AndroidPlayer;

[Activity(Label = "ilomilo", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.KeyboardHidden |
        ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize |
        ConfigChanges.Density | ConfigChanges.UiMode,
    ScreenOrientation = ScreenOrientation.SensorLandscape)]
public sealed class MainActivity : AndroidGameActivity
{
    private OriginalGameSession? session;
    private AndroidMusic? music;
    private AndroidAccelerometer? accelerometer;
    private bool resumed;
    private bool focused;
    private bool active;
    private bool loopStarted;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        // The shared bridge dispatches phone events on the thread that created the game.
        RenderOnUIThread = true;
        AutoPauseAndResumeMediaPlayer = false;
        Resumed += ActivityResumed;
        Paused += ActivityPaused;
        StartGame();
    }

    private void StartGame()
    {
        if (session is not null)
            return;

        var files = FilesDir!.AbsolutePath;
        var log = Path.Combine(files, "game.log");
        try
        {
            if (!StagedPayload.TryOpen(files, out var payload, out var fingerprint, out var message))
            {
                ShowRetry(message);
                return;
            }
            var features = PackageManager!;
            var emulatedTouch = features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureFaketouch) &&
                !features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureTouchscreen);
            if (features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureSensorAccelerometer) &&
                GetSystemService(SensorService) is SensorManager sensors &&
                sensors.GetDefaultSensor(SensorType.Accelerometer) is { } sensor)
                accelerometer = new(sensors, sensor);
            session = new(payload, log, Path.Combine(files, "Saves"),
                probeOutput: File.Exists(Path.Combine(files, "ProbePresentation")) ? Path.Combine(files, "presentation") : null,
                traceTouches: File.Exists(Path.Combine(files, "ProbeTouch")),
                readAccelerometer: accelerometer is { } motion ? motion.Read : null, readSafeArea: ReadSafeArea,
                enableEmulatedTouch: emulatedTouch);
            session.Record($"Android payload {fingerprint}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}.");
            var graphics = session.Game.Services.GetService<IGraphicsDeviceManager>() as GraphicsDeviceManager
                ?? throw new InvalidOperationException("The prepared game did not create a graphics device manager.");
            graphics.SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
            var view = session.Game.Services.GetService<View>() as MonoGameAndroidGameView
                ?? throw new InvalidOperationException("MonoGame did not create an Android view.");
            SetContentView(view);
            // Retry can attach a new view after the Android activity has already resumed.
            if (resumed)
                view.Resume();
            session.Record("Starting the MonoGame loop.");
            session.Run();
            session.Record("Started the MonoGame loop.");
            loopStarted = true;
            UpdateActivation();
        }
        catch (Exception error)
        {
            ReportStartupError(error, log);
        }
    }

    private void ReportStartupError(Exception error, string log)
    {
        accelerometer?.Dispose();
        accelerometer = null;
        music?.Dispose();
        music = null;
        session?.Dispose();
        session = null;
        active = false;
        loopStarted = false;
        Android.Util.Log.Error("PortAndroidPlayer", error.ToString());
        File.AppendAllText(log, error + System.Environment.NewLine);
        ShowRetry("ilomilo could not start. See game.log in the app’s storage.");
    }

    private void ShowRetry(string message)
    {
        var status = new LinearLayout(this) { Orientation = Orientation.Vertical };
        status.SetGravity(GravityFlags.Center);
        status.SetPadding(24, 24, 24, 24);
        status.AddView(new TextView(this) { Text = message });
        var retry = new Button(this) { Text = "Retry" };
        retry.Click += (_, _) => StartGame();
        status.AddView(retry);
        SetContentView(status);
    }

    private void ActivityResumed(object? sender, EventArgs args)
    {
        if (!ReferenceEquals(sender, this))
            return;
        resumed = true;
        UpdateActivation();
    }

    private void ActivityPaused(object? sender, EventArgs args)
    {
        if (!ReferenceEquals(sender, this))
            return;
        resumed = false;
        UpdateActivation();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        focused = hasFocus;
        UpdateActivation();
    }

    public override bool DispatchTouchEvent(MotionEvent? motion)
    {
        var handled = base.DispatchTouchEvent(motion);
        if (motion?.ActionMasked == MotionEventActions.Cancel)
            session?.CancelTouches();
        return handled;
    }

    private void UpdateActivation()
    {
        var shouldActivate = resumed && focused;
        if (session is null || !loopStarted || shouldActivate == active)
            return;
        active = shouldActivate;
        if (active)
        {
            session.DispatchLifecycle(LifecycleEvent.Activate);
            session.Game.ResetElapsedTime();
            music ??= new AndroidMusic(this, session);
            music.SetActive(true);
            accelerometer?.SetActive(true);
        }
        else
        {
            session.CancelTouches();
            music?.SetActive(false);
            accelerometer?.SetActive(false);
            session.DispatchLifecycle(LifecycleEvent.Deactivate);
        }
    }

    private static Rectangle ReadSafeArea(Game game, Viewport viewport)
    {
        var view = game.Services.GetService<View>();
        if (view is not { Width: > 0, Height: > 0, RootWindowInsets: { } insets })
            return viewport.Bounds;

        var horizontal = viewport.Width / (double)view.Width;
        var vertical = viewport.Height / (double)view.Height;
        var (left, top, right, bottom) = ReadInsets(insets);
        var x = (int)Math.Ceiling(left * horizontal);
        var y = (int)Math.Ceiling(top * vertical);
        return new Rectangle(x, y, viewport.Width - x - (int)Math.Ceiling(right * horizontal),
            viewport.Height - y - (int)Math.Ceiling(bottom * vertical));
    }

    private static (int Left, int Top, int Right, int Bottom) ReadInsets(WindowInsets insets)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var edges = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
            return (edges.Left, edges.Top, edges.Right, edges.Bottom);
        }
#pragma warning disable CA1422 // The API 24–29 fallback uses legacy window insets.
        return (insets.SystemWindowInsetLeft, insets.SystemWindowInsetTop,
            insets.SystemWindowInsetRight, insets.SystemWindowInsetBottom);
#pragma warning restore CA1422
    }

    protected override void OnDestroy()
    {
        var closingPanel = IsFinishing;
        Resumed -= ActivityResumed;
        Paused -= ActivityPaused;
        resumed = false;
        UpdateActivation();
        music?.Dispose();
        music = null;
        accelerometer?.Dispose();
        accelerometer = null;
        session?.Dispose();
        session = null;
        base.OnDestroy();

        // The original engine retains its singleton and loaded game state for the process lifetime.
        // A panel close ends the session. Pausing or losing focus keeps it available to resume.
        if (closingPanel)
            Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
    }
}
