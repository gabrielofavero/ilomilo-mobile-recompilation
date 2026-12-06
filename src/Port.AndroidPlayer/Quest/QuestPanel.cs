using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace Port.AndroidPlayer.Quest;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct QuestPanel(Quaternion Orientation, Vector3 Position)
{
    public const float Width = 1.6f;
    public const float Height = Width * (480f / 800f);
    private const float Distance = 2.2f;

    public static QuestPanel InFront(Vector3 head, Quaternion rotation)
    {
        var forward = Vector3.Transform(Vector3.Forward, rotation);
        // Keep the panel centered on the gaze while removing head roll.
        var yaw = MathF.Atan2(-forward.X, -forward.Z);
        var horizontal = MathF.Sqrt(forward.X * forward.X + forward.Z * forward.Z);
        if (horizontal < 0.0001f)
        {
            var right = Vector3.Transform(Vector3.Right, rotation);
            yaw = MathF.Atan2(-right.Z, right.X);
        }
        var pitch = MathF.Atan2(forward.Y, horizontal);
        rotation = Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0);
        return new(rotation, head + forward * Distance);
    }

    public (Vector2? Point, float Distance) Intersect(Vector3 origin, Vector3 direction)
    {
        var inverse = Quaternion.Conjugate(Orientation);
        var localOrigin = Vector3.Transform(origin - Position, inverse);
        var localDirection = Vector3.Transform(direction, inverse);
        if (localDirection.Z >= -0.0001f)
            return (null, 6);
        var distance = -localOrigin.Z / localDirection.Z;
        if (distance is <= 0.05f or >= 6)
            return (null, 6);
        var hit = localOrigin + localDirection * distance;
        var point = new Vector2(0.5f + hit.X / Width, 0.5f - hit.Y / Height);
        // Keep the ray long outside the panel while allowing captured drags to leave it.
        return (point, point is { X: >= 0 and <= 1, Y: >= 0 and <= 1 } ? distance : 6);
    }
}
