#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using Based.Core;
using UnityEngine;

namespace Based.Runtime;

// Dev checks of a finished build's geometry, for the stage scripts: where a property's grids end against walls, and
// which faces of two parts lie in one plane and flicker.
internal static class BuildChecks
{
    private const float Tile = .5f;

    // Every outer edge of every grid of a property: a wall or railing must stand on the grid line (its face from 2 cm
    // inside the tile to 1 cm outside), and an edge without one must be where the floor ends or another grid goes on.
    // Prints one line per edge that fails, with its offset, and a PASS or FAIL line per grid.
    // With a grid filter only the matching grids are checked, the wall may stand up to "gap" outside the line and "inside"
    // into the tile (dug walls with relief), and an edge towards a missing tile inside the grid's rectangle is a hole left
    // for something standing there: counted, not judged.
    internal static void GridEdges(string code, string? filter = null, float gap = .01f, float inside = .02f)
    {
        _filter = filter;
        _gap = gap;
        _inside = inside;
        Il2CppScheduleOne.Property.Property? property = null;
        foreach (var p in Il2CppScheduleOne.Property.Property.Properties)
            if (p != null && string.Equals(p.PropertyCode, code, StringComparison.OrdinalIgnoreCase)) property = p;
        if (property == null) { Mod.Warn("baseddiag gridedges: no property has the code '" + code + "'."); return; }
        // The game's walls are often one-sided mesh colliders; the probe looks at them from inside, against their faces.
        bool backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try { GridEdgesOf(property, code); }
        finally { Physics.queriesHitBackfaces = backfaces; }
    }

