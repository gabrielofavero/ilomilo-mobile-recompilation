using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.AndroidPlayer.Quest;

internal sealed class QuestPointer
{
    private const int FirstTouchId = 4096;
    private static readonly Vector2 OutsideScreen = new(-1);
    private readonly Queue<TouchLocation> transitions = new();
    private readonly bool[] down = new bool[2];
    private int captured = -1;
    private bool armed;
    private Vector2 position;
    private TouchLocation? previous;

    public void Sample(float leftTrigger, Vector2? leftPoint, float rightTrigger, Vector2? rightPoint)
    {
        var leftPress = UpdateTrigger(0, leftTrigger);
        var rightPress = UpdateTrigger(1, rightTrigger);
        if (!armed)
        {
            armed = !down[0] && !down[1];
            return;
        }

        if (captured >= 0)
        {
            var point = captured == 0 ? leftPoint : rightPoint;
            position = point ?? OutsideScreen;
            if (!down[captured] || point is null)
            {
                transitions.Enqueue(new TouchLocation(FirstTouchId + captured, TouchLocationState.Released, position));
                captured = -1;
            }
            return;
        }

        if (leftPress && Inside(leftPoint))
            Start(0, leftPoint!.Value);
        else if (rightPress && Inside(rightPoint))
            Start(1, rightPoint!.Value);
    }

    public TouchCollection Read()
    {
        if (!transitions.TryDequeue(out var touch))
        {
            if (captured < 0)
                return new TouchCollection([]);
            touch = new TouchLocation(FirstTouchId + captured, TouchLocationState.Moved, position);
        }
        if (previous is { } prior && prior.Id == touch.Id && touch.State != TouchLocationState.Pressed)
            touch = new TouchLocation(touch.Id, touch.State, touch.Position, prior.State, prior.Position);
        previous = touch.State == TouchLocationState.Released ? null : touch;
        return new TouchCollection([touch]);
    }

    public void Cancel()
    {
        transitions.Clear();
        previous = null;
        captured = -1;
        armed = false;
    }

    private bool UpdateTrigger(int hand, float value)
    {
        var held = down[hand];
        down[hand] = held ? value > 0.35f : value >= 0.55f;
        return !held && down[hand];
    }

    private void Start(int hand, Vector2 at)
    {
        captured = hand;
        position = at;
        transitions.Enqueue(new TouchLocation(FirstTouchId + hand, TouchLocationState.Pressed, at));
    }

    private static bool Inside(Vector2? point) =>
        point is { X: >= 0 and < 1, Y: >= 0 and < 1 };
}
