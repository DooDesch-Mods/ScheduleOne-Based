using System;
using System.Collections.Generic;
using System.Linq;
using DooDesch.Localization;
using Il2CppFishNet;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.PlayerScripts;
using MelonLoader;
using Newtonsoft.Json;
using UnityEngine;

namespace Based.Runtime;

/// <summary>
/// Decides on the host when an employee says a line, and shows it on every peer in the peer's own language.
/// A line falls only while a player watches the employee; budgets per player, per employee, per base and one speaker
/// per area keep it rare. Events (pay, delivery, construction, rank up, ...) queue a trigger at the base that waits
/// until someone looks.
/// </summary>
internal static partial class ChatterDirector
{
    private const string Wire = "based/chatter:";
    private const float Interval = 0.5f, CollectEvery = 2f;
    // Watching: distance, half view angle, time on target.
    private const float SeeDistance = 12f, SeeAngle = 45f, SeeTime = 2f;
    private const float StareDistance = 6f, StareTime = 4f;
    // Base area: entering, leaving.
    private const float EnterRadius = 40f, LeaveRadius = 60f;
    private const float AreaRadius = 15f, ReplyRadius = 6f, PairRadius = 3f;
    // Budgets in real seconds at the "normal" setting.
    private const float PlayerGap = 90f, EmployeeGap = 300f, PairMin = 300f, PairMax = 600f;
    private const int WindowMax = 5;
    private const float Window = 600f;
    private const float LingerAfter = 300f;
    private const int RecentPerBase = 50;
    private const float EventLife = 600f;

    private static readonly string[] Moods = { "bragger", "grumbler", "chiller", "nerd" };
    // Higher wins when several triggers wait.
    private static readonly Dictionary<string, int> Priority = new(StringComparer.Ordinal)
    {
        ["arrested"] = 9, ["rankup"] = 9, ["newmix"] = 8, ["build"] = 8, ["pay"] = 7, ["delivery"] = 7, ["harvest"] = 7,
        ["return"] = 6, ["arrive"] = 6, ["enter"] = 5, ["stare"] = 4, ["pair"] = 3, ["linger"] = 2, ["work"] = 1, ["look"] = 1,
    };

    private sealed class Event { internal string Trigger = ""; internal float Until; }

    private sealed class Base
    {
        internal string Code = "";
        internal string Name = "";
        internal Vector3 Center;
        internal readonly List<Employee> Staff = new();
        internal readonly List<Event> Events = new();
        internal readonly LinkedList<string> Recent = new();
        internal float NextPair = -1f;
    }

    private sealed class Watcher
    {
        internal string Id = "";
        internal string? At;
        internal float ArrivedAt;
        internal double LeftAtMinute = double.NaN;
        internal string? LastBase;
        internal bool EnterUsed;
        internal float LastBubble = -999f;
        internal readonly Queue<float> Bubbles = new();
        internal readonly Dictionary<IntPtr, float> LookingSince = new();
        internal int ReturnRound;
        internal string? Reason;
        internal float ReasonAt = -999f;
        // The watch ladder (ChatterDirector.Watch.cs).
        internal float WatchSince = -1f, WatchSeen, NextBeat;
        internal int WatchStep;
        internal bool WeaponDone, DuoDone;
        // Since when the player watches any staff without a break (workers included).
        internal float AnySince = -1f;
    }

    private static readonly HashSet<IntPtr> _seenNow = new();
    private static readonly List<IntPtr> _lookedAway = new();
    private static float _nextCollect;

    private sealed class Speech { internal Vector3 At; internal float Until; }

    private sealed class Pending
    {
        internal ChatterLine Line = null!;
        internal Base Base = null!;
        internal Employee Previous = null!;
        internal float At;
        internal int Depth;
        internal Player? Watcher;
        // Who answers, picked when the line is said so both can turn to each other in time.
        internal Employee? Responder;
        internal bool Turned;
    }

    private sealed class Packet
    {
        [JsonProperty("k")] public string Key = "";
        [JsonProperty("e")] public string English = "";
        [JsonProperty("v")] public Dictionary<string, string> Values = new();
        [JsonProperty("n")] public string Npc = "";
        [JsonProperty("d")] public float Duration;
    }

