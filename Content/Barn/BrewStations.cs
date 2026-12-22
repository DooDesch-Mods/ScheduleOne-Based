using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.ItemFramework;
using Il2CppScheduleOne.ObjectScripts;
using Il2CppScheduleOne.UI.Stations;
using S1API.Building;
using S1API.Items;
using UnityEngine;
using ItemInstance = Il2CppScheduleOne.ItemFramework.ItemInstance;
using Object = UnityEngine.Object;
using NativeItem = Il2CppScheduleOne.ItemFramework.ItemDefinition;
using NativeRegistry = Il2CppScheduleOne.Registry;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// The brew kettle (ears of black rye to black wort) and the beer barrel (wort to bottles of Last Rites). Both are S1API
// copies of the game's cauldron, so placing, slots, cook time, saving, co-op and a chemist's work are the game's own; the
// patches below answer only for a cauldron whose item is one of these two. S1API takes no cauldron recipes (its issue 152).
//
// Both work in two rounds. The first leaves its product in the slot that holds the cauldron's gasoline: wort in the kettle,
// young beer in the barrel. The second takes it out by hand: the kettle is drained into the bucket, the barrel is tapped.
// Which round runs is read from that slot alone, so it is saved and synced like any other item.
internal static class BrewStations
{
    // Saved with placed items and inventories; never rename them.
    internal const string KettleId = "based_brewkettle", BarrelId = "based_beerbarrel";
    internal const float KettlePrice = 2500f, BarrelPrice = 1200f;
    internal const int EarsNeeded = 8, KettleMinutes = 240, BarrelMinutes = 1440, TapMinutes = 1;

    private static readonly Dictionary<string, S1API.Items.Buildable.BuildableItemDefinition> Kept = new();
    private static readonly Dictionary<string, NativeItem> Built = new();
    private static bool _listening, _failed;

    internal static bool Ready => !_failed && Built.Count == 2;

    // -------------------------------------------------------------------------------------------------------------------
    // The items
    // -------------------------------------------------------------------------------------------------------------------

    // With every Main scene, before the save's items are read: the game drops runtime items at each scene change.
    internal static void Register()
    {
        if (_failed) return;
        if (!_listening)
        {
            _listening = true;
            BuildEvents.OnBuildableItemInitialized += Appeared;
        }
        if (Built.Count == 0)
        {
            try
            {
                Build(KettleId, "Brew Kettle", "A copper kettle on bricks with its own grain mill. Turns black rye into wort.", KettlePrice);
                Build(BarrelId, "Beer Barrel", "An oak barrel on a rack. Wort goes in, a day later you hammer in the tap.", BarrelPrice);
            }
            catch (Exception error)
            {
                _failed = true;
                Mod.Error("The brew kettle and the beer barrel could not be built; nobody can brew: " + error);
                return;
            }
        }
        int back = 0;
        foreach (var pair in Built)
        {
            if (pair.Value == null) { Mod.Error("Brewing: " + pair.Key + " lost its definition after the scene change."); continue; }
            if (NativeRegistry.ItemExists(pair.Key)) continue;
            NativeRegistry.Instance.AddToRegistry(pair.Value);
            back++;
        }
        Mod.Log("Brewing: " + string.Join(", ", Built.Keys) + " registered, " + back + " put back into the registry.");
    }

