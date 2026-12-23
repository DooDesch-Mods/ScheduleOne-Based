using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Based.Content;

// A bay that MapExpansions builds is a copy of a vanilla dock, so its ground marking carries the template's number. The
// game paints the number with one decal material per bay number; the copy takes the one of a vanilla bay with its own.
internal static class DockMarking
{
    private const string Prefix = "Loading dock decal mat ";

    // slot: the bay's place in the property's list of docks, from 0; the ground reads slot + 1.
    internal static void Number(string propertyCode, string expansion, string extension, string dockId, int slot, string label)
    {
        string number = (slot + 1).ToString();
        Il2CppScheduleOne.Property.Property? property = null;
        foreach (var candidate in Il2CppScheduleOne.Property.Property.Properties)
            if (candidate != null && candidate.PropertyCode == propertyCode) { property = candidate; break; }
        if (property == null)
        {
            Mod.Warn(label + ": the property is not in the scene; bay " + number + " keeps its template's number.");
            return;
        }
        if (Runtime.SkippedBuilds.Skipped(expansion, "dock", dockId))
        {
            Mod.Log(label + ": MapExpansions left bay " + number + " out because another dock holds its slot; that dock's marking stays as it is.");
            return;
        }
        if (property.LoadingDocks == null || property.LoadingDocks.Length <= slot || property.LoadingDocks[slot] == null)
        {
            Mod.Warn(label + ": the property has " + (property.LoadingDocks?.Length ?? 0) + " loading docks; bay " + number + " is not renumbered.");
            return;
        }
        var dock = property.LoadingDocks[slot];
        // MapExpansions puts each dock it builds under a root of this name; any other dock in the slot belongs to another mod.
        string ownRoot = "MapExpansions." + expansion + "." + extension + ".Dock." + dockId;
        var root = dock.transform.parent;
        if (root == null || root.name != ownRoot)
        {
            Mod.Log(label + ": slot " + slot + " holds '" + (root?.name ?? dock.name) + "', not the bay of this build; its marking stays as it is.");
            return;
        }
        var marking = Find(Prefix + number);
        if (marking == null)
        {
            Mod.Warn(label + ": no vanilla dock uses '" + Prefix + number + "'; bay " + number + " keeps its template's number.");
            return;
        }
        int swapped = 0, kept = 0;
        foreach (var decal in dock.GetComponentsInChildren<DecalProjector>(true))
        {
            var material = decal.material;
            if (material == null || !material.name.StartsWith(Prefix, StringComparison.Ordinal)
                || material.name.StartsWith(Prefix + number, StringComparison.Ordinal)) { kept++; continue; }
            decal.material = marking;
            swapped++;
        }
        if (swapped == 0) Mod.Warn(label + ": bay " + number + " has no number decal to renumber (" + kept + " decals kept).");
        else Mod.Log(label + ": the bay's marking reads \"" + number + "\" (" + swapped + " decal(s) set, " + kept + " kept).");
    }

    private static Material? Find(string name)
    {
        foreach (var property in Il2CppScheduleOne.Property.Property.Properties)
        {
            if (property?.LoadingDocks == null) continue;
            foreach (var dock in property.LoadingDocks)
            {
                if (dock == null) continue;
                foreach (var decal in dock.GetComponentsInChildren<DecalProjector>(true))
                    if (decal.material != null && decal.material.name.StartsWith(name, StringComparison.Ordinal)) return decal.material;
            }
        }
        return null;
    }
}
