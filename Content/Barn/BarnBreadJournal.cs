using Based.Content.MotelRoom;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI.Phone;
using S1API.Quests;
using S1API.Quests.Constants;
using UnityEngine;
using GameQuest = Il2CppScheduleOne.Quests.Quest;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// The journal page "Daily Bread": from the seed sack in the Barn's cellar to the bread broken with Mr. Vance. It opens with
// the finished cellar and keeps nothing itself: every peer derives it from the story facts, like the page "Room One".
internal static class BarnBreadJournal
{
    internal sealed record Step(string Text, Func<bool> Done, Func<bool> Open, Vector3 Point, Func<string>? Now = null)
    {
        internal string Wording => Now?.Invoke() ?? Text;
    }

    private const string MeetAtNight = "Meet Mr. Vance at the Barn doors at night", MeetTomorrow = "Meet Mr. Vance at the Barn doors tomorrow night";
    private const string RoomOneFirst = "Finish \"Room One\" with Mr. Vance first";
    private const string About = "A sack of black rye has stood in the Barn's cellar wall since 1971. Somebody will know that smell.";
    private const string Reward = "12 ears per plant instead of 8, candle stands and crosses from Mr. Vance";

    private static readonly Vector3 Sack = new(201.0f, -1.9f, -10.7f), CellarMiddle = new(192f, -2f, -11f);

    // The game restores entry states by index; the order stays.
    internal static readonly Step[] Steps =
    {
        new("Take rye seed from the sack in the Barn's cellar", () => BlackRye.Found || BarnOffering.Harvested, () => true, Sack),
        new("Grow and harvest Black Rye", () => BarnOffering.Harvested, () => BlackRye.Found, CellarMiddle),
        new("Bake Daily Bread in a lab oven", () => DailyBread.Discovered, () => BarnOffering.Harvested, CellarMiddle),
        new(MeetAtNight, () => BarnOffering.Met, () => BarnOffering.Harvested && DailyBread.Discovered, BarnOffering.Doors + Vector3.up,
            () => !VanceStory.Finished ? RoomOneFirst : BarnOffering.TooEarly ? MeetTomorrow : MeetAtNight),
        new("Break Daily Bread with Mr. Vance in the nave", () => BarnOffering.Done, () => BarnOffering.Met, BarnOffering.Circle + Vector3.up)
    };

    internal static string Title => Text.T("Daily Bread");
    internal static string DescriptionNow => Text.T(About) + "\n\n" + Text.T(VanceJournal.RewardLine, Text.T(Reward));

    private static float _next;
    private static int _waited;

    internal static void Reset()
    {
        _next = 0f;
        _waited = 0;
    }

    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        if (Il2CppScheduleOne.PlayerScripts.Player.Local == null || !PlayerSingleton<JournalApp>.InstanceExists) return;
        if (!BlackRye.Ready || !BarnOffering.CellarDone) return;
        var quest = QuestManager.GetQuestByName(Title);
        if (quest == null)
        {
            // The game takes a completed page off its lists, so a finished story looks like one without a page.
            if (BarnOffering.Done) return;
            if (GameQuest.GetQuest(Title) is { State: not (Il2CppScheduleOne.Quests.EQuestState.Active or Il2CppScheduleOne.Quests.EQuestState.Inactive) })
            {
                VanceStory.WarnOnce("bread-page", "Barn: the page \"Daily Bread\" ended in this save; it is not opened again.");
                return;
            }
            QuestManager.CreateQuest<BarnBreadQuest>();
            Mod.Log("Barn: the page \"Daily Bread\" started.");
            return;
        }
        var entries = quest.QuestEntries;
        // S1API adds the entries a frame or two after the quest was created.
        if (entries.Count != Steps.Length)
        {
            if (++_waited == 10) Mod.Warn("Barn: the page \"Daily Bread\" has " + entries.Count + " entries, " + Steps.Length + " expected; it waits.");
            return;
        }
        // Open entries are set before the finished ones, or the game could count every entry as done.
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < Steps.Length; i++)
            {
                var step = Steps[i];
                var want = BarnOffering.Done || step.Done() ? QuestState.Completed : step.Open() ? QuestState.Active : QuestState.Inactive;
                if (want == QuestState.Active != (pass == 0)) continue;
                string text = Text.T(step.Wording);
                if (entries[i].Title != text) entries[i].Title = text;
                if (entries[i].POIPosition != step.Point) entries[i].POIPosition = step.Point;
                if (entries[i].State != want) entries[i].SetState(want);
            }
        if (!BarnOffering.Done) return;
        // The last finished entry completes the page by itself; one that is still listed is completed here.
        if (QuestManager.GetQuestByName(Title) != null) quest.Complete();
        Mod.Log("Barn: the page \"Daily Bread\" completed.");
    }

    internal static string Describe()
    {
        var quest = QuestManager.GetQuestByName(Title);
        string open = quest == null ? "no page" : "open [" + string.Join(", ", quest.QuestEntries.Where(e => e.State == QuestState.Active).Select(e => "\"" + e.Title + "\"")) + "]";
        return "bread journal: " + open + ", steps " + string.Join(" ", Steps.Select((s, i) => i + ":" + (s.Done() ? "done" : s.Open() ? "open" : "-")));
    }
}

public sealed class BarnBreadQuest : Quest
{
    protected override string Title => BarnBreadJournal.Title;
    protected override string Description => BarnBreadJournal.DescriptionNow;
    protected override bool AutoBegin => true;
    protected override Sprite? QuestIcon => BreadModels.Icon("bread") ?? Runtime.ConstructionQuest.Icon;

    protected override void OnCreated()
    {
        base.OnCreated();
        try
        {
            // An entry without a point makes the compass read null every frame.
            foreach (var step in BarnBreadJournal.Steps) AddEntry(Text.T(step.Text)).POIPosition = step.Point;
        }
        catch (Exception error) { Mod.Error("Barn: adding the entries of \"Daily Bread\" failed: " + error); }
    }
}
