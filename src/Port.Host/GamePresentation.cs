#if IOS || ILOMILO_QUEST
using System.Reflection;
#endif
#if IOS
using OpenGLES;
#endif
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
#if ILOMILO_QUEST
using Microsoft.Xna.Framework.Input;
#endif
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Host;

#if ILOMILO_QUEST
internal readonly record struct ImmersiveFrame(RenderTarget2D Scene, RenderTarget2D? Menu,
    Vector4 UiRegion, bool Splash);
#endif

internal sealed class GamePresentation(bool scaleToDisplay, string? probeOutput, Func<int> updateCount,
    Func<int>? screen, Func<Game, Viewport, GameDisplayAreas>? readDisplayAreas, Action<int?> cancelOriginalTouches,
    Action<string> log) : IDisposable
{
    public const int TitleScreen = 6;
    internal const int ResumeLevelLoadingScreen = 2;
    internal const int MenuLoadingScreen = 7;
    internal const int LevelLoadingScreen = 8;
    internal const int FinishLoadingScreen = 9;
    internal const int GameplayScreen = 11;
    private static readonly TimeSpan TransitionFrameTime = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);
    private volatile GameCanvas canvas = new(GameCanvas.OriginalWidth, GameCanvas.OriginalHeight);
    private readonly int gameThread = Environment.CurrentManagedThreadId;
    private readonly HashSet<string> seenEffects = new(StringComparer.Ordinal);
    private readonly GameTouchInput touchInput = new();
    private RenderTarget2D? target;
    private SpriteBatch? presenter;
    private Viewport viewport;
    private Rectangle safeArea;
    private Rectangle framingArea;
    private Vector2 renderScale = Vector2.One;
    private Rectangle scissor;
    private RenderTargetBinding[]? previousTargets;
    private bool captured;
    private int updatesBeforeDraw;
    private bool drawingStartup;
    private bool drawingSplash;
    private TimeSpan? originalFrameTime;
    private bool refreshSurface;
    private int requestedSamples;
#if ILOMILO_QUEST
    public const float ImmersiveMenuScale = 0.7125f;
    private readonly Stack<UiBinding> uiBindings = new();
    private RenderTarget2D? menuLayer, hiddenUiLayer, activeUiLayer;
    private bool usedMenu;
    private int immersiveScreen;

    private readonly record struct UiBinding(RenderTargetBinding[]? Targets, Viewport Viewport, Rectangle Scissor,
        RenderTarget2D? PreviousLayer);
