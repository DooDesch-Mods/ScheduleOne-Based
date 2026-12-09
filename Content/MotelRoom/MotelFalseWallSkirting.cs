using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Based.Content.MotelRoom;

// The false wall's skirting meets the annex's side walls in its corners. Built from the trim material by name at a guessed
// height, it came out a little lower than the side walls' board and nearly black beside it: the side walls are the copied
// unit's own mesh and take their light from the world's probes at the unit, the thin face sampled them inside the wall.
// Once the annex stands, the false wall's skirting takes the side wall's board: its material, its height and the renderer
// it takes its light from, so both boards in each corner read as one.
internal static class MotelFalseWallSkirting
{
    private static readonly string[] Boards = { "MapExpansions.Panel.false-wall-skirting", "MapExpansions.Panel.false-wall-east-skirting" };
    // Faces that sit on the false wall and should be lit like the side walls next to them.
    private static readonly string[] Lit = { "MapExpansions.Panel.false-wall", "MapExpansions.Panel.false-wall-east" };
    // The breakthrough between the annex and the room, with its casing on both faces, and its faces seen from the stair.
    private static readonly Bounds Breakthrough = new(new Vector3(-69.14f, 1.6f, 81.18f), new Vector3(2.2f, 2.4f, 1.4f));
    private static readonly HashSet<string> StairFacing = new()
    {
        "MapExpansions.Panel.gap-threshold", "MapExpansions.Panel.gap-jamb-west-south", "MapExpansions.Panel.gap-jamb-west-north",
        "MapExpansions.Panel.gap-jamb-west-casing-head"
    };
    private static readonly Dictionary<string, Material> Mattes = new();

