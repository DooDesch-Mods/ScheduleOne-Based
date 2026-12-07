#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Based.Core;
using Il2CppScheduleOne.Building;
using Il2CppScheduleOne.DevUtilities;
using UnityEngine;
using TileGrid = Il2CppScheduleOne.Tiles.Grid;

namespace Based.Runtime;

// Placement on a property grid without aiming. "ghostat" sets the held item's footprint on a chosen tile in a chosen
// rotation and judges it the way the game's build handler judges its ghost every frame: a tile under every footprint tile,
// no corner obstacle, the tile valid for that footprint. "gridtiles" lists a grid's tiles row by row, "gridshow" lays a
// coloured quad on every tile (white free, red not buildable) for a picture from above.
internal static class GridProbe
{
    private const float Tile = .5f;
    private static readonly List<GameObject> Shown = new();

    private static TileGrid? FindGrid(string part)
    {
        foreach (var g in UnityEngine.Object.FindObjectsOfType<TileGrid>())
            if (g != null && g.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) return g;
        Mod.Warn($"baseddiag grid: no grid named like '{part}'.");
        return null;
    }

    // ghostat <grid> <x> <y> <rotation>: the footprint's lowest grid x and y land on (x, y); the rotation is added to the
    // grid's own yaw, as the build handler adds the player's.
    internal static void At(string gridName, int gx, int gy, float rotation)
    {
        var grid = FindGrid(gridName);
        if (grid == null) return;
        var manager = NetworkSingleton<BuildManager>.Instance;
        var handler = manager != null ? manager.currentBuildHandler : null;
        var update = handler != null ? handler.GetComponent<BuildUpdate_Grid>() : null;
        if (update == null || update.GhostModel == null || update.BuildableItemClass == null)
        {
            Mod.Warn("baseddiag ghostat: no grid placement ghost is active; hold the item first (baseddiag ghost <item>).");
            return;
        }
        var ghost = update.GhostModel.transform;
        var item = update.BuildableItemClass;
        var pairs = item.CoordinateFootprintTilePairs;
        if (pairs.Count == 0) { Mod.Warn("baseddiag ghostat: the held item has no footprint tiles."); return; }
        var t = grid.transform;
        Vector3 keptPosition = ghost.position;
        Quaternion keptRotation = ghost.rotation;
        try
        {
            ghost.rotation = Quaternion.Euler(0f, t.eulerAngles.y + rotation, 0f);
            ghost.position = t.position;
            var first = t.InverseTransformPoint(pairs[0].footprintTile.transform.position) / Tile;
            ghost.position += t.TransformVector(new Vector3(Mathf.Round(first.x) - first.x, 0f, Mathf.Round(first.z) - first.z) * Tile);
            int minX = int.MaxValue, minY = int.MaxValue;
            for (int k = 0; k < pairs.Count; k++)
            {
                var c = grid.GetMatchedCoordinate(pairs[k].footprintTile);
                minX = Math.Min(minX, c.x);
                minY = Math.Min(minY, c.y);
            }
            ghost.position += t.TransformVector(new Vector3(gx - minX, 0f, gy - minY) * Tile);

            bool valid = true;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            var refused = new List<string>();
            for (int k = 0; k < pairs.Count; k++)
            {
                var footprint = pairs[k].footprintTile;
                var c = grid.GetMatchedCoordinate(footprint);
                x0 = Math.Min(x0, c.x); y0 = Math.Min(y0, c.y); x1 = Math.Max(x1, c.x); y1 = Math.Max(y1, c.y);
                var target = grid.GetTile(c);
                string? why = target == null ? "no tile"
                    : footprint.AreCornerObstaclesBlocked(target) ? "corner obstacle"
                    : grid.IsTileValidAtCoordinate(c, footprint, item) ? null
                    : target.BuildableOccupants.Count > 0 ? "occupied by " + target.BuildableOccupants[0].name
                    : "refused (offset " + target.AvailableOffset.ToString("0.00") + ")";
                if (why == null) continue;
                valid = false;
                refused.Add($"{c.x},{c.y} {why}");
            }
            var a = t.TransformPoint(new Vector3((x0 - .5f) * Tile, 0f, (y0 - .5f) * Tile));
            var b = t.TransformPoint(new Vector3((x1 + .5f) * Tile, 0f, (y1 + .5f) * Tile));
            Mod.Log($"baseddiag ghostat: grid '{grid.name}' anchor {gx},{gy} rotation {rotation:0} item '{item.name}': valid {valid}, " +
                    $"tiles x {x0}..{x1} y {y0}..{y1}, world x {Mathf.Min(a.x, b.x):0.000}..{Mathf.Max(a.x, b.x):0.000} " +
                    $"z {Mathf.Min(a.z, b.z):0.000}..{Mathf.Max(a.z, b.z):0.000}" + (refused.Count > 0 ? ", refused " + string.Join("; ", refused) : "") + ".");
        }
        finally
        {
            ghost.position = keptPosition;
            ghost.rotation = keptRotation;
        }
    }