#endif

    private bool Probing => probeOutput is not null && !captured;

    public void Begin(Game game)
    {
#if ILOMILO_QUEST
        SkipWindowPresent = false;
#endif
        if (!scaleToDisplay && !Probing)
            return;

        var currentScreen = screen?.Invoke();
        drawingStartup = currentScreen is >= 3 and <= TitleScreen;
        drawingSplash = currentScreen is >= 3 and < TitleScreen;
        if (drawingStartup || currentScreen is ResumeLevelLoadingScreen or MenuLoadingScreen
            or LevelLoadingScreen or FinishLoadingScreen)
        {
            // The original level loader requests a 100 ms tick while its tip animates.
            if (game.TargetElapsedTime != TransitionFrameTime)
            {
                originalFrameTime = game.TargetElapsedTime;
                game.TargetElapsedTime = TransitionFrameTime;
            }
        }
        else if (originalFrameTime is { } frameTime)
        {
            if (game.TargetElapsedTime == TransitionFrameTime)
                game.TargetElapsedTime = frameTime;
            originalFrameTime = null;
        }

        var device = game.GraphicsDevice;
        if (Probing)
            updatesBeforeDraw = updateCount();
        var display = device.Viewport;
        if (display.Width <= 0 || display.Height <= 0)
            return;
        var bounds = new Rectangle(0, 0, display.Width, display.Height);
        var areas = readDisplayAreas?.Invoke(game, display).ClipTo(bounds) ?? new GameDisplayAreas(bounds, bounds);
#if ILOMILO_QUEST
        if (BeginImmersiveDraw is not null)
        {
            // Match the wider mobile framing with a stable inset on the immersive surface.
            const float inset = (1 - ImmersiveMenuScale) / 2;
            var framingBounds = bounds;
            framingBounds.Inflate(-(int)MathF.Ceiling(bounds.Width * inset), -(int)MathF.Ceiling(bounds.Height * inset));
            areas = areas with { Framing = framingBounds };
        }
#endif
        var (framing, safe) = areas;
        var layoutChanged = framing != framingArea || display.Bounds != viewport.Bounds;
        if (layoutChanged || safe != safeArea)
        {
            CancelTouches();
            safeArea = safe;
        }
        if (layoutChanged)
        {
            canvas = scaleToDisplay ? areas.FitCanvas(bounds) : new(display.Width, display.Height);
            framingArea = framing;
        }
        viewport = display;
        scissor = device.ScissorRectangle;
        previousTargets = device.GetRenderTargets();
        var width = display.Width;
        var height = display.Height;
        var samples = 0;
#if ILOMILO_QUEST
        usedMenu = false;
        immersiveScreen = currentScreen ?? 0;
        activeUiLayer = null;
        uiBindings.Clear();
        // OpenXR must negotiate the source size before this pass allocates its render target.
        if (BeginImmersiveDraw?.Invoke() is { } sceneSize)
        {
            width = sceneSize.X;
            height = sceneSize.Y;
#if ANDROID
            samples = 2;
#endif
        }
        if (refreshSurface || ((menuLayer ?? hiddenUiLayer) is { } ui &&
            (ui.GraphicsDevice != device || ui.Width != display.Width || ui.Height != display.Height)))
        {
            menuLayer?.Dispose();
            hiddenUiLayer?.Dispose();
            menuLayer = hiddenUiLayer = null;
        }
#endif
        if (scaleToDisplay && layoutChanged)
            log($"Viewport {display.Width}x{display.Height}, framing area {framing}, touch area {safe}, " +
                $"game canvas {canvas.Width}x{canvas.Height}, game surface {width}x{height}.");
        renderScale = new Vector2(width / (float)canvas.Width, height / (float)canvas.Height);
        var recreate = refreshSurface || target is null || target.GraphicsDevice != device ||
            target.Width != width || target.Height != height || requestedSamples != samples;
        if (recreate)
        {
            target?.Dispose();
            if (refreshSurface || presenter?.GraphicsDevice != device)
            {
                presenter?.Dispose();
                presenter = null;
            }
            // The hidden-character pass tests the stencil written by visible character geometry.
            requestedSamples = samples;
#if IOS
            EnablePackedDepthStencil(device);
#endif
#if ILOMILO_QUEST && ANDROID
            if (samples != 0 && !EnableAndroidSceneMsaa(samples))
                samples = 0;
#endif
            target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color,
                DepthFormat.Depth24Stencil8, samples, RenderTargetUsage.PreserveContents);
            refreshSurface = false;
        }
        presenter ??= new SpriteBatch(device);
        device.SetRenderTarget(target);
#if ILOMILO_QUEST && ANDROID
        if (recreate && BeginImmersiveDraw is not null)
        {
            var actualSamples = Math.Max(1, ReadGlInteger(Android.Opengl.GLES20.GlSamples));
            var message = $"Quest scene framebuffer {width}x{height}, {actualSamples} sample(s) per pixel.";
            log(message);
            Android.Util.Log.Info("IlomiloQuest", message);
        }
#endif
#if ILOMILO_QUEST
        // Mixed reality needs the untouched scene alpha so passthrough can show behind the level.
        var clear = ClearOptions.DepthBuffer | ClearOptions.Stencil |
            (TransparentBackground ? ClearOptions.Target : 0);
#else
        const ClearOptions clear = ClearOptions.DepthBuffer | ClearOptions.Stencil;
#endif
        device.Clear(clear, Color.Transparent, 1f, 0);
    }

