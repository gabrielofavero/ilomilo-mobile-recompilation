using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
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
    private readonly QuestPointer pointer = new();
    private nint native;
    private SceneFrame frame;
    private QuestPanel menuPanel, hudPanel;
    private bool menuAnchored, menuVisible, wasSplash;
    private Vector2 rayLengths;
    private bool ready, failed, submitted;

    public QuestPresentation(MainActivity activity, OriginalGameSession session)
    {
        this.activity = activity;
        this.session = session;
        audio = new(session.Record);
        camera = new(session.Game);
        var presentation = session.ImmersivePresentation;
        presentation.BeginImmersiveDraw = Begin;
        presentation.EndImmersiveDraw = Present;
        presentation.ReadImmersiveTouches = pointer.Read;
    }

    private void Begin()
    {
        if (failed)
            return;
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
                return;
            }
            if (result < 0)
                throw new InvalidOperationException("OpenXR could not begin the frame. See IlomiloQuest in logcat.");
            ready = result == 1;
            if (!ready)
            {
                CancelPointer();
                audio.Update(false, Quaternion.Identity, Vector3.Zero);
                return;
            }

            var presentation = session.ImmersivePresentation;
            if (!presentation.IsSplash)
                camera.Apply(frame.Head.Orientation, frame.Head.Position, frame.TanX, frame.TanY);
            hudPanel = QuestPanel.InFront(frame.Head.Position, frame.Head.Orientation, upright: false);
            if (!menuAnchored || wasSplash != presentation.IsSplash)
            {
                menuPanel = QuestPanel.InFront(frame.Head.Position, frame.Head.Orientation, upright: true);
            }
            wasSplash = presentation.IsSplash;
            var pointedPanel = presentation.UsesHudPointer && !menuVisible ? hudPanel : menuPanel;
            if (frame.Focused != 0)
            {
                var left = Intersect(frame.Left, pointedPanel);
                var right = Intersect(frame.Right, pointedPanel);
                rayLengths = new Vector2(left.Distance, right.Distance);
                pointer.Sample(frame.Left.Trigger, left.Point, frame.Right.Trigger, right.Point);
            }
            else
            {
                CancelPointer();
                rayLengths = Vector2.Zero;
            }
        }
        catch (Exception error)
        {
            ReportFailure(error);
        }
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
        try
        {
            var hasMenu = scene.Menu is not null;
            if (menuVisible != hasMenu && session.ImmersivePresentation.UsesHudPointer)
                CancelPointer();
            menuVisible = menuAnchored = hasMenu;
            var ui = new UiFrame(menuPanel, hudPanel, TextureName(scene.Menu), TextureName(scene.Hud),
                scene.Splash ? 1u : 0u, QuestPanel.Width, QuestPanel.Height, scene.UiRegion);
            var result = Submit(native, TextureName(scene.Scene), in ui, rayLengths.X, rayLengths.Y);
            if (result == -2)
            {
                Suspend();
                return;
            }
            if (result < 0)
                throw new InvalidOperationException("OpenXR could not submit the scene. See IlomiloQuest in logcat.");
            if (result == 1 && !submitted)
            {
                submitted = true;
                session.Record("OpenXR submitted the head-tracked game scene and controller overlays.");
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
        failed = true;
        session.Record(error.ToString());
        Android.Util.Log.Error("IlomiloQuest", error.ToString());
    }

    private void CancelPointer()
    {
        pointer.Cancel();
        session.CancelTouches();
    }

    public void Suspend()
    {
        camera.Restore();
        audio.Stop();
        CancelPointer();
        ready = false;
        menuAnchored = menuVisible = false;
        if (native != 0)
        {
            Destroy(native);
            native = 0;
        }
        failed = false;
    }

    public void Dispose()
    {
        var presentation = session.ImmersivePresentation;
        presentation.BeginImmersiveDraw = null;
        presentation.EndImmersiveDraw = null;
        presentation.ReadImmersiveTouches = null;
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
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct UiFrame(QuestPanel Menu, QuestPanel Hud, uint MenuTexture, uint HudTexture,
        uint WhiteBackground, float Width, float Height, Vector4 Crop);

    [DllImport("IlomiloQuest", EntryPoint = "quest_create")]
    private static extern nint Create(nint env, nint activity);

    [DllImport("IlomiloQuest", EntryPoint = "quest_begin")]
    private static extern int BeginFrame(nint quest, out SceneFrame output);

    [DllImport("IlomiloQuest", EntryPoint = "quest_submit")]
    private static extern int Submit(nint quest, uint texture, in UiFrame ui, float leftRay, float rightRay);

    [DllImport("IlomiloQuest", EntryPoint = "quest_destroy")]
    private static extern void Destroy(nint quest);
}
