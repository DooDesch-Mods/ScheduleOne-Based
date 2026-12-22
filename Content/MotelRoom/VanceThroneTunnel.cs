using Based.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// What makes the throne trip's tunnels ill, and the way out of them:
//  - the broth: a thick, glowing liquid on the whole floor that heaves, runs round the King's feet and has something
//    swimming in it after the player; it goes from green to blood red the nearer he is;
//  - eyes as big as heads, fingers and grubs drift in it, and drowned townspeople stand in it up to the waist, whose heads
//    snap round and whose arms reach out;
//  - the far tunnels are made of flesh;
//  - one open manhole, in another place on every trip, where cold light of the street falls in on a ladder.
//
// The floor of the game's tunnel pieces is at 0; every point is in the trip world's own space.
internal static class VanceThroneTunnel
{
    private const float Level = .15f, Cell = .8f;
    private const int Across = 8;
    private static readonly Color Sick = new(.42f, .85f, .12f), Blood = new(1f, .05f, .02f);

    // One stretch of the broth with its own mesh: the resting points, and the arrays written every time it moves.
    private sealed class Sheet
    {
        internal Mesh Mesh = null!;
        internal Vector3 Middle;
        internal float Radius;
        internal Vector3[] Rest = null!;
        internal Il2CppStructArray<Vector3> Points = null!, Normals = null!;
    }

    private sealed class Drift
    {
        internal Transform Thing = null!;
        internal Vector3 Home;
        internal float Seed, Lift, Sink;
        internal bool Eye;
    }

    private sealed class Drowned
    {
        internal VancePuppet Body = null!;
        internal Vector3 At;
        internal bool Near;
        internal float NextGasp;
    }

    private static readonly List<Sheet> Sheets = new();
    private static readonly List<Drift> Drifts = new();
    private static readonly List<Drowned> Crowd = new();
    private static readonly List<(Light Light, Color Colour, float Power, Vector3 At)> Tubes = new();
    private static readonly List<(Vector3 At, float Power, float Since)> Rings = new();
    // The round trip along the middle of the tunnels and across the nave, closed, and how far along each point is.
    private static readonly List<Vector3> Loop = new();
    private static readonly List<float> Along = new();
    private static Transform? _root;
    private static Material? _broth, _flesh;
    private static readonly Color FleshColour = new(.95f, .62f, .56f);
    private static Vector3 _swimmerA, _swimmerB;
    private static float _anger, _nextSheets, _dripAt;

    internal static Vector3 Exit { get; private set; }
    internal static float ExitYaw { get; private set; }

