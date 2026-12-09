using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppFishNet;
using Il2CppScheduleOne.AvatarFramework.Equipping;
using Il2CppScheduleOne.Core.Equipping.Framework;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Employees;
using MelonLoader;
using UnityEngine;

namespace Based.Runtime;

/// <summary>
/// One thing a waiting employee can do while it has no work. Declarative: an equippable (by Resources asset path or as
/// EquippableData), an animator bool and face emotions, plus optional callbacks for anything else. Shaped so a later
/// BasedApi.Staff.RegisterIdleActivity takes it from other mods.
/// </summary>
public sealed class IdleActivity
{
    public IdleActivity(string id) => Id = id;

    /// <summary>Unique key, "owner.name" for activities of other mods.</summary>
    public string Id { get; }

    /// <summary>Relative chance among the activities whose condition holds.</summary>
    public float Weight { get; set; } = 1f;

    /// <summary>Seconds one round of the activity lasts, picked at random between both.</summary>
    public float MinSeconds { get; set; } = 40f;
    public float MaxSeconds { get; set; } = 150f;

    /// <summary>Host-side filter per employee; null means every waiting employee may do it.</summary>
    public Func<Employee, bool>? Condition { get; set; }

    /// <summary>Resources path of an AvatarEquippable, set with NPC.SetEquippable_Networked_Return.</summary>
    public string? EquippableAssetPath { get; set; }

    /// <summary>Supplier of an EquippableData, equipped with NPC.Equip_Networked. Wins over EquippableAssetPath.</summary>
    public Func<EquippableData?>? Equippable { get; set; }

    /// <summary>Animator bool set to true for the activity and back to false at its end, networked to every peer.</summary>
    public string? AnimationBool { get; set; }

    /// <summary>Face emotions shown now and then during the activity (host only, like the game's phone calls).</summary>
    public string[]? Emotions { get; set; }
    public float EmotionGapMin { get; set; } = 5f;
    public float EmotionGapMax { get; set; } = 15f;

    /// <summary>Head IK weight while the activity runs, so the head follows the held item less; null leaves it.</summary>
    public float? IkWeight { get; set; } = 0.3f;

    /// <summary>Extra host-side work at the start and the end. The end callback also runs when work interrupts.</summary>
    public Action<Employee>? OnBegin { get; set; }
    public Action<Employee>? OnEnd { get; set; }
}

/// <summary>
/// The activities a waiting employee can pick from. Based registers the vanilla ones (cigarette, coffee, energy drink,
/// phone, just standing); an activity that fails at runtime is left out for the rest of the session.
/// </summary>
internal static class IdleActivities
{
    private static readonly List<IdleActivity> _all = new();
    private static readonly HashSet<string> _broken = new(StringComparer.Ordinal);

    internal static IReadOnlyList<IdleActivity> All => _all;

    internal static bool Register(IdleActivity activity)
    {
        string? problem = activity == null ? "it is null"
            : string.IsNullOrWhiteSpace(activity.Id) ? "it has no id"
            : _all.Exists(a => a.Id == activity.Id) ? "the id is taken"
            : activity.Weight <= 0f ? "its weight is not above 0"
            : activity.MinSeconds <= 0f || activity.MaxSeconds < activity.MinSeconds ? "its duration range is invalid"
            : null;
        if (problem != null)
        {
            Mod.Warn("Idle activity " + (activity?.Id ?? "<null>") + " not registered: " + problem + ".");
            return false;
        }
        _all.Add(activity!);
        Mod.Log("Idle activity " + activity!.Id + " registered (weight " + activity.Weight + ").");
        return true;
    }

    internal static bool Unregister(string id)
    {
        int removed = _all.RemoveAll(a => a.Id == id);
        if (removed == 0) Mod.Warn("Idle activity " + id + " not unregistered: it is not registered.");
        else Mod.Log("Idle activity " + id + " unregistered.");
        return removed > 0;
    }

