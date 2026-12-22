using Based.Content;
using Based.Core;
using Based.UI;
using Il2CppScheduleOne.Dialogue;
using S1API.Money;
using UnityEngine.Events;

namespace Based.Runtime;

// Jen sells the sewer key in vanilla, so she hands out the plan of the Sewer Office builds and keeps its copy. She
// has no estate agent menu like Ray: both entries are controller choices, shown only while they apply.
internal static class JenDesk
{
    internal const string JenId = "jen_heard";
    private const string ExpandContainer = "based_jen_expand";
    private const string HeldContainer = "based_jen_held_";
    private const string CopyContainer = "based_jen_plans";
    private const string CopyChoice = "based_jen_copy_";
    private const string NeverMind = "based_jen_never_mind";
    private const string ExpandEntry = "About the sewer office...";
    private const string CopyEntry = "I lost my building plans.";
    private const float WarnAfter = 30f;
    private static S1API.Entities.NPC? _jen;
    private static DialogueHandler? _handler;
    private static DialogueController.DialogueChoice? _expand, _copy;
    private static bool _missingReported, _expandOffered, _copyOffered;
    private static readonly Dictionary<string, string> LastWithheld = new(StringComparer.Ordinal);

    internal static IEnumerable<SiteDefinition> Sites => Mod.Sites.Where(s => s.VendorNpcId == JenId);

    internal static void Reset()
    {
        _jen = null;
        _handler = null;
        _expand = _copy = null;
        _missingReported = _expandOffered = _copyOffered = false;
        LastWithheld.Clear();
    }

    // Runs once a second while a save is loaded.
    internal static void Tick(float sinceLoad)
    {
        if (!Sites.Any()) return;
        if (_handler == null && !Bind(sinceLoad)) return;
        bool expand = Expandable().Length > 0;
        if (expand != _expandOffered) Mod.Log(expand ? "Jen offers the sewer office builds." : "Jen offers no sewer office builds.");
        _expandOffered = expand;
        _expand!.Enabled = expand || Held() != null;
        bool copy = Copyable().Length > 0;
        if (copy != _copyOffered) Mod.Log(copy ? "Jen offers copies of the sewer office plan." : "Jen has no sewer office plan to copy.");
        _copyOffered = copy;
        _copy!.Enabled = copy;
    }

    // Owned, with something left to build, and nothing of Jen's own holding it back.
    private static SiteDefinition[] Expandable() => Sites
        .Where(site => Ready(site) && Mod.Owns(site) && site.BuildIds.Any(id => Mod.StageOf(site, id) != UpgradeStage.Complete))
        .ToArray();

    // Owned while her condition still holds the builds back: her entry answers with the condition and sells nothing.
    private static SiteDefinition? Held() => Sites.FirstOrDefault(site => site.WithheldLine.Length > 0 && Mod.Owns(site) && !Ready(site));

    private static SiteDefinition[] Copyable() => Sites
        .Where(site => !ProjectFolder.Present(site) && Mod.Owns(site) &&
            Mod.Engine.GetUpgrade(site.Base.Id, site.UpgradeId).Stage != UpgradeStage.RightsMissing)
        .ToArray();

    private static bool Ready(SiteDefinition site)
    {
        string why = site.Withheld?.Invoke() ?? "";
        if (!LastWithheld.TryGetValue(site.Base.Id, out string? last) || last != why)
        {
            LastWithheld[site.Base.Id] = why;
            Mod.Log(why.Length == 0 ? "Jen's condition for " + site.Base.Id + " is met." : "Jen holds back the builds of " + site.Base.Id + ": " + why + ".");
        }
        return why.Length == 0;
    }

    private static bool Bind(float sinceLoad)
    {
        var npc = S1API.Entities.NPC.Get(JenId);
        if (npc == null)
        {
            if (sinceLoad > WarnAfter && !_missingReported)
            {
                Mod.Warn("Jen is missing from this save; the sewer office builds stay unavailable.");
                _missingReported = true;
            }
            return false;
        }
        var controller = npc.gameObject.GetComponentInChildren<DialogueController>(true);
        var handler = npc.gameObject.GetComponentInChildren<DialogueHandler>(true);
        if (controller == null || handler == null) throw new InvalidOperationException("Jen has no dialogue controller or handler.");
        _jen = npc;
        _handler = handler;
        foreach (var site in Sites)
        {
            npc.Dialogue.BuildAndRegisterContainer(site.VendorContainerId, b => b.AddNode("ENTRY", Text.T(site.VendorLine)));
            if (site.WithheldLine.Length > 0)
                npc.Dialogue.BuildAndRegisterContainer(HeldContainer + site.Base.Id, b => b.AddNode("ENTRY", Text.T(site.WithheldLine)));
            Mod.RegisterMenuVendor(site, npc, handler);
            var chosen = site;
            npc.Dialogue.OnChoiceSelected(CopyChoice + site.Base.Id, () => Sell(chosen));
        }
        npc.Dialogue.OnChoiceSelected(NeverMind, () => Mod.Log("The player left Jen without a copy of the plan."));
        _expand = AddChoice(controller, ExpandEntry, BuildExpand(), PrepareExpand);
        _copy = AddChoice(controller, CopyEntry, BuildCopy(), PrepareCopy);
        Mod.Log("Jen's dialogue extended with the builds of " + string.Join(", ", Sites.Select(s => s.Base.Id)) + ".");
        return true;
    }

#if DEBUG
    // baseddiag jen: opens Jen's conversation where she stands, as talking to her does.
    internal static void DebugTalk()
    {
        if (_jen == null) { Mod.Warn("baseddiag jen: Jen is not bound yet."); return; }
        var controller = _jen.gameObject.GetComponentInChildren<DialogueController>(true);
        if (controller == null) { Mod.Warn("baseddiag jen: Jen has no DialogueController."); return; }
        Mod.Log("baseddiag jen: Jen at " + _jen.gameObject.transform.position + ", builds entry " + (_expand?.Enabled ?? false)
            + ", copy entry " + (_copy?.Enabled ?? false) + ", can start " + controller.CanStartDialogue() + ".");
        controller.Interacted();
        Mod.Log("baseddiag jen: Interacted() called on Jen's controller.");
    }
#endif

