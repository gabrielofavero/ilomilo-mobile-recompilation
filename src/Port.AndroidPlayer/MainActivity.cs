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

// Keep the existing Android component name declared in AndroidManifest.xml.
[Activity(Name = "crc643acfa217f08e6133.MainActivity")]
public class MainActivity : AndroidGameActivity
{
#if ILOMILO_QUEST
    private Quest.QuestPresentation? questPresentation;
    private bool ImmersiveQuest => this is Quest.QuestActivity;
    private bool questEngineStarted;
#endif
    private const int PickXap = 101;
    private const int PickDonor = 102;
    private OriginalGameSession? session;
    private AndroidMusic? music;
    private AndroidAccelerometer? accelerometer;
    private bool resumed;
    private bool focused;
    private bool active;
    private bool loopStarted;
    private Action? startWhenLandscape;
    private Action<bool>? setGamePlatformActive;
    private FrameLayout? gameContainer;
    private TextView? landscapeNotice;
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
        importer = new AndroidImport(Assets!, files, documents
#if ILOMILO_QUEST
            // The immersive activity cannot show an Android upgrade dialog before OpenXR starts.
            , importPendingUpgrades: ImmersiveQuest
#endif
            );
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
            if (upgrades.PendingCount > 0
#if ILOMILO_QUEST
                && !ImmersiveQuest
#endif
                )
                PromptForUpgrades(upgrades, Continue);
            else
                Continue();
        }
        catch (Exception error)
        {
            Android.Util.Log.Error("PortAndroidPlayer", $"Preparing the game failed: {error}");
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
#if ILOMILO_QUEST
        if (ImmersiveQuest)
        {
            using var setup = new Intent(this, typeof(MainActivity));
            setup.SetAction(Intent.ActionMain);
            setup.AddCategory("com.oculus.intent.category.2D");
            StartActivity(setup);
            Finish();
            return;
        }
#endif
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
#if ILOMILO_QUEST
        if (ImmersiveQuest)
        {
            StartInLandscape(game, upgrades);
            return;
        }
#endif
        if (game.Xap is not { } xap)
        {
            StartInLandscape(game, upgrades);
            return;
        }
        using var prompt = new AlertDialog.Builder(this);
        prompt.SetTitle("Delete the imported XAP?");
        prompt.SetMessage($"You can delete {Path.GetFileName(xap.Path)} from the app’s Documents folder.");
        prompt.SetNegativeButton("Keep XAP", (_, _) => StartInLandscape(game, upgrades));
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
                    () => StartInLandscape(game, upgrades));
                return;
            }
            StartInLandscape(game, upgrades);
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

    private void StartInLandscape(StagedGame prepared, EnhancedTextures upgrades)
    {
#if ILOMILO_QUEST
        if (!ImmersiveQuest)
        {
            using var launch = new Intent(this, typeof(Quest.QuestActivity));
            launch.SetAction(Intent.ActionMain);
            launch.AddCategory("com.oculus.intent.category.VR");
            launch.AddCategory("org.khronos.openxr.intent.category.IMMERSIVE_HMD");
            StartActivity(launch);
            Finish();
            return;
        }
#endif
        startWhenLandscape = () => StartGame(prepared, upgrades);
        var container = new FrameLayout(this);
        var notice = new TextView(this)
        {
            Gravity = GravityFlags.Center,
            Text = "Rotate your device or widen the window to play ilomilo.",
            Clickable = true
        };
        notice.SetBackgroundColor(Android.Graphics.Color.Black);
        notice.SetTextColor(Android.Graphics.Color.White);
        container.AddView(notice, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        landscapeNotice = notice;
        gameContainer = container;
        container.LayoutChange += GameLayoutChanged;
        SetContentView(container);
        RequestedOrientation = ScreenOrientation.SensorLandscape;
        UpdateActivation();
    }

    private void GameLayoutChanged(object? sender, View.LayoutChangeEventArgs args)
    {
        // Add the MonoGame surface after the container's layout pass has finished.
        gameContainer?.Post(UpdateActivation);
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        UpdateActivation();
    }

    private void StartGame(StagedGame prepared, EnhancedTextures upgrades)
    {
        var files = FilesDir!.AbsolutePath;
        var log = Path.Combine(files, "game.log");
        try
        {
            var documents = GetExternalFilesDir(Android.OS.Environment.DirectoryDocuments)?.AbsolutePath
                ?? throw new IOException("The ilomilo Documents folder is unavailable.");
            var features = PackageManager!;
            var emulatedTouch = features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureFaketouch) &&
                !features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureTouchscreen);
#if ILOMILO_QUEST
            emulatedTouch = true; // The immersive host supplies touch events from OpenXR trigger actions.
#endif
            if (features.HasSystemFeature(Android.Content.PM.PackageManager.FeatureSensorAccelerometer) &&
                GetSystemService(SensorService) is SensorManager sensors &&
                sensors.GetDefaultSensor(SensorType.Accelerometer) is { } sensor)
                accelerometer = new(sensors, sensor);
#if ILOMILO_QUEST
            questEngineStarted = true;
#endif
            var preferences = GetSharedPreferences("game-display", Android.Content.FileCreationMode.Private)!;
            const string frameRateKey = "fpsLimit";
            var frameRate = new MobileFrameRate(
                preferences.GetInt(frameRateKey, MobileFrameRate.DefaultLimit),
                limit => preferences.Edit()!.PutInt(frameRateKey, limit)!.Apply());
            session = new(prepared.Payload, log, Path.Combine(documents, "Saves"),
                legacySavePath: Path.Combine(files, "Saves"),
                probeOutput: File.Exists(Path.Combine(files, "ProbePresentation")) ? Path.Combine(files, "presentation") : null,
                traceTouches: File.Exists(Path.Combine(files, "ProbeTouch")),
                readAccelerometer: accelerometer is { } motion ? motion.Read : null, readDisplayAreas: ReadDisplayAreas,
                enhancedContent: upgrades.BuildContentOverrides(), enableEmulatedTouch: emulatedTouch,
                enhancedSongPaths: upgrades.ImportedSongs.Select(song => song.Path), frameRate: frameRate);
            Android.Util.Log.Info("PortAndroidPlayer", "Created the game session.");
            session.Record($"Android source: {prepared.Source}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}.");
            foreach (var diagnostic in upgrades.Diagnostics)
                session.Record(diagnostic);
            var graphics = session.Game.Services.GetService<IGraphicsDeviceManager>() as GraphicsDeviceManager
                ?? throw new InvalidOperationException("The prepared game did not create a graphics device manager.");
            graphics.SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight;
            var container = gameContainer!;
            graphics.PreferredBackBufferWidth = container.Width;
            graphics.PreferredBackBufferHeight = container.Height;
            var view = session.Game.Services.GetService<View>() as MonoGameAndroidGameView
                ?? throw new InvalidOperationException("MonoGame did not create an Android view.");
            var appliedSize = Point.Zero;
            view.RenderFrame += (_, _) =>
            {
                if (!active || graphics.GraphicsDevice is null)
                    return;
                // Apply the surface size once EGL is current. Android can resize the view during startup.
                var size = new Point(view.Width, view.Height);
                if (size.Y <= 0 || size.X <= size.Y || size == appliedSize)
                    return;
                appliedSize = size;
                graphics.PreferredBackBufferWidth = size.X;
                graphics.PreferredBackBufferHeight = size.Y;
                graphics.ApplyChanges();
            };
#if ILOMILO_QUEST
            questPresentation = new Quest.QuestPresentation(this, session);
#else
            var pacer = new MobileFramePacer();
            session.AllowMobileDraw = () => pacer.Wait(frameRate.Limit);
            void ApplyDisplayRate() => RequestPhoneRefreshRate(view, frameRate.Limit);
            frameRate.Changed += _ => view.Post(ApplyDisplayRate);
            view.Holder?.AddCallback(new PhoneFrameRateSurface(ApplyDisplayRate));
#endif
            SetGameFullscreen(true);
            container.AddView(view, 0, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
#if !ILOMILO_QUEST
            // Android sends controller buttons and joystick motion to the focused view.
            view.RequestFocus();
#endif
            // MonoGame's platform was created after the activity's Resume event.
            var platform = typeof(Game).GetField("Platform", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(session.Game) ?? throw new InvalidOperationException("MonoGame did not create an Android platform.");
            var isActive = platform.GetType().GetProperty(nameof(Game.IsActive))
                ?? throw new MissingMemberException(platform.GetType().FullName, nameof(Game.IsActive));
            setGamePlatformActive = value => isActive.SetValue(platform, value);
            setGamePlatformActive(true);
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

#if !ILOMILO_QUEST
    private void RequestPhoneRefreshRate(View view, int limit)
    {
        if (view.Display?.GetSupportedModes() is not { Length: > 0 } modes)
            return;
        var highest = modes.Max(mode => mode.RefreshRate);
        var requested = limit == 0 ? highest : Math.Min(limit, highest);
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            if (view is SurfaceView { Holder.Surface: { IsValid: true } surface })
                surface.SetFrameRate(requested, (int)SurfaceFrameRateCompatibility.Default);
        }
        else if (Window is { Attributes: { } attributes } window)
        {
            attributes.PreferredRefreshRate = requested;
            window.Attributes = attributes;
        }
    }

    private sealed class PhoneFrameRateSurface(Action apply) : Java.Lang.Object, ISurfaceHolderCallback
    {
        public void SurfaceCreated(ISurfaceHolder holder) => apply();
        public void SurfaceChanged(ISurfaceHolder holder, Android.Graphics.Format format, int width, int height) { }
        public void SurfaceDestroyed(ISurfaceHolder holder) { }
    }
#endif

    private void ReportStartupError(Exception error, string log)
    {
#if ILOMILO_QUEST
        questPresentation?.Dispose();
        questPresentation = null;
#endif
        accelerometer?.Dispose();
        accelerometer = null;
        music?.Dispose();
        music = null;
        session?.Dispose();
        session = null;
        active = false;
        loopStarted = false;
        RemoveGameContainer();
        SetGameFullscreen(false);
        RequestedOrientation = ScreenOrientation.User;
        LogStartupError(error, log);
#if ILOMILO_QUEST
        if (ImmersiveQuest)
        {
            // An immersive window cannot show the Android retry panel before OpenXR starts.
            Finish();
            return;
        }
#endif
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
        // The setup panel is the only place startup progress appears, so mirror it to logcat.
        Android.Util.Log.Info("PortAndroidPlayer", $"Status: {message}");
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
        if (gameContainer is not { } container)
            return;

        var landscape = container.Width > container.Height && container.Height > 0 &&
            (IsInMultiWindowMode || FullscreenDisplayIsLandscape());
        var canStart = focused && landscape;
#if ILOMILO_QUEST
        // An immersive Activity can resume before its Android window receives ordinary focus.
        landscape = container.Width > 0 && container.Height > 0;
        canStart = landscape;
#endif
        landscapeNotice!.Visibility = landscape ? ViewStates.Gone : ViewStates.Visible;
        var shouldActivate = resumed && canStart && !IsFinishing && !IsDestroyed;
        if (shouldActivate && startWhenLandscape is { } start)
        {
            startWhenLandscape = null;
            start();
            return;
        }
        setGamePlatformActive?.Invoke(shouldActivate);
        if (session is null || !loopStarted || shouldActivate == active)
            return;
        active = shouldActivate;
        if (active)
        {
            session.DispatchLifecycle(LifecycleEvent.Activate);
            session.ResetElapsedTime();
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

    private bool FullscreenDisplayIsLandscape()
    {
        // Android can letterbox a landscape activity within a portrait fullscreen window.
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            var bounds = WindowManager!.MaximumWindowMetrics.Bounds;
            return bounds.Width() > bounds.Height();
        }

        var displaySize = new Android.Graphics.Point();
#pragma warning disable CA1422, CS0618 // Android 7–10 have no window metrics API.
        WindowManager!.DefaultDisplay!.GetRealSize(displaySize);
#pragma warning restore CA1422, CS0618
        return displaySize.X > displaySize.Y;
    }

    private void RemoveGameContainer()
    {
        if (gameContainer is { } container)
            container.LayoutChange -= GameLayoutChanged;
        gameContainer = null;
        landscapeNotice = null;
        startWhenLandscape = null;
        setGamePlatformActive = null;
    }

    private void SetGameFullscreen(bool fullscreen)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            if (Window?.InsetsController is not { } controller)
                return;

            var bars = WindowInsets.Type.SystemBars();
            if (fullscreen)
            {
                controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
                controller.Hide(bars);
            }
            else
                controller.Show(bars);
            return;
        }

#pragma warning disable CA1422, CS0618 // Android 7–10 use the legacy immersive flags.
        if (Window?.DecorView is { } decor)
            decor.SystemUiVisibility = fullscreen
                ? (StatusBarVisibility)(SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation | SystemUiFlags.ImmersiveSticky |
                    SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation | SystemUiFlags.LayoutStable)
                : StatusBarVisibility.Visible;
#pragma warning restore CA1422, CS0618
    }

    private GameDisplayAreas ReadDisplayAreas(Game game, Viewport viewport)
    {
        var view = game.Services.GetService<View>();
        var bounds = new Rectangle(0, 0, viewport.Width, viewport.Height);
        if (view is not { Width: > 0, Height: > 0, RootWindowInsets: { } insets })
            return new(bounds, bounds);

        var horizontal = viewport.Width / (double)view.Width;
        var vertical = viewport.Height / (double)view.Height;
        var touch = ToViewport(ReadInsets(insets));
#if ILOMILO_QUEST
        return new(touch, touch);
#else
        if (IsInMultiWindowMode)
            return new(touch, touch);

        // System bars can appear over the fullscreen surface during a swipe. Keep the
        // framing fixed and use those insets only to reject touches covered by the bars.
        if (!OperatingSystem.IsAndroidVersionAtLeast(28) || insets.DisplayCutout is not { } cutout)
            return new(bounds, touch);

        var framing = ToViewport((cutout.SafeInsetLeft, cutout.SafeInsetTop, cutout.SafeInsetRight, cutout.SafeInsetBottom));
        return new(framing, Rectangle.Intersect(framing, touch));
#endif

        Rectangle ToViewport((int Left, int Top, int Right, int Bottom) edges)
        {
            var x = (int)Math.Ceiling(edges.Left * horizontal);
            var y = (int)Math.Ceiling(edges.Top * vertical);
            return new Rectangle(x, y, viewport.Width - x - (int)Math.Ceiling(edges.Right * horizontal),
                viewport.Height - y - (int)Math.Ceiling(edges.Bottom * vertical));
        }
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
#if ILOMILO_QUEST
        closingPanel &= questEngineStarted;
        questPresentation?.Dispose();
        questPresentation = null;
#endif
        Resumed -= ActivityResumed;
        Paused -= ActivityPaused;
        resumed = false;
        UpdateActivation();
        RemoveGameContainer();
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

#if ILOMILO_QUEST
    protected override void OnPause()
    {
        base.OnPause();
        questPresentation?.Suspend();
    }
#endif
}