    // gridtiles <grid>: one line per grid row with its tile runs, then the grid's world rectangle and tile count.
    internal static void Tiles(string gridName)
    {
        var grid = FindGrid(gridName);
        if (grid == null) return;
        var t = grid.transform;
        var rows = new SortedDictionary<int, List<int>>();
        int blocked = 0;
        foreach (var tile in grid.Tiles)
        {
            if (tile == null) continue;
            if (!rows.TryGetValue(tile.x, out var list)) rows[tile.x] = list = new List<int>();
            list.Add(tile.y);
            if (!tile.CanBeBuiltOn() || tile.BuildableOccupants.Count > 0) blocked++;
        }
        int count = 0;
        var extent = new Bounds(t.position, Vector3.zero);
        bool started = false;
        foreach (var (x, ys) in rows)
        {
            ys.Sort();
            count += ys.Count;
            var runs = new List<string>();
            for (int i = 0; i < ys.Count; i++)
            {
                int j = i;
                while (j + 1 < ys.Count && ys[j + 1] == ys[j] + 1) j++;
                runs.Add(i == j ? ys[i].ToString() : $"{ys[i]}-{ys[j]}");
                i = j;
            }
            Mod.Log($"baseddiag gridtiles row {x}: {string.Join(",", runs)}");
            foreach (int y in new[] { ys[0], ys[^1] })
                foreach (var corner in new[] { new Vector3((x - .5f) * Tile, 0f, (y - .5f) * Tile), new Vector3((x + .5f) * Tile, 0f, (y + .5f) * Tile) })
                {
                    var p = t.TransformPoint(corner);
                    if (!started) { extent = new Bounds(p, Vector3.zero); started = true; }
                    else extent.Encapsulate(p);
                }
        }
        Mod.Log($"baseddiag gridtiles '{grid.name}': {count} tiles, {blocked} not buildable, yaw {t.eulerAngles.y:0}, " +
                $"world x {extent.min.x:0.000}..{extent.max.x:0.000} z {extent.min.z:0.000}..{extent.max.z:0.000} y {t.position.y:0.000}");
    }

    // gridshow <grid> | gridshow off: a flat quad 6 cm over every tile, above a dug floor's relief, 46 cm wide so the grid
    // lines stay dark between them. Logs how far the floor's collider stands above the tiles.
    internal static void Show(string gridName)
    {
        foreach (var go in Shown) if (go != null) UnityEngine.Object.Destroy(go);
        int removed = Shown.Count;
        Shown.Clear();
        if (gridName == "off") { Mod.Log($"baseddiag gridshow: {removed} quads removed."); return; }
        var grid = FindGrid(gridName);
        if (grid == null) return;
        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) throw new InvalidOperationException("the URP Unlit shader is not loaded");
        var free = new Material(unlit) { name = "Based_GridShowFree" };
        free.SetColor("_BaseColor", new Color(.85f, .95f, .85f));
        var blocked = new Material(unlit) { name = "Based_GridShowBlocked" };
        blocked.SetColor("_BaseColor", new Color(.95f, .2f, .15f));
        int n = 0, red = 0;
        float floorMin = float.MaxValue, floorMax = float.MinValue;
        foreach (var tile in grid.Tiles)
        {
            if (tile == null) continue;
            var at = tile.transform.position;
            if (Physics.Raycast(at + Vector3.up, Vector3.down, out var floorHit, 1.3f, ~0, QueryTriggerInteraction.Ignore))
            {
                floorMin = Mathf.Min(floorMin, floorHit.point.y - at.y);
                floorMax = Mathf.Max(floorMax, floorHit.point.y - at.y);
            }
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = $"Based_GridShow {tile.x},{tile.y}";
            var collider = quad.GetComponent<Collider>();
            if (collider != null) UnityEngine.Object.Destroy(collider);
            quad.transform.position = at + Vector3.up * .06f;
            quad.transform.rotation = Quaternion.Euler(90f, grid.transform.eulerAngles.y, 0f);
            quad.transform.localScale = Vector3.one * .46f;
            bool ok = tile.CanBeBuiltOn() && tile.BuildableOccupants.Count == 0;
            if (!ok) red++;
            quad.GetComponent<Renderer>().sharedMaterial = ok ? free : blocked;
            Shown.Add(quad);
            n++;
        }
        Mod.Log($"baseddiag gridshow '{grid.name}': {n} quads, {red} red, floor collider " +
                (floorMin <= floorMax ? $"{floorMin * 100f:0.0}..{floorMax * 100f:0.0} cm from the tiles" : "not found under the tiles") + ".");
    }
}
#endif
