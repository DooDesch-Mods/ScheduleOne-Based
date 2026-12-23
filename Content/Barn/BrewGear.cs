using Based.Content.MotelRoom;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Dialogue;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.PlayerScripts;
using S1API.Money;
using SideCallSpec = Sideload.Api.CallSpec;
using SideCalls = Sideload.Api.Calls;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// How a player comes to brew. The recipe sticks behind the seed sack in the Barn's cellar. Whoever read it asks for a kettle
// at the hardware stores: Dan has none, Hank clears out old houses and calls a day later. Kettle and barrel come together,
// are paid in the store and stand dusty behind it, where the players fetch them. After that Hank sells more of both.
// The host keeps the facts for the whole world.
internal static class BrewGear
{
    internal const string RecipeFact = "barn.recipe", GearFact = "barn.brewgear", WortFact = "barn.wort", BarrelFact = "barn.barrel";
    // Who was asked (1 Dan, 2 Hank), the day Hank calls plus one, whether his news were heard, whether he was paid.
    private const string AskFact = "barn.brewask", CallFact = "barn.brewcall", NewsFact = "barn.brewnews", PaidFact = "barn.brewpaid";
    private const string RecipeRequest = "barn-recipe", GearRequest = "barn-gear", AskRequest = "barn-brew-ask", NewsRequest = "barn-brew-news", PayRequest = "barn-brew-pay";
    private const string RecipeTitle = "Last Rites";
    private const string RecipeBody = "8 ears of the black\ngrind. no lumps\nwater to the rivets\nstir till it sings\nboil. NOT over!\nlet it simmer, then drain\none day in the barrel\nhammer in the tap\n\ndrink with bread.\nnever alone.   V.";

    private const string DanId = "dan_samwell", HankId = "hank_stevenson", CallId = "based-brew-hank";
    internal const string HankName = "Hank";
    private const string Choice = "based_brew_", NeverMind = "based_brew_never_mind", PayChoice = "based_brew_pay";
    private const float LotPrice = BrewStations.KettlePrice + BrewStations.BarrelPrice, WarnAfter = 30f;
    private const int DanBit = 1, HankBit = 2, CallFrom = 900, CallUntil = 2000;

    private static readonly (string Id, string Name, float Price, int Bit)[] Wares =
    {
        (BrewStations.KettleId, "Brew Kettle", BrewStations.KettlePrice, 1), (BrewStations.BarrelId, "Beer Barrel", BrewStations.BarrelPrice, 2)
    };

    // Before the counters of the two stores, and the grass beside the path behind Hank's.
    internal static readonly Vector3 DanAt = new(-20.52f, -2.9f, 138.67f), HankAt = new(107.29f, 1.1f, 22.76f), LotAt = new(125.75f, 0f, 22.6f);

    // One clerk's part in the game's conversation: a choice that changes with the story.
    private sealed class Clerk
    {
        internal string Id = "", Name = "";
        internal S1API.Entities.NPC? Npc;
        internal DialogueHandler? Handler;
        internal DialogueController.DialogueChoice? Choice;
        internal bool Missing;
        internal string Shown = "";
        internal Func<string> Line = () => "";
        internal Func<Conversation> Talk = null!;
        internal Action Chosen = () => { };
    }

    private static readonly Clerk Dan = new() { Id = DanId, Name = "Dan", Line = DanLine, Talk = DanTalk, Chosen = () => Ask(DanBit) };
    private static readonly Clerk Hank = new() { Id = HankId, Name = "Hank", Line = HankLine, Talk = HankTalk, Chosen = HankChosen };

    private static bool _listening;
    private static float _next, _loaded;
    private static int _ringDay = -1;
    private static GameObject? _lot;
    private static int _lotShows = -1;

