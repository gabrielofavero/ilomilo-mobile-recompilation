using System.Diagnostics.CodeAnalysis;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Bridge;

public static class FrameworkCompatibility
{
    private const DynamicallyAccessedMemberTypes BufferElementConstructors =
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors;
    public static void BeginSprites(SpriteBatch batch) =>
        batch.Begin(transformMatrix: SpriteTransform(batch.GraphicsDevice.Viewport));

    public static void BeginSprites(SpriteBatch batch, SpriteSortMode sortMode, BlendState? blendState) =>
        batch.Begin(sortMode, blendState, transformMatrix: SpriteTransform(batch.GraphicsDevice.Viewport));

    private static Matrix? SpriteTransform(Viewport viewport) =>
        BridgeSession.Active?.SpriteTransform?.Invoke(viewport);

    public static void DrawSplashSprite(SpriteBatch batch, Texture2D texture, Vector2 position,
        Rectangle? source, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float depth)
    {
        var padding = BridgeSession.Active?.SplashPadding?.Invoke() ?? Vector2.Zero;
        if (padding != Vector2.Zero && source is null && position == Vector2.Zero &&
            MathF.Abs(texture.Width * scale.X - 800) < 0.01f &&
            MathF.Abs(texture.Height * scale.Y - 480) < 0.01f)
        {
            // LinearClamp extends the white border while the visible logo keeps its original dimensions.
            var x = (int)MathF.Ceiling(padding.X / scale.X);
            var y = (int)MathF.Ceiling(padding.Y / scale.Y);
            source = new Rectangle(-x, -y, texture.Width + 2 * x, texture.Height + 2 * y);
            position -= new Vector2(x, y) * scale;
        }
        batch.Draw(texture, position, source, color, rotation, origin, scale, effects, depth);
    }

    public static void SetUiViewport(GraphicsDevice device, Viewport viewport) =>
        device.Viewport = BridgeSession.Active?.OffsetUiViewport?.Invoke(viewport) ?? viewport;

    public static void ClearOriginalScene(GraphicsDevice device, ClearOptions options, Color color,
        float depth, int stencil) =>
        device.Clear(options, BridgeSession.Active?.SceneClearColor?.Invoke(color) ?? color, depth, stencil);

    public static bool HideOriginalTitleBackdrop() => BridgeSession.Active?.HideTitleBackdrop?.Invoke() == true;

    public static Matrix CreateWorldPerspective(float fieldOfView, float aspectRatio, float near, float far) =>
        WorldProjection(Matrix.CreatePerspectiveFieldOfView(fieldOfView, aspectRatio, near, far));

    public static Matrix CreateWorldOrthographic(float width, float height, float near, float far) =>
        WorldProjection(Matrix.CreateOrthographic(width, height, near, far));

    private static Matrix WorldProjection(Matrix projection) =>
        BridgeSession.Active?.ExpandWorldProjection?.Invoke(projection) ?? projection;

    public static void TransformMatrix(ref Matrix matrix, ref Quaternion rotation, out Matrix result) =>
        result = matrix * Matrix.CreateFromQuaternion(rotation);

    public static ContentManager CreateContentManager(IServiceProvider services) =>
        CreateContentManager(services, "");

    public static ContentManager CreateContentManager(IServiceProvider services, string root) =>
        BridgeSession.Current.ContentFactory?.Invoke(services, root) ?? new ContentManager(services, root);

    public static Stream OpenContentStream(string path) =>
        BridgeSession.Current.OpenContent?.Invoke(path) ?? TitleContainer.OpenStream(path);

    public static string ReportUpdateError(object error)
    {
        var details = error.ToString()!;
        BridgeSession.Current.Log?.Invoke(details);
        return details;
    }

    public static void BeginOriginalDraw(Game game) => BridgeSession.Current.BeginDraw?.Invoke(game);

    public static void EndOriginalDraw(Game game) => BridgeSession.Current.EndDraw?.Invoke(game);

    public static void UpdateOriginalFrame(GameTime time) => BridgeSession.Current.UpdateGameFrame?.Invoke(time);
    public static bool BeginOriginalFrame() => BridgeSession.Current.BeginGameFrame?.Invoke() != false;
    public static float OriginalDrawElapsedSeconds(GameTime time) => (float)time.ElapsedGameTime.TotalSeconds;
    public static void BuildOriginalOptions(object page) => BridgeSession.Current.BuildOptions?.Invoke(page);
    public static void ResetOriginalOptions(object page) => BridgeSession.Current.ResetOptions?.Invoke(page);
    public static bool HandleOriginalOptionsAction(object page, string action) =>
        BridgeSession.Current.OptionsAction?.Invoke(page, action) == true;
    public static bool HandleOriginalOptionsBack(object? page, int target) =>
        BridgeSession.Current.OptionsBack?.Invoke(page, target) == true;

