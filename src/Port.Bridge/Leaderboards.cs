using System.Collections.ObjectModel;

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
    private LeaderboardReader() { }

    public ReadOnlyCollection<LeaderboardEntry> Entries => throw OfflineGamerServices.Remote("LeaderboardReader.Entries");
    public int PageStart => throw OfflineGamerServices.Remote("LeaderboardReader.PageStart");
    public int TotalLeaderboardSize => throw OfflineGamerServices.Remote("LeaderboardReader.TotalLeaderboardSize");

    public static IAsyncResult BeginRead(LeaderboardIdentity identity, Gamer pivotGamer, int pageSize,
        AsyncCallback callback, object state) => throw OfflineGamerServices.Remote("LeaderboardReader.BeginRead");

    public static IAsyncResult BeginRead(LeaderboardIdentity identity, IEnumerable<Gamer> gamers, Gamer pivotGamer,
        int pageSize, AsyncCallback callback, object state) => throw OfflineGamerServices.Remote("LeaderboardReader.BeginRead");

    public static IAsyncResult BeginRead(LeaderboardIdentity identity, int pageStart, int pageSize,
        AsyncCallback callback, object state) => throw OfflineGamerServices.Remote("LeaderboardReader.BeginRead");

    public static LeaderboardReader EndRead(IAsyncResult result) =>
        throw OfflineGamerServices.Remote("LeaderboardReader.EndRead");
    public IAsyncResult BeginPageUp(AsyncCallback callback, object state) =>
        throw OfflineGamerServices.Remote("LeaderboardReader.BeginPageUp");
    public IAsyncResult BeginPageDown(AsyncCallback callback, object state) =>
        throw OfflineGamerServices.Remote("LeaderboardReader.BeginPageDown");
}
