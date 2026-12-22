using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.ItemFramework;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Storage;
using Il2CppScheduleOne.UI;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// What the King took lies in trash bags in front of his throne, one bag per player who still has things there. A bag opens
// in the game's own storage window: the player takes what they want, and what is left goes back to the host when the
// window closes. Only the owner can open a bag; an empty pile has no bag.
internal static class VanceThroneBags
{
    internal const string OpenBag = "Open your things";
    internal const string OtherBag = "Someone else's things";
    internal const string BagTitle = "Your things";
    internal const string BagSubtitle = "From the King's throne";

    // In front of the seat (the throne faces -x), on the floor, bags side by side along z.
    private static readonly Vector3 Front = new(53.55f, -8.2f, 72.05f);
    private const float Spacing = .9f;
    private const float Near = 70f;
    private const int TakeAll = 999;

    private static GameObject? _root;
    private static string _shown = "";
    private static GameObject? _bagTemplate;
    private static GameObject? _owner;
    private static Il2CppSystem.Collections.Generic.List<ItemSlot>? _slots;
    private static bool _requesting;
    private static string _state = "none";

    internal static bool IsOpen => _owner != null;

    /// <summary>Every few seconds: one bag per player with a pile, rebuilt when the set of owners changes.</summary>
    internal static void Tick()
    {
        var player = PlayerSingleton<PlayerMovement>.InstanceExists ? PlayerSingleton<PlayerMovement>.Instance.transform.position : Vector3.positiveInfinity;
        bool near = Vector3.Distance(player, Front) < Near;
        var owners = near
            ? Mod.Engine.FactsStartingWith(VanceThroneTrip.KeyPilePrefix).Where(f => f.Value > 0).Select(f => f.Key.Substring(VanceThroneTrip.KeyPilePrefix.Length)).OrderBy(id => id, StringComparer.Ordinal).ToList()
            : new List<string>();
        // The open bag stays while its window is open, even when the pile on the host reads zero meanwhile.
        if (IsOpen && !owners.Contains(VanceStory.LocalPlayer)) owners.Add(VanceStory.LocalPlayer);
        string key = string.Join(",", owners);
        if (key == _shown && (_root != null) == (owners.Count > 0)) return;
        if (_root != null) Object.Destroy(_root);
        _root = null;
        _shown = key;
        if (owners.Count == 0)
        {
            _state = near ? "no things on the throne" : "far away";
            return;
        }
        _root = new GameObject("Based_VanceThroneBags");
        for (int i = 0; i < owners.Count; i++)
        {
            float z = Front.z + (i - (owners.Count - 1) / 2f) * Spacing;
            Bag(owners[i], new Vector3(Front.x, Front.y, z), owners[i] == VanceStory.LocalPlayer, i);
        }
        _state = owners.Count + " bag(s)" + (owners.Contains(VanceStory.LocalPlayer) ? ", one is this player's" : "");
        Mod.Log("Vance throne: " + _state + " lie in front of the throne.");
    }

