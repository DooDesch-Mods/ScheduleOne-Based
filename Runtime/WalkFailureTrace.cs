#if DEBUG
using HarmonyLib;
using Il2CppScheduleOne.NPCs;
using Il2CppScheduleOne.NPCs.Schedules;

namespace Based.Runtime;

// Names the NPC behind the game's bare "NPC walk to location not successful" warning. The game writes that line from
// NPCSignal_WalkToLocation.WalkCallback when an active scheduled walk ends without success, without saying who or where,
// so a test log cannot tell whether a site's carve or blockers cut the route. This prefix logs the same moment with the
// NPC, the destination, the foot position and the result. A walk that ends or was headed within NearSite metres of a
// site's quest marker is a warning, so the test logscan flags it; one elsewhere on the map is info, because the bare
// vanilla line is allowed there. Each NPC and destination is logged on its first failure and then on every 100th, with
// the count, since a blocked route repeats every few seconds. Debug builds only; it changes nothing in the walk.
[HarmonyPatch(typeof(NPCSignal_WalkToLocation), nameof(NPCSignal_WalkToLocation.WalkCallback))]
internal static class WalkFailureTrace
{
    private const float NearSite = 30f;
    private static readonly System.Collections.Generic.Dictionary<string, int> Counts = new();

    private static string? SiteNear(UnityEngine.Vector3 point)
    {
        foreach (var site in Mod.Sites)
        {
            var marker = site.QuestMarker;
            float dx = point.x - marker.x, dz = point.z - marker.z;
            if (dx * dx + dz * dz <= NearSite * NearSite) return site.Base.Id;
        }
        return null;
    }

    private static void Prefix(NPCSignal_WalkToLocation __instance, NPCMovement.WalkResult result)
    {
        try
        {
            if (result == NPCMovement.WalkResult.Success || !__instance.IsActive) return;
            var npc = __instance.npc;
            var destination = __instance.Destination;
            string key = (npc != null ? npc.ID : "?") + "|" + (destination != null ? destination.position.ToString() : "none");
            Counts.TryGetValue(key, out int n);
            Counts[key] = ++n;
            if (n != 1 && n % 100 != 0) return;
            var feet = npc?.Movement != null ? npc.Movement.FootPosition.ToString() : "unknown";
            var target = destination != null ? $"'{destination.name}' at {destination.position}" : "no destination";
            float left = npc?.Movement != null && destination != null
                ? UnityEngine.Vector3.Distance(npc.Movement.FootPosition, destination.position) : -1f;
            string? site = npc?.Movement != null ? SiteNear(npc.Movement.FootPosition) : null;
            site ??= destination != null ? SiteNear(destination.position) : null;
            var line = $"walk trace x{n}: {npc?.name ?? "unknown NPC"} walk to {target} ended {result}, feet at {feet}, {left:0.0} m left; the game logs 'NPC walk to location not successful' for it";
            if (site != null) Mod.Warn(line + $"; within {NearSite:0} m of site '{site}'");
            else Mod.Log(line + $"; more than {NearSite:0} m from every site");
        }
        catch (System.Exception e)
        {
            Mod.Warn("walk trace: could not describe a failed scheduled walk: " + e.Message);
        }
    }
}
#endif
