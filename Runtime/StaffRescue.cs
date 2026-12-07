using System;
using System.Collections.Generic;
using System.Globalization;
using Based.Content;
using Il2CppFishNet;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Employees;
using MelonLoader;
using UnityEngine;
using UnityEngine.AI;

namespace Based.Runtime;

/// <summary>
/// Brings stuck employees of Based properties back to where a player can reach them with the clipboard (Based#155,
/// Based#130). Two states leave an employee standing until the save is reloaded:
///
/// Off the NavMesh (an enabled agent with isOnNavMesh false). NPCMovement.SetDestination then samples for the nearest
/// NavMesh point with SmartSampleNavMesh, whose radius is Mathf.Lerp(1, 10, i / steps) with integer division, so every
/// try uses 1 m, and on the Humanoid mesh instead of the employee's own. It logs "NavMesh sample failed" and returns
/// without a walk result, so Employee.SetDestination's warp after five failed walks never fires either.
///
/// On a NavMesh island, such as the roof of the Sweatshop wing, which the Employee bake covers but no stair or door
/// reaches. An agent that is turned on or warped near it binds to it. Its walks end as Partial at the island's edge,
/// which resets the failure count, so again no warp. The employee waits outside on the roof, out of the player's reach.
///
/// The check acts only on those two states: an off-mesh agent, and an employee that waits outside, stands more than
/// 2 m from its idle point and has no complete Employee NavMesh path to it. Employees at work next to a pot or station,
/// or walking, are never touched. The warp goes to the nearest point of the employee's own NavMesh within 1 m of height
/// (so no other floor or roof), else to its idle point, else to the property's employee spawn point. Host only, like
/// every NPC warp. Actually Working Employees warps employees whose work walk stands still; an off-mesh employee with a
/// live work walk is left to it when it is loaded. The defect is vanilla and hits every property; this covers the Based
/// sites until it moves to Polyfill or Actually Working Employees.
/// </summary>
internal static class StaffRescue
{
    // Seconds between checks, and how long an employee must stay in a stuck state before a warp: the game turns the
    // agent off and on around its own warps, and a walk can end short for a moment while a door opens.
    private const float Interval = 2f, Grace = 6f;
    // Largest height between the employee and the NavMesh point it is warped to. More is another floor or a roof.
    private const float MaxRise = 1.0f;
    // An employee this close to its idle point is waiting where it should.
    private const float IdleReach = 2f;
    private static readonly float[] Radii = { 0.5f, 1f, 2f, 3f, 5f, 7.5f, 10f };

    private sealed class Watch { internal string Reason = ""; internal float Since; }

    private static readonly Dictionary<IntPtr, Watch> _watch = new();
    private static float _next;
    private static bool _reported;
    private static bool? _awe;

    internal static void Reset()
    {
        _watch.Clear();
        _next = 0f;
        _reported = false;
    }

    private static bool AweLoaded()
    {
        if (_awe.HasValue) return _awe.Value;
        _awe = false;
        foreach (MelonBase melon in MelonBase.RegisteredMelons)
            if (melon?.Info?.Name == "Actually Working Employees") _awe = true;
        Mod.Log("Staff check: Actually Working Employees is " + (_awe.Value ? "loaded; employees with a live work walk are left to it." : "not loaded."));
        return _awe.Value;
    }

    internal static void Tick(IReadOnlyList<SiteDefinition> sites)
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + Interval;
        if (!InstanceFinder.IsServer) return;
        var manager = Singleton<Il2CppScheduleOne.Property.PropertyManager>.Instance;
        if (manager == null) return;

        int count = 0;
        var seen = new HashSet<IntPtr>();
        var codes = new HashSet<string>();
        foreach (var site in sites)
        {
            var property = manager.GetProperty(site.Base.PropertyId);
            if (property == null || property.Employees == null || !codes.Add(property.PropertyCode)) continue;
            foreach (var employee in property.Employees)
            {
                if (employee == null) continue;
                count++;
                try { Check(employee, property, seen); }
                catch (Exception error) { Mod.Warn("Staff check of " + employee.FirstName + " at " + property.PropertyCode + " failed: " + error.Message); }
            }
        }
        // Employees that left the property or were fired drop out of the watch list.
        var gone = new List<IntPtr>();
        foreach (var key in _watch.Keys) if (!seen.Contains(key)) gone.Add(key);
        foreach (var key in gone) _watch.Remove(key);

