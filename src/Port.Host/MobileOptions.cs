using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;

namespace Port.Host;

internal sealed class MobileOptions
{
    private const string FpsAction = "PORT_FPS_LIMIT";
    private const string AudioAction = "PORT_AUDIO";
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Vector2 ItemScale = new(0.7f);
    private static readonly Vector2 SlideFromBelow = new(0f, 1.2f);
    private static readonly Color LabelColor = new(170, 190, 200);
    private static readonly (string Fps, string Audio, string Unlocked)[] Labels =
    [
        ("FPS limit", "audio", "unlocked"),
        ("limite d'IPS", "audio", "illimité"),
        ("limite FPS", "audio", "illimitato"),
        ("FPS-Limit", "audio", "unbegrenzt"),
        ("límite de FPS", "audio", "sin límite"),
        ("FPS-gräns", "ljud", "obegränsad")
    ];

    private readonly MobileFrameRate frameRate;
    private readonly bool quest;
    private readonly ConditionalWeakTable<object, Page> pages = new();
    private readonly FieldInfo items, backTarget, language;
    private readonly MethodInfo labelFactory, setText, setColor, setScale, addTransition, makeAction, setAction;
    private readonly MethodInfo show, hide, getPosition, setPosition, setDrawPosition;
    private readonly ConstructorInfo choice;
    private readonly object alignLeft, alignCenter;

    public MobileOptions(Type engine, MobileFrameRate frameRate, bool quest)
    {
        this.frameRate = frameRate;
        this.quest = quest;
        var assembly = engine.Assembly;
        var pageBase = assembly.GetType("a.a.f", throwOnError: true)!;
        var panel = assembly.GetType("a.a.a.ae", throwOnError: true)!;
        var widget = assembly.GetType("a.a.b", throwOnError: true)!;
        var action = assembly.GetType("a.a.d", throwOnError: true)!;
        var alignment = assembly.GetType("a.a.c+c", throwOnError: true)!;
        var choiceType = assembly.GetType("a.a.a.z", throwOnError: true)!;
        items = Field(pageBase, "c");
        backTarget = Field(panel, "d");
        language = engine.GetField("am", StaticMembers) ?? throw new MissingFieldException(engine.FullName, "am");
        labelFactory = Method(widget, StaticMembers, "ai", typeof(string), typeof(Vector2), typeof(Vector2), alignment);
        setText = Method(widget, InstanceMembers, "ak", typeof(string));
        setColor = Method(widget, InstanceMembers, "ai", typeof(Color));
        setScale = Method(widget, InstanceMembers, "ak", typeof(Vector2));
        setAction = Method(widget, InstanceMembers, "ai", action);
        makeAction = Method(action, StaticMembers, "e", typeof(string));
        addTransition = Method(panel, InstanceMembers, "c", widget, typeof(Vector2));
        show = Method(widget, InstanceMembers, "bv");
        hide = Method(widget, InstanceMembers, "bt");
        getPosition = Method(widget, InstanceMembers, "bq");
        setPosition = Method(widget, InstanceMembers, "ai", typeof(Vector2));
        setDrawPosition = Method(widget, InstanceMembers, "aj", typeof(Vector2));
        choice = choiceType.GetConstructor(InstanceMembers, null, [typeof(Vector2), typeof(float), typeof(float)], null)
            ?? throw new MissingMethodException(choiceType.FullName, ".ctor");
        alignLeft = Enum.ToObject(alignment, 33);
        alignCenter = Enum.ToObject(alignment, 48);
    }

    public void Build(object menu)
    {
        var widgets = (IList)items.GetValue(menu)!;
        if (widgets.Count < 8)
            throw new InvalidDataException("The original Options rows are missing.");
        var rows = new object[8];
        for (var i = 0; i < rows.Length; i++)
            rows[i] = widgets[widgets.Count - rows.Length + i]!;
        foreach (var row in rows)
        {
            widgets.Remove(row);
            hide.Invoke(row, null);
        }

        var fpsLabel = AddLabel(menu, At(170, 190), alignLeft);
        var fpsValue = AddChoice(menu, At(580, 190), 200, FpsAction);
        var audioButton = quest ? null : AddChoice(menu, At(400, 385), 360, AudioAction);
        var audioHeading = quest ? null : AddLabel(menu, At(400, 190), alignCenter);
        if (!quest)
        {
            for (var i = 0; i < rows.Length; i++)
                MoveToRow(rows[i], i / 2 + (i >= 4 ? -1 : 1));
        }
        object[] optionRows = quest
            ? [fpsLabel, fpsValue, .. rows[2..]]
            : [fpsLabel, fpsValue, .. rows[..4], audioButton!];
        object[] audioRows = quest ? [] : [audioHeading!, .. rows[4..]];
        pages.Add(menu, new Page(widgets, optionRows, audioRows, fpsLabel, fpsValue, audioButton, audioHeading,
            Convert.ToInt32(backTarget.GetValue(menu), CultureInfo.InvariantCulture)));
        Reset(menu);
    }

