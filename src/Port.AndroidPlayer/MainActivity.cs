using System.Reflection;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Hardware;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Port.Bridge;
using Port.Host;
using Port.Prepare;
using Configuration = Android.Content.Res.Configuration;

namespace Port.AndroidPlayer;

[Activity(MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.KeyboardHidden |
        ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize |
        ConfigChanges.Density | ConfigChanges.UiMode,
    ScreenOrientation = ScreenOrientation.User)]
public sealed class MainActivity : AndroidGameActivity
{
    private const int PickXap = 101;
    private const int PickDonor = 102;
    private OriginalGameSession? session;
    private AndroidMusic? music;
    private AndroidAccelerometer? accelerometer;
    private bool resumed;
    private bool focused;
    private bool active;
    private bool loopStarted;
    private Action? startWhenActive;
    private TaskCompletionSource? landscapeReady;
    private bool preparing;
    private int pickerRequest;
    private string importMessage = StartupPackages.MissingXap;
    private string? selectedDonorName;
    private AndroidImport importer = null!;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        // The shared bridge dispatches phone events on the thread that created the game.
        RenderOnUIThread = true;
        AutoPauseAndResumeMediaPlayer = false;
        Resumed += ActivityResumed;
        Paused += ActivityPaused;
        var files = FilesDir!.AbsolutePath;
        var documents = GetExternalFilesDir(Android.OS.Environment.DirectoryDocuments)?.AbsolutePath ??
            Path.Combine(files, "Documents");
        importer = new AndroidImport(Assets!, files, documents);
        pickerRequest = state?.GetInt(nameof(pickerRequest)) ?? 0;
        if (pickerRequest == 0)
        {
            SetContentView(new View(this));
            _ = PrepareGame();
        }
        else
            ShowStatus("Waiting for the selected file…");
    }

    private async Task SelectPackage(Android.Net.Uri selection, bool isXap)
    {
        if (preparing)
            return;
        preparing = true;
        ShowStatus("Checking the selected file…");
        try
        {
            var donorName = await Task.Run(() => importer.StageSelection(
                () => ContentResolver!.OpenInputStream(selection) ??
                    throw new IOException("The selected file could not be opened."), isXap));
            selectedDonorName = donorName ?? selectedDonorName;
            if (!IsFinishing && !IsDestroyed)
                ShowImportOptions(StartupPackages.ManualSetup);
        }
        catch (Exception error)
        {
            if (!IsFinishing && !IsDestroyed)
                ReportImportError(error);
        }
        finally
        {
            preparing = false;
        }
    }

    private async Task PrepareGame(string? message = null, bool useSelection = false)
    {
        if (session is not null || preparing || pickerRequest != 0)
            return;
        preparing = true;
        if (message is not null)
            ShowStatus(message);
        try
        {
            var (game, upgrades) = await Task.Run(() => importer.Prepare(useSelection,
                status => RunOnUiThread(() =>
                {
                    if (!IsFinishing && !IsDestroyed)
                        ShowStatus(status);
                })));
            if (IsFinishing || IsDestroyed)
                return;

            void Continue() => FinishImport(game, upgrades);
            if (upgrades.PendingCount > 0)
                PromptForUpgrades(upgrades, Continue);
            else
                Continue();
        }
        catch (Exception error)
        {
            if (IsFinishing || IsDestroyed)
                return;
            ReportImportError(error);
        }
        finally
        {
            preparing = false;
        }
    }

    private void ReportImportError(Exception error)
    {
        LogStartupError(error, Path.Combine(FilesDir!.AbsolutePath, "game.log"));
        ShowImportOptions(error is FileNotFoundException or InvalidDataException ? error.Message :
            "ilomilo could not read or prepare these files. See game.log in the app’s storage.");
    }

    private void ShowImportOptions(string message)
    {
        importMessage = message;
        var packages = importer.Packages;
        ShowStatus(packages.DescribeSelections(message, selectedDonorName),
            ("Choose XAP", () => PickPackage(PickXap)),
            ("Choose Textures", () => PickPackage(PickDonor)),
            ("Rescan Documents", () => _ = PrepareGame("Checking Documents…")),
            ("Begin Import", packages.SelectedXap is null ? null : () => _ = PrepareGame("Preparing ilomilo…", useSelection: true)));
    }

    private void PickPackage(int request)
    {
        if (preparing || pickerRequest != 0)
            return;
        using var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        // Xbox packages can be extensionless. Both actions validate the selected file by its contents.
        intent.SetType("*/*");
        pickerRequest = request;
        try
        {
#pragma warning disable CA1422, CS0618 // Receive document results through the existing AndroidGameActivity.
            StartActivityForResult(intent, request);
#pragma warning restore CA1422, CS0618
        }
        catch (ActivityNotFoundException)
        {
            pickerRequest = 0;
            ShowImportOptions("A system file picker is unavailable. Add the packages to the app’s Documents folder, " +
                "then choose Rescan Documents.");
        }
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        outState.PutInt(nameof(pickerRequest), pickerRequest);
        base.OnSaveInstanceState(outState);
    }