    private static readonly Dictionary<string, Base> _bases = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Watcher> _watchers = new(StringComparer.Ordinal);
    private static readonly Dictionary<IntPtr, float> _employeeSpoke = new();
    private static readonly List<Speech> _speeches = new();
    private static readonly List<Pending> _pending = new();
    private static MelonPreferences_Entry<string>? _setting;
    private static float _next;
    private static bool _started, _reportedFirst;
    private static int _spoken;
#if DEBUG
    internal static float DebugScale = 1f;
    internal static bool DebugIgnoreWatch;
#endif

    internal static event Action<string, string, Employee>? LineSpoken;

    // Gap multiplier from the preference; 0 means off.
    private static float Scale
    {
        get
        {
            float scale = (_setting?.Value ?? "normal").Trim().ToLowerInvariant() switch
            {
                "off" => 0f,
                "rare" => 2f,
                "chatty" => 0.6f,
                _ => 1f,
            };
#if DEBUG
            scale *= DebugScale;
#endif
            return scale;
        }
    }

    internal static void Initialize()
    {
        var category = MelonPreferences.CreateCategory("Based", "Based");
        _setting = category.CreateEntry("StaffChatter", "normal", "Staff chatter",
            "How often employees say a line in a speech bubble: off, rare, normal or chatty.");
        ChatterRegistry.LoadBuiltIn();
        ChatterRegistry.LoadUserData();
        ChatterFacts.Register();
        NativeBus.ClientReceived += OnClient;
        Mod.Log("Staff chatter is " + _setting.Value + " (MelonPreferences Based.StaffChatter); " + ChatterRegistry.Lines.Count + " lines, "
            + ChatterRegistry.FactCount + " facts, " + ChatterRegistry.PlaceholderCount + " placeholders.");
    }

    internal static void Reset()
    {
        _bases.Clear();
        _watchers.Clear();
        _employeeSpoke.Clear();
        _speeches.Clear();
        _pending.Clear();
        _next = 0f;
        _started = _reportedFirst = false;
        _spoken = 0;
        ChatterRegistry.ResetSession();
        ChatterFacts.Reset();
    }

    /// <summary>Queues a trigger at a base; it waits there until a player watches one of its employees.</summary>
    internal static void Raise(string propertyCode, string trigger, float life = EventLife)
    {
        if (!_bases.TryGetValue(propertyCode, out var place))
        {
            Mod.Log("Chatter: " + trigger + " at " + propertyCode + " not queued: no employees there.");
            return;
        }
        place.Events.RemoveAll(e => e.Trigger == trigger);
        place.Events.Add(new Event { Trigger = trigger, Until = Time.time + life });
#if DEBUG
        Mod.Log("Chatter: " + trigger + " queued at " + propertyCode + " for " + (int)life + " s.");
#endif
    }

    /// <summary>Queues a trigger at every base, for player-wide events like a rank up.</summary>
    internal static void RaiseEverywhere(string trigger, float life)
    {
        foreach (var code in _bases.Keys.ToList()) Raise(code, trigger, life);
    }

    internal static void Tick()
    {
        float now = Time.time;
        if (now < _next) return;
        _next = now + Interval;
        if (!InstanceFinder.IsServer) return;
        if (!_started)
        {
            _started = true;
            Mod.Log("Chatter: host director running.");
        }
        if (now >= _nextCollect)
        {
            _nextCollect = now + CollectEvery;
            CollectBases();
        }
        ChatterFacts.Poll(now);
        float scale = Scale;
        if (scale <= 0f) return;
        _speeches.RemoveAll(s => s.Until < now);
        foreach (var place in _bases.Values) place.Events.RemoveAll(e => e.Until < now);
        RunPending(now);

        var players = Player.PlayerList;
        for (int i = 0; players != null && i < players.Count; i++)
        {
            var player = players[i];
            if (player == null) continue;
            try { TickPlayer(player, now, scale); }
            catch (Exception error) { Mod.Warn("Chatter: tick for player " + player.PlayerName + " failed: " + error.Message); }
        }
    }