    public void Reset(object menu)
    {
        if (!pages.TryGetValue(menu, out var page))
            return;
        ShowOptions(page, audio: false);
        UpdateLabels(page);
    }

    public bool HandleAction(object menu, string action)
    {
        if (!pages.TryGetValue(menu, out var page))
            return false;
        switch (action)
        {
            case FpsAction:
                frameRate.Cycle();
                UpdateLabels(page);
                return true;
            case AudioAction when !quest:
                ShowOptions(page, audio: true);
                return true;
            default:
                return false;
        }
    }

    public bool HandleBack(object? menu, int target)
    {
        if (menu is null || !pages.TryGetValue(menu, out var page) || !page.Audio || page.BackTarget != target)
            return false;
        ShowOptions(page, audio: false);
        return true;
    }

    private void ShowOptions(Page page, bool audio)
    {
        // Sliders draw their markers in their own draw method, so hidden rows also
        // need to leave the page's draw and touch list.
        foreach (var row in page.Audio ? page.AudioRows : page.OptionRows)
        {
            page.Widgets.Remove(row);
            hide.Invoke(row, null);
        }
        page.Audio = audio;
        foreach (var row in audio ? page.AudioRows : page.OptionRows)
        {
            page.Widgets.Add(row);
            show.Invoke(row, null);
        }
    }

    private void UpdateLabels(Page page)
    {
        var index = Convert.ToInt32(language.GetValue(null), CultureInfo.InvariantCulture);
        var labels = Labels[(uint)index < Labels.Length ? index : 0];
        setText.Invoke(page.FpsLabel, [labels.Fps]);
        setText.Invoke(page.FpsValue,
            [frameRate.Limit == 0 ? labels.Unlocked : frameRate.Limit.ToString(CultureInfo.InvariantCulture)]);
        if (!quest)
        {
            setText.Invoke(page.AudioButton, [labels.Audio]);
            setText.Invoke(page.AudioHeading, [labels.Audio]);
        }
    }

    private object AddLabel(object menu, Vector2 position, object alignment)
    {
        var label = labelFactory.Invoke(null, ["", position, Vector2.Zero, alignment])!;
        setColor.Invoke(label, [LabelColor]);
        AddWidget(menu, label);
        return label;
    }

    private object AddChoice(object menu, Vector2 position, float width, string action)
    {
        var value = choice.Invoke([position, width / 800f, 48f / 480f]);
        setAction.Invoke(value, [makeAction.Invoke(null, [action])]);
        AddWidget(menu, value);
        return value;
    }

    private void AddWidget(object menu, object widget)
    {
        setScale.Invoke(widget, [ItemScale]);
        addTransition.Invoke(menu, [widget, SlideFromBelow]);
    }

    private void MoveToRow(object widget, int row)
    {
        var position = (Vector2)getPosition.Invoke(widget, null)!;
        position.Y = (190f + 65f * row) / 480f;
        setPosition.Invoke(widget, [position]);
        setDrawPosition.Invoke(widget, [position]);
    }

    private static Vector2 At(float x, float y) => new(x / 800f, y / 480f);

    private static FieldInfo Field(Type type, string name) =>
        type.GetField(name, InstanceMembers) ?? throw new MissingFieldException(type.FullName, name);

    private static MethodInfo Method(Type type, BindingFlags flags, string name, params Type[] parameters) =>
        type.GetMethod(name, flags, parameters) ?? throw new MissingMethodException(type.FullName, name);

    private sealed record Page(IList Widgets, object[] OptionRows, object[] AudioRows, object FpsLabel, object FpsValue,
        object? AudioButton, object? AudioHeading, int BackTarget)
    {
        public bool Audio { get; set; }
    }
}
