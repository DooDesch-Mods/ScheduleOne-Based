using System;
using System.Collections.Generic;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;

namespace Based.Runtime;

/// <summary>
/// "The boss is watching": a player who keeps watching the waiting crew walks it through a ladder of reactions, one
/// beat every 10 to 20 s, instead of the 90 s budget of a player who only passes by.
/// </summary>
internal static partial class ChatterDirector
{
    // Breaks in watching shorter than this do not end the watch.
    private const float WatchGrace = 3f;
    private const float BeatMin = 10f, BeatMax = 20f, LateBeatMin = 15f, LateBeatMax = 30f;
    // Per employee during a watch, instead of the 5 minutes of the normal path.
    private const float WatchEmployeeGap = 40f;
    // Watching working staff without a break shortens the passer-by budget to this.
    private const float WorkWatchGap = 25f, WorkWatchAfter = 10f;

    private static readonly (string Trigger, float After)[] Ladder =
    {
        ("watch.notice", 3f), ("watch.address", 8f), ("watch.group", 20f), ("watch.busy", 30f),
        ("watch.show", 45f), ("watch.joke", 60f), ("watch.long", 120f),
    };
    private const int BusyStep = 3;
    // After the ladder: beats every 15 to 30 s from these, lines about the moment first.
    private static readonly string[] LateBeats = { "look", "watch.joke", "watch.long", "watch.group", "look", "watch.address" };
    private static readonly List<Employee> _crewSeen = new();

    /// <summary>Players watching the crew of this base right now.</summary>
    internal static int WatchersAt(string baseCode)
    {
        int count = 0;
        foreach (var watcher in _watchers.Values)
            if (watcher.WatchSince >= 0f && watcher.At == baseCode) count++;
        return count;
    }

    /// <summary>The watch ladder for one player. True when the ladder owns this tick (the normal path stays quiet).</summary>
    private static bool TickWatch(Base place, Watcher watcher, Player player, float now, float scale, Employee? best, bool busy)
    {
#if DEBUG
        // "watch off" makes every employee count as watched to test the normal path; the ladder stays out of it.
        if (DebugIgnoreWatch) return false;
#endif
        bool watching = _crewSeen.Count > 0;
        // A watch whose last sight is older than the grace (the player left the base in between) is over.
        if (watcher.WatchSince >= 0f && now - watcher.WatchSeen > WatchGrace)
        {
            EndWatch(place, watcher, player, now);
            if (!watching) return false;
        }
        if (watching)
        {
            if (watcher.WatchSince < 0f)
            {
                watcher.WatchSince = now;
                watcher.WatchStep = 0;
                watcher.NextBeat = now;
                watcher.WeaponDone = watcher.DuoDone = false;
                Mod.Log("Chatter: " + watcher.Id + " starts watching the crew at " + place.Code + ".");
            }
            watcher.WatchSeen = now;
        }
        else if (watcher.WatchSince >= 0f && now - watcher.WatchSeen > WatchGrace)
        {
            EndWatch(place, watcher, player, now);
            return false;
        }
        if (watcher.WatchSince < 0f) return false;
        // The player looks at someone on the way or at work: that line comes from the normal path (trigger work).
        if (best != null && !InCrew(best)) return false;
        if (!watching || busy) return true;

        float watched = now - watcher.WatchSince;
        if (watcher.WatchStep > BusyStep) StaffIdleLife.Suppress(place.Code, now + 10f);

        string? trigger = null;
        string? due = null;
        if (!watcher.WeaponDone && ChatterFacts.HoldsWeapon(player)) { trigger = "watch.weapon"; watcher.WeaponDone = true; }
        else
        {
            if (now < watcher.NextBeat) return true;
            // A queued event (pay, delivery, build, ...) is said on the beat instead of the next step.
            due = DueEvent(place, now);
            if (due != null) trigger = due;
            else if (watcher.WatchStep < Ladder.Length)
            {
                if (watched < Ladder[watcher.WatchStep].After * Math.Min(scale, 1f)) return true;
                trigger = Ladder[watcher.WatchStep].Trigger;
            }
            else trigger = LateBeats[UnityEngine.Random.Range(0, LateBeats.Length)];
            if (due == null && !watcher.DuoDone && watcher.WatchStep >= 2 && WatchersAt(place.Code) >= 2) { trigger = "watch.duo"; watcher.DuoDone = true; }
        }

        var speaker = WatchSpeaker(trigger, best, now);
        if (speaker == null) { Why(watcher, "watch: no waiting employee free to speak", now); watcher.NextBeat = now + 2f; return true; }
        if (!Free(speaker.transform.position, now)) { Why(watcher, "watch: someone within " + AreaRadius + " m still speaks", now); watcher.NextBeat = now + 2f; return true; }

        var context = new ChatterContext(speaker, place.Code, player, trigger);
        var line = Choose(place, context, false);
        if (line == null && trigger.StartsWith("watch.", StringComparison.Ordinal) && trigger != "watch.weapon")
        {
            context = new ChatterContext(speaker, place.Code, player, "look");
            line = Choose(place, context, false);
        }
        bool said = line != null && Say(place, speaker, line, context, now, 0);
        if (!said) Why(watcher, "watch: no line fits " + trigger + " for " + speaker.FirstName, now);
        else
        {
            watcher.LastBubble = now;
            watcher.Reason = null;
            WatchAct(place, trigger, speaker, player, now);
        }

        bool ladderStep = trigger.StartsWith("watch.", StringComparison.Ordinal) && trigger != "watch.weapon" && trigger != "watch.duo";
        if (said && !ladderStep && Priority.ContainsKey(trigger)) Consume(place, watcher, trigger, now, scale);
        if (ladderStep && watcher.WatchStep < Ladder.Length) watcher.WatchStep++;
        bool late = watcher.WatchStep >= Ladder.Length;
        watcher.NextBeat = now + UnityEngine.Random.Range(late ? LateBeatMin : BeatMin, late ? LateBeatMax : BeatMax) * scale;
        if (trigger == "watch.long") Persistence.ChatterSave.MarkStarer(place.Code);
        return true;
    }

