using System.Reflection;
using Based.Core;
using HarmonyLib;
using Il2CppScheduleOne.Combat;
using Il2CppScheduleOne.NPCs.Responses;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// A hit on Mr. Vance. Vanilla answers a repeated or hard hit with a call to the police or a flight from the attacker;
// the cellar keeps him in his corner, so the host warped him back every few seconds while the game walked him away,
// and he could not be talked to. He takes no damage and starts no flight or call; he only mutters one short line.
// Aiming at him and shots or explosions nearby answer with nothing, for the same reason.
internal static class MotelVanceHurt
{
    private const float LineCooldown = 2f;
    private static readonly string[] Lines =
    {
        "Shit.",
        "Damn it, landlord.",
        "Hey. Hey. Not the teeth.",
        "That's rent. That's not a fee."
    };
    private static float _nextLine;
    private static int _lastLine = -1, _lastImpact;

    // Every peer runs this when Mr. Vance attaches: the data a peer's hit handler reads is local to its copy of the NPC.
    internal static void Apply(NativeNpc native)
    {
        var behaviour = native.NPCData?.Behaviour;
        if (behaviour == null) Mod.Warn("Mr. Vance has no behaviour data; he may still call the police when he is hit.");
        else behaviour.CanCallPolice = false;
        var civilian = native.Responses?.TryCast<NPCResponses_Civilian>();
        if (civilian == null)
        {
            Mod.Warn("Mr. Vance's responses are not the civilian ones (" + (native.Responses?.GetIl2CppType().Name ?? "none") + "); he may still flee from a threat.");
            return;
        }
        civilian.OverrideThreatResponses = true;
        civilian.ThreatResponseOverride = NPCResponses_Civilian.EAttackResponse.None;
        Mod.Log("Mr. Vance keeps still when he is hit or threatened: no police call, no flight.");
    }

    internal static bool IsVance(NativeNpc? npc)
    {
        var native = MotelVance.Native;
        return npc != null && native != null && npc.Pointer == native.Pointer;
    }

    // The impact itself is dropped: no damage, no push, none of the game's responses.
    internal static void Hurt(Impact impact)
    {
        var native = MotelVance.Native;
        if (native == null) return;
        // The hitting peer runs the game's hit handler twice, once for its own swing and once for the host's echo.
        if (impact.ImpactID == _lastImpact || Time.unscaledTime < _nextLine)
        {
            _lastImpact = impact.ImpactID;
            return;
        }
        _lastImpact = impact.ImpactID;
        _nextLine = Time.unscaledTime + LineCooldown;
        int line;
        do line = UnityEngine.Random.Range(0, Lines.Length); while (line == _lastLine && Lines.Length > 1);
        _lastLine = line;
        try
        {
            native.DialogueHandler.ShowWorldspaceDialogue(Text.T(Lines[line]), 3f);
            native.Avatar?.EmotionManager?.AddEmotionOverride("Annoyed", "based_vance_hurt", 3f, 3);
            Mod.Log("Mr. Vance was hit (" + impact.ImpactType + ", damage " + impact.ImpactDamage + ") and answered '" + Lines[line] + "'.");
        }
        catch (System.Exception error) { Mod.Warn("Mr. Vance's answer to a hit failed: " + error); }
    }
}

// The game's hit handler runs on every peer, from the swing and from the host's broadcast; its name carries a hash of its
// signature, so it is found by prefix. A missing handler is logged and Mr. Vance keeps the vanilla reaction.
[HarmonyPatch]
internal static class MotelVanceImpact
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        var found = typeof(NativeNpc).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .FirstOrDefault(m => m.Name.StartsWith("RpcLogic___ReceiveImpact_") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Impact));
        if (found == null) MelonLoader.MelonLogger.Warning("[Based] The NPC hit handler was not found; Mr. Vance keeps the game's reaction to a hit.");
        else yield return found;
    }

    private static bool Prefix(NativeNpc __instance, Impact impact)
    {
        if (!MotelVanceHurt.IsVance(__instance)) return true;
        MotelVanceHurt.Hurt(impact);
        return false;
    }
}