    private static int Fact(string key) => Mod.Engine.GetFact(key).Value;
    internal static bool Known => Fact(RecipeFact) > 0;
    internal static bool AskedDan => (Fact(AskFact) & DanBit) != 0;
    internal static bool AskedHank => (Fact(AskFact) & HankBit) != 0;
    internal static bool News => Fact(NewsFact) > 0;
    internal static bool Paid => Fact(PaidFact) > 0;
    internal static bool Bought => Fact(GearFact) == 3;
    internal static bool Brewed => Fact(WortFact) > 0;
    internal static bool Tapped => Fact(BarrelFact) > 0;
    private static bool Open => Known && BarnOffering.CellarDone && BrewStations.Ready;
    private static bool Due => AskedHank && !News && VanceStory.Day + 1 >= Fact(CallFact);

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        VanceStory.Handle(RecipeRequest, (_, player, _) => VanceStory.HostSet(RecipeFact, 1, "the recipe was read by " + player) ? (true, "read") : (false, "not-saved"));
        VanceStory.Handle(AskRequest, (_, player, bit) =>
        {
            if (bit is not (DanBit or HankBit)) return (false, "unknown clerk " + bit);
            if (bit == HankBit && !AskedHank && !VanceStory.HostSet(CallFact, Math.Max(0, VanceStory.Day) + 2, "Hank calls tomorrow")) return (false, "not-saved");
            return VanceStory.HostSet(AskFact, Fact(AskFact) | bit, "asked by " + player) ? (true, "asked") : (false, "not-saved");
        });
        VanceStory.Handle(NewsRequest, (_, player, _) =>
            !AskedHank ? (false, "nobody asked Hank") : VanceStory.HostSet(NewsFact, 1, "Hank's news reached " + player) ? (true, "heard") : (false, "not-saved"));
        // Two players can pay at once; only the first is taken.
        VanceStory.Handle(PayRequest, (_, player, _) =>
            Paid ? (false, "paid already") : VanceStory.HostSet(PaidFact, 1, "paid by " + player) ? (true, "paid") : (false, "not-saved"));
        VanceStory.Handle(GearRequest, (_, player, bit) =>
        {
            if (bit is not (1 or 2)) return (false, "unknown gear " + bit);
            if (!Paid) return (false, "not paid");
            if ((Fact(GearFact) & bit) != 0) return (false, "taken already");
            return VanceStory.HostSet(GearFact, Fact(GearFact) | bit, "taken by " + player) ? (true, "taken") : (false, "not-saved");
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
        // Lying flat the model's top points along +z and it is read from above; here it leans on the niche's back wall and
        // looks out of the niche, all of it in front of the stones.
        root.localPosition = new Vector3(-.285f, .415f, -.262f);
        root.localRotation = Quaternion.LookRotation(new Vector3(.07f, 1f, -.10f), new Vector3(0f, .10f, 1f));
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
            Notices.Send(Text.T(RecipeTitle), Text.T("Ask for a brew kettle at the hardware stores"), BreadModels.Icon("beer"), 7f, true);
        });
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The clerks
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        if (_loaded <= 0f) _loaded = Time.unscaledTime;
        if (!BrewStations.Ready) return;
        Tend(Dan);
        Tend(Hank);
        Phone();
        Lot();
    }

    private static void Tend(Clerk clerk)
    {
        if (clerk.Choice == null && !Bind(clerk)) return;
        string line = Open ? clerk.Line() : "";
        if (line != clerk.Shown) Mod.Log("Brewing gear: " + clerk.Name + (line.Length > 0 ? " can be told \"" + line + "\"." : " has nothing to say."));
        clerk.Shown = line;
        clerk.Choice!.Enabled = line.Length > 0;
        if (line.Length > 0) clerk.Choice.ChoiceText = Text.T(line);
    }

    private static bool Bind(Clerk clerk)
    {
        var npc = S1API.Entities.NPC.Get(clerk.Id);
        var controller = npc?.gameObject.GetComponentInChildren<DialogueController>(true);
        clerk.Handler = npc?.gameObject.GetComponentInChildren<DialogueHandler>(true);
        if (npc == null || controller == null || clerk.Handler == null)
        {
            if (Time.unscaledTime - _loaded > WarnAfter && !clerk.Missing)
            {
                Mod.Warn("Brewing gear: " + clerk.Name + " (" + clerk.Id + ") is " + (npc == null ? "missing from this save" : "built without a dialogue") + "; nobody can ask there.");
                clerk.Missing = true;
            }
            return false;
        }
        clerk.Npc = npc;
        if (clerk == Hank)
        {
            npc.Dialogue.OnChoiceSelected(PayChoice, Pay);
            foreach (var ware in Wares) npc.Dialogue.OnChoiceSelected(Choice + ware.Id, () => Sell(ware.Id));
            npc.Dialogue.OnChoiceSelected(NeverMind, () => Mod.Log("The player left Hank without brewing gear."));
        }
        var choice = new DialogueController.DialogueChoice { ChoiceText = " ", Conversation = clerk.Talk(), Priority = 54, Enabled = false, onChoosen = new UnityEvent() };
        choice.onChoosen.AddListener((Action)(() =>
        {
            // The game starts the choice's conversation right after this runs, so it is built from what holds now.
            try
            {
                choice.Conversation = clerk.Talk();
                clerk.Chosen();
            }
            catch (Exception error) { Mod.Error("Brewing gear: the talk with " + clerk.Name + " could not be prepared: " + error); }
        }));
        controller.AddDialogueChoice(choice, 54);
        clerk.Choice = choice;
        Mod.Log("Brewing gear: " + clerk.Name + "'s dialogue extended.");
        return true;
    }

    private static Conversation Say(Clerk clerk, string id, Action<S1API.Entities.Dialogue.DialogueContainerBuilder> build)
    {
        id = Choice + clerk.Name.ToLowerInvariant() + "_" + id;
        clerk.Npc!.Dialogue.BuildAndRegisterContainer(id, build);
        for (int i = 0; i < clerk.Handler!.dialogueContainers.Count; i++)
            if (clerk.Handler.dialogueContainers[i].name == id) return clerk.Handler.dialogueContainers[i];
        throw new InvalidOperationException("S1API did not register the conversation " + id + ".");
    }

    // Dan knows nothing; once Hank was asked there is no reason to ask Dan.
    private static string DanLine() => AskedDan || AskedHank ? "" : "Do you sell brew kettles?";
    private static Conversation DanTalk() => Say(Dan, "ask", b => b.AddNode("ENTRY", Text.T("A brew kettle? I sell hammers. Nobody has brewed up here since my grandfather. Try Hank, he drags everything home.")));

    private static string HankLine() =>
        !AskedHank ? "I need a kettle. The kind you brew in." : !News && !Due ? "Any luck with the kettle?" : !Paid ? "I am here for the kettle and the barrel." : Bought ? "I need another kettle or barrel." : "";

    private static void HankChosen()
    {
        if (!AskedHank) Ask(HankBit);
        else if (Due) Heard("told in the store");
    }

    private static string Cash(float price) => "$" + price.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    private static Conversation HankTalk()
    {
        float cash = Money.GetCashBalance();
        if (!AskedHank) return Say(Hank, "ask", b => b.AddNode("ENTRY", Text.T("New? Nobody makes those any more. But I clear out old houses now and then. If I find one, I call you.")));
        if (!News && !Due) return Say(Hank, "wait", b => b.AddNode("ENTRY", Text.T("Not yet. I said I call.")));
        if (!Paid)
            return Say(Hank, "lot", b =>
            {
                if (cash < LotPrice)
                {
                    b.AddNode("ENTRY", Text.T("{0} for both, and I only take cash. Come back when you have it.", Cash(LotPrice)));
                    return;
                }
                b.AddNode("ENTRY", Text.T("Copper, oak and forty years of dust. {0} for both.", Cash(LotPrice)), choices =>
                {
                    choices.Add(PayChoice, Text.T("Here is the money. ({0})", Cash(LotPrice)), "DONE");
                    choices.Add(NeverMind, Text.T("Never mind."));
                });
                b.AddNode("DONE", Text.T("They stand behind the store. You carry."));
            });
        return Say(Hank, "more", b =>
        {
            if (cash < Wares.Min(w => w.Price))
            {
                b.AddNode("ENTRY", Text.T("The kettle is {0}, the barrel {1}. Cash. Come back when you have it.", Cash(BrewStations.KettlePrice), Cash(BrewStations.BarrelPrice)));
                return;
            }
            b.AddNode("ENTRY", Text.T("Funny. The next cellar was full of them."), choices =>
            {
                foreach (var ware in Wares)
                    if (cash >= ware.Price) choices.Add(Choice + ware.Id, Text.T("{0} - {1}", Text.T(ware.Name), Cash(ware.Price)), "DONE");
                choices.Add(NeverMind, Text.T("Never mind."));
            });
            b.AddNode("DONE", Text.T("Lift with your legs."));
        });
    }

    internal static void Ask(int bit) => VanceStory.Request(AskRequest, bit, (ok, reason) =>
    {
        if (!ok) Mod.Error("Brewing gear: the host did not note who was asked: " + reason + ".");
    });

    // -------------------------------------------------------------------------------------------------------------------
    // Hank's call
    // -------------------------------------------------------------------------------------------------------------------

    private static void Phone()
    {
        if (!Due || !Open)
        {
            // Another player picked up, or he was asked in the store.
            if (News && _ringDay >= 0 && SideCalls.Available && SideCalls.IsRinging(CallId)) SideCalls.Withdraw(CallId, "the news is known");
            if (News) _ringDay = -1;
            return;
        }
        if (!NetworkSingleton<TimeManager>.InstanceExists || _ringDay == VanceStory.Day) return;
        int time = NetworkSingleton<TimeManager>.Instance.CurrentTime;
        var player = Player.Local;
        if (time < CallFrom || time >= CallUntil || player == null || player.IsSleeping || VanceTripWorld.Inside || BrewWork.Active) return;
        _ringDay = VanceStory.Day;
        Ring();
    }

    private static void Ring()
    {
        if (!SideCalls.Available)
        {
            VanceStory.WarnOnce("brew-call", "Brewing gear: Sideload phone calls are not available; Hank's news come as a notice.");
            Notices.Send(Text.T("Handy Hank's"), Text.T("The kettle is here. Come by the store"), BreadModels.Icon("brewkettle"), 8f, true);
            Heard("a notice instead of the call");
            return;
        }
        var spec = new SideCallSpec
        {
            CallerName = Text.T(HankName),
            Lines = new[]
            {
                Text.T("Hank here, from Handy Hank's."),
                Text.T("I cleared out a dead farmer's cellar today. There is your kettle, and a beer barrel with it."),
                Text.T("{0} for both. Come by the store and bring cash.", Cash(LotPrice))
            },
            Picture = Hank.Npc?.gameObject.GetComponent<Il2CppScheduleOne.NPCs.NPC>()?.MugshotSprite,
            RingAgainIfHungUp = true,
            RingForSeconds = 25f
        };
        var handle = SideCalls.Ring(CallId, spec);
        handle.OnAnswered(() => Heard("answered on the phone"));
        handle.OnMissed(() => Mod.Log("Brewing gear: Hank's call rang out; he calls again tomorrow."));
        handle.OnDeclined(() => Mod.Log("Brewing gear: Hank's call was declined; he calls again tomorrow."));
        if (handle.Placed) Mod.Log("Brewing gear: the phone rings, Hank calls.");
        else Mod.Warn("Brewing gear: Sideload did not place Hank's call; he tells it in the store.");
    }

    internal static void Heard(string how) => VanceStory.Request(NewsRequest, 0, (ok, reason) =>
    {
        if (ok) Mod.Log("Brewing gear: Hank's news were " + how + ".");
        else Mod.Error("Brewing gear: the host did not note Hank's news (" + how + "): " + reason + ".");
    });

    // -------------------------------------------------------------------------------------------------------------------
    // Paying and fetching
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Pay()
    {
        float cash = Money.GetCashBalance();
        if (Paid || cash < LotPrice) { Mod.Warn("Brewing gear: the payment is refused (" + (Paid ? "it was paid already" : "cash " + cash + " is below " + LotPrice) + ")."); return; }
        VanceStory.Request(PayRequest, 0, (ok, reason) =>
        {
            if (!ok) { Mod.Warn("Brewing gear: no cash taken, " + reason + "."); return; }
            Money.ChangeCashBalance(-LotPrice, true, true);
            Mod.Log("Brewing gear: Hank got " + Cash(LotPrice) + "; cash " + cash + " -> " + Money.GetCashBalance() + ".");
        });
    }

    // Kettle and barrel behind the store, from Hank's news until they are fetched; every peer draws them from the facts.
    private static void Lot()
    {
        int shows = Open && News ? 3 & ~Fact(GearFact) : 0;
        if (shows == _lotShows && (_lot != null || shows == 0)) return;
        if (_lot != null) Object.Destroy(_lot);
        _lot = null;
        _lotShows = shows;
        if (shows == 0) return;
        _lot = new GameObject("Based_BrewLot");
        _lot.transform.position = LotAt;
        // Their fronts look at the path and the store.
        _lot.transform.rotation = Quaternion.Euler(0f, 270f, 0f);
        // Dust makes the surfaces paler, and under the trees it keeps them from sinking into the shade.
        var dust = new MaterialPropertyBlock();
        dust.SetColor("_BaseColor", new Color(1.45f, 1.38f, 1.24f));
        foreach (var ware in Wares)
        {
            if ((shows & ware.Bit) == 0) continue;
            bool kettle = ware.Bit == 1;
            var part = new GameObject(ware.Id).transform;
            part.SetParent(_lot.transform, false);
            part.localPosition = new Vector3(kettle ? 1.25f : -1.05f, 0f, 0f);
            part.localRotation = Quaternion.Euler(0f, kettle ? 7f : -11f, 0f);
            if (BrewModels.Stand(part, kettle) == 0) Mod.Error("Brewing gear: no model for " + ware.Id + " behind the store; only its prompt marks it.");
            foreach (var renderer in part.GetComponentsInChildren<MeshRenderer>(true)) renderer.SetPropertyBlock(dust);
            VanceTripKit.Interact(part, "Take" + ware.Bit, new Vector3(0f, .70f, 0f), new Vector3(1.5f, 1.5f, 1.0f),
                () => Paid ? Text.T("Take the {0}", Text.T(ware.Name)) : Text.T("Pay Hank in the store first"), () => Take(ware.Bit), () => Paid);
        }
        Mod.Log("Brewing gear: behind Handy Hank's stand " + string.Join(" and ", Wares.Where(w => (shows & w.Bit) != 0).Select(w => w.Id)) + ".");
    }

    internal static void Take(int bit)
    {
        var ware = Wares.First(w => w.Bit == bit);
        if (!VanceFavours.HasRoom(ware.Id, 1))
        {
            Notices.Send(Text.T(ware.Name), Text.T("No room in your pockets."), null, 5f, false);
            return;
        }
        VanceStory.Request(GearRequest, bit, (ok, reason) =>
        {
            if (!ok) { Mod.Warn("Brewing gear: " + ware.Id + " was not taken: " + reason + "."); return; }
            var at = LotAt + Vector3.up * .5f;
            VanceJuice.Burst(VanceJuice.Dirt.Dust, at, .8f, 2f);
            VanceJuice.Sound(at, .5f, "Wood impact 2");
            if (VanceFavours.GiveOrHold(ware.Id)) Mod.Log("Brewing gear: " + ware.Id + " fetched behind Handy Hank's.");
            else Mod.Error("Brewing gear: " + ware.Id + " was fetched but could not be handed over.");
        });
    }

    // A further one over the counter. It goes into the pocket first, so a full inventory never costs money.
    internal static void Sell(string id)
    {
        try
        {
            var ware = Wares.First(w => w.Id == id);
            float cash = Money.GetCashBalance();
            if (!Bought || cash < ware.Price) { Mod.Warn("Brewing gear: " + id + " refused (" + (Bought ? "cash " + cash + " is below " + ware.Price : "the first pair was not fetched yet") + ")."); return; }
            if (!VanceFavours.HasRoom(id, 1))
            {
                Mod.Log("Brewing gear: no room for " + id + ", no cash taken.");
                Notices.Send(Text.T(ware.Name), Text.T("No room in your pockets."), null, 5f, false);
                return;
            }
            if (!VanceFavours.Give(id, 1)) { Mod.Error("Brewing gear: " + id + " was not handed over; no cash taken."); return; }
            Money.ChangeCashBalance(-ware.Price, true, true);
            Mod.Log("Hank sold " + id + " for " + Cash(ware.Price) + "; cash " + cash + " -> " + Money.GetCashBalance() + ".");
        }
        catch (Exception error) { Mod.Error("Brewing gear: selling " + id + " failed: " + error); }
    }

    internal static void Reset()
    {
        foreach (var clerk in new[] { Dan, Hank })
        {
            clerk.Npc = null;
            clerk.Handler = null;
            clerk.Choice = null;
            clerk.Missing = false;
            clerk.Shown = "";
        }
        _next = _loaded = 0f;
        _ringDay = _lotShows = -1;
        if (_lot != null) Object.Destroy(_lot);
        _lot = null;
    }

