using Based.Content;
using Based.Core;
using HarmonyLib;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.Property;
using UnityEngine;
using UnityEngine.AI;

namespace Based.Runtime;

// A finished room holds more employees. The game refuses to load or hire anyone above EmployeeCapacity, so the limit
// has to be up before the save restores them; Mod.Restore runs early enough for that.
internal static class StaffRoom
{
    private const string HolderName = "Based_StaffPlaces";
    private static readonly Dictionary<string, int> VanillaLimits = new(StringComparer.Ordinal);

    // Properties without a Based site, each logged once per load.
    private static readonly HashSet<string> NotOurs = new(StringComparer.Ordinal);

    // The limit Apply set for each property whose finished rooms hold more than the game's value.
    private static readonly Dictionary<string, int> Applied = new(StringComparer.Ordinal);

    // Per property: how often another mod lowered the limit since the last report, and when the next report is due.
    private sealed class Lowering { internal int Count; internal float NextReport; internal bool Warned; }
    private static readonly Dictionary<string, Lowering> Lowered = new(StringComparer.Ordinal);
    private const float ReportEvery = 60f;

    // Mods known to write EmployeeCapacity, named in the warning so a player knows which setting fights Based's.
    private static readonly string[] CapacityMods = { "Operations Manager", "Actually Working Employees", "More Workers", "WorkerLimits" };

    internal static void Reset()
    {
        VanillaLimits.Clear();
        NotOurs.Clear();
        Applied.Clear();
        Lowered.Clear();
    }

    internal static void Apply(SiteDefinition site)
    {
        var property = Singleton<PropertyManager>.Instance?.GetProperty(site.Base.PropertyId);
        if (property == null && site.Guest != null) return;
        if (property == null)
        {
            // Any limit above the game's 1 means a finished room is waiting for its employees.
            if (Limit(site, 1) > 1) throw new InvalidOperationException("Property " + site.Base.PropertyId + " is not loaded.");
            Mod.Log("Employee limit of " + site.Base.PropertyId + " not set: the property is not loaded yet.");
            return;
        }
        int vanilla = VanillaLimit(property);
        int wanted = Limit(site, vanilla);
        // Places made earlier follow the builds: a finished room takes employees in from outside.
        Arrange(site, property);
        // Employee.AssignProperty indexes the idle points without a check, so the places come before the limit.
        if (wanted > vanilla)
        {
            AddPlaces(site, property, wanted);
            Applied[property.PropertyCode] = wanted;
        }
        else Applied.Remove(property.PropertyCode);
        if (property.EmployeeCapacity == wanted) return;
        // Within one session the limit only rises from the game's value, so a higher one comes from another mod
        // (WorkerLimits and similar). Lowering it would drop the employees above Based's limit on the next load.
        if (property.EmployeeCapacity > wanted)
        {
            AddPlaces(site, property, property.EmployeeCapacity);
            Mod.Log("Employee limit of " + site.Base.PropertyId + " stays at " + property.EmployeeCapacity + ", set by another mod above Based's " + wanted + ".");
            return;
        }
        property.EmployeeCapacity = wanted;
        Mod.Log("Employee limit of " + site.Base.PropertyId + " is now " + wanted + " (game value " + vanilla + ").");
    }

    // Runs before every Employee.AssignProperty, on host and clients. A joining client can receive an employee before the
    // host's construction state, and another mod can raise EmployeeCapacity after Based did. AssignProperty gives the
    // new employee the index Employees.Count and reads that idle point without a check; without it the call throws, the
    // employee keeps no idle point and stands wherever its last task ended.
    internal static void EnsurePlaces(Property property)
    {
        var site = Mod.Sites.FirstOrDefault(s => !s.Found && s.Base.PropertyId == property.PropertyCode);
        if (site == null)
        {
            if (NotOurs.Add(property.PropertyCode)) Mod.Log("Employees of " + property.PropertyCode + " keep the game's places: Based does not expand it.");
            return;
        }
        int vanilla = VanillaLimit(property);
        int needed = Math.Max(Math.Max(MaxLimit(site, property), property.EmployeeCapacity), property.Employees.Count + 1);
        if (needed > (property.EmployeeIdlePoints?.Length ?? 0)) AddPlaces(site, property, needed);
    }

    // Another mod can write EmployeeCapacity after Apply: Operations Manager keeps a limit per property in its save
    // settings and writes it back on load, which drops a finished Storage Unit from 8 to the game's 3. Manny's
    // dialogue and the server's hire then refuse every employee above that value, and the next load would drop the
    // employees above it. A lower value than the finished rooms hold is set back here; a higher one is kept.
    // Runs on every peer from the tick and right before each vanilla capacity check.
    internal static void Guard()
    {
        if (Applied.Count == 0) return;
        var manager = Singleton<PropertyManager>.Instance;
        if (manager == null) return;
        foreach (var entry in Applied)
        {
            var property = manager.GetProperty(entry.Key);
            if (property == null)
            {
                Mod.Warn("Employee limit of " + entry.Key + " not checked: the property is gone.");
                continue;
            }
            int now = property.EmployeeCapacity;
            if (now >= entry.Value) continue;
            var site = Mod.Sites.FirstOrDefault(s => !s.Found && s.Base.PropertyId == entry.Key);
            if (site != null) AddPlaces(site, property, entry.Value);
            property.EmployeeCapacity = entry.Value;
            Report(entry.Key, now, entry.Value);
        }
    }

