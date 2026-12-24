using Based.Content;
using Based.UI;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI.Phone;
using Il2CppScheduleOne.UI.Phone.ContactsApp;
using S1API.Quests;
using S1API.Quests.Constants;
using UnityEngine;

namespace Based.Runtime;

// The journal pages that point at hidden builds. A page opens once the vendor told the player about a missed night (the
// build's notice cycle is set) while the build still waits, and ends with the find. Every peer derives its page from the
// synced state, so the page holds nothing of its own.
internal static class FindQuests
{
    private const float Interval = 1f;
    private static readonly HashSet<string> Logged = new();
    private static float _next;

    internal static void Reset()
    {
        Logged.Clear();
        _next = 0;
    }

    internal static void Tick(IEnumerable<SiteDefinition> sites)
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + Interval;
        if (Il2CppScheduleOne.PlayerScripts.Player.Local == null || !PlayerSingleton<JournalApp>.InstanceExists || !PlayerSingleton<ContactsApp>.InstanceExists)
        {
            LogOnce("phone", "Find pages wait for the player's phone.");
            return;
        }
        foreach (var site in sites)
            foreach (var followUp in site.FollowUps)
                if (followUp.Find != null) Reconcile(site, followUp.UpgradeId, followUp.Find);
    }

    private static void Reconcile(SiteDefinition site, string upgradeId, SiteFind find)
    {
        var state = Mod.Engine.GetUpgrade(site.Base.Id, upgradeId);
        string title = Text.T(find.Title);
        string name = site.Base.Id + "/" + upgradeId;
        var quest = QuestManager.GetQuestByName(title);
        if (!state.Discovered && StorySwitch.Off)
        {
            StorySwitch.Withdraw(quest, title);
            return;
        }
        if (state.Discovered)
        {
            if (quest == null) return;
            foreach (var entry in quest.QuestEntries)
                if (entry.State != QuestState.Completed) entry.Complete();
            if (QuestManager.GetQuestByName(title) != null) quest.Complete();
            LogOnce("done:" + name, "Find page of " + name + " completed: the build was found.");
            return;
        }
        string closed = !Mod.Engine.IsRevealReady(site.Base.Id, upgradeId) ? "the build is not waiting to be found"
            : state.NoticeCycle < 0 ? "no missed night yet" : "";
        if (closed.Length > 0)
        {
            LogOnce("closed:" + name + ":" + closed, "Find page of " + name + " stays closed: " + closed + ".");
            return;
        }
        if (quest == null)
        {
            // A page the player finished or the game ended stays ended.
            if (Il2CppScheduleOne.Quests.Quest.GetQuest(title) is { State: not (Il2CppScheduleOne.Quests.EQuestState.Active or Il2CppScheduleOne.Quests.EQuestState.Inactive) })
                return;
            QuestManager.CreateQuest(find.QuestType);
            Mod.Log("Find page of " + name + " started after the missed night of sleep cycle " + state.NoticeCycle + ".");
            return;
        }
        var entries = quest.QuestEntries;
        // S1API adds the entries a frame or two after the quest was created.
        if (entries.Count != 1) return;
        string entryTitle = Text.T(find.Entry);
        if (entries[0].Title != entryTitle) entries[0].Title = entryTitle;
        if (entries[0].State != QuestState.Active) entries[0].SetState(QuestState.Active);
    }

    private static void LogOnce(string key, string message)
    {
        if (Logged.Add(key)) Mod.Log(message);
    }
}

// The journal page of one hidden build while it waits to be found. FindQuests sets its entry from the synced state.
public abstract class FindQuest : Quest
{
    protected abstract string BaseId { get; }
    protected abstract string UpgradeId { get; }

    private SiteFind Find => Mod.Sites.First(s => s.Base.Id == BaseId).FollowUp(UpgradeId)!.Find!;

    protected override string Title => Text.T(Find.Title);
    protected override string Description => Text.T(Find.Description);
    protected override bool AutoBegin => true;
    protected override Sprite? QuestIcon => ConstructionQuest.Icon;

    // The layout stays fixed because the game restores entry states by index.
    protected override void OnCreated()
    {
        base.OnCreated();
        AddEntry(Text.T(Find.Entry), Find.Marker);
    }
}
