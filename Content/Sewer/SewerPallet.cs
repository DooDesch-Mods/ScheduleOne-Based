using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.Storage;
using Il2CppScheduleOne.Tiles;
using MapExpansions;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace Based.Content.Sewer;

// The pallet under the loading hatch is the van's cargo seen from below: while a delivery van stands in the alley's bay
// the stand carries exactly the goods in the van, laid out the way Hank's stand lays out its own, and pressing the key at
// the stand opens the van's storage itself. Without a van the stand is empty. Nothing here is saved or synced: every peer
// reads the van's slots, which the game already syncs, and draws its own goods.
//
// The goods sit on copies of the storage grids of Hank's stand, moved by the same offset as the stand's copy, so the
// game's own fitting puts every item where it would lie on Hank's pallet.
internal static class SewerPallet
{
    private const float CheckInterval = .5f;
    private static GameObject? _root;
    private static readonly List<StorageGrid> Grids = new();
    private static readonly List<StoredItem> Shown = new();
    private static int _capacity;
    private static string _contents = "";
    private static float _next;
    private static InteractableObject? _use;
    private static bool _missingLogged;

    private static Vector3 StandFloor => new(SewerDock.HatchX, SewerHall.Floor, SewerDock.HatchZ);

    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        bool built = MapExpansionsApi.IsWorldStateApplied(SewerDefinition.RoomExpansionId)
            && MapExpansionsApi.GetWorldState(SewerDefinition.RoomExpansionId) == SewerDock.RoomState;
        if (!built)
        {
            if (_root != null) Mod.Log("Sewer pallet: the loading hatch is not built on this peer; the stand's goods go.");
            Reset();
            return;
        }
        if (_root == null && !Build()) return;
        var storage = SewerHatch.Van()?.Storage;
        Hover();
        string contents = storage != null ? Describe(storage) : "";
        if (contents == _contents) return;
        if (storage != null && Count(contents) < Count(_contents)) Taken(contents);
        _contents = contents;
        Lay(storage);
    }

    // The van's slots as text, to see when the goods change.
    private static string Describe(StorageEntity storage)
    {
        var parts = new List<string>();
        foreach (var slot in storage.ItemSlots)
            if (slot?.ItemInstance != null && slot.Quantity > 0) parts.Add(slot.ItemInstance.ID + "x" + slot.Quantity);
        return string.Join(",", parts);
    }

    private static int Count(string contents)
    {
        int total = 0;
        foreach (var part in contents.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(part.Substring(part.LastIndexOf('x') + 1), out int n)) total += n;
        return total;
    }

    // Goods left the van: names the worker nearest the stand's pickup point, to tell a pickup below from one at the van.
    private static void Taken(string contents)
    {
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        string who = "no worker";
        float best = float.MaxValue;
        if (manager?.AllEmployees != null)
            foreach (var employee in manager.AllEmployees)
            {
                if (employee == null || employee.Fired) continue;
                float d = Vector3.Distance(employee.transform.position, SewerDock.PickupAt);
                if (d < best) { best = d; who = employee.FirstName; }
            }
        Mod.Log("Sewer pallet: goods left the van [" + _contents + "] -> [" + contents + "]; nearest worker " + who
            + (best < float.MaxValue ? " " + best.ToString("0.00") + " m from the stand's pickup point" : "") + ".");
    }

    private static bool Build()
    {
        var hank = GameObject.Find(SiteKit.StandRoot);
        var visualizer = hank != null ? hank.GetComponent<StorageVisualizer>() : null;
        var sources = visualizer?.StorageGrids;
        if (sources == null || sources.Length == 0)
        {
            if (!_missingLogged) Mod.Error("Sewer pallet: Hank's pallet stand or its storage grids are missing (" + SiteKit.StandRoot + "); the stand under the hatch stays empty.");
            _missingLogged = true;
            return false;
        }
        var root = new GameObject("Based_SewerPallet");
        var shift = StandFloor - SiteKit.StandPivot;
        Grids.Clear();
        _capacity = 0;
        foreach (var source in sources)
        {
            if (source == null) continue;
            var copy = Object.Instantiate(source.gameObject, root.transform);
            copy.name = "Grid " + source.name;
            copy.transform.SetPositionAndRotation(source.transform.position + shift, source.transform.rotation);
            var grid = copy.GetComponent<StorageGrid>();
            if (grid == null)
            {
                Mod.Warn("Sewer pallet: the copy of Hank's grid '" + source.name + "' has no StorageGrid; it is left out.");
                Object.Destroy(copy);
                continue;
            }
            Grids.Add(grid);
            _capacity += grid.GetTotalFootprintSize();
        }
        if (Grids.Count == 0)
        {
            Object.Destroy(root);
            if (!_missingLogged) Mod.Error("Sewer pallet: no storage grid of Hank's stand could be copied; the stand under the hatch stays empty.");
            _missingLogged = true;
            return false;
        }
        _root = root;
        AddUse(root.transform);
        Mod.Log("Sewer pallet: " + Grids.Count + " storage grid(s) of Hank's stand copied onto the stand under the hatch, " + _capacity + " tiles.");
        return true;
    }

    // Draws the goods the van holds, as many of each as the game draws on a stand of this size.
    private static void Lay(StorageEntity? storage)
    {
        Clear();
        if (storage == null)
        {
            Mod.Log("Sewer pallet: no van in the bay; the stand is empty.");
            return;
        }
        var contents = new Il2CppSystem.Collections.Generic.Dictionary<StorableItemInstance, int>();
        foreach (var slot in storage.ItemSlots)
        {
            var item = slot?.ItemInstance?.TryCast<StorableItemInstance>();
            if (item == null || slot!.Quantity <= 0 || contents.ContainsKey(item)) continue;
            contents.Add(item, slot.Quantity);
        }
        var visual = StorageVisualizationUtility.GetVisualRepresentation(contents, _capacity);
        int placed = 0, left = 0;
        var parent = _root!.transform;
        foreach (var entry in visual)
        {
            for (int i = 0; i < entry.Value; i++)
            {
                var shown = NetworkSingleton<StorageManager>.Instance.GetStoredItemInstance(entry.Key.StoredItemPrefab, parent);
                if (shown == null) { left++; continue; }
                shown.transform.localScale = Vector3.one;
                foreach (var c in shown.GetComponentsInChildren<Collider>()) c.enabled = false;
                if (!Fit(shown, entry.Key))
                {
                    shown.Destroy();
                    left++;
                    continue;
                }
                Shown.Add(shown);
                placed++;
            }
        }
        Mod.Log("Sewer pallet: the stand shows " + placed + " piece(s) of the van's goods [" + _contents + "]" + (left > 0 ? ", " + left + " did not fit" : "") + ".");
    }

    private static bool Fit(StoredItem shown, StorableItemInstance item)
    {
        foreach (var grid in Grids)
        {
            if (!grid.TryFitItem(shown.SizeX, shown.SizeY, new Il2CppSystem.Collections.Generic.List<Coordinate>(), out var origin, out float rotation)) continue;
            shown.InitializeStoredItem(item, grid, new Vector2(origin.x, origin.y), rotation);
            return shown != null && shown.gameObject != null;
        }
        return false;
    }

    private static void Clear()
    {
        foreach (var shown in Shown)
            if (shown != null) shown.Destroy();
        Shown.Clear();
    }

    // A trigger over the pallet, on the layer doors use, so walking and placing pass through it.
    private static void AddUse(Transform parent)
    {
        var go = new GameObject("Use");
        go.transform.SetParent(parent, false);
        int doorLayer = LayerMask.NameToLayer("Door");
        go.layer = doorLayer >= 0 ? doorLayer : 0;
        go.transform.position = StandFloor + new Vector3(0f, SiteKit.CratesTop / 2f + .1f, 0f);
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(SiteKit.StandHalf * 2f + .1f, SiteKit.CratesTop + .25f, SiteKit.StandHalf * 2f + .1f);
        var use = go.AddInteraction();
        use.MaxInteractionRange = 2.5f;
        use.onHovered.AddListener((UnityAction)Hover);
        use.onInteractStart.AddListener((UnityAction)(() =>
        {
            try { Open(); }
            catch (Exception error) { Mod.Error("Sewer pallet: the van's storage could not be opened: " + error); }
        }));
        _use = use;
    }

    private static string _refusal = "";

    // Why the van's storage cannot be opened now, in the order the game's own check refuses it; empty when it can.
    private static string Refusal(StorageEntity? storage)
    {
        if (storage == null) return "no van in the bay";
        if (Singleton<Il2CppScheduleOne.Tools.ManagementClipboard>.Instance?.IsEquipped == true) return "the management clipboard is in hand";
        if (storage.AccessSettings == StorageEntity.EAccessSettings.Closed) return "the van's storage is closed";
        if (storage.AccessSettings == StorageEntity.EAccessSettings.SinglePlayerOnly && storage.CurrentPlayerAccessor != null) return "another player has it open";
        return storage.CanBeOpened() ? "" : "the game refuses it";
    }

    private static void Hover()
    {
        if (_use == null) return;
        var storage = SewerHatch.Van()?.Storage;
        string refusal = Refusal(storage);
        if (refusal != _refusal)
        {
            _refusal = refusal;
            Mod.Log("Sewer pallet: the stand " + (refusal == "" ? "offers the van's storage." : "cannot open the van's storage: " + refusal + "."));
        }
        // An empty bay has nothing to open, so the stand offers nothing. A van whose storage the game refuses shows the
        // label crossed out, the way the game marks a blocked action; the label is set first in both states, because
        // an interactable without a message draws the "<Message>" placeholder.
        _use.SetMessage(Text.T("Open delivery"));
        if (storage == null) _use.SetInteractableState(InteractableObject.EInteractableState.Disabled);
        else _use.SetInteractableState(refusal != "" ? InteractableObject.EInteractableState.Invalid : InteractableObject.EInteractableState.Default);
    }

    private static void Open()
    {
        var van = SewerHatch.Van();
        if (van?.Storage == null)
        {
            Mod.Log("Sewer pallet: no van in the bay; nothing to open.");
            return;
        }
        if (!van.Storage.CanBeOpened())
        {
            Mod.Log("Sewer pallet: the van's storage cannot be opened now (in use or closed).");
            return;
        }
        // The game closes a storage menu once the player is more than its access distance (6 m + 1) from the storage, and
        // the van stands 9 m above the stand. While the stand holds the menu open the van's limit is off and the stand
        // measures the distance to itself instead (Watch), then gives the van its limit back.
        _held = van.Storage;
        _heldLimit = van.Storage.MaxAccessDistance;
        van.Storage.MaxAccessDistance = 0f;
        van.Storage.Open();
        Mod.Log("Sewer pallet: the van's storage opened from the stand (" + van.name + "); its access limit of "
            + _heldLimit.ToString("0.#") + " m is off while the menu is open.");
    }

    private static StorageEntity? _held;
    private static float _heldLimit;
    private const float StandReach = 4f;

    // Runs every frame while the stand holds the van's menu open.
    internal static void Watch()
    {
        if (_held == null) return;
        var menu = Singleton<Il2CppScheduleOne.UI.StorageMenu>.Instance;
        var player = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerMovement>.Instance;
        bool open = menu != null && menu.IsOpen && _held.CurrentPlayerAccessor != null;
        string why = "the menu closed";
        if (open && SewerHatch.Van()?.Storage?.Pointer != _held.Pointer)
        {
            menu!.Close();
            why = "the van left the bay, its storage closed";
            open = false;
        }
        if (open && player != null && Vector3.Distance(player.transform.position, StandFloor) > StandReach)
        {
            menu!.Close();
            why = "the player walked more than " + StandReach + " m from the stand, the van's storage closed";
            open = false;
        }
        if (open) return;
        Release(why);
    }

    private static void Release(string why)
    {
        if (_held == null) return;
        if (_held != null && _held.gameObject != null) _held.MaxAccessDistance = _heldLimit;
        Mod.Log("Sewer pallet: " + why + "; the van's access limit is back at " + _heldLimit.ToString("0.#") + " m.");
        _held = null;
    }