    private static void Report(string code, int lowered, int wanted)
    {
        if (!Lowered.TryGetValue(code, out var state)) Lowered[code] = state = new Lowering();
        state.Count++;
        if (!state.Warned)
        {
            state.Warned = true;
            state.Count = 0;
            state.NextReport = Time.unscaledTime + ReportEvery;
            var loaded = MelonLoader.MelonBase.RegisteredMelons.Select(m => m?.Info?.Name).Where(n => n != null && CapacityMods.Contains(n)).ToList();
            Mod.Warn("Employee limit of " + code + " was lowered to " + lowered + " by another mod; Based sets it back to " + wanted
                + ", the places its finished rooms hold. "
                + (loaded.Count > 0 ? "Loaded mods that change employee limits: " + string.Join(", ", loaded) + "; raise the limit there to " + wanted + " or more." : "No known limit mod is loaded."));
            return;
        }
        if (Time.unscaledTime < state.NextReport) return;
        Mod.Log("Employee limit of " + code + " was lowered again " + state.Count + " time(s) in the last " + (int)ReportEvery + " s; set back to " + wanted + " each time.");
        state.Count = 0;
        state.NextReport = Time.unscaledTime + ReportEvery;
    }

    // Based's limit for the site's current stages, without what another mod adds on top.
    internal static int BuiltLimit(SiteDefinition site, Property property) => Limit(site, VanillaLimit(property));

    // The site that sells the property carries its limit; what found sites of the same property add comes on top.
    private static int Limit(SiteDefinition site, int vanilla) => StagedLimit(site, vanilla) + FoundWith(site).Sum(f => StagedLimit(f, 0));

    private static int StagedLimit(SiteDefinition site, int vanilla) =>
        site.StaffLimit(vanilla, id => Mod.StageOf(site, id), id => Mod.Engine.GetUpgrade(site.Base.Id, id).StoryStep);

    private static IEnumerable<SiteDefinition> FoundWith(SiteDefinition site) =>
        Mod.Sites.Where(s => s.Found && s != site && s.Base.PropertyId == site.Base.PropertyId);

    // Based's limit with every room of the site finished.
    internal static int MaxLimit(SiteDefinition site, Property property) =>
        site.MaxStaffLimit(VanillaLimit(property)) + FoundWith(site).Sum(f => f.MaxStaffLimit(0));

    private static int VanillaLimit(Property property)
    {
        if (!VanillaLimits.TryGetValue(property.PropertyCode, out int vanilla))
            VanillaLimits[property.PropertyCode] = vanilla = property.EmployeeCapacity;
        return vanilla;
    }

    private static void AddPlaces(SiteDefinition site, Property property, int wanted)
    {
        var known = property.EmployeeIdlePoints;
        int have = known == null ? 0 : known.Length;
        if (have >= wanted) return;

        var holder = property.transform.Find(HolderName);
        if (holder == null)
        {
            holder = new GameObject(HolderName).transform;
            holder.SetParent(property.transform, false);
        }
        var places = new Transform[wanted];
        for (int i = 0; i < have; i++) places[i] = known![i];
        for (int i = have; i < wanted; i++)
        {
            var place = new GameObject("Place " + i).transform;
            place.SetParent(holder, false);
            places[i] = place;
        }
        property.EmployeeIdlePoints = places;
        Mod.Log(site.Base.PropertyId + " has " + wanted + " places for employees, " + (wanted - have) + " of them new.");
        Arrange(site, property);
    }

