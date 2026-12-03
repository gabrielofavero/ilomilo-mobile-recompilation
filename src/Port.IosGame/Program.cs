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
    private string documents = null!;
    private string support = null!;
    private string bundle = null!;
    private string configuration = null!;
    private string logPath = null!;
    private StartupPackages packages = null!;
    private string? selectedDonorName;

    public override UIWindow? Window { get; set; }

    public static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));

    public override void FinishedLaunching(UIApplication application)
    {
        var files = NSFileManager.DefaultManager;
        documents = files.GetUrls(NSSearchPathDirectory.DocumentDirectory, NSSearchPathDomain.User)[0].Path!;
        support = files.GetUrls(NSSearchPathDirectory.ApplicationSupportDirectory, NSSearchPathDomain.User)[0].Path!;
        bundle = NSBundle.MainBundle.BundlePath;
        configuration = Path.Combine(bundle, "Preparation");
        logPath = Path.Combine(documents, "game.log");
        packages = new StartupPackages(support, configuration);
        BeginPreparation();
    }

    private void BeginPreparation(bool useSelection = false)
    {
        ShowStatus(useSelection ? "Preparing ilomilo…" : "Checking Documents…");
        _ = PrepareAndStart(useSelection);
    }

    private async Task PrepareAndStart(bool useSelection)
    {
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
                var donor = packages.SelectedDonor;
                BeginInvokeOnMainThread(() => ShowStatus("Checking for enhanced content…"));
                var upgrades = EnhancedTextures.Inspect(documents, support, game.Payload, IosImportAudio.ConvertDonorMusic,
                    IosImportAudio.ConvertDonorEffect, donor);
                if (game.FirstImport || useSelection)
                {
                    if (upgrades.PendingCount > 0)
                        BeginInvokeOnMainThread(() => ShowStatus("Importing enhanced content…"));
                    ImportUpgrades(upgrades);
                }
                return (game, upgrades);
            }).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            BeginInvokeOnMainThread(() => ShowImportError(error));
            return;
        }

        BeginInvokeOnMainThread(() => WhenActive(() =>
        {
            startupStatus?.Show(null);

            void Continue()
            {
                void Start() => WhenActive(() => StartGame(prepared, textures));
                if (prepared.Xap is { } xap)
                    PromptToDeleteXap(GetStartupStatus(), xap, Start);
                else
                    Start();
            }

            if (textures.PendingCount > 0)
                PromptToImportTextures(GetStartupStatus(), textures, Continue);
            else
                Continue();
        }));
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
            ("Rescan Documents", () => BeginPreparation()),
            ("Begin Import", packages.SelectedXap is null ? null : () => BeginPreparation(useSelection: true)));
    }

    private void ShowImportError(Exception error)
    {
        LogStartupError(error, logPath);
        var message = error is FileNotFoundException or InvalidDataException ? error.Message :
            "ilomilo could not read or prepare the selected assets. See game.log in the app’s Documents.";
        ShowImportOptions(message);
    }

    private void PickPackage(bool isXap)
    {
        var controller = GetStartupStatus();
        if (controller.PresentedViewController is not null)
            return;

        // Extensionless Xbox packages may have no registered type in Files.
        var picker = new UIDocumentPickerViewController([UTType.Data], asCopy: true);
        picker.DidPickDocumentAtUrls += (_, args) =>
        {
            if (args.Urls.FirstOrDefault()?.Path is { } path)
                _ = SelectPackage(path, isXap);
        };
        controller.PresentViewController(picker, true, null);
    }

    private async Task SelectPackage(string path, bool isXap)
    {
        ShowStatus("Checking the selected file…");
        try
        {
            var donorName = await Task.Run(() =>
            {
                using var source = File.OpenRead(path);
                if (!isXap)
                    return packages.CopyDonor(source);
                packages.CopyXap(source);
                return null;
            }).ConfigureAwait(false);
            BeginInvokeOnMainThread(() =>
            {
                selectedDonorName = donorName ?? selectedDonorName;
                ShowImportOptions(StartupPackages.ManualSetup);
            });
        }
        catch (Exception error)
        {
            BeginInvokeOnMainThread(() => ShowImportError(error));
        }
    }

    private static bool IsRuntimeAssembly(string path) => Path.GetFileName(path) is
        "mscorlib.dll" or "netstandard.dll" or "System.dll" ||
        Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal) ||
        Path.GetFileName(path).StartsWith("Microsoft.", StringComparison.Ordinal);

    private void PromptToImportTextures(UIViewController controller, EnhancedTextures textures, Action continueStartup)
    {
        var title = textures.PendingSongCount + textures.PendingEffectCount > 0 ? "Import enhanced content?" : "Import enhanced textures?";
        var alert = UIAlertController.Create(title, textures.DescribePending(), UIAlertControllerStyle.Alert);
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
            startupStatus?.Show(null);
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
            $"ilomilo is ready to play. You can delete {Path.GetFileName(xap.Path)} from this app’s Documents.",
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

    private void StartGame(StagedGame prepared, EnhancedTextures textures)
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
                readSafeArea: ReadSafeArea, enhancedContent: textures.BuildContentOverrides());
            session.Record($"Build {NSBundle.MainBundle.InfoDictionary?["CFBundleVersion"]}, source: {prepared.Source}.");
            foreach (var diagnostic in textures.Diagnostics)
                session.Record(diagnostic);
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
            LogStartupError(error, logPath);
            ShowStatus("The original game could not start. See game.log in the app’s Documents.");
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

    private void ShowStatus(string message, params (string Title, Action? Run)[] actions) =>
        GetStartupStatus().Show(message, actions);

    private StartupStatus GetStartupStatus()
    {
        if (startupStatus is null)
        {
            startupStatus = new StartupStatus();
#pragma warning disable CA1422
            Window = new UIWindow { RootViewController = startupStatus };
#pragma warning restore CA1422
            Window.MakeKeyAndVisible();
        }
        return startupStatus;
    }

    private sealed class StartupStatus : UIViewController
    {
        private readonly UILabel label = new() { Lines = 0, TextAlignment = UITextAlignment.Center };
        private readonly UIStackView chooseButtons = new() { Spacing = 16, Distribution = UIStackViewDistribution.FillEqually };
        private readonly UIStackView importButtons = new() { Spacing = 16, Distribution = UIStackViewDistribution.FillEqually };

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            var view = View!;
            view.BackgroundColor = UIColor.SystemBackground;
            var stack = new UIStackView
            {
                Axis = UILayoutConstraintAxis.Vertical,
                Spacing = 16,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            stack.AddArrangedSubview(label);
            stack.AddArrangedSubview(chooseButtons);
            stack.AddArrangedSubview(importButtons);
            view.AddSubview(stack);
            var area = view.SafeAreaLayoutGuide;
            NSLayoutConstraint.ActivateConstraints([
                stack.CenterYAnchor.ConstraintEqualTo(area.CenterYAnchor),
                stack.LeadingAnchor.ConstraintEqualTo(area.LeadingAnchor, 24),
                stack.TrailingAnchor.ConstraintEqualTo(area.TrailingAnchor, -24)
            ]);
        }

        public void Show(string? message, params (string Title, Action? Run)[] actions)
        {
            label.Text = message;
            ShowButtons(chooseButtons, actions.Take(2));
            ShowButtons(importButtons, actions.Skip(2));
        }

        private static void ShowButtons(UIStackView row, IEnumerable<(string Title, Action? Run)> actions)
        {
            foreach (var button in row.ArrangedSubviews)
            {
                row.RemoveArrangedSubview(button);
                button.RemoveFromSuperview();
                button.Dispose();
            }
            foreach (var (title, run) in actions)
            {
                var button = UIButton.FromType(UIButtonType.System);
                button.SetTitle(title, UIControlState.Normal);
                button.Enabled = run is not null;
                button.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
                if (run is not null)
                    button.TouchUpInside += (_, _) => run();
                row.AddArrangedSubview(button);
            }
            row.Hidden = row.ArrangedSubviews.Length == 0;
        }
    }
}
