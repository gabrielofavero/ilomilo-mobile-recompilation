using System.Collections.ObjectModel;
using Port.Bridge;

namespace Microsoft.Xna.Framework.GamerServices;

internal static class OfflineGamerServices
{
    internal static PlatformNotSupportedException Remote(string member) =>
        Unavailable.Service(member, "The compatibility host runs offline and has no Xbox network session.");
}

public sealed class GamerServicesComponent : GameComponent
{
    public GamerServicesComponent(Game game) : base(game) { }
}

public sealed class GameUpdateRequiredException : Exception
{
    public GameUpdateRequiredException() { }
}

public class Gamer
{
    private readonly string? localName;

    internal Gamer() { }
    internal Gamer(string localName) => this.localName = localName;

    internal bool IsLocal => localName is not null;
    public string Gamertag => localName ?? throw OfflineGamerServices.Remote("Gamer.Gamertag");
    public LeaderboardWriter LeaderboardWriter => throw OfflineGamerServices.Remote("Gamer.LeaderboardWriter");
}

public sealed class SignedInGamer : Gamer
{
    private SignedInGamer() { }

    // The offline provider has no accounts and never publishes a sign-in.
    public static event EventHandler<SignedInEventArgs> SignedIn
    {
        add { }
        remove { }
    }

    public PlayerIndex PlayerIndex => throw OfflineGamerServices.Remote("SignedInGamer.PlayerIndex");
    public IAsyncResult BeginGetAchievements(AsyncCallback callback, object state) =>
        throw OfflineGamerServices.Remote("SignedInGamer.BeginGetAchievements");
    public AchievementCollection EndGetAchievements(IAsyncResult result) =>
        throw OfflineGamerServices.Remote("SignedInGamer.EndGetAchievements");
    public IAsyncResult BeginAwardAchievement(string key, AsyncCallback callback, object state) =>
        throw OfflineGamerServices.Remote("SignedInGamer.BeginAwardAchievement");
    public void EndAwardAchievement(IAsyncResult result) =>
        throw OfflineGamerServices.Remote("SignedInGamer.EndAwardAchievement");
}

public sealed class SignedInEventArgs : EventArgs
{
    internal SignedInEventArgs(SignedInGamer gamer) => Gamer = gamer;
    public SignedInGamer Gamer { get; }
}

public sealed class SignedOutEventArgs : EventArgs
{
    internal SignedOutEventArgs(SignedInGamer gamer) => Gamer = gamer;
    public SignedInGamer Gamer { get; }
}

public sealed class Achievement
{
    internal Achievement(string key, bool isEarned) => (Key, IsEarned) = (key, isEarned);
    public string Key { get; }
    public bool IsEarned { get; }
}

public sealed class AchievementCollection
{
    private readonly ReadOnlyCollection<Achievement> achievements;

    internal AchievementCollection(Achievement[] achievements) => this.achievements = Array.AsReadOnly(achievements);

    public int Count => achievements.Count;
    public Achievement this[int index] => achievements[index];
}

public enum MessageBoxIcon
{
    None
}

public static class Guide
{
    public static bool IsTrialMode => BridgeSession.Current.SimulateTrialMode ||
        (BridgeSession.Current.OfflineTrial ??
            throw Unavailable.Service("Guide.IsTrialMode", "No offline edition is configured by this host."));

    public static bool SimulateTrialMode
    {
        set => BridgeSession.Current.SimulateTrialMode = value;
    }

    // This host exposes no system Guide overlay.
    public static bool IsVisible => false;

    public static IAsyncResult BeginShowMessageBox(string title, string text, IEnumerable<string> buttons,
        int focusButton, MessageBoxIcon icon, AsyncCallback callback, object state) =>
        throw Unavailable.Service("Guide.BeginShowMessageBox", "The host has no native Guide dialog adapter.");
    public static int? EndShowMessageBox(IAsyncResult result) =>
        throw Unavailable.Service("Guide.EndShowMessageBox", "The host has no native Guide dialog adapter.");
    public static void ShowMarketplace(PlayerIndex player) =>
        throw OfflineGamerServices.Remote("Guide.ShowMarketplace");
    public static void ShowGamerCard(PlayerIndex player, Gamer gamer)
    {
        if (gamer?.IsLocal != true)
            throw OfflineGamerServices.Remote("Guide.ShowGamerCard");
    }
}