#if ILOMILO_QUEST && ANDROID
    [ThreadStatic]
    private static int[]? drawBuffers;

    private static bool EnableAndroidSceneMsaa(int samples)
    {
        if (ReadGlInteger(Android.Opengl.GLES30.GlMaxSamples) < samples)
            return false;

        const BindingFlags fields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var gl = typeof(GraphicsDevice).Assembly.GetType("MonoGame.OpenGL.GL");
        var drawBuffer = gl?.GetField("DrawBuffer", fields);
        if (drawBuffer is null || gl!.GetField("ReadBuffer", fields)?.GetValue(null) is null ||
            gl.GetField("BlitFramebuffer", fields)?.GetValue(null) is null ||
            gl.GetField("RenderbufferStorageMultisample", fields)?.GetValue(null) is null)
            return false;

        // MonoGame's resolve uses desktop glDrawBuffer. GLES selects the same attachment with glDrawBuffers.
        var mode = drawBuffer.FieldType.GetMethod("Invoke")!.GetParameters()[0].ParameterType;
        if (!mode.IsEnum || Enum.GetUnderlyingType(mode) != typeof(int))
            return false;
        var select = typeof(GamePresentation).GetMethod(nameof(SelectAndroidDrawBuffer), fields)!.MakeGenericMethod(mode);
        drawBuffer.SetValue(null, select.CreateDelegate(drawBuffer.FieldType));
        return true;
    }

    private static void SelectAndroidDrawBuffer<T>(T mode) where T : struct, Enum
    {
        var buffers = drawBuffers ??= new int[1];
        buffers[0] = System.Runtime.CompilerServices.Unsafe.As<T, int>(ref mode);
        Android.Opengl.GLES30.GlDrawBuffers(1, buffers, 0);
    }

    private static int ReadGlInteger(int name)
    {
        var value = new int[1];
        Android.Opengl.GLES20.GlGetIntegerv(name, value, 0);
        return value[0];
    }
#endif

#if IOS
    private static void EnablePackedDepthStencil(GraphicsDevice device)
    {
#pragma warning disable CA1422 // MonoGame's iOS backend uses OpenGL ES.
        if (EAGLContext.CurrentContext?.API != EAGLRenderingAPI.OpenGLES3)
            return;
#pragma warning restore CA1422

        // MonoGame 3.8.6.1 checks the ES 2 extension even on ES 3, where packed depth/stencil is core.
        const BindingFlags instanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var capabilities = typeof(GraphicsDevice).GetProperty("GraphicsCapabilities", instanceMembers)!.GetValue(device)!;
        capabilities.GetType().GetProperty("SupportsPackedDepthStencil", instanceMembers)!.SetValue(capabilities, true);
    }
#endif

    public RenderTarget2D? Target() => previousTargets is null ? null : target;