    private static void CollectBases()
    {
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        foreach (var place in _bases.Values) place.Staff.Clear();
        if (manager?.AllEmployees == null) return;
        foreach (var employee in manager.AllEmployees)
        {
            var property = employee?.AssignedProperty;
            if (employee == null || property == null || employee.Fired) continue;
            string code = property.PropertyCode;
            if (!_bases.TryGetValue(code, out var place))
            {
                _bases[code] = place = new Base { Code = code, Name = property.PropertyName };
                Mod.Log("Chatter: base " + code + " (" + place.Name + ") tracked.");
            }
            place.Staff.Add(employee);
        }
        foreach (var place in _bases.Values)
        {
            if (place.Staff.Count == 0) continue;
            var sum = Vector3.zero;
            int count = 0;
            foreach (var employee in place.Staff)
            {
                var point = employee.WaitOutside?.IdlePoint;
                sum += point != null ? point.position : employee.transform.position;
                count++;
            }
            place.Center = sum / count;
        }
    }

    private static void TickPlayer(Player player, float now, float scale)
    {
        string id = player.PlayerCode ?? player.PlayerName ?? "player";
        if (!_watchers.TryGetValue(id, out var watcher)) _watchers[id] = watcher = new Watcher { Id = id };
        var position = player.transform.position;
        UpdateVisit(watcher, player, position, now);
        if (watcher.At == null || !_bases.TryGetValue(watcher.At, out var place)) return;

        while (watcher.Bubbles.Count > 0 && watcher.Bubbles.Peek() < now - Window) watcher.Bubbles.Dequeue();
        var (eye, forward) = ChatterFacts.View(player);
        bool busy = ChatterFacts.PlayerBusy(player);

        // Who this player watches, and for how long.
        Employee? best = null;
        float bestAngle = 999f;
        var seen = _seenNow;
        seen.Clear();
        _crewSeen.Clear();
        foreach (var employee in place.Staff)
        {
            if (!CanSpeak(employee)) continue;
            var head = employee.transform.position + Vector3.up * 1.6f;
            var to = head - eye;
            float distance = to.magnitude;
            float angle = Vector3.Angle(forward, to);
            bool sees =
#if DEBUG
                DebugIgnoreWatch ||
#endif
                (distance <= SeeDistance && angle <= SeeAngle && ChatterFacts.LineOfSight(eye, head, employee, player));
            if (!sees) continue;
            seen.Add(employee.Pointer);
            if (employee.WaitOutside != null && employee.WaitOutside.Active && !Walking(employee)) _crewSeen.Add(employee);
            if (!watcher.LookingSince.ContainsKey(employee.Pointer)) watcher.LookingSince[employee.Pointer] = now;
            if (now - watcher.LookingSince[employee.Pointer] < SeeTime) continue;
            if (angle < bestAngle) { bestAngle = angle; best = employee; }
        }
        _lookedAway.Clear();
        foreach (var key in watcher.LookingSince.Keys) if (!seen.Contains(key)) _lookedAway.Add(key);
        foreach (var key in _lookedAway) watcher.LookingSince.Remove(key);
        if (seen.Count == 0) watcher.AnySince = -1f;
        else if (watcher.AnySince < 0f) watcher.AnySince = now;
        if (TickWatch(place, watcher, player, now, scale, best, busy)) return;
        // A player who keeps watching working staff gets lines more often than one who passes by.
        bool keepsWatching = watcher.AnySince >= 0f && now - watcher.AnySince >= WorkWatchAfter;
        float gap = (keepsWatching ? WorkWatchGap : PlayerGap) * scale;
        if (best == null) { Why(watcher, seen.Count == 0 ? "no employee in view" : "looking for less than " + SeeTime + " s", now); return; }
        if (busy) { Why(watcher, "player is busy (phone, menu, dialogue, police)", now); return; }
        if (now - watcher.LastBubble < gap) { Why(watcher, "player budget: last line " + (int)(now - watcher.LastBubble) + " s ago", now); return; }
        if (!keepsWatching && watcher.Bubbles.Count >= WindowMax) { Why(watcher, "player budget: " + WindowMax + " lines in 10 min", now); return; }

        var trigger = PickTrigger(place, watcher, player, best, now, scale, gap);
        if (trigger == null) { Why(watcher, "no trigger due", now); return; }
        var speaker = trigger.Value.Speaker;
        if (!Free(speaker.transform.position, now)) { Why(watcher, "someone within " + AreaRadius + " m still speaks", now); return; }
        if (_employeeSpoke.TryGetValue(speaker.Pointer, out float spoke) && now - spoke < EmployeeGap * scale && trigger.Value.Name != "return")
        {
            Why(watcher, speaker.FirstName + " spoke " + (int)(now - spoke) + " s ago", now);
            return;
        }
        var context = new ChatterContext(speaker, place.Code, player, trigger.Value.Name);
        var line = Choose(place, context, false);
        if (line == null) { Why(watcher, "no line fits " + trigger.Value.Name + " for " + speaker.FirstName, now); return; }
        if (!Say(place, speaker, line, context, now, 0)) { Why(watcher, line.Key + " has a placeholder without value", now); return; }
        watcher.Reason = null;
        watcher.LastBubble = now;
        watcher.Bubbles.Enqueue(now);
        Consume(place, watcher, trigger.Value.Name, now, scale);
    }

