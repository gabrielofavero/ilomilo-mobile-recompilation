using System.Diagnostics;

namespace Port.Host;

internal sealed class MobileFrameRate(int? savedLimit, Action<int>? save)
{
    public const int DefaultLimit = 0;
    private static readonly int[] Limits = [30, 60, 120, 0];
    public int Limit { get; private set; } = savedLimit is { } saved && Limits.Contains(saved) ? saved : DefaultLimit;
    public event Action<int>? Changed;

    public void Cycle()
    {
        Limit = Limits[(Array.IndexOf(Limits, Limit) + 1) % Limits.Length];
        save?.Invoke(Limit);
        Changed?.Invoke(Limit);
    }
}

internal sealed class MobileFramePacer
{
    private int previousLimit;
    private long deadline;

    public bool Wait(int limit)
    {
        var now = Stopwatch.GetTimestamp();
        if (limit != previousLimit)
        {
            previousLimit = limit;
            deadline = now;
        }
        if (limit == 0)
            return true;

        var period = Stopwatch.Frequency / limit;
        while (now < deadline)
        {
            if (deadline - now > Stopwatch.Frequency / 500)
                Thread.Sleep(1);
            else
                Thread.Yield();
            now = Stopwatch.GetTimestamp();
        }
        deadline = now - deadline >= period ? now + period : deadline + period;
        return true;
    }
}
