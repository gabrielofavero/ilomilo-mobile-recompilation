using System.Reflection;
using Microsoft.Xna.Framework;
using Port.Host;

namespace Port.AndroidPlayer.Quest;

internal sealed class QuestCamera
{
    private readonly FieldInfo scene, renderer, sceneCamera, rendererCamera;
    private readonly FieldInfo view, inverseView, projection, viewProjection, frustum, forward, position;
    private readonly FieldInfo skybox, vignette;
    private readonly FieldInfo[] worldQueues;
    private readonly Func<int> screen;
    private Snapshot? sceneSnapshot, rendererSnapshot;
    private Snapshot? frozenScene, frozenRenderer;
    private int frozenScreen = int.MinValue;
    private int reportedScreen = int.MinValue;
    // The title composition sits close to the eye, so the view steps back by this many game units.
    private const float TitlePullback = 1.5f;

    // The verified XAP stores the title/menu scene camera on a.as and the level renderer's
    // camera on a.bm. Change their cached matrices together before the original draw.
    public QuestCamera(Game game, Func<int> screen)
    {
        this.screen = screen;
        var engine = game.GetType().BaseType!;
        scene = Field(engine, "ac", "a.as", isStatic: true);
        renderer = Field(engine, "ad", "a.bm", isStatic: true);
        sceneCamera = Field(scene.FieldType, "aa", "a.an");
        rendererCamera = Field(renderer.FieldType, "q", "a.an");
        // The renderer's skybox and vignette switches remove the world backdrop and the screen
        // darkening while the level geometry, characters and props keep drawing.
        skybox = Field(renderer.FieldType, "z", typeof(bool).FullName!, isStatic: true);
        vignette = Field(renderer.FieldType, "u", typeof(bool).FullName!, isStatic: true);
        worldQueues = [
            Field(renderer.FieldType, "k", "System.Collections.Generic.Queue`1", isStatic: false),
            Field(renderer.FieldType, "l", "System.Collections.Generic.Queue`1", isStatic: false)
        ];
        var camera = sceneCamera.FieldType;
        view = Field(camera, "r", typeof(Matrix).FullName!);
        inverseView = Field(camera, "s", typeof(Matrix).FullName!);
        projection = Field(camera, "t", typeof(Matrix).FullName!);
        viewProjection = Field(camera, "u", typeof(Matrix).FullName!);
        frustum = Field(camera, "v", typeof(BoundingFrustum).FullName!);
        forward = Field(camera, "ad", typeof(Vector3).FullName!);
        position = Field(camera, "ae", typeof(Vector3).FullName!);
    }

    public bool Apply(Quaternion orientation, Vector3 translation, float tanX, float tanY)
    {
        Restore();
        var currentScreen = screen();
        if (currentScreen != frozenScreen)
        {
            frozenScreen = currentScreen;
            frozenScene = null;
            frozenRenderer = null;
        }
        // The original camera drifts over the menu and loading scenery. Holding that camera
        // still avoids motion sickness while head tracking still moves the view. The title keeps
        // its own camera because the game poses the title logo against it every update.
        var freeze = currentScreen is GamePresentation.ResumeLevelLoadingScreen or
            GamePresentation.MenuLoadingScreen or GamePresentation.LevelLoadingScreen or
            GamePresentation.FinishLoadingScreen;
        var sceneObject = scene.GetValue(null);
        var rendererObject = renderer.GetValue(null);
        var sceneValue = sceneObject is null ? null : sceneCamera.GetValue(sceneObject);
        var rendererValue = rendererObject is null ? null : rendererCamera.GetValue(rendererObject);
        var headset = Matrix.CreateTranslation(-translation) * Matrix.CreateFromQuaternion(Quaternion.Conjugate(orientation));
        // The title poses its logo and scenery a fixed distance from the camera, so the view steps
        // back a little to leave the composition further away without moving the flat interface.
        if (currentScreen == GamePresentation.TitleScreen)
            headset *= Matrix.CreateTranslation(0, 0, -TitlePullback);
        sceneSnapshot = ApplyCamera(sceneValue, headset, tanX, tanY, ref frozenScene, freeze);
        if (!ReferenceEquals(sceneValue, rendererValue))
            rendererSnapshot = ApplyCamera(rendererValue, headset, tanX, tanY, ref frozenRenderer, freeze);
        if (currentScreen != reportedScreen)
        {
            reportedScreen = currentScreen;
            Android.Util.Log.Info("IlomiloQuest",
                $"Screen {currentScreen}: scene camera {Describe(sceneValue, sceneSnapshot)}, " +
                $"renderer {(ReferenceEquals(sceneValue, rendererValue) ? "shared" : Describe(rendererValue, rendererSnapshot))}");
        }
        return sceneSnapshot is not null || rendererSnapshot is not null;
    }

