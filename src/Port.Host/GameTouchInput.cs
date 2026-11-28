using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Host;

internal sealed class GameTouchInput
{
    private readonly HashSet<int> active = [];
    private readonly List<int> cancelledMenuTouches = [];
    private int? screen;

    public bool Cancel(int? currentScreen)
    {
        var hadTouches = active.Count > 0;
        // The original menu releases capture by touch ID and checks the release position for activation.
        if (screen == currentScreen && currentScreen is 7 or 12)
            cancelledMenuTouches.AddRange(active);
        active.Clear();
        return hadTouches;
    }

    public TouchCollection Map(TouchCollection touches, int? currentScreen, Func<Vector2, Vector2> toDisplay,
        Rectangle safeArea, Func<Vector2, Vector2> toGame)
    {
        if (screen != currentScreen)
        {
            active.Clear();
            cancelledMenuTouches.Clear();
            screen = currentScreen;
        }
        if (touches.Count == 0 && cancelledMenuTouches.Count == 0)
        {
            active.Clear();
            return touches;
        }

        var mapped = new List<TouchLocation>(touches.Count + cancelledMenuTouches.Count);
        foreach (var id in cancelledMenuTouches)
            mapped.Add(new TouchLocation(id, TouchLocationState.Released, new Vector2(-4096)));
        cancelledMenuTouches.Clear();

        foreach (var touch in touches)
        {
            var display = toDisplay(touch.Position);
            if (touch.State == TouchLocationState.Pressed &&
                display.X >= safeArea.Left && display.X < safeArea.Right &&
                display.Y >= safeArea.Top && display.Y < safeArea.Bottom)
                active.Add(touch.Id);
            if (!active.Contains(touch.Id))
                continue;

            var position = toGame(display);
            mapped.Add(touch.TryGetPreviousLocation(out var previous)
                ? new TouchLocation(touch.Id, touch.State, position, previous.State, toGame(toDisplay(previous.Position)))
                : new TouchLocation(touch.Id, touch.State, position));
            if (touch.State is TouchLocationState.Released or TouchLocationState.Invalid)
                active.Remove(touch.Id);
        }
        return new TouchCollection(mapped.ToArray());
    }
}
