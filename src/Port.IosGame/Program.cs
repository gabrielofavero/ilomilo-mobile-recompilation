using CoreMotion;
using Foundation;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Port.Bridge;
using Port.Host;
using UIKit;

namespace Port.IosGame;

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    private OriginalGameSession? session;
    private IosMusic? music;
    private CMMotionManager? accelerometer;
    private double lastAccelerometerTimestamp;
    private bool backgrounded;

    public override UIWindow? Window { get; set; }

    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));

    public override void FinishedLaunching(UIApplication application)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var support = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory,
            NSSearchPathDomain.User)[0].Path!;
        var logPath = Path.Combine(documents, "game.log");
        try
        {
            var payload = StagedGame.Open(documents, support, out var recoveredPayload);
            var probe = File.Exists(Path.Combine(documents, "ProbePresentation"))
                ? Path.Combine(documents, "presentation")
                : null;
            accelerometer = new CMMotionManager { AccelerometerUpdateInterval = 1.0 / 50 };
            session = new(payload, logPath, Path.Combine(support, "Saves"), probeOutput: probe,
                traceTouches: File.Exists(Path.Combine(documents, "ProbeTouch")),
                readAccelerometer: accelerometer.AccelerometerAvailable ? ReadAccelerometer : null,
                readSafeArea: ReadSafeArea);
            session.Record($"Build {NSBundle.MainBundle.InfoDictionary?["CFBundleVersion"]}, payload {Path.GetFileName(payload)}.");
            if (recoveredPayload)
                session.Record("Ignored the replacement payload and kept the previously staged version.");
            var graphics = session.Game.Services.GetService<IGraphicsDeviceManager>() as GraphicsDeviceManager
                ?? throw new InvalidOperationException("The original game did not create a graphics device manager.");
            graphics.SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
            music = new IosMusic(session);
            session.Run();
        }
        catch (Exception error)
        {
            music?.Dispose();
            music = null;
            DisposeAccelerometer();
            File.AppendAllText(logPath, error + Environment.NewLine);
            ShowStatus(error is FileNotFoundException && session is null
                ? error.Message
                : "The original game could not start. See game.log in the app’s Documents.");
        }
    }

    public override void OnActivated(UIApplication application)
    {
        if (backgrounded)
        {
            backgrounded = false;
            session?.DispatchLifecycle(LifecycleEvent.Activate);
        }
        session?.Game.ResetElapsedTime();
        music?.SetActive(true);
        if (accelerometer is { AccelerometerAvailable: true, AccelerometerActive: false })
            accelerometer.StartAccelerometerUpdates();
    }

    public override void OnResignActivation(UIApplication application)
    {
        session?.CancelTouches();
        music?.SetActive(false);
        if (accelerometer is { AccelerometerActive: true })
        {
            lastAccelerometerTimestamp = accelerometer.AccelerometerData?.Timestamp ?? lastAccelerometerTimestamp;
            accelerometer.StopAccelerometerUpdates();
        }
    }

    public override void DidEnterBackground(UIApplication application)
    {
        if (backgrounded)
            return;
        backgrounded = true;
        session?.DispatchLifecycle(LifecycleEvent.Deactivate);
    }

    public override void WillTerminate(UIApplication application)
    {
        if (!backgrounded)
            session?.DispatchLifecycle(LifecycleEvent.Deactivate);
        music?.Dispose();
        DisposeAccelerometer();
        session?.Dispose();
    }

    private static Rectangle ReadSafeArea(Game game, Viewport viewport)
    {
        var view = game.Services.GetService<UIViewController>()?.View;
        if (view is null || view.Bounds.Width <= 0 || view.Bounds.Height <= 0)
            return new Rectangle(0, 0, viewport.Width, viewport.Height);
        var insets = view.SafeAreaInsets;
        var scaleX = viewport.Width / (double)view.Bounds.Width;
        var scaleY = viewport.Height / (double)view.Bounds.Height;
        var left = (int)Math.Ceiling(insets.Left * scaleX);
        var right = (int)Math.Ceiling(insets.Right * scaleX);
        var top = (int)Math.Ceiling(insets.Top * scaleY);
        var bottom = (int)Math.Ceiling(insets.Bottom * scaleY);
        return new Rectangle(left, top, viewport.Width - left - right, viewport.Height - top - bottom);
    }

    private (double X, double Y, double Z)? ReadAccelerometer()
    {
        if (accelerometer is not { AccelerometerActive: true, AccelerometerData: { } sample } ||
            sample.Timestamp <= lastAccelerometerTimestamp)
            return null;

        lastAccelerometerTimestamp = sample.Timestamp;
        var reading = sample.Acceleration;
        // Both APIs use portrait device axes and report gravity as -Z when face up.
        // The original camera already derives landscape handedness from the X reading.
        return (reading.X, reading.Y, reading.Z);
    }

    private void DisposeAccelerometer()
    {
        accelerometer?.StopAccelerometerUpdates();
        accelerometer?.Dispose();
        accelerometer = null;
    }

    private void ShowStatus(string message)
    {
        var controller = new UIViewController();
        var view = controller.View!;
        view.BackgroundColor = UIColor.SystemBackground;
        var label = new UILabel
        {
            Text = message,
            Lines = 0,
            TextAlignment = UITextAlignment.Center,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        view.AddSubview(label);
        var area = view.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints([
            label.CenterYAnchor.ConstraintEqualTo(area.CenterYAnchor),
            label.LeadingAnchor.ConstraintEqualTo(area.LeadingAnchor, 24),
            label.TrailingAnchor.ConstraintEqualTo(area.TrailingAnchor, -24)
        ]);
#pragma warning disable CA1422
        Window = new UIWindow { RootViewController = controller };
#pragma warning restore CA1422
        Window.MakeKeyAndVisible();
    }
}