    internal static string Build(Transform root, List<(Vector3 A, Vector3 B, Vector3? Centre)> ring, List<(GameObject Piece, int Depth)> pieces, System.Random rng, Action climb)
    {
        Clear();
        _root = root;
        BuildLoop(ring);
        // Another place on every trip, whatever the seed of the world.
        PickExit(UnityEngine.Random.Range(0, 10));
        _broth = Broth();
        _flesh = Flesh(pieces);
        int flesh = 0;
        // The grating that covers the channel would lie on the broth.
        var nothing = VanceTripKit.Haze("nothing", Color.black, 0f, Texture2D.blackTexture);
        foreach (var (piece, depth) in pieces)
        {
            VanceTripPieces.Repaint(piece, "B tunnels platform", nothing);
            if (_flesh == null || depth < 2) continue;
            // The further in, the more of the tunnel is meat.
            VanceTripPieces.Repaint(piece, "B tunnels walls", _flesh);
            if (depth >= 3) VanceTripPieces.Repaint(piece, "B tunnels lower walls", _flesh);
            flesh++;
        }
        Pour(root, ring);
        Lights(root, ring);
        int drifting = Float(root, rng);
        Drown(root, rng);
        Manhole(root, climb);
        _swimmerA = new Vector3(0f, 0f, 9f);
        _swimmerB = new Vector3(0f, 0f, -9f);
        return Sheets.Count + " sheets of broth, " + drifting + " things in it, " + Crowd.Count + " drowned, " + flesh + " tunnels of flesh, the way out at " + Exit.ToString("F1");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The way round
    // ---------------------------------------------------------------------------------------------------------------

    private static void BuildLoop(List<(Vector3 A, Vector3 B, Vector3? Centre)> ring)
    {
        // The ring's list runs from each mouth to the far middle: the first half forwards, the second backwards.
        int half = ring.Count / 2;
        Loop.Add(ring[0].A);
        for (int i = 0; i < half; i++) Loop.Add(ring[i].B);
        for (int i = ring.Count - 1; i >= half; i--) Loop.Add(ring[i].A);
        Loop.Add(ring[0].A);
        float total = 0f;
        Along.Add(0f);
        for (int i = 1; i < Loop.Count; i++) Along.Add(total += (Loop[i] - Loop[i - 1]).magnitude);
    }

    private static float Place(Vector3 at)
    {
        float best = float.MaxValue, place = 0f;
        for (int i = 1; i < Loop.Count; i++)
        {
            var way = Loop[i] - Loop[i - 1];
            float length = way.magnitude;
            if (length < .01f) continue;
            float t = Mathf.Clamp(Vector3.Dot(at - Loop[i - 1], way) / length, 0f, length);
            float off = (Loop[i - 1] + way / length * t - at).sqrMagnitude;
            if (off >= best) continue;
            best = off;
            place = Along[i - 1] + t;
        }
        return place;
    }

    private static Vector3 PointAt(float place)
    {
        float total = Along[^1];
        place = Mathf.Repeat(place, total);
        for (int i = 1; i < Loop.Count; i++)
            if (place <= Along[i]) return Vector3.Lerp(Loop[i - 1], Loop[i], Mathf.InverseLerp(Along[i - 1], Along[i], place));
        return Loop[0];
    }

    /// <summary>How far the way out is along the tunnels, and the direction the shorter way starts in.</summary>
    internal static (float Metres, Vector3 Way) WayOut(Vector3 from)
    {
        float total = Along[^1], here = Place(from), there = Place(Exit);
        float ahead = Mathf.Repeat(there - here, total);
        bool forwards = ahead <= total - ahead;
        var next = PointAt(here + (forwards ? 4f : -4f));
        return (Mathf.Min(ahead, total - ahead), Vector3.ProjectOnPlane(next - from, Vector3.up).normalized);
    }

    // Five places on each side: the three straights of the long tunnel, the far corner and the far tunnel.
    private static void PickExit(int place)
    {
        float side = place < 5 ? -1f : 1f;
        const float part = 50f / 3f;
        (Exit, ExitYaw) = (place % 5) switch
        {
            0 => (new Vector3(side * 30f, 0f, 10f + part * .5f), 0f),
            1 => (new Vector3(side * 30f, 0f, 10f + part * 1.5f), 0f),
            2 => (new Vector3(side * 30f, 0f, 10f + part * 2.5f), 0f),
            3 => (new Vector3(side * 27.07f, 0f, 67.07f), side * -45f),
            _ => (new Vector3(side * 10f, 0f, 70f), 90f),
        };
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The broth
    // ---------------------------------------------------------------------------------------------------------------

    private static void Pour(Transform root, List<(Vector3 A, Vector3 B, Vector3? Centre)> ring)
    {
        // The nave and its two mouths: one even grid, hidden by the walls where it is wider than the room.
        const float wide = 16f, deep = 12.4f;
        int nx = Mathf.CeilToInt(wide * 2f / Cell), nz = Mathf.CeilToInt(deep * 2f / Cell);
        var nave = new List<Vector3>();
        for (int z = 0; z <= nz; z++)
        for (int x = 0; x <= nx; x++) nave.Add(new Vector3(-wide + 2f * wide * x / nx, Level, -deep + 2f * deep * z / nz));
        Lay(root, nave, nx + 1);

        // The tunnels: strips between the curbs, twelve metres each.
        int half = ring.Count / 2;
        for (int side = 0; side < 2; side++)
        {
            var line = new List<Vector3> { ring[side * half].A };
            for (int i = 0; i < half; i++) line.Add(ring[side * half + i].B);
            var spine = Resample(line, Cell);
            const int rows = 15;
            for (int start = 0; start < spine.Count - 1; start += rows)
            {
                var strip = new List<Vector3>();
                for (int k = start; k <= Mathf.Min(start + rows, spine.Count - 1); k++)
                {
                    var way = (spine[Mathf.Min(k + 1, spine.Count - 1)] - spine[Mathf.Max(k - 1, 0)]).normalized;
                    var across = Vector3.Cross(Vector3.up, way);
                    for (int c = 0; c <= Across; c++)
                        strip.Add(spine[k] + across * Mathf.Lerp(-VanceThroneTrip.CurbInner - .1f, VanceThroneTrip.CurbInner + .1f, c / (float)Across) + Vector3.up * Level);
                }
                Lay(root, strip, Across + 1);
            }
        }
    }

    private static List<Vector3> Resample(List<Vector3> line, float step)
    {
        var points = new List<Vector3> { line[0] };
        float left = step;
        for (int i = 1; i < line.Count; i++)
        {
            var from = line[i - 1];
            float length = (line[i] - from).magnitude, done = 0f;
            while (length - done >= left)
            {
                done += left;
                points.Add(Vector3.Lerp(from, line[i], done / length));
                left = step;
            }
            left -= length - done;
        }
        if ((points[^1] - line[^1]).magnitude > .05f) points.Add(line[^1]);
        return points;
    }

    // A grid of points, row after row, as a surface that shows its upper side.
    private static void Lay(Transform root, List<Vector3> rest, int columns)
    {
        var tris = new List<int>();
        int rows = rest.Count / columns;
        for (int r = 0; r + 1 < rows; r++)
        for (int c = 0; c + 1 < columns; c++)
        {
            int a = r * columns + c, b = a + 1, d = a + columns, e = d + 1;
            bool up = Vector3.Cross(rest[d] - rest[a], rest[b] - rest[a]).y > 0f;
            tris.AddRange(up ? new[] { a, d, b, b, d, e } : new[] { a, b, d, b, e, d });
        }
        var bounds = new Bounds(rest[0], Vector3.zero);
        foreach (var p in rest) bounds.Encapsulate(p);
        var sheet = new Sheet
        {
            Rest = rest.ToArray(), Middle = bounds.center, Radius = bounds.extents.magnitude,
            Points = new Il2CppStructArray<Vector3>(rest.ToArray()), Normals = new Il2CppStructArray<Vector3>(rest.Select(_ => Vector3.up).ToArray()),
            Mesh = new Mesh { name = "Based_ThroneBroth" },
        };
        sheet.Mesh.vertices = sheet.Points;
        sheet.Mesh.normals = sheet.Normals;
        // The picture runs over the world, so neighbouring sheets show no seam.
        sheet.Mesh.uv = rest.Select(p => new Vector2(p.x, p.z) / 3.4f).ToArray();
        sheet.Mesh.triangles = tris.ToArray();
        bounds.Expand(new Vector3(0f, 2f, 0f));
        sheet.Mesh.bounds = bounds;
        sheet.Mesh.MarkDynamic();
        var go = new GameObject("Broth");
        go.transform.SetParent(root, false);
        go.AddComponent<MeshFilter>().sharedMesh = sheet.Mesh;
        var draw = go.AddComponent<MeshRenderer>();
        draw.sharedMaterial = _broth;
        draw.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Sheets.Add(sheet);
    }

    // How high the broth stands over its level at a place, and how it slopes there.
    private static (float Height, Vector3 Normal) Swell(float x, float z, float t)
    {
        float a = .9f * x + 1.1f * t, b = .7f * z - .8f * t, c = 1.9f * x + 1.4f * z + 1.7f * t, d = 2.2f * z - 1.6f * x + 1.2f * t;
        float height = .055f * Mathf.Sin(a) * Mathf.Sin(b) + .028f * Mathf.Sin(c) + .02f * Mathf.Sin(d);
        float dx = .0495f * Mathf.Cos(a) * Mathf.Sin(b) + .0532f * Mathf.Cos(c) - .032f * Mathf.Cos(d);
        float dz = .0385f * Mathf.Sin(a) * Mathf.Cos(b) + .0392f * Mathf.Cos(c) + .044f * Mathf.Cos(d);
        // The backs of what swims under it.
        Hump(_swimmerA, .3f, .75f);
        Hump(_swimmerB, .24f, .6f);
        // Rings that run out from a footfall.
        foreach (var ring in Rings)
        {
            float rx = x - ring.At.x, rz = z - ring.At.z, r = Mathf.Sqrt(rx * rx + rz * rz), age = t - ring.Since;
            float front = r - age * 5f;
            if (r < .01f || front > 1.6f || front < -3f) continue;
            float power = ring.Power * Mathf.Exp(-age * 1.6f) * Mathf.Exp(-front * front * .7f);
            height += power * Mathf.Cos(front * 2.6f);
            float slope = -power * 2.6f * Mathf.Sin(front * 2.6f);
            dx += slope * rx / r;
            dz += slope * rz / r;
        }
        return (height, new Vector3(-dx, 1f, -dz).normalized);

        void Hump(Vector3 at, float power, float size)
        {
            float hx = x - at.x, hz = z - at.z, off = hx * hx + hz * hz, span = size * size;
            if (off > span * 6f) return;
            float h = power * Mathf.Exp(-off / span);
            height += h;
            dx -= 2f * hx / span * h;
            dz -= 2f * hz / span * h;
        }
    }

    /// <summary>A heavy foot comes down in the broth.</summary>
    internal static void Splash(Vector3 at, float power)
    {
        if (_root == null) return;
        if (Rings.Count > 5) Rings.RemoveAt(0);
        Rings.Add((at, power, Time.time));
        if (VanceJuice.Closeness(_root.TransformPoint(at), 26f) > 0f) VanceJuice.Burst(VanceJuice.Dirt.Sludge, _root.TransformPoint(at + Vector3.up * .3f), 1.6f, 2f);
    }

    // Folded noise that repeats at its edges: dark scum with bright veins, brown and pink where it curdles.
    private static Color32[] Curdle(int size, Func<float, float, float, Color> paint)
    {
        var px = new Color32[size * size];
        for (int j = 0; j < size; j++)
        for (int i = 0; i < size; i++)
        {
            float x = i * 2f * Mathf.PI / size, y = j * 2f * Mathf.PI / size;
            for (int k = 1; k <= 4; k++)
            {
                float was = x;
                x += .85f / k * Mathf.Sin(k * y + 1.3f * k);
                y += .85f / k * Mathf.Sin(k * was + 2.1f * k);
            }
            float fold = Mathf.Sin(2f * x) * Mathf.Cos(y);
            float vein = Mathf.Pow(1f - Mathf.Abs(Mathf.Sin(x + 2f * y)), 5f);
            px[j * size + i] = paint(.5f + .5f * fold, vein, .5f + .5f * Mathf.Sin(3f * x - y));
        }
        return px;
    }

    private static Material Broth()
    {
        var skin = VanceTripKit.Cached("throne-broth", () => VanceTripKit.Tex("throne-broth", 256, 256, Curdle(256, (fold, vein, blot) =>
        {
            var c = Color.Lerp(new Color(.035f, .05f, .02f), new Color(.24f, .27f, .05f), fold);
            c = Color.Lerp(c, new Color(.46f, .22f, .2f), Mathf.Clamp01((blot - .82f) * 5f));
            c = Color.Lerp(c, new Color(.5f, .55f, .2f), vein * .5f);
            c.a = 1f;
            return c;
        }), true, TextureWrapMode.Repeat));
        var glow = VanceTripKit.Cached("throne-broth-glow", () => VanceTripKit.Tex("throne-broth-glow", 256, 256, Curdle(256, (fold, vein, blot) =>
        {
            float v = Mathf.Clamp01(vein * .9f + Mathf.Max(0f, blot - .9f) * 3f);
            return new Color(v, v, v, 1f);
        }), true, TextureWrapMode.Repeat));
        var m = VanceTripKit.Mat("throne-broth", Color.white, .94f, skin);
        m.EnableKeyword("_EMISSION");
        m.SetTexture("_EmissionMap", glow);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        return m;
    }

    // The tunnel's mesh has no usable UVs: the game's own wall shader lays its picture on by the place in the world. The flesh
    // is a copy of that wall material with the meat as its picture.
    private static Material? Flesh(List<(GameObject Piece, int Depth)> pieces)
    {
        var meat = SecretDAssets.MaterialFor("motel_flesh");
        if (meat == null)
        {
            Mod.Warn("Vance throne: the flesh for the far tunnels is not in the bundle; they stay brick.");
            return null;
        }
        Material? brick = null;
        foreach (var (piece, _) in pieces)
        {
            if (piece == null) continue;
            foreach (var r in piece.GetComponentsInChildren<MeshRenderer>(true))
                foreach (var one in r.sharedMaterials)
                    if (one != null && one.name.StartsWith("B tunnels walls", StringComparison.Ordinal) && one.HasProperty("_DiffuseTexture")) brick = one;
            if (brick != null) break;
        }
        if (brick == null)
        {
            Mod.Warn("Vance throne: the tunnel has no 'B tunnels walls' material with a picture; the far tunnels stay brick.");
            return null;
        }
        if (_flesh != null) UnityEngine.Object.Destroy(_flesh);
        var m = new Material(brick) { name = "throne-flesh" };
        m.SetTexture("_DiffuseTexture", meat.GetTexture("_BaseMap"));
        var bumps = meat.GetTexture("_BumpMap");
        if (bumps != null && m.HasProperty("_NormalTexture")) m.SetTexture("_NormalTexture", bumps);
        if (m.HasProperty("_Tiling")) m.SetFloat("_Tiling", .45f);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", .42f);
        // Steep bumps under a wet gloss break into coloured sparks that flicker with every step.
        if (m.HasProperty("_NormalStrength")) m.SetFloat("_NormalStrength", .8f);
        m.SetColor("_Color", FleshColour);
        return m;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The light
    // ---------------------------------------------------------------------------------------------------------------

    // A sick green tube under the vault every ten metres, but none by the way out: there the street is the only light.
    private static void Lights(Transform root, List<(Vector3 A, Vector3 B, Vector3? Centre)> ring)
    {
        var colour = new Color(.68f, .88f, .58f);
        float next = 3f;
        foreach (var (a, b, _) in ring)
        {
            float length = (b - a).magnitude;
            var along = (b - a) / length;
            for (; next < length; next += 10f)
            {
                var at = a + along * next;
                if ((at - Exit).magnitude < 7f) continue;
                var light = VanceTripPieces.Tube(root, at + Vector3.up * (VanceThroneTrip.PipeHeight - .05f), Quaternion.LookRotation(along).eulerAngles.y, 2.2f, colour, 12f, 3.2f);
                light.renderMode = LightRenderMode.ForcePixel;
                Tubes.Add((light, colour, 3.2f, at));
            }
            next -= length;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // What drifts and stands in it
    // ---------------------------------------------------------------------------------------------------------------

    private static int Float(Transform root, System.Random rng)
    {
        float Roll(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        var white = VanceTripKit.Mat("throne-eye-white", new Color(.88f, .84f, .7f), .93f);
        var iris = VanceTripKit.Glow("throne-eye-iris", new Color(.75f, .7f, .08f), .8f);
        var pupil = VanceTripKit.Mat("throne-eye-pupil", Color.black, .95f);
        void Ball(Transform eye, Vector3 at, Vector3 size, Material material)
        {
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(ball.GetComponent<Collider>());
            ball.transform.SetParent(eye, false);
            ball.transform.localPosition = at;
            ball.transform.localScale = size;
            var draw = ball.GetComponent<MeshRenderer>();
            draw.sharedMaterial = material;
            draw.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        float total = Along[^1];
        for (int k = 0; k < 34; k++)
        {
            var home = Side(Roll(0f, total), Roll(.5f, 2.5f) * (rng.Next(2) == 0 ? -1f : 1f));
            if ((home - Exit).magnitude < 3.5f || home.z < -3f) continue;
            float size = Roll(.3f, .75f);
            var eye = new GameObject("Eye").transform;
            eye.SetParent(root, false);
            eye.localPosition = home;
            eye.localScale = Vector3.one * size;
            Ball(eye, Vector3.zero, Vector3.one, white);
            Ball(eye, new Vector3(0f, 0f, .335f), new Vector3(.56f, .56f, .4f), iris);
            Ball(eye, new Vector3(0f, 0f, .43f), new Vector3(.27f, .27f, .24f), pupil);
            Drifts.Add(new Drift { Thing = eye, Home = home, Seed = Roll(0f, 30f), Lift = size * .12f, Eye = true });
        }
        for (int k = 0; k < 60; k++)
        {
            var home = Side(Roll(0f, total), Roll(-2.5f, 2.5f));
            string what = k % 3 == 0 ? "grub" : "finger";
            var thing = SecretDAssets.Spawn("motel", what, root, root.TransformPoint(home), Quaternion.Euler(Roll(-25f, 25f), Roll(0f, 360f), Roll(-30f, 30f)), Vector3.one * Roll(3f, 6.5f));
            if (thing == null) break;
            Drifts.Add(new Drift { Thing = thing.transform, Home = home, Seed = Roll(0f, 30f), Lift = .02f });
        }
        return Drifts.Count;

        Vector3 Side(float place, float off)
        {
            var at = PointAt(place);
            var way = (PointAt(place + .5f) - PointAt(place - .5f)).normalized;
            return at + Vector3.Cross(Vector3.up, way) * off;
        }
    }

    private static void Drown(Transform root, System.Random rng)
    {
        // Both sides of the ring get theirs, away from the nave and the way out.
        var places = new List<float>();
        float total = Along[^1];
        foreach (float share in new[] { .12f, .21f, .31f, .55f, .66f, .74f })
        {
            float place = share * total;
            if ((PointAt(place) - Exit).magnitude > 8f && PointAt(place).z > 6f) places.Add(place);
        }
        var people = VanceTripFigures.Pick(rng, places.Count);
        for (int k = 0; k < people.Count; k++)
        {
            var middle = PointAt(places[k]);
            var way = (PointAt(places[k] + .5f) - PointAt(places[k] - .5f)).normalized;
            float hand = k % 2 == 0 ? 1f : -1f;
            var at = middle + Vector3.Cross(Vector3.up, way) * hand * 2.3f;
            var body = VancePuppet.Of(people[k].Avatar, root, at + Vector3.down * 1.05f, Quaternion.LookRotation(middle - at).eulerAngles.y, "Drowned" + k, scale: 1.25f);
            if (body == null) continue;
            body.Reach = 1.9f;
            body.Eyes = 1.2f;
            body.SnapEvery = .3f;
            body.Tilt = hand * 24f;
            body.Feel("Scared");
            Crowd.Add(new Drowned { Body = body, At = at });
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The way out
    // ---------------------------------------------------------------------------------------------------------------

    private static void Manhole(Transform root, Action climb)
    {
        const string hole = "Sewer/Manholes/Manhole/manhole/";
        float top = VanceThroneTrip.PipeHeight;
        var frame = new GameObject("WayOut").transform;
        frame.SetParent(root, false);
        frame.localPosition = Exit;
        frame.localRotation = Quaternion.Euler(0f, ExitYaw, 0f);
        // The night over the street, seen through the open hole.
        var sky = VanceTripKit.Glow("throne-sky", Color.white, 1.5f, VanceTripKit.Cached("throne-sky", Sky));
        VanceTripKit.Panel(frame, "Sky", new Vector3(0f, top - .22f, 0f), Vector3.down, new Vector2(1.7f, 1.7f), sky);
        VanceTripPieces.Place(frame, hole + "Mount", new Vector3(0f, top - .3f, 0f), 0f, 1.2f);
        // The cover, pushed half aside.
        VanceTripPieces.Place(frame, hole + "Cover", new Vector3(.95f, top - .34f, .2f), 25f, 1.2f);
        if (VanceTripPieces.Place(frame, "Region_Downtown/HardwardStore/Functional Ladder/SM_Ladder", new Vector3(0f, .05f, 0f), 0f) == null)
        {
            var iron = VanceTripKit.Mat("throne-ladder", new Color(.3f, .28f, .26f), .5f);
            foreach (float x in new[] { -.3f, .3f }) VanceTripKit.Box(frame, "Rail", new Vector3(x, top / 2f, 0f), new Vector3(.06f, top, .06f), iron, false);
            for (float y = .4f; y < top; y += .35f) VanceTripKit.Box(frame, "Rung", new Vector3(0f, y, 0f), new Vector3(.6f, .045f, .045f), iron, false);
        }
        var cold = new Color(.7f, .84f, 1f);
        var beam = VanceTripKit.Lamp(frame, "StreetLight", new Vector3(0f, top - .5f, 0f), cold, 14f, 9f);
        beam.type = LightType.Spot;
        beam.spotAngle = 62f;
        beam.innerSpotAngle = 34f;
        beam.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        beam.renderMode = LightRenderMode.ForcePixel;
        VanceTripKit.Lamp(frame, "StreetGlow", new Vector3(0f, 2.4f, 0f), cold, 15f, 2.6f).renderMode = LightRenderMode.ForcePixel;
        Shaft(frame, top - .25f);
        VanceTripKit.Interact(frame, "ClimbOut", new Vector3(0f, 1.4f, 0f), new Vector3(1.5f, 2.8f, 1.5f), () => Text.T(VanceThroneTrip.ClimbOut), climb, range: 4.5f);
    }

    // The light in the damp air: a cone that is brightest at the hole and gone before the floor.
    private static void Shaft(Transform frame, float top)
    {
        const int sides = 28;
        var points = new List<Vector3>();
        var maps = new List<Vector2>();
        var tris = new List<int>();
        for (int k = 0; k <= sides; k++)
        {
            float a = k * 2f * Mathf.PI / sides;
            var round = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            points.Add(round * .72f + Vector3.up * top);
            points.Add(round * 1.75f + Vector3.up * .1f);
            maps.Add(new Vector2(k * 3f / sides, 1f));
            maps.Add(new Vector2(k * 3f / sides, 0f));
            if (k == sides) continue;
            int i = k * 2;
            tris.AddRange(new[] { i, i + 1, i + 2, i + 1, i + 3, i + 2 });
        }
        var mesh = new Mesh { name = "Based_ThroneShaft" };
        mesh.vertices = points.ToArray();
        mesh.uv = maps.ToArray();
        mesh.triangles = tris.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        var go = new GameObject("Shaft");
        go.transform.SetParent(frame, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var draw = go.AddComponent<MeshRenderer>();
        draw.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var fall = VanceTripKit.Cached("throne-shaft", () =>
        {
            const int w = 64, h = 128;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float v = y / (h - 1f), streak = .72f + .28f * Mathf.Sin(x * 2f * Mathf.PI / w * 3f) * Mathf.Sin(x * 2f * Mathf.PI / w * 5f + 1f);
                float a = Mathf.SmoothStep(0f, 1f, v) * streak * .34f;
                px[y * w + x] = new Color(a, a, a, 1f);
            }
            return VanceTripKit.Tex("throne-shaft", w, h, px, true, TextureWrapMode.Repeat);
        });
        draw.sharedMaterial = VanceTripKit.Haze("throne-shaft", new Color(.62f, .8f, 1f), .9f, fall);
    }

    private static Texture2D Sky()
    {
        const int s = 128;
        var px = new Color32[s * s];
        var rng = new System.Random(81);
        for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            float u = (x - 63.5f) / 63.5f, v = (y - 63.5f) / 63.5f, r = Mathf.Sqrt(u * u + v * v);
            // The street lamp's haze from one side, the dark of the night on the other.
            var c = Color.Lerp(new Color(.1f, .16f, .34f), new Color(.8f, .88f, 1f), Mathf.Clamp01(.42f + .5f * u + .2f * v));
            if (rng.Next(260) == 0) c = Color.white;
            c.a = r < .96f ? 1f : 0f;
            px[y * s + x] = c;
        }
        return VanceTripKit.Tex("throne-sky", s, s, px);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Every frame
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Step(Vector3 player, Vector3 king, bool hunted, float dt)
    {
        if (_root == null) return;
        float t = Time.time;
        float near = hunted ? Mathf.Clamp01(1f - (king - player).magnitude / 22f) : 0f;
        _anger = Mathf.MoveTowards(_anger, near, dt * .5f);
        Rings.RemoveAll(r => t - r.Since > 3f);
        Swim(ref _swimmerA, player, 2.3f, t * .55f, 4.6f, dt);
        Swim(ref _swimmerB, player, 3.6f, -t * .4f + 2f, 3.8f, dt);

        if (_broth != null)
        {
            _broth.SetTextureOffset("_BaseMap", new Vector2(t * .021f, t * .034f));
            _broth.SetTextureOffset("_EmissionMap", new Vector2(t * .021f, t * .034f));
            _broth.SetColor("_EmissionColor", Color.Lerp(Sick, Blood, _anger) * (.34f + .16f * Mathf.Sin(t * 1.9f) + .5f * _anger));
        }
        if (_flesh != null) _flesh.SetColor("_Color", Color.Lerp(FleshColour, new Color(1.5f, .42f, .36f), .22f + .22f * Mathf.Sin(t * 1.5f) + .4f * _anger));

        if (t >= _nextSheets)
        {
            _nextSheets = t + .033f;
            foreach (var sheet in Sheets)
            {
                if ((sheet.Middle - player).magnitude > 28f + sheet.Radius) continue;
                for (int i = 0; i < sheet.Rest.Length; i++)
                {
                    var rest = sheet.Rest[i];
                    var (height, normal) = Swell(rest.x, rest.z, t);
                    rest.y += Mathf.Max(-.1f, height);
                    sheet.Points[i] = rest;
                    sheet.Normals[i] = normal;
                }
                sheet.Mesh.vertices = sheet.Points;
                sheet.Mesh.normals = sheet.Normals;
            }
        }

        foreach (var drift in Drifts)
        {
            if (drift.Thing == null) continue;
            float far = (drift.Home - player).magnitude;
            if (far > 34f) continue;
            var at = drift.Home + new Vector3(Mathf.Sin(t * .23f + drift.Seed), 0f, Mathf.Cos(t * .19f + drift.Seed * 1.7f)) * .35f;
            // An eye goes under when somebody comes too close, and looks again from there when they have passed.
            drift.Sink = drift.Eye ? Mathf.MoveTowards(drift.Sink, far < 1.5f ? .9f : 0f, dt * 2.6f) : 0f;
            at.y = Level + Swell(at.x, at.z, t).Height + drift.Lift - drift.Sink;
            drift.Thing.localPosition = at;
            if (drift.Eye)
            {
                var look = player + Vector3.up * 1.5f - at;
                if (look.sqrMagnitude > .01f) drift.Thing.localRotation = Quaternion.RotateTowards(drift.Thing.localRotation, Quaternion.LookRotation(look), dt * 160f);
            }
        }

        foreach (var one in Crowd)
        {
            if (one.Body.Body == null) continue;
            float far = (one.At - player).magnitude;
            bool shown = far < 36f;
            if (one.Body.Body.activeSelf != shown) one.Body.Body.SetActive(shown);
            if (!shown) continue;
            var face = _root.TransformPoint(player + Vector3.up * 1.5f);
            one.Body.LookAt = far < 15f ? face : null;
            one.Body.LeftTo = one.Body.RightTo = far < 8f ? face + Vector3.up * .15f * Mathf.Sin(t * 3f + one.At.z) : null;
            if (far < 6f && t >= one.NextGasp)
            {
                one.NextGasp = t + UnityEngine.Random.Range(2.5f, 5f);
                VanceJuice.Sound(_root.TransformPoint(one.At + Vector3.up), 1f, one.Near ? VanceSounds.Kind.Gulp : VanceSounds.Kind.Gasp, .62f);
                one.Near = true;
            }
            one.Body.Draw();
        }

        // Where he walks the green dies down to a red.
        foreach (var (light, colour, power, at) in Tubes)
        {
            if (light == null) continue;
            float dim = hunted ? Mathf.Clamp01(1.25f - (at - king).magnitude / 14f) : 0f;
            light.color = Color.Lerp(light.color, Color.Lerp(colour, new Color(1f, .12f, .06f), dim), dt * 2.5f);
            light.intensity = Mathf.Lerp(light.intensity, power * (1f - .45f * dim), dt * 2.5f);
        }

        // Water from the street, so the way out can be heard.
        if (t >= _dripAt)
        {
            _dripAt = t + UnityEngine.Random.Range(.9f, 1.7f);
            VanceJuice.Hit(_root.TransformPoint(Exit + Vector3.up * .3f), .8f, 1.5f, VanceSounds.ClipOf(VanceSounds.Kind.Squelch), 30f);
        }
    }

    // Something under the surface that keeps going round the player and never comes up.
    private static void Swim(ref Vector3 at, Vector3 player, float off, float angle, float speed, float dt)
    {
        var to = player + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * off;
        at = (at - player).magnitude > 40f ? to : Vector3.MoveTowards(at, to, speed * dt);
    }

    internal static void Clear()
    {
        foreach (var sheet in Sheets)
            if (sheet.Mesh != null) Object.Destroy(sheet.Mesh);
        Sheets.Clear();
        Drifts.Clear();
        Crowd.Clear();
        Tubes.Clear();
        Rings.Clear();
        Loop.Clear();
        Along.Clear();
        _root = null;
        _anger = 0f;
        _nextSheets = _dripAt = 0f;
    }

    internal static string Describe() =>
        _root == null ? "no tunnel" : "way out at " + Exit.ToString("F1") + ", " + Sheets.Count + " sheets, " + Drifts.Count + " adrift, " + Crowd.Count + " drowned, anger " + _anger.ToString("0.00");
}
