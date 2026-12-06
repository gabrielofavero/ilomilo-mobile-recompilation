#if IOS
using System.Reflection;
using OpenGLES;
#endif
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Host;

#if ILOMILO_QUEST
internal readonly record struct ImmersiveFrame(RenderTarget2D Scene, RenderTarget2D? Menu,
    RenderTarget2D? Hud, Vector4 UiRegion, bool Splash);
#endif

internal sealed class GamePresentation(bool scaleToDisplay, string? probeOutput, Func<int> updateCount,
    Func<int>? screen, Func<Game, Viewport, Rectangle>? readSafeArea, Action<int?> cancelOriginalTouches,
    Action<string> log) : IDisposable
{
    public const int TitleScreen = 6;
    private const int ResumeLevelLoadingScreen = 2;
    private const int MenuLoadingScreen = 7;
    private const int LevelLoadingScreen = 8;
    private const int FinishLoadingScreen = 9;
    private static readonly TimeSpan TransitionFrameTime = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);
    private volatile GameCanvas canvas = new(GameCanvas.OriginalWidth, GameCanvas.OriginalHeight);
    private readonly int gameThread = Environment.CurrentManagedThreadId;
    private readonly HashSet<string> seenEffects = new(StringComparer.Ordinal);
    private readonly GameTouchInput touchInput = new();
    private RenderTarget2D? target;
    private SpriteBatch? presenter;
    private Viewport viewport;
    private Rectangle safeArea;
    private Vector2 renderScale = Vector2.One;
    private Rectangle scissor;
    private RenderTargetBinding[]? previousTargets;
    private bool captured;
    private int updatesBeforeDraw;
    private bool drawingStartup;
    private bool drawingSplash;
    private TimeSpan? originalFrameTime;
    private bool refreshSurface;
#if ILOMILO_QUEST
    private readonly Stack<UiBinding> uiBindings = new();
    private RenderTarget2D? menuLayer, hudLayer;
    private bool usedMenu, usedHud;
    private int immersiveScreen;

    private readonly record struct UiBinding(RenderTargetBinding[]? Targets, Viewport Viewport, Rectangle Scissor);
#endif

    private bool Probing => probeOutput is not null && !captured;

    public void Begin(Game game)
    {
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
        var safe = Rectangle.Intersect(bounds, readSafeArea?.Invoke(game, display) ?? bounds);
        if (safe.Width <= bounds.Width / 2 || safe.Height <= bounds.Height / 2)
            safe = bounds; // UIKit can report a transient layout while its view is rotating.
        if (safe != safeArea || display.Bounds != viewport.Bounds)
        {
            CancelTouches();
            canvas = scaleToDisplay ? GameCanvas.Fit(display.Width, display.Height, safe) : new(display.Width, display.Height);
            safeArea = safe;
            if (scaleToDisplay)
                log($"Viewport {display.Width}x{display.Height}, safe area {safe}, game surface {display.Width}x{display.Height}.");
        }
        viewport = display;
        scissor = device.ScissorRectangle;
        previousTargets = device.GetRenderTargets();
        var width = display.Width;
        var height = display.Height;
        renderScale = new Vector2(width / (float)canvas.Width, height / (float)canvas.Height);
        if (refreshSurface || target is null || target.GraphicsDevice != device ||
            target.Width != width || target.Height != height)
        {
#if ILOMILO_QUEST
            menuLayer?.Dispose();
            hudLayer?.Dispose();
            menuLayer = hudLayer = null;
#endif
            target?.Dispose();
            if (refreshSurface || presenter?.GraphicsDevice != device)
            {
                presenter?.Dispose();
                presenter = null;
            }
            // The hidden-character pass tests the stencil written by visible character geometry.
#if IOS
            EnablePackedDepthStencil(device);
#endif
            target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color,
                DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
            refreshSurface = false;
        }
        presenter ??= new SpriteBatch(device);
        device.SetRenderTarget(target);
        device.Clear(ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1f, 0);
#if ILOMILO_QUEST
        usedMenu = usedHud = false;
        immersiveScreen = currentScreen ?? 0;
        BeginImmersiveDraw?.Invoke();
#endif
    }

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
    public Action? BeginImmersiveDraw { get; set; }
    public Action<ImmersiveFrame>? EndImmersiveDraw { get; set; }
    public Func<TouchCollection>? ReadImmersiveTouches { get; set; }
    public bool UsesHudPointer => immersiveScreen == 11;
    public bool IsSplash => drawingSplash;

    public void BeginUiLayer(bool fixedMenu)
    {
        if (BeginImmersiveDraw is null || previousTargets is null || target is null)
            return;
        var device = target.GraphicsDevice;
        var menu = fixedMenu || immersiveScreen is not (11 or 12);
        ref var layer = ref (menu ? ref menuLayer : ref hudLayer);
        ref var used = ref (menu ? ref usedMenu : ref usedHud);
        layer ??= new RenderTarget2D(device, target.Width, target.Height, false,
            SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);
        var saved = device.GetRenderTargets();
        if (saved.Length == 1 && ReferenceEquals(saved[0].RenderTarget, layer))
        {
            uiBindings.Push(default);
            return;
        }
        var binding = new UiBinding(saved, device.Viewport, device.ScissorRectangle);
        uiBindings.Push(binding);
        device.SetRenderTarget(layer);
        if (!used)
        {
            device.Clear(Color.Transparent);
            used = true;
        }
        // The game binds its sprite transform before some nested pause-menu calls.
        // Matching the scene viewport keeps those commands in their original coordinates.
        device.Viewport = binding.Viewport;
        device.ScissorRectangle = binding.Scissor;
    }

    public void EndUiLayer()
    {
        if (!uiBindings.TryPop(out var binding) || binding.Targets is null)
            return;
        var device = target!.GraphicsDevice;
        device.SetRenderTargets(binding.Targets);
        device.Viewport = binding.Viewport;
        device.ScissorRectangle = binding.Scissor;
    }
