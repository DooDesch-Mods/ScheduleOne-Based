using System;
using System.Collections.Generic;
using Il2CppFishNet;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.PlayerScripts;
using Newtonsoft.Json;
using UnityEngine;

namespace Based.Runtime;

/// <summary>
/// Body reactions of waiting employees while the boss watches: head turn, emotion, a short dance, hands up.
/// The host decides. Dance and hands up are animator bools the host sets through the networked NPC call; head turn
/// and emotion are local per peer in vanilla, so the host sends them over the bus and every peer applies them itself.
/// Only called for employees at their wait spot; walking or working staff never get one.
/// </summary>
internal static class StaffReactions
{
    private const string Wire = "based/react:";
    private const string HandWire = "based/hand:";
    private const string EmotionLabel = "based_watch";
    // Above work behaviours (0 and 5), below combat and police (10).
    private const int LookPriority = 7;
    private static readonly string[] Dances = { "IsDancing1", "IsDancing2", "IsDancing3" };

    private sealed class Packet
    {
        [JsonProperty("n")] public string Npc = "";
        [JsonProperty("k")] public string Kind = "";
        [JsonProperty("p")] public string Player = "";
        [JsonProperty("v")] public string Value = "";
        [JsonProperty("s")] public float Seconds;
        // Look target as an employee GUID instead of a player.
        [JsonProperty("t")] public string TargetNpc = "";
    }

    private sealed class Look { internal Employee Employee = null!; internal Transform Target = null!; internal float Until; }
    private sealed class Pose { internal Employee Employee = null!; internal string Bool = ""; internal float Until; internal float NextAssert; }

    private static readonly List<Look> _looks = new();
    private static readonly List<Pose> _poses = new();
    // What each remote player holds, as its client reports it; the host has no copy of remote inventories.
    private static readonly Dictionary<string, (string Kind, string Name)> _hands = new(StringComparer.Ordinal);
    private static string _sentHand = "";
    private static float _nextHand;
    private static bool _started;

    internal static void Initialize()
    {
        NativeBus.ClientReceived += OnClient;
        NativeBus.HostReceived += OnHost;
    }

    internal static void Reset()
    {
        foreach (var pose in _poses) SetBool(pose.Employee, pose.Bool, false);
        _looks.Clear();
        _poses.Clear();
        _hands.Clear();
        _sentHand = "";
        _started = false;
    }

    /// <summary>The employee turns its head to the player for some seconds, on every peer. The body never turns.</summary>
    internal static void LookAt(Employee employee, Player player, float seconds) => Send(employee, "look", player, "", seconds);

    /// <summary>The employee looks at a colleague for some seconds, on every peer: whom it talks to or answers.</summary>
    internal static void LookAt(Employee employee, Employee colleague, float seconds) => Send(employee, "look", null, "", seconds, colleague);

    /// <summary>A face for some seconds, on every peer. Names: Neutral, Cheery, Happy, Concerned, Annoyed, Angry, Surprised, Scared.</summary>
    internal static void Emote(Employee employee, string emotion, float seconds) => Send(employee, "emote", null, emotion, seconds);

    /// <summary>One of the three vanilla dances for some seconds. Host only; the animator bool replicates.</summary>
    internal static void Dance(Employee employee, float seconds)
    {
        string dance = Dances[UnityEngine.Random.Range(0, Dances.Length)];
        Hold(employee, dance, seconds);
        Mod.Log("Reaction: " + employee.FirstName + " dances (" + dance + ") for " + (int)seconds + " s.");
    }

    /// <summary>Hands up for some seconds. Host only; the animator bool replicates. No panic, flee or police call.</summary>
    internal static void HandsUp(Employee employee, float seconds)
    {
        Hold(employee, "HandsUp", seconds);
        Mod.Log("Reaction: " + employee.FirstName + " raises the hands for " + (int)seconds + " s.");
    }

