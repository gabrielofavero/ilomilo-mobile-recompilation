using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Host;

internal sealed class CameraSwipe(Vector2 size)
{
    private const int TouchId = 4100;
    private const float DeflectionThreshold = 0.45f;
    private const float SwipeExtent = 0.28f;
    private static readonly Vector2 Center = new(0.5f);
    private Vector2? position;
    private bool horizontal;

    public TouchCollection Read(Vector2 stick)
    {
        if (position is not { } previous)
        {
            if (!IsDeflected(stick))
                return new TouchCollection([]);
            // Start between the original touch buttons and lock the gesture to one axis.
            horizontal = MathF.Abs(stick.X) >= MathF.Abs(stick.Y);
            position = Center;
            return new TouchCollection([new TouchLocation(TouchId, TouchLocationState.Pressed, Center * size)]);
        }

        var offset = horizontal ? stick.X : -stick.Y;
        if (MathF.Abs(offset) < DeflectionThreshold)
        {
            position = null;
            return new TouchCollection([new TouchLocation(TouchId, TouchLocationState.Released, previous * size)]);
        }

        var point = Center + (horizontal ? Vector2.UnitX : Vector2.UnitY) * (offset * SwipeExtent);
        position = point;
        return new TouchCollection([new TouchLocation(TouchId, TouchLocationState.Moved, point * size)]);
    }

    public bool Cancel()
    {
        var wasActive = position.HasValue;
        position = null;
        return wasActive;
    }

    public static bool IsDeflected(Vector2 stick) =>
        MathF.Max(MathF.Abs(stick.X), MathF.Abs(stick.Y)) >= DeflectionThreshold;
}
