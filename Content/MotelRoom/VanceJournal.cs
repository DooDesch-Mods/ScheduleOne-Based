using HarmonyLib;
using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI.Phone;
using S1API.Quests;
using S1API.Quests.Constants;
using UnityEngine;
using GameQuest = Il2CppScheduleOne.Quests.Quest;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The journal page "Room One": one quest with every step of every chapter as an entry, in a fixed order (the game restores
// entry states by index; the first three are the page's entries from before the chapters). A chapter's entries show once the
// chapter is open; the description tells the story so far and ends with the chapter's reward. Every peer derives the page
// from its own snapshot of the story facts.
internal static class VanceJournal
{
    private const float Interval = 1f;

    // Now is the wording for the moment when it differs from Text (a talk that has to wait for the next night).
    internal sealed record Step(int Chapter, string Text, Func<bool> Done, Func<bool> Open, Func<Vector3> Point, Func<string>? Now = null)
    {
        internal string Wording => Now?.Invoke() ?? Text;
    }

    private const string SitAtNight = "Sit with Mr. Vance at night", SitNextNight = "Sleep first, then sit with Mr. Vance the next night";
    private const string SleepOn = "Sleep until the next morning", SleepDigest = "Sleep until the next morning, he is digesting", LookIn = "Look in on Mr. Vance";

    // One talk a night: after one the next has to wait, and so does everyone while he sleeps.
    private static string TalkWording() => VanceStory.TalkedTonight() || VanceStory.Asleep ? SitNextNight : SitAtNight;

    // What the page says while no step of the story is open: the day has to pass, or he is worth a visit.
    private static bool WaitsForMorning => VanceStory.Closed(VanceStory.Chapter) || M(VanceStory.Milestone.Trash) && !M(VanceStory.Milestone.Tooth);
    private static string WaitWording() =>
        M(VanceStory.Milestone.Trash) && !M(VanceStory.Milestone.Tooth) ? SleepDigest : WaitsForMorning ? SleepOn : LookIn;

    // The last entry: open exactly while no other one is, so the page never stands there without a task.
    private static bool NothingElse()
    {
        for (int i = 0; i < Steps.Length - 1; i++)
            if (!Steps[i].Done() && VanceStory.Opened(Steps[i].Chapter) && Steps[i].Open()) return false;
        return true;
    }

    // Places the parts of the quest put their entries' markers at; a step without one points at Mr. Vance.
    internal static readonly Dictionary<string, Vector3> Points = new(StringComparer.Ordinal);

    private static Vector3 At(string key) => Points.TryGetValue(key, out var at) ? at : MotelVance.Spot;
    private static Vector3 Vance() => MotelVance.Spot;
    // The bed is furniture the player can move, so the step to sleep points at the middle of the motel room.
    private static readonly Vector3 Room = new(-71f, 1.6f, 78f);

    private static bool Talk(int n) => VanceStory.Has(VanceStory.TalkBit(n));
    private static bool M(VanceStory.Milestone m) => VanceStory.Has(m);
    private static int Flags => VanceQuest.Flags;
    private static int Cellar => Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId).StoryStep;
    private static int Tunnel => MotelTunnel.Finished();
    // The bucket for stage n was full: he digs it tonight, or it stands already.
    private static bool Digs(int n) => Tunnel >= n || Tunnel == n - 1 && MotelTunnel.Digging();

    internal static readonly Step[] Steps =
    {
        // Chapter 0, Room One: the entries the page had before the chapters.
        new(0, "Let Mr. Vance talk", () => Cellar >= MotelDefinition.StoryTalked, () => true, Vance),
        new(0, "Pay Donna thirty years of rent ($1,994)", () => Cellar >= MotelDefinition.StoryPaid, () => Cellar >= MotelDefinition.StoryTalked, () => At("donna")),
        new(0, "Tell Mr. Vance", () => Cellar >= MotelDefinition.StoryTold, () => Cellar >= MotelDefinition.StoryPaid, Vance),
        // Chapter 1, The Pipes Breathe.
        new(1, SitAtNight, () => Talk(1), () => true, Vance, TalkWording),
        new(1, "Fill his bucket: 3 of your product", () => Digs(1), () => Talk(1), () => At("bucket")),
        new(1, "Sleep until morning, he digs tonight", () => Tunnel >= 1, () => Digs(1), () => Room),
        new(1, "Fill his bucket: 8 of your product", () => Digs(2), () => Tunnel >= 1, () => At("bucket")),
        new(1, "Sleep until morning, he digs tonight", () => Tunnel >= 2, () => Digs(2), () => Room),
        new(1, "Cut his toenails (bring trimmers)", () => M(VanceStory.Milestone.Nails), () => Tunnel >= 2, Vance),
        new(1, "Fill his bucket: 15 of your product", () => Digs(3), () => M(VanceStory.Milestone.Nails), () => At("bucket")),
        new(1, "Sleep until morning, he digs tonight", () => Tunnel >= 3, () => Digs(3), () => Room),
        new(1, "Look at what lies at the breach", () => (Flags & VanceQuest.FlyerTaken) != 0, () => Tunnel >= 3, () => VanceQuestWorld.SpotOf(VanceQuest.Piece.Flyer)),
        // Chapter 2, The Sacrament.
        new(2, "Take the three jars from his shelf", () => (Flags & (VanceQuest.JarWallTaken | VanceQuest.JarSpoonTaken | VanceQuest.JarCandyTaken)) == (VanceQuest.JarWallTaken | VanceQuest.JarSpoonTaken | VanceQuest.JarCandyTaken), () => true, () => VanceQuestWorld.SpotOf(VanceQuest.Piece.JarSpoon)),
        new(2, "Find the hymn note in the west arm of the sewer", () => (Flags & VanceQuest.HymnTaken) != 0, () => true, () => VanceQuestWorld.SpotOf(VanceQuest.Piece.Hymn)),
        new(2, "Answer the phone at night", () => VanceQuest.Answered(), () => true, Vance),
        new(2, SitAtNight, () => Talk(2), () => true, Vance, TalkWording),
        new(2, "Bring him the letters from Donna's porch", () => M(VanceStory.Milestone.Mail), () => M(VanceStory.Milestone.MailOut), () => At("letters")),
        new(2, "Help him harvest in the west arm of the sewer at night", () => M(VanceStory.Milestone.Harvest), () => true, () => At("harvest")),
        new(2, "Show him the mix", () => M(VanceStory.Milestone.Tonight), () => M(VanceStory.Milestone.Harvest | VanceStory.Milestone.Mail) && Talk(2), Vance),
        // Chapter 3, The Vigil.
        new(3, "Swallow the Vigil at night and follow the marks", () => M(VanceStory.Milestone.Trip1), () => true, () => At("trip1")),
        new(3, SitAtNight, () => Talk(3), () => M(VanceStory.Milestone.Trip1), Vance, TalkWording),
        // Chapter 4, The Toy Town.
        new(4, "Feed him five trash bags", () => M(VanceStory.Milestone.Trash), () => true, Vance),
        new(4, "Take what he left in his bucket", () => M(VanceStory.Milestone.ToothTaken), () => M(VanceStory.Milestone.Tooth), () => At("bucket")),
        new(4, "Swallow the Vigil at night and follow the marks", () => M(VanceStory.Milestone.Trip2), () => M(VanceStory.Milestone.ToothTaken), () => At("trip2")),
        new(4, SitAtNight, () => Talk(4), () => M(VanceStory.Milestone.Trip2), Vance, TalkWording),
        // Chapter 5, The Landlord.
        new(5, SitAtNight, () => Talk(5), () => true, Vance, TalkWording),
        new(5, "Swallow the Vigil at night and follow the marks", () => M(VanceStory.Milestone.Trip3), () => Talk(5), () => At("trip3")),
        new(5, "Sit with Mr. Vance one last time", () => Talk(6), () => M(VanceStory.Milestone.Trip3), Vance,
            () => VanceStory.TalkedTonight() || VanceStory.Asleep ? SitNextNight : "Sit with Mr. Vance one last time"),
        // Any chapter: what to do while the story waits. It ends only with the finale.
        new(0, SleepOn, () => VanceStory.Finished, NothingElse, () => WaitsForMorning ? Room : MotelVance.Spot, WaitWording)
    };

    internal static readonly string[] Descriptions =
    {
        "Something has lived under Room One since 1994. It says it owes Donna rent.",
        "Mr. Vance is your tenant now. He wants to dig east, towards the sound of water.",
        "Behind his wall lay a flyer: the Congregation of the Long Night, Room One, 1994. They did not sleep.",
        "Wall Sweat, then Spoon Dust, then Cave Candy. Mr. Vance calls it the Vigil. Swallow it at night and follow the marks.",
        "You woke up on his mattress, with a polaroid of yourself asleep. He says you were gone six minutes. Now he is hungry.",
        "In a town hall made of toys, Mr. Vance read your own numbers to you. The congregation waits for its landlord."
    };

    internal static readonly string[] Rewards =
    {
        "+1 worker in the cellar, Mr. Vance's wares, 1 free ware a day, his tunnel",
        "A way into the sewer, no key",
        "The Vigil recipe (sells for double)",
        "Vigil trips repeatable, the polaroid",
        "Mr. Vance's wares 25% cheaper",
        "Wake them: a congregation robe, and the goblin stops stealing. Let them sleep: 2 free wares a day"
    };

    internal const string LineDoneWake = "You woke the congregation. Their robes lie empty in the sewer. Mr. Vance stays your tenant.";
    internal const string LineDoneSleep = "You let them sleep. For one night Mr. Vance slept too. He stays your tenant.";
    internal const string RewardLine = "Reward: {0}";

    private static readonly HashSet<string> Warned = new();
    private static float _next;
    private static GameQuest? _page;
    private static string _shownDescription = "";

    // S1API's prefix returns the description from creation. A postfix still runs
    // when that prefix skips the getter. Only Room One follows the current chapter.
    [HarmonyPatch(typeof(GameQuest), nameof(GameQuest.DisplayDescription), MethodType.Getter)]
    private static class JournalDescription
    {
        private static void Postfix(GameQuest __instance, ref string __result)
        {
            if (_page != null && __instance == _page && __instance._localizedDescription?.Output is { } current)
                __result = current;
        }
    }

    internal static string Title => Text.T("Room One");

    internal static void Reset()
    {
        Warned.Clear();
        _next = 0f;
        _page = null;
        _shownDescription = "";
    }

    internal static string DescriptionNow()
    {
        if (VanceStory.Finished)
            return Text.T(VanceStory.Chosen == VanceStory.Choice.LetThemSleep ? LineDoneSleep : LineDoneWake);
        int chapter = Math.Max(0, Math.Min(Descriptions.Length - 1, VanceStory.Opened(3) && VanceStory.Chapter < 3 ? 3 : VanceStory.Chapter));
        return Text.T(Descriptions[chapter]) + "\n\n" + Text.T(RewardLine, Text.T(Rewards[chapter]));
    }

    // The page starts with the talk before the rent, as before, and follows the story facts.
    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + Interval;
        if (Il2CppScheduleOne.PlayerScripts.Player.Local == null || !PlayerSingleton<JournalApp>.InstanceExists) return;
        var cellar = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId);
        if (cellar.Stage != UpgradeStage.Complete || cellar.StoryStep < MotelDefinition.StoryTalked) return;
        var quest = QuestManager.GetQuestByName(Title);
        if (Runtime.StorySwitch.Off)
        {
            Runtime.StorySwitch.Withdraw(quest, "Room One");
            return;
        }
        if (quest == null)
        {
            if (GameQuest.GetQuest(Title) is { State: not (Il2CppScheduleOne.Quests.EQuestState.Active or Il2CppScheduleOne.Quests.EQuestState.Inactive) })
            {
                WarnOnce("ended", "Vance journal: the page \"Room One\" ended in this save; it is not opened again.", info: true);
                return;
            }
            // The game takes a completed quest off its lists, so the finished story looks like one that never had a page.
            if (VanceStory.Finished)
            {
                WarnOnce("finished", "Vance journal: the finale is over; the page \"Room One\" stays closed.", info: true);
                return;
            }
            QuestManager.CreateQuest<MotelVanceQuest>();
            Mod.Log("Vance journal: page \"Room One\" started.");
            return;
        }
        if (quest is not MotelVanceQuest)
        {
            WarnOnce("owner", "Vance journal: another quest has the Room One title. Its entries are unchanged.");
            return;
        }
        var entries = quest.QuestEntries;
        // S1API adds the entries a frame or two after the quest was created; a page saved with fewer entries waits too.
        if (entries.Count != Steps.Length)
        {
            WarnOnce("count" + entries.Count, "Vance journal: the page has " + entries.Count + " entries, " + Steps.Length + " expected; it waits.", info: true);
            return;
        }
        // Completing the last entry can remove the quest from both lists.
        if (!SetDescription(quest.ToS1(), DescriptionNow()) && VanceStory.Finished) return;
        int active = -1;
        var wants = new QuestState?[Steps.Length];
        for (int i = 0; i < Steps.Length; i++)
        {
            var step = Steps[i];
            try
            {
                string text = Text.T(step.Wording);
                if (entries[i].Title != text) entries[i].Title = text;
                wants[i] = step.Done() ? QuestState.Completed : VanceStory.Opened(step.Chapter) && step.Open() ? QuestState.Active : QuestState.Inactive;
            }
            catch (Exception error)
            {
                WarnOnce("step" + i, "Vance journal: entry " + i + " could not read its state and keeps it: " + error.Message);
                continue;
            }
            if (wants[i] != QuestState.Active) continue;
            if (active < 0) active = i;
            var point = step.Point();
            if (entries[i].POIPosition != point) entries[i].POIPosition = point;
            // Active entries are set before the finished ones, or the game could count every entry as done.
            if (entries[i].State != QuestState.Active) entries[i].SetState(QuestState.Active);
        }
        for (int i = 0; i < Steps.Length; i++)
            if (wants[i] is { } want && want != QuestState.Active && entries[i].State != want) entries[i].SetState(want);
        // The last finished entry completes the page by itself; one that is still listed is completed here.
        if (VanceStory.Finished && active < 0)
        {
            if (QuestManager.GetQuestByName(Title) != null) quest.Complete();
            Mod.Log("Vance journal: page \"Room One\" completed, the finale is over.");
        }
    }

    private static bool SetDescription(GameQuest page, string text)
    {
        try
        {
            if (page == null || page._localizedDescription == null)
            {
                WarnOnce("holder", "Vance journal: Room One has no description yet. Retrying.");
                return false;
            }
            // Native callers can inline DisplayDescription and read Output directly.
            var holder = page._localizedDescription;
            if (holder.Output != text) holder.Output = text;
            if (_page != page)
            {
                _page = page;
                _shownDescription = "";
            }
            if (page._localizedDescription?.Output != text || page.DisplayDescription != text)
            {
                WarnOnce("stale", "Vance journal: Room One still shows another description. Retrying.");
                return false;
            }
            if (_shownDescription != text)
            {
                _shownDescription = text;
                Mod.Log("Vance journal: the description now reads \"" + text.Replace("\n", " ") + "\".");
            }
            return true;
        }
        catch (Exception error) { WarnOnce("description", "Vance journal: the description could not be set: " + error); }
        return false;
    }

    private static void WarnOnce(string key, string message, bool info = false)
    {
        if (!Warned.Add(key)) return;
        if (info) Mod.Log(message);
        else Mod.Warn(message);
    }

    internal static string Describe()
    {
        var parts = new List<string>();
        for (int i = 0; i < Steps.Length; i++)
        {
            string state;
            try { state = Steps[i].Done() ? "done" : VanceStory.Opened(Steps[i].Chapter) && Steps[i].Open() ? "open" : "-"; }
            catch (Exception error) { state = "error " + error.Message; }
            parts.Add(i + ":" + state);
        }
        return "vance journal: " + string.Join(" ", parts);
    }