#if DEBUG
    // Selects the first empty hotbar slot, so nothing (the management clipboard above all) is in hand, for scripted checks.
    internal static void DebugEmptyHand()
    {
        var inventory = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerInventory>.Instance;
        if (inventory == null) { Mod.Warn("Sewer pallet: no player inventory; the hand stays as it is."); return; }
        for (int i = 0; i < inventory.hotbarSlots.Count; i++)
        {
            var slot = inventory.hotbarSlots[i];
            if (slot == null || slot.ItemInstance != null) continue;
            inventory.Equip(slot);
            Mod.Log("Sewer pallet: hotbar slot " + (i + 1) + " selected, nothing in hand.");
            return;
        }
        Mod.Warn("Sewer pallet: every hotbar slot holds an item; the hand stays as it is.");
    }

    // Closes the storage menu the stand opened, for scripted checks.
    internal static void DebugCloseMenu()
    {
        var menu = Singleton<Il2CppScheduleOne.UI.StorageMenu>.Instance;
        bool open = menu != null && menu.IsOpen;
        if (open) menu!.CloseMenu();
        Mod.Log("Sewer pallet: storage menu " + (open ? "closed from the console." : "was not open."));
    }
#endif

    internal static string Report() =>
        "sewer pallet: " + (_root != null ? Grids.Count + " grid(s), " + _capacity + " tiles" : "not built") + ", shows " + Shown.Count + " piece(s), van goods [" + _contents + "], use "
        + (_use != null ? _use.interactionState + " '" + (DooDesch.Compat.GameCompat.Get<string>(_use, "_currentMessage", "message") ?? "") + "'" : "none");

    internal static void Reset()
    {
        Release("the stand is reset");
        Clear();
        if (_root != null) Object.Destroy(_root);
        _root = null;
        _use = null;
        Grids.Clear();
        _capacity = 0;
        _contents = "";
        _missingLogged = false;
        _refusal = "";
    }
}