    private static void Build(string id, string name, string description, float price)
    {
        var builder = S1API.Items.Buildable.BuildableItemCreator.CloneFrom("cauldron")
            .WithBasicInfo(id, Text.T(name), Text.T(description), ItemCategory.Equipment).WithPricing(price);
        var icon = BreadModels.Icon(id == KettleId ? "brewkettle" : "beerbarrel");
        if (icon != null) builder.WithIcon(icon);
        builder.WithGhostVisual(ghost => BrewModels.Dress(ghost, id) ?? throw new InvalidOperationException("the ghost of " + id + " took no model"));
        Kept[id] = builder.Build();
        var native = NativeRegistry.GetItem(id) ?? throw new InvalidOperationException(id + " is missing from the registry after its build");
        native.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Built[id] = native;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // What a station takes and gives
    // -------------------------------------------------------------------------------------------------------------------

    internal static string? IdOf(Cauldron? station)
    {
        string? id = station != null && station.ItemInstance != null ? station.ItemInstance.ID : null;
        return id is KettleId or BarrelId ? id : null;
    }

    internal static string InputOf(string id) => id == KettleId ? BlackRye.EarId : Beer.WortId;
    private static int NeedOf(string id) => id == KettleId ? EarsNeeded : 1;

    /// <summary>The first round is over: the kettle waits to be drained, the barrel for its tap.</summary>
    internal static bool WaitsForTap(Cauldron station) => station.LiquidSlot != null && station.LiquidSlot.Quantity > 0;

    // Runs for every station in the world, on the host and on clients, when it is built and before its save is read into it.
    private static void Appeared(BuildEventArgs args)
    {
        if (args.ItemId is not (KettleId or BarrelId) || args.GameObject == null) return;
        var station = args.GameObject.GetComponent<Cauldron>();
        if (station == null || station.IngredientSlots == null || station.LiquidSlot == null)
        {
            Mod.Error("Brewing: " + args.ItemId + " came up without the cauldron's slots; it takes nothing.");
            return;
        }
        foreach (var slot in station.IngredientSlots) Accept(slot, InputOf(args.ItemId!));
        // The host alone puts the first round's product there.
        Accept(station.LiquidSlot, args.ItemId == KettleId ? Beer.WortId : Beer.YoungId);
        SetTime(station);
        BrewModels.Appeared(station, args.ItemId!);
        if (args.ItemId == BarrelId && station.CameraPosition != null)
        {
            // The panel looks at the barrel's front.
            station.CameraPosition.localPosition = new Vector3(0f, 1.18f, 1.42f);
            station.CameraPosition.localRotation = Quaternion.LookRotation(new Vector3(0f, -.42f, -1f));
        }
        Mod.Log("Brewing: " + args.ItemId + " stands at " + station.transform.position.ToString("F2") + ".");
    }

    private static void Accept(ItemSlot slot, string id)
    {
        slot.HardFilters.Clear();
        var ids = new Il2CppSystem.Collections.Generic.List<string>();
        ids.Add(id);
        slot.AddFilter(new ItemFilter_ID(ids));
    }

    // A chemist reads the time from the station when the work is done.
    private static void SetTime(Cauldron station) =>
        station.CookTime = WaitsForTap(station) ? TapMinutes : IdOf(station) == KettleId ? KettleMinutes : BarrelMinutes;

    private static int Have(Cauldron station)
    {
        int count = 0;
        foreach (var slot in station.IngredientSlots) count += slot.Quantity;
        return count;
    }

    // What the running or the next round leaves in the station, and in which slot.
    private static (ItemInstance? Item, ItemSlot Slot) Result(Cauldron station, string id, EQuality quality)
    {
        if (id == KettleId) return (Beer.Wort(quality), WaitsForTap(station) ? station.OutputSlot : station.LiquidSlot);
        if (!WaitsForTap(station)) return (Beer.Young(quality), station.LiquidSlot);
        return (Beer.Bottles(station.LiquidSlot.Quantity, quality), station.OutputSlot);
    }

    internal static Cauldron.EState State(Cauldron station, string id)
    {
        if (station.RemainingCookTime > 0) return Cauldron.EState.Cooking;
        SetTime(station);
        if (!WaitsForTap(station) && Have(station) < NeedOf(id)) return Cauldron.EState.MissingIngredients;
        var (item, slot) = Result(station, id, EQuality.Standard);
        return item == null || slot.GetCapacityForItem(item) < item.Quantity ? Cauldron.EState.OutputFull : Cauldron.EState.Ready;
    }

    // Takes one round's ingredients out of the slots; the worst of them decides the quality.
    internal static EQuality Take(Cauldron station, string id)
    {
        SetTime(station);
        // The first round's product stays in its slot until the second is over: it tells the rounds apart.
        if (WaitsForTap(station)) return QualityOf(station.LiquidSlot.ItemInstance);
        var worst = EQuality.Heavenly;
        int left = NeedOf(id);
        for (int i = station.IngredientSlots.Length - 1; i >= 0 && left > 0; i--)
        {
            var slot = station.IngredientSlots[i];
            if (slot.Quantity <= 0) continue;
            var quality = QualityOf(slot.ItemInstance);
            if (quality < worst) worst = quality;
            int now = Math.Min(left, slot.Quantity);
            slot.ChangeQuantity(-now);
            left -= now;
        }
        if (left > 0) Mod.Warn("Brewing: " + id + " started with " + left + " of " + NeedOf(id) + " missing.");
        return worst;
    }

    private static EQuality QualityOf(ItemInstance? item) => item?.TryCast<Il2CppScheduleOne.ItemFramework.QualityItemInstance>()?.Quality ?? EQuality.Standard;

    // The host's part when the time is up.
    internal static void Give(Cauldron station, string id)
    {
        var (item, slot) = Result(station, id, station.InputQuality);
        if (item == null)
        {
            Mod.Error("Brewing: " + id + " is done but its product is missing; the round is lost.");
            return;
        }
        bool last = slot.Pointer == station.OutputSlot.Pointer;
        if (last) station.LiquidSlot.ChangeQuantity(-station.LiquidSlot.Quantity);
        slot.InsertItem(item);
        SetTime(station);
        if (last) BrewGear.Made(id, item.ID);
        Mod.Log("Brewing: " + id + " gives " + item.Quantity + " x " + item.ID + ", quality " + QualityOf(item) + ".");
    }

    internal static string Missing(string id) => id == KettleId
        ? Text.T("Insert <color=#FFC73D>{0}x</color> black rye", EarsNeeded)
        : Text.T("Insert <color=#FFC73D>1x</color> black wort");

    internal static string Working(Cauldron station, string id)
    {
        string time = Left(station);
        if (WaitsForTap(station)) return id == KettleId ? Text.T("The last drops") : Text.T("The foam settles");
        return id == KettleId ? Text.T("Simmering, {0} left", time) : Text.T("Fermenting, {0} left", time);
    }

    private static string Left(Cauldron station) => station.RemainingCookTime / 60 + ":" + (station.RemainingCookTime % 60).ToString("00") + " h";

    internal static string Ready_(string id) => id == KettleId ? Text.T("Ready to drain") : Text.T("Ready to tap");

    /// <summary>The words over the station; empty while there is nothing to wait for and nothing to do.</summary>
    internal static string Words(Cauldron station, string id)
    {
        if (station.RemainingCookTime > 0)
            return WaitsForTap(station) ? "" : Working(station, id) + "\n<size=65%><color=#C9BFA8>" + (id == KettleId ? Text.T("Then drain it into the bucket") : Text.T("Then hammer in the tap")) + "</color></size>";
        return WaitsForTap(station) ? "<color=#9CF07A>" + Ready_(id) + "</color>" : "";
    }

    /// <summary>The player's work at the station is done: takes the ingredients and starts the time on every peer.</summary>
    internal static void Start(Cauldron station, int better)
    {
        string? id = IdOf(station);
        if (id == null || State(station, id) != Cauldron.EState.Ready)
        {
            Mod.Warn("Brewing: the station is not ready any more; nothing was taken.");
            return;
        }
        int minutes = station.CookTime;
        int quality = Mathf.Clamp((int)Take(station, id) + better, (int)EQuality.Trash, (int)EQuality.Heavenly);
        station.SendCookOperation(minutes, (EQuality)quality);
        Mod.Log("Brewing: " + id + " works for " + minutes + " min at quality " + (EQuality)quality + ".");
    }

    internal static string Describe() => "brewing: registry " + NativeRegistry.ItemExists(KettleId) + "/" + NativeRegistry.ItemExists(BarrelId) + string.Concat(
        Object.FindObjectsOfType<Cauldron>().Select(s => (Station: s, Id: IdOf(s))).Where(s => s.Id != null).Select(s =>
            " | " + s.Id + " at " + s.Station.transform.position.ToString("F2") + ": " + State(s.Station, s.Id!) + ", in " + Have(s.Station) + ", young " + s.Station.LiquidSlot.Quantity
            + ", out " + s.Station.OutputSlot.Quantity + (s.Station.OutputSlot.ItemInstance != null ? " " + s.Station.OutputSlot.ItemInstance.ID + " " + QualityOf(s.Station.OutputSlot.ItemInstance) : "")
            + ", left " + s.Station.RemainingCookTime + " min of " + s.Station.CookTime));
}

[HarmonyPatch(typeof(Cauldron), nameof(Cauldron.GetState))]
internal static class BrewStatePatch
{
    private static bool Prefix(Cauldron __instance, ref Cauldron.EState __result)
    {
        string? id = BrewStations.IdOf(__instance);
        if (id == null) return true;
        __result = BrewStations.State(__instance, id);
        return false;
    }
}

[HarmonyPatch(typeof(Cauldron), nameof(Cauldron.RemoveIngredients))]
internal static class BrewTakePatch
{
    private static bool Prefix(Cauldron __instance, ref EQuality __result)
    {
        string? id = BrewStations.IdOf(__instance);
        if (id == null) return true;
        __result = BrewStations.Take(__instance, id);
        return false;
    }
}

// The end of a round arrives here on every peer; the game's compiled code carries the logic behind it inline.
[HarmonyPatch(typeof(Cauldron), nameof(Cauldron.RpcReader___Observers_FinishCookOperation_2166136261))]
internal static class BrewFinishPatch
{
    private static bool Prefix(Cauldron __instance)
    {
        string? id = BrewStations.IdOf(__instance);
        if (id == null || !__instance.IsClientInitialized) return true;
        // Every peer counts the minutes itself; one that is behind the host would still call the station busy.
        __instance.RemainingCookTime = 0;
        if (Runtime.NativeBus.IsHost) BrewStations.Give(__instance, id);
        if (__instance.CauldronFillable != null) __instance.CauldronFillable.ResetContents();
        __instance.onCookEnd?.Invoke();
        return false;
    }
}

// The cauldron's panel for the two stations: its own words, no gasoline slot, and the button opens the brewing by hand.
[HarmonyPatch(typeof(CauldronInterface), nameof(CauldronInterface.Update))]
internal static class BrewPanelPatch
{
    private static bool _ours;
    private static string _named = "";
    private static readonly List<(Il2CppTMPro.TextMeshProUGUI Label, string Was, bool Title)> Labels = new();

