using System.Reflection;

namespace Port.Host;

internal sealed class CameraZoom
{
#if ILOMILO_QUEST
    private const float ClosestStop = 0.9f;
#else
    private const float ClosestStop = 1f;
#endif

    // The touch build zooms by pinching between these accumulated pinch distances. Zero is the
    // widest camera framing, so the cycle starts fully zoomed out.
    private static readonly float[] Stops = [0f, 0.5f, ClosestStop];
    private readonly FieldInfo zoom;
    private int stop = -1;

    public static int Count => Stops.Length;

    public CameraZoom(Type engine)
    {
        var touch = engine.Assembly.GetType("a.bt") ?? throw new MissingMemberException(engine.FullName, "a.bt");
        zoom = touch.GetField("i", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(touch.FullName, "i");
        if (zoom.FieldType != typeof(float))
            throw new MissingFieldException(touch.FullName, "i");
    }

    public int Cycle()
    {
        stop = (stop + 1) % Stops.Length;
        zoom.SetValue(null, Stops[stop]);
        return stop;
    }
}