    private readonly struct Pick
    {
        internal Pick(string name, Employee speaker) { Name = name; Speaker = speaker; }
        internal string Name { get; }
        internal Employee Speaker { get; }
    }

    private static Pick? PickTrigger(Base place, Watcher watcher, Player player, Employee looked, float now, float scale, float lookGap)
    {
        // A queued event of the base wins; the employee the player looks at says it.
        var queued = place.Events.OrderByDescending(e => Priority.TryGetValue(e.Trigger, out int p) ? p : 0).FirstOrDefault();
        if (watcher.ReturnRound > 0) return new Pick("return", looked);
        if (queued != null) return new Pick(queued.Trigger, looked);

        var to = looked.transform.position - player.transform.position;
        if (to.magnitude <= StareDistance && watcher.LookingSince.TryGetValue(looked.Pointer, out float since) && now - since >= StareTime)
            return new Pick("stare", looked);

        bool waiting = looked.WaitOutside != null && looked.WaitOutside.Active;
        if (waiting && now >= place.NextPair && place.NextPair > 0f)
        {
            foreach (var other in place.Staff)
                if (other.Pointer != looked.Pointer && CanSpeak(other) && other.WaitOutside != null && other.WaitOutside.Active
                    && Vector3.Distance(other.transform.position, looked.transform.position) <= PairRadius)
                    return new Pick("pair", looked);
        }
        if (place.NextPair < 0f) place.NextPair = now + UnityEngine.Random.Range(PairMin, PairMax) * scale;

        bool lingering = now - watcher.ArrivedAt >= LingerAfter;
        if (now - watcher.LastBubble < lookGap) return null;
        if (lingering && UnityEngine.Random.value < 0.3f) return new Pick("linger", looked);
        return new Pick(waiting ? "look" : "work", looked);
    }

    private static void Consume(Base place, Watcher watcher, string trigger, float now, float scale)
    {
        if (trigger == "return")
        {
            watcher.ReturnRound--;
            // The round goes on from the next employee in view after a short pause, not after the full budget.
            if (watcher.ReturnRound > 0) watcher.LastBubble = now - PlayerGap * scale + 5f;
            return;
        }
        if (trigger == "pair") place.NextPair = now + UnityEngine.Random.Range(PairMin, PairMax) * scale;
        if (trigger == "enter" || trigger == "arrive") watcher.EnterUsed = true;
        place.Events.RemoveAll(e => e.Trigger == trigger);
    }

    private static void UpdateVisit(Watcher watcher, Player player, Vector3 position, float now)
    {
        Base? nearest = null;
        float distance = float.MaxValue;
        foreach (var place in _bases.Values)
        {
            if (place.Staff.Count == 0) continue;
            float d = Vector3.Distance(position, place.Center);
            if (d < distance) { distance = d; nearest = place; }
        }
        if (watcher.At != null)
        {
            if (nearest != null && nearest.Code == watcher.At && distance <= LeaveRadius) return;
            Mod.Log("Chatter: " + watcher.Id + " left " + watcher.At + ".");
            watcher.LastBase = watcher.At;
            watcher.At = null;
            watcher.LeftAtMinute = ChatterFacts.GameMinutes();
            watcher.ReturnRound = 0;
        }
        if (nearest == null || distance > EnterRadius) return;
        watcher.At = nearest.Code;
        watcher.ArrivedAt = now;
        watcher.LookingSince.Clear();
        double away = double.IsNaN(watcher.LeftAtMinute) ? double.NaN : ChatterFacts.GameMinutes() - watcher.LeftAtMinute;
        bool cameFromOther = watcher.LastBase != null && watcher.LastBase != nearest.Code;
        string what;
        if (cameFromOther && ChatterFacts.InVehicle(player)) { Raise(nearest.Code, "arrive", 120f); what = "arrive from " + watcher.LastBase; }
        else if (!double.IsNaN(away) && away > 10) { watcher.ReturnRound = Math.Min(3, nearest.Staff.Count); what = "return after " + (int)away + " game minutes"; }
        else { Raise(nearest.Code, "enter", 120f); what = "enter"; }
        Mod.Log("Chatter: " + watcher.Id + " is at " + nearest.Code + " (" + what + ").");
    }

