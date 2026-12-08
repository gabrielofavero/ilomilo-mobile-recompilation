using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;
using Port.Host;

namespace Port.AndroidPlayer.Quest;

internal sealed class QuestPresentation : IDisposable
{
    private static readonly FieldInfo GlTexture = typeof(Texture).GetField("glTexture",
        BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(Texture).FullName, "glTexture");

    private readonly MainActivity activity;
    private readonly OriginalGameSession session;
    private readonly QuestAudio audio;
    private readonly QuestCamera camera;
    private readonly QuestZoom zoom;
    private readonly QuestPointer pointer = new();
    private readonly QuestCameraSwipe cameraSwipe = new();
    private nint native;
    private SceneFrame frame;
    private Point? sceneSize;
    private QuestPanel menuPanel;
    private bool menuAnchored, wasSplash;
    private Vector2 rayLengths;
    private GamePadState gamePad;
    private Vector2 cameraStick;
    private bool controlsArmed, pauseHeld;
    private bool modeHeld, zoomHeld, passthrough, passthroughReported;
    private uint backgroundMode;
    private bool ready, failed, submitted;
    private int failures;

    // TEMPORARY DIAGNOSTIC: cycles the display mode so the switch can be checked without a controller.
    private readonly bool autoMode;
    private int autoFrames;
    private readonly string? dumpDirectory;
    private int dumps, dumpFrames;

    public QuestPresentation(MainActivity activity, OriginalGameSession session)
    {
        this.activity = activity;
        this.session = session;
        autoMode = activity.GetExternalFilesDir(null) is { } external &&
            File.Exists(Path.Combine(external.AbsolutePath, "QuestAutoMode"));
        if (activity.GetExternalFilesDir(null) is { } dump && File.Exists(Path.Combine(dump.AbsolutePath, "QuestDump")))
        {
            dumpDirectory = Path.Combine(dump.AbsolutePath, "dumps");
            Directory.CreateDirectory(dumpDirectory);
        }
        audio = new(session.Record);
        camera = new(session.Game, () => session.Screen);
        zoom = new(session.Game);
        var presentation = session.ImmersivePresentation;
        presentation.BeginImmersiveDraw = Begin;
        presentation.EndImmersiveDraw = Present;
        presentation.ReadImmersiveTouches = () => presentation.IsGameplay && !menuAnchored
            ? cameraSwipe.Read(cameraStick) : pointer.Read();
        presentation.ReadImmersiveGamePad = () => presentation.IsGameplay ? gamePad : default;
    }

    private Point? Begin()
    {
        if (failed)
            return sceneSize;
        try
        {
            if (native == 0)
            {
#pragma warning disable CS0618 // The native loader needs a JNIEnv on the calling thread.
                native = Create(Android.Runtime.JNIEnv.Handle, activity.Handle);
#pragma warning restore CS0618
                if (native == 0)
                    throw new InvalidOperationException("OpenXR setup failed. See IlomiloQuest in logcat.");
            }
            var result = BeginFrame(native, out frame);
            if (result == -2)
            {
                Suspend();
                return sceneSize;
            }
            if (result < 0)
                throw new InvalidOperationException("OpenXR could not begin the frame. See IlomiloQuest in logcat.");
            ready = result == 1;
            if (!ready)
            {
                CancelPointer();
                CancelControls();
                audio.Update(false, Quaternion.Identity, Vector3.Zero);
                return sceneSize;
            }

            var resolution = new Point(frame.SceneWidth, frame.SceneHeight);
            if (sceneSize != resolution)
            {
                sceneSize = resolution;
                var message = $"Quest scene render target {resolution.X}x{resolution.Y}.";
                session.Record(message);
                Android.Util.Log.Info("IlomiloQuest", message);
            }
            var presentation = session.ImmersivePresentation;
            SyncMode();
            if (!presentation.IsSplash)
                camera.Apply(frame.Head.Orientation, frame.Head.Position, frame.TanX, frame.TanY);
            SampleModeControls(frame.Focused != 0);
            // TEMPORARY DIAGNOSTIC: alternate the display mode every five seconds.
            if (autoMode && (frame.Passthrough & 1) != 0 && ++autoFrames % 300 == 0)
                ToggleMode();
            var recentered = frame.Recentered != 0;
            if (!menuAnchored || recentered || wasSplash != presentation.IsSplash)
            {
                menuPanel = QuestPanel.InFront(frame.Head.Position, frame.Head.Orientation);
            }
            wasSplash = presentation.IsSplash;
            if (frame.Focused != 0)
            {
                if (recentered)
                    CancelPointer();
                if (menuAnchored)
                {
                    var left = Intersect(frame.Left, menuPanel);
                    var right = Intersect(frame.Right, menuPanel);
                    rayLengths = new Vector2(left.Distance, right.Distance);
                    pointer.Sample(frame.Left.Trigger, left.Point, frame.Right.Trigger, right.Point);
                }
                else
                    rayLengths = Vector2.Zero;
            }
            else
            {
                CancelPointer();
                rayLengths = Vector2.Zero;
            }
            if (frame.Focused != 0 && presentation.IsGameplay && !menuAnchored)
                SampleControls(frame.Controls);
            else
                CancelControls();
        }
        catch (Exception error)
        {
            ReportFailure(error);
        }
        return sceneSize;
    }