    private static void GridEdgesOf(Il2CppScheduleOne.Property.Property property, string code)
    {
        const float inside = .6f, reach = .85f, wallHeight = .3f;
        int failedGrids = 0;
        for (int gi = 0; gi < property.Grids.Count; gi++)
        {
            var grid = property.Grids[gi];
            if (_filter != null && grid.name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            var t = grid.transform;
            var set = new HashSet<(int, int)>();
            foreach (var tile in grid.Tiles) if (tile != null) set.Add((tile.x, tile.y));
            if (set.Count == 0) { Mod.Log($"baseddiag gridedges grid {gi} '{grid.name}': no tiles."); continue; }
            int rx0 = set.Min(c => c.Item1), rx1 = set.Max(c => c.Item1), ry0 = set.Min(c => c.Item2), ry1 = set.Max(c => c.Item2);
            int holes = 0;
            var extent = new Bounds(t.TransformPoint(new Vector3(set.First().Item1 * Tile, 0, set.First().Item2 * Tile)), Vector3.zero);
            foreach (var (x, y) in set)
            {
                extent.Encapsulate(t.TransformPoint(new Vector3((x - .5f) * Tile, 0, (y - .5f) * Tile)));
                extent.Encapsulate(t.TransformPoint(new Vector3((x + .5f) * Tile, 0, (y + .5f) * Tile)));
            }
            Mod.Log($"baseddiag gridedges grid {gi} '{grid.name}': {set.Count} tiles, origin {F(t.position)}, yaw {t.eulerAngles.y:0}, " +
                    $"tiles x {extent.min.x:0.000}..{extent.max.x:0.000} z {extent.min.z:0.000}..{extent.max.z:0.000} y {extent.center.y:0.000}");
            int edges = 0, failed = 0, walls = 0, shared = 0, open = 0;
            // Wall distance per side of the grid (grid x+ / x- / y+ / y-), positive when the wall stands outside the edge.
            var sides = new Dictionary<(int, int), List<float>>();
            foreach (var (x, y) in set)
                foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    if (set.Contains((x + dx, y + dy))) continue;
                    if (_filter != null && x + dx >= rx0 && x + dx <= rx1 && y + dy >= ry0 && y + dy <= ry1) { holes++; continue; }
                    edges++;
                    var mid = t.TransformPoint(new Vector3((x + dx * .5f) * Tile, 0, (y + dy * .5f) * Tile));
                    var outward = t.TransformDirection(new Vector3(dx, 0, dy)).normalized;
                    string where = $"tile {x},{y} edge at {F(mid)} out {F(outward)}";
                    if (CoveredByOtherGrid(property, gi, mid + outward * (Tile / 2f))) { shared++; continue; }
                    var from = mid - outward * inside + Vector3.up * wallHeight;
                    // A ray that starts inside a collider does not see it, so a wall reaching deeper than the probe's
                    // start would pass as an open edge.
                    if (Physics.CheckSphere(from, .005f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        failed++;
                        var inner = Physics.OverlapSphere(from, .005f, ~0, QueryTriggerInteraction.Ignore);
                        Mod.Log($"baseddiag gridedges grid {gi} {where}: wall '{(inner.Length > 0 ? Path(inner[0].transform, 6) : "?")}' reaches more than {inside * 100f:0} cm into the tile");
                        continue;
                    }
                    if (Physics.Raycast(from, outward, out var hit, reach, ~0, QueryTriggerInteraction.Ignore))
                    {
                        walls++;
                        float off = hit.distance - inside;
                        if (!sides.TryGetValue((dx, dy), out var side)) sides[(dx, dy)] = side = new List<float>();
                        side.Add(off);
                        if (off > _gap || off < -_inside)
                        {
                            failed++;
                            Mod.Log($"baseddiag gridedges grid {gi} {where}: wall '{Path(hit.collider.transform, 6)}' off {off * 100f:0.0} cm");
                        }
                        continue;
                    }
                    open++;
                    var probe = mid + outward * .05f + Vector3.up * .5f;
                    if (Physics.Raycast(probe, Vector3.down, out var floor, .7f, ~0, QueryTriggerInteraction.Ignore) && Mathf.Abs(floor.point.y - mid.y) < .08f)
                    {
                        failed++;
                        Mod.Log($"baseddiag gridedges grid {gi} {where}: floor '{Path(floor.collider.transform, 6)}' goes on past the line");
                    }
                }
            foreach (var ((sx, sy), offs) in sides)
            {
                var dir = t.TransformDirection(new Vector3(sx, 0, sy)).normalized;
                // Worded apart from the per-edge lines ("grid N ... off X cm"), which test runners read as edges off the line.
                Mod.Log($"baseddiag gridedges side summary of grid {gi}, out {F(dir)}: {offs.Count} edges at a wall, distance {offs.Min() * 100f:0.0}..{offs.Max() * 100f:0.0} cm, mean {offs.Average() * 100f:0.0} cm");
            }
            if (failed > 0) failedGrids++;
            Mod.Log($"baseddiag gridedges grid {gi} '{grid.name}' {(failed == 0 ? "PASS" : "FAIL")}: {edges} outer edges, {walls} at a wall, {shared} shared, {open} open, {failed} off the line" +
                    (_filter != null ? $", {holes} edges at holes, wall within {_gap * 100f:0} cm out and {_inside * 100f:0} cm in" : ""));
        }
        Mod.Log($"baseddiag gridedges {code} done: {property.Grids.Count} grids, {failedGrids} failed");
    }

    private static string? _filter;
    private static float _gap = .01f, _inside = .02f;

    private static bool CoveredByOtherGrid(Il2CppScheduleOne.Property.Property p, int own, Vector3 point)
    {
        for (int i = 0; i < p.Grids.Count; i++)
        {
            if (i == own) continue;
            var local = p.Grids[i].transform.InverseTransformPoint(point);
            if (Mathf.Abs(local.y) > .1f) continue;
            int x = Mathf.RoundToInt(local.x / Tile), y = Mathf.RoundToInt(local.z / Tile);
            if (p.Grids[i].GetTile(new Il2CppScheduleOne.Tiles.Coordinate(x, y)) != null) return true;
        }
        return false;
    }

    private readonly struct Face
    {
        public readonly int Owner;
        public readonly Vector3 Normal;
        public readonly float Distance;
        public readonly Vector3[] Points;
        public Face(int owner, Vector3 normal, float distance, Vector3[] points) { Owner = owner; Normal = normal; Distance = distance; Points = points; }
    }

    // Faces that flicker: two renderers whose faces look the same way, lie in one plane within 2 mm and overlap by more
    // than 4 cm². At least one of the two must have the filter in its path. Readable meshes give their triangles, others
    // the six faces of their mesh bounds. A LOD group counts with its first level only, and two levels of one group or
    // two faces of one renderer are never a pair. Prints one line per pair and a summary. Pairs of two readable meshes and pairs
    // of 100 cm² or more are always listed; the smaller pairs with a box side stop at 60 and the summary counts the rest.
    // With a room only faces that look into it count: the spot 1 cm in front of the shared area has to lie inside. That leaves
    // out the ends of floors and walls that a cellar buries in the ground.
    internal static void ZFight(string filter, Vector3 centre, float radius, Bounds? room = null)
    {
        const float planeTolerance = .002f, minArea = .0004f;
        var renderers = new List<Renderer>();
        var group = new List<int>();
        var lodGroups = new Dictionary<int, int>();
        var skipped = new HashSet<int>();
        foreach (var lod in UnityEngine.Object.FindObjectsOfType<LODGroup>())
        {
            var levels = lod.GetLODs();
            for (int l = 0; l < levels.Length; l++)
                foreach (var r in levels[l].renderers)
                {
                    if (r == null) continue;
                    lodGroups[r.GetInstanceID()] = lod.GetInstanceID();
                    if (l > 0) skipped.Add(r.GetInstanceID());
                }
        }
        int builtItems = 0;
        foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || skipped.Contains(r.GetInstanceID())) continue;
            var b = r.bounds;
            if (b.SqrDistance(centre) > radius * radius) continue;
            // Items the player built (storage, stations) belong to the save, stand wherever the player put them, and their
            // outline meshes copy the item's faces; a pair with one of them says nothing about the build.
            if (r.GetComponentInParent<Il2CppScheduleOne.EntityFramework.BuildableItem>() != null) { builtItems++; continue; }
            renderers.Add(r);
            group.Add(lodGroups.TryGetValue(r.GetInstanceID(), out var g) ? g : r.GetInstanceID());
        }
        var paths = renderers.Select(r => Path(r.transform, 8)).ToList();
        var faces = new List<Face>();
        var isBox = new bool[renderers.Count];
        // The panels of a build are boxes; a face just in front of which another panel begins is not seen.
        var solids = new List<(int Owner, Matrix4x4 ToLocal, Bounds Box)>();
        int readable = 0, boxes = 0, covered = 0;
        for (int i = 0; i < renderers.Count; i++)
        {
            var filterComponent = renderers[i].GetComponent<MeshFilter>();
            var mesh = filterComponent != null ? filterComponent.sharedMesh : null;
            if (mesh == null) continue;
            if (renderers[i].name.StartsWith("MapExpansions.Panel.", StringComparison.Ordinal))
                solids.Add((i, renderers[i].transform.worldToLocalMatrix, mesh.bounds));
            // Points are taken relative to the check's centre: a plane's distance from the world origin, 200 m away, carries
            // the float error of a small face's normal times that lever and would merge faces several millimetres apart.
            var m = Matrix4x4.Translate(-centre) * renderers[i].transform.localToWorldMatrix;
            if (mesh.isReadable)
            {
                readable++;
                var v = mesh.vertices;
                var tris = mesh.triangles;
                for (int k = 0; k + 2 < tris.Length; k += 3)
                    AddFace(faces, i, m.MultiplyPoint3x4(v[tris[k]]), m.MultiplyPoint3x4(v[tris[k + 1]]), m.MultiplyPoint3x4(v[tris[k + 2]]));
            }
            else
            {
                boxes++;
                isBox[i] = true;
                var lb = mesh.bounds;
                Vector3 P(float x, float y, float z) => m.MultiplyPoint3x4(new Vector3(x, y, z));
                Vector3 a = lb.min, c = lb.max;
                // Each face wound so its normal points out of the box.
                AddQuad(faces, i, P(a.x, a.y, a.z), P(a.x, a.y, c.z), P(a.x, c.y, c.z), P(a.x, c.y, a.z));
                AddQuad(faces, i, P(c.x, a.y, a.z), P(c.x, c.y, a.z), P(c.x, c.y, c.z), P(c.x, a.y, c.z));
                AddQuad(faces, i, P(a.x, a.y, a.z), P(c.x, a.y, a.z), P(c.x, a.y, c.z), P(a.x, a.y, c.z));
                AddQuad(faces, i, P(a.x, c.y, a.z), P(a.x, c.y, c.z), P(c.x, c.y, c.z), P(c.x, c.y, a.z));
                AddQuad(faces, i, P(a.x, a.y, a.z), P(a.x, c.y, a.z), P(c.x, c.y, a.z), P(c.x, a.y, a.z));
                AddQuad(faces, i, P(a.x, a.y, c.z), P(c.x, a.y, c.z), P(c.x, c.y, c.z), P(a.x, c.y, c.z));
            }
        }
        // Buckets by direction and plane distance; a neighbour bucket catches a plane that straddles a boundary.
        var buckets = new Dictionary<(int, int, int, int), List<int>>();
        (int, int, int, int) Key(Face f, int dd) => (Mathf.RoundToInt(f.Normal.x * 20f), Mathf.RoundToInt(f.Normal.y * 20f), Mathf.RoundToInt(f.Normal.z * 20f),
            Mathf.FloorToInt(f.Distance / .01f) + dd);
        for (int i = 0; i < faces.Count; i++)
        {
            var key = Key(faces[i], 0);
            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<int>();
            list.Add(i);
        }
        // Per pair: summed area, the first shared area's centre, its normal, and the box over all shared areas' centres.
        var pairs = new Dictionary<(int, int), (float Area, Vector3 At, Vector3 Normal, Vector3 Min, Vector3 Max)>();
        int outside = 0, tiled = 0;
        // These materials tile in world space: two faces of one of them in one plane draw the same picture.
        var ground = renderers.Select(r => r.sharedMaterial != null ? r.sharedMaterial.name.Replace(" (Instance)", "") : "").ToList();
        bool SameTiling(int a, int b) => ground[a] == ground[b] && (ground[a].Contains("dirt_material") || ground[a].Contains("concrete_grey2") || ground[a].Contains("brick warehouse"));
        foreach (var list in buckets)
            foreach (int dd in new[] { 0, 1 })
            {
                if (!buckets.TryGetValue((list.Key.Item1, list.Key.Item2, list.Key.Item3, list.Key.Item4 + dd), out var other)) continue;
                foreach (int ia in list.Value)
                    foreach (int ib in other)
                    {
                        if (dd == 0 && ib <= ia) continue;
                        var fa = faces[ia];
                        var fb = faces[ib];
                        if (fa.Owner == fb.Owner || group[fa.Owner] == group[fb.Owner]) continue;
                        // The console lowercases every argument, so the filter ignores case.
                        if (paths[fa.Owner].IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 && paths[fb.Owner].IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (Vector3.Dot(fa.Normal, fb.Normal) < .999f || Mathf.Abs(fa.Distance - fb.Distance) > planeTolerance) continue;
                        float area = Overlap(fa, fb, out var at);
                        if (area < minArea) continue;
                        // Plane distances are taken at the check's centre, metres away. Two faces leaning by a fraction of a
                        // degree to each other can match there while they lie centimetres apart where they overlap, so the
                        // gap is measured again at the shared area's centre.
                        if (Mathf.Abs(Vector3.Dot(fb.Normal, at) - fb.Distance) > planeTolerance) continue;
                        if (room is Bounds inside && !inside.Contains(at + centre + fa.Normal * .01f)) { outside++; continue; }
                        if (SameTiling(fa.Owner, fb.Owner)) { tiled++; continue; }
                        var front = at + centre + fa.Normal * .003f;
                        if (solids.Any(s => s.Owner != fa.Owner && s.Owner != fb.Owner && s.Box.Contains(s.ToLocal.MultiplyPoint3x4(front)))) { covered++; continue; }
                        var key = fa.Owner < fb.Owner ? (fa.Owner, fb.Owner) : (fb.Owner, fa.Owner);
                        pairs.TryGetValue(key, out var sum);
                        bool first = sum.Area <= 0;
                        pairs[key] = (sum.Area + area, first ? at : sum.At, first ? fa.Normal : sum.Normal,
                            first ? at : Vector3.Min(sum.Min, at), first ? at : Vector3.Max(sum.Max, at));
                    }
            }
        // [box] marks a side whose mesh could not be read and stands in as its bounds; such a pair may be no real overlap.
        string Kind(int owner) => isBox[owner] ? "[box]" : "[mesh]";
        int capped = 0, unlisted = 0;
        float unlistedLargest = 0f;
        foreach (var pair in pairs.OrderByDescending(p => p.Value.Area))
        {
            // A pair of two readable meshes and every pair of 100 cm² or more is always listed; only the smaller pairs
            // with a box side stop at the cap.
            bool always = (!isBox[pair.Key.Item1] && !isBox[pair.Key.Item2]) || pair.Value.Area >= AlwaysListedArea;
            if (!always && capped++ >= 60)
            {
                unlisted++;
                unlistedLargest = Mathf.Max(unlistedLargest, pair.Value.Area);
                continue;
            }
            Mod.Log($"baseddiag zfight: FAIL {paths[pair.Key.Item1]} {Kind(pair.Key.Item1)} | {paths[pair.Key.Item2]} {Kind(pair.Key.Item2)}: {pair.Value.Area * 1e4f:0} cm² in one plane, facing {F(pair.Value.Normal)}, at {F(pair.Value.At + centre)}, spread {F(pair.Value.Min + centre)}..{F(pair.Value.Max + centre)}");
        }
        Mod.Log($"baseddiag zfight done: {pairs.Count} pairs over {renderers.Count} renderers ({readable} meshes, {boxes} boxes), {faces.Count} faces, filter '{filter}', within {radius:0} m of {F(centre)}, {builtItems} renderers of built items skipped, unlisted {unlisted} (largest {unlistedLargest * 1e4f:0} cm²), {covered} shared areas behind another panel, {tiled} of one world-tiled material" + (room.HasValue ? $", {outside} shared areas outside the room" : ""));
    }