    internal static IdleActivity? Find(string id) => _all.Find(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));

    internal static bool Usable(IdleActivity activity) => !_broken.Contains(activity.Id);

    internal static void Break(IdleActivity activity, string reason)
    {
        if (_broken.Add(activity.Id)) Mod.Warn("Idle activity " + activity.Id + " is off for this session: " + reason + ".");
    }

    internal static void ResetSession() => _broken.Clear();
}

/// <summary>
/// Employees that wait at their idle point with nothing to do smoke, drink or look at their phone instead of standing
/// still. Host only: it decides and starts each activity through the game's networked equip and animator calls, so
/// clients see the same. It never moves an employee, sets a destination or touches the idle points (StaffRoom owns
/// those); it only reads WaitOutside and stops at once when the employee leaves it, walks, talks or gets work.
/// </summary>
internal static class StaffIdleLife
{
    // Seconds an employee must stand at its idle point before the first activity, picked per employee so a crew that
    // arrives together does not light up together.
    private const float SettleMin = 5f, SettleMax = 90f;
    // At most this share of the employees waiting at one base does the same activity at a time.
    private const float SameShare = 1f / 3f;
    // Seconds of plain standing between two activities.
    private const float GapMin = 20f, GapMax = 60f;
    private const float Interval = 0.25f;
    private const string EmotionLabel = "based_idle";

    private sealed class Waiter
    {
        internal string Name = "";
        internal float NextStart = -1f;
        internal IdleActivity? Current;
        internal float Ends, NextEmotion;
        internal IEquippedItemHandler? Handler;
        internal AvatarEquippable? Prop;
        internal bool BoolSet;
        internal bool Waiting;
        internal string Base = "";
        // Own random stream per employee, seeded from its GUID, so employees never roll in step.
        internal System.Random Rng = new();
        internal float Roll(float min, float max) => min + (float)Rng.NextDouble() * (max - min);
    }

    // Bases whose crew must not start an activity before the time: the boss watches ("Look busy!").
    private static readonly Dictionary<string, float> _suppressed = new(StringComparer.Ordinal);
    private static readonly HashSet<IntPtr> _seen = new();
    private static readonly List<IntPtr> _gone = new();
    private static readonly List<IdleActivity> _options = new();

    private static readonly Dictionary<IntPtr, Waiter> _waiters = new();
    private static MelonPreferences_Entry<bool>? _enabled;
    private static float _next;
    private static bool _reportedFirst, _reportedOff;
    private static EquippableData? _cigarette;
    private static bool _cigaretteLooked;
#if DEBUG
    // baseddiag idle fast: shorter waits so a test sees every activity within a minute.
    internal static float TimeScale = 1f;
#endif

    internal static bool Enabled => _enabled?.Value ?? true;

    internal static event Action<string, Employee>? ActivityStarted;

    internal static void Initialize()
    {
        var category = MelonPreferences.CreateCategory("Based", "Based");
        _enabled = category.CreateEntry("IdleAnimations", true, "Idle animations",
            "Employees without work smoke, drink or check their phone while they wait.");
        IdleActivities.Register(new IdleActivity("based.cigarette") { Weight = 1f, Equippable = Cigarette });
        IdleActivities.Register(new IdleActivity("based.coffee") { Weight = 0.6f, EquippableAssetPath = "Avatar/Equippables/Coffee", AnimationBool = "Drinking" });
        IdleActivities.Register(new IdleActivity("based.cuke") { Weight = 0.4f, EquippableAssetPath = "Avatar/Equippables/Cuke", AnimationBool = "Drinking" });
        IdleActivities.Register(new IdleActivity("based.phone")
        {
            Weight = 1f,
            EquippableAssetPath = "Avatar/Equippables/Phone_Lowered",
            Emotions = new[] { "Surprised", "Annoyed", "Neutral" },
            IkWeight = null,
        });
        IdleActivities.Register(new IdleActivity("based.stand") { Weight = 0.8f, MinSeconds = 20f, MaxSeconds = 60f, IkWeight = null });
        Mod.Log("Idle animations are " + (Enabled ? "on" : "off") + " (MelonPreferences Based.IdleAnimations).");
    }

