using Based.Content.MotelRoom;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.Dialogue;
using S1API.Money;
using UnityEngine;
using UnityEngine.Events;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// How a player comes to brew: the recipe sticks behind the seed sack in the Barn's cellar, and whoever read it can buy the
// kettle and the barrel from Ray, who put the cellar in. The host keeps the facts for the whole world.
//
// Ray talks in two ways (see PlanCopies): the offer is a controller choice on the street and an extra line in the estate
// agent menu at his office.
internal static class BrewGear
{
    internal const string RecipeFact = "barn.recipe", GearFact = "barn.brewgear", WortFact = "barn.wort", BarrelFact = "barn.barrel";
    private const string RecipeRequest = "barn-recipe", GearRequest = "barn-gear";
    private const string RecipeTitle = "Last Rites";
    private const string RecipeBody = "8 ears of the black\ngrind. no lumps\nwater to the rivets\nstir till it sings\nboil. NOT over!\none day in the barrel\nhammer in the tap\n\ndrink with bread.\nnever alone.   V.";

    private const string ContainerId = "based_ray_brew", OfferLabel = "based_ray_brew_offer", Choice = "based_ray_brew_", NeverMind = "based_ray_brew_never_mind";
    private const string Entry = "I need something to brew in.";
    private const float WarnAfter = 30f;

    private static readonly (string Id, string Name, float Price, int Bit)[] Wares =
    {
        (BrewStations.KettleId, "Brew Kettle", BrewStations.KettlePrice, 1), (BrewStations.BarrelId, "Beer Barrel", BrewStations.BarrelPrice, 2)
    };

    private static bool _listening, _missingReported, _offered;
    private static S1API.Entities.NPC? _ray;
    private static DialogueController? _controller;
    private static DialogueController.DialogueChoice? _choice;
    private static DialogueHandler? _handler;
    private static float _next, _loaded;

