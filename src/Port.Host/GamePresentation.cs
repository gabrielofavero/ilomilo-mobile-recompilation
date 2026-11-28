using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Host;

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
    private Vector2 presentationOrigin;
    private float presentationScale;
    private Rectangle scissor;
    private RenderTargetBinding[]? previousTargets;
    private bool captured;
    private int updatesBeforeDraw;
    private bool drawingStartup;
    private TimeSpan? originalFrameTime;
    private bool refreshSurface;

    private bool Probing => probeOutput is not null && !captured;

    public void Begin(Game game)
    {
        if (!scaleToDisplay && !Probing)
            return;

        var currentScreen = screen?.Invoke();
        drawingStartup = currentScreen is >= 3 and <= TitleScreen;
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
                log($"Viewport {display.Width}x{display.Height}, safe area {safe}, game surface {canvas.Width}x{canvas.Height}.");
        }
        viewport = display;
        scissor = device.ScissorRectangle;
        previousTargets = device.GetRenderTargets();
        var width = canvas.Width;
        var height = canvas.Height;
        if (refreshSurface || target is null || target.GraphicsDevice != device ||
            target.Width != width || target.Height != height)
        {
            target?.Dispose();
            if (refreshSurface || presenter?.GraphicsDevice != device)
            {
                presenter?.Dispose();
                presenter = null;
            }
            target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color,
                device.PresentationParameters.DepthStencilFormat, 0, RenderTargetUsage.PreserveContents);
            refreshSurface = false;
        }
        presenter ??= new SpriteBatch(device);
        presentationScale = canvas.PresentationScale(viewport.Width, viewport.Height);
        presentationOrigin = new Vector2((viewport.Width - width * presentationScale) / 2,
            (viewport.Height - height * presentationScale) / 2);
        device.SetRenderTarget(target);
    }

    public RenderTarget2D? Target() => previousTargets is null ? null : target;

    public Matrix WorldView(Effect effect, Matrix view)
    {
        if (Environment.CurrentManagedThreadId != gameThread || previousTargets is null || !Probing)
            return view;
        seenEffects.Add(effect.GetType().Name);
        return view * Matrix.CreateTranslation(0.06f, 0, 0);
    }

    public Matrix ExpandWorldProjection(Matrix projection) => canvas.ExpandProjection(projection);

    public Vector2 SplashPadding() => drawingStartup && previousTargets is not null ? canvas.UiOrigin : Vector2.Zero;

    // A clipped UI pass supplies its own local sprite coordinates.
    public Matrix? SpriteTransform(Viewport current) =>
        previousTargets is not null && current.X == 0 && current.Y == 0 &&
        current.Width == canvas.Width && current.Height == canvas.Height
            ? Matrix.CreateTranslation(canvas.UiOrigin.X, canvas.UiOrigin.Y, 0)
            : null;

    public Viewport OffsetUiViewport(Viewport current)
    {
        if (previousTargets is not null)
        {
            current.X += (int)MathF.Round(canvas.UiOrigin.X);
            current.Y += (int)MathF.Round(canvas.UiOrigin.Y);
        }
        return current;
    }

    public TouchCollection MapTouches(TouchCollection touches)
    {
        if (presentationScale <= 0 || TouchPanel.DisplayWidth <= 0 || TouchPanel.DisplayHeight <= 0)
            return new TouchCollection([]);

        var displayRatio = new Vector2(viewport.Width / (float)TouchPanel.DisplayWidth,
            viewport.Height / (float)TouchPanel.DisplayHeight);
        return touchInput.Map(touches, screen?.Invoke(), position => position * displayRatio, safeArea,
            position => (position - presentationOrigin) / presentationScale - canvas.UiOrigin);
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
            device.SetRenderTargets(previousTargets);
            device.Viewport = viewport;
            presenter!.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.LinearClamp);
            presenter.Draw(target!, presentationOrigin, null, Color.White, 0, Vector2.Zero,
                presentationScale, SpriteEffects.None, 0);
            presenter.End();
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

    public void Dispose()
    {
        presenter?.Dispose();
        target?.Dispose();
    }
}