    private void SampleControls(Controls controls)
    {
        const float movementThreshold = 0.45f;
        var x = MathF.Abs(controls.Move.X);
        var y = MathF.Abs(controls.Move.Y);
        if (!controlsArmed)
        {
            controlsArmed = x < movementThreshold && y < movementThreshold &&
                !QuestCameraSwipe.IsDeflected(controls.Camera) &&
                (controls.Pause | controls.PickUp | controls.SwitchCharacter) == 0;
            return;
        }

        var pauseDown = controls.Pause != 0;
        if (pauseDown && !pauseHeld)
            session.RequestImmersivePause?.Invoke();
        pauseHeld = pauseDown;
        cameraStick = controls.Camera;

        Buttons buttons = 0;
        if (MathF.Max(x, y) >= movementThreshold)
        {
            buttons = x >= y
                ? (controls.Move.X > 0 ? Buttons.DPadRight : Buttons.DPadLeft)
                : (controls.Move.Y > 0 ? Buttons.DPadUp : Buttons.DPadDown);
        }
        if (controls.PickUp != 0)
            buttons |= Buttons.A;
        if (controls.SwitchCharacter != 0)
            buttons |= Buttons.X; // The engine's character-switch action uses the gamepad X slot.
        gamePad = new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, buttons);
    }

    private void CancelControls()
    {
        if (controlsArmed)
            session.CancelImmersiveGamePad?.Invoke();
        controlsArmed = pauseHeld = false;
        gamePad = default;
        cameraStick = Vector2.Zero;
    }

    private void SampleModeControls(bool focused)
    {
        if (!focused)
        {
            modeHeld = zoomHeld = false;
            return;
        }
        var modeDown = frame.Controls.ToggleMode != 0;
        if (modeDown && !modeHeld)
            ToggleMode();
        modeHeld = modeDown;
        var zoomDown = frame.Controls.CycleZoom != 0;
        if (zoomDown && !zoomHeld)
            CycleZoom();
        zoomHeld = zoomDown;
    }

    private void ToggleMode()
    {
        // TEMPORARY DIAGNOSTIC: record every key press so menu behaviour can be verified.
        session.Record($"Display mode key on screen {session.Screen}, support {frame.Passthrough & 1}.");
        if ((frame.Passthrough & 1) == 0)
        {
            if (!passthroughReported)
            {
                passthroughReported = true;
                session.Record("Mixed reality is unavailable on this headset, so Full VR stays active.");
            }
            return;
        }
        // The native layer applies the change between frames, so SyncMode reports the result.
        if (SetPassthrough(native, passthrough ? 0 : 1) == 0)
            session.Record("Mixed reality cannot change mode, so the display stays as it is.");
    }

    private void SyncMode()
    {
        var active = (frame.Passthrough & 2) != 0;
        if (active != passthrough)
        {
            passthrough = active;
            var message = active
                ? "Display mode is now mixed reality through passthrough."
                : "Display mode is now Full VR.";
            session.Record(message);
            Android.Util.Log.Info("IlomiloQuest", message);
        }
        var mode = BackgroundMode();
        if (mode == backgroundMode)
            return;
        backgroundMode = mode;
        session.ImmersivePresentation.TransparentBackground = mode != 0;
        camera.SetBackdropHidden(mode != 0);
        var note = mode switch
        {
            1 => "Mixed reality draws the scene over passthrough.",
            2 => "Mixed reality keeps only the floating interface here.",
            _ => "Mixed reality keeps this screen as it is in Full VR."
        };
        session.Record(note);
        Android.Util.Log.Info("IlomiloQuest", note);
    }

    private uint BackgroundMode()
    {
        if (!passthrough)
            return 0;
        var screen = session.Screen;
        // The startup splashes and the title draw their art in the 3D scene itself.
        if (screen is >= 3 and <= GamePresentation.TitleScreen)
            return 0;
        // Menu and loading screens have no world of their own, so only their interface remains.
        if (screen is GamePresentation.MenuLoadingScreen or GamePresentation.LevelLoadingScreen or
            GamePresentation.FinishLoadingScreen)
            return 2;
        return 1;
    }

    private void CycleZoom()
    {
        if (!session.ImmersivePresentation.IsGameplay)
            return;
        session.Record($"Camera zoom option {zoom.Cycle() + 1} of {QuestZoom.Count}.");
    }

    private static (Vector2? Point, float Distance) Intersect(Hand hand, QuestPanel panel)
    {
        return hand.AimValid == 0 ? (null, 0) : panel.Intersect(hand.Aim.Position,
            Vector3.Transform(Vector3.Forward, hand.Aim.Orientation));
    }

    private static uint TextureName(RenderTarget2D? target) => target is null ? 0 :
        unchecked((uint)Convert.ToInt32(GlTexture.GetValue(target)));

    private void Present(ImmersiveFrame scene)
    {
        camera.Restore();
        if (!ready)
            return;
        ready = false;
        // TEMPORARY DIAGNOSTIC: capture the scene texture so the mixed reality alpha can be checked.
        try
        {
            if (dumpDirectory is not null && dumps < 12 && ++dumpFrames % 300 == 0)
            {
                dumps++;
                var name = $"scene-{(passthrough ? "mr" : "vr")}-{session.Screen}-mode{backgroundMode}-{dumps}.png";
                using var stream = File.Create(Path.Combine(dumpDirectory, name));
                scene.Scene.SaveAsPng(stream, scene.Scene.Width, scene.Scene.Height);
                session.Record($"Dumped {name}.");
            }
            var hasMenu = scene.Menu is not null;
            if (menuAnchored != hasMenu)
                CancelPointer();
            menuAnchored = hasMenu;
            var ui = new UiFrame(menuPanel, TextureName(scene.Menu),
                scene.Splash ? 1u : 0u, QuestPanel.Width, QuestPanel.Height, scene.UiRegion, backgroundMode);
            var result = Submit(native, TextureName(scene.Scene), in ui, rayLengths.X, rayLengths.Y);
            if (result == -2)
            {
                Suspend();
                return;
            }
            if (result < 0)
                throw new InvalidOperationException("OpenXR could not submit the scene. See IlomiloQuest in logcat.");
            if (result == 1)
            {
                failures = 0;
                if (!submitted)
                {
                    submitted = true;
                    session.Record("OpenXR submitted the head-tracked game scene and controller overlays.");
                }
            }
            audio.Update(frame.Focused != 0, frame.Head.Orientation, frame.Head.Position);
        }
        catch (Exception error)
        {
            ReportFailure(error);
        }
    }

    private void ReportFailure(Exception error)
    {
        Suspend();
        // A transient XR failure must not leave the headset without frames, so the next draw
        // starts a fresh session. Persistent failures stop retrying.
        failed = ++failures >= 3;
        session.Record(error.ToString());
        Android.Util.Log.Error("IlomiloQuest", error.ToString());
    }

    private void CancelPointer()
    {
        pointer.Cancel();
        cameraSwipe.Cancel();
        session.CancelTouches();
    }

    public void Suspend()
    {
        camera.Restore();
        ResetMode();
        audio.Stop();
        CancelPointer();
        CancelControls();
        ready = false;
        menuAnchored = false;
        if (native != 0)
        {
            Destroy(native);
            native = 0;
        }
        failed = false;
    }

    private void ResetMode()
    {
        passthrough = false;
        modeHeld = zoomHeld = false;
        backgroundMode = 0;
        session.ImmersivePresentation.TransparentBackground = false;
        camera.SetBackdropHidden(false);
    }

    public void Dispose()
    {
        var presentation = session.ImmersivePresentation;
        presentation.BeginImmersiveDraw = null;
        presentation.EndImmersiveDraw = null;
        presentation.ReadImmersiveTouches = null;
        presentation.ReadImmersiveGamePad = null;
        Suspend();
        audio.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Pose
    {
        public Quaternion Orientation;
        public Vector3 Position;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Hand
    {
        public Pose Aim, Grip;
        public float Trigger;
        public uint AimValid, GripValid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SceneFrame
    {
        public Pose Head;
        public float TanX, TanY;
        public Hand Left, Right;
        public uint Focused;
        public int SceneWidth, SceneHeight;
        public uint Recentered;
        public Controls Controls;
        public uint Passthrough;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Controls
    {
        public Vector2 Move, Camera;
        public uint Pause, PickUp, SwitchCharacter, ToggleMode, CycleZoom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct UiFrame(QuestPanel Menu, uint MenuTexture,
        uint WhiteBackground, float Width, float Height, Vector4 Crop, uint Background);

    [DllImport("IlomiloQuest", EntryPoint = "quest_create")]
    private static extern nint Create(nint env, nint activity);

    [DllImport("IlomiloQuest", EntryPoint = "quest_begin")]
    private static extern int BeginFrame(nint quest, out SceneFrame output);

    [DllImport("IlomiloQuest", EntryPoint = "quest_submit")]
    private static extern int Submit(nint quest, uint texture, in UiFrame ui, float leftRay, float rightRay);

    [DllImport("IlomiloQuest", EntryPoint = "quest_destroy")]
    private static extern void Destroy(nint quest);

    [DllImport("IlomiloQuest", EntryPoint = "quest_set_passthrough")]
    private static extern int SetPassthrough(nint quest, int enabled);
}