    public static bool TryFinishImmersiveDraw(Game game)
    {
        if (BridgeSession.Current.SkipWindowPresent?.Invoke() != true)
            return false;

        // On Android the device present releases deferred GL resources. The window swap
        // normally follows it in AndroidGamePlatform.Present.
        game.GraphicsDevice.Present();
        return true;
    }

    public static void BeginScreenUi() => BridgeSession.Current.BeginUiLayer?.Invoke(false);

    public static void BeginMenuUi() => BridgeSession.Current.BeginUiLayer?.Invoke(true);

    public static void EndUi() => BridgeSession.Current.EndUiLayer?.Invoke();

    public static RenderTarget2D CreatePreservedSceneTarget(GraphicsDevice device, int width, int height,
        bool mipMap, SurfaceFormat color, DepthFormat depth) =>
        new(device, width, height, mipMap, color, depth, 0, RenderTargetUsage.PreserveContents);

    public static void SetOriginalDrawTarget(GraphicsDevice device, RenderTarget2D? target) =>
        device.SetRenderTarget(target ?? BridgeSession.Current.PresentationTarget?.Invoke());

    public static TouchCollection ReadOriginalTouches()
    {
        var session = BridgeSession.Current;
        var touches = session.ReadTouches?.Invoke() ?? TouchPanel.GetState();
        var mapped = session.MapTouches?.Invoke(touches) ?? touches;
        var isTitle = session.IsOriginalTitleScreen?.Invoke() == true;
        session.TitleTouchDown = isTitle && mapped.Any(touch =>
            touch.State is TouchLocationState.Pressed or TouchLocationState.Moved);
        if (session.TraceTouches)
        {
            foreach (var touch in touches.Where(touch =>
                touch.State is TouchLocationState.Pressed or TouchLocationState.Released))
                session.Log?.Invoke($"Touch {touch.Id} {touch.State} at {touch.Position}, mapped={mapped.Count}, title={isTitle}");
        }
        return mapped;
    }

    public static ButtonState ReadOriginalLeftButton(ref MouseState mouse) =>
        BridgeSession.Current.TitleTouchDown ? ButtonState.Pressed : mouse.LeftButton;

    public static GamePadState ReadOriginalGamePad(PlayerIndex player) =>
        BridgeSession.Current.ReadGamePad?.Invoke(player) ?? GamePad.GetState(player);

    public static float ApplyTouchHudOpacity(float opacity) =>
        opacity * (BridgeSession.Current.TouchHudOpacity?.Invoke() ?? 1f);

    // The Windows Phone switch expects Invalid=0, Released=1, Pressed=2, Moved=3.
    // Keep MonoGame's named states everywhere outside that exact call site.
    public static TouchLocationState GetOriginalTouchState(ref TouchLocation touch) => touch.State switch
    {
        TouchLocationState.Released => (TouchLocationState)1,
        TouchLocationState.Moved => (TouchLocationState)3,
        _ => touch.State
    };

    public static void SetWorldView(BasicEffect effect, Matrix view) => effect.View = WorldView(effect, view);
    public static void SetWorldView(SkinnedEffect effect, Matrix view) => effect.View = WorldView(effect, view);
    public static void SetWorldView(AlphaTestEffect effect, Matrix view) => effect.View = WorldView(effect, view);
    public static void SetWorldView(EnvironmentMapEffect effect, Matrix view) => effect.View = WorldView(effect, view);

    private static Matrix WorldView(Effect effect, Matrix view) =>
        BridgeSession.Current.OverrideView?.Invoke(effect, view) ?? view;

    public static void FinishOpaqueVertexColor(ref Color color, byte blue)
    {
        color.B = blue;
        color.A = byte.MaxValue;
    }

    public static int OpenOriginalSave(string filename, bool read, out Stream? stream)
    {
        if (!OriginalSaveStore.IsSaveName(filename))
            throw new InvalidDataException($"Unexpected original save name: {filename}");
        var saves = BridgeSession.Current.Saves;
        stream = read ? saves.OpenRead(filename) : saves.OpenWrite(filename);
        return stream is null ? 1 : 0;
    }

    public static void ReadVertices<[DynamicallyAccessedMembers(BufferElementConstructors)] T>(
        VertexBuffer buffer, T[] data) where T : struct =>
        ReadVertices(buffer, data, 0, data.Length);

    public static void ReadVertices<[DynamicallyAccessedMembers(BufferElementConstructors)] T>(
        VertexBuffer buffer, T[] data, int start, int count) where T : struct
    {
        if (!ReadableBuffers.TryRead(buffer, data, start, count))
            buffer.GetData(data, start, count);
    }

    public static void ReadIndices<T>(IndexBuffer buffer, T[] data, int start, int count) where T : struct
    {
        if (!ReadableBuffers.TryRead(buffer, data, start, count))
            buffer.GetData(data, start, count);
    }
}
