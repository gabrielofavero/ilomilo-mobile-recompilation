using System.Reflection;
using Microsoft.Xna.Framework;

namespace Port.AndroidPlayer.Quest;

internal sealed class QuestZoom
{
    // The touch build zooms by pinching between these accumulated pinch distances. Zero is the
    // widest camera framing and one is the closest, so the cycle starts fully zoomed out.
    private static readonly float[] Stops = [0f, 0.5f, 1f];
    private readonly FieldInfo zoom;
    private int stop = -1;

    public static int Count => Stops.Length;

    public QuestZoom(Game game)
    {
        var engine = game.GetType().BaseType!;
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
