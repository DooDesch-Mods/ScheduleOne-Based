using System.Collections;
using Based.Core;
using Based.Runtime;
using Based.UI;
using HarmonyLib;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Map;
using Il2CppScheduleOne.NPCs.Behaviour;
using Il2CppScheduleOne.NPCs.CharacterClasses;
using Il2CppScheduleOne.PlayerScripts;
using Newtonsoft.Json;
using UnityEngine;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The reward of "Wake them", part two: the Sewer Goblin. In the game he deploys to a player inside the sewer, attacks, and
// once the player holds meth up (his "pacify item") walks over, takes one and retreats. After the congregation was woken he
// still comes, but he asks for nothing: the retrieve starts as if the target held the pacify item, and where he would take
// the meth he hands over one of Mr. Vance's wares, then retreats as before.
//
// The goblin's logic runs on the host. The ware has to land in the target player's own inventory, so the host sends the
// target's peer a packet (to itself when the host is the target); that peer adds the item and shows the line.
internal static class VanceGoblin
{
    internal const string Title = "Sewer Goblin";
    internal const string GiftLine = "He found it in his ear. It's yours.";
    internal const string NoRoomLine = "No room in your pockets.";

    private const string Wire = "BASED-VANCEGOBLIN1:";
    private static bool _listening;
    private static int _gifts;

    private sealed class Packet
    {
        public string Player { get; set; } = "";
        public string Ware { get; set; } = "";
    }

    /// <summary>Whether the goblin gives wares instead of taking meth: the congregation was woken in the finale.</summary>
    internal static bool Gives => VanceStory.Has(VanceStory.Milestone.Trip3) && VanceStory.Chosen == VanceStory.Choice.WakeThem;