    // A scene change destroys every employee; their props go with them.
    internal static void Reset()
    {
        _waiters.Clear();
        _suppressed.Clear();
        _next = 0f;
        _reportedFirst = _reportedOff = false;
        IdleActivities.ResetSession();
    }

    internal static void Tick()
    {
        float now = Time.time;
        if (now < _next) return;
        _next = now + Interval;
        if (!InstanceFinder.IsServer) return;
        if (!Enabled)
        {
            if (_waiters.Count > 0)
            {
                StopAll("idle animations were turned off");
                if (!_reportedOff) { _reportedOff = true; Mod.Log("Idle animations turned off; every running activity ended."); }
            }
            return;
        }
        _reportedOff = false;
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        if (manager?.AllEmployees == null) return;

        _seen.Clear();
        foreach (var employee in manager.AllEmployees)
        {
            if (employee == null) continue;
            var key = employee.Pointer;
            _seen.Add(key);
            if (!_waiters.TryGetValue(key, out var waiter))
                _waiters[key] = waiter = new Waiter { Name = employee.FirstName, Rng = new System.Random(Seed(employee)) };
            waiter.Base = employee.AssignedProperty?.PropertyCode ?? "";
            try { Step(employee, waiter, now); }
            catch (Exception error)
            {
                Mod.Warn("Idle animation of " + waiter.Name + " failed: " + error.Message);
                SafeEnd(employee, waiter, "an error");
                waiter.NextStart = now + GapMax * Scale;
            }
        }
        if (_seen.Count == _waiters.Count) return;
        _gone.Clear();
        foreach (var key in _waiters.Keys) if (!_seen.Contains(key)) _gone.Add(key);
        foreach (var key in _gone)
        {
            if (_waiters[key].Current != null) Mod.Log("Idle animation of " + _waiters[key].Name + " dropped: the employee is gone.");
            _waiters.Remove(key);
        }
    }

    private static float Scale =>
#if DEBUG
        TimeScale;
#else
        1f;
#endif

    private static void Step(Employee employee, Waiter waiter, float now)
    {
        string? blocked = Blocked(employee);
        waiter.Waiting = blocked == null;
        if (blocked != null)
        {
            if (waiter.Current != null) End(employee, waiter, blocked);
            waiter.NextStart = -1f;
            return;
        }
        if (waiter.NextStart < 0f)
        {
            waiter.NextStart = now + waiter.Roll(SettleMin, SettleMax) * Scale;
            return;
        }
        if (waiter.Current != null)
        {
            if (now >= waiter.Ends)
            {
                End(employee, waiter, "its time ran out");
                waiter.NextStart = now + waiter.Roll(GapMin, GapMax) * Scale;
            }
            else if (waiter.Current.Emotions is { Length: > 0 } emotions && now >= waiter.NextEmotion)
            {
                waiter.NextEmotion = now + waiter.Roll(waiter.Current.EmotionGapMin, waiter.Current.EmotionGapMax) * Scale;
                employee.Avatar?.EmotionManager?.AddEmotionOverride(emotions[waiter.Rng.Next(emotions.Length)], EmotionLabel, 2f, 1);
            }
            return;
        }
        if (now < waiter.NextStart) return;
        if (_suppressed.TryGetValue(waiter.Base, out float quietUntil) && now < quietUntil)
        {
            waiter.NextStart = quietUntil + waiter.Roll(GapMin, GapMax) * Scale;
            return;
        }
        var pick = Pick(employee, waiter);
        if (pick == null)
        {
            waiter.NextStart = now + waiter.Roll(GapMin, GapMax) * Scale;
            return;
        }
        if (!Begin(employee, waiter, pick, now)) waiter.NextStart = now + GapMin * Scale;
    }