#endif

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
        var fullTarget = current.X == 0 && current.Y == 0 &&
            current.Width == target.Width && current.Height == target.Height;
        var scale = Matrix.CreateScale(renderScale.X, renderScale.Y, 1);
        // A clipped UI pass supplies its own local sprite coordinates.
        return fullTarget ? Matrix.CreateTranslation(canvas.UiOrigin.X, canvas.UiOrigin.Y, 0) * scale
            : scale;
    }

    public Viewport OffsetUiViewport(Viewport current)
    {
        if (previousTargets is not null)
        {
            current.X = (int)MathF.Round((current.X + canvas.UiOrigin.X) * renderScale.X);
            current.Y = (int)MathF.Round((current.Y + canvas.UiOrigin.Y) * renderScale.Y);
            current.Width = (int)MathF.Round(current.Width * renderScale.X);
            current.Height = (int)MathF.Round(current.Height * renderScale.Y);
        }
        return current;
    }

    public TouchCollection MapTouches(TouchCollection touches)
    {
#if ILOMILO_QUEST
        if (ReadImmersiveTouches is { } read)
        {
            var size = new Vector2(GameCanvas.OriginalWidth, GameCanvas.OriginalHeight);
            return touchInput.Map(read(), screen?.Invoke(),
                position => position * size, new Rectangle(0, 0, GameCanvas.OriginalWidth, GameCanvas.OriginalHeight),
                position => position);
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
            presenter!.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.LinearClamp);
            presenter.Draw(target!, Vector2.Zero, Color.White);
            if (OperatingSystem.IsAndroid() && drawingSplash)
                PresentSplashMargins(presenter, target!);
            presenter.End();
#if ILOMILO_QUEST
            if (usedMenu || usedHud)
            {
                presenter.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.LinearClamp);
                if (usedHud)
                    presenter.Draw(hudLayer!, Vector2.Zero, Color.White);
                if (usedMenu)
                    presenter.Draw(menuLayer!, Vector2.Zero, Color.White);
                presenter.End();
            }
            var ui = new Vector4(canvas.UiOrigin.X / canvas.Width, canvas.UiOrigin.Y / canvas.Height,
                GameCanvas.OriginalWidth / (float)canvas.Width, GameCanvas.OriginalHeight / (float)canvas.Height);
            EndImmersiveDraw?.Invoke(new(target!, usedMenu ? menuLayer : null, usedHud ? hudLayer : null, ui, drawingSplash));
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
        hudLayer?.Dispose();
#endif
        presenter?.Dispose();
        target?.Dispose();
    }
}