    // Pairs of at least 100 cm² (in m²) are listed whatever the cap.
    private const float AlwaysListedArea = .01f;

    // Materials of the renderers whose bounds touch the rectangle (world x/z) and whose full path matches the regex: one
    // line per renderer and material slot. "tex null" is a slot without a main texture; "twin" names the texture of
    // another loaded material of the same name, the sign of a material that lost its texture on the way (a copy made
    // before the texture loaded). Materials without a main texture property are printed with "tex null" as well, and
    // their shader says why.
    // Paints every renderer whose bounds touch the box in its own flat unlit colour, so a screenshot shows which object fills
    // which pixels; a pixel that stays black shows no object at all. One log line per renderer with its colour.
    internal static void FalseColour(float x0, float y0, float z0, float x1, float y1, float z1)
    {
        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) throw new InvalidOperationException("the URP Unlit shader is not loaded");
        var box = new Bounds();
        box.SetMinMax(new Vector3(Mathf.Min(x0, x1), Mathf.Min(y0, y1), Mathf.Min(z0, z1)), new Vector3(Mathf.Max(x0, x1), Mathf.Max(y0, y1), Mathf.Max(z0, z1)));
        int n = 0;
        foreach (var renderer in UnityEngine.Object.FindObjectsOfType<Renderer>())
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy || !renderer.bounds.Intersects(box)) continue;
            var colour = Color.HSVToRGB(n * .618034f % 1f, n % 3 == 2 ? .55f : 1f, n % 2 == 0 ? 1f : .7f);
            var m = new Material(unlit) { name = "Based_FalseColour" + n };
            m.SetColor("_BaseColor", colour);
            var slots = renderer.sharedMaterials;
            var paint = new Material[slots.Length];
            for (int i = 0; i < paint.Length; i++) paint[i] = m;
            renderer.sharedMaterials = paint;
            Mod.Log($"baseddiag falsecolour: {n} rgb({(int)(colour.r * 255)},{(int)(colour.g * 255)},{(int)(colour.b * 255)}) {Path(renderer.transform, 32)} mode {renderer.shadowCastingMode}");
            n++;
        }
        Mod.Log($"baseddiag falsecolour done {n} renderers");
    }

    // How every renderer touching the box takes its ambient light: probe usage, anchor, material, and the world probes'
    // light at the point it samples (up, down, sideways), so a face that reads black can be told apart from one in shadow.
    internal static void LightInfo(float x0, float y0, float z0, float x1, float y1, float z1)
    {
        var box = new Bounds();
        box.SetMinMax(new Vector3(Mathf.Min(x0, x1), Mathf.Min(y0, y1), Mathf.Min(z0, z1)), new Vector3(Mathf.Max(x0, x1), Mathf.Max(y0, y1), Mathf.Max(z0, z1)));
        var dirs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(new[] { Vector3.up, Vector3.down, Vector3.right, Vector3.forward });
        var res = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color>(4);
        int n = 0;
        foreach (var renderer in UnityEngine.Object.FindObjectsOfType<Renderer>())
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy || !renderer.bounds.Intersects(box)) continue;
            var at = renderer.probeAnchor != null ? renderer.probeAnchor.position : renderer.bounds.center;
            string probe;
            try
            {
                LightProbes.GetInterpolatedProbe(at, renderer, out var sh);
                sh.Evaluate(dirs, res);
                static string L(Color c) => ((c.r + c.g + c.b) / 3f).ToString("0.000");
                probe = $"up {L(res[0])} down {L(res[1])} x {L(res[2])} z {L(res[3])}";
            }
            catch (Exception error) { probe = "probe unreadable: " + error.Message; }
            var material = renderer.sharedMaterial;
            Mod.Log($"baseddiag lightinfo: {Path(renderer.transform, 32)} usage {renderer.lightProbeUsage} anchor {(renderer.probeAnchor != null ? renderer.probeAnchor.name : "-")} at {at.ToString("F2")} world probes {probe} mat '{(material != null ? material.name : "null")}' shadows {renderer.shadowCastingMode} bounds {renderer.bounds.min.ToString("F2")}..{renderer.bounds.max.ToString("F2")}");
            n++;
        }
        Mod.Log($"baseddiag lightinfo done {n} renderers");
    }

    internal static void Materials(float x0, float z0, float x1, float z1, string pathRegex)
    {
        // The console lowercases every argument, so the path pattern ignores case.
        var pattern = new System.Text.RegularExpressions.Regex(pathRegex,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var area = new Rect(Mathf.Min(x0, x1), Mathf.Min(z0, z1), Mathf.Abs(x1 - x0), Mathf.Abs(z1 - z0));
        // Every loaded material by name, with the textures of those that have one; one pass for the whole call.
        var textured = new Dictionary<string, List<(int Id, string Texture)>>(StringComparer.Ordinal);
        int unreadable = 0;
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null) continue;
            var texture = MainTexture(material, out string? problem);
            if (problem != null) { unreadable++; continue; }
            if (texture == null) continue;
            if (!textured.TryGetValue(material.name, out var list)) textured[material.name] = list = new List<(int, string)>();
            list.Add((material.GetInstanceID(), texture.name));
        }
        int renderers = 0, nulls = 0, twins = 0, failed = 0;
        foreach (var renderer in UnityEngine.Object.FindObjectsOfType<Renderer>())
        {
            if (renderer == null || !renderer.gameObject.activeInHierarchy) continue;
            var b = renderer.bounds;
            if (b.max.x < area.xMin || b.min.x > area.xMax || b.max.z < area.yMin || b.min.z > area.yMax) continue;
            string path = Path(renderer.transform, 32);
            if (!pattern.IsMatch(path)) continue;
            renderers++;
            var slots = renderer.sharedMaterials;
            for (int i = 0; i < slots.Length; i++)
            {
                var m = slots[i];
                if (m == null)
                {
                    nulls++;
                    Mod.Log($"baseddiag mats: {path} | slot {i} | (no material) | shader - | tex null | scale n/a");
                    continue;
                }
                var texture = MainTexture(m, out string? problem);
                if (problem != null)
                {
                    failed++;
                    Mod.Warn($"baseddiag mats: {path} | slot {i} | {m.name}: main texture unreadable: {problem}");
                }
                string shader = m.shader != null ? m.shader.name : "-";
                string scale = TextureScale(m);
                string line = $"baseddiag mats: {path} | slot {i} | {m.name} | shader {shader} | tex {(texture != null ? texture.name : "null")}";
                if (texture == null)
                {
                    nulls++;
                    int self = m.GetInstanceID();
                    if (textured.TryGetValue(m.name, out var others))
                    {
                        foreach (var other in others)
                            if (other.Id != self) { line += " twin " + other.Texture; twins++; break; }
                    }
                }
                Mod.Log($"{line} | scale {scale} | probes {renderer.lightProbeUsage} | y {b.min.y:0.00}..{b.max.y:0.00} x {b.min.x:0.00}..{b.max.x:0.00} z {b.min.z:0.00}..{b.max.z:0.00}");
            }
        }
        if (failed > 0 || unreadable > 0) Mod.Warn($"baseddiag mats: {failed} slots and {unreadable} loaded materials had an unreadable main texture.");
        Mod.Log($"baseddiag mats done {renderers} renderers, {nulls} null, {twins} twin");
    }

    // Where a shader keeps its base texture: _MainTex, _BaseMap (URP Lit), _DiffuseTexture (the game's world-space UV
    // graphs, such as the motel's wallpaper, carpet and planks).
    private static readonly string[] MainTextureProperties = { "_MainTex", "_BaseMap", "_DiffuseTexture" };

    // The main texture, from the first of MainTextureProperties the shader has as a texture. A material with none gives
    // null without a problem; a read that throws gives null and the exception text. Engine materials on 'Hidden/' shaders
    // give null: the terrain's 'Lit (Basemap Gen)' answers HasProperty and HasTexture for "_MainTex" with true, and
    // GetTexture on it writes a Unity error per call instead of throwing. No built part draws with a hidden shader.
    private static Texture? MainTexture(Material material, out string? problem)
    {
        problem = null;
        try
        {
            var shader = material.shader;
            if (shader == null || shader.name.StartsWith("Hidden/", StringComparison.Ordinal)) return null;
            foreach (var property in MainTextureProperties)
                if (material.HasTexture(property)) return material.GetTexture(property);
            return null;
        }
        catch (Exception error)
        {
            problem = error.GetType().Name + ": " + error.Message;
            return null;
        }
    }

    private static string TextureScale(Material material)
    {
        try
        {
            string? property = null;
            foreach (var p in MainTextureProperties)
                if (material.HasTexture(p)) { property = p; break; }
            if (property == null) return "n/a";
            var s = material.GetTextureScale(property);
            return $"{s.x:0.###},{s.y:0.###}";
        }
        catch (Exception error)
        {
            Mod.Warn($"baseddiag mats: texture scale of '{material.name}' unreadable: {error.GetType().Name}: {error.Message}");
            return "n/a";
        }
    }

    private static void AddQuad(List<Face> faces, int owner, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        AddFace(faces, owner, a, b, c);
        AddFace(faces, owner, a, c, d);
    }

    private static void AddFace(List<Face> faces, int owner, Vector3 a, Vector3 b, Vector3 c)
    {
        var n = Vector3.Cross(b - a, c - a);
        float doubled = n.magnitude;
        if (doubled < 1e-6f) return;
        n /= doubled;
        faces.Add(new Face(owner, n, Vector3.Dot(n, a), new[] { a, b, c }));
    }

    // Area shared by two triangles in one plane: the first clipped by the second in plane coordinates.
    private static float Overlap(Face a, Face b, out Vector3 at)
    {
        var n = a.Normal;
        var u = Vector3.Cross(n, Mathf.Abs(n.y) < .9f ? Vector3.up : Vector3.right).normalized;
        var v = Vector3.Cross(n, u);
        List<Vector2> To2(Vector3[] p) => p.Select(q => new Vector2(Vector3.Dot(q, u), Vector3.Dot(q, v))).ToList();
        var subject = To2(a.Points);
        var clip = To2(b.Points);
        if (Signed(clip) < 0) clip.Reverse();
        for (int i = 0; i < clip.Count && subject.Count > 0; i++)
        {
            Vector2 e0 = clip[i], e1 = clip[(i + 1) % clip.Count];
            var input = subject;
            subject = new List<Vector2>();
            for (int k = 0; k < input.Count; k++)
            {
                Vector2 p = input[k], q = input[(k + 1) % input.Count];
                bool pin = Cross(e1 - e0, p - e0) >= 0, qin = Cross(e1 - e0, q - e0) >= 0;
                if (pin) subject.Add(p);
                if (pin != qin)
                {
                    float t = Cross(e1 - e0, p - e0) / (Cross(e1 - e0, p - e0) - Cross(e1 - e0, q - e0));
                    subject.Add(p + (q - p) * t);
                }
            }
        }
        at = a.Points[0];
        if (subject.Count < 3) return 0f;
        var c = subject.Aggregate(Vector2.zero, (s, p) => s + p) / subject.Count;
        at = u * c.x + v * c.y + n * a.Distance;
        return Mathf.Abs(Signed(subject));
    }

    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    private static float Signed(List<Vector2> p)
    {
        float s = 0;
        for (int i = 0; i < p.Count; i++) s += Cross(p[i], p[(i + 1) % p.Count]);
        return s * .5f;
    }

    // Drawn geometry inside a box: every enabled, active MeshRenderer whose path holds the filter and whose bounds reach
    // into the box. A readable mesh is clipped triangle by triangle against the box and counts with more than 1 cm² inside;
    // bounds alone cannot show a hole a cut made, since a cut's patch keeps the bounds of what is left around the hole. A
    // mesh that cannot be read (static batch, GPU copy) counts with its bounds and is marked [box].
    // Prints one FAIL line per renderer with geometry inside and a PASS or FAIL summary.
    internal static void TrianglesIn(Vector3 min, Vector3 max, string filter)
    {
        const float minArea = .0001f;
        var box = new Bounds((min + max) * .5f, max - min);
        int scanned = 0, failed = 0;
        foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || !r.bounds.Intersects(box)) continue;
            string path = Path(r.transform, 8);
            // The console lowercases every argument, so the filter ignores case.
            if (filter.Length > 0 && path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            scanned++;
            var mf = r.GetComponent<MeshFilter>();
            var mesh = mf != null ? mf.sharedMesh : null;
            if (mesh == null)
            {
                Mod.Warn($"baseddiag tris: '{path}' draws without a mesh; not checked.");
                continue;
            }
            if (!mesh.isReadable || r.isPartOfStaticBatch)
            {
                failed++;
                Mod.Log($"baseddiag tris: FAIL {path} [box]: mesh not readable, bounds {F(r.bounds.min)}..{F(r.bounds.max)} reach into the box");
                continue;
            }
            var m = r.transform.localToWorldMatrix;
            var v = mesh.vertices;
            var tris = mesh.triangles;
            float area = 0f;
            int count = 0;
            for (int k = 0; k + 2 < tris.Length; k += 3)
            {
                float a = AreaInBox(m.MultiplyPoint3x4(v[tris[k]]), m.MultiplyPoint3x4(v[tris[k + 1]]), m.MultiplyPoint3x4(v[tris[k + 2]]), box);
                if (a <= minArea) continue;
                area += a;
                count++;
            }
            if (count == 0) continue;
            failed++;
            Mod.Log($"baseddiag tris: FAIL {path} [mesh]: {count} triangles, {area * 1e4f:0} cm² inside");
        }
        Mod.Log($"baseddiag tris: {(failed == 0 ? "PASS" : "FAIL")} {failed} of {scanned} renderers draw inside {F(min)}..{F(max)}" +
                (filter.Length > 0 ? $" (path holds '{filter}')" : ""));
    }

    // The area of the part of triangle abc inside the box, clipped one box face at a time.
    private static float AreaInBox(Vector3 a, Vector3 b, Vector3 c, Bounds box)
    {
        var poly = new List<Vector3> { a, b, c };
        for (int axis = 0; axis < 3; axis++)
        {
            poly = ClipAt(poly, axis, Axis(box.min, axis), 1f);
            poly = ClipAt(poly, axis, Axis(box.max, axis), -1f);
        }
        if (poly.Count < 3) return 0f;
        var sum = Vector3.zero;
        for (int i = 1; i + 1 < poly.Count; i++) sum += Vector3.Cross(poly[i] - poly[0], poly[i + 1] - poly[0]);
        return sum.magnitude * .5f;
    }

    // Keeps the part of a convex polygon on the side of the plane axis = limit that side points to.
    private static List<Vector3> ClipAt(List<Vector3> poly, int axis, float limit, float side)
    {
        var kept = new List<Vector3>();
        for (int i = 0; i < poly.Count; i++)
        {
            Vector3 p = poly[i], q = poly[(i + 1) % poly.Count];
            float dp = (Axis(p, axis) - limit) * side, dq = (Axis(q, axis) - limit) * side;
            if (dp >= 0f) kept.Add(p);
            if ((dp >= 0f) != (dq >= 0f)) kept.Add(p + (q - p) * (dp / (dp - dq)));
        }
        return kept;
    }

    private static float Axis(Vector3 v, int axis) => axis == 0 ? v.x : axis == 1 ? v.y : v.z;

    private static string F(Vector3 v) => $"({v.x:0.000},{v.y:0.000},{v.z:0.000})";

    private static string Path(Transform transform, int depth)
    {
        string path = transform.name;
        var parent = transform.parent;
        for (int i = 1; i < depth && parent != null; i++, parent = parent.parent) path = parent.name + "/" + path;
        return path;
    }
}
#endif