    private static bool CanSpeak(Employee employee)
    {
        if (employee == null || !employee.gameObject.activeInHierarchy || employee.Fired || !employee.IsConscious) return false;
        if (employee.DialogueHandler == null || employee.DialogueHandler.IsDialogueInProgress) return false;
        return true;
    }

    // Why a watching player got no line: logged when the reason changes, at most every 10 s, so "nothing happens" can
    // be told apart from "never ran".
    private static void Why(Watcher watcher, string reason, float now)
    {
        if (reason == watcher.Reason || now - watcher.ReasonAt < 10f) return;
        watcher.Reason = reason;
        watcher.ReasonAt = now;
        Mod.Log("Chatter: no line for " + watcher.Id + ": " + reason + ".");
    }

    private static bool Walking(Employee employee) => employee.Movement != null && employee.Movement.IsMoving;

    private static bool Free(Vector3 at, float now)
    {
        foreach (var speech in _speeches)
            if (speech.Until >= now && Vector3.Distance(speech.At, at) <= AreaRadius) return false;
        return true;
    }

    internal static string MoodOf(Employee employee)
    {
        string guid = employee.GUID.ToString();
        int hash = 17;
        foreach (char c in guid) hash = unchecked(hash * 31 + c);
        return Moods[(hash & 0x7fffffff) % Moods.Length];
    }

    private static ChatterLine? Choose(Base place, ChatterContext context, bool reply, IEnumerable<string>? among = null)
    {
        string mood = MoodOf(context.Speaker);
        var options = new List<(ChatterLine Line, float Weight)>();
        float total = 0f;
        IEnumerable<ChatterLine> pool = among != null
            ? among.Select(k => ChatterRegistry.Lines.TryGetValue(k, out var l) ? l : null).Where(l => l != null)!
            : ChatterRegistry.Lines.Values;
        foreach (var line in pool)
        {
            if (line.IsReply != reply) continue;
            if (!reply && !line.On.Contains(context.Trigger)) continue;
            if (place.Recent.Contains(line.Key)) continue;
            if (!ChatterRegistry.Fits(line, context)) continue;
            // Lines about the moment (they need facts) win clearly; plain small talk is filler.
            float weight = line.When.Length > 0 ? 3f + line.When.Length : 1f;
            if (line.Key.Contains(".smalltalk.", StringComparison.Ordinal)) weight *= 0.3f;
            if (line.Mood != null) weight *= line.Mood == mood ? 2f : 0.5f;
            options.Add((line, weight));
            total += weight;
        }
        if (options.Count == 0)
        {
#if DEBUG
            Mod.Log("Chatter: no line fits " + context.Trigger + " for " + context.Speaker.FirstName + " at " + place.Code + ".");
#endif
            return null;
        }
        float roll = UnityEngine.Random.Range(0f, total);
        foreach (var option in options)
        {
            roll -= option.Weight;
            if (roll <= 0f) return option.Line;
        }
        return options[options.Count - 1].Line;
    }