    /// <summary>Ends the activities at the base and starts none there before <paramref name="until"/>.</summary>
    internal static void Suppress(string baseCode, float until)
    {
        bool fresh = !_suppressed.TryGetValue(baseCode, out float had) || had < Time.time;
        if (!fresh && had >= until) return;
        _suppressed[baseCode] = until;
        if (!fresh) return;
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        int ended = 0;
        if (manager?.AllEmployees != null)
            foreach (var employee in manager.AllEmployees)
            {
                if (employee == null || !_waiters.TryGetValue(employee.Pointer, out var waiter) || waiter.Base != baseCode || waiter.Current == null) continue;
                SafeEnd(employee, waiter, "the boss watches");
                waiter.NextStart = until + waiter.Roll(GapMin, GapMax) * Scale;
                ended++;
            }
        Mod.Log("Idle: the crew at " + baseCode + " looks busy until " + (int)until + " s (" + ended + " activities ended).");
    }

    // Why the employee must not idle-animate now, or null when it waits at its idle point with nothing else going on.
    private static string? Blocked(Employee employee)
    {
        if (!employee.gameObject.activeInHierarchy) return "it is inactive";
        if (employee.Fired) return "it was fired";
        if (!employee.IsConscious || employee.Health == null || employee.Health.IsDead) return "it is not conscious";
        var wait = employee.WaitOutside;
        if (wait == null || !wait.Active) return "it stopped waiting";
        var active = employee.Behaviour?.activeBehaviour;
        if (active == null || active.Pointer != wait.Pointer) return "another behaviour took over";
        if (employee.Movement == null || employee.Movement.IsMoving) return "it walks";
        if (!wait.IsAtIdleLocation()) return "it is away from its idle point";
        if (employee.DialogueHandler != null && employee.DialogueHandler.IsDialogueInProgress) return "a player talks to it";
        return null;
    }

    private static int Seed(Employee employee)
    {
        int hash = 17;
        foreach (char c in employee.GUID.ToString()) hash = unchecked(hash * 31 + c);
        return hash;
    }

    // How many employees waiting at the base do the activity now, and how many wait there in all.
    private static (int Same, int Waiting) Crowd(string baseCode, IdleActivity activity)
    {
        int same = 0, waiting = 0;
        foreach (var other in _waiters.Values)
        {
            if (other.Base != baseCode || !other.Waiting) continue;
            waiting++;
            if (other.Current == activity) same++;
        }
        return (same, waiting);
    }

    private static IdleActivity? Pick(Employee employee, Waiter waiter)
    {
        var options = _options;
        options.Clear();
        float total = 0f;
        foreach (var activity in IdleActivities.All)
        {
            if (!IdleActivities.Usable(activity)) continue;
            bool allowed;
            try { allowed = activity.Condition?.Invoke(employee) ?? true; }
            catch (Exception error)
            {
                IdleActivities.Break(activity, "its condition threw " + error.Message);
                continue;
            }
            if (!allowed) continue;
            var (same, waiting) = Crowd(waiter.Base, activity);
            if (same >= Math.Max(1, (int)Math.Ceiling(waiting * SameShare))) continue;
            options.Add(activity);
            total += activity.Weight;
        }
        if (options.Count == 0) return null;
        float roll = waiter.Roll(0f, total);
        foreach (var activity in options)
        {
            roll -= activity.Weight;
            if (roll <= 0f) return activity;
        }
        return options[options.Count - 1];
    }