    // Puts every place Based made where an employee can wait now. A place on a spot of a finished room stays there, the
    // others take the free spots in order. Past the last spot, a site whose places are all in its yard shares them; the
    // others, and a site with no spot yet, wait outside near where employees arrive, clear of the rooms the player builds
    // in. The employees follow their place: the game walks them there while they wait.
    private static void Arrange(SiteDefinition site, Property property)
    {
        var known = property.EmployeeIdlePoints;
        var holder = property.transform.Find(HolderName);
        if (known == null || holder == null) return;

        var spots = site.BuiltPlaces(id => Mod.StageOf(site, id)).Concat(FoundWith(site).SelectMany(f => f.BuiltPlaces(id => Mod.StageOf(f, id)))).ToArray();
        var center = Vector3.zero;
        foreach (var spot in site.StaffPlaces) center += spot.At / site.StaffPlaces.Count;
        if (site.StaffPlaces.Count == 0) center = property.transform.position;

        var ours = new List<Transform>();
        for (int i = 0; i < known.Length; i++)
            if (known[i] != null && known[i].parent == holder) ours.Add(known[i]);

        var free = spots.ToList();
        var waiting = new List<Transform>();
        foreach (var place in ours)
        {
            int at = free.FindIndex(s => (s.At - place.position).sqrMagnitude < .0025f);
            if (at >= 0) free.RemoveAt(at);
            else waiting.Add(place);
        }

        bool yard = spots.Length > 0 && site.StaffPlaces.All(p => p.Requires == null);
        var outside = new List<Vector3>();
        int moved = 0, shared = 0;
        foreach (var place in waiting)
        {
            Vector3 target;
            Vector3 faces;
            if (free.Count > 0)
            {
                target = free[0].At;
                faces = free[0].Faces ?? center;
                free.RemoveAt(0);
            }
            else if (yard)
            {
                var spot = spots[shared++ % spots.Length];
                target = spot.At;
                faces = spot.Faces ?? center;
            }
            else
            {
                target = Outside(property, outside);
                outside.Add(target);
                faces = center;
            }
            if ((place.position - target).sqrMagnitude < .0025f) continue;
            place.position = target;
            // IdleBehaviour turns the employee to the place's forward once there.
            var look = new Vector3(faces.x - target.x, 0f, faces.z - target.z);
            if (look.sqrMagnitude > .01f) place.rotation = Quaternion.LookRotation(look);
            else Mod.Warn(site.Base.Id + " " + place.name + " faces its own spot; it keeps its rotation.");
            moved++;
        }
        if (moved > 0)
            Mod.Log(site.Base.PropertyId + ": " + moved + " waiting place(s) set; " + ours.Count + " in all on " + spots.Length
                + " spot(s), " + shared + " sharing one, " + outside.Count + " outside where employees arrive: "
                + string.Join(" ", ours.Select(p => At(p.position))) + ".");
    }

    // Metres between two employees who wait outside, and how far from the arrival point the search goes.
    private const float OutsideGap = 1f;
    private const int OutsideRings = 8;

    // The next free walkable spot around the employee arrival point, on its level and with a route to it.
    private static Vector3 Outside(Property property, List<Vector3> taken)
    {
        // Another mod's property can come without an arrival point.
        var spawn = property.NPCSpawnPoint != null ? property.NPCSpawnPoint.position : property.transform.position;
        int agent = NavMeshUtility.GetNavMeshAgentID("Employee");
        for (int ring = 1; ring <= OutsideRings; ring++)
            for (int x = -ring; x <= ring; x++)
                for (int z = -ring; z <= ring; z++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(z)) != ring) continue;
                    var at = spawn + new Vector3(x, 0f, z) * OutsideGap;
                    // A fresh filter per query: the interop struct wraps a boxed IL2CPP value that does not outlive a call.
                    var filter = new NavMeshQueryFilter { agentTypeID = agent, areaMask = NavMesh.AllAreas };
                    if (!NavMesh.SamplePosition(at, out var hit, .5f, filter) || Math.Abs(hit.position.y - spawn.y) > .6f) continue;
                    if (taken.Any(t => (t - hit.position).sqrMagnitude < OutsideGap * OutsideGap * .25f)) continue;
                    var path = new NavMeshPath();
                    var route = new NavMeshQueryFilter { agentTypeID = agent, areaMask = NavMesh.AllAreas };
                    if (!NavMesh.CalculatePath(spawn, hit.position, route, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                    return hit.position;
                }
        Mod.Warn("No free walkable spot around the employee arrival point of " + property.PropertyCode + "; an employee waits on it.");
        return spawn;
    }

    private static string At(Vector3 p) => p.x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ","
        + p.y.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "," + p.z.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}

// The game's capacity checks: Manny's location choice, the employee's transfer menu and its choice, and the server's
// hire. Each runs the guard first, so a limit another mod lowered in between never refuses a hire the rooms allow.
// S1API has no hook for these checks. Last priority: after the prefixes of mods that write the limit.
[HarmonyPatch]
internal static class StaffLimitBeforeCheck
{
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(Il2CppScheduleOne.Dialogue.DialogueController_Fixer), "CheckChoice");
        yield return AccessTools.DeclaredMethod(typeof(Il2CppScheduleOne.Dialogue.DialogueController_Employee), "CheckChoice");
        yield return AccessTools.DeclaredMethod(typeof(Il2CppScheduleOne.Dialogue.DialogueController_Employee), "ModifyChoiceList");
        yield return AccessTools.DeclaredMethod(typeof(EmployeeManager), "CreateEmployee_Server");
    }

    [HarmonyPriority(Priority.Last)]
    private static void Prefix()
    {
        try { StaffRoom.Guard(); }
        catch (Exception error) { Mod.Warn("Employee limit check before a hire failed: " + error); }
    }
}

[HarmonyPatch(typeof(Employee), nameof(Employee.AssignProperty))]
internal static class EmployeePlaceOnEveryPeer
{
    // After the usual prefixes of other mods, so a capacity they raise in theirs gets its places too, and before
    // Actually Working Employees, whose last prefix shares the points only when there are still too few.
    [HarmonyPriority(Priority.VeryLow)]
    private static void Prefix(Property prop)
    {
        if (prop == null)
        {
            Mod.Warn("An employee was assigned without a property.");
            return;
        }
        try { StaffRoom.EnsurePlaces(prop); }
        catch (Exception error) { Mod.Warn("Places for employees of " + prop.PropertyCode + " not added: " + error); }
    }
}