    private static DialogueController.DialogueChoice AddChoice(DialogueController controller, string text, Conversation conversation, Action prepare)
    {
        var choice = new DialogueController.DialogueChoice
        {
            ChoiceText = Text.T(text),
            Conversation = conversation,
            Priority = 55,
            Enabled = false,
            onChoosen = new UnityEvent()
        };
        choice.onChoosen.AddListener(prepare);
        controller.AddDialogueChoice(choice, 55);
        return choice;
    }

    // The game starts the choice's conversation right after this runs, so the answer matches the moment of asking.
    private static void PrepareExpand()
    {
        try
        {
            _expand!.Conversation = BuildExpand();
            var sites = Expandable();
            if (sites.Length == 0 && Held() is { } held) { Mod.Log("Jen turns the player away from the builds of " + held.Base.Id + ": her condition is not met."); return; }
            if (sites.Length == 0) { Mod.Warn("Jen's builds entry was picked with nothing to offer; no plan opened."); return; }
            Mod.RequestPlan(sites[0]);
            Mod.Log("Jen hands over the plan of " + sites[0].Base.Id + ".");
        }
        catch (Exception error) { Mod.Warn("Jen's builds entry could not be prepared: " + error.Message); }
    }

    private static void PrepareCopy()
    {
        try { _copy!.Conversation = BuildCopy(); }
        catch (Exception error) { Mod.Warn("Jen's plan copy could not be prepared: " + error.Message); }
    }

    // Jen sells for one property, so her answer is that site's own line and the plan opens on it.
    private static Conversation BuildExpand()
    {
        var site = Expandable().FirstOrDefault();
        if (site == null && Held() is { } held) return Find(HeldContainer + held.Base.Id);
        return Find((site ?? Sites.First()).VendorContainerId);
    }

    private static Conversation BuildCopy()
    {
        var sites = Copyable();
        float cash = Money.GetCashBalance();
        string price = "$" + PlanCopies.Price;
        _jen!.Dialogue.BuildAndRegisterContainer(CopyContainer, b =>
        {
            if (cash < PlanCopies.Price)
            {
                Mod.Log("Jen's copy offer: cash " + cash + " is below " + price + "; she asks the player to come back.");
                b.AddNode("ENTRY", Text.T("{0}. Cash. I don't do favours.", price));
            }
            else if (!(sites.Length > 0 ? sites : Sites.ToArray()).Any(ProjectFolder.Fits))
            {
                Mod.Log("Jen's copy offer: the inventory has no room for a folder.");
                b.AddNode("ENTRY", Text.T("Make some room in your pockets first."));
            }
            else
            {
                Mod.Log("Jen's copy offer: " + sites.Length + " plans at " + price + ", cash " + cash + ".");
                b.AddNode("ENTRY", Text.T("I traced it before I gave it to you. {0}.", price), choices =>
                {
                    foreach (var site in sites)
                        choices.Add(CopyChoice + site.Base.Id, Text.T("{0} - {1}", Text.T(site.PropertyName), price), "DONE");
                    choices.Add(NeverMind, Text.T("Never mind."));
                });
                b.AddNode("DONE", Text.T("Don't lose it down a drain."));
            }
        });
        return Find(CopyContainer);
    }

    private static Conversation Find(string containerId)
    {
        for (int i = 0; i < _handler!.dialogueContainers.Count; i++)
            if (_handler.dialogueContainers[i].name == containerId) return _handler.dialogueContainers[i];
        throw new InvalidOperationException("S1API did not register the conversation " + containerId + ".");
    }

    // The folder goes into the pocket first, so a full inventory never costs money.
    private static void Sell(SiteDefinition site)
    {
        try
        {
            if (!Copyable().Contains(site)) { Mod.Warn("Plan copy for " + site.Base.Id + " refused at Jen: the player no longer qualifies."); return; }
            float cash = Money.GetCashBalance();
            if (cash < PlanCopies.Price) { Mod.Warn("Plan copy for " + site.Base.Id + " refused at Jen: cash " + cash + " is below " + PlanCopies.Price + "."); return; }
            string refused = ProjectFolder.Give(site);
            if (refused.Length > 0) { Mod.Warn("Plan copy for " + site.Base.Id + " not handed over by Jen (" + refused + "); no cash taken."); return; }
            Money.ChangeCashBalance(-PlanCopies.Price, true, true);
            Mod.Log("Jen sold a copy of the " + site.Base.Id + " plan for $" + PlanCopies.Price + "; cash " + cash + " -> " + Money.GetCashBalance() + ".");
        }
        catch (Exception error) { Mod.Warn("Plan copy for " + site.Base.Id + " at Jen failed: " + error); }
    }
}
