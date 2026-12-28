#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppScheduleOne.Combat;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Dragging;
using Il2CppScheduleOne.NPCs;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;

namespace Based.Runtime;

// Console probes for an NPC the player hits, knocks down and picks up: baseddiag hit|ragdoll|drag|npcstate <name part>.
internal static class DebugNpcHit
{
    internal const string Usage = "baseddiag hit <name> [punch|heavy|lethal] | ragdoll <name> | drag <name> [stop] | heal <name> | npcstate <name>";

    private static NPC Find(string part)
    {
        var matches = NPCManager.NPCRegistry.ToArray()
            .Where(n => n != null && (n.ID ?? "").IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0
                        || n != null && DooDesch.Compat.GameCompat.NpcFullName(n).IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0)
            .ToList();
        if (matches.Count == 0) throw new InvalidOperationException("no NPC matches '" + part + "'");
        return matches.OrderBy(n => Vector3.Distance(n.transform.position, Player.Local.transform.position)).First();
    }

    internal static void Run(List<string> args)
    {
        string verb = args[0];
        if (args.Count < 2) throw new ArgumentException(Usage);
        var npc = Find(args[1]);
        switch (verb)
        {
            case "hit":
                string kind = args.Count > 2 ? args[2].ToLowerInvariant() : "punch";
                var (force, damage, type) = kind switch
                {
                    "punch" => (60f, 12f, EImpactType.Punch),
                    "heavy" => (160f, 40f, EImpactType.BluntMetal),
                    "lethal" => (160f, 40f, EImpactType.Bullet),
                    _ => throw new ArgumentException(Usage)
                };
                var from = Player.Local.transform.position + Vector3.up * 1.4f;
                var impact = new Impact(npc.transform.position + Vector3.up, (npc.transform.position - from).normalized, force, damage, type, Player.Local.NetworkObject);
                npc.SendImpact(impact);
                Mod.Log("baseddiag: hit " + npc.ID + " with " + kind + " (force " + force + ", damage " + damage + "); " + State(npc));
                break;
            case "ragdoll":
                npc.Movement.ActivateRagdoll_Server(npc.transform.position + Vector3.up, Vector3.up, 4f);
                Mod.Log("baseddiag: ragdoll " + npc.ID + "; " + State(npc));
                break;
            case "drag":
                var draggable = npc.Movement.GetComponentInChildren<NPCRagdollDraggable>(true);
                if (draggable == null) throw new InvalidOperationException(npc.ID + " has no ragdoll draggable");
                if (args.Count > 2 && args[2] == "stop") NetworkSingleton<DragManager>.Instance.StopDragging(Vector3.zero);
                else NetworkSingleton<DragManager>.Instance.StartDragging(draggable);
                Mod.Log("baseddiag: drag " + (args.Count > 2 ? args[2] : "start") + " " + npc.ID + ", dragged=" + draggable.IsBeingDragged + ", draggable active=" + draggable.gameObject.activeInHierarchy);
                break;
            case "heal":
                npc.Health.Revive();
                npc.Health.RestoreHealth();
                Mod.Log("baseddiag: heal " + npc.ID + "; " + State(npc));
                break;
            default:
                Mod.Log("baseddiag: npcstate " + npc.ID + "; " + State(npc));
                break;
        }
    }

    internal static string State(NPC npc)
    {
        var behaviour = npc.Behaviour;
        var draggable = npc.Movement?.GetComponentInChildren<NPCRagdollDraggable>(true);
        return "at " + npc.transform.position.ToString("F2") + ", visible=" + npc.isVisible + ", conscious=" + npc.IsConscious
            + ", ragdolled=" + (npc.Avatar != null && npc.Avatar.Ragdolled) + ", health=" + npc.Health.Health + ", active behaviour="
            + (behaviour?.activeBehaviour != null ? behaviour.activeBehaviour.Name : "none")
            + ", moving=" + npc.Movement.IsMoving + ", draggable active=" + (draggable != null && draggable.gameObject.activeInHierarchy)
            + ", dragged=" + (draggable != null && draggable.IsBeingDragged) + ", talking=" + npc.DialogueHandler?.IsDialogueInProgress;
    }
}
#endif