    private static Material Matte(Material source)
    {
        if (Mattes.TryGetValue(source.name, out var done) && done != null) return done;
        var m = new Material(source) { name = source.name + "_matte" };
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", Mathf.Min(m.GetFloat("_Smoothness"), .12f));
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", Mathf.Min(m.GetFloat("_Glossiness"), .12f));
        if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 0f);
        m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        m.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Mattes[source.name] = m;
        return m;
    }
    // The boards come and go with the annex's world state, so the scene-wide lookups run only after that state changed.
    private static readonly Based.Runtime.WorldStateGate Gate =
        new("Motel false wall skirting", 3, 3f, MotelDefinition.ExpansionId, MotelDefinition.BackRoomExpansionId);
    private static readonly List<Renderer> Done = new();
    private static Material? _board;
    private static float _top;
    private static Renderer? _anchor;
    private static bool _reported;

    internal static void Reset()
    {
        Done.Clear();
        _board = null;
        _anchor = null;
        _reported = false;
        Gate.Reset();
    }

    private static bool Matched()
    {
        if (Done.Count != Boards.Length) return false;
        foreach (var r in Done)
            if (r == null || r.sharedMaterial != _board) return false;
        return true;
    }

    internal static void Tick()
    {
        if (Matched()) return;
        // Only a full match that came apart asks for a fresh lookup; a partial one waits for the next state change.
        if (Done.Count == Boards.Length)
        {
            Mod.Log("Motel annex: a matched skirting board was replaced; matching again.");
            Done.Clear();
            Gate.Retry();
        }
        if (!Gate.Due()) return;
        var boards = Boards.Select(n => GameObject.Find(n)?.GetComponent<MeshRenderer>()).Where(r => r != null).Cast<Renderer>().ToList();
        // Before the cellar stage the false wall does not stand; that is no fault.
        if (boards.Count == 0) return;
        // A state change rebuilds the copied side wall, which destroys the anchor renderer even while its material lives on.
        if ((_board == null || _anchor == null) && !FindSideBoard()) return;
        Done.Clear();
        foreach (var r in boards)
        {
            r.sharedMaterial = _board;
            Raise(r, _top);
            Anchor(r);
            Done.Add(r);
        }
        int lit = 0;
        foreach (var name in Lit)
        {
            var r = GameObject.Find(name)?.GetComponent<MeshRenderer>();
            if (r == null) continue;
            Anchor(r);
            lit++;
        }
        // Seen from the dark stair at a grazing angle, the varnished trim of the sill and of the jamb round the stair's
        // opening mirrored the sky: a blue-grey band under the doorway and blue-black lines up its sides. Those faces get a
        // matte copy of their wood.
        int matte = 0;
        foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
        {
            if (r == null || !StairFacing.Contains(r.name) || !Breakthrough.Contains(r.bounds.center)) continue;
            var m = r.sharedMaterial;
            if (m == null || m.name.EndsWith("_matte", StringComparison.Ordinal)) continue;
            r.sharedMaterial = Matte(m);
            matte++;
        }
        if (matte > 0) Mod.Log("Motel annex: " + matte + " trim face(s) round the stair's opening made matte.");
        Mod.Log("Motel annex: false wall's skirting matched to the side wall's board ('" + _board!.name + "', top at " + _top.ToString("0.000")
            + ", " + boards.Count + " board(s), light from '" + _anchor!.name + "' for " + (boards.Count + lit) + " face(s)).");
    }

    private static void Anchor(Renderer r)
    {
        if (_anchor == null) return;
        r.lightProbeUsage = _anchor.lightProbeUsage;
        r.probeAnchor = _anchor.probeAnchor != null ? _anchor.probeAnchor : _anchor.transform;
    }

    // The side wall's board: a submesh of a renderer near the foot of the annex's west wall, south of the false wall, that is
    // a low strip standing on the floor.
    private static bool FindSideBoard()
    {
        const float floor = MotelAnnex.Floor;
        var near = new Bounds(new Vector3(MotelAnnex.West + .05f, floor + .12f, 79.4f), new Vector3(.3f, .3f, 2.4f));
        var seen = new List<string>();
        (Renderer R, Material M, Bounds B)? best = null;
        foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
        {
            if (r == null || !r.bounds.Intersects(near) || Boards.Contains(r.name)) continue;
            var mesh = r.GetComponent<MeshFilter>()?.sharedMesh;
            var materials = r.sharedMaterials;
            if (mesh == null) continue;
            for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
            {
                if (materials[i] == null) continue;
                var b = World(r.transform, mesh.GetSubMesh(i).bounds);
                if (!b.Intersects(near)) continue;
                seen.Add(r.name + "[" + i + "] '" + materials[i].name + "' y " + b.min.y.ToString("0.000") + ".." + b.max.y.ToString("0.000"));
                bool strip = b.size.y > .06f && b.size.y < .3f && Mathf.Abs(b.min.y - floor) < .06f;
                if (!strip) continue;
                // The copied unit's own mesh before a face built here.
                bool panel = r.name.StartsWith("MapExpansions.Panel.", StringComparison.Ordinal);
                if (best == null || (!panel && best.Value.R.name.StartsWith("MapExpansions.Panel.", StringComparison.Ordinal))) best = (r, materials[i], b);
            }
        }
        if (!_reported)
        {
            Mod.Log("Motel annex: near the west wall's foot: " + (seen.Count == 0 ? "nothing" : string.Join("; ", seen.Take(10))) + ".");
            _reported = true;
        }
        if (best == null)
        {
            Mod.Warn("Motel annex: no skirting board found at the west wall's foot; the false wall keeps its own skirting.");
            return false;
        }
        _board = best.Value.M;
        _top = best.Value.B.max.y;
        _anchor = best.Value.R;
        return true;
    }

    private static Bounds World(Transform t, Bounds local)
    {
        var b = new Bounds(t.TransformPoint(local.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
            b.Encapsulate(t.TransformPoint(local.center + Vector3.Scale(local.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
        return b;
    }

    // Scales the board along its upward axis until its top meets the side wall's, its foot staying on the floor.
    private static void Raise(Renderer r, float top)
    {
        var before = r.bounds;
        float height = before.size.y, want = top - before.min.y;
        if (height < .02f || want < .02f || Mathf.Abs(want - height) < .002f) return;
        var t = r.transform;
        int axis = 0;
        float best = 0f;
        for (int i = 0; i < 3; i++)
        {
            var local = Vector3.zero;
            local[i] = 1f;
            float up = Mathf.Abs(Vector3.Dot(t.TransformDirection(local).normalized, Vector3.up));
            if (up <= best) continue;
            best = up;
            axis = i;
        }
        var scale = t.localScale;
        scale[axis] *= want / height;
        t.localScale = scale;
        t.position += Vector3.up * (before.min.y - r.bounds.min.y);
    }
}