    // The panel's title and the name of the slot are fixed texts of the cauldron.
    private static void Name(CauldronInterface panel, string? id)
    {
        if (_named == (id ?? "") || !panel.IsOpen) return;
        Labels.RemoveAll(l => l.Label == null);
        if (Labels.Count == 0 && id != null)
        {
            foreach (var label in panel.GetComponentsInChildren<Il2CppTMPro.TextMeshProUGUI>(true))
            {
                string text = label.text ?? "";
                bool title = string.Equals(text.Trim(), "Cauldron", StringComparison.OrdinalIgnoreCase) || label.name == "Title";
                if (title || text.Contains("Coca", StringComparison.OrdinalIgnoreCase) && label != panel.InstructionLabel) Labels.Add((label, text, title));
            }
            if (Labels.Count < 2) MotelRoom.VanceStory.WarnOnce("brew-panel", "Brewing: only " + Labels.Count + " of the cauldron panel's 2 names were found; the panel keeps the cauldron's words.");
        }
        _named = id ?? "";
        foreach (var (label, was, title) in Labels)
            label.text = id == null ? was : NativeRegistry.GetItem(title ? id : BrewStations.InputOf(id))?.Name ?? was;
    }

    private static bool Prefix(CauldronInterface __instance)
    {
        var station = __instance.IsOpen ? __instance.Cauldron : null;
        string? id = BrewStations.IdOf(station);
        if (__instance.LiquidSlotUI != null && (id != null) != _ours && (id != null || __instance.IsOpen))
        {
            _ours = id != null;
            __instance.LiquidSlotUI.gameObject.SetActive(!_ours);
        }
        Name(__instance, id);
        if (id == null || station == null) return true;
        var state = BrewStations.State(station, id);
        bool ready = state == Cauldron.EState.Ready;
        __instance.BeginButton.interactable = ready;
        __instance.InstructionLabel.enabled = !ready || BrewStations.WaitsForTap(station);
        __instance.InstructionLabel.text = state switch
        {
            Cauldron.EState.Ready => BrewStations.Ready_(id),
            Cauldron.EState.Cooking => BrewStations.Working(station, id),
            Cauldron.EState.OutputFull => Text.T("Output is full"),
            _ => BrewStations.Missing(id)
        };
        return false;
    }
}

[HarmonyPatch(typeof(CauldronInterface), nameof(CauldronInterface.BeginButtonPressed))]
internal static class BrewBeginPatch
{
    private static bool Prefix(CauldronInterface __instance)
    {
        var station = __instance.Cauldron;
        if (BrewStations.IdOf(station) == null) return true;
        if (!__instance.BeginButton.interactable) return false;
        BrewWork.Fresh();
        BrewWork.Begin(station);
        return false;
    }
}