    /// <summary>What a remote player holds as its client reported it: kind (weapon, product, item, empty) and item name.</summary>
    internal static bool TryRemoteHand(Player player, out string kind, out string name)
    {
        kind = name = "";
        if (player.PlayerCode == null || !_hands.TryGetValue(player.PlayerCode, out var hand)) return false;
        (kind, name) = hand;
        return true;
    }

    internal static void Tick()
    {
        float now = Time.time;
        ReportHand(now);
        for (int i = _looks.Count - 1; i >= 0; i--)
        {
            var look = _looks[i];
            if (now >= look.Until || look.Employee == null || look.Target == null) { _looks.RemoveAt(i); continue; }
            try
            {
                var controller = look.Employee.Avatar?.LookController;
                // Head and eyes only, like vanilla NPCs look at a player. The override lasts one frame; vanilla resets it
                // in LateUpdate.
                controller?.OverrideLookTarget(look.Target.position + Vector3.up * 1.6f, LookPriority, false);
            }
            catch (Exception error)
            {
                Mod.Warn("Reaction: head turn of " + look.Employee.FirstName + " failed and stops: " + error.Message);
                _looks.RemoveAt(i);
            }
        }
        if (!InstanceFinder.IsServer) return;
        for (int i = _poses.Count - 1; i >= 0; i--)
        {
            var pose = _poses[i];
            if (pose.Employee == null) { _poses.RemoveAt(i); continue; }
            bool moving = pose.Employee.Movement != null && pose.Employee.Movement.IsMoving;
            if (now >= pose.Until || moving)
            {
                SetBool(pose.Employee, pose.Bool, false);
                if (moving) Mod.Log("Reaction: " + pose.Employee.FirstName + " stops " + pose.Bool + ": it walks.");
                _poses.RemoveAt(i);
                continue;
            }
            // The animator resets on visibility changes; assert the bool again now and then.
            if (now >= pose.NextAssert)
            {
                pose.NextAssert = now + 1f;
                SetBool(pose.Employee, pose.Bool, true);
            }
        }
    }

    private static void Hold(Employee employee, string animatorBool, float seconds)
    {
        if (!InstanceFinder.IsServer) { Mod.Warn("Reaction: " + animatorBool + " asked on a client; only the host sets it."); return; }
        _poses.RemoveAll(p => p.Employee != null && p.Employee.Pointer == employee.Pointer && p.Bool == animatorBool);
        _poses.Add(new Pose { Employee = employee, Bool = animatorBool, Until = Time.time + seconds, NextAssert = 0f });
    }

    private static void SetBool(Employee employee, string animatorBool, bool value)
    {
        try { employee.SetAnimationBool_Networked(null, animatorBool, value); }
        catch (Exception error) { Mod.Warn("Reaction: " + animatorBool + "=" + value + " for " + employee.FirstName + " failed: " + error.Message); }
    }

    private static void Send(Employee employee, string kind, Player? player, string value, float seconds, Employee? colleague = null)
    {
        if (!InstanceFinder.IsServer) return;
        var packet = new Packet
        {
            Npc = employee.GUID.ToString(), Kind = kind, Player = player?.PlayerCode ?? "", Value = value, Seconds = seconds,
            TargetNpc = colleague != null ? colleague.GUID.ToString() : "",
        };
        string payload = Wire + JsonConvert.SerializeObject(packet);
        var players = Player.PlayerList;
        int sent = 0;
        for (int i = 0; players != null && i < players.Count; i++)
        {
            var connection = players[i]?.Connection;
            if (connection == null) continue;
            try { NativeBus.SendToPeer(connection.ClientId, payload); sent++; }
            catch (Exception error) { Mod.Warn("Reaction: " + kind + " to peer " + connection.ClientId + " failed: " + error.Message); }
        }
        Mod.Log("Reaction: " + employee.FirstName + " " + (kind == "look" ? "looks at " + (colleague != null ? colleague.FirstName : player?.PlayerName ?? "?") : kind + " " + value)
            + " for " + (int)seconds + " s (" + sent + " peers).");
    }

