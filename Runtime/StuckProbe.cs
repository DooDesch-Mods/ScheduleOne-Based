#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Based.Content;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.Management;
using Il2CppScheduleOne.Tools;
using Il2CppScheduleOne.UI.Management;
using UnityEngine;
using UnityEngine.AI;

namespace Based.Runtime;

/// <summary>
/// Dev tools for employees a player cannot reach with the management clipboard (Based#155): where each employee of a
/// site stands against the Employee NavMesh and the grid, what the clipboard's look ray hits first when aimed at it,
/// whether the clipboard panel opens on it, and a shove off the NavMesh to test the game's recovery.
/// </summary>
internal static class StuckProbe
{
    private static string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    private static string V(Vector3 v) => "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")";

    private static string Path(Transform t)
    {
        var parts = new List<string>();
        for (var at = t; at != null && parts.Count < 5; at = at.parent) parts.Add(at.name);
        parts.Reverse();
        return string.Join("/", parts);
    }

    private static string Role(Employee e) =>
        e.TryCast<Botanist>() != null ? "Botanist" : e.TryCast<Packager>() != null ? "Packager"
        : e.TryCast<Chemist>() != null ? "Chemist" : e.TryCast<Cleaner>() != null ? "Cleaner" : "Employee";

    private static Il2CppScheduleOne.Property.Property Property(SiteDefinition site) =>
        Singleton<Il2CppScheduleOne.Property.PropertyManager>.Instance.GetProperty(site.Base.PropertyId)
        ?? throw new InvalidOperationException("The property is not loaded.");

    private static Employee Find(SiteDefinition site, string name)
    {
        foreach (var e in Property(site).Employees)
            if (e != null && e.FirstName.Equals(name, StringComparison.OrdinalIgnoreCase)) return e;
        throw new InvalidOperationException("No employee '" + name + "' at " + site.Base.Id + ".");
    }

    /// <summary>stuck [list] | look &lt;name&gt; | open &lt;name&gt; | aim &lt;name&gt; | shove &lt;name&gt; dx dy dz</summary>
    internal static void Handle(SiteDefinition site, IReadOnlyList<string> args)
    {
        string what = args.Count > 1 ? args[1] : "list";
        switch (what)
        {
            case "list": List(site); break;
            case "look" when args.Count > 2: Look(Find(site, args[2]), true); break;
            case "open" when args.Count > 2: MelonLoader.MelonCoroutines.Start(Open(Find(site, args[2]))); break;
            case "aim" when args.Count > 2: MelonLoader.MelonCoroutines.Start(Aim(Find(site, args[2]))); break;
            case "put" when args.Count > 5:
                Put(Find(site, args[2]), new Vector3(Num(args[3]), Num(args[4]), Num(args[5])));
                break;
            case "roofscan" when args.Count > 6:
                RoofScan(Num(args[2]), Num(args[3]), Num(args[4]), Num(args[5]), Num(args[6]), args.Count > 7 ? Num(args[7]) : Num(args[6]) + 2f);
                break;
            case "shove" when args.Count > 5:
                Shove(Find(site, args[2]), new Vector3(Num(args[3]), Num(args[4]), Num(args[5])));
                break;
            default: throw new ArgumentException("baseddiag stuck [list] | look <name> | open <name> | aim <name> | shove <name> dx dy dz | put <name> x y z | roofscan x1 z1 x2 z2 minY [maxY]");
        }
    }

    private static float Num(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    private static void List(SiteDefinition site)
    {
        var property = Property(site);
        Mod.Log("baseddiag stuck: " + property.PropertyCode + " has " + property.Employees.Count + " employees.");
        foreach (var e in property.Employees)
        {
            if (e == null) continue;
            var agent = e.Movement?._agent;
            var pos = e.transform.position;
            string mesh = "no Employee NavMesh within 10 m";
            var filter = new NavMeshQueryFilter { agentTypeID = NavMeshUtility.GetNavMeshAgentID("Employee"), areaMask = NavMesh.AllAreas };
            if (NavMesh.SamplePosition(pos, out var hit, 10f, filter))
                mesh = "Employee NavMesh " + F(Vector3.Distance(hit.position, pos)) + " m away (dy " + F(hit.position.y - pos.y) + ")";
            var active = e.Behaviour?.activeBehaviour;
            Mod.Log("baseddiag stuck: " + e.FirstName + " (" + Role(e) + ") at " + V(pos) + ", agent "
                + (agent == null ? "none" : agent.enabled ? "on mesh " + agent.isOnNavMesh + ", type " + agent.agentTypeID : "disabled")
                + ", " + mesh + ", active " + (active != null ? active.Name : "none") + ", moving " + e.Movement?.IsMoving
                + ", destination " + V(e.Movement != null ? e.Movement.CurrentDestination : Vector3.zero)
                + ", tile " + TileUnder(property, pos) + ", clipboard " + Look(e, false) + ".");
        }
    }

    // Grid index and tile coordinates of the grid tile nearest the floor point, within 0.4 m.
    private static string TileUnder(Il2CppScheduleOne.Property.Property property, Vector3 pos)
    {
        string best = "none";
        float bestD = .4f;
        for (int g = 0; g < property.Grids.Count; g++)
        {
            var grid = property.Grids[g];
            if (grid == null) continue;
            foreach (var tile in grid.Tiles)
            {
                if (tile == null) continue;
                var tp = tile.transform.position;
                float d = new Vector2(tp.x - pos.x, tp.z - pos.z).magnitude;
                if (d < bestD && Mathf.Abs(tp.y - pos.y) < 1.2f) { bestD = d; best = g + ":" + tile.x + "," + tile.y; }
            }
        }
        return best;
    }

    /// <summary>
    /// The clipboard's look ray (ManagementWorldspaceCanvas.GetHoveredConfigurable: 6 m, its mask, first hit) from eight
    /// standpoints 1.6 m around the employee at a standing player's eye height, toward the employee's chest. A standpoint
    /// counts only where a player fits (free capsule, floor within 0.6 m). Returns "reached from n of m".
    /// </summary>
    private static string Look(Employee e, bool verbose)
    {
        ManagementWorldspaceCanvas? canvas = null;
        foreach (var c in Resources.FindObjectsOfTypeAll<ManagementWorldspaceCanvas>())
            if (c != null && c.gameObject.scene.IsValid()) canvas = c;
        if (canvas == null) return "no clipboard canvas loaded";
        var floor = e.transform.position;
        var chest = floor + Vector3.up * 1.1f;
        int stands = 0, reached = 0;
        var blockers = new List<string>();
        for (int i = 0; i < 8; i++)
        {
            float a = i * 45f * Mathf.Deg2Rad;
            var feet = new Vector3(floor.x + Mathf.Sin(a) * 1.6f, floor.y, floor.z + Mathf.Cos(a) * 1.6f);
            if (!Physics.Raycast(feet + Vector3.up * .6f, Vector3.down, out var ground, 1.2f, ~0, QueryTriggerInteraction.Ignore)) continue;
            feet.y = ground.point.y;
            bool blocked = false;
            foreach (var c in Physics.OverlapCapsule(feet + Vector3.up * .4f, feet + Vector3.up * 1.6f, .3f, ~0, QueryTriggerInteraction.Ignore))
                if (c != null && c.GetComponentInParent<Il2CppScheduleOne.PlayerScripts.Player>() == null && c.GetComponentInParent<Il2CppScheduleOne.NPCs.NPC>() == null) { blocked = true; break; }
            if (blocked) continue;
            stands++;
            var eye = feet + Vector3.up * 1.6f;
            var dir = (chest - eye).normalized;
            string seen;
            if (Physics.Raycast(eye, dir, out var hit, 6f, canvas.ObjectSelectionLayerMask, QueryTriggerInteraction.Collide))
            {
                var owner = hit.collider.GetComponentInParent<Employee>();
                if (owner != null && owner.Pointer == e.Pointer) { reached++; seen = "employee"; }
                else
                {
                    var item = hit.collider.GetComponentInParent<BuildableItem>();
                    seen = (item != null ? "item '" + item.ItemInstance?.Definition?.ID + "' " : "") + Path(hit.collider.transform)
                        + " (layer " + LayerMask.LayerToName(hit.collider.gameObject.layer) + ") at " + F(hit.distance) + " m";
                }
            }
            else seen = "nothing within 6 m";
            if (seen != "employee") blockers.Add((i * 45) + "deg: " + seen);
            if (verbose) Mod.Log("baseddiag stuck look: " + e.FirstName + " from " + (i * 45) + " deg at " + V(feet) + " sees " + seen + ".");
        }
        string verdict = "reached from " + reached + " of " + stands + " standpoints" + (blockers.Count > 0 ? "; blocked " + string.Join("; ", blockers) : "");
        if (verbose) Mod.Log("baseddiag stuck look: " + e.FirstName + " " + verdict + ".");
        return verdict;
    }

    /// <summary>
    /// Opens the management clipboard on the employee the way ManagementClipboard_Equippable does after the look ray
    /// picked it, then reports whether the panel came up with the employee and closes it a second later.
    /// </summary>
    private static IEnumerator Open(Employee e)
    {
        var clipboard = Singleton<ManagementClipboard>.Instance;
        if (clipboard == null) { Mod.Warn("baseddiag stuck open: no ManagementClipboard loaded."); yield break; }
        var one = e.TryCast<IConfigurable>();
        if (one == null) { Mod.Warn("baseddiag stuck open: " + e.FirstName + " does not present as IConfigurable."); yield break; }
        string configurer = one.CurrentPlayerConfigurer != null ? one.CurrentPlayerConfigurer.name : "none";
        var selection = new Il2CppSystem.Collections.Generic.List<IConfigurable>();
        selection.Add(one);
        string error = "none";
        try { clipboard.Open(selection, null); }
        catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
        yield return new WaitForSeconds(.5f);
        var ui = Singleton<ManagementInterface>.Instance;
        bool panel = ui != null && ui.loadedPanel != null;
        int count = ui?.Configurables?.Count ?? -1;
        Mod.Log("baseddiag stuck open: " + e.FirstName + " clipboard open " + clipboard.IsOpen + ", panel " + panel + ", configurables " + count
            + ", configured by other " + one.IsBeingConfiguredByOtherPlayer + " (configurer before " + configurer + "), exception " + error + ".");
        yield return new WaitForSeconds(.5f);
        if (clipboard.IsOpen) clipboard.Close();
    }

    /// <summary>
    /// The player's own clipboard path on the employee: takes the clipboard from the hotbar, stands at the first standpoint
    /// 1.2 to 3 m around the employee where a player fits (one whose look ray reaches it, if any), looks at its chest, and
    /// reports what the clipboard canvas hovers. Then does what pressing the interact key does (CanOpenClipboard, then
    /// ManagementClipboard.Open with the canvas' selection), reports the panel, and closes it again.
    /// </summary>
    private static IEnumerator Aim(Employee e)
    {
        var inventory = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerInventory>.Instance;
        var camera = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance;
        var mover = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerMovement>.Instance;
        var canvas = Singleton<ManagementWorldspaceCanvas>.Instance;
        var clipboard = Singleton<ManagementClipboard>.Instance;
        if (inventory == null || camera == null || mover == null || canvas == null || clipboard == null)
        {
            Mod.Warn("baseddiag stuck aim: inventory " + (inventory != null) + ", camera " + (camera != null) + ", movement " + (mover != null)
                + ", canvas " + (canvas != null) + ", clipboard " + (clipboard != null) + "; all must be loaded.");
            yield break;
        }
        // The clipboard has its own slot after the hotbar (PlayerInventory.clipboardSlot), not one of hotbarSlots.
        var slot = inventory.clipboardSlot;
        if (slot == null || slot.ItemInstance == null) { Mod.Warn("baseddiag stuck aim: the player has no management clipboard slot or item."); yield break; }
        ProjectFolder.EquipOnly(inventory, slot);

        var floor = e.transform.position;
        var chest = floor + Vector3.up * 1.1f;
        Vector3? stand = null, fallback = null;
        string why = "";
        int tried = 0, fitted = 0;
        // Rings of standpoints from near to far, 16 angles each: next to a wall or an AC unit the nearest ring has no room
        // for a player or no clear line to the employee. The first standpoint whose look ray reaches the employee wins.
        var rings = new[] { 1.6f, 1.2f, 2.2f, 3f };
        for (int i = 0; i < rings.Length * 16 && stand == null; i++)
        {
            float a = (i % 16) * 22.5f * Mathf.Deg2Rad, ring = rings[i / 16];
            var feet = new Vector3(floor.x + Mathf.Sin(a) * ring, floor.y, floor.z + Mathf.Cos(a) * ring);
            tried++;
            if (!Physics.Raycast(feet + Vector3.up * .6f, Vector3.down, out var ground, 1.2f, ~0, QueryTriggerInteraction.Ignore)) continue;
            feet.y = ground.point.y;
            bool blocked = false;
            foreach (var c in Physics.OverlapCapsule(feet + Vector3.up * .4f, feet + Vector3.up * 1.6f, .3f, ~0, QueryTriggerInteraction.Ignore))
                if (c != null && c.GetComponentInParent<Il2CppScheduleOne.PlayerScripts.Player>() == null && c.GetComponentInParent<Il2CppScheduleOne.NPCs.NPC>() == null) { blocked = true; break; }
            if (blocked) continue;
            fitted++;
            fallback ??= feet;
            var eye = feet + Vector3.up * 1.6f;
            if (Physics.Raycast(eye, (chest - eye).normalized, out var hit, 6f, canvas.ObjectSelectionLayerMask, QueryTriggerInteraction.Collide)
                && hit.collider.GetComponentInParent<Employee>()?.Pointer == e.Pointer)
            {
                stand = feet;
                why = "clear line of sight at ring " + F(ring) + " m, angle " + (int)(a * Mathf.Rad2Deg) + " deg, candidate " + tried;
            }
        }
        var at = stand ?? fallback;
        if (at == null) { Mod.Warn("baseddiag stuck aim: no standpoint 1.2 to 3 m around " + e.FirstName + " where a player fits (" + tried + " tried)."); yield break; }
        if (stand == null) why = "no clear line of sight from " + fitted + " of " + tried + " standpoints, first one that fits";
        Mod.Log("baseddiag stuck aim: " + e.FirstName + " standpoint " + V(at.Value) + " picked: " + why + ".");
        mover.Teleport(at.Value, false);
        yield return new WaitForSeconds(.4f);
        // The employee may have moved during the teleport delay, so the look aims at where it stands now.
        chest = e.transform.position + Vector3.up * 1.1f;
        var eyeAt = at.Value + Vector3.up * 1.6f;
        camera.OverrideTransform(eyeAt, Quaternion.LookRotation(chest - eyeAt), 0f, false);
        yield return new WaitForSeconds(.6f);

        string first = "nothing within 6 m";
        if (camera.LookRaycast(6f, out var look, canvas.ObjectSelectionLayerMask))
        {
            var owner = look.collider.GetComponentInParent<Employee>();
            first = owner != null && owner.Pointer == e.Pointer ? "the employee" : Path(look.collider.transform) + " (layer " + LayerMask.LayerToName(look.collider.gameObject.layer) + ") at " + F(look.distance) + " m";
        }
        var hovered = canvas.HoveredConfigurable;
        bool hoversEmployee = hovered != null && hovered.Pointer == e.Pointer;
        var interactable = Singleton<Il2CppScheduleOne.Interaction.InteractionManager>.Instance?.HoveredValidInteractableObject;
        Mod.Log("baseddiag stuck aim: " + e.FirstName + " from " + V(at.Value) + (stand == null ? " (no standpoint sees it)" : "") + ", mask "
            + canvas.ObjectSelectionLayerMask.value + ", canvas open " + canvas.IsOpen + ", first hit " + first + ", canvas hovers "
            + (hovered == null ? "nothing" : hoversEmployee ? "the employee" : "another configurable") + ", hovered interactable "
            + (interactable != null ? Path(interactable.transform) : "none") + ".");

        string error = "none";
        // With no standpoint that sees the employee, the look ray cannot hover it; the reach is then checked the way
        // Open does, by opening the clipboard on the employee directly.
        bool direct = !hoversEmployee && stand == null;
        if (direct) Mod.Log("baseddiag stuck aim: " + e.FirstName + " not hoverable from any standpoint, opening the clipboard on it directly.");
        if ((hoversEmployee && interactable == null) || direct)
        {
            var selection = new Il2CppSystem.Collections.Generic.List<IConfigurable>();
            if (direct) { var one = e.TryCast<IConfigurable>(); if (one != null) selection.Add(one); }
            else
            {
                foreach (var c in canvas.SelectedConfigurables) if (c != null) selection.Add(c);
                if (!canvas.SelectedConfigurables.Contains(hovered!)) selection.Add(hovered!);
            }
            var equippable = UnityEngine.Object.FindObjectOfType<ManagementClipboard_Equippable>();
            try { clipboard.Open(selection, equippable); }
            catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
            yield return new WaitForSeconds(.6f);
        }
        var ui = Singleton<ManagementInterface>.Instance;
        bool panel = ui != null && ui.loadedPanel != null;
        Mod.Log("baseddiag stuck aim: " + e.FirstName + " clipboard opens " + (clipboard.IsOpen && panel) + " (open " + clipboard.IsOpen
            + ", panel " + panel + ", configurables " + (ui?.Configurables?.Count ?? -1) + ", exception " + error + ").");
        if (clipboard.IsOpen) clipboard.Close();
        yield return new WaitForSeconds(.6f);
        camera.StopTransformOverride(0f, true, true);
    }

    /// <summary>
    /// Where the NavMesh lies in the rectangle x1..x2, z1..z2 between minY and maxY, per agent type: every 0.25 m cell is
    /// sampled every 0.5 m of height (radius 0.3, the hit must stay in the cell), and the hits are counted per 0.25 m
    /// height band as walkable area. NavMesh.CalculateTriangulation is stripped from the IL2CPP build.
    /// </summary>
    private static void RoofScan(float x1, float z1, float x2, float z2, float minY, float maxY)
    {
        const float cell = .25f;
        var agents = new[] { "Employee", "Humanoid" };
        var bands = new SortedDictionary<string, int>();
        int cells = 0;
        for (float x = Mathf.Min(x1, x2); x <= Mathf.Max(x1, x2); x += cell)
            for (float z = Mathf.Min(z1, z2); z <= Mathf.Max(z1, z2); z += cell)
            {
                cells++;
                foreach (var agent in agents)
                {
                    var levels = new HashSet<float>();
                    for (float y = minY; y <= maxY; y += .5f)
                    {
                        var filter = new NavMeshQueryFilter { agentTypeID = NavMeshUtility.GetNavMeshAgentID(agent), areaMask = NavMesh.AllAreas };
                        if (!NavMesh.SamplePosition(new Vector3(x, y, z), out var hit, .3f, filter)) continue;
                        if (hit.position.y < minY || hit.position.y > maxY || Mathf.Abs(hit.position.x - x) > cell * .5f || Mathf.Abs(hit.position.z - z) > cell * .5f) continue;
                        levels.Add(Mathf.Floor(hit.position.y * 4f) / 4f);
                    }
                    foreach (var level in levels)
                    {
                        string key = agent + " y " + F(level);
                        bands[key] = (bands.TryGetValue(key, out var n) ? n : 0) + 1;
                    }
                }
            }
        foreach (var pair in bands)
            Mod.Log("baseddiag stuck roofscan: " + pair.Key + ": " + F(pair.Value * cell * cell) + " m2 walkable.");
        Mod.Log("baseddiag stuck roofscan: x " + F(x1) + ".." + F(x2) + ", z " + F(z1) + ".." + F(z2) + ", y " + F(minY) + ".." + F(maxY)
            + ": " + cells + " cells, " + bands.Count + " walkable bands.");
    }
    /// <summary>Warps the employee the game's way (NPCMovement.Warp) to the point, as a vanilla warp after failed walks would.</summary>
    private static void Put(Employee e, Vector3 point)
    {
        var before = e.transform.position;
        e.Movement.Warp(point);
        var agent = e.Movement._agent;
        Mod.Log("baseddiag stuck put: " + e.FirstName + " warped from " + V(before) + " to " + V(e.transform.position)
            + ", agent on mesh " + (agent != null && agent.isOnNavMesh) + ".");
    }
    /// <summary>Moves the employee by the offset with its agent off, as a fall or a push would, then turns the agent on again.</summary>
    private static void Shove(Employee e, Vector3 offset)
    {
        var agent = e.Movement?._agent ?? throw new InvalidOperationException(e.FirstName + " has no NavMesh agent.");
        var before = e.transform.position;
        agent.enabled = false;
        e.transform.position = before + offset;
        agent.enabled = true;
        Mod.Log("baseddiag stuck shove: " + e.FirstName + " moved from " + V(before) + " to " + V(e.transform.position)
            + ", agent on mesh " + agent.isOnNavMesh + ".");
    }
}
#endif
