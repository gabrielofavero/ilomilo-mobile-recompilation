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
    private bool active;
    private Action? startWhenActive;
    private StartupStatus? startupStatus;

    public override UIWindow? Window { get; set; }

    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));

    public override void FinishedLaunching(UIApplication application)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var support = NSFileManager.DefaultManager.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory,
            NSSearchPathDomain.User)[0].Path!;
        var bundle = NSBundle.MainBundle.BundlePath;
        var logPath = Path.Combine(documents, "game.log");
        BeginPreparation(documents, support, bundle, logPath);
    }

    private void BeginPreparation(string documents, string support, string bundle, string logPath)
    {
        ShowStatus("Preparing ilomilo…");
        _ = PrepareAndStart(documents, support, bundle, logPath);
    }

    private async Task PrepareAndStart(string documents, string support, string bundle, string logPath)
    {
        StagedGame prepared;
        try
        {
            prepared = await Task.Run(() => StagedGame.Open(documents, support, bundle)).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            BeginInvokeOnMainThread(() => ReportStartupError(error, logPath,
                () => BeginPreparation(documents, support, bundle, logPath)));
            return;
        }

        BeginInvokeOnMainThread(() =>
        {
            WhenActive(() =>
            {
                void Continue() => WhenActive(() => StartGame(prepared, documents, support, logPath));
                if (prepared.Xap is { } xap && Window?.RootViewController is { } controller)
                    PromptToDeleteXap(controller, xap, logPath, Continue);
                else
                    Continue();
            });
        });
    }

    private void WhenActive(Action action)
    {
        if (active)
            action();
        else
            startWhenActive = action;
    }

    private void PromptToDeleteXap(UIViewController controller, ImportedXap xap, string logPath, Action start)
    {
        var alert = UIAlertController.Create("Delete the imported XAP?",
            $"ilomilo is ready to play. You can delete {Path.GetFileName(xap.Path)} from this app’s Documents.",
            UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create("Keep XAP", UIAlertActionStyle.Cancel,
            _ => BeginInvokeOnMainThread(start)));
        alert.AddAction(UIAlertAction.Create("Delete XAP", UIAlertActionStyle.Destructive, _ =>
        {
            try
            {
                xap.Delete();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                File.AppendAllText(logPath, error + Environment.NewLine);
                controller.DismissViewController(false, () =>
                {
                    var failure = UIAlertController.Create("Couldn’t delete the XAP",
                        "You can remove it later in Files.", UIAlertControllerStyle.Alert);
                    failure.AddAction(UIAlertAction.Create("Continue", UIAlertActionStyle.Default,
                        _ => BeginInvokeOnMainThread(start)));
                    controller.PresentViewController(failure, true, null);
                });
                return;
            }
            BeginInvokeOnMainThread(start);
        }));
        controller.PresentViewController(alert, true, null);
    }

    private void StartGame(StagedGame prepared, string documents, string support, string logPath)
    {
        try
        {
            if (Window is { } statusWindow)
            {
                statusWindow.Hidden = true;
                Window = null;
                startupStatus = null;
            }
            var probe = File.Exists(Path.Combine(documents, "ProbePresentation"))
                ? Path.Combine(documents, "presentation")
                : null;
            accelerometer = new CMMotionManager { AccelerometerUpdateInterval = 1.0 / 50 };
            session = new(prepared.Payload, logPath, Path.Combine(support, "Saves"), probeOutput: probe,
                traceTouches: File.Exists(Path.Combine(documents, "ProbeTouch")),
                readAccelerometer: accelerometer.AccelerometerAvailable ? ReadAccelerometer : null,
                readSafeArea: ReadSafeArea);
            session.Record($"Build {NSBundle.MainBundle.InfoDictionary?["CFBundleVersion"]}, source: {prepared.Source}.");
            var graphics = session.Game.Services.GetService<IGraphicsDeviceManager>() as GraphicsDeviceManager
                ?? throw new InvalidOperationException("The original game did not create a graphics device manager.");
            graphics.SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
            music = new IosMusic(session);
            session.Run();
            ResumeInputAndAudio();
        }
        catch (Exception error)
        {
            music?.Dispose();
            music = null;
            DisposeAccelerometer();
            session?.Dispose();
            session = null;
            ReportStartupError(error, logPath);
        }
    }

    private void ReportStartupError(Exception error, string logPath, Action? retry = null)
    {
        File.AppendAllText(logPath, error + Environment.NewLine);
        var message = retry is null
            ? "The original game could not start. See game.log in the app’s Documents."
            : error is FileNotFoundException or InvalidDataException
                ? error.Message
                : "ilomilo could not prepare the XAP. See game.log in the app’s Documents.";
        ShowStatus(message, retry);
    }

    public override void OnActivated(UIApplication application)
    {
        active = true;
        if (backgrounded)
        {
            backgrounded = false;
            session?.DispatchLifecycle(LifecycleEvent.Activate);
        }

        var start = startWhenActive;
        startWhenActive = null;
        if (start is not null)
            start();
        else
            ResumeInputAndAudio();
    }

    private void ResumeInputAndAudio()
    {
        session?.Game.ResetElapsedTime();
        music?.SetActive(true);
        if (accelerometer is { AccelerometerAvailable: true, AccelerometerActive: false })
            accelerometer.StartAccelerometerUpdates();
    }

    public override void OnResignActivation(UIApplication application)
    {
        active = false;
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

    private void ShowStatus(string message, Action? retry = null)
    {
        if (startupStatus is null)
        {
            startupStatus = new StartupStatus();
#pragma warning disable CA1422
            Window = new UIWindow { RootViewController = startupStatus };
#pragma warning restore CA1422
            Window.MakeKeyAndVisible();
        }
        startupStatus.Show(message, retry);
    }

    private sealed class StartupStatus : UIViewController
    {
        private readonly UILabel label = new() { Lines = 0, TextAlignment = UITextAlignment.Center };
        private readonly UIButton retryButton = UIButton.FromType(UIButtonType.System);
        private Action? retry;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            var view = View!;
            view.BackgroundColor = UIColor.SystemBackground;
            retryButton.SetTitle("Retry", UIControlState.Normal);
            retryButton.TouchUpInside += (_, _) =>
            {
                var attempt = retry;
                retry = null;
                attempt?.Invoke();
            };

            var stack = new UIStackView
            {
                Axis = UILayoutConstraintAxis.Vertical,
                Alignment = UIStackViewAlignment.Center,
                Spacing = 16,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            stack.AddArrangedSubview(label);
            stack.AddArrangedSubview(retryButton);
            view.AddSubview(stack);
            var area = view.SafeAreaLayoutGuide;
            NSLayoutConstraint.ActivateConstraints([
                stack.CenterYAnchor.ConstraintEqualTo(area.CenterYAnchor),
                stack.LeadingAnchor.ConstraintEqualTo(area.LeadingAnchor, 24),
                stack.TrailingAnchor.ConstraintEqualTo(area.TrailingAnchor, -24)
            ]);
        }

        public void Show(string message, Action? retryAction)
        {
            label.Text = message;
            retry = retryAction;
            retryButton.Hidden = retryAction is null;
        }
    }
}
