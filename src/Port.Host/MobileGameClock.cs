using Microsoft.Xna.Framework;

namespace Port.Host;

internal sealed class MobileGameClock(Func<TimeSpan> targetElapsedTime, TimeSpan maxElapsedTime, Action<GameTime> update)
{
    private readonly GameTime simulation = new();
    private TimeSpan pending;
    private TimeSpan simulatedSinceDraw;
    private int reset;

    public void Advance(GameTime frame)
    {
        if (Interlocked.Exchange(ref reset, 0) != 0)
        {
            pending = TimeSpan.Zero;
            simulatedSinceDraw = TimeSpan.Zero;
        }
        else
            pending += frame.ElapsedGameTime;
        if (pending > maxElapsedTime)
            pending = maxElapsedTime;

        // The original draw expects one update before its first frame. After that, consume
        // only complete steps and let the engine change its interval as it moves between screens.
        var step = targetElapsedTime();
        if (simulation.TotalGameTime == TimeSpan.Zero && pending < step)
            pending = step;
        var totalBeforeUpdate = simulation.TotalGameTime;
        while (pending >= step)
        {
            pending -= step;
            simulation.ElapsedGameTime = step;
            simulation.TotalGameTime += step;
            update(simulation);
            step = targetElapsedTime();
        }
        simulatedSinceDraw += simulation.TotalGameTime - totalBeforeUpdate;
    }

    public void BeginDraw()
    {
        // Scene and tutorial fades also advance during Draw.
        simulation.ElapsedGameTime = simulatedSinceDraw;
        simulatedSinceDraw = TimeSpan.Zero;
    }

    public void ResetElapsedTime() => Interlocked.Exchange(ref reset, 1);
}
