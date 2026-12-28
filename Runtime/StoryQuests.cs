using Based.Content;
using Based.Core;
using Based.UI;
using Il2CppScheduleOne.Dialogue;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.UI.Phone;
using Il2CppScheduleOne.UI.Phone.ContactsApp;
using S1API.Quests;
using S1API.Quests.Constants;
using UnityEngine;
using UnityEngine.Events;

namespace Based.Runtime;

// The stories that follow finished builds: their journal pages, the vendor's payment choice, and on the host the step
// a settled payment moves the story to. The step lives in the build's synced state, so every peer derives its page and
// its choice from the same snapshot; only the host moves the step.
internal static class StoryQuests
{
    private const float Interval = 1f;
    private const int ChoicePriority = 54;

    private sealed class VendorChoice
    {
        public DialogueController.DialogueChoice Choice = null!;
        public IntPtr Npc;
    }

    private static readonly Dictionary<(SiteDefinition, string), VendorChoice> Choices = new();
    private static readonly HashSet<string> Warned = new();
    private static float _next;

    internal static void Reset()
    {
        Choices.Clear();
        Warned.Clear();
        _next = 0;
    }

    internal static void Tick(IEnumerable<SiteDefinition> sites)
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + Interval;
        bool phone = Il2CppScheduleOne.PlayerScripts.Player.Local != null && PlayerSingleton<JournalApp>.InstanceExists && PlayerSingleton<ContactsApp>.InstanceExists;
        foreach (var site in sites)
            foreach (var story in site.Stories)
            {
                // The story waits: nothing is asked, paid or written while it is off.
                if (StorySwitch.Off) continue;
                if (NativeBus.IsHost && story.Payment != null) SettlePayment(site, story, story.Payment);
                if (story.Payment != null) RefreshChoice(site, story, story.Payment);
                if (story.OwnJournal) continue;
                if (phone) Reconcile(site, story);
                else WarnOnce("phone:" + story.UpgradeId, "Story page of " + story.UpgradeId + " waits for the player's phone.", info: true);
            }
    }

    // Host: a paid permit moves its story on, once.
    private static void SettlePayment(SiteDefinition site, SiteStory story, StoryPayment payment)
    {
        if (Mod.Engine.GetUpgrade(site.Base.Id, payment.PermitId).Stage != UpgradeStage.Complete) return;
        if (Mod.Engine.GetUpgrade(site.Base.Id, story.UpgradeId).StoryStep != payment.OpenAt) return;
        var result = Mod.Engine.AdvanceStory(site.Base.Id, story.UpgradeId, payment.SetsTo);
        string name = site.Base.Id + "/" + story.UpgradeId;
        if (!result.Applied)
        {
            WarnOnce("settle:" + name, "Story of " + name + " not moved by the paid " + payment.PermitId + ": " + result.Reason + ".");
            return;
        }
        Mod.Changed();
        Mod.Log("Story of " + name + " moved to step " + payment.SetsTo + " by the paid " + payment.PermitId + "; revision " + result.Revision + ".");
        if (payment.PaidLine.Length > 0) Secrets.VendorText(site, payment.PaidLine, "payment line of " + payment.PermitId);
    }

    // The vendor offers the payment while the story waits for it.
    private static void RefreshChoice(SiteDefinition site, SiteStory story, StoryPayment payment)
    {
        var key = (site, payment.PermitId);
        var npc = S1API.Entities.NPC.Get(site.VendorNpcId);
        if (npc == null)
        {
            WarnOnce("vendor:" + payment.PermitId, site.VendorNpcId + " is missing from this save; the payment " + payment.PermitId + " has no choice.");
            return;
        }
        if (!Choices.TryGetValue(key, out var entry) || entry.Npc != npc.gameObject.Pointer)
        {
            var added = AddChoice(site, payment, npc);
            if (added == null) return;
            Choices[key] = entry = added;
        }
        bool open = Mod.Owns(site)
            && Mod.Engine.GetUpgrade(site.Base.Id, story.UpgradeId).StoryStep == payment.OpenAt
            && Mod.Engine.GetUpgrade(site.Base.Id, payment.PermitId).Stage != UpgradeStage.Complete;
        if (entry.Choice.Enabled != open)
        {
            entry.Choice.Enabled = open;
            Mod.Log("Payment choice " + payment.PermitId + " at " + site.VendorNpcId + " " + (open ? "offered" : "withdrawn") + ".");
        }
        string text = Text.T(payment.Choice);
        if (entry.Choice.ChoiceText != text) entry.Choice.ChoiceText = text;
    }

    private static VendorChoice? AddChoice(SiteDefinition site, StoryPayment payment, S1API.Entities.NPC npc)
    {
        var controller = npc.gameObject.GetComponentInChildren<DialogueController>(true);
        var handler = npc.gameObject.GetComponentInChildren<DialogueHandler>(true);
        if (controller == null || handler == null)
        {
            WarnOnce("dialogue:" + payment.PermitId, site.VendorNpcId + " has no dialogue controller or handler; the payment " + payment.PermitId + " has no choice.");
            return null;
        }
        npc.Dialogue.BuildAndRegisterContainer(payment.ContainerId, b => b.AddNode("ENTRY", Text.T(payment.Line)));
        Conversation? container = null;
        for (int i = 0; i < handler.dialogueContainers.Count; i++)
            if (handler.dialogueContainers[i].name == payment.ContainerId) container = handler.dialogueContainers[i];
        if (container == null)
        {
            WarnOnce("container:" + payment.PermitId, "S1API did not register the conversation " + payment.ContainerId + "; the payment " + payment.PermitId + " has no choice.");
            return null;
        }
        var choice = new DialogueController.DialogueChoice
        {
            Conversation = container,
            ChoiceText = Text.T(payment.Choice),
            Enabled = false,
            Priority = ChoicePriority,
            onChoosen = new UnityEvent()
        };
        choice.onChoosen.AddListener((UnityAction)(() => Pay(site, payment)));
        controller.AddDialogueChoice(choice, ChoicePriority);
        Mod.Log("Payment choice " + payment.PermitId + " added to " + site.VendorNpcId + ".");
        return new VendorChoice { Choice = choice, Npc = npc.gameObject.Pointer };
    }

    private static void Pay(SiteDefinition site, StoryPayment payment)
    {
        try
        {
            string id = Payments.Request(PurchaseKind.Rights, site.Base.Id, payment.PermitId);
            Mod.Log("Payment " + payment.PermitId + " requested at " + site.VendorNpcId + " (" + id + ").");
        }
        catch (InvalidOperationException refused)
        {
            Mod.Log("Payment " + payment.PermitId + " refused: " + refused.Message);
            Notices.Send(Text.T(site.PropertyName), refused.Message, null, 8f, false);
        }
    }

    // The page opens at its start step and follows the story; it ends once the story passed its last entry.
    private static void Reconcile(SiteDefinition site, SiteStory story)
    {
        int step = Mod.Engine.GetUpgrade(site.Base.Id, story.UpgradeId).StoryStep;
        string title = Text.T(story.Title);
        var quest = QuestManager.GetQuestByName(title);
        string name = site.Base.Id + "/" + story.UpgradeId;
        if (step < story.StartAt) return;
        if (step >= story.Steps.Count)
        {
            if (quest == null) return;
            foreach (var entry in quest.QuestEntries)
                if (entry.State != QuestState.Completed) entry.Complete();
            if (QuestManager.GetQuestByName(title) != null) quest.Complete();
            Mod.Log("Story page of " + name + " completed at step " + step + ".");
            return;
        }
        if (quest == null)
        {
            if (Il2CppScheduleOne.Quests.Quest.GetQuest(title) is { State: not (Il2CppScheduleOne.Quests.EQuestState.Active or Il2CppScheduleOne.Quests.EQuestState.Inactive) })
                return;
            QuestManager.CreateQuest(story.QuestType);
            Mod.Log("Story page of " + name + " started at step " + step + ".");
            return;
        }
        var entries = quest.QuestEntries;
        // S1API adds the entries a frame or two after the quest was created.
        if (entries.Count != story.Steps.Count) return;
        for (int i = 0; i < entries.Count; i++)
        {
            string entryTitle = Text.T(story.Steps[i]);
            if (entries[i].Title != entryTitle) entries[i].Title = entryTitle;
        }
        // The next step starts before the last one ends, or the game could count all as done.
        if (entries[step].State != QuestState.Active) entries[step].SetState(QuestState.Active);
        for (int i = 0; i < entries.Count; i++)
        {
            if (i == step) continue;
            var want = i < step ? QuestState.Completed : QuestState.Inactive;
            if (entries[i].State != want) entries[i].SetState(want);
        }
    }

    private static void WarnOnce(string key, string message, bool info = false)
    {
        if (!Warned.Add(key)) return;
        if (info) Mod.Log(message);
        else Mod.Warn(message);
    }

    internal static string Describe() =>
        "story choices " + Choices.Count + ": " + string.Join(", ", Choices.Select(c => c.Key.Item2 + (c.Value.Choice.Enabled ? " offered" : " closed")));
}

// The journal page of one story. It holds no state of its own: StoryQuests sets its entries from the synced step.
public abstract class StoryQuest : Quest
{
    protected abstract string BaseId { get; }
    protected abstract string UpgradeId { get; }

    private SiteStory Story => Mod.Sites.First(s => s.Base.Id == BaseId).Stories.First(s => s.UpgradeId == UpgradeId);

    protected override string Title => Text.T(Story.Title);
    protected override string Description => Text.T(Story.Description);
    protected override bool AutoBegin => true;
    protected override Sprite? QuestIcon => ConstructionQuest.Icon;

    // The layout stays fixed because the game restores entry states by index.
    protected override void OnCreated()
    {
        base.OnCreated();
        foreach (string step in Story.Steps) AddEntry(Text.T(step));
    }
}
