using System.Runtime.ExceptionServices;
using CoreGraphics;
using CoreMotion;
using Foundation;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Port.Bridge;
using Port.Host;
using Port.Prepare;
using UIKit;
using UniformTypeIdentifiers;

namespace Port.IosGame;

[Register("IlomiloSceneDelegate")]
public sealed class GameSceneDelegate : UIWindowSceneDelegate
{
    private static AppDelegate App => (AppDelegate)UIApplication.SharedApplication.Delegate!;

    public override UIWindow? Window { get; set; }

    public override void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is UIWindowScene windowScene)
            App.ConnectScene(this, windowScene);
    }

    public override void DidBecomeActive(UIScene scene) => App.SceneActivated();

    public override void WillResignActive(UIScene scene) => App.SceneDeactivating();

    public override void DidEnterBackground(UIScene scene) => App.SceneEnteredBackground();
}

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    private GameSceneDelegate? sceneDelegate;
    private OriginalGameSession? session;
    private IosMusic? music;
    private CMMotionManager? accelerometer;
    private double lastAccelerometerTimestamp;
    private bool backgrounded;
    private bool active;
    private bool preparing;
    private bool gameplayOrientation;
    private Action? startWhenActive;
    private StartupStatus? startupStatus;
    private string documents = null!;
    private string support = null!;
    private string bundle = null!;
    private string configuration = null!;
    private string logPath = null!;
    private StartupPackages packages = null!;
    private string? selectedDonorName;

    private StartupStatus StartupController => startupStatus!;

    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));

    internal void ConnectScene(GameSceneDelegate owner, UIWindowScene scene)
    {
        var existingWindow = sceneDelegate?.Window;
        sceneDelegate = owner;
        if (existingWindow is not null)
        {
            existingWindow.WindowScene = scene;
            owner.Window = existingWindow;
            existingWindow.MakeKeyAndVisible();
            return;
        }

        var files = NSFileManager.DefaultManager;
        documents = files.GetUrls(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User)[0].Path!;
        support = files.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory, NSSearchPathDomain.User)[0].Path!;
        bundle = NSBundle.MainBundle.BundlePath;
        configuration = Path.Combine(bundle, "Preparation");
        logPath = Path.Combine(documents, "game.log");
        packages = new StartupPackages(support, configuration);
        startupStatus = new StartupStatus();
        owner.Window = new UIWindow(scene) { RootViewController = startupStatus };
        owner.Window.MakeKeyAndVisible();
        _ = PrepareAndStart();
    }

    public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations(UIApplication application, UIWindow? forWindow) =>
        gameplayOrientation ? UIInterfaceOrientationMask.Landscape : UIInterfaceOrientationMask.AllButUpsideDown;

    private async Task PrepareAndStart(string? message = null, bool useSelection = false)
    {
        if (session is not null || preparing)
            return;

        preparing = true;
        if (message is not null)
            ShowStatus(message);
        StagedGame prepared;
        EnhancedTextures textures;
        try
        {
            (prepared, textures) = await Task.Run(() =>
            {
                Directory.CreateDirectory(documents);
                var selectedXap = useSelection ? packages.SelectedXap ??
                    throw new FileNotFoundException("Choose a game XAP before beginning the import.") : null;
                var game = StagedGame.Open(documents, support, configuration, "ios",
                    () => (typeof(Game).Assembly.Location, typeof(BridgeSession).Assembly.Location,
                        Directory.GetFiles(bundle, "*.dll").Where(IsRuntimeAssembly).ToArray()),
                    IosImportAudio.ConvertMusic, ".m4a", () => StagedGame.OpenLegacy(support), selectedXap,
                    () => BeginInvokeOnMainThread(() => ShowStatus("Preparing ilomilo…")));
                if (selectedXap is not null)
                    packages.ClearXap();
                var upgrades = EnhancedTextures.Inspect(documents, support, game.Payload, IosImportAudio.ConvertDonorMusic,
                    IosImportAudio.ConvertDonorEffect, packages.SelectedDonor);
                if (game.FirstImport || useSelection)
                {
                    if (upgrades.PendingCount > 0)
                        BeginInvokeOnMainThread(() => ShowStatus("Importing enhanced content…"));
                    ImportUpgrades(upgrades);
                }
                return (game, upgrades);
            });
        }
        catch (Exception error)
        {
            ShowImportError(error);
            return;
        }
        finally
        {
            preparing = false;
        }

        WhenActive(() =>
        {
            void Continue()
            {
                void Start() => WhenActive(() => _ = StartInLandscape(prepared, textures));
                if (prepared.Xap is { } xap)
                    PromptToDeleteXap(StartupController, xap, Start);
                else
                    Start();
            }

            if (textures.PendingCount > 0)
                PromptForUpgrades(StartupController, textures, Continue);
            else
                Continue();
        });
    }

    private void ShowImportOptions(string message)
    {
        if (message == StartupPackages.MissingXap)
        {
            message = "Add your ilomilo v1.2.0.0 XAP and optional textures in Files under On My iPhone or On My iPad → ilomilo, " +
                "or choose them below and tap Begin Import.";
        }
        ShowStatus(packages.DescribeSelections(message, selectedDonorName),
            ("Choose XAP", () => PickPackage(isXap: true)),
            ("Choose Textures", () => PickPackage(isXap: false)),
            ("Rescan Documents", () => _ = PrepareAndStart("Checking Documents…")),
            ("Begin Import", packages.SelectedXap is null ? null : () => _ = PrepareAndStart("Preparing ilomilo…", useSelection: true)));
    }

    private void ShowImportError(Exception error)
    {
        LogStartupError(error, logPath);
        var message = error is FileNotFoundException or InvalidDataException ? error.Message :
            "ilomilo could not read or prepare these files. See game.log in the app’s Documents.";
        ShowImportOptions(message);
    }

    private void PickPackage(bool isXap)
    {
        var controller = StartupController;
        if (preparing || controller.PresentedViewController is not null)
            return;

        // Use the general data type so Files can open extensionless Xbox packages.
        var picker = new UIDocumentPickerViewController([UTTypes.Data], asCopy: false)
        {
            ModalPresentationStyle = UIModalPresentationStyle.FullScreen
        };
        picker.DidPickDocumentAtUrls += (_, args) =>
        {
            if (args.Urls.FirstOrDefault() is { } url)
                _ = SelectPackage(url, isXap);
        };
        controller.PresentViewController(picker, true, null);
    }

    private async Task SelectPackage(NSUrl url, bool isXap)
    {
        if (preparing)
            return;

        preparing = true;
        ShowStatus("Checking the selected file…");
        try
        {
            var donorName = await Task.Run(() => StageSelection(url, isXap));
            selectedDonorName = donorName ?? selectedDonorName;
            ShowImportOptions(StartupPackages.ManualSetup);
        }
        catch (Exception error)
        {
            ShowImportError(error);
        }
        finally
        {
            preparing = false;
        }
    }

    private string? StageSelection(NSUrl url, bool isXap)
    {
        var hasSecurityScope = url.StartAccessingSecurityScopedResource();
        try
        {
            using var coordinator = new NSFileCoordinator();
            string? donorName = null;
            ExceptionDispatchInfo? readError = null;
            coordinator.CoordinateRead(url, NSFileCoordinatorReadingOptions.WithoutChanges, out var coordinationError,
                readableUrl =>
                {
                    try
                    {
                        using var source = File.OpenRead(readableUrl.Path ??
                            throw new IOException("The selected file could not be opened."));
                        if (isXap)
                            packages.CopyXap(source);
                        else
                            donorName = packages.CopyDonor(source);
                    }
                    catch (Exception error)
                    {
                        readError = ExceptionDispatchInfo.Capture(error);
                    }
                });
            readError?.Throw();
            if (coordinationError is not null)
                throw new IOException("The selected file could not be opened.", new NSErrorException(coordinationError));
            return donorName;
        }
        finally
        {
            if (hasSecurityScope)
                url.StopAccessingSecurityScopedResource();
        }
    }

    private static bool IsRuntimeAssembly(string path) => Path.GetFileName(path) is
        "mscorlib.dll" or "netstandard.dll" or "System.dll" ||
        Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal) ||
        Path.GetFileName(path).StartsWith("Microsoft.", StringComparison.Ordinal);

    private void PromptForUpgrades(UIViewController controller, EnhancedTextures textures, Action continueStartup)
    {
        var alert = UIAlertController.Create("Import enhanced content?", textures.DescribePending(), UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create("Not Now", UIAlertActionStyle.Cancel,
            _ => AfterDismissal(controller, continueStartup)));
        alert.AddAction(UIAlertAction.Create("Import", UIAlertActionStyle.Default,
            action => AfterDismissal(controller, () => _ = ImportTextures(controller, textures, continueStartup))));
        controller.PresentViewController(alert, true, null);
    }

    private bool ImportUpgrades(EnhancedTextures textures)
    {
        if (!textures.ImportPending())
            return false;

        try
        {
            packages.ClearDonor();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogStartupError(error, logPath);
        }
        return true;
    }

    private async Task ImportTextures(UIViewController controller, EnhancedTextures textures, Action continueStartup)
    {
        ShowStatus("Importing enhanced content…");
        var imported = await Task.Run(() => ImportUpgrades(textures)).ConfigureAwait(false);
        BeginInvokeOnMainThread(() => WhenActive(() =>
        {
            if (imported)
            {
                continueStartup();
                return;
            }

            var alert = UIAlertController.Create("Couldn’t finish the enhanced import",
                "ilomilo can start with the content already installed.", UIAlertControllerStyle.Alert);
            alert.AddAction(UIAlertAction.Create("Continue", UIAlertActionStyle.Default,
                _ => AfterDismissal(controller, continueStartup)));
            controller.PresentViewController(alert, true, null);
        }));
    }

    private void AfterDismissal(UIViewController controller, Action action)
    {
        if (controller.PresentedViewController is null)
            WhenActive(action);
        else
            controller.DismissViewController(true, () => WhenActive(action));
    }

    private void WhenActive(Action action)
    {
        if (active)
            action();
        else
            startWhenActive = action;
    }

    private void PromptToDeleteXap(UIViewController controller, ImportedXap xap, Action start)
    {
        var alert = UIAlertController.Create("Delete the imported XAP?",
            $"You can delete {Path.GetFileName(xap.Path)} from the app’s Documents folder.",
            UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create("Keep XAP", UIAlertActionStyle.Cancel,
            _ => AfterDismissal(controller, start)));
        alert.AddAction(UIAlertAction.Create("Delete XAP", UIAlertActionStyle.Destructive, _ =>
        {
            try
            {
                xap.Delete();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                LogStartupError(error, logPath);
                AfterDismissal(controller, () =>
                {
                    var failure = UIAlertController.Create("Couldn’t delete the XAP",
                        "You can remove it later in Files.", UIAlertControllerStyle.Alert);
                    failure.AddAction(UIAlertAction.Create("Continue", UIAlertActionStyle.Default,
                        _ => AfterDismissal(controller, start)));
                    controller.PresentViewController(failure, true, null);
                });
                return;
            }
            AfterDismissal(controller, start);
        }));
        controller.PresentViewController(alert, true, null);
    }

    private async Task StartInLandscape(StagedGame prepared, EnhancedTextures textures)
    {
        gameplayOrientation = true;
        var controller = StartupController;
        var statusWindow = sceneDelegate!.Window!;
        controller.Show(null);

        var bounds = ReadLandscapeBounds(statusWindow);
        if (bounds is null)
        {
            if (OperatingSystem.IsIOSVersionAtLeast(16) && statusWindow.WindowScene is { } scene)
            {
                controller.SetNeedsUpdateOfSupportedInterfaceOrientations();
                using var preferences = new UIWindowSceneGeometryPreferencesIOS(UIInterfaceOrientationMask.Landscape);
                scene.RequestGeometryUpdate(preferences, error => LogStartupError(new NSErrorException(error), logPath));
            }
            else if (controller.PresentedViewController is null)
            {
                var transition = new LandscapeLaunch { ModalPresentationStyle = UIModalPresentationStyle.FullScreen };
                controller.PresentViewController(transition, false, null);
            }

            // The orientation and its bounds can arrive on separate passes through UIKit.
            var deadline = Environment.TickCount64 + 4000;
            while (bounds is null && active && Environment.TickCount64 < deadline)
            {
                await Task.Delay(16);
                bounds = ReadLandscapeBounds(statusWindow);
            }
        }

        if (!active)
        {
            WhenActive(() => _ = StartInLandscape(prepared, textures));
            return;
        }
        if (bounds is { } landscape)
        {
            StartGame(prepared, textures, statusWindow, landscape);
            return;
        }

        gameplayOrientation = false;
        AfterDismissal(controller, () => ShowStatus("Switch to landscape and try again.",
            ("Retry", () => _ = StartInLandscape(prepared, textures))));
    }

    private static CGRect? ReadLandscapeBounds(UIWindow window)
    {
        var bounds = window.Bounds;
        if (window.WindowScene is { } scene)
        {
            UIInterfaceOrientation orientation;
            if (OperatingSystem.IsIOSVersionAtLeast(26))
            {
                var geometry = scene.EffectiveGeometry;
                orientation = geometry.InterfaceOrientation;
                bounds = geometry.CoordinateSpace.Bounds;
            }
            else
            {
                orientation = scene.InterfaceOrientation;
                bounds = scene.CoordinateSpace.Bounds;
            }
            if (orientation is not (UIInterfaceOrientation.LandscapeLeft or UIInterfaceOrientation.LandscapeRight))
                return null;
        }
        return bounds.Width > bounds.Height && bounds.Height > 0 ? bounds : null;
    }

    private void StartGame(StagedGame prepared, EnhancedTextures textures, UIWindow statusWindow, CGRect landscapeBounds)
    {
        try
        {
            var probe = File.Exists(Path.Combine(documents, "ProbePresentation"))
                ? Path.Combine(documents, "presentation")
                : null;
            accelerometer = new CMMotionManager { AccelerometerUpdateInterval = 1.0 / 50 };
            var preferences = NSUserDefaults.StandardUserDefaults;
            const string frameRateKey = "fpsLimit";
            var frameRate = new MobileFrameRate(
                (int)preferences.IntForKey(frameRateKey), limit => preferences.SetInt(limit, frameRateKey));
            session = new(prepared.Payload, logPath, Path.Combine(documents, "Saves"), probeOutput: probe,
                legacySavePath: Path.Combine(support, "Saves"),
                traceTouches: File.Exists(Path.Combine(documents, "ProbeTouch")),
                readAccelerometer: accelerometer.AccelerometerAvailable ? ReadAccelerometer : null,
                readDisplayAreas: ReadDisplayAreas, enhancedContent: textures.BuildContentOverrides(), frameRate: frameRate);
            session.Record($"Build {NSBundle.MainBundle.InfoDictionary?["CFBundleVersion"]}, source: {prepared.Source}.");
            foreach (var diagnostic in textures.Diagnostics)
                session.Record(diagnostic);
            var graphics = session.Game.Services.GetService<IGraphicsDeviceManager>() as GraphicsDeviceManager
                ?? throw new InvalidOperationException("The original game did not create a graphics device manager.");
            graphics.SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
            var gameWindow = session.Game.Services.GetService<UIWindow>()
                ?? throw new InvalidOperationException("MonoGame did not create an iOS window.");
            var gameController = session.Game.Services.GetService<UIViewController>()
                ?? throw new InvalidOperationException("MonoGame did not create an iOS view controller.");
            var gameView = gameController.View
                ?? throw new InvalidOperationException("MonoGame did not create an iOS view.");
            if (statusWindow.WindowScene is { } scene && gameWindow.WindowScene != scene)
                gameWindow.WindowScene = scene;
            gameWindow.Frame = landscapeBounds;
            // Establish the landscape root before MonoGame makes its window key.
            gameWindow.RootViewController = gameController;
            gameView.Frame = gameWindow.Bounds;
            var displayRate = new IosFrameRate(session.Game, gameWindow, frameRate);
            session.AllowMobileDraw = displayRate.Apply;
            music = new IosMusic(session);
            sceneDelegate!.Window = gameWindow;
            session.Run();
            // Lay out the OpenGL view again now that MonoGame has initialized its graphics device.
            gameWindow.Frame = landscapeBounds;
            gameView.Frame = gameWindow.Bounds;
            gameView.SetNeedsLayout();
            gameWindow.LayoutIfNeeded();
            gameView.LayoutIfNeeded();
            session.Record($"iOS window {gameWindow.Bounds.Width}x{gameWindow.Bounds.Height}, " +
                $"view {gameView.Bounds.Width}x{gameView.Bounds.Height} points.");
            ResumeInputAndAudio();
            statusWindow.Hidden = true;
            startupStatus = null;
        }
        catch (Exception error)
        {
            gameplayOrientation = false;
            music?.Dispose();
            music = null;
            DisposeAccelerometer();
            session?.Dispose();
            session = null;
            LogStartupError(error, logPath);
            sceneDelegate!.Window = statusWindow;
            statusWindow.MakeKeyAndVisible();
            AfterDismissal(StartupController, () =>
                ShowStatus("The original game could not start. See game.log in the app’s Documents."));
        }
    }

    private static void LogStartupError(Exception error, string logPath)
    {
        try
        {
            File.AppendAllText(logPath, error + Environment.NewLine);
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error);
            Console.Error.WriteLine(logError);
        }
    }

    internal void SceneActivated()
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
        session?.ResetElapsedTime();
        music?.SetActive(true);
        if (accelerometer is { AccelerometerAvailable: true, AccelerometerActive: false })
            accelerometer.StartAccelerometerUpdates();
    }

    internal void SceneDeactivating()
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

    internal void SceneEnteredBackground()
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

    private static GameDisplayAreas ReadDisplayAreas(Game game, Viewport viewport)
    {
        var window = game.Services.GetService<UIWindow>();
        if (window is null || window.Bounds.Width <= window.Bounds.Height || window.Bounds.Height <= 0)
        {
            var bounds = new Rectangle(0, 0, viewport.Width, viewport.Height);
            return new(bounds, bounds);
        }

        // The window supplies the screen insets in landscape coordinates. The GL view
        // may still carry its previous safe-area layout after it has been resized.
        var insets = window.SafeAreaInsets;
        var scaleX = viewport.Width / (double)window.Bounds.Width;
        var scaleY = viewport.Height / (double)window.Bounds.Height;
        var left = (int)Math.Ceiling(insets.Left * scaleX);
        var right = (int)Math.Ceiling(insets.Right * scaleX);
        var top = (int)Math.Ceiling(insets.Top * scaleY);
        var bottom = (int)Math.Ceiling(insets.Bottom * scaleY);
        var safe = new Rectangle(left, top, viewport.Width - left - right, viewport.Height - top - bottom);
        return new(safe, safe);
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

    private void ShowStatus(string message, params (string Title, Action? Run)[] actions) =>
        startupStatus?.Show(message, actions);

    private sealed class LandscapeLaunch : UIViewController
    {
        public override void LoadView() => View = new UIView { BackgroundColor = UIColor.SystemBackground };

        public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations() => UIInterfaceOrientationMask.Landscape;

        public override UIInterfaceOrientation PreferredInterfaceOrientationForPresentation() => UIInterfaceOrientation.LandscapeRight;
    }

    private sealed class StartupStatus : UIViewController
    {
        private readonly UILabel label = new()
        {
            Lines = 0,
            TextAlignment = UITextAlignment.Center,
            Font = UIFont.GetPreferredFontForTextStyle(UIFontTextStyle.Subheadline),
            AdjustsFontForContentSizeCategory = true
        };
        private readonly UIStackView buttons = new() { Spacing = 8, Distribution = UIStackViewDistribution.FillEqually };

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            var view = View!;
            view.BackgroundColor = UIColor.SystemBackground;
            var scroll = new UIScrollView
            {
                ContentInsetAdjustmentBehavior = UIScrollViewContentInsetAdjustmentBehavior.Never,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            var stack = new UIStackView
            {
                Axis = UILayoutConstraintAxis.Vertical,
                Spacing = 8,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            stack.AddArrangedSubview(label);
            stack.AddArrangedSubview(buttons);
            scroll.AddSubview(stack);
            view.AddSubview(scroll);
            var area = view.SafeAreaLayoutGuide;
            var content = scroll.ContentLayoutGuide;
            var frame = scroll.FrameLayoutGuide;
            var fillViewport = content.HeightAnchor.ConstraintEqualTo(frame.HeightAnchor);
            fillViewport.Priority = (float)UILayoutPriority.DefaultLow;
            NSLayoutConstraint.ActivateConstraints([
                scroll.TopAnchor.ConstraintEqualTo(area.TopAnchor),
                scroll.BottomAnchor.ConstraintEqualTo(area.BottomAnchor),
                scroll.LeadingAnchor.ConstraintEqualTo(area.LeadingAnchor),
                scroll.TrailingAnchor.ConstraintEqualTo(area.TrailingAnchor),
                content.WidthAnchor.ConstraintEqualTo(frame.WidthAnchor),
                content.HeightAnchor.ConstraintGreaterThanOrEqualTo(frame.HeightAnchor),
                fillViewport,
                stack.CenterYAnchor.ConstraintEqualTo(content.CenterYAnchor),
                stack.TopAnchor.ConstraintGreaterThanOrEqualTo(content.TopAnchor, 24),
                stack.LeadingAnchor.ConstraintEqualTo(content.LeadingAnchor, 24),
                stack.TrailingAnchor.ConstraintEqualTo(content.TrailingAnchor, -24)
            ]);
        }

        public override void ViewWillLayoutSubviews()
        {
            base.ViewWillLayoutSubviews();
            var width = View!.SafeAreaLayoutGuide.LayoutFrame.Width;
            var axis = width < 560 ? UILayoutConstraintAxis.Vertical : UILayoutConstraintAxis.Horizontal;
            if (buttons.Axis != axis)
                buttons.Axis = axis;
        }

        public void Show(string? message, params (string Title, Action? Run)[] actions)
        {
            label.Text = message;
            label.Hidden = string.IsNullOrEmpty(message);
            foreach (var button in buttons.ArrangedSubviews)
            {
                buttons.RemoveArrangedSubview(button);
                button.RemoveFromSuperview();
                button.Dispose();
            }
            foreach (var (title, run) in actions)
            {
                var button = UIButton.FromType(UIButtonType.System);
                var style = UIButtonConfiguration.GrayButtonConfiguration;
                style.Title = title;
                style.TitleLineBreakMode = UILineBreakMode.WordWrap;
                button.Configuration = style;
                button.Enabled = run is not null;
                button.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
                if (run is not null)
                    button.TouchUpInside += (_, _) => run();
                buttons.AddArrangedSubview(button);
            }
            buttons.Hidden = actions.Length == 0;
        }
    }
}
