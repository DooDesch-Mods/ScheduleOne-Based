using Based.Content.MotelRoom;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI.Phone;
using S1API.Quests;
using S1API.Quests.Constants;
using UnityEngine;
using GameQuest = Il2CppScheduleOne.Quests.Quest;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// A page of the journal that keeps nothing itself: every peer derives it from the story facts, like the page "Room One".
internal sealed class BarnPage
{
    internal sealed record Step(string Text, Func<bool> Done, Func<bool> Open, Func<Vector3> Point, Func<string>? Now = null)
    {
        internal string Wording => Now?.Invoke() ?? Text;
    }

    private readonly string _title, _about, _reward;
    private readonly Func<bool> _opens, _done;
    private readonly Action _create;
    private float _next;
    private int _waited;

    // The game restores entry states by index; the order stays.
    internal readonly Step[] Steps;

    internal BarnPage(string title, string about, string reward, Func<bool> opens, Func<bool> done, Action create, params Step[] steps)
    {
        (_title, _about, _reward, _opens, _done, _create, Steps) = (title, about, reward, opens, done, create, steps);
    }

    // The reward named while the story is off; the usual one when null.
    internal string? OffReward { get; init; }

    internal string Title => Text.T(_title);
    internal string DescriptionNow => Text.T(_about) + "\n\n" + Text.T(VanceJournal.RewardLine, Text.T(Runtime.StorySwitch.Off && OffReward != null ? OffReward : _reward));

    internal void Reset()
    {
        _next = 0f;
        _waited = 0;
    }

    internal void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        if (Il2CppScheduleOne.PlayerScripts.Player.Local == null || !PlayerSingleton<JournalApp>.InstanceExists) return;
        if (!BlackRye.Ready || !_opens()) return;
        var quest = QuestManager.GetQuestByName(Title);
        if (quest == null)
        {
            // The game takes a completed page off its lists, so a finished story looks like one without a page.
            if (_done()) return;
            if (GameQuest.GetQuest(Title) is { State: not (Il2CppScheduleOne.Quests.EQuestState.Active or Il2CppScheduleOne.Quests.EQuestState.Inactive) })
            {
                VanceStory.WarnOnce("barn-page-" + _title, "Barn: the page \"" + _title + "\" ended in this save; it is not opened again.");
                return;
            }
            _create();
            Mod.Log("Barn: the page \"" + _title + "\" started.");
            return;
        }
        var entries = quest.QuestEntries;
        // S1API adds the entries a frame or two after the quest was created.
        if (entries.Count != Steps.Length)
        {
            if (++_waited == 10) Mod.Warn("Barn: the page \"" + _title + "\" has " + entries.Count + " entries, " + Steps.Length + " expected; it waits.");
            return;
        }
        Redescribe(DescriptionNow);
        bool done = _done();
        // Open entries are set before the finished ones, or the game could count every entry as done.
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < Steps.Length; i++)
            {
                var step = Steps[i];
                var want = done || step.Done() ? QuestState.Completed : step.Open() ? QuestState.Active : QuestState.Inactive;
                if (want == QuestState.Active != (pass == 0)) continue;
                string text = Text.T(step.Wording);
                if (entries[i].Title != text) entries[i].Title = text;
                var point = step.Point();
                if ((entries[i].POIPosition - point).sqrMagnitude > 1f) entries[i].POIPosition = point;
                if (entries[i].State != want) entries[i].SetState(want);
            }
        if (!done) return;
        // The last finished entry completes the page by itself; one that is still listed is completed here.
        if (QuestManager.GetQuestByName(Title) != null) quest.Complete();
        Mod.Log("Barn: the page \"" + _title + "\" completed.");
    }

    // The game keeps the description a page was created with; the switch can change what it has to say.
    private void Redescribe(string text)
    {
        var quests = GameQuest.Quests;
        if (quests == null) return;
        foreach (var q in quests)
        {
            if (q == null || q.GetQuestTitle() != Title) continue;
            if (q.Description != text) q.Description = text;
            return;
        }
    }

    internal string Describe()
    {
        var quest = QuestManager.GetQuestByName(Title);
        string open = quest == null ? "no page" : "open [" + string.Join(", ", quest.QuestEntries.Where(e => e.State == QuestState.Active).Select(e => "\"" + e.Title + "\"")) + "]";
        return "journal " + _title + ": " + open + ", steps " + string.Join(" ", Steps.Select((s, i) => i + ":" + (s.Done() ? "done" : s.Open() ? "open" : "-")));
    }
}

// The two pages of the Barn: "Daily Bread" from the seed sack in the cellar to the bread broken with Mr. Vance, and "Last
// Rites" from the recipe behind the sack to the night of bread and beer.
internal static class BarnJournal
{
    private const string MeetAtNight = "Meet Mr. Vance at the Barn doors at night", MeetTomorrow = "Meet Mr. Vance at the Barn doors tomorrow night";
    private const string RoomOneFirst = "Finish \"Room One\" with Mr. Vance first", BreadFirst = "Break Daily Bread with Mr. Vance first";
    private const string OneNight = "Eat Daily Bread and drink Last Rites in the same night";

