using System.Reflection;
using Based.Core;
using HarmonyLib;
using Il2CppScheduleOne.Economy;
using S1NPC = S1API.Entities.NPC;

namespace Based.Content.MotelRoom;

// S1API gives a dead drop to one supplier only and skips the whole supplier setup of a second one that names it: Mr. Vance
// then has no stash, shop or deliveries, and the game's customer greeting replaces his talk. When another mod's supplier
// holds the drop behind the motel, he takes the nearest free one instead.
// https://github.com/ifBars/S1API/issues/476
[HarmonyPatch]
internal static class MotelVanceDeadDrop
{
    private static string _chosen = "";

    // S1API sets a supplier up both before the NPC spawns and on Supplier.Start; both go through this one method, which
    // has no public counterpart.
    private static MethodBase? Target() =>
        AccessTools.Method(typeof(S1NPC).Assembly.GetType("S1API.Internal.Entities.SupplierRuntimeCoordinator"), "EnsureReady");

    [HarmonyPrepare]
    private static bool Prepare()
    {
        if (Target() != null) return true;
        Mod.Warn("Mr. Vance cannot move off a taken dead drop: this S1API has no supplier setup Based knows.");
        return false;
    }

    [HarmonyTargetMethod]
    private static MethodBase TargetMethod() => Target()!;

    [HarmonyPrefix]
    private static void BeforeSetup(Supplier supplier, object? config)
    {
        try
        {
            if (supplier == null || config == null || supplier.ID != MotelVance.Id) return;
            var drop = Pick(supplier, out var holder);
            if (drop == null) return;
            var property = AccessTools.Property(config.GetType(), "StashDeadDropGuid");
            if (property == null)
            {
                Mod.Warn("Mr. Vance's dead drop cannot be set: this S1API has no supplier setting Based knows.");
                return;
            }
            string guid = drop.GUID.ToString();
            property.SetValue(config, guid);
            if (_chosen == guid) return;
            _chosen = guid;
            if (holder == null) Mod.Log("Mr. Vance's stash goes on dead drop '" + drop.DeadDropName + "' (" + guid + ").");
            else Mod.Warn("The dead drop behind the motel already belongs to the supplier '" + holder + "' of another mod. "
                + "Mr. Vance uses '" + drop.DeadDropName + "' (" + guid + ") instead.");
        }
        catch (Exception error) { Mod.Error("Mr. Vance's dead drop could not be chosen: " + error); }
    }

    // The drop behind the motel, or the nearest free one when holder, another supplier, has it.
    private static DeadDrop? Pick(Supplier vance, out string? holder)
    {
        holder = null;
        var all = new List<DeadDrop>();
        foreach (var drop in DeadDrop.DeadDrops) if (drop != null) all.Add(drop);
        var preferred = all.FirstOrDefault(d => string.Equals(d.GUID.ToString(), MotelVance.DeadDrop, StringComparison.OrdinalIgnoreCase));
        if (preferred == null)
        {
            Mod.Warn("Mr. Vance's dead drop " + MotelVance.DeadDrop + " is not in this scene; S1API's setup decides what happens.");
            return null;
        }
        var claims = Claims();
        holder = Holder(preferred, vance, claims);
        if (holder == null) return preferred;
        var free = all.Where(d => Holder(d, vance, claims) == null)
            .OrderBy(d => (d.transform.position - preferred.transform.position).sqrMagnitude)
            .ThenBy(d => d.GUID.ToString(), StringComparer.Ordinal)
            .FirstOrDefault();
        if (free == null) Mod.Error("Every dead drop belongs to a supplier already; Mr. Vance cannot sell in this save.");
        return free;
    }

    // Who else has the drop, or null when it is free: a supplier whose stash sits on it already, or a registered one that
    // names it and is set up later. Asking both makes the choice the same whichever supplier the game sets up first.
    private static string? Holder(DeadDrop drop, Supplier vance, Dictionary<string, string> claims)
    {
        var stash = drop.GetComponent<SupplierStash>();
        var owner = stash != null ? stash.Supplier : null;
        if (owner != null && owner.GetInstanceID() != vance.GetInstanceID()) return owner.ID;
        return claims.TryGetValue(drop.GUID.ToString(), out var claimant) ? claimant : null;
    }

    // Dead drop GUID to the NPC type of every other registered S1API supplier that names one.
    private static Dictionary<string, string> Claims()
    {
        var claims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (AccessTools.Field(typeof(S1NPC), "TypeToBuiltSupplierDefaults")?.GetValue(null) is not System.Collections.IDictionary registered)
        {
            Mod.Warn("Mr. Vance cannot see the dead drops other suppliers name: this S1API has no list Based knows.");
            return claims;
        }
        foreach (System.Collections.DictionaryEntry entry in registered)
        {
            if (entry.Key is not Type type || type == typeof(MotelVanceNpc) || entry.Value == null) continue;
            if (AccessTools.Property(entry.Value.GetType(), "StashDeadDropGuid")?.GetValue(entry.Value) is string guid)
                claims[guid] = type.Name;
        }
        return claims;
    }
}