    private static void Bag(string owner, Vector3 at, bool mine, int index)
    {
        var holder = new GameObject("Bag " + owner);
        holder.transform.SetParent(_root!.transform, false);
        if (Physics.Raycast(at + Vector3.up * 1.2f, Vector3.down, out RaycastHit floor, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) at.y = floor.point.y;
        holder.transform.position = at;
        holder.transform.rotation = Quaternion.Euler(0f, index * 67f + 20f, 0f);
        var template = Template();
        if (template != null)
        {
            var copy = Object.Instantiate(template, holder.transform, false);
            copy.transform.localPosition = Vector3.zero;
            copy.transform.localRotation = Quaternion.identity;
            copy.transform.localScale = Vector3.one * 1.5f;
            copy.SetActive(true);
        }
        else
        {
            var lump = VanceTripKit.Part("31_trip_props", "bundle_2", holder.transform, Vector3.zero, Quaternion.identity, 2.2f);
            if (lump == null) Mod.Warn("Vance throne: neither the game's trash bag nor a bundle model is there; the bag of " + owner + " is only a prompt.");
        }
        int layer = LayerMask.NameToLayer("Default");
        var trigger = new GameObject("Interaction");
        trigger.transform.SetParent(holder.transform, false);
        trigger.transform.localPosition = new Vector3(0f, .45f, 0f);
        trigger.layer = layer >= 0 ? layer : 0;
        var box = trigger.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(.8f, .9f, .8f);
        var interact = trigger.AddComponent<InteractableObject>();
        interact.MaxInteractionRange = 2.6f;
        interact.SetMessage(Text.T(mine ? OpenBag : OtherBag));
        interact.SetInteractableState(mine ? InteractableObject.EInteractableState.Default : InteractableObject.EInteractableState.Invalid);
        if (!mine) return;
        interact.onInteractStart.AddListener((UnityAction)(() =>
        {
            try { Open("interaction"); }
            catch (Exception error) { Mod.Error("Vance throne: opening the bag failed: " + error); }
        }));
    }

    // The game's own trash bag, copied without its network parts, kept inactive as the template for every bag.
    private static GameObject? Template()
    {
        if (_bagTemplate != null) return _bagTemplate;
        if (!NetworkSingleton<Il2CppScheduleOne.Trash.TrashManager>.InstanceExists) return null;
        var prefab = NetworkSingleton<Il2CppScheduleOne.Trash.TrashManager>.Instance.TrashBagPrefab;
        if (prefab == null) return null;
        _bagTemplate = VanceTripKit.CopyVisual(prefab.gameObject, null!, "Based_VanceThroneBagTemplate", colliders: false);
        if (_bagTemplate != null)
        {
            Object.DontDestroyOnLoad(_bagTemplate);
            _bagTemplate.SetActive(false);
        }
        return _bagTemplate;
    }

    /// <summary>Takes the whole pile from the host and shows it in the storage window.</summary>
    internal static string Open(string how)
    {
        if (IsOpen) return "the bag is open already";
        if (_requesting) return "the host has not answered yet";
        if (!Singleton<StorageMenu>.InstanceExists) return "no storage window in this scene";
        _requesting = true;
        Mod.Log("Vance throne: opening the bag (" + how + ").");
        VanceStory.RequestData("throne-take", TakeAll, "", (ok, reason, data) =>
        {
            _requesting = false;
            if (!ok)
            {
                _state = "not opened: " + reason;
                Mod.Log("Vance throne: the bag did not open: " + reason + ".");
                return;
            }
            List<string>? entries = null;
            try { entries = JsonConvert.DeserializeObject<List<string>>(data); }
            catch (Exception error) { Mod.Error("Vance throne: the host's items could not be read; they are lost from the pile: " + error.Message + " | " + data); }
            if (entries != null) Show(entries, reason);
        });
        return "asked the host for the bag";
    }

    private static void Show(List<string> entries, string reason)
    {
        var menu = Singleton<StorageMenu>.InstanceExists ? Singleton<StorageMenu>.Instance : null;
        if (menu == null)
        {
            Mod.Warn("Vance throne: the storage window went away before the bag opened; everything goes into the pockets instead.");
            VanceThroneTrip.Receive(entries, "no storage window");
            return;
        }
        int capacity = menu.SlotsUIs != null ? menu.SlotsUIs.Length : 0;
        var back = new List<string>();
        _slots = new Il2CppSystem.Collections.Generic.List<ItemSlot>();
        foreach (var entry in entries)
        {
            if (_slots.Count >= capacity)
            {
                back.Add(entry);
                continue;
            }
            var instance = VanceThroneTrip.Make(entry);
            if (instance == null)
            {
                back.Add(entry);
                continue;
            }
            var slot = new ItemSlot();
            slot.SetStoredItem(instance, true);
            _slots.Add(slot);
        }
        // A bare storage component on an inactive object: never spawned, never awake; the window only reads its slots.
        _owner = new GameObject("Based_VanceThroneBagSlots");
        _owner.SetActive(false);
        Object.DontDestroyOnLoad(_owner);
        var storage = _owner.AddComponent<StorageEntity>();
        storage.ItemSlots = _slots;
        if (back.Count > 0) PutBack(back, "did not fit the window or could not be made into items");
        try
        {
            menu.Open(new IItemSlotOwner(storage.Pointer), Text.T(BagTitle), Text.T(BagSubtitle), (Il2CppSystem.Action)(System.Action)Closed);
        }
        catch (Exception error)
        {
            Mod.Error("Vance throne: the storage window did not open: " + error.Message + "; everything goes back on the throne.");
            Closed();
            return;
        }
        _state = "open with " + _slots.Count + " slot(s)";
        Mod.Log("Vance throne: the bag is open with " + _slots.Count + " thing(s) (" + reason + ").");
    }

    /// <summary>The window closed: what is left in the bag goes back to the host.</summary>
    private static void Closed()
    {
        var left = new List<string>();
        int taken = 0;
        if (_slots != null)
            for (int i = 0; i < _slots.Count; i++)
            {
                var item = _slots[i]?.ItemInstance;
                if (item == null)
                {
                    taken++;
                    continue;
                }
                var entry = VanceThroneTrip.Entry(item);
                if (entry != null) left.Add(entry);
            }
        if (_owner != null) Object.Destroy(_owner);
        _owner = null;
        _slots = null;
        _state = "closed, " + left.Count + " left in the bag";
        Mod.Log("Vance throne: the bag closed; " + left.Count + " thing(s) stay in it, " + taken + " slot(s) emptied.");
        if (left.Count > 0) PutBack(left, "left in the bag");
    }

    private static void PutBack(List<string> entries, string why)
    {
        VanceStory.RequestData("throne-stash", 1, JsonConvert.SerializeObject(entries), (ok, answer, _) =>
        {
            if (ok) Mod.Log("Vance throne: " + entries.Count + " thing(s) went back into the bag (" + why + "; " + answer + ").");
            else Mod.Error("Vance throne: " + entries.Count + " thing(s) could not go back into the bag (" + why + "; " + answer + "): " + string.Join(" | ", entries));
        });
    }

    /// <summary>Closes the open window (debug, and when the scene changes).</summary>
    internal static string Close(string why)
    {
        if (!IsOpen) return "no bag is open";
        if (Singleton<StorageMenu>.InstanceExists && Singleton<StorageMenu>.Instance.IsOpen)
        {
            Singleton<StorageMenu>.Instance.Close();
            if (IsOpen) Closed();
        }
        else Closed();
        Mod.Log("Vance throne: the bag was closed (" + why + ").");
        return "closed";
    }

    /// <summary>The scene goes: the bags go with it; an open bag hands its things back first.</summary>
    internal static void Reset()
    {
        if (IsOpen) Close("the scene changed");
        _root = null;
        _shown = "";
    }

    internal static string Describe() => "bags: " + _state + (IsOpen ? ", window open" : "");
}