    internal static bool Known => Mod.Engine.GetFact(RecipeFact).Value > 0;
    internal static bool Bought => Mod.Engine.GetFact(GearFact).Value == 3;
    internal static bool Brewed => Mod.Engine.GetFact(WortFact).Value > 0;
    internal static bool Tapped => Mod.Engine.GetFact(BarrelFact).Value > 0;
    internal static Vector3 RayAt => _ray != null && _ray.gameObject != null ? _ray.gameObject.transform.position + Vector3.up : BarnOffering.Circle;

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        VanceStory.Handle(RecipeRequest, (_, player, _) => VanceStory.HostSet(RecipeFact, 1, "the recipe was read by " + player) ? (true, "read") : (false, "not-saved"));
        VanceStory.Handle(GearRequest, (_, player, bit) =>
        {
            if (bit is not (1 or 2)) return (false, "unknown gear " + bit);
            return VanceStory.HostSet(GearFact, Mod.Engine.GetFact(GearFact).Value | bit, "bought by " + player) ? (true, "bought") : (false, "not-saved");
        });
    }

    /// <summary>Host: a kettle or a barrel gave its first round.</summary>
    internal static void Made(string id, string item)
    {
        if (id == BrewStations.KettleId) { if (!Brewed) VanceStory.HostSet(WortFact, 1, "the first black wort"); }
        else if (item == Beer.BottleId && !Tapped) VanceStory.HostSet(BarrelFact, Math.Max(0, VanceStory.Day) + 1, "the first barrel was tapped");
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The recipe
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>The sheet between the sack and the niche's back wall; its upper half looks out over the sack.</summary>
    internal static void BuildSheet(Transform parent)
    {
        var root = new GameObject("Recipe").transform;
        root.SetParent(parent, false);
        // Lying flat the model's top points along +z and it is read from above; here it stands and looks into the room.
        root.position = new Vector3(BarnCellar.NicheBack - .055f, BarnCellar.NicheBottom + .31f, -10.60f);
        root.rotation = Quaternion.Euler(0f, 0f, 0f) * Quaternion.LookRotation(new Vector3(.16f, 1f, .13f), new Vector3(-1f, .16f, 0f));
        if (BreadModels.Put("recipe", root, Vector3.zero, Quaternion.identity, 1f) == null)
            Mod.Error("Recipe: no model; only its prompt marks the place behind the sack.");
        VanceTripKit.Interact(root, "ReadRecipe", new Vector3(0f, .03f, .06f), new Vector3(.24f, .10f, .20f), () => Text.T(Known ? "Read the recipe" : "Something is stuck behind the sack"), Read);
    }

    internal static void Read()
    {
        VanceQuestUi.ShowReader(Text.T(RecipeTitle), Text.T(RecipeBody), handwritten: true);
        if (Known) return;
        VanceStory.Request(RecipeRequest, 0, (ok, reason) =>
        {
            if (!ok) { Mod.Error("Recipe: the host did not record it: " + reason + "."); return; }
            Notices.Send(Text.T(RecipeTitle), Text.T("Ray sells the kettle and the barrel"), BreadModels.Icon("beer"), 7f, true);
        });
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Ray
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        if (_loaded <= 0f) _loaded = Time.unscaledTime;
        if (!BrewStations.Ready || _controller == null && !Bind()) return;
        bool offered = Known && BarnOffering.CellarDone;
        if (offered != _offered) Mod.Log(offered ? "Ray sells brewing gear." : "Ray has no brewing gear to sell.");
        _offered = offered;
        _choice!.Enabled = offered;
    }

    private static bool Bind()
    {
        var npc = S1API.Entities.NPC.Get(PlanCopies.RayId);
        if (npc == null)
        {
            if (Time.unscaledTime - _loaded > WarnAfter && !_missingReported)
            {
                Mod.Warn("Ray is missing from this save; nobody sells the brew kettle and the beer barrel.");
                _missingReported = true;
            }
            return false;
        }
        var controller = npc.gameObject.GetComponentInChildren<DialogueController>(true);
        _handler = npc.gameObject.GetComponentInChildren<DialogueHandler>(true);
        if (controller == null || _handler == null) throw new InvalidOperationException("Ray has no dialogue controller or handler.");
        _ray = npc;
        npc.Dialogue.OnChoiceSelected(OfferLabel, Open);
        foreach (var ware in Wares) npc.Dialogue.OnChoiceSelected(Choice + ware.Id, () => Sell(ware.Id));
        npc.Dialogue.OnChoiceSelected(NeverMind, () => Mod.Log("The player left Ray without brewing gear."));
        var choice = new DialogueController.DialogueChoice { ChoiceText = Text.T(Entry), Conversation = Build(), Priority = 54, onChoosen = new UnityEvent() };
        choice.onChoosen.AddListener((Action)Prepare);
        controller.AddDialogueChoice(choice, 54);
        _choice = choice;
        _controller = controller;
        Mod.Log("Ray's dialogue extended with brewing gear.");
        return true;
    }

    // The game starts the choice's conversation right after this runs, so the offer matches the moment of asking.
    private static void Prepare()
    {
        try { _choice!.Conversation = Build(); }
        catch (Exception error) { Mod.Warn("Ray's brewing gear could not be prepared: " + error); }
    }

    // Called for the choice list of every conversation node; only the first menu of Ray's agent conversation gets the entry.
    internal static void AddChoice(DialogueController controller, string nodeLabel, Il2CppSystem.Collections.Generic.List<DialogueChoiceData> choices)
    {
        if (!_offered || !RayAgentMenu.Accepts("Brewing gear", _controller, controller, nodeLabel)) return;
        for (int i = 0; i < choices.Count; i++)
            if (choices[i]?.ChoiceLabel == OfferLabel) return;
        var entry = new DialogueChoiceData { Guid = Guid.NewGuid().ToString(), ChoiceLabel = OfferLabel, ChoiceText = Text.T(Entry) };
        // Before the farewell, which vanilla keeps last.
        choices.Insert(Math.Max(0, choices.Count - 1), entry);
        RayMenuGuard.Added(controller, entry);
        Mod.Log("Ray's menu lists the brewing gear.");
    }

    private static void Open()
    {
        try
        {
            _handler!.StartDialogue(Build());
            Mod.Log("Ray opened the brewing gear.");
        }
        catch (Exception error) { Mod.Warn("Ray's brewing gear could not be opened: " + error); }
    }

    private static string Money_(float price) => "$" + price.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    private static Conversation Build()
    {
        float cash = Money.GetCashBalance();
        _ray!.Dialogue.BuildAndRegisterContainer(ContainerId, b =>
        {
            if (cash < Wares.Min(w => w.Price))
                b.AddNode("ENTRY", Text.T("The kettle is {0}, the barrel {1}. Cash. Come back when you have it.", Money_(BrewStations.KettlePrice), Money_(BrewStations.BarrelPrice)));
            else
            {
                b.AddNode("ENTRY", Text.T("I dug that cellar. I know what fits down the stairs."), choices =>
                {
                    foreach (var ware in Wares)
                        if (cash >= ware.Price) choices.Add(Choice + ware.Id, Text.T("{0} - {1}", Text.T(ware.Name), Money_(ware.Price)), "DONE");
                    choices.Add(NeverMind, Text.T("Never mind."));
                });
                b.AddNode("DONE", Text.T("Lift with your legs. And I was never here."));
            }
        });
        for (int i = 0; i < _handler!.dialogueContainers.Count; i++)
            if (_handler.dialogueContainers[i].name == ContainerId) return _handler.dialogueContainers[i];
        throw new InvalidOperationException("S1API did not register the conversation " + ContainerId + ".");
    }

    // The station goes into the pocket first, so a full inventory never costs money.
    internal static void Sell(string id)
    {
        try
        {
            var ware = Wares.First(w => w.Id == id);
            float cash = Money.GetCashBalance();
            if (!Known || cash < ware.Price) { Mod.Warn("Brewing gear: " + id + " refused (" + (Known ? "cash " + cash + " is below " + ware.Price : "the recipe is not known") + ")."); return; }
            if (!VanceFavours.HasRoom(id, 1))
            {
                Mod.Log("Brewing gear: no room for " + id + ", no cash taken.");
                Notices.Send(Text.T(ware.Name), Text.T("No room in your pockets."), null, 5f, false);
                return;
            }
            if (!VanceFavours.Give(id, 1)) { Mod.Error("Brewing gear: " + id + " was not handed over; no cash taken."); return; }
            Money.ChangeCashBalance(-ware.Price, true, true);
            Mod.Log("Ray sold " + id + " for " + Money_(ware.Price) + "; cash " + cash + " -> " + Money.GetCashBalance() + ".");
            VanceStory.Request(GearRequest, ware.Bit, (ok, reason) =>
            {
                if (!ok) Mod.Warn("Brewing gear: the purchase was not noted for the journal: " + reason + ".");
            });
        }
        catch (Exception error) { Mod.Error("Brewing gear: selling " + id + " failed: " + error); }
    }

    internal static void Reset()
    {
        _ray = null;
        _controller = null;
        _choice = null;
        _handler = null;
        _missingReported = _offered = false;
        _next = _loaded = 0f;
    }

    internal static string Describe() => "brew gear: recipe " + Known + ", offered " + _offered + ", bought " + Mod.Engine.GetFact(GearFact).Value + ", wort " + Brewed + ", first barrel "
        + Mod.Engine.GetFact(BarrelFact).Value;
}