#pragma warning disable CA1422, CS0618
    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode is not (PickXap or PickDonor))
            return;
        pickerRequest = 0;
        if (resultCode == Result.Ok && data?.Data is { } uri)
            _ = SelectPackage(uri, requestCode == PickXap);
        else
            ShowImportOptions(importMessage);
    }
#pragma warning restore CA1422, CS0618

    private void PromptForUpgrades(EnhancedTextures upgrades, Action continueStartup)
    {
        using var prompt = new AlertDialog.Builder(this);
        prompt.SetTitle("Import enhanced content?");
        prompt.SetMessage(upgrades.DescribePending());
        prompt.SetNegativeButton("Not Now", (_, _) => continueStartup());
        prompt.SetPositiveButton("Import", (_, _) => _ = ImportUpgrades(upgrades, continueStartup));
        prompt.SetCancelable(false);
        prompt.Show();
    }

    private async Task ImportUpgrades(EnhancedTextures upgrades, Action continueStartup)
    {
        ShowStatus("Importing enhanced content…");
        var imported = await Task.Run(() => importer.ImportUpgrades(upgrades));
        if (IsFinishing || IsDestroyed)
            return;
        if (imported)
            continueStartup();
        else
            ShowImportFailure("Couldn’t finish the enhanced import",
                "ilomilo can start with the content already installed.", continueStartup);
    }

    private void FinishImport(StagedGame game, EnhancedTextures upgrades)
    {
        if (game.Xap is not { } xap)
        {
            _ = StartInLandscape(game, upgrades);
            return;
        }
        using var prompt = new AlertDialog.Builder(this);
        prompt.SetTitle("Delete the imported XAP?");
        prompt.SetMessage($"You can delete {Path.GetFileName(xap.Path)} from the app’s Documents folder.");
        prompt.SetNegativeButton("Keep XAP", (_, _) => _ = StartInLandscape(game, upgrades));
        prompt.SetPositiveButton("Delete XAP", (_, _) =>
        {
            try
            {
                xap.Delete();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                LogStartupError(error, Path.Combine(FilesDir!.AbsolutePath, "game.log"));
                ShowImportFailure("Couldn’t delete the XAP", "You can remove it later from the Documents folder.",
                    () => _ = StartInLandscape(game, upgrades));
                return;
            }
            _ = StartInLandscape(game, upgrades);
        });
        prompt.SetCancelable(false);
        prompt.Show();
    }

    private void ShowImportFailure(string title, string message, Action continueStartup)
    {
        using var prompt = new AlertDialog.Builder(this);
        prompt.SetTitle(title);
        prompt.SetMessage(message);
        prompt.SetPositiveButton("Continue", (_, _) => continueStartup());
        prompt.SetCancelable(false);
        prompt.Show();
    }

    private async Task StartInLandscape(StagedGame prepared, EnhancedTextures upgrades)
    {
        if (!resumed || !focused)
        {
            startWhenActive = () => _ = StartInLandscape(prepared, upgrades);
            return;
        }

        if (Resources?.Configuration?.Orientation == Android.Content.Res.Orientation.Portrait && !IsInMultiWindowMode)
            landscapeReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RequestedOrientation = ScreenOrientation.SensorLandscape;
        if (landscapeReady is { } rotation)
        {
            // Some Android windowing modes ignore orientation requests.
            await Task.WhenAny(rotation.Task, Task.Delay(TimeSpan.FromSeconds(1)));
            landscapeReady = null;
        }

        if (!IsFinishing && !IsDestroyed)
            StartGame(prepared, upgrades);
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        if (newConfig.Orientation == Android.Content.Res.Orientation.Landscape)
            landscapeReady?.TrySetResult();
    }

    private void StartGame(StagedGame prepared, EnhancedTextures upgrades)
    {
        if (!resumed || !focused)
        {
            startWhenActive = () => StartGame(prepared, upgrades);
            return;
        }

        var files = FilesDir!.AbsolutePath;
        var log = Path.Combine(files, "game.log");
        try
        {
            var features = PackageManager!;
            var emulatedTouch = features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureFaketouch) &&
                !features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureTouchscreen);
            if (features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureSensorAccelerometer) &&
                GetSystemService(SensorService) is SensorManager sensors &&
                sensors.GetDefaultSensor(SensorType.Accelerometer) is { } sensor)
                accelerometer = new(sensors, sensor);
            session = new(prepared.Payload, log, Path.Combine(files, "Saves"),
                probeOutput: File.Exists(Path.Combine(files, "ProbePresentation")) ? Path.Combine(files, "presentation") : null,
                traceTouches: File.Exists(Path.Combine(files, "ProbeTouch")),
                readAccelerometer: accelerometer is { } motion ? motion.Read : null, readSafeArea: ReadSafeArea,
                enhancedContent: upgrades.BuildContentOverrides(), enableEmulatedTouch: emulatedTouch,
                enhancedSongPaths: upgrades.ImportedSongs.Select(song => song.Path));
            session.Record($"Android source: {prepared.Source}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}.");
            foreach (var diagnostic in upgrades.Diagnostics)
                session.Record(diagnostic);
            var graphics = session.Game.Services.GetService<IGraphicsDeviceManager>() as GraphicsDeviceManager
                ?? throw new InvalidOperationException("The prepared game did not create a graphics device manager.");
            graphics.SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
            var view = session.Game.Services.GetService<View>() as MonoGameAndroidGameView
                ?? throw new InvalidOperationException("MonoGame did not create an Android view.");
            SetContentView(view);
            // MonoGame's platform was created after the activity's Resume event.
            var platform = typeof(Game).GetField("Platform", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(session.Game) ?? throw new InvalidOperationException("MonoGame did not create an Android platform.");
            var isActive = platform.GetType().GetProperty(nameof(Game.IsActive))
                ?? throw new MissingMemberException(platform.GetType().FullName, nameof(Game.IsActive));
            isActive.SetValue(platform, true);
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
        RequestedOrientation = ScreenOrientation.User;
        LogStartupError(error, log);
        ShowStatus("ilomilo could not start. See game.log in the app’s storage.", ("Retry", () => _ = PrepareGame()));
    }

    private static void LogStartupError(Exception error, string log)
    {
        Android.Util.Log.Error("PortAndroidPlayer", error.ToString());
        try
        {
            File.AppendAllText(log, error + System.Environment.NewLine);
        }
        catch (Exception logError) when (logError is IOException or UnauthorizedAccessException)
        {
            Android.Util.Log.Error("PortAndroidPlayer", logError.ToString());
        }
    }

    private void ShowStatus(string message, params (string Title, Action? Run)[] actions)
    {
        var status = new LinearLayout(this) { Orientation = Orientation.Vertical };
        status.SetGravity(GravityFlags.Center);
        var padding = (int)Math.Round(24 * (Resources?.DisplayMetrics?.Density ?? 1));
        status.SetPadding(padding, padding, padding, padding);
        status.AddView(new TextView(this) { Text = message, Gravity = GravityFlags.Center });
        var buttons = new ImportButtons(this);
        foreach (var (title, run) in actions)
        {
            var button = new Button(this) { Text = title, Enabled = run is not null };
            if (run is not null)
                button.Click += (_, _) => run();
            buttons.AddView(button, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        }
        status.AddView(buttons, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.AddView(status);
        SetContentView(scroll);
    }

    private sealed class ImportButtons(Context context) : LinearLayout(context)
    {
        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            var density = Resources?.DisplayMetrics?.Density ?? 1;
            var narrow = View.MeasureSpec.GetSize(widthMeasureSpec) < 512 * density;
            var axis = narrow ? Orientation.Vertical : Orientation.Horizontal;
            if (Orientation != axis)
            {
                Orientation = axis;
                for (var index = 0; index < ChildCount; index++)
                {
                    var layout = (LinearLayout.LayoutParams)GetChildAt(index)!.LayoutParameters!;
                    layout.Width = narrow ? ViewGroup.LayoutParams.MatchParent : 0;
                    layout.Weight = narrow ? 0 : 1;
                }
            }
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        }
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
        if (shouldActivate && startWhenActive is { } start)
        {
            startWhenActive = null;
            start();
            return;
        }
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
        startWhenActive = null;
        landscapeReady?.TrySetCanceled();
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
