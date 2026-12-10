using System.Diagnostics;

namespace Port.Host;

internal sealed class GameplayFrameRate(string frameSource, Action<string> log)
{
    private static readonly TimeSpan LogInterval = TimeSpan.FromSeconds(5);
    private long? windowStart;
    private int frames;

    public void Record(bool gameplay, bool rendered)
    {
        if (!gameplay)
        {
            Reset();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (windowStart is not { } start)
        {
            windowStart = now;
            return;
        }
        if (rendered)
            frames++;
        var elapsed = Stopwatch.GetElapsedTime(start, now);
        if (elapsed < LogInterval)
            return;

        log(FormattableString.Invariant(
            $"Gameplay average FPS: {frames / elapsed.TotalSeconds:F1} ({frames} {frameSource} in {elapsed.TotalSeconds:F2} s)."));
        windowStart = now;
        frames = 0;
    }

    public void Reset()
    {
        windowStart = null;
        frames = 0;
    }
}
