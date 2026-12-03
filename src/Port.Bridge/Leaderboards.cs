using System.Collections.ObjectModel;
using Port.Bridge;

namespace Microsoft.Xna.Framework.GamerServices;

public enum LeaderboardKey
{
    Unknown
}

public readonly struct LeaderboardIdentity
{
    private LeaderboardIdentity(LeaderboardKey key, int gameMode) => (Key, GameMode) = (key, gameMode);

    public LeaderboardKey Key { get; }
    public int GameMode { get; }

    public static LeaderboardIdentity Create(LeaderboardKey key, int gameMode) => new(key, gameMode);
}

public sealed class PropertyDictionary
{
    private readonly Dictionary<string, object> values = new(StringComparer.Ordinal);

    internal PropertyDictionary() { }

    public object this[string key] => values[key];
    public void SetValue(string key, long value) => values[key] = value;
}

public sealed class LeaderboardEntry
{
    internal LeaderboardEntry(Gamer gamer) => Gamer = gamer;

    public Gamer Gamer { get; }
    public PropertyDictionary Columns { get; } = new();
    public long Rating { private get; set; }
}

public sealed class LeaderboardWriter
{
    internal LeaderboardWriter() { }

    public LeaderboardEntry GetLeaderboard(LeaderboardIdentity identity) =>
        throw OfflineGamerServices.Remote("LeaderboardWriter.GetLeaderboard");
}

public sealed class LeaderboardReader
{
    private readonly BridgeSession session;
    private readonly LeaderboardEntry? entry;
    private readonly int pageSize;
    private readonly object? context;

    private LeaderboardReader(BridgeSession session, LeaderboardEntry? entry, int pageStart, int pageSize, object? context)
    {
        this.session = session;
        this.entry = entry;
        this.pageSize = pageSize;
        this.context = context;
        PageStart = pageStart;
        Entries = pageStart == 0 && entry is not null ? Array.AsReadOnly(new[] { entry }) :
            Array.AsReadOnly(Array.Empty<LeaderboardEntry>());
    }

    public ReadOnlyCollection<LeaderboardEntry> Entries { get; }
    public int PageStart { get; }
    public int TotalLeaderboardSize => entry is null ? 0 : 1;

    public static IAsyncResult BeginRead(LeaderboardIdentity identity, Gamer? pivotGamer, int pageSize,
        AsyncCallback? callback, object? state) => BeginRead(identity, 0, pageSize, callback, state);

    public static IAsyncResult BeginRead(LeaderboardIdentity identity, IEnumerable<Gamer>? gamers, Gamer? pivotGamer,
        int pageSize, AsyncCallback? callback, object? state) => BeginRead(identity, 0, pageSize, callback, state);

    public static IAsyncResult BeginRead(LeaderboardIdentity identity, int pageStart, int pageSize,
        AsyncCallback? callback, object? state)
    {
        if (BridgeSession.Active is not { ReadLocalLeaderboardScore: { } readScore } session)
            throw OfflineGamerServices.Remote("LeaderboardReader.BeginRead");
        session.CheckGameThread();
        ArgumentOutOfRangeException.ThrowIfNegative(pageStart);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);

        LeaderboardEntry? entry = null;
        if (readScore(identity.GameMode) is long score && score > 0)
        {
            entry = new LeaderboardEntry(new Gamer("Player")) { Rating = score };
            entry.Columns.SetValue("BestScore", score);
        }
        return new LeaderboardReader(session, entry, pageStart, pageSize, state).Complete(callback);
    }

    public static LeaderboardReader EndRead(IAsyncResult result) => result is Task<LeaderboardReader> read
        ? read.GetAwaiter().GetResult()
        : throw new ArgumentException("Expected a local leaderboard read result.", nameof(result));

    public IAsyncResult BeginPageUp(AsyncCallback? callback, object? state) =>
        new LeaderboardReader(session, entry, Math.Max(0, PageStart - pageSize), pageSize, state ?? context).Complete(callback);

    public IAsyncResult BeginPageDown(AsyncCallback? callback, object? state) =>
        new LeaderboardReader(session, entry, (int)Math.Min(int.MaxValue, (long)PageStart + pageSize), pageSize, state ?? context)
            .Complete(callback);

    private IAsyncResult Complete(AsyncCallback? callback)
    {
        var result = new TaskCompletionSource<LeaderboardReader>(context, TaskCreationOptions.RunContinuationsAsynchronously);
        result.SetResult(this);
        // The original paging request sets its loading state after BeginPage returns.
        if (callback is not null)
            session.QueueLeaderboardCallback(() => callback(result.Task));
        return result.Task;
    }
}
