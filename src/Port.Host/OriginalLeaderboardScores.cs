using System.Reflection;

namespace Port.Host;

internal sealed class OriginalLeaderboardScores
{
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private readonly FieldInfo profile;
    private readonly FieldInfo campaigns;
    private readonly FieldInfo campaignEnd;
    private readonly MethodInfo levelScore;
    private readonly MethodInfo chapterScore;
    private readonly MethodInfo campaignScore;
    private readonly Func<int, int> leaderboardForLevel;

    public OriginalLeaderboardScores(Type engine)
    {
        // These members belong to the verified Windows Phone 1.2.0.0 game.
        profile = FindField(engine, "al", StaticMembers);
        campaigns = FindField(engine, "a", StaticMembers);
        campaignEnd = FindField(campaigns.FieldType.GetElementType()!, "ad", InstanceMembers);
        var scoreByReference = typeof(long).MakeByRefType();
        levelScore = FindMethod(profile.FieldType, "e", InstanceMembers, typeof(uint));
        chapterScore = FindMethod(profile.FieldType, "a", InstanceMembers, typeof(uint), scoreByReference);
        campaignScore = FindMethod(profile.FieldType, "a", InstanceMembers, scoreByReference, typeof(int));
        var levelIndex = engine.Assembly.GetType("a.ap", throwOnError: true)!;
        leaderboardForLevel = FindMethod(levelIndex, "a", StaticMembers, typeof(int)).CreateDelegate<Func<int, int>>();
    }

    public long? Read(int board)
    {
        if (board is < 0 or > 61 || profile.GetValue(null) is not { } savedProfile)
            return null;

        // The aggregate IDs come from the original score submission routine.
        return board switch
        {
            10 => ReadChapter(savedProfile, 0),
            21 => ReadChapter(savedProfile, 1),
            32 => ReadChapter(savedProfile, 2),
            36 => ReadCampaign(savedProfile, 0),
            57 => ReadChapter(savedProfile, 3),
            58 => ReadChapter(savedProfile, 4),
            61 => ReadCampaign(savedProfile, 1),
            _ => ReadLevel(savedProfile, board)
        };
    }

    private long? ReadLevel(object savedProfile, int board)
    {
        if (campaigns.GetValue(null) is not Array { Length: >= 2 } stories ||
            stories.GetValue(0) is not { } first || stories.GetValue(1) is not { } second)
            return null;

        var end = Math.Max((int)campaignEnd.GetValue(first)!, (int)campaignEnd.GetValue(second)!);
        for (var level = 0; level < end; level++)
            if (leaderboardForLevel(level) == board)
                return (ushort)levelScore.Invoke(savedProfile, [(uint)level])!;
        return null;
    }

    private long? ReadChapter(object savedProfile, uint chapter)
    {
        object[] arguments = [chapter, 0L];
        return chapterScore.Invoke(savedProfile, arguments) is true ? (long)arguments[1] : null;
    }

    private long? ReadCampaign(object savedProfile, int campaign)
    {
        object[] arguments = [0L, campaign];
        return campaignScore.Invoke(savedProfile, arguments) is true ? (long)arguments[0] : null;
    }

    private static FieldInfo FindField(Type type, string name, BindingFlags binding) =>
        type.GetField(name, binding) ?? throw new MissingFieldException(type.FullName, name);

    private static MethodInfo FindMethod(Type type, string name, BindingFlags binding, params Type[] parameters) =>
        type.GetMethod(name, binding, parameters) ?? throw new MissingMethodException(type.FullName, name);
}