        if (!_reported && count > 0)
        {
            _reported = true;
            Mod.Log("Staff check: watching " + count + " employees of Based properties for standing off the NavMesh or out of reach; "
                + _watch.Count + " stuck now.");
        }
    }

    private static void Check(Employee employee, Il2CppScheduleOne.Property.Property property, HashSet<IntPtr> seen)
    {
        var key = employee.Pointer;
        string? reason = Stuck(employee);
        if (reason == null)
        {
            if (_watch.Remove(key))
                Mod.Log("Staff check: " + Who(employee, property) + " is free again at " + At(employee.transform.position) + ".");
            return;
        }
        seen.Add(key);
        if (!_watch.TryGetValue(key, out var watch) || watch.Reason != reason)
        {
            _watch[key] = new Watch { Reason = reason, Since = Time.unscaledTime };
            Mod.Log("Staff check: " + Who(employee, property) + " " + reason + " at " + At(employee.transform.position)
                + "; moving it in " + Grace.ToString("0", CultureInfo.InvariantCulture) + " s if it stays so.");
            return;
        }
        if (Time.unscaledTime - watch.Since < Grace) return;
        Rescue(employee, property, reason);
        watch.Since = Time.unscaledTime;
    }

    // Why the employee counts as stuck, or null. Only the two states described on the class count.
    private static string? Stuck(Employee employee)
    {
        var movement = employee.Movement;
        var agent = movement != null ? movement._agent : null;
        // An agent that is off on purpose (ragdoll, seat, vehicle, ladder, fired) is the game's business.
        if (agent == null || !agent.enabled || !agent.gameObject.activeInHierarchy || employee.Fired || employee.IsInVehicle || movement!.IsOnLadder)
            return null;
        if (!agent.isOnNavMesh)
        {
            var active = employee.Behaviour?.activeBehaviour;
            bool workWalk = active != null && active.Active && (employee.WaitOutside == null || active.Pointer != employee.WaitOutside.Pointer)
                && movement._hasDestination;
            if (workWalk && AweLoaded()) return null;
            return "stands off the NavMesh";
        }
        var wait = employee.WaitOutside;
        if (wait == null || !wait.Active || wait.IdlePoint == null || movement.IsMoving) return null;
        var here = employee.transform.position;
        var idle = wait.IdlePoint.position;
        if (Vector3.Distance(here, idle) <= IdleReach) return null;
        if (!TryNearest(idle, agent.agentTypeID, out var idleOnMesh, out _)) return null;
        var path = new NavMeshPath();
        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = NavMesh.AllAreas };
        NavMesh.CalculatePath(here, idleOnMesh, filter, path);
        return path.status == NavMeshPathStatus.PathComplete ? null : "waits outside with no path to its idle point";
    }

    private static void Rescue(Employee employee, Il2CppScheduleOne.Property.Property property, string stuck)
    {
        var agent = employee.Movement._agent;
        var before = employee.transform.position;
        var idle = employee.WaitOutside?.IdlePoint;
        string where;
        Vector3 target;
        string refusal = "it is on a NavMesh island";
        if (stuck == "stands off the NavMesh" && TryNearest(before, agent.agentTypeID, out target, out refusal))
            where = "the nearest walkable floor, " + Vector3.Distance(before, target).ToString("0.0", CultureInfo.InvariantCulture) + " m away";
        else if (idle != null && TryNearest(idle.position, agent.agentTypeID, out target, out _))
            where = "its idle point (" + refusal + ")";
        else if (property.NPCSpawnPoint != null && TryNearest(property.NPCSpawnPoint.position, agent.agentTypeID, out target, out _))
            where = "the property's employee spawn point (" + refusal + ", and its idle point has no NavMesh)";
        else
        {
            Mod.Warn("Staff check: " + Who(employee, property) + " " + stuck + " at " + At(before) + " and was not moved: " + refusal
                + ", and neither its idle point nor the property's employee spawn point has NavMesh.");
            return;
        }
        employee.Movement.Warp(target);
        // The game's own recovery turns the agent off and on after a warp, so it binds to the NavMesh at the new spot.
        agent.enabled = false;
        agent.enabled = true;
        Mod.Warn("Staff check: moved " + Who(employee, property) + " from " + At(before) + " to " + At(employee.transform.position)
            + ": it " + stuck + " for " + Grace.ToString("0", CultureInfo.InvariantCulture) + " s; warped to " + where
            + "; on the NavMesh now: " + agent.isOnNavMesh + ".");
    }

    /// <summary>
    /// The nearest point of the agent type's NavMesh within <see cref="MaxRise"/> height of <paramref name="from"/>. The
    /// search grows in steps, so floor a little to the side wins over a roof or another storey straight above or below.
    /// </summary>
    private static bool TryNearest(Vector3 from, int agentType, out Vector3 target, out string refusal)
    {
        target = from;
        string? other = null;
        foreach (float radius in Radii)
        {
            // A fresh filter per query: the interop struct wraps a boxed IL2CPP value that does not outlive a call.
            var filter = new NavMeshQueryFilter { agentTypeID = agentType, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(from, out NavMeshHit hit, radius, filter)) continue;
            float rise = hit.position.y - from.y;
            if (Mathf.Abs(rise) <= MaxRise)
            {
                target = hit.position;
                refusal = "";
                return true;
            }
            other ??= "the nearest walkable floor lies " + Mathf.Abs(rise).ToString("0.0", CultureInfo.InvariantCulture) + " m " + (rise > 0 ? "above" : "below") + " it";
        }
        refusal = other ?? "no NavMesh within 10 m of it";
        return false;
    }

    private static string Who(Employee e, Il2CppScheduleOne.Property.Property property) =>
        e.FirstName + " (" + (e.TryCast<Botanist>() != null ? "Botanist" : e.TryCast<Packager>() != null ? "Packager"
            : e.TryCast<Chemist>() != null ? "Chemist" : e.TryCast<Cleaner>() != null ? "Cleaner" : "Employee") + ") at " + property.PropertyCode;

    private static string At(Vector3 p) => "(" + p.x.ToString("0.00", CultureInfo.InvariantCulture) + ", " + p.y.ToString("0.00", CultureInfo.InvariantCulture) + ", " + p.z.ToString("0.00", CultureInfo.InvariantCulture) + ")";
}