#if DEBUG
    /// <summary>Starts a clerk's conversation through the entry the game's own interaction calls, or ends it.</summary>
    internal static void DebugTalk(string who)
    {
        var clerk = who.EndsWith("dan") ? Dan : Hank;
        if (clerk.Handler == null) throw new InvalidOperationException(clerk.Name + " has no dialogue yet");
        if (who.StartsWith("end")) clerk.Handler.EndDialogue();
        else clerk.Npc!.gameObject.GetComponentInChildren<DialogueController>(true).Interacted();
    }

    /// <summary>Makes Hank's call due today, as if the night had passed.</summary>
    internal static void DebugDue()
    {
        if (!VanceStory.HostSet(CallFact, Math.Max(0, VanceStory.Day) + 1, "a command")) throw new InvalidOperationException("the call's day was not saved");
        _ringDay = -1;
    }
#endif

    internal static string Describe() => "brew gear: recipe " + Known + ", asked " + Fact(AskFact) + ", due " + Due + ", news " + News + ", paid " + Paid + ", bought " + Fact(GearFact) + ", lot " + Math.Max(0, _lotShows)
        + ", dan \"" + Dan.Shown + "\", hank \"" + Hank.Shown + "\", wort " + Brewed + ", first barrel " + Fact(BarrelFact);
}
