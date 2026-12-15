#if (ANDROID || IOS) && !ILOMILO_QUEST
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;

namespace Port.Host;

internal sealed class MobileController(CameraZoom zoom, Action cancelGamePad, Action cancelLevelTouch)
{
    private const float FadeSeconds = 0.2f;
    private const Buttons Directions = Buttons.DPadUp | Buttons.DPadDown | Buttons.DPadLeft | Buttons.DPadRight;
    private static readonly Buttons[] ControllerButtons =
    [
        Buttons.A, Buttons.B, Buttons.X, Buttons.Y, Buttons.Start, Buttons.Back, Buttons.BigButton,
        Buttons.LeftShoulder, Buttons.RightShoulder, Buttons.LeftStick, Buttons.RightStick,
        Buttons.LeftTrigger, Buttons.RightTrigger,
        Buttons.DPadUp, Buttons.DPadDown, Buttons.DPadLeft, Buttons.DPadRight
    ];

    private readonly CameraSwipe camera = new(new Vector2(GameCanvas.OriginalWidth, GameCanvas.OriginalHeight));
    private TouchCollection? pendingTouches;
    private Vector2 cameraStick;
    private Buttons previousButtons, previousMove, previousCamera;
    private bool controllerInUse;

    public float HudOpacity { get; private set; } = 1f;

    public GamePadState Sample(GamePadState state, TouchCollection touches)
    {
        // ProcessInput reads the pad first. Reuse this touch sample when it reads touches.
        pendingTouches = touches;
        var back = state.IsButtonDown(Buttons.Back) ? Buttons.Back : 0;
        var move = StickDirection(state.ThumbSticks.Left);
        var cameraDirection = StickDirection(state.ThumbSticks.Right);
        Buttons buttons = 0;
        if (state.IsConnected)
            foreach (var button in ControllerButtons)
                if (state.IsButtonDown(button))
                    buttons |= button;
        var pressed = buttons & ~previousButtons;

        // A finger already on the screen keeps its gesture. A held controller input alone
        // also cannot take control back from a tap. It takes a new press or stick direction.
        if (!state.IsConnected || touches.Count > 0)
            SwitchToTouch();
        else if (pressed != 0 || (move != 0 && move != previousMove) ||
            (cameraDirection != 0 && cameraDirection != previousCamera))
            controllerInUse = true;

        previousButtons = buttons;
        previousMove = move;
        previousCamera = cameraDirection;
        if (!controllerInUse)
            return back == 0 ? default : PadWithButtons(back);

        if ((pressed & Buttons.Y) != 0)
            zoom.Cycle();
        cameraStick = state.ThumbSticks.Right;
        var movement = move != 0 ? move : buttons & Directions;
        return PadWithButtons(back | movement | (buttons & (Buttons.A | Buttons.X)));
    }

    public TouchCollection ReadTouches()
    {
        var touches = pendingTouches;
        pendingTouches = null;
        return touches ?? TouchPanel.GetState();
    }

    public TouchCollection MapCamera(TouchCollection touches) =>
        controllerInUse ? camera.Read(cameraStick) : touches;

    public void Advance(TimeSpan elapsed, bool gameplay)
    {
        if (!gameplay)
        {
            Reset();
            return;
        }
        var step = (float)(elapsed.TotalSeconds / FadeSeconds);
        HudOpacity = MathHelper.Clamp(HudOpacity + (controllerInUse ? -step : step), 0f, 1f);
    }

    public void Reset()
    {
        SwitchToTouch();
        previousButtons = previousMove = previousCamera = 0;
        pendingTouches = null;
        HudOpacity = 1f;
    }

    private void SwitchToTouch()
    {
        if (!controllerInUse)
            return;
        controllerInUse = false;
        cancelGamePad();
        if (camera.Cancel())
            cancelLevelTouch();
    }

    private static Buttons StickDirection(Vector2 stick)
    {
        if (!CameraSwipe.IsDeflected(stick))
            return 0;
        if (MathF.Abs(stick.X) >= MathF.Abs(stick.Y))
            return stick.X > 0 ? Buttons.DPadRight : Buttons.DPadLeft;
        return stick.Y > 0 ? Buttons.DPadUp : Buttons.DPadDown;
    }

    private static GamePadState PadWithButtons(Buttons buttons) =>
        new(Vector2.Zero, Vector2.Zero, 0, 0, buttons);
}
#endif