    private static bool Begin(Employee employee, Waiter waiter, IdleActivity activity, float now)
    {
        waiter.Current = activity;
        waiter.Ends = now + waiter.Roll(activity.MinSeconds, activity.MaxSeconds) * Scale;
        waiter.NextEmotion = now + waiter.Roll(activity.EmotionGapMin, activity.EmotionGapMax) * Scale;
        try
        {
            activity.OnBegin?.Invoke(employee);
            if (activity.Equippable != null)
            {
                var data = activity.Equippable();
                if (data == null) throw new InvalidOperationException("its equippable is missing");
                waiter.Handler = employee.Equip_Networked(data);
                if (waiter.Handler == null) throw new InvalidOperationException("the game returned no equipped item");
            }
            else if (!string.IsNullOrEmpty(activity.EquippableAssetPath))
            {
                waiter.Prop = employee.SetEquippable_Networked_Return(null, activity.EquippableAssetPath);
                if (waiter.Prop == null) throw new InvalidOperationException("no equippable at " + activity.EquippableAssetPath);
            }
            if (!string.IsNullOrEmpty(activity.AnimationBool))
            {
                employee.SetAnimationBool_Networked(null, activity.AnimationBool, true);
                waiter.BoolSet = true;
            }
            if (activity.IkWeight.HasValue) employee.Avatar?.LookController?.OverrideIKWeight(activity.IkWeight.Value);
        }
        catch (Exception error)
        {
            IdleActivities.Break(activity, error.Message);
            SafeEnd(employee, waiter, "its start failed");
            return false;
        }
        try { ActivityStarted?.Invoke(activity.Id, employee); }
        catch (Exception error) { Mod.Warn("An OnIdleActivityStarted handler failed: " + error.Message); }
        if (!_reportedFirst)
        {
            _reportedFirst = true;
            Mod.Log("Idle animations running: " + waiter.Name + " started " + activity.Id + ".");
        }
#if DEBUG
        Mod.Log("Idle: " + waiter.Name + " starts " + activity.Id + " for " + (int)(waiter.Ends - now) + " s.");
#endif
        return true;
    }

    private static void SafeEnd(Employee employee, Waiter waiter, string why)
    {
        try { End(employee, waiter, why); }
        catch (Exception error)
        {
            Mod.Warn("Idle animation of " + waiter.Name + " not cleaned up: " + error.Message);
            waiter.Current = null;
            waiter.Handler = null;
            waiter.Prop = null;
            waiter.BoolSet = false;
        }
    }

    // Undoes every step Begin took, each on its own so one failure leaves no other prop or animation behind.
    private static void End(Employee employee, Waiter waiter, string why)
    {
        var activity = waiter.Current;
        if (activity == null) return;
        waiter.Current = null;
        void Try(string what, Action step)
        {
            try { step(); }
            catch (Exception error) { Mod.Warn("Idle animation of " + waiter.Name + ": " + what + " failed: " + error.Message); }
        }
        if (waiter.BoolSet) Try("animation reset", () => employee.SetAnimationBool_Networked(null, activity.AnimationBool, false));
        waiter.BoolSet = false;
        if (waiter.Handler != null) Try("unequip", () => employee.Unequip(waiter.Handler));
        waiter.Handler = null;
        if (waiter.Prop != null)
        {
            var prop = waiter.Prop;
            Try("prop removal", () =>
            {
                // Only clear the hand while it still holds our prop; work that started in between may have equipped its own.
                var held = employee.Avatar?.CurrentEquippable;
                if (held != null && held.Pointer == prop.Pointer) employee.SetEquippable_Networked_Return(null, string.Empty);
                else Mod.Log("Idle: " + waiter.Name + " no longer holds the " + activity.Id + " prop; the hand is left as it is.");
            });
        }
        waiter.Prop = null;
        if (activity.Emotions is { Length: > 0 }) Try("emotion reset", () => employee.Avatar?.EmotionManager?.RemoveEmotionOverride(EmotionLabel));
        if (activity.IkWeight.HasValue) Try("head IK reset", () => employee.Avatar?.LookController?.ResetIKWeight());
        if (activity.OnEnd != null) Try("end callback", () => activity.OnEnd(employee));
#if DEBUG
        Mod.Log("Idle: " + waiter.Name + " ends " + activity.Id + ": " + why + ".");
#endif
    }

    private static void StopAll(string why)
    {
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        if (manager?.AllEmployees != null)
            foreach (var employee in manager.AllEmployees)
                if (employee != null && _waiters.TryGetValue(employee.Pointer, out var waiter))
                    SafeEnd(employee, waiter, why);
        _waiters.Clear();
    }

