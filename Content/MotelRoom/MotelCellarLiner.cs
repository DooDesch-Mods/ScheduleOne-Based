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
    private const float AnnexSouth = MotelCellar.AnnexSouth, AnnexNorth = MotelCellar.FalseFace, AnnexEast = MotelCellar.AnnexEast;
    private const float RoomSouth = MotelCellar.RoomSouth, RoomNorth = MotelCellar.RoomNorth;
    // Where the west wall's model ends (the lower flight lies against the annex room's west wall north of this).
    private const float StairSouth = 79.9f;

    // Start and End: how far the panel reaches past its face's ends into the neighbouring walls, so two panels meeting in a
    // corner cross there instead of leaving the shell's corner showing between their reliefs. Tall walls reach 4 cm under the
    // floor panel and 3 cm into the ceiling slab, so no dark band opens along their foot.
    private sealed record Panel(string Name, Vector3 Origin, Vector3 Width, Vector3 Up, Vector3 Inward, float Start = 0f, float End = 0f, bool Tall = false);

    private const float Overlap = .06f, Under = .04f, Over = .03f;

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
        // South, east and west walls; the north wall is the footing.
        new("wall_b", new Vector3(AnnexEast, Floor, AnnexSouth), Vector3.left, Vector3.up, Vector3.forward, Overlap, Overlap, true),
        new("wall_e", new Vector3(AnnexEast, Floor, AnnexNorth), Vector3.back, Vector3.up, Vector3.left, Overlap, Overlap, true),
        // The west wall and the floor keep their length from the dig's south line; their first 17 cm lie in the south wall.
        // The west wall's model ends where the lower flight comes down; it is stretched on to the footing, so the bare
        // concrete above the flight and behind the timber frame is dug wall too. The flight stands in front of the rest.
        new("wall_f", new Vector3(West, Floor, MotelCellar.AnnexDug), Vector3.forward, Vector3.up, Vector3.right, Overlap, AnnexNorth + .02f - StairSouth, true),
        new("floor_b", new Vector3(West, Floor, MotelCellar.AnnexDug), Vector3.right, Vector3.forward, Vector3.up),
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
        if (show)
        {
            Ensure();
            DugFaces();
        }
        if (_root != null && _root.activeSelf != show) _root.SetActive(show);
    }

    // The cellar's concrete faces (stair, landing, footing, arch, slot, slabs, the walls the liner leaves bare) wear the
    // dug cellar's own earth and trodden floor, so the stair and the passage read as dug like the rooms: the steps and the
    // floor get the floor, everything else the earth. MapExpansions maps its faces one texture repeat per metre of world
    // position; the bundle's textures repeat every 1.5 m on the dug walls, so the copies here repeat at that size too.
    // MapExpansions builds these faces and builds them again when a state is applied anew: a destroyed face starts a new
    // search, and a face that got its grey back gets the earth again.
    private const string CleanConcrete = "concrete_grey2";
    private const float DugTile = 1.5f;
    private static readonly string[] CellarFaces = { "cellar-", "stair-", "footing-", "arch-", "slot-", "false-wall-core", "timber-" };
    private static readonly Bounds CellarZone = new(new Vector3(-71.05f, .2f, 81.2f), new Vector3(6.7f, 6.0f, 11.4f));
    private static readonly List<(Renderer Face, Material Look)> Dug = new();
    private static Material? _earth, _floor, _timber;
    private static readonly WorldStateGate DugGate =
        new("Motel cellar dug faces", 3, 5f, MotelDefinition.ExpansionId, MotelDefinition.BackRoomExpansionId);
    private static bool _dugWarned;

    private static Material? WorldTiled(string name, float tile = DugTile)
    {
        var shared = SecretDAssets.MaterialFor(name);
        if (shared == null) return null;
        var m = new Material(shared) { name = shared.name + "_world" };
        m.SetTextureScale("_BaseMap", Vector2.one / tile);
        // Matte, without the sky's reflection: the trodden floor glinted blue-white on the stair's treads.
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", Mathf.Min(m.GetFloat("_Smoothness"), .12f));
        if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 0f);
        m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        Sharpen(m, name);
        m.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return m;
    }

    // Seen at a grazing angle, along the stair's walls and the slabs' undersides, the textures blurred into streaks; the
    // anisotropic filter keeps their grain. It only acts where the game's quality setting allows per-texture filtering.
    private static readonly HashSet<string> Sharpened = new();

    private static void Sharpen(Material m, string name)
    {
        int count = 0;
        foreach (var property in new[] { "_BaseMap", "_BumpMap", "_OcclusionMap", "_MetallicGlossMap" })
        {
            if (!m.HasProperty(property)) continue;
            var texture = m.GetTexture(property);
            if (texture == null) continue;
            texture.anisoLevel = 8;
            if (texture.filterMode == FilterMode.Bilinear) texture.filterMode = FilterMode.Trilinear;
            count++;
        }
        if (Sharpened.Add(name))
            Mod.Log("Motel cellar: " + name + " textures filtered anisotropically (" + count + " maps, quality setting " + QualitySettings.anisotropicFiltering + ").");
    }

    private static Transform? _arch;

    /// <summary>True for the passage's timber frame (one mesh with its earth reveals) and the faces dressed as timber.</summary>
    internal static bool IsTimber(Renderer r) =>
        (_timber != null && r.sharedMaterial == _timber) || (_arch != null && r.transform.IsChildOf(_arch));

    /// <summary>The dressed faces and the liner's own renderers take the cellar's ambient, not the world's light probes. Returns how many changed.</summary>
    internal static int OwnAmbient()
    {
        int changed = 0;
        void Own(Renderer? r)
        {
            if (r != null && MotelCellarLights.Own(r)) changed++;
        }
        foreach (var (face, _) in Dug) Own(face);
        if (_root == null) return changed;
        foreach (var r in _root.GetComponentsInChildren<Renderer>(true))
        {
            Own(r);
            foreach (var m in r.sharedMaterials)
                if (m != null && !Sharpened.Contains(m.name)) Sharpen(m, m.name);
        }
        return changed;
    }

    private static void DugFaces()
    {
        if (_earth == null || _floor == null)
        {
            _earth ??= WorldTiled("cellar_earth");
            _floor ??= WorldTiled("cellar_floor");
            if (_earth == null || _floor == null)
            {
                if (!_dugWarned) Mod.Warn("Motel cellar: no cellar earth or floor material; the stair and slabs stay clean grey.");
                _dugWarned = true;
                return;
            }
            // The timber's grain repeats every metre, as on the arch's frame.
            _timber ??= WorldTiled("cellar_timber", 1f);
            if (_timber == null) Mod.Warn("Motel cellar: no cellar timber material; the lower flight's frame gets the earth.");
        }
        bool lost = Dug.Count == 0, destroyed = false;
        foreach (var (face, look) in Dug)
        {
            if (face == null) { lost = destroyed = true; continue; }
            if (face.sharedMaterial != look) face.sharedMaterial = look;
        }
        if (!lost) return;
        // A face MapExpansions built again searches at once; finding none waits for the next world state change, since
        // the scene-wide sweep costs 20 to 30 ms.
        if (destroyed) DugGate.Retry();
        if (!DugGate.Due()) return;
        Dug.Clear();
        int floors = 0;
        foreach (var r in Object.FindObjectsOfType<MeshRenderer>())
        {
            if (r == null || !r.name.StartsWith("MapExpansions.Panel.", StringComparison.Ordinal)) continue;
            string id = r.name.Substring("MapExpansions.Panel.".Length);
            if (!CellarFaces.Any(p => id.StartsWith(p, StringComparison.Ordinal))) continue;
            var m = r.sharedMaterial;
            if (m == null || (m != _earth && m != _floor && m != _timber && !m.name.StartsWith(CleanConcrete, StringComparison.Ordinal))) continue;
            if (!CellarZone.Contains(r.bounds.center)) continue;
            bool floor = id.StartsWith("stair-", StringComparison.Ordinal) || id == "cellar-floor";
            if (floor) floors++;
            var look = id.StartsWith("timber-", StringComparison.Ordinal) && _timber != null ? _timber : floor ? _floor : _earth;
            r.sharedMaterial = look;
            if (look == _timber)
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                // A face the cellar's sweep already gave the walls' ambient as concrete takes the timber's instead.
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.BlendProbes;
                MotelCellarLights.Own(r);
            }
            Dug.Add((r, look));
        }
        if (Dug.Count == 0) Mod.Warn("Motel cellar: no concrete faces found to dress as dug earth; searching again in 5 s, at most 3 times per world state.");
        else Mod.Log("Motel cellar: " + Dug.Count + " concrete faces dressed as dug earth, " + floors + " of them as trodden floor ("
            + string.Join(", ", Dug.Take(6).Select(s => s.Face.name.Replace("MapExpansions.Panel.", ""))) + (Dug.Count > 6 ? ", ..." : "") + ").");
    }

    // The arch between the rooms gets a dug, timber-propped frame instead of a plain concrete box. It is modelled to the
    // arch's opening (as deep as the double wall), its front to the annex's room and its origin on the floor in the middle
    // of that front; it gets colliders, so nobody walks into its posts.
    private static void PlaceArchFrame(Transform root)
    {
        var foot = new Vector3((MotelCellar.ArchWest + MotelCellar.ArchEast) * .5f, Floor, MotelCellar.FalseFace);
        var go = SecretDAssets.Spawn(Group, "arch_frame", root, foot, Quaternion.LookRotation(Vector3.back));
        if (go == null)
        {
            Mod.Warn("Motel cellar liner: no arch frame model; the arch keeps its concrete faces.");
            return;
        }
        var bounds = RendererBounds(go);
        // Its depth belongs north of the front, inside the double wall.
        if (bounds.center.z < foot.z)
        {
            go.transform.RotateAround(foot, Vector3.up, 180f);
            Mod.Warn("Motel cellar liner: the arch frame came in facing the other way; turned round.");
            bounds = RendererBounds(go);
        }
        int colliders = 0;
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
        foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null) continue;
            filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
            colliders++;
        }
        // Timber casts no lamp shadow: seen from below, its shadow on the recessed earth behind it read as a black hole.
        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _arch = go.transform;
        _placed++;
        Mod.Log("Motel cellar liner: arch frame at " + foot.ToString("F2") + ", bounds " + bounds.min.ToString("F2") + " to " + bounds.max.ToString("F2")
            + ", " + colliders + " collider(s).");
    }

    private static Bounds RendererBounds(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        var b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
        return b;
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
        _expected = shell ? 2 : 1;
        try
        {
            PlaceArchFrame(root.transform);
        }
        catch (Exception error)
        {
            Mod.Error("Motel cellar liner: the arch frame failed; the arch keeps its concrete faces: " + error);
        }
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
        try
        {
            PlaceCorners(root.transform);
        }
        catch (Exception error)
        {
            Mod.Error("Motel cellar liner: the corner fillets failed; the corners stay as the panels meet: " + error);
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
        // The room's north wall stands inside the shell as modelled: a holder at the partition presses it to the room's
        // depth, partition, walls and roots alike.
        float depth = (RoomNorth - RoomSouth) / (MotelCellar.ShellModelNorth - RoomSouth);
        var holder = new GameObject(Shell + "-fit");
        holder.transform.SetParent(root, false);
        holder.transform.SetPositionAndRotation(RoomOrigin, Quaternion.identity);
        go.transform.SetParent(holder.transform, true);
        holder.transform.localScale = new Vector3(1f, 1f, depth);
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
        Mod.Log("Motel cellar liner: room shell turned " + bestYaw + "°, marker off by " + best.ToString("0.000") + " m, depth x" + depth.ToString("0.0000") + ", " + colliders + " collider(s), roots " + (roots != null) + ".");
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
        Dug.Clear();
        _earth = _floor = _timber = null;
        _arch = null;
        DugGate.Reset();
        _dugWarned = false;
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
        // The scratched patch is modelled 3 mm in front of the dug shell, following its relief, so it sits as exported.
        _tally = "ok";
        LogTallyFacing(tally);
    }

    // Unity culls back faces: a patch whose faces point into the wall is invisible although it sits in front of it.
    private static void LogTallyFacing(GameObject tally)
    {
        var filter = tally.GetComponentInChildren<MeshFilter>();
        var mesh = filter != null ? filter.sharedMesh : null;
        if (mesh == null || !mesh.isReadable)
        {
            Mod.Warn("Motel cellar liner: tally facing not checked, its mesh is " + (mesh == null ? "missing" : "not readable") + ".");
            return;
        }
        var v = mesh.vertices;
        var t = mesh.triangles;
        var toWorld = filter!.transform.localToWorldMatrix;
        var sum = Vector3.zero;
        for (int i = 0; i + 2 < t.Length; i += 3)
        {
            var a = toWorld.MultiplyPoint3x4(v[t[i]]);
            sum += Vector3.Cross(toWorld.MultiplyPoint3x4(v[t[i + 1]]) - a, toWorld.MultiplyPoint3x4(v[t[i + 2]]) - a);
        }
        var facing = sum.normalized;
        var room = (RoomOrigin + RoomFar) * .5f - toWorld.MultiplyPoint3x4(mesh.bounds.center);
        room.y = 0f;
        float dot = Vector3.Dot(facing, room.normalized);
        string line = "Motel cellar liner: tally faces " + facing.ToString("0.00") + ", " + (dot > 0f ? "towards the room" : "into the wall") + " (" + dot.ToString("0.00") + ").";
        if (dot > 0f) Mod.Log(line);
        else Mod.Warn(line);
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
        string fit = "";
        if (panel.Start > 0f || panel.End > 0f || panel.Tall)
        {
            // Stretched along its face from its start corner: a holder whose axes are the face's width, up and inward.
            float length = size[width], height = size[up];
            float under = panel.Tall ? Under : 0f, over = panel.Tall ? Over : 0f;
            var holder = new GameObject(panel.Name + "-fit");
            holder.transform.SetParent(root, false);
            holder.transform.SetPositionAndRotation(panel.Origin + panel.Inward * Gap, Quaternion.LookRotation(panel.Inward, panel.Up));
            go.transform.SetParent(holder.transform, true);
            holder.transform.localScale = new Vector3((length + panel.Start + panel.End) / length, (height + under + over) / height, 1f);
            holder.transform.position -= panel.Width * panel.Start + panel.Up * under;
            fit = ", reaches " + panel.Start.ToString("0.00") + "/" + panel.End.ToString("0.00") + " m past its ends" + (panel.Tall ? " and under the floor" : "");
        }
        Mod.Log("Motel cellar liner: " + panel.Name + " " + size[width].ToString("0.00") + " x " + size[up].ToString("0.00") + " m, relief "
                + size[thin].ToString("0.000") + " m, at " + panel.Origin + fit + ".");
        return go.transform;
    }

    // Where three dug walls of the room under the annex meet, a fillet of earth rounds the corner (the bundle's
    // cellar_corner, when it has one). The fourth corner holds the lower flight.
    private static readonly (string Name, Vector3 At, Vector3 Into)[] Corners =
    {
        ("south-west", new Vector3(West, Floor - Under, AnnexSouth), new Vector3(1f, 0f, 1f)),
        ("south-east", new Vector3(AnnexEast, Floor - Under, AnnexSouth), new Vector3(-1f, 0f, 1f)),
        ("north-east", new Vector3(AnnexEast, Floor - Under, AnnexNorth), new Vector3(-1f, 0f, -1f)),
    };

    private static void PlaceCorners(Transform root)
    {
        if (SecretDAssets.Find(Group, "cellar_corner") == null)
        {
            Mod.Log("Motel cellar liner: the bundle has no corner fillet; the annex cellar's corners stay as the panels meet.");
            return;
        }
        int placed = 0;
        foreach (var (name, at, into) in Corners)
        {
            var go = SecretDAssets.Spawn(Group, "cellar_corner", root, at, Quaternion.LookRotation(into.normalized, Vector3.up));
            if (go == null) continue;
            go.name = "cellar_corner-" + name;
            Quiet(go);
            placed++;
        }
        Mod.Log("Motel cellar liner: " + placed + "/" + Corners.Length + " corner fillets.");
    }

    private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

    // Earth casts the room's shadows like the concrete behind it, and receives them; no colliders.
    private static void Quiet(GameObject go)
    {
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
    }
}
