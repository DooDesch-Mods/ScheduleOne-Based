using Based.Runtime;
using UnityEngine;

namespace Based.Content.Barn;

// The hanging lamps the Barn's extensions copy from the game drop their cable in the farther detail level, so a lamp down
// the room hung from nothing. The copies always show their full model.
internal static class BarnLamps
{
    private const string Lamp = "Rustic Hanging Light", Copies = "MapExpansions.";
    private static readonly WorldStateGate Gate = new("Barn lamps", 4, 1f, BarnDefinition.CellarExpansionId, BarnDefinition.GreenhouseExpansionId, BarnDefinition.LeanToExpansionId);

    internal static void Tick()
    {
        if (!Gate.Due()) return;
        int full = 0;
        foreach (var group in UnityEngine.Object.FindObjectsOfType<LODGroup>())
        {
            if (group == null || !group.name.StartsWith(Lamp, System.StringComparison.Ordinal) || !group.transform.root.name.StartsWith(Copies, System.StringComparison.Ordinal)) continue;
            group.ForceLOD(0);
            full++;
        }
        Mod.Log("Barn lamps: " + full + " copied lamps keep their full model.");
    }

    internal static void Reset() => Gate.Reset();
}