    // The vanilla cigarette data, the same one the game's smokers and Based's construction crew use.
    private static EquippableData? Cigarette()
    {
        if (_cigarette != null || _cigaretteLooked) return _cigarette;
        _cigaretteLooked = true;
        _cigarette = Resources.Load<EquippableData>("equippables/cigarette/Cigarette");
        if (_cigarette == null)
        {
            foreach (var smoker in UnityEngine.Object.FindObjectsOfType<Il2CppScheduleOne.NPCs.Other.SmokeCigarette>())
                if (smoker != null && smoker._cigarette != null) { _cigarette = smoker._cigarette; break; }
        }
        Mod.Log("Idle: the cigarette " + (_cigarette != null ? "was found." : "is missing; employees do not smoke."));
        return _cigarette;
    }

#if DEBUG
    // baseddiag idle [status|fast|normal|start <name|all> <activity>|stop|on|off]
    internal static string Debug(List<string> args)
    {
        string action = args.Count > 1 ? args[1] : "status";
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        switch (action)
        {
            case "fast":
                TimeScale = 0.1f;
                foreach (var w in _waiters.Values) w.NextStart = Mathf.Min(w.NextStart, Time.time + 1f);
                return "idle timings at 10 %";
            case "normal":
                TimeScale = 1f;
                return "idle timings normal";
            case "on":
            case "off":
                if (_enabled == null) return "idle preference missing";
                _enabled.Value = action == "on";
                return "idle animations " + action;
            case "stop":
                StopAll("a debug command");
                return "all idle activities stopped";
            case "nudge" when args.Count > 4:
            {
                // Warps the employee off its idle point; IdleBehaviour then walks it back, as after any short errand.
                float dx = float.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
                float dz = float.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture);
                foreach (var employee in manager.AllEmployees)
                {
                    if (employee == null || !employee.FirstName.Equals(args[2], StringComparison.OrdinalIgnoreCase)) continue;
                    var from = employee.transform.position;
                    employee.Movement.Warp(from + new Vector3(dx, 0f, dz));
                    return employee.FirstName + " warped from " + from.ToString("F1") + " to " + employee.transform.position.ToString("F1");
                }
                return "no employee " + args[2];
            }
            case "start" when args.Count > 3:
            {
                var activity = IdleActivities.Find(args[3]);
                if (activity == null) return "no activity " + args[3];
                int started = 0;
                var notes = new List<string>();
                foreach (var employee in manager.AllEmployees)
                {
                    if (employee == null || (args[2] != "all" && !employee.FirstName.Equals(args[2], StringComparison.OrdinalIgnoreCase))) continue;
                    if (!_waiters.TryGetValue(employee.Pointer, out var waiter)) _waiters[employee.Pointer] = waiter = new Waiter { Name = employee.FirstName };
                    string? blocked = Blocked(employee);
                    if (blocked != null) { notes.Add(employee.FirstName + ": " + blocked); continue; }
                    if (waiter.Current != null) End(employee, waiter, "a debug start");
                    if (Begin(employee, waiter, activity, Time.time)) started++;
                }
                return activity.Id + " started for " + started + (notes.Count > 0 ? "; skipped " + string.Join(", ", notes) : "");
            }
            default:
            {
                var lines = new List<string> { "idle " + (Enabled ? "on" : "off") + ", scale " + TimeScale + ", activities " + string.Join(",", IdleActivities.All.Select(a => a.Id + (IdleActivities.Usable(a) ? "" : "(off)"))) };
                if (manager?.AllEmployees != null)
                    foreach (var employee in manager.AllEmployees)
                    {
                        if (employee == null) continue;
                        _waiters.TryGetValue(employee.Pointer, out var waiter);
                        var held = employee.Avatar?.CurrentEquippable;
                        lines.Add(employee.FirstName + ": " + (Blocked(employee) ?? "waiting")
                            + ", doing " + (waiter?.Current?.Id ?? "-")
                            + (waiter?.Current != null ? " for " + (int)(waiter.Ends - Time.time) + " s" : waiter != null && waiter.NextStart > 0 ? ", next in " + (int)(waiter.NextStart - Time.time) + " s" : "")
                            + ", holds " + (held != null ? held.AssetPath : "-")
                            + ", pos " + employee.transform.position.ToString("F1")
                + ", at " + (employee.AssignedProperty?.PropertyCode ?? "-"));
                    }
                return string.Join(" | ", lines);
            }
        }
    }
#endif
}
