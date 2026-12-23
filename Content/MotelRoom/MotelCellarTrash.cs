using Based.Core;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Trash;
using UnityEngine;

namespace Based.Content.MotelRoom;

// Trash that lay on the lawn before the cellar opened it hangs where the lawn was: a resting body does not wake when the
// ground under it goes. While the cellar stands, every peer wakes the trash in the cellar's air so it falls to the floor
// in its own physics; the host's positions are the ones the save keeps.
internal static class MotelCellarTrash
{
    private const float CheckInterval = 2f;
    private static float _next;

    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        if (Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId).Stage != UpgradeStage.Complete) return;
        Wake(MotelCellar.InAir, "Motel cellar");
    }

    internal static void Wake(Func<Vector3, bool> inAir, string label)
    {
        if (!NetworkSingleton<TrashManager>.InstanceExists) return;
        var items = NetworkSingleton<TrashManager>.Instance._trashItems;
        if (items == null) return;
        int woken = 0;
        foreach (var item in items)
        {
            if (item == null || !inAir(item.transform.position)) continue;
            var body = item.GetComponent<Rigidbody>();
            if (body == null || body.isKinematic || !body.IsSleeping()) continue;
            body.WakeUp();
            woken++;
        }
        if (woken > 0) Mod.Log(label + ": woke " + woken + " trash item(s) hanging in the cellar's air; they fall to its floor.");
    }

    internal static void Reset() => _next = 0;
}