    internal static void Listen()
    {
        if (_listening) return;
        NativeBus.ClientReceived += Receive;
        _listening = true;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Host: the goblin's hand-over
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Host: the ware the goblin gives the target player, sent to that player's peer. False with a log line when it could not go out.</summary>
    internal static bool Hand(Player target, string? ware = null)
    {
        if (!NativeBus.IsHost)
        {
            Mod.Warn("Goblin: no gift, only the host hands one over.");
            return false;
        }
        if (target == null || target.Connection == null)
        {
            Mod.Warn("Goblin: no gift, the target player " + (target == null ? "is gone" : "has no connection") + ".");
            return false;
        }
        string code = target.PlayerCode ?? "";
        if (code.Length == 0)
        {
            Mod.Warn("Goblin: no gift, the target player has no player code.");
            return false;
        }
        ware ??= MotelVanceWares.Ids[UnityEngine.Random.Range(0, MotelVanceWares.Ids.Length)];
        try
        {
            NativeBus.SendToPeer(target.Connection.ClientId, Wire + JsonConvert.SerializeObject(new Packet { Player = code, Ware = ware }));
        }
        catch (Exception error)
        {
            Mod.Error("Goblin: the gift of " + ware + " to " + code + " could not be sent: " + error.Message);
            return false;
        }
        _gifts++;
        Mod.Log("Goblin: hands " + ware + " to " + code + " (peer " + target.Connection.ClientId + ").");
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The target's peer: the ware into the inventory
    // ---------------------------------------------------------------------------------------------------------------

    private static void Receive(string payload)
    {
        if (!payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty gift.");
            if (packet.Player != NativeBus.LocalPlayerId)
            {
                Mod.Log("Goblin: a gift for " + packet.Player + " arrived on " + NativeBus.LocalPlayerId + "; ignored.");
                return;
            }
            var inventory = PlayerSingleton<PlayerInventory>.Instance;
            var definition = Il2CppScheduleOne.Registry.GetItem(packet.Ware);
            if (inventory == null || definition == null)
            {
                Mod.Error("Goblin: the gift " + packet.Ware + " cannot be taken, " + (inventory == null ? "there is no player inventory" : "the item is not registered") + ".");
                return;
            }
            var instance = definition.GetDefaultInstance(1);
            if (!inventory.CanItemFitInInventory(instance, 1))
            {
                Mod.Warn("Goblin: the gift " + packet.Ware + " is lost, the inventory is full.");
                Notices.Send(Text.T(Title), Text.T(NoRoomLine), null, 5f, false);
                return;
            }
            inventory.AddItemToInventory(instance);
            VanceJuiceMoments.Find(packet.Ware);
            Notices.Send(Text.T(Title), Text.T(GiftLine), null, 8f, false);
            Mod.Log("Goblin: " + packet.Ware + " is in the inventory.");
        }
        catch (Exception error) { Mod.Error("Goblin: a gift could not be taken: " + error); }
    }

    internal static void Reset() => _gifts = 0;

    internal static string Describe()
    {
        string state = "no goblin";
        if (NetworkSingleton<SewerManager>.InstanceExists && NetworkSingleton<SewerManager>.Instance.SewerGoblinNPC != null)
        {
            var goblin = NetworkSingleton<SewerManager>.Instance.SewerGoblinNPC;
            var at = goblin.transform.position;
            float away = Player.Local != null ? Vector3.Distance(at, Player.Local.transform.position) : -1f;
            state = goblin.CurrentState + ", " + goblin.HoursSinceLastDeploy + " h since the last deploy, at (" + at.x.ToString("0.0") + ", " + at.y.ToString("0.0") + ", " + at.z.ToString("0.0")
                + "), " + away.ToString("0.0") + " m from the local player, visible " + goblin.isVisible + ", active " + goblin.gameObject.activeInHierarchy;
        }
        return "goblin: gives " + Gives + ", " + _gifts + " gift(s) handed, " + state;
    }

#if DEBUG
    // reward goblin [status | deploy | give [ware]]: deploy sends him to the local player (host), give hands a ware at once.
    internal static string Debug(List<string> args)
    {
        string what = args.Count > 2 ? args[2].ToLowerInvariant() : "status";
        switch (what)
        {
            case "status":
                return Describe();
            case "deploy":
            {
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host deploys the goblin.");
                var goblin = NetworkSingleton<SewerManager>.Instance.SewerGoblinNPC ?? throw new InvalidOperationException("The sewer has no goblin.");
                goblin.HoursSinceLastDeploy = 0;
                goblin.DeployToLocalPlayer();
                return "goblin deployed to the local player: " + Describe();
            }
            case "give":
                return Hand(Player.Local, args.Count > 3 ? args[3] : null) ? "goblin gift sent: " + Describe() : "goblin gift failed, see the log";
            default:
                throw new ArgumentException("reward goblin [status | deploy | give [ware]]");
        }
    }
#endif

    // The replaced hand-over of the retrieve: the goblin grabs, nothing leaves the player, a ware goes to the player.
    internal static IEnumerator HandOver(SewerGoblinRetrieveBehaviour behaviour, SewerGoblin goblin, Player target)
    {
        var npc = behaviour.Npc;
        npc.SetAnimationTrigger_Networked(null, "GrabItem");
        npc.Movement.FacePoint(target.transform.position);
        yield return new WaitForSeconds(0.5f);
        if (!goblin.IsPlayerValidTarget(target))
        {
            Mod.Log("Goblin: the target is no valid target any more; the retrieve is cancelled.");
            behaviour.CancelRetrieve();
            yield break;
        }
        Hand(target);
        behaviour.onRetrieveComplete?.Invoke();
        behaviour.Disable_Server();
    }
}

// While the finale's reward holds, an attacking goblin starts his retrieve as soon as the game would let a player holding meth
// start it (near, unhurt, in sight), without the meth. The pacify check itself is not patched: it is short enough for the
// game to have folded it into its callers. Nothing changes before the reward.
[HarmonyPatch(typeof(SewerGoblin), "Update")]
internal static class VanceGoblinStartPatch
{
    private static void Postfix(SewerGoblin __instance)
    {
        try
        {
            if (__instance.CurrentState != SewerGoblin.ESewerGoblinState.Attacking || !VanceGoblin.Gives || !NativeBus.IsHost) return;
            if (__instance.TargetPlayer == null || !__instance.CanBeginRetieve()) return;
            Mod.Log("Goblin: the congregation was woken; he starts his retrieve for " + __instance.TargetPlayer.PlayerName + " without asking for meth.");
            __instance.BeginRetrieve();
        }
        catch (Exception error) { Mod.Error("Goblin: the retrieve could not be started: " + error); }
    }
}

// The retrieve's per-frame logic without the meth checks, run in place of the game's while the reward holds: the target
// has to stay valid, the goblin walks up, and in reach the grab happens. A timeout or an invalid target cancels as before.
[HarmonyPatch(typeof(SewerGoblinRetrieveBehaviour), nameof(SewerGoblinRetrieveBehaviour.BehaviourUpdate))]
internal static class VanceGoblinWalkPatch
{
    private static bool Prefix(SewerGoblinRetrieveBehaviour __instance)
    {
        try
        {
            if (!VanceGoblin.Gives) return true;
            if (!NativeBus.IsHost || __instance.grabbing) return false;
            var goblin = __instance.Npc?.TryCast<SewerGoblin>();
            var target = __instance.Target;
            if (goblin == null || target == null)
            {
                Mod.Warn("Goblin: the retrieve runs as in the game, " + (goblin == null ? "the behaviour has no sewer goblin" : "there is no target") + ".");
                return true;
            }
            if (!goblin.IsPlayerValidTarget(target))
            {
                Mod.Log("Goblin: " + target.PlayerName + " is no valid target any more; the retrieve is cancelled.");
                __instance.CancelRetrieve();
                return false;
            }
            __instance.timeSinceStart += Time.deltaTime;
            if (__instance.timeSinceStart > 20f)
            {
                Mod.Log("Goblin: the retrieve for " + target.PlayerName + " timed out.");
                goblin.cancelledRetrieveAttempts = 999;
                __instance.CancelRetrieve();
            }
            else if (__instance.WithinRangeOfTarget() && __instance.timeSinceStart > 0.5f) __instance.CompleteRetrieve();
            else if (!__instance.IsTargetDestinationValid())
            {
                if (__instance.GetNewDestination(out var destination)) __instance.Npc.Movement.SetDestination(destination);
                else
                {
                    Mod.Log("Goblin: no way to " + target.PlayerName + "; the retrieve is cancelled.");
                    __instance.CancelRetrieve();
                }
            }
            return false;
        }
        catch (Exception error)
        {
            Mod.Error("Goblin: the retrieve update failed, the game's own runs: " + error);
            return true;
        }
    }
}

// The grab: with the reward the goblin hands a ware over instead of removing the held meth. The vanilla routine runs
// otherwise.
[HarmonyPatch(typeof(SewerGoblinRetrieveBehaviour), nameof(SewerGoblinRetrieveBehaviour.CompleteRetrieve))]
internal static class VanceGoblinGrabPatch
{
    private static bool Prefix(SewerGoblinRetrieveBehaviour __instance)
    {
        try
        {
            if (!VanceGoblin.Gives) return true;
            var goblin = __instance.Npc?.TryCast<SewerGoblin>();
            var target = __instance.Target;
            if (goblin == null || target == null)
            {
                Mod.Warn("Goblin: the grab runs as in the game, " + (goblin == null ? "the behaviour has no sewer goblin" : "there is no target") + ".");
                return true;
            }
            __instance.grabbing = true;
            Mod.Log("Goblin: grabs for " + target.PlayerName + " and hands over a ware instead of taking meth.");
            MelonLoader.MelonCoroutines.Start(VanceGoblin.HandOver(__instance, goblin, target));
            return false;
        }
        catch (Exception error)
        {
            Mod.Error("Goblin: the grab could not be replaced, the game's own runs: " + error);
            return true;
        }
    }
}
