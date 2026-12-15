using Microsoft.Xna.Framework;

namespace Port.Host;

internal readonly record struct GameDisplayAreas(Rectangle Framing, Rectangle Touch)
{
    public GameDisplayAreas ClipTo(Rectangle bounds) =>
        new(ClipArea(Framing, bounds), ClipArea(Touch, bounds));

    public GameCanvas FitCanvas(Rectangle bounds) => GameCanvas.Fit(bounds.Width, bounds.Height, Framing);

    private static Rectangle ClipArea(Rectangle area, Rectangle bounds)
    {
        var clipped = Rectangle.Intersect(bounds, area);
        // A native layout can briefly report a mismatched size during rotation.
        return clipped.Width > bounds.Width / 2 && clipped.Height > bounds.Height / 2 ? clipped : bounds;
    }
}

internal sealed record GameCanvas(int Width, int Height)
{
    public const int OriginalWidth = 800;
    public const int OriginalHeight = 480;

    public Vector2 UiOrigin => new((Width - OriginalWidth) / 2f, (Height - OriginalHeight) / 2f);

    public static GameCanvas Fit(int displayWidth, int displayHeight, Rectangle? safeArea = null)
    {
        var safeWidth = displayWidth;
        var safeHeight = displayHeight;
        if (safeArea is { } area)
        {
            // Center the UI in a rectangle safe for either landscape orientation.
            safeWidth -= 2 * Math.Max(area.Left, displayWidth - area.Right);
            safeHeight -= 2 * Math.Max(area.Top, displayHeight - area.Bottom);
        }
        var scale = Math.Min(Math.Max(1, safeWidth) / (float)OriginalWidth,
            Math.Max(1, safeHeight) / (float)OriginalHeight);
        return new GameCanvas(
            Math.Max(OriginalWidth, (int)MathF.Round(displayWidth / scale)),
            Math.Max(OriginalHeight, (int)MathF.Round(displayHeight / scale)));
    }

    public Matrix ExpandProjection(Matrix projection)
    {
        projection.M22 *= OriginalHeight / (float)Height;
        // A perspective camera must use the same aspect ratio as the surface that draws it.
        projection.M11 = projection.M34 == -1
            ? projection.M22 * Height / Width
            : projection.M11 * OriginalWidth / Width;
        return projection;
    }

    public float PresentationScale(int displayWidth, int displayHeight) =>
        Math.Max(displayWidth / (float)Width, displayHeight / (float)Height);
}
