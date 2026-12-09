using System;
using System.Collections.Generic;
using System.Reflection;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;

namespace Based.Runtime;

/// <summary>World reads for the chatter: weather, region, the watcher's view and held item, deliveries and harvests.</summary>
internal static partial class ChatterFacts
{
    private const float WorldEvery = 10f;
    private static float _nextWorld;
    private static readonly HashSet<IntPtr> _arrived = new();
    private static readonly Dictionary<IntPtr, bool> _ripe = new();
    private static readonly Dictionary<string, string> _regions = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _broken = new(StringComparer.Ordinal);
    // An Il2Cpp array: a managed RaycastHit[] would be copied into the call and the hits lost.
    private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<RaycastHit> _hits = new(16);
    private static readonly string[] WeaponWords = { "revolver", "m1911", "pistol", "shotgun", "rifle", "bat", "machete", "knife", "fryingpan", "frying pan", "taser" };

    private static void ResetWorld()
    {
        _nextWorld = 0f;
        _arrived.Clear();
        _ripe.Clear();
        _regions.Clear();
        _broken.Clear();
    }

    // Turns a read that throws into "unknown" for the rest of the session and says so once.
    private static T Guard<T>(string what, T fallback, Func<T> read)
    {
        if (_broken.Contains(what)) return fallback;
        try { return read(); }
        catch (Exception error)
        {
            _broken.Add(what);
            Mod.Warn("Chatter: reading " + what + " failed and stays off this session: " + error.Message);
            return fallback;
        }
    }

    private static void PollWorld(float now)
    {
        if (now < _nextWorld) return;
        _nextWorld = now + WorldEvery;
        Guard("deliveries", 0, () => { PollDeliveries(); return 0; });
        Guard("harvests", 0, () => { PollHarvests(); return 0; });
    }

    // A delivery that reached its loading dock since the last poll.
    private static void PollDeliveries()
    {
        var deliveries = NetworkSingleton<Il2CppScheduleOne.Delivery.DeliveryManager>.Instance?.Deliveries;
        for (int i = 0; deliveries != null && i < deliveries.Count; i++)
        {
            var delivery = deliveries[i];
            if (delivery == null) continue;
            bool arrived = (int)delivery.Status >= 2;
            if (arrived && _arrived.Add(delivery.Pointer))
            {
                Mod.Log("Chatter: a delivery arrived at " + delivery.DestinationCode + ".");
                ChatterDirector.Raise(delivery.DestinationCode, "delivery");
            }
        }
    }

    // A pot that held a grown plant and is empty now was harvested.
    private static void PollHarvests()
    {
        var owned = Il2CppScheduleOne.Property.Property.OwnedProperties;
        for (int i = 0; owned != null && i < owned.Count; i++)
        {
            var property = owned[i];
            if (property?.BuildableItems == null) continue;
            bool harvested = false;
            foreach (var buildable in property.BuildableItems)
            {
                var pot = buildable?.TryCast<Il2CppScheduleOne.ObjectScripts.Pot>();
                if (pot == null) continue;
                bool ripe = pot.Plant != null && pot.Plant.IsFullyGrown;
                if (_ripe.TryGetValue(pot.Pointer, out bool was) && was && pot.Plant == null) harvested = true;
                _ripe[pot.Pointer] = ripe;
            }
            if (harvested)
            {
                Mod.Log("Chatter: a plant was harvested at " + property.PropertyCode + ".");
                ChatterDirector.Raise(property.PropertyCode, "harvest");
            }
        }
    }

    // Weather is local to a position; the speaker's own conditions count. Read by name because the method and its
    // type sit in other assemblies and may move between game versions.
    private static bool Raining(ChatterContext context) => Guard("weather", false, () =>
    {
        var method = typeof(Il2CppScheduleOne.NPCs.NPC).GetMethod("GetCurrentWeatherConditionsForEnitty", BindingFlags.Public | BindingFlags.Instance);
        if (method == null) throw new MissingMethodException("NPC.GetCurrentWeatherConditionsForEnitty");
        var conditions = method.Invoke(context.Speaker, null);
        if (conditions == null) return false;
        float Read(string name) => Convert.ToSingle(conditions.GetType().GetProperty(name)?.GetValue(conditions) ?? 0f);
        return Read("Rainy") > 0.4f || Read("Stormy") > 0.4f;
    });

    private static string? RegionOf(ChatterContext context)
    {
        if (_regions.TryGetValue(context.PropertyCode, out var cached)) return cached;
        return Guard<string?>("region", null, () =>
        {
            var map = Singleton<Il2CppScheduleOne.Map.Map>.Instance;
            if (map == null) return null;
            Vector3 at = context.Speaker.transform.position;
            var owned = Il2CppScheduleOne.Property.Property.OwnedProperties;
            for (int i = 0; owned != null && i < owned.Count; i++)
                if (owned[i] != null && owned[i].PropertyCode == context.PropertyCode && owned[i].SpawnPoint != null)
                    at = owned[i].SpawnPoint.position;
            string region = map.GetRegionFromPosition(at).ToString();
            _regions[context.PropertyCode] = region;
            return region;
        });
    }