    private static void OnClient(string payload)
    {
        if (!payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        Packet? packet;
        try { packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)); }
        catch (Exception error) { Mod.Warn("Reaction: unreadable message from the host: " + error.Message); return; }
        if (packet == null) { Mod.Warn("Reaction: empty message from the host."); return; }
        var employee = Find(packet.Npc);
        if (employee == null) { Mod.Warn("Reaction: " + packet.Kind + " for unknown employee " + packet.Npc + " dropped."); return; }
        switch (packet.Kind)
        {
            case "look":
                Transform? target = null;
                if (!string.IsNullOrEmpty(packet.TargetNpc)) target = Find(packet.TargetNpc)?.transform;
                else
                {
                    var players = Player.PlayerList;
                    for (int i = 0; players != null && i < players.Count; i++)
                        if (players[i] != null && players[i].PlayerCode == packet.Player) { target = players[i].transform; break; }
                }
                if (target == null) { Mod.Warn("Reaction: look target " + packet.Player + packet.TargetNpc + " not found."); return; }
                _looks.RemoveAll(l => l.Employee != null && l.Employee.Pointer == employee.Pointer);
                _looks.Add(new Look { Employee = employee, Target = target, Until = Time.time + packet.Seconds });
                break;
            case "emote":
                try
                {
                    var emotions = employee.Avatar?.EmotionManager;
                    if (emotions == null) { Mod.Warn("Reaction: " + employee.FirstName + " has no emotion manager."); return; }
                    if (!emotions.HasEmotion(packet.Value)) { Mod.Warn("Reaction: emotion " + packet.Value + " is unknown to this game version."); return; }
                    emotions.AddEmotionOverride(packet.Value, EmotionLabel, packet.Seconds, 5);
                }
                catch (Exception error) { Mod.Warn("Reaction: emotion " + packet.Value + " for " + employee.FirstName + " failed: " + error.Message); }
                break;
            default:
                Mod.Warn("Reaction: unknown kind " + packet.Kind + " from the host.");
                return;
        }
        if (!InstanceFinder.IsServer) Mod.Log("Reaction: " + employee.FirstName + " " + packet.Kind + " " + packet.Value + " here for " + (int)packet.Seconds + " s.");
    }

    // A client tells the host what it holds whenever that changes, at most once per second.
    private static void ReportHand(float now)
    {
        if (now < _nextHand || InstanceFinder.IsServer || !NativeBus.IsConnected) return;
        _nextHand = now + 1f;
        var local = Player.Local;
        if (local == null) return;
        var (kind, name) = ChatterFacts.LocalHand(local);
        string hand = kind + "|" + name;
        if (hand == _sentHand) return;
        try
        {
            NativeBus.SendToHost(HandWire + hand);
            _sentHand = hand;
            if (!_started) { _started = true; Mod.Log("Reaction: this client reports its hand to the host."); }
        }
        catch (Exception error) { Mod.Warn("Reaction: hand report to the host failed: " + error.Message); }
    }

    private static void OnHost(int peer, string payload)
    {
        if (!payload.StartsWith(HandWire, StringComparison.Ordinal)) return;
        string id = NativeBus.PeerPlayerId(peer);
        if (string.IsNullOrEmpty(id)) { Mod.Warn("Reaction: hand report from unknown peer " + peer + " dropped."); return; }
        string body = payload.Substring(HandWire.Length);
        int bar = body.IndexOf('|');
        _hands[id] = bar < 0 ? (body, "") : (body.Substring(0, bar), body.Substring(bar + 1));
#if DEBUG
        Mod.Log("Reaction: player " + id + " holds " + body + ".");
#endif
    }

    private static Employee? Find(string guid)
    {
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        if (manager?.AllEmployees == null) return null;
        foreach (var employee in manager.AllEmployees)
            if (employee != null && employee.GUID.ToString() == guid) return employee;
        return null;
    }
}