    private static readonly Vector3 Sack = new(201.0f, -1.9f, -10.7f), CellarMiddle = new(192f, -2f, -11f);

    internal static readonly BarnPage Bread = new("Daily Bread",
        "A sack of black rye has stood in the Barn's cellar wall since 1971. Somebody will know that smell.",
        "12 ears per plant instead of 8, candle stands and crosses from Mr. Vance",
        () => BarnOffering.CellarDone, () => BarnOffering.Done || Runtime.StorySwitch.Off && DailyBread.Discovered, () => QuestManager.CreateQuest<BarnBreadQuest>(),
        new("Take rye seed from the sack in the Barn's cellar", () => BlackRye.Found || BarnOffering.Harvested, () => true, () => Sack),
        new("Grow and harvest Black Rye", () => BarnOffering.Harvested, () => BlackRye.Found, () => CellarMiddle),
        new("Bake Daily Bread in a lab oven", () => DailyBread.Discovered, () => BarnOffering.Harvested, () => CellarMiddle),
        new(MeetAtNight, () => BarnOffering.Met, () => BarnOffering.Harvested && DailyBread.Discovered, () => BarnOffering.Doors + Vector3.up,
            () => !VanceStory.Finished ? RoomOneFirst : BarnOffering.TooEarly ? MeetTomorrow : MeetAtNight),
        new("Break Daily Bread with Mr. Vance in the nave", () => BarnOffering.Done, () => BarnOffering.Met, () => BarnOffering.Circle + Vector3.up))
        { OffReward = "12 ears per plant instead of 8" };

    internal static readonly BarnPage Rites = new("Last Rites",
        "Something sticks behind the sack of rye. It is old, it is folded, and it smells of beer.",
        "12 bottles per barrel instead of 8",
        () => BarnOffering.CellarDone && (BlackRye.Found || BrewGear.Known), () => Beer.HasYeast, () => QuestManager.CreateQuest<BarnBeerQuest>(),
        new("Look behind the sack in the Barn's cellar", () => BrewGear.Known, () => true, () => Sack),
        new("Ask for a brew kettle at Dan's Hardware", () => BrewGear.AskedDan || BrewGear.AskedHank || BrewGear.Tapped, () => BrewGear.Known, () => BrewGear.DanAt),
        new("Ask for a brew kettle at Handy Hank's", () => BrewGear.AskedHank || BrewGear.Tapped, () => BrewGear.Known, () => BrewGear.HankAt),
        new("Wait for Hank's call", () => BrewGear.News || BrewGear.Tapped, () => BrewGear.AskedHank, () => BrewGear.HankAt),
        new("Pay Hank for the kettle and the barrel", () => BrewGear.Paid || BrewGear.Tapped, () => BrewGear.News, () => BrewGear.HankAt),
        new("Fetch both behind Handy Hank's", () => BrewGear.Bought || BrewGear.Tapped, () => BrewGear.Paid, () => BrewGear.LotAt + Vector3.up),
        new("Brew black wort from 8 ears of black rye", () => BrewGear.Brewed, () => BrewGear.Bought, () => CellarMiddle),
        new("Let it ferment and tap the barrel", () => BrewGear.Tapped, () => BrewGear.Brewed, () => CellarMiddle),
        new(OneNight, () => Beer.HasYeast, () => BrewGear.Tapped, () => BarnOffering.Circle + Vector3.up, () => BarnOffering.Held || Runtime.StorySwitch.Off ? OneNight : BreadFirst));

    internal static void Reset()
    {
        Bread.Reset();
        Rites.Reset();
    }

    internal static void Tick()
    {
        Bread.Tick();
        if (BrewStations.Ready) Rites.Tick();
    }

    internal static string Describe() => Bread.Describe() + " | " + Rites.Describe();
}

public sealed class BarnBreadQuest : Quest
{
    protected override string Title => BarnJournal.Bread.Title;
    protected override string Description => BarnJournal.Bread.DescriptionNow;
    protected override bool AutoBegin => true;
    protected override Sprite? QuestIcon => BreadModels.Icon("bread") ?? Runtime.ConstructionQuest.Icon;

    protected override void OnCreated()
    {
        base.OnCreated();
        try
        {
            // An entry without a point makes the compass read null every frame.
            foreach (var step in BarnJournal.Bread.Steps) AddEntry(Text.T(step.Text)).POIPosition = step.Point();
        }
        catch (Exception error) { Mod.Error("Barn: adding the entries of \"Daily Bread\" failed: " + error); }
    }
}

public sealed class BarnBeerQuest : Quest
{
    protected override string Title => BarnJournal.Rites.Title;
    protected override string Description => BarnJournal.Rites.DescriptionNow;
    protected override bool AutoBegin => true;
    protected override Sprite? QuestIcon => BreadModels.Icon("beer") ?? Runtime.ConstructionQuest.Icon;

    protected override void OnCreated()
    {
        base.OnCreated();
        try
        {
            foreach (var step in BarnJournal.Rites.Steps) AddEntry(Text.T(step.Text)).POIPosition = step.Point();
        }
        catch (Exception error) { Mod.Error("Barn: adding the entries of \"Last Rites\" failed: " + error); }
    }
}