    private static bool _toldUnknownHand;

    // The item in the player's hand. False when this peer does not know it: the host holds no copy of a remote
    // player's inventory slots, so GetEquippedItem would index an empty array there.
    private static bool TryHeld(Player player, out Il2CppScheduleOne.ItemFramework.ItemInstance? item)
    {
        Il2CppScheduleOne.ItemFramework.ItemInstance? found = null;
        bool known = Guard("held item", false, () =>
        {
            int index = player.EquippedItemSlotIndex;
            if (index < 0) return true;
            var slots = player._inventory;
            if (slots == null || index >= slots.Length) return false;
            found = slots[index]?.ItemInstance;
            return true;
        });
        item = found;
        if (!known && !_toldUnknownHand)
        {
            _toldUnknownHand = true;
            Mod.Log("Chatter: the hand of a remote player is unknown on this peer; lines about held items skip them.");
        }
        return known;
    }

    // Kind and name of what the player holds: read here for the local player (and every player on a peer that has
    // the slots), else as the remote client reported it. False when neither is known.
    private static bool Hand(Player player, out string kind, out string name)
    {
        if (TryHeld(player, out var item))
        {
            (kind, name) = Classify(item);
            return true;
        }
        return StaffReactions.TryRemoteHand(player, out kind, out name);
    }

    /// <summary>What the local player holds, for the hand report to the host.</summary>
    internal static (string Kind, string Name) LocalHand(Player player) =>
        TryHeld(player, out var item) ? Classify(item) : ("empty", "");

    private static (string Kind, string Name) Classify(Il2CppScheduleOne.ItemFramework.ItemInstance? item)
    {
        if (item == null) return ("empty", "");
        string name = item.Definition?.Name ?? "";
        if (item.TryCast<Il2CppScheduleOne.Product.ProductItemInstance>() != null) return ("product", name);
        string id = (item.ID ?? string.Empty).ToLowerInvariant();
        foreach (var word in WeaponWords) if (id.Contains(word.Replace(" ", string.Empty))) return ("weapon", name);
        return ("item", name);
    }

    /// <summary>"weapon", "product", "item" or "empty" for the item in the watcher's hand; null when no one watches or the hand is unknown.</summary>
    private static string? HeldKind(ChatterContext context) =>
        context.Watcher != null && Hand(context.Watcher, out var kind, out _) ? kind : null;

    /// <summary>True while the player holds a weapon.</summary>
    internal static bool HoldsWeapon(Player player) => Hand(player, out var kind, out _) && kind == "weapon";

    private static string? HeldName(ChatterContext context) =>
        context.Watcher != null && Hand(context.Watcher, out _, out var name) && !string.IsNullOrEmpty(name) ? name : null;

    /// <summary>Eye position and look direction. The host reads remote players from their mirrored camera.</summary>
    internal static (Vector3 Eye, Vector3 Forward) View(Player player)
    {
        if (Player.Local != null && player.Pointer == Player.Local.Pointer && Camera.main != null)
            return (Camera.main.transform.position, Camera.main.transform.forward);
        var mimic = player.MimicCamera;
        if (mimic != null) return (mimic.position, mimic.forward);
        return (player.transform.position + Vector3.up * 1.6f, player.transform.forward);
    }

    /// <summary>True while the player cannot read a bubble: phone, a menu or a dialogue on the host's own screen,
    /// a police chase or an arrest for anyone. Menus of a client are not known on the host.</summary>
    internal static bool PlayerBusy(Player player)
    {
        if (player.IsArrested || PursuitLevel(player) > 0) return true;
        if (Player.Local == null || player.Pointer != Player.Local.Pointer) return false;
        if (PlayerSingleton<Il2CppScheduleOne.UI.Phone.Phone>.Instance?.IsOpen == true) return true;
        if (PlayerSingleton<PlayerCamera>.Instance?.ActiveUIElementCount > 0) return true;
        return Singleton<Il2CppScheduleOne.UI.DialogueCanvas>.Instance?.IsOpen == true;
    }

    internal static bool InVehicle(Player player) => player.IsInVehicle;

    /// <summary>Nothing solid between the eye and the employee's head. Colliders of the employee, the watcher and
    /// triggers do not block.</summary>
    internal static bool LineOfSight(Vector3 eye, Vector3 head, Employee employee, Player player)
    {
        Vector3 to = head - eye;
        float distance = to.magnitude;
        if (distance < 0.01f) return true;
        int count = Physics.RaycastNonAlloc(eye, to / distance, _hits, distance - 0.2f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var t = _hits[i].collider != null ? _hits[i].collider.transform : null;
            if (t == null) continue;
            if (t.IsChildOf(employee.transform) || t.IsChildOf(player.transform)) continue;
            return false;
        }
        return true;
    }
}