    private static bool Say(Base place, Employee speaker, ChatterLine line, ChatterContext context, float now, int depth, Employee? before = null)
    {
        var values = ChatterRegistry.Values(line, context);
        if (values == null)
        {
#if DEBUG
            Mod.Log("Chatter: " + line.Key + " skipped: a placeholder has no value.");
#endif
            return false;
        }
        string english = ChatterRegistry.Render(line.Key, "en", line.Text["en"], values);
        float duration = 2f + 0.06f * english.Length;
        // A walking speaker says one line and walks on; a reply chain would trail behind the moving bubble.
        bool walking = Walking(speaker);
        bool replies = line.Replies.Length > 0 && depth < 2 && !walking;
        var packet = new Packet { Key = line.Key, English = english, Values = values, Npc = speaker.GUID.ToString(), Duration = duration };
        string payload = Wire + JsonConvert.SerializeObject(packet);
        int sent = 0;
        var players = Player.PlayerList;
        for (int i = 0; players != null && i < players.Count; i++)
        {
            var connection = players[i]?.Connection;
            if (connection == null) continue;
            try { NativeBus.SendToPeer(connection.ClientId, payload); sent++; }
            catch (Exception error) { Mod.Warn("Chatter: line to peer " + connection.ClientId + " failed: " + error.Message); }
        }
        _speeches.Add(new Speech { At = speaker.transform.position, Until = now + duration + (replies ? 4f : 0f) });
        _employeeSpoke[speaker.Pointer] = now;
        place.Recent.AddLast(line.Key);
        while (place.Recent.Count > RecentPerBase) place.Recent.RemoveFirst();
        _spoken++;
        if (!_reportedFirst)
        {
            _reportedFirst = true;
            Mod.Log("Chatter: first line of the session at " + place.Code + ".");
        }
        Mod.Log("Chatter: " + speaker.FirstName + " at " + place.Code + " says " + line.Key + " (" + context.Trigger + ", depth " + depth + (walking ? ", walking" : string.Empty) + ", " + sent + " peers): " + english);
        try { LineSpoken?.Invoke(line.Key, english, speaker); }
        catch (Exception error) { Mod.Warn("Chatter: an OnLineSpoken handler failed: " + error.Message); }

        if (replies)
        {
            // Back and forth: the one who spoke before answers again when it still stands close.
            var responder = Responder(place, speaker, before);
            if (responder == null)
            {
#if DEBUG
                Mod.Log("Chatter: no colleague within " + ReplyRadius + " m answers " + line.Key + ".");
#endif
            }
            else
            {
                float at = now + UnityEngine.Random.Range(2f, 4f);
                _pending.Add(new Pending { Line = line, Base = place, Previous = speaker, At = at, Depth = depth + 1, Watcher = context.Watcher, Responder = responder });
                StaffReactions.LookAt(speaker, responder, at - now + 3f);
            }
        }
        return true;
    }

    private static void RunPending(float now)
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var pending = _pending[i];
            // The one who answers turns to the speaker a moment before its line appears.
            if (!pending.Turned && pending.Responder != null && pending.Previous != null && now >= pending.At - 1f)
            {
                pending.Turned = true;
                try { StaffReactions.LookAt(pending.Responder, pending.Previous, 6f); }
                catch (Exception error) { Mod.Warn("Chatter: turning " + pending.Responder.FirstName + " to the speaker failed: " + error.Message); }
            }
            if (pending.At > now) continue;
            _pending.RemoveAt(i);
            try { Reply(pending, now); }
            catch (Exception error) { Mod.Warn("Chatter: reply to " + pending.Line.Key + " failed: " + error.Message); }
        }
    }

    private static void Reply(Pending pending, float now)
    {
        if (pending.Previous == null || !CanSpeak(pending.Previous)) return;
        var colleague = pending.Responder;
        if (colleague == null || !CanSpeak(colleague) || Walking(colleague)
            || Vector3.Distance(colleague.transform.position, pending.Previous.transform.position) > ReplyRadius + 1f)
            colleague = Responder(pending.Base, pending.Previous, null);
        if (colleague == null)
        {
#if DEBUG
            Mod.Log("Chatter: no colleague within " + ReplyRadius + " m answers " + pending.Line.Key + ".");
#endif
            return;
        }
        var context = new ChatterContext(colleague, pending.Base.Code, pending.Watcher, "reply");
        context.Cache["colleague"] = pending.Previous.FirstName;
        var line = Choose(pending.Base, context, true, pending.Line.Replies);
        if (line != null) Say(pending.Base, colleague, line, context, now, pending.Depth, pending.Previous);
    }

    // The colleague who answers the speaker: the one who spoke before when it still stands close, else the nearest
    // standing colleague within the reply radius.
    private static Employee? Responder(Base place, Employee speaker, Employee? before)
    {
        var from = speaker.transform.position;
        if (before != null && before.Pointer != speaker.Pointer && CanSpeak(before) && !Walking(before)
            && Vector3.Distance(before.transform.position, from) <= ReplyRadius)
            return before;
        Employee? colleague = null;
        float best = ReplyRadius;
        foreach (var other in place.Staff)
        {
            if (other.Pointer == speaker.Pointer || !CanSpeak(other) || Walking(other)) continue;
            float d = Vector3.Distance(other.transform.position, from);
            if (d <= best) { best = d; colleague = other; }
        }
        return colleague;
    }

    // Every peer, the host included, shows the bubble in its own language.
    private static void OnClient(string payload)
    {
        if (!payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        Packet? packet;
        try { packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)); }
        catch (Exception error) { Mod.Warn("Chatter: unreadable line from the host: " + error.Message); return; }
        if (packet == null) { Mod.Warn("Chatter: empty line from the host."); return; }
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        Employee? speaker = null;
        if (manager?.AllEmployees != null)
            foreach (var employee in manager.AllEmployees)
                if (employee != null && employee.GUID.ToString() == packet.Npc) { speaker = employee; break; }
        if (speaker == null) { Mod.Warn("Chatter: line " + packet.Key + " for unknown employee " + packet.Npc + " dropped."); return; }
        string lang = L10n.Language;
        string text = ChatterRegistry.Render(packet.Key, lang, packet.English, packet.Values);
        speaker.DialogueHandler.ShowWorldspaceDialogue(text, packet.Duration);
        if (!InstanceFinder.IsServer) Mod.Log("Chatter: " + speaker.FirstName + " says " + packet.Key + " [" + lang + "]: " + text);
        else if (lang != "en") Mod.Log("Chatter: shown here in " + lang + ": " + text);
    }

