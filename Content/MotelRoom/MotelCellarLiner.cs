using Based.Core;
using Based.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The finished cellar as Mr. Vance dug it: earth walls and trodden floors (Secret D bundle, group "cellar") laid 1.5 cm in
// front of the concrete shell's faces in both rooms. The footing, the arch, the stair and the slab overhead stay concrete:
// he dug around the motel's foundations. The panels have no colliders; walking and the walking map stay on the shell.
//
// Each panel is placed from its own mesh, so the FBX's axis conversion does not matter: its thin axis is its depth, a
// corner vertex gives the back plane, and the panel is turned so that its width runs along the face, its height (or depth,
// for a floor) runs up the face, and its relief points into the room.
internal static class MotelCellarLiner
{
    private const string Group = "cellar";
    private const float Gap = .015f;
    private const float Floor = MotelCellar.CellarFloor, Ceiling = .42f;
    private const float West = MotelAnnex.West + .01f, East = -68.2f;
    private const float AnnexSouth = 75.95f, AnnexNorth = MotelCellar.FalseFace, RoomSouth = 81.66f, RoomNorth = 86.4f;
    // The lower flight lies against the annex room's west wall north of this.
    private const float StairSouth = 79.9f;

    private sealed record Panel(string Name, Vector3 Origin, Vector3 Width, Vector3 Up, Vector3 Inward);

    private static readonly Panel[] Panels =
    {
        // Room under the motel room.
        new("wall_a", new Vector3(West, Floor, RoomNorth), Vector3.right, Vector3.up, Vector3.back),
        new("wall_c", new Vector3(West, Floor, RoomSouth), Vector3.forward, Vector3.up, Vector3.right),
        new("wall_d", new Vector3(East, Floor, RoomNorth), Vector3.back, Vector3.up, Vector3.left),
        new("floor_a", new Vector3(West, Floor, RoomSouth), Vector3.right, Vector3.forward, Vector3.up),
        // The partition's face west of the arch; the arch itself stays concrete.
        new("wall_g", new Vector3(West, Floor, RoomSouth), Vector3.right, Vector3.up, Vector3.forward),
        // Room under the annex.
        new("wall_b", new Vector3(East, Floor, AnnexSouth), Vector3.left, Vector3.up, Vector3.forward),
        new("wall_e", new Vector3(East, Floor, AnnexNorth), Vector3.back, Vector3.up, Vector3.left),
        new("wall_f", new Vector3(West, Floor, AnnexSouth), Vector3.forward, Vector3.up, Vector3.right),
        new("floor_b", new Vector3(West, Floor, AnnexSouth), Vector3.right, Vector3.forward, Vector3.up),
    };

    private const string Shell = "room_a";
    private static readonly Vector3 RoomOrigin = new(West, Floor, RoomSouth), RoomFar = new(East, Ceiling, RoomNorth);
    // Panels the shell stands in for.
    private static readonly HashSet<string> ShellReplaces = new() { "wall_a", "wall_c", "wall_d", "wall_g", "floor_a" };

    private static GameObject? _root;
    private static bool? _shown;
    private static bool _tried;
    private static float _next;
    private static int _placed, _expected;
    private static string _tally = "n/a";

    /// <summary>True once the dug walls stand; the corner then hangs its photos in front of them.</summary>
    internal static bool Built => _root != null;

