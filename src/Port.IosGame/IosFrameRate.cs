using System.Reflection;
using CoreAnimation;
using Microsoft.Xna.Framework;
using Port.Host;
using UIKit;

namespace Port.IosGame;

internal sealed class IosFrameRate
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly object platform;
    private readonly FieldInfo displayLink;
    private readonly UIWindow window;
    private readonly MobileFrameRate frameRate;
    private CADisplayLink? lastLink;
    private float lastRate;

    public IosFrameRate(Game game, UIWindow window, MobileFrameRate frameRate)
    {
        this.window = window;
        this.frameRate = frameRate;
        platform = typeof(Game).GetField("Platform", PrivateInstance)?.GetValue(game)
            ?? throw new MissingFieldException(typeof(Game).FullName, "Platform");
        displayLink = platform.GetType().GetField("_displayLink", PrivateInstance)
            ?? throw new MissingFieldException(platform.GetType().FullName, "_displayLink");
    }

    public bool Apply()
    {
        if (displayLink.GetValue(platform) is not CADisplayLink link)
            return true;
        var maximum = (float)(window.WindowScene?.Screen.MaximumFramesPerSecond ?? 60);
        var rate = frameRate.Limit == 0 ? maximum : Math.Min(frameRate.Limit, maximum);
        // MonoGame replaces its display link when the engine changes simulation intervals.
        if (link != lastLink || rate != lastRate)
        {
            link.PreferredFrameRateRange = CAFrameRateRange.Create(Math.Min(30, rate), rate, rate);
            lastLink = link;
            lastRate = rate;
        }
        return true;
    }
}