#if DEBUG
    // baseddiag chatter [status|fast|normal|watch on|watch off|say <name> <key>|raise <code> <trigger>|setting <value>]
    internal static string Debug(List<string> args)
    {
        string action = args.Count > 1 ? args[1] : "status";
        float now = Time.time;
        switch (action)
        {
            case "fast": DebugScale = 0.02f; foreach (var w in _watchers.Values) w.LastBubble = -999f; return "chatter gaps at 2 %";
            case "normal": DebugScale = 1f; return "chatter gaps normal";
            case "watch" when args.Count > 2: DebugIgnoreWatch = args[2] == "off"; return "watch condition " + (DebugIgnoreWatch ? "ignored" : "checked");
            case "setting" when args.Count > 2:
                if (_setting == null) return "chatter preference missing";
                _setting.Value = args[2];
                return "chatter setting " + args[2];
            case "raise" when args.Count > 3: Raise(args[2], args[3]); return args[3] + " raised at " + args[2];
            case "say" when args.Count > 3:
            {
                foreach (var place in _bases.Values)
                    foreach (var employee in place.Staff)
                    {
                        if (!employee.FirstName.Equals(args[2], StringComparison.OrdinalIgnoreCase)) continue;
                        if (!ChatterRegistry.Lines.TryGetValue(args[3], out var line)) return "no line " + args[3];
                        var context = new ChatterContext(employee, place.Code, Player.Local, line.On.FirstOrDefault() ?? "look");
                        return Say(place, employee, line, context, now, 0) ? employee.FirstName + " says " + line.Key : line.Key + " not said (placeholder without value)";
                    }
                return "no employee " + args[2];
            }
            case "facts" when args.Count > 2:
            {
                foreach (var place in _bases.Values)
                    foreach (var employee in place.Staff)
                    {
                        if (!employee.FirstName.Equals(args[2], StringComparison.OrdinalIgnoreCase)) continue;
                        var context = new ChatterContext(employee, place.Code, Player.Local, "look");
                        return employee.FirstName + " (" + MoodOf(employee) + ") at " + place.Code + ": " + ChatterFacts.Describe(context);
                    }
                return "no employee " + args[2];
            }
            default:
            {
                var parts = new List<string> { "setting " + (_setting?.Value ?? "?") + ", scale " + Scale + ", spoken " + _spoken + ", lines " + ChatterRegistry.Lines.Count + ", pending " + _pending.Count + ", speeches " + _speeches.Count };
                foreach (var place in _bases.Values)
                    parts.Add("base " + place.Code + ": staff " + place.Staff.Count + ", events " + string.Join(",", place.Events.Select(e => e.Trigger)) + ", pair in " + (int)(place.NextPair - now) + " s, recent " + place.Recent.Count);
                foreach (var w in _watchers.Values)
                    parts.Add("player " + w.Id + ": at " + (w.At ?? "-") + ", last bubble " + (int)(now - w.LastBubble) + " s ago, window " + w.Bubbles.Count + ", looking at " + w.LookingSince.Count + ", return round " + w.ReturnRound);
                return string.Join(" | ", parts);
            }
        }
    }
#endif
}