#if ILOMILO_QUEST
    public bool SkipWindowPresent { get; set; }
    public Func<Point?>? BeginImmersiveDraw { get; set; }
    public Action<ImmersiveFrame>? EndImmersiveDraw { get; set; }
    public Func<(TouchCollection Touches, bool FromPanel)>? ReadImmersiveTouches { get; set; }
    public Func<GamePadState>? ReadImmersiveGamePad { get; set; }
    public bool IsGameplay => screen?.Invoke() == GameplayScreen;
    public bool IsTitle => screen?.Invoke() == TitleScreen;
    public bool IsSplash => drawingSplash;

    // Mixed reality clears the scene to transparent and hides the world backdrop.
    public bool TransparentBackground { get; set; }
    public Color SceneClearColor(Color color) => TransparentBackground ? Color.Transparent : color;

    public void BeginUiLayer(bool fixedMenu)
    {
        if (BeginImmersiveDraw is null || previousTargets is null || target is null)
            return;
        // The title composes its logo, artwork and legal line as one view, so its interface stays
        // in the scene target instead of moving onto a panel in front of the player.
        if (immersiveScreen == TitleScreen)
            return;
        var device = target.GraphicsDevice;
        var menu = fixedMenu || immersiveScreen is not (11 or 12);
        // Pause menus can nest inside the gameplay sprite batch. Route the surrounding
        // sprites to an offscreen target so they do not appear on the scene or menu.
        ref var layer = ref (menu ? ref menuLayer : ref hiddenUiLayer);
        layer ??= new RenderTarget2D(device, viewport.Width, viewport.Height, false,
            SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
        var saved = device.GetRenderTargets();
        if (saved.Length == 1 && ReferenceEquals(saved[0].RenderTarget, layer))
        {
            uiBindings.Push(default);
            return;
        }
        var parent = saved.Length == 1 ? saved[0].RenderTarget as RenderTarget2D : null;
        var scale = new Vector2(layer.Width / (float)(parent?.Width ?? viewport.Width),
            layer.Height / (float)(parent?.Height ?? viewport.Height));
        var binding = new UiBinding(saved, device.Viewport, device.ScissorRectangle, activeUiLayer);
        uiBindings.Push(binding);
        activeUiLayer = layer;
        device.SetRenderTarget(layer);
        if (menu && !usedMenu)
        {
            device.Clear(Color.Transparent);
            usedMenu = true;
        }
        // Keep clip regions relative to their target when pause-menu drawing switches layers.
        var bounds = ScaleBounds(binding.Viewport.Bounds, scale);
        device.Viewport = new Viewport(bounds)
        {
            MinDepth = binding.Viewport.MinDepth,
            MaxDepth = binding.Viewport.MaxDepth
        };
        device.ScissorRectangle = ScaleBounds(binding.Scissor, scale);
    }

    public void EndUiLayer()
    {
        if (!uiBindings.TryPop(out var binding) || binding.Targets is null)
            return;
        var device = target!.GraphicsDevice;
        device.SetRenderTargets(binding.Targets);
        device.Viewport = binding.Viewport;
        device.ScissorRectangle = binding.Scissor;
        activeUiLayer = binding.PreviousLayer;
    }

    private static Rectangle ScaleBounds(Rectangle bounds, Vector2 scale)
    {
        var left = (int)MathF.Round(bounds.Left * scale.X);
        var top = (int)MathF.Round(bounds.Top * scale.Y);
        return new Rectangle(left, top, (int)MathF.Round(bounds.Right * scale.X) - left,
            (int)MathF.Round(bounds.Bottom * scale.Y) - top);
    }
#endif

    private Vector2 ActiveRenderScale
    {
        get
        {
#if ILOMILO_QUEST
            if (activeUiLayer is { } ui)
                return new Vector2(ui.Width / (float)canvas.Width, ui.Height / (float)canvas.Height);
#endif
            return renderScale;
        }
    }

    public Matrix WorldView(Effect effect, Matrix view)
    {
        if (Environment.CurrentManagedThreadId != gameThread || previousTargets is null || !Probing)
            return view;
        seenEffects.Add(effect.GetType().Name);
        return view * Matrix.CreateTranslation(0.06f, 0, 0);
    }

    public Matrix ExpandWorldProjection(Matrix projection) => canvas.ExpandProjection(projection);

    public Vector2 SplashPadding() => drawingStartup && previousTargets is not null ? canvas.UiOrigin : Vector2.Zero;

    public Matrix? SpriteTransform(Viewport current)
    {
        if (previousTargets is null || target is null)
            return null;
        var surface = target;
#if ILOMILO_QUEST
        surface = activeUiLayer ?? surface;
#endif
        var fullTarget = current.X == 0 && current.Y == 0 &&
            current.Width == surface.Width && current.Height == surface.Height;
        var pixels = ActiveRenderScale;
        var scale = Matrix.CreateScale(pixels.X, pixels.Y, 1);
        // A clipped UI pass supplies its own local sprite coordinates.
        return fullTarget ? Matrix.CreateTranslation(canvas.UiOrigin.X, canvas.UiOrigin.Y, 0) * scale
            : scale;
    }

    public Viewport OffsetUiViewport(Viewport current)
    {
        if (previousTargets is not null)
        {
            var pixels = ActiveRenderScale;
            current.X = (int)MathF.Round((current.X + canvas.UiOrigin.X) * pixels.X);
            current.Y = (int)MathF.Round((current.Y + canvas.UiOrigin.Y) * pixels.Y);
            current.Width = (int)MathF.Round(current.Width * pixels.X);
            current.Height = (int)MathF.Round(current.Height * pixels.Y);
        }
        return current;
    }

    public TouchCollection MapTouches(TouchCollection touches)
    {
#if ILOMILO_QUEST
        if (ReadImmersiveTouches is { } read)
        {
            var (immersiveTouches, fromPanel) = read();
            var originalSize = new Vector2(GameCanvas.OriginalWidth, GameCanvas.OriginalHeight);
            var panelSize = fromPanel ? originalSize / ImmersiveMenuScale : originalSize;
            return touchInput.Map(immersiveTouches, screen?.Invoke(), position => position, new Rectangle(0, 0, 1, 1),
                position => (position - new Vector2(0.5f)) * panelSize + originalSize / 2);
        }
#endif
        if (viewport.Width <= 0 || viewport.Height <= 0 || TouchPanel.DisplayWidth <= 0 || TouchPanel.DisplayHeight <= 0)
            return new TouchCollection([]);

        var displayRatio = new Vector2(viewport.Width / (float)TouchPanel.DisplayWidth,
            viewport.Height / (float)TouchPanel.DisplayHeight);
        return touchInput.Map(touches, screen?.Invoke(), position => position * displayRatio, safeArea,
            position => position / renderScale - canvas.UiOrigin);
    }

    public void CancelTouches()
    {
        var currentScreen = screen?.Invoke();
        if (touchInput.Cancel(currentScreen))
            cancelOriginalTouches(currentScreen);
    }

    public void RefreshSurface() => refreshSurface = true;

    public void End(Game game)
    {
        if (previousTargets is null)
            return;

        var device = game.GraphicsDevice;
        var blend = device.BlendState;
        var depth = device.DepthStencilState;
        var rasterizer = device.RasterizerState;
        var sampler = device.SamplerStates[0];
        try
        {
#if ILOMILO_QUEST
            while (uiBindings.Count != 0)
                EndUiLayer();
#endif
            device.SetRenderTargets(previousTargets);
            device.Viewport = viewport;
#if ILOMILO_QUEST
            if (!SkipWindowPresent)
#endif
                DrawWindowFrame();
#if ILOMILO_QUEST
            var ui = new Vector4(canvas.UiOrigin.X / canvas.Width, canvas.UiOrigin.Y / canvas.Height,
                GameCanvas.OriginalWidth / (float)canvas.Width, GameCanvas.OriginalHeight / (float)canvas.Height);
            EndImmersiveDraw?.Invoke(new(target!, usedMenu ? menuLayer : null, ui, drawingSplash));
#endif
            if (Probing && seenEffects.Count != 0)
            {
                using var stream = File.Create(probeOutput + ".png");
                target!.SaveAsPng(stream, target.Width, target.Height);
                File.WriteAllLines(probeOutput + ".txt", [
                    $"Game surface {target.Width}×{target.Height}",
                    $"Presentation viewport {viewport.Width}×{viewport.Height}",
                    FormattableString.Invariant($"Frame time {game.TargetElapsedTime.TotalMilliseconds:F3} ms"),
                    $"Updates during the captured draw {updateCount() - updatesBeforeDraw}",
                    $"World view reached {string.Join(", ", seenEffects.Order(StringComparer.Ordinal))}"
                ]);
                captured = true;
            }
        }
        finally
        {
            device.BlendState = blend;
            device.DepthStencilState = depth;
            device.RasterizerState = rasterizer;
            device.SamplerStates[0] = sampler;
            device.ScissorRectangle = scissor;
            previousTargets = null;
        }
    }

    private void DrawWindowFrame()
    {
        var batch = presenter!;
        var scene = target!;
        batch.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.LinearClamp);
        batch.Draw(scene, new Rectangle(0, 0, viewport.Width, viewport.Height), Color.White);
        if (OperatingSystem.IsAndroid() && drawingSplash && scene.Width == viewport.Width && scene.Height == viewport.Height)
            PresentSplashMargins(batch, scene);
        batch.End();
#if ILOMILO_QUEST
        if (usedMenu)
        {
            batch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.LinearClamp);
            batch.Draw(menuLayer!, Vector2.Zero, Color.White);
            batch.End();
        }
#endif
    }

    private void PresentSplashMargins(SpriteBatch batch, RenderTarget2D frame)
    {
        var width = frame.Width;
        var height = frame.Height;
        var x = (int)MathF.Ceiling(canvas.UiOrigin.X * renderScale.X);
        var y = (int)MathF.Ceiling(canvas.UiOrigin.Y * renderScale.Y);
        // Extend the rendered splash background so the margins also follow its fades.
        var corner = new Rectangle(Math.Min(x + 2, width - 1), Math.Min(y + 2, height - 1), 1, 1);
        if (x > 0)
        {
            batch.Draw(frame, new Rectangle(0, 0, x, height), corner, Color.White);
            batch.Draw(frame, new Rectangle(width - x, 0, x, height), corner, Color.White);
        }
        if (y > 0)
        {
            batch.Draw(frame, new Rectangle(x, 0, width - 2 * x, y), corner, Color.White);
            batch.Draw(frame, new Rectangle(x, height - y, width - 2 * x, y), corner, Color.White);
        }
    }

    public void Dispose()
    {
#if ILOMILO_QUEST
        menuLayer?.Dispose();
        hiddenUiLayer?.Dispose();
#endif
        presenter?.Dispose();
        target?.Dispose();
    }
}