#if DEBUG
    // What the page in the game shows as open tasks right now, next to what the story facts say.
    internal static string DebugPage()
    {
        var quest = QuestManager.GetQuestByName(Title);
        if (quest == null) return "journal page: none, " + Describe();
        var open = quest.QuestEntries.Where(e => e.State == QuestState.Active).Select(e => "\"" + e.Title + "\"").ToList();
        return "journal page: " + open.Count + " open [" + string.Join(", ", open) + "], " + Describe();
    }
#endif
}

// The journal page "Room One". It keeps the class name of the page from before the chapters, so a saved page loads into it;
// VanceJournal sets its entries and description from the story facts.
public sealed class MotelVanceQuest : Quest
{
    protected override string Title => VanceJournal.Title;
    protected override string Description => VanceJournal.DescriptionNow();
    protected override bool AutoBegin => true;
    protected override Sprite? QuestIcon => Based.Runtime.ConstructionQuest.RoomOneIcon;

    protected override void OnCreated()
    {
        base.OnCreated();
        try
        {
            foreach (var step in VanceJournal.Steps)
            {
                var entry = AddEntry(Text.T(step.Text));
                // An entry without a point makes the compass read null every frame.
                entry.POIPosition = MotelVance.Spot;
            }
            Mod.Log("Vance journal: " + VanceJournal.Steps.Length + " entries added to \"Room One\".");
        }
        catch (Exception error) { Mod.Error("Vance journal: adding the entries failed: " + error); }
    }
}