    private string Describe(object? camera, Snapshot? applied)
    {
        if (camera is null)
            return "missing";
        var projection = (Matrix)this.projection.GetValue(camera)!;
        return $"{(applied is null ? "skipped" : "tracked")} (M34 {projection.M34:F2}, M44 {projection.M44:F2})";
    }

    // The game poses its own views against this camera, so screens drawn around it follow it.
    public void Restore()
    {
        if (sceneSnapshot is { } savedScene)
            Write(savedScene);
        if (rendererSnapshot is { } savedRenderer)
            Write(savedRenderer);
        sceneSnapshot = null;
        rendererSnapshot = null;
    }

    public void SetBackdropHidden(bool hidden)
    {
        skybox.SetValue(null, hidden);
        vignette.SetValue(null, hidden);
    }

    // The title queues its scenery and its logo cutscene together with everything else the
    // renderer draws. Dropping the queued world for one frame leaves only what the title's own
    // draw registers, which is the ilomilo lettering and its rotating parts.
    public bool SuppressWorld()
    {
        if (renderer.GetValue(null) is not { } instance)
            return false;
        var cleared = false;
        foreach (var field in worldQueues)
        {
            var queue = field.GetValue(instance);
            if (queue is not System.Collections.ICollection collection || collection.Count == 0)
                continue;
            queue.GetType().GetMethod("Clear")!.Invoke(queue, null);
            cleared = true;
        }
        return cleared;
    }

    private Snapshot? ApplyCamera(object? camera, Matrix headset, float tanX, float tanY,
        ref Snapshot? frozen, bool freeze)
    {
        if (camera is null || projection.GetValue(camera) is not Matrix originalProjection ||
            originalProjection.M34 >= -0.5f || originalProjection.M44 != 0)
            return null;
        var bounds = (BoundingFrustum)frustum.GetValue(camera)!;
        var live = new Snapshot(camera, (Matrix)view.GetValue(camera)!, (Matrix)inverseView.GetValue(camera)!,
            originalProjection, (Matrix)viewProjection.GetValue(camera)!, bounds, bounds.Matrix,
            (Vector3)forward.GetValue(camera)!, (Vector3)position.GetValue(camera)!);
        var saved = freeze ? frozen ??= live : live;
        if (!freeze)
            frozen = null;
        var trackedView = saved.View * headset;
        var inverse = Matrix.Invert(trackedView);
        var trackedProjection = saved.Projection;
        trackedProjection.M11 = 1f / tanX;
        trackedProjection.M22 = 1f / tanY;
        var combined = trackedView * trackedProjection;
        Write(new Snapshot(camera, trackedView, inverse, trackedProjection, combined, bounds, combined,
            Vector3.TransformNormal(Vector3.Forward, inverse), inverse.Translation));
        return saved with { Frustum = bounds };
    }

    private void Write(Snapshot state)
    {
        view.SetValue(state.Camera, state.View);
        inverseView.SetValue(state.Camera, state.InverseView);
        projection.SetValue(state.Camera, state.Projection);
        viewProjection.SetValue(state.Camera, state.ViewProjection);
        state.Frustum.Matrix = state.FrustumMatrix;
        forward.SetValue(state.Camera, state.Forward);
        position.SetValue(state.Camera, state.Position);
    }

    private static FieldInfo Field(Type type, string name, string fieldType, bool isStatic = false)
    {
        var flags = BindingFlags.Public | BindingFlags.NonPublic |
            (isStatic ? BindingFlags.Static : BindingFlags.Instance);
        var field = type.GetField(name, flags);
        return field?.FieldType.FullName == fieldType ? field
            : throw new MissingFieldException(type.FullName, name);
    }

    private readonly record struct Snapshot(object Camera, Matrix View, Matrix InverseView,
        Matrix Projection, Matrix ViewProjection, BoundingFrustum Frustum, Matrix FrustumMatrix,
        Vector3 Forward, Vector3 Position);
}