    /// <summary>True when the scratched tally patch lies on the north wall.</summary>
    internal static bool HasTally => _tally == "ok";

    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        bool show = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId).Stage == UpgradeStage.Complete;
        if (_shown != show)
        {
            _shown = show;
            Mod.Log("Motel cellar liner " + (show ? "shown" : "hidden") + ".");
        }
        if (show) Ensure();
        if (_root != null && _root.activeSelf != show) _root.SetActive(show);
    }

    /// <summary>Builds the panels once per scene; the corner calls it before it hangs anything on a wall.</summary>
    internal static void Ensure()
    {
        if (_root != null || _tried) return;
        _tried = true;
        if (!SecretDAssets.Available)
        {
            Mod.Log("Motel cellar liner: no Secret D models; the cellar keeps its concrete faces.");
            return;
        }
        var root = new GameObject("Based_MotelCellarLiner");
        Transform? tallyBase = null;
        string tallyMain = "wall_a";
        try
        {
            tallyBase = PlaceShell(root.transform);
            if (tallyBase != null) tallyMain = Shell;
        }
        catch (Exception error)
        {
            Mod.Error("Motel cellar liner: the room shell failed; the room gets panels: " + error);
        }
        bool shell = tallyBase != null;
        _expected = shell ? 1 : 0;
        foreach (var panel in Panels)
        {
            if (shell && ShellReplaces.Contains(panel.Name)) continue;
            _expected++;
            try
            {
                var placed = Place(root.transform, panel);
                if (placed != null && panel.Name == "wall_a") tallyBase = placed;
            }
            catch (Exception error)
            {
                Mod.Error("Motel cellar liner: panel " + panel.Name + " failed: " + error);
            }
        }
        if (_placed == 0)
        {
            Object.Destroy(root);
            Mod.Warn("Motel cellar liner: no panel could be placed; the cellar keeps its concrete faces.");
            return;
        }
        _root = root;
        PlaceTally(tallyBase, tallyMain);
        Physics.SyncTransforms();
        Mod.Log("Motel cellar liner built: " + _placed + "/" + _expected + " panels (" + (shell ? "dug shell for the room" : "flat panels only") + "), tally " + _tally + ".");
    }

    // The room under the motel room as one dug shell (rounded corners, sagging ceiling). It is turned until its marker sits
    // in the room's north-east top corner, gets a collider (its walls bulge into the room) and carries its hanging roots.
    private static Transform? PlaceShell(Transform root)
    {
        if (SecretDAssets.Find(Group, Shell) == null) return null;
        var go = SecretDAssets.Spawn(Group, Shell, root, RoomOrigin, Quaternion.identity);
        if (go == null) return null;
        var marker = SecretDAssets.Part(go, Group, Shell, Shell + "_marker_ne");
        if (marker == null)
        {
            Mod.Warn("Motel cellar liner: the room shell has no marker; the room gets panels.");
            Object.Destroy(go);
            return null;
        }
        // The marker's cube may sit away from its own pivot; its drawn centre is the corner.
        var markerRenderer = marker.GetComponentInChildren<Renderer>();
        var markerAt = markerRenderer != null ? markerRenderer.bounds.center : marker.transform.position;
        Object.Destroy(marker);
        int bestYaw = 0;
        float best = float.MaxValue;
        for (int yaw = 0; yaw < 360; yaw += 90)
        {
            float off = (RoomOrigin + Quaternion.Euler(0f, yaw, 0f) * (markerAt - RoomOrigin) - RoomFar).magnitude;
            if (off >= best) continue;
            best = off;
            bestYaw = yaw;
        }
        if (best > .3f)
        {
            Mod.Warn("Motel cellar liner: the room shell's marker misses the north-east corner by " + best.ToString("0.00") + " m (at " + markerAt + " before turning); the room gets panels.");
            Object.Destroy(go);
            return null;
        }
        go.transform.rotation = Quaternion.Euler(0f, bestYaw, 0f) * go.transform.rotation;
        go.transform.position = RoomOrigin;
        Quiet(go);
        int colliders = 0;
        foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || filter.name.Contains("roots") || filter.name.Contains("marker")) continue;
            filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
            colliders++;
        }
        var roots = SecretDAssets.Part(go, Group, Shell, Shell + "_roots");
        if (roots != null) Quiet(roots);
        else Mod.Warn("Motel cellar liner: the room shell has no hanging roots.");
        _placed++;
        Mod.Log("Motel cellar liner: room shell turned " + bestYaw + "°, marker off by " + best.ToString("0.000") + " m, " + colliders + " collider(s), roots " + (roots != null) + ".");
        return go.transform;
    }

    /// <summary>The dug surface along a ray from <paramref name="from"/>; false when no liner part lies within 3 m.</summary>
    internal static bool Surface(Vector3 from, Vector3 direction, out Vector3 point)
    {
        point = from;
        if (_root == null) return false;
        float nearest = float.MaxValue;
        foreach (var hit in Physics.RaycastAll(from, direction, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider == null || !hit.collider.transform.IsChildOf(_root.transform) || hit.distance >= nearest) continue;
            nearest = hit.distance;
            point = hit.point;
        }
        return nearest < float.MaxValue;
    }

    internal static void Reset()
    {
        _root = null;
        _shown = null;
        _tried = false;
        _next = 0f;
        _placed = _expected = 0;
        _tally = "n/a";
    }

    internal static string Describe() => "cellar liner: " + (_root != null ? "built, " + _placed + "/" + _expected + " panels" : _tried ? "not built" : "not tried")
        + ", tally " + _tally + ".";

    // The scratches keep their offset to the surface they were modelled on (the shell, or wall_a without it).
    private static void PlaceTally(Transform? surface, string main)
    {
        if (surface == null)
        {
            _tally = "no " + main;
            return;
        }
        var tally = SecretDAssets.Part(surface.gameObject, Group, main, "wall_tally");
        if (tally == null)
        {
            _tally = "missing";
            return;
        }
        Quiet(tally);
        // The scratched patch is modelled on the wall's surface; 4 mm out into the room (the north wall faces south) it no
        // longer shares a plane with the dug shell and does not flicker.
        tally.transform.position += Vector3.back * .004f;
        _tally = "ok";
    }

    private static Transform? Place(Transform root, Panel panel)
    {
        var go = SecretDAssets.Spawn(Group, panel.Name, root, Vector3.zero, Quaternion.identity);
        if (go == null) return null;
        Quiet(go);
        var filter = go.GetComponentInChildren<MeshFilter>();
        var mesh = filter != null ? filter.sharedMesh : null;
        if (mesh == null)
        {
            Mod.Warn("Motel cellar liner: " + panel.Name + " has no mesh.");
            Object.Destroy(go);
            return null;
        }

        // The panel as imported, in world axes at the origin.
        var toWorld = filter!.transform.localToWorldMatrix;
        var verts = mesh.vertices;
        var min = Vector3.positiveInfinity;
        var max = Vector3.negativeInfinity;
        for (int i = 0; i < verts.Length; i++)
        {
            var p = toWorld.MultiplyPoint3x4(verts[i]);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var size = max - min;
        int thin = size.x <= size.y && size.x <= size.z ? 0 : size.y <= size.z ? 1 : 2;
        int a = (thin + 1) % 3, b = (thin + 2) % 3;
        // Width is the longer face axis; for equal sizes the first one.
        int width = size[a] >= size[b] ? a : b, up = width == a ? b : a;

        // The back plane: the thin coordinate of the vertex nearest the face's min corner.
        float best = float.MaxValue, back = min[thin];
        for (int i = 0; i < verts.Length; i++)
        {
            var p = toWorld.MultiplyPoint3x4(verts[i]);
            float d = (p[width] - min[width]) + (p[up] - min[up]);
            if (d < best)
            {
                best = d;
                back = p[thin];
            }
        }
        float relief = (min[thin] + max[thin]) * .5f >= back ? 1f : -1f;

        var srcUp = Axis(up);
        var srcIn = Axis(thin) * relief;
        // The panel is only turned, never mirrored: its width runs the way that keeps the frame's handedness, which is
        // the panel's own left-to-right seen from the front, so writing on it stays readable.
        var srcWidth = Axis(width);
        if (Vector3.Dot(Vector3.Cross(srcWidth, srcUp), srcIn) * Vector3.Dot(Vector3.Cross(panel.Width, panel.Up), panel.Inward) < 0f)
            srcWidth = -srcWidth;
        bool widthNegative = Vector3.Dot(srcWidth, Axis(width)) < 0f;
        var turn = Quaternion.LookRotation(panel.Inward, panel.Up) * Quaternion.Inverse(Quaternion.LookRotation(srcIn, srcUp));
        if (Vector3.Dot(turn * srcWidth, panel.Width) < .99f)
        {
            Mod.Warn("Motel cellar liner: " + panel.Name + " does not line up with its face (width " + (turn * srcWidth) + " against " + panel.Width + "); skipped.");
            Object.Destroy(go);
            return null;
        }
        var corner = Vector3.zero;
        corner[width] = widthNegative ? max[width] : min[width];
        corner[up] = min[up];
        corner[thin] = back;
        go.transform.rotation = turn * go.transform.rotation;
        go.transform.position = panel.Origin + panel.Inward * Gap - turn * corner;
        _placed++;
        Mod.Log("Motel cellar liner: " + panel.Name + " " + size[width].ToString("0.00") + " x " + size[up].ToString("0.00") + " m, relief "
                + size[thin].ToString("0.000") + " m, at " + panel.Origin + ".");
        return go.transform;
    }

    private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

    // Earth casts the room's shadows like the concrete behind it, and receives them; no colliders.
    private static void Quiet(GameObject go)
    {
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
    }
}