    // Who says the beat: the bragger for the show, otherwise the employee the player looks at, else the nearest of the
    // crew in view. Only waiting employees take part; walkers and workers never turn or dance.
    private static Employee? WatchSpeaker(string trigger, Employee? best, float now)
    {
        Employee? pick = null;
        if (trigger == "watch.show")
            foreach (var employee in _crewSeen)
                if (MoodOf(employee) == "bragger" && Rested(employee, now)) { pick = employee; break; }
        if (pick == null && best != null && InCrew(best) && Rested(best, now)) pick = best;
        if (pick == null)
            foreach (var employee in _crewSeen)
                if (Rested(employee, now)) { pick = employee; break; }
        return pick;
    }

    // The highest queued event trigger at the base that is still valid, or null.
    private static string? DueEvent(Base place, float now)
    {
        string? best = null;
        int rank = -1;
        foreach (var queued in place.Events)
        {
            if (queued.Until < now || !Priority.TryGetValue(queued.Trigger, out int p) || p <= rank) continue;
            best = queued.Trigger;
            rank = p;
        }
        return best;
    }

    private static bool InCrew(Employee employee)
    {
        foreach (var member in _crewSeen) if (member.Pointer == employee.Pointer) return true;
        return false;
    }

    private static bool Rested(Employee employee, float now) =>
        !_employeeSpoke.TryGetValue(employee.Pointer, out float spoke) || now - spoke >= WatchEmployeeGap;

    private static void WatchAct(Base place, string trigger, Employee speaker, Player player, float now)
    {
        switch (trigger)
        {
            case "watch.notice":
                StaffReactions.LookAt(speaker, player, 6f);
                StaffReactions.Emote(speaker, "Surprised", 2f);
                break;
            case "watch.address":
            case "watch.joke":
            case "watch.long":
                StaffReactions.LookAt(speaker, player, 6f);
                break;
            case "watch.group":
            case "watch.duo":
                foreach (var employee in _crewSeen) StaffReactions.LookAt(employee, player, 5f);
                break;
            case "watch.busy":
                StaffIdleLife.Suppress(place.Code, now + 30f);
                break;
            case "watch.show":
                StaffReactions.Dance(speaker, 4f);
                break;
            case "watch.weapon":
                foreach (var employee in _crewSeen) StaffReactions.HandsUp(employee, 4f);
                break;
        }
    }

    private static void EndWatch(Base place, Watcher watcher, Player player, float now)
    {
        float watched = now - watcher.WatchSince;
        bool relief = watcher.WatchStep >= 2;
        Mod.Log("Chatter: " + watcher.Id + " stops watching the crew at " + place.Code + " after " + (int)watched + " s (step " + watcher.WatchStep + ").");
        watcher.WatchSince = -1f;
        watcher.WatchStep = 0;
        if (!relief) return;
        // The relief comes from the last crew member who still stands at its spot.
        foreach (var employee in place.Staff)
        {
            if (!CanSpeak(employee) || Walking(employee) || employee.WaitOutside == null || !employee.WaitOutside.Active) continue;
            if (!Free(employee.transform.position, now)) return;
            var context = new ChatterContext(employee, place.Code, player, "watch.relief");
            var line = Choose(place, context, false);
            if (line != null && Say(place, employee, line, context, now, 0)) watcher.LastBubble = now;
            return;
        }
    }
}
