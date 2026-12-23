using Based.Content.Ming;
using Based.Content.MotelRoom;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.DevUtilities;
using Il2CppTMPro;
using UnityEngine;
using NativeProperty = Il2CppScheduleOne.Property.Property;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// The grand finale of the Last Supper: what the player's own properties do while the drunken table races past them. Each one
// that Based has built at has an act of its own, with the crew that built it; one without a build hops and glows; those of
// others stay as they are. Everything that moves is a copy of what is drawn there. The real parts are only not drawn while
// their copies play, and nothing of the save, the grids or the colliders is touched.
internal static class SupperHomes
{
    private enum Act { Hop, Tower, Fly, Slam, Sing, Fountain }

    private sealed class Piece
    {
        internal Transform T = null!;
        // All seen from the home's pivot: where the copy stands, how it is turned, and the middle of what it shows.
        internal Vector3 At, Middle, Size;
        internal Quaternion Turn;
        internal Vector3 Scale;
        internal bool Ours;
        internal float Seed;
    }

    private sealed class Worker
    {
        internal Transform T = null!;
        internal GameObject? Raise, Strike, Cheer;
        internal Vector3 At;
        internal float Yaw, Seed;
        internal int Shown = -1;
    }

    private sealed class Home
    {
        internal string Code = "", Name = "";
        internal Act Act;
        internal Vector3 Low, High;
        // The second the table passes, and the point the act turns about: the middle of the home on its ground.
        internal float At;
        internal Vector3 Pivot;
        // How high over the pivot the eye goes.
        internal float Middle = 3f;
        internal bool Playing;
        internal Transform? Frame, Lid, Halo, Sign;
        internal Material? HaloLook;
        // The copies' own looks, which glow in the colour of the beat, and how strongly.
        internal readonly List<(Material Look, float Strong)> Glows = new();
        internal readonly List<Piece> Pieces = new();
        internal readonly List<Worker> Crew = new();
        internal readonly List<Transform> Pupils = new();
        internal readonly List<(Light Light, float Seed)> Lamps = new();
        internal readonly List<MeshRenderer> Real = new();
        internal readonly List<MeshRenderer> Hidden = new();
        internal Vector3 Towards, Hinge;
        internal int LastBeat = -1, LastHalf = -1;
        internal float NextSpray;
        internal readonly HashSet<int> Left = new();
        internal int Ours => Pieces.Count(p => p.Ours);
    }

    private const float Before = 7f;
    private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
    private const int MostPieces = 260;
    private static readonly List<Home> Homes = new();
    private static readonly List<Material> Own = new();
    private static readonly List<GameObject> Models = new();
    private static List<(MeshRenderer Renderer, Bounds Bounds)>? _drawn;
    private static Transform? _root;

    // A property, its act, and the box its building and its builds stand in.
    private static readonly (string Code, Act Act, Vector3 Low, Vector3 High)[] Known =
    {
        ("storageunit", Act.Tower, new(-14f, -2f, 90f), new(7f, 16f, 118f)),
        ("motelroom", Act.Fly, new(-84f, -3.4f, 72f), new(-56f, 9f, 91f)),
        ("sweatshop", Act.Slam, new(-68f, -1.5f, 132f), new(-50f, 12f, 149f)),
        ("bungalow", Act.Sing, new(-186f, -5f, 103f), new(-158f, 10f, 128f)),
        ("dockswarehouse", Act.Hop, new(-95f, -6f, -75f), new(-55f, 14f, -38f)),
        ("seweroffice", Act.Fountain, new(37f, -13f, 64f), new(58f, -1f, 93f)),
        ("manor", Act.Hop, new(140f, 6f, -85f), new(186f, 34f, -32f)),
        ("barn", Act.Slam, new(172f, -.6f, -44f), new(208f, 16f, 8f))
    };

    private static float After(Home home) => home.Act == Act.Fly ? 9.5f : 6f;

    /// <summary>True when one of the player's properties that has an act lies within so many metres of a place.</summary>
    internal static bool Near(Vector3 at, float reach) => Homes.Any(h => new Vector2(h.Pivot.x - at.x, h.Pivot.z - at.z).magnitude < reach);

    /// <summary>How much the table turns to the property beside it, and where that is: its bearing, and how far the nose goes down.</summary>
    internal static (float Weight, float Yaw, float Pitch) Gaze(float age, Vector3 at)
    {
        (float Weight, float Yaw, float Pitch) best = (0f, 0f, 0f);
        foreach (var home in Homes)
        {
            if (home.Frame == null) continue;
            bool barn = home.Code == "barn";
            float since = age - home.At;
            float from = barn ? SupperRide.LandAt - 4.2f - home.At : home.Act == Act.Fly ? -4f : -4.6f, to = barn ? SupperRide.LandAt - 1.1f - home.At : home.Act == Act.Fly ? -.6f : 1.6f;
            float weight = Mathf.SmoothStep(0f, 1f, (since - from) / 1.3f) * (1f - Mathf.SmoothStep(0f, 1f, (since - to) / 1.1f));
            if (weight <= best.Weight) continue;
            var way = home.Pivot + Vector3.up * home.Middle - at;
            float far = new Vector2(way.x, way.z).magnitude;
            best = (weight, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg, Mathf.Clamp(Mathf.Atan2(-way.y, Mathf.Max(far, 3f)) * Mathf.Rad2Deg + 3f, 0f, barn ? 56f : 30f));
        }
        return best;
    }

    internal static string Describe() => "homes " + string.Join(" ", Homes.Select(h => h.Code + ":" + h.Act + "@" + h.At.ToString("0.0") + " " + h.Pieces.Count + "/" + h.Ours + " crew " + h.Crew.Count + (h.Playing ? " plays" : "")));

    // -------------------------------------------------------------------------------------------------------------------
    // Copying
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>Finds the player's properties and queues the copying of each, for the time the eyes are shut.</summary>
    internal static void Prepare(Transform root, Queue<Action> work)
    {
        Clear();
        _root = new GameObject("Homes").transform;
        _root.SetParent(root, false);
        var owned = new Dictionary<string, string>(StringComparer.Ordinal);
        var all = NativeProperty.OwnedProperties;
        for (int i = 0; all != null && i < all.Count; i++)
            if (all[i] != null) owned[all[i].PropertyCode ?? ""] = all[i].PropertyName ?? "";
        foreach (var (code, act, low, high) in Known)
        {
            if (!owned.TryGetValue(code, out string? name)) continue;
            var home = new Home { Code = code, Name = name, Act = act, Low = low, High = high, Pivot = new Vector3((low.x + high.x) / 2f, low.y, (low.z + high.z) / 2f) };
            float best = float.MaxValue;
            // The table comes by the hatch twice; the second time it is slow.
            for (float age = SupperRide.HomeAt + (act == Act.Fountain ? 50f : 2f); age < SupperRide.LandAt - 1f; age += .1f)
            {
                var at = SupperRide.Place(age);
                float far = new Vector2(at.x - home.Pivot.x, at.z - home.Pivot.z).sqrMagnitude;
                if (far < best) (best, home.At) = (far, age);
            }
            if (code == "barn") home.At = SupperRide.LandAt - 3f;
            Homes.Add(home);
        }
        Mod.Log("Last supper: the way home passes " + (Homes.Count == 0 ? "none of the player's properties" : string.Join(", ", Homes.Select(h => h.Code + " at " + h.At.ToString("0.0")))) + ".");
        if (Homes.Count == 0) return;
        work.Enqueue(Look);
        for (int person = 0; person < 3; person++)
            foreach (var pose in new[] { VanceTripKit.Pose.Raise, VanceTripKit.Pose.Strike, VanceTripKit.Pose.Cheer })
            {
                var (who, how) = (person, pose);
                work.Enqueue(() => Bake(who, how));
            }
        foreach (var home in Homes)
        {
            work.Enqueue(() => Find(home));
            work.Enqueue(() => Dress(home));
        }
        work.Enqueue(() => _drawn = null);
    }

    // Everything drawn inside one of the boxes, asked once for all of them.
    private static void Look()
    {
        _drawn = new List<(MeshRenderer, Bounds)>();
        var supper = _root != null ? _root.parent : null;
        // What the player's camera leaves out, like the pictures of the map, would show up in a copy.
        int seen = PlayerSingleton<PlayerCamera>.InstanceExists ? PlayerSingleton<PlayerCamera>.Instance.Camera.cullingMask : ~0;
        foreach (var renderer in Object.FindObjectsOfType<MeshRenderer>())
        {
            if ((seen & (1 << renderer.gameObject.layer)) == 0 || renderer.sharedMaterial == null || renderer.sharedMaterial.shader.name == "Hidden/InternalErrorShader") continue;
            if (!renderer.enabled || (supper != null && renderer.transform.IsChildOf(supper))) continue;
            var bounds = renderer.bounds;
            var c = bounds.center;
            foreach (var home in Homes)
            {
                if (c.x < home.Low.x || c.y < home.Low.y || c.z < home.Low.z || c.x > home.High.x || c.y > home.High.y || c.z > home.High.z) continue;
                _drawn.Add((renderer, bounds));
                break;
            }
        }
    }

    private static bool IsOurs(Transform t)
    {
        for (; t != null; t = t.parent) if (t.name.StartsWith("MapExpansions.", StringComparison.Ordinal)) return true;
        return false;
    }

    private static void Find(Home home)
    {
        if (_root == null || _drawn == null) return;
        var lower = new HashSet<IntPtr>();
        var groups = new HashSet<IntPtr>();
        var parts = new List<(MeshRenderer Renderer, Bounds Bounds, bool Ours)>();
        foreach (var (renderer, bounds) in _drawn)
        {
            if (renderer == null) continue;
            var c = bounds.center;
            if (c.x < home.Low.x || c.y < home.Low.y || c.z < home.Low.z || c.x > home.High.x || c.y > home.High.y || c.z > home.High.z) continue;
            // Streets, cliffs and whole rows of houses merged into one stay where they are.
            if (bounds.size.x > 34f || bounds.size.z > 34f) continue;
            // The building of the Barn itself opens as a blossom.
            if (home.Code == "barn" && Under(renderer.transform, "BarnBuilding")) continue;
            var group = renderer.GetComponentInParent<LODGroup>();
            if (group != null && groups.Add(group.Pointer)) lower.UnionWith(VanceTripKit.LowerDetail(group.gameObject));
            // People and what they carry walk about on their own.
            if (renderer.GetComponentInParent<Il2CppScheduleOne.NPCs.NPC>() != null || renderer.GetComponentInParent<Player>() != null) continue;
            parts.Add((renderer, bounds, IsOurs(renderer.transform)));
        }
        // The coarse version of a part would appear in the place of the fine one.
        var coarse = parts.Where(p => lower.Contains(p.Renderer.Pointer)).Select(p => p.Renderer).ToList();
        parts.RemoveAll(p => !VanceTripKit.Drawn(p.Renderer, lower, true, null) || p.Bounds.size.magnitude < .22f);
        if (home.Act != Act.Hop && parts.Count(p => p.Ours) < 5)
        {
            Mod.Log("Last supper: " + home.Code + " has no finished build; it hops.");
            home.Act = Act.Hop;
        }
        // Where only the builds move, the rest of the house stays as it is.
        if (home.Act is Act.Fly or Act.Slam or Act.Fountain)
        {
            parts.RemoveAll(p => !p.Ours);
            coarse.RemoveAll(r => !IsOurs(r.transform));
        }
        float ground = home.Low.y;
        if (home.Act == Act.Fountain) home.Pivot = new Vector3(Sewer.SewerDock.HatchX, 0f, Sewer.SewerDock.HatchZ);
        else if (parts.Count > 0)
        {
            var whole = parts[0].Bounds;
            foreach (var part in parts) whole.Encapsulate(part.Bounds);
            home.Pivot = new Vector3(whole.center.x, Mathf.Max(whole.min.y, ground), whole.center.z);
        }
        if (home.Act == Act.Fountain && TripStage.Ground(home.Pivot, 12f, 16f, out var street)) home.Pivot = street;
        var way = SupperRide.Place(home.At - 1.6f) - home.Pivot;
        home.Towards = Vector3.ProjectOnPlane(way, Vector3.up).normalized;
        home.Frame = new GameObject(home.Code).transform;
        home.Frame.SetParent(_root, false);
        home.Frame.position = home.Pivot;
        var looks = new Dictionary<(IntPtr, bool), Material>();
        // What Based built comes first, then the larger parts.
        foreach (var (renderer, bounds, ours) in parts.OrderByDescending(p => p.Ours).ThenByDescending(p => p.Bounds.size.sqrMagnitude).Take(MostPieces))
        {
            var copy = VanceTripKit.CopyOne(renderer, home.Frame);
            if (copy == null) continue;
            home.Real.Add(renderer);
            Glow(home, copy.GetComponent<MeshRenderer>(), looks, ours);
            home.Pieces.Add(new Piece
            {
                T = copy, At = copy.localPosition, Turn = copy.localRotation, Scale = copy.localScale, Middle = bounds.center - home.Pivot, Size = bounds.size, Ours = ours, Seed = home.Pieces.Count * 1.618f % 7f
            });
        }
        home.Real.AddRange(coarse);
        home.Frame.gameObject.SetActive(false);
        Mod.Log("Last supper: " + home.Code + " is copied for its act " + home.Act + ": " + home.Pieces.Count + " parts, " + home.Ours + " of them built by Based, of " + parts.Count + " drawn.");
    }

    // Gives a copy its own look that can glow: what Based built much, the rest a little.
    private static void Glow(Home home, MeshRenderer copy, Dictionary<(IntPtr, bool), Material> looks, bool ours)
    {
        var materials = copy.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
        {
            var from = materials[i];
            if (from == null || !from.HasProperty("_EmissionColor")) continue;
            if (!looks.TryGetValue((from.Pointer, ours), out var look))
            {
                look = new Material(from) { name = "Based_Party" };
                look.EnableKeyword("_EMISSION");
                look.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                // The surface keeps its own drawing while it glows.
                if (look.HasProperty("_EmissionMap") && look.HasProperty("_BaseMap")) look.SetTexture("_EmissionMap", look.GetTexture("_BaseMap"));
                looks[(from.Pointer, ours)] = look;
                Own.Add(look);
                home.Glows.Add((look, ours ? 1f : home.Act == Act.Hop ? .8f : .4f));
            }
            materials[i] = look;
        }
        copy.sharedMaterials = materials;
    }

    private static bool Under(Transform t, string name)
    {
        for (; t != null; t = t.parent) if (t.name == name) return true;
        return false;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The crew, the light and the sign
    // -------------------------------------------------------------------------------------------------------------------

    private static readonly string[] People = { MingWorkers.ForemanId, MingWorkers.CarpenterId, MingWorkers.FitterId };
    private static readonly Dictionary<(int, VanceTripKit.Pose), GameObject> Baked = new();

    // One worker in one pose; the hammer grows out of the fist, as large as a man.
    private static void Bake(int person, VanceTripKit.Pose pose)
    {
        if (_root == null) return;
        var npc = S1API.Entities.NPC.All.FirstOrDefault(n => n != null && n.ID == People[person] && n.gameObject != null);
        var avatar = npc == null ? null : npc.gameObject.GetComponent<Il2CppScheduleOne.NPCs.NPC>()?.Avatar;
        if (avatar == null)
        {
            VanceTripKit.WarnOnce("supper-crew-" + person, "Last supper: the worker " + People[person] + " is not in this save; the acts have fewer hands.");
            return;
        }
        var statue = VanceTripKit.Statue(avatar, _root, "Worker " + person + " " + pose, pose);
        if (statue == null) return;
        if (pose != VanceTripKit.Pose.Cheer && VanceTripKit.LastHand is { } hand)
        {
            var hammer = new GameObject("Hammer").transform;
            hammer.SetParent(statue.transform, false);
            hammer.localPosition = hand.At;
            hammer.localRotation = Quaternion.FromToRotation(Vector3.up, pose == VanceTripKit.Pose.Raise ? new Vector3(.1f, .8f, -.6f) : new Vector3(0f, -.25f, 1f));
            VanceTripKit.Box(hammer, "Handle", new Vector3(0f, .42f, 0f), new Vector3(.055f, 1.1f, .055f), VanceTripKit.Mat("supper-handle", new Color(.46f, .29f, .14f), .3f), false);
            VanceTripKit.Box(hammer, "Head", new Vector3(0f, .98f, 0f), new Vector3(.24f, .24f, .50f), VanceTripKit.Mat("supper-hammer", new Color(.30f, .32f, .36f), .7f), false);
            foreach (float end in new[] { -.26f, .26f }) VanceTripKit.Box(hammer, "Face", new Vector3(0f, .98f, end), new Vector3(.29f, .29f, .07f), VanceTripKit.Mat("supper-hammer-face", new Color(.75f, .16f, .10f), .6f), false);
        }
        statue.SetActive(false);
        Baked[(person, pose)] = statue;
        Models.Add(statue);
    }

    private static Worker? Hire(Transform parent, int number, Vector3 at, float yaw, float scale)
    {
        int person = number % People.Length;
        GameObject? One(Transform to, VanceTripKit.Pose pose)
        {
            if (!Baked.TryGetValue((person, pose), out var model) || model == null) return null;
            var one = Object.Instantiate(model, to);
            one.transform.localPosition = Vector3.zero;
            one.transform.localRotation = Quaternion.identity;
            return one;
        }
        if (!Baked.ContainsKey((person, VanceTripKit.Pose.Raise))) return null;
        var t = new GameObject("Worker").transform;
        t.SetParent(parent, false);
        t.localPosition = at;
        t.localRotation = Quaternion.Euler(0f, yaw, 0f);
        t.localScale = Vector3.one * scale;
        return new Worker { T = t, At = at, Yaw = yaw, Seed = number * 1.37f, Raise = One(t, VanceTripKit.Pose.Raise), Strike = One(t, VanceTripKit.Pose.Strike), Cheer = One(t, VanceTripKit.Pose.Cheer) };
    }

    private static void Hold(Worker worker, int pose)
    {
        if (worker.Shown == pose) return;
        worker.Shown = pose;
        if (worker.Raise != null) worker.Raise.SetActive(pose == 0);
        if (worker.Strike != null) worker.Strike.SetActive(pose == 1);
        if (worker.Cheer != null) worker.Cheer.SetActive(pose == 2);
    }

    private static void Dress(Home home)
    {
        if (_root == null || home.Frame == null) return;
        var half = new Vector2(3f, 3f);
        float top = 3f;
        foreach (var piece in home.Pieces)
        {
            if (home.Act == Act.Fountain) break;
            half = Vector2.Max(half, new Vector2(Mathf.Abs(piece.Middle.x) + piece.Size.x / 2f, Mathf.Abs(piece.Middle.z) + piece.Size.z / 2f));
            top = Mathf.Max(top, piece.Middle.y + piece.Size.y / 2f);
        }
        var front = home.Towards;
        var side = Vector3.Cross(Vector3.up, front);
        float reach = Mathf.Abs(front.x) * half.x + Mathf.Abs(front.z) * half.y, wide = Mathf.Abs(side.x) * half.x + Mathf.Abs(side.z) * half.y;
        home.Middle = home.Act == Act.Fountain ? 7f : top * .5f;
        // Behind it a wheel of light, over it its name.
        home.HaloLook = new Material(TripStage.Air("supper-halo", VanceTripKit.Cached("supper-halo", HaloPicture), Color.white)) { name = "Based_Halo", renderQueue = 2990 };
        Own.Add(home.HaloLook);
        home.Halo = TripStage.Quad(_root, "Halo", home.HaloLook);
        home.Halo.position = home.Pivot + Vector3.up * (top * .55f) - front * (reach + 3f);
        home.Halo.localScale = Vector3.one * (Mathf.Max(wide, top) * 4.2f);
        home.Halo.gameObject.SetActive(false);
        home.Sign = VanceTripKit.Words(_root, "Name", home.Pivot + Vector3.up * (top + (home.Act == Act.Sing ? 11f : 5f)), front, home.Name.ToUpperInvariant(), 24f * Mathf.Min(1f, 11f / Mathf.Max(1, home.Name.Length)), Color.white, 60f).transform;
        home.Sign.gameObject.SetActive(false);
        for (int i = 0; i < 3; i++)
        {
            var lamp = VanceTripKit.Lamp(_root, "Party", home.Pivot + front * (reach + 5f) + side * ((i - 1) * wide * .9f) + Vector3.up * (i == 1 ? top + 3f : 4f), Color.white, 42f, 0f);
            lamp.gameObject.SetActive(false);
            home.Lamps.Add((lamp, i * .33f));
        }
        void Add(Worker? worker) { if (worker != null) home.Crew.Add(worker); }
        float YawTo(Vector3 way) => Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
        switch (home.Act)
        {
            case Act.Hop:
                for (int i = 0; i < 3; i++) Add(Hire(_root, i, home.Pivot + front * (reach + 3.5f) + side * (i - 1) * 4f, YawTo(front), 1.7f));
                break;
            case Act.Tower:
                for (int i = 0; i < 5; i++) Add(Hire(home.Frame, i, new Vector3(0f, i * 2.4f, 0f) + front * (reach + .4f) + side * (i % 2 == 0 ? -1f : 1f) * wide * .4f, YawTo(front), 1.6f));
                break;
            case Act.Slam:
                for (int i = 0; i < 6; i++)
                {
                    float a = (i - 2.5f) / 2.5f;
                    Add(Hire(home.Frame, i, front * (reach + 2.6f - Mathf.Abs(a) * 1.5f) + side * a * (wide + 1.5f), YawTo(-front - side * a * .5f), 1.8f));
                }
                break;
            case Act.Fly:
                for (int i = 0; i < 6; i++) Add(Hire(home.Frame, i, Vector3.zero, 0f, 1.25f));
                break;
            case Act.Fountain:
                for (int i = 0; i < 6; i++) Add(Hire(home.Frame, i, Vector3.zero, 0f, 1.5f));
                break;
            case Act.Sing:
                Mouth(home, front, side, reach, wide, top);
                for (int i = 0; i < 4; i++) Add(Hire(home.Frame, i, front * (reach + 3f) + side * ((i - 1.5f) * 4.5f), YawTo(front), 1.7f));
                break;
        }
        foreach (var worker in home.Crew) worker.T.gameObject.SetActive(false);
    }

    // The storey over the ground floor becomes a lid on a hinge at the far side: a mouth with teeth, a tongue and two eyes.
    private static void Mouth(Home home, Vector3 front, Vector3 side, float reach, float wide, float top)
    {
        const float jaw = 2.9f;
        home.Hinge = -front * reach + Vector3.up * jaw;
        home.Lid = new GameObject("Lid").transform;
        home.Lid.SetParent(home.Frame, false);
        home.Lid.localPosition = home.Hinge;
        foreach (var piece in home.Pieces)
            if (piece.Middle.y > jaw) piece.T.SetParent(home.Lid, true);
        var look = Quaternion.LookRotation(front);
        var enamel = VanceTripKit.Mat("supper-tooth", new Color(.94f, .91f, .80f), .7f);
        for (int i = 0; i < 9; i++)
        {
            float x = (i - 4) / 4f * wide * .62f;
            var at = front * (reach * .86f) + side * x;
            VanceTripKit.Box(home.Lid, "Tooth", at + Vector3.up * (jaw - .35f) - home.Hinge, new Vector3(wide * .13f, .95f, .5f), enamel, false, look);
            if (i % 2 == 0) VanceTripKit.Box(home.Frame!, "Tooth", at + Vector3.up * (jaw - .25f), new Vector3(wide * .15f, .8f, .5f), enamel, false, look);
        }
        var tongue = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(tongue.GetComponent<Collider>());
        tongue.name = "Tongue";
        tongue.transform.SetParent(home.Frame, false);
        tongue.transform.localPosition = front * (reach * .75f) + Vector3.up * (jaw - .2f);
        tongue.transform.localRotation = look;
        tongue.transform.localScale = new Vector3(wide * .7f, .8f, reach * 1.3f);
        tongue.GetComponent<MeshRenderer>().sharedMaterial = VanceTripKit.Mat("supper-tongue", new Color(.78f, .16f, .22f), .8f);
        foreach (float eye in new[] { -1f, 1f })
        {
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(ball.GetComponent<Collider>());
            ball.name = "Eye";
            ball.transform.SetParent(home.Lid, false);
            ball.transform.localPosition = front * (reach * .55f) + side * eye * wide * .36f + Vector3.up * (top + .9f) - home.Hinge;
            ball.transform.localScale = Vector3.one * 3.4f;
            ball.GetComponent<MeshRenderer>().sharedMaterial = VanceTripKit.Mat("supper-eyeball", new Color(.97f, .93f, .88f), .95f);
            var pupil = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(pupil.GetComponent<Collider>());
            pupil.name = "Pupil";
            pupil.transform.SetParent(ball.transform, false);
            pupil.transform.localScale = Vector3.one * .52f;
            pupil.GetComponent<MeshRenderer>().sharedMaterial = VanceTripKit.Mat("supper-pupil", new Color(.02f, .02f, .03f), .95f);
            home.Pupils.Add(pupil.transform);
        }
    }

    // Rays round a bright middle that fade out before the edge.
    private static Texture2D HaloPicture()
    {
        const int size = 256;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + .5f) / size * 2f - 1f, v = (y + .5f) / size * 2f - 1f, r = MathF.Sqrt(u * u + v * v), a = MathF.Atan2(v, u);
            float ray = Math.Clamp(.5f + 2.2f * MathF.Sin(a * 14f), 0f, 1f), fade = MathF.Pow(Math.Clamp(1f - r, 0f, 1f), 1.3f);
            px[y * size + x] = new Color(1f, 1f, 1f, Math.Clamp(fade * (.18f + .62f * ray) + MathF.Exp(-r * r * 9f) * .5f, 0f, 1f));
        }
        return VanceTripKit.Tex("supper-halo", size, size, px);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Playing
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Tick(float age, float beats, float beat, Transform table)
    {
        foreach (var home in Homes)
        {
            float since = age - home.At;
            bool plays = home.Frame != null && since > -Before && since < After(home) && age < SupperRide.LandAt + .3f;
            if (plays != home.Playing) Stage(home, plays);
            if (!plays) continue;
            float power = Mathf.SmoothStep(0f, 1f, (since + Before - .4f) / 1.2f) * (home.Code == "barn" ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (since - After(home) + 1.4f) / 1.2f));
            int now = (int)beats;
            bool struck = now != home.LastBeat;
            home.LastBeat = now;
            Party(home, age, beat, power, struck, now);
            switch (home.Act)
            {
                case Act.Hop: Hop(home, beats, power, 1f, struck, now); break;
                case Act.Tower: Tower(home, beats, power, table.position, struck, now); break;
                case Act.Slam: Slam(home, age, beats, power); break;
                case Act.Fly: Fly(home, age, since, table, now); break;
                case Act.Sing: Sing(home, beats, power, struck, now); break;
                case Act.Fountain: Spout(home, age, power, struck, now); break;
            }
        }
    }

    // The copies step in for the real parts, or give them back.
    private static void Stage(Home home, bool on)
    {
        home.Playing = on;
        home.Frame!.gameObject.SetActive(on);
        if (home.Halo != null) home.Halo.gameObject.SetActive(on);
        // In the Barn it would hang before the circle the table falls onto.
        if (home.Sign != null) home.Sign.gameObject.SetActive(on && home.Code != "barn");
        foreach (var worker in home.Crew) worker.T.gameObject.SetActive(on);
        foreach (var (lamp, _) in home.Lamps) if (lamp != null) lamp.gameObject.SetActive(on);
        if (!on) { Show(home); return; }
        if (home.Act == Act.Fountain) return;
        foreach (var renderer in home.Real)
        {
            if (renderer == null || !renderer.enabled) continue;
            renderer.enabled = false;
            home.Hidden.Add(renderer);
        }
    }

    private static void Show(Home home)
    {
        foreach (var renderer in home.Hidden) if (renderer != null) renderer.enabled = true;
        home.Hidden.Clear();
    }

    private static void Put(Piece piece, Vector3 middle, Quaternion turn, float scale = 1f)
    {
        piece.T.localPosition = middle + turn * ((piece.At - piece.Middle) * scale);
        piece.T.localRotation = turn * piece.Turn;
        piece.T.localScale = piece.Scale * scale;
    }

    private static void Party(Home home, float age, float beat, float power, bool struck, int now)
    {
        var colour = Color.HSVToRGB(Mathf.Repeat(age * .23f + home.At * .1f, 1f), .7f, 1f);
        if (home.HaloLook != null && home.Halo != null)
        {
            home.HaloLook.color = colour with { a = (.30f + .35f * beat) * power };
            var away = home.Halo.position - VanceJuice.Eye;
            home.Halo.rotation = Quaternion.LookRotation(away) * Quaternion.Euler(0f, 0f, age * 24f);
        }
        if (home.Sign != null)
        {
            home.Sign.rotation = Quaternion.LookRotation(home.Sign.position - VanceJuice.Eye) * Quaternion.Euler(0f, 0f, 7f * Mathf.Sin(age * 3.1f));
            home.Sign.localScale = Vector3.one * (power * (1f + .22f * beat));
        }
        foreach (var (lamp, seed) in home.Lamps)
        {
            if (lamp == null) continue;
            lamp.color = Color.HSVToRGB(Mathf.Repeat(age * .31f + seed, 1f), .8f, 1f);
            lamp.intensity = (9f + 16f * beat) * power;
        }
        foreach (var (look, strong) in home.Glows)
            if (look != null) look.SetColor(Emission, colour * ((.35f + 1.1f * beat) * strong * power));
        if (!struck || power < .5f) return;
        // Sparks in a new colour on every beat.
        var from = home.Pivot + Vector3.up * 3f + Quaternion.Euler(0f, now * 137f, 0f) * Vector3.forward * 6f;
        VanceJuice.Spray(from, Vector3.up * 13f, 5f, 7, .16f, VanceTripKit.Glow("supper-party-" + now % 6, Color.HSVToRGB(now % 6 / 6f, .75f, 1f), 3f), -50f, 1.5f);
    }

    // The whole house jumps every two beats, lands flat and springs up again.
    private static void Hop(Home home, float beats, float power, float high, bool struck, int now)
    {
        float air = Mathf.Abs(Mathf.Sin(beats * Mathf.PI / 2f)), flat = Mathf.Exp(-Mathf.Repeat(beats, 2f) * 5f);
        home.Frame!.position = home.Pivot + Vector3.up * 2.6f * high * air * power;
        home.Frame.rotation = Quaternion.Euler(0f, 9f * high * power * Mathf.Sin(beats * Mathf.PI / 4f), 5f * high * power * Mathf.Sin(beats * Mathf.PI / 2f));
        home.Frame.localScale = new Vector3(1f + .14f * flat * power * high, 1f - .24f * flat * power * high, 1f + .14f * flat * power * high);
        if (struck && now % 2 == 0 && power > .4f)
        {
            SupperFx.Play("slam", home.Pivot, .8f, .7f, 60f);
            VanceJuice.Burst(VanceJuice.Dirt.Dust, home.Pivot + home.Towards * 5f, 4f, 2.5f);
        }
        if (home.Act != Act.Hop) return;
        foreach (var worker in home.Crew)
        {
            worker.T.localPosition = worker.At + Vector3.up * .9f * Mathf.Abs(Mathf.Sin(beats * Mathf.PI / 2f + worker.Seed * .1f));
            Hold(worker, 2);
        }
    }

    // The house is a stack of slices that pull apart, turn against each other and clap together on the beat.
    private static void Tower(Home home, float beats, float power, Vector3 table, bool struck, int now)
    {
        const float slice = 2.4f;
        float open = (.25f + .75f * Mathf.Pow(Mathf.Abs(Mathf.Sin(beats * Mathf.PI / 4f)), .7f)) * power;
        (Vector3 Up, Quaternion Turn) Layer(int n) =>
            (Vector3.up * n * 2.6f * open + new Vector3(Mathf.Sin(beats * Mathf.PI / 2f + n), 0f, Mathf.Cos(beats * Mathf.PI / 2f + n)) * n * .7f * power, Quaternion.Euler(0f, (n % 2 == 0 ? 1f : -1f) * n * 26f * Mathf.Sin(beats * Mathf.PI / 4f) * power, 0f));
        var layers = new (Vector3 Up, Quaternion Turn)[8];
        for (int n = 0; n < layers.Length; n++) layers[n] = Layer(n);
        foreach (var piece in home.Pieces)
        {
            var (up, turn) = layers[Mathf.Clamp((int)(piece.Middle.y / slice), 0, layers.Length - 1)];
            var middle = up + turn * piece.Middle;
            // A slab that swings through the table would cut across the eye.
            bool clear = (home.Pivot + middle - table).magnitude > piece.Size.magnitude * .5f + 3.5f;
            if (piece.T.gameObject.activeSelf != clear) piece.T.gameObject.SetActive(clear);
            Put(piece, middle, turn);
        }
        for (int i = 0; i < home.Crew.Count; i++)
        {
            var worker = home.Crew[i];
            var (up, turn) = layers[Mathf.Min(i, layers.Length - 1)];
            worker.T.localPosition = up + turn * worker.At;
            worker.T.localRotation = turn * Quaternion.Euler(0f, worker.Yaw, 0f);
            Hold(worker, (now + i) % 2);
        }
        if (struck && now % 4 == 0 && power > .4f)
        {
            SupperFx.Play("slam", home.Pivot + Vector3.up * 4f, .9f, .9f, 60f);
            VanceJuice.Burst(VanceJuice.Dirt.Dust, home.Pivot + home.Towards * 5f + Vector3.up * 2f, 3f, 2.5f);
        }
    }

    // How far a wall is out of its place in a bar: knocked out on the first beat, back in on the third.
    private static float Out(float beats)
    {
        float t = Mathf.Repeat(beats, 4f);
        return t < .5f ? 1f - Mathf.Pow(1f - t / .5f, 3f) : t < 1.6f ? 1f : t < 2f ? 1f - Mathf.Pow((t - 1.6f) / .4f, 2f) : 0f;
    }

    // The crew knocks what it built out of the house, and back into it.
    private static void Slam(Home home, float age, float beats, float power)
    {
        float far = Out(beats) * power;
        foreach (var piece in home.Pieces)
        {
            if (!piece.Ours) continue;
            var way = piece.Middle with { y = 0f };
            way = (way.sqrMagnitude > .04f ? way.normalized : home.Towards) + Vector3.up * (.35f + .25f * Mathf.Sin(piece.Seed * 3f));
            Put(piece, piece.Middle + way * (far * (3.5f + 2.5f * Mathf.Sin(piece.Seed * 5f))), Quaternion.AngleAxis(far * 55f * Mathf.Sin(piece.Seed * 7f), new Vector3(Mathf.Sin(piece.Seed), .4f, Mathf.Cos(piece.Seed))));
        }
        int half = (int)(beats / 2f);
        bool back = half % 2 == 1;
        foreach (var worker in home.Crew)
        {
            worker.T.localPosition = worker.At + Vector3.up * .35f * far;
            Hold(worker, Mathf.Repeat(beats, 2f) < .55f ? 1 : 0);
        }
        if (half == home.LastHalf || power < .4f) return;
        home.LastHalf = half;
        SupperFx.Play(back ? "slam" : "burst", home.Pivot + Vector3.up * 2f, 1f, back ? .85f : 1.1f, 60f);
        VanceJuice.Burst(VanceJuice.Dirt.Dust, home.Pivot + home.Towards * 4f + Vector3.up * 1.5f, back ? 3f : 5f, 2.5f);
        VanceJuice.Shake(back ? .25f : .15f);
    }

    // The walls take off one after another and fly beside the table, some with a worker on them who keeps hammering.
    private static void Fly(Home home, float age, float since, Transform table, int now)
    {
        int n = 0, all = Mathf.Max(1, home.Ours), rider = 0;
        foreach (var piece in home.Pieces)
        {
            if (!piece.Ours) continue;
            float off = -3.4f + 2.6f * n / all;
            float with = Mathf.SmoothStep(0f, 1f, (since - off) / 1.5f) * (1f - Mathf.SmoothStep(0f, 1f, (since - After(home) + 2.6f - .8f * n / all) / 1.7f));
            float round = n * 2.39996f + age * .35f, far = 6f + 5f * Mathf.Repeat(piece.Seed, 1f) + piece.Size.magnitude * .3f;
            // Beside and below the table, so that nothing covers the way ahead.
            var seat = new Vector3(Mathf.Sign(Mathf.Cos(round)) * (4.5f + Mathf.Abs(Mathf.Cos(round)) * far), -1f + Mathf.Sin(round) * far * .55f, 3f + 13f * Mathf.Repeat(piece.Seed * 1.7f, 1f));
            var there = table.TransformPoint(seat) - home.Pivot;
            var spin = Quaternion.AngleAxis((age * 40f + piece.Seed * 90f) * .6f, new Vector3(Mathf.Sin(piece.Seed), 1f, Mathf.Cos(piece.Seed)));
            bool carries = rider < home.Crew.Count && n % 3 == 0 && piece.Size.magnitude > 1.2f;
            var turn = Quaternion.Slerp(Quaternion.identity, carries ? table.rotation * Quaternion.Euler(12f * Mathf.Sin(age * 2f + piece.Seed), piece.Seed * 40f, 10f * Mathf.Sin(age * 1.6f + piece.Seed)) : spin, with);
            var middle = Vector3.Lerp(piece.Middle, there, with) + Vector3.up * 7f * with * (1f - with);
            Put(piece, middle, turn);
            if (carries)
            {
                var worker = home.Crew[rider++];
                worker.T.localPosition = middle + Vector3.up * (piece.Size.y * .5f * (1f - with) + .4f);
                worker.T.localRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(table.position - home.Pivot - middle, Vector3.up) + Vector3.forward * .001f) * Quaternion.Euler(0f, 0f, 8f * Mathf.Sin(age * 3f + piece.Seed));
                Hold(worker, (now + rider) % 2);
            }
            // The part leaves with a crack.
            if (with > 0f && home.Left.Add(n) && n % 6 == 0)
            {
                SupperFx.Play("snap", home.Pivot + piece.Middle, .9f, .8f + .05f * (n % 5), 50f);
                VanceJuice.Burst(VanceJuice.Dirt.Dust, home.Pivot + piece.Middle, 3f, 2.5f);
            }
            n++;
        }
        for (; rider < home.Crew.Count; rider++) home.Crew[rider].T.gameObject.SetActive(false);
    }

    // The upper storey opens and shuts like a mouth that sings along, and its eyes follow the table.
    private static void Sing(Home home, float beats, float power, bool struck, int now)
    {
        Hop(home, beats, power, .35f, struck, now);
        // Two beats wide open, two short words.
        float t = Mathf.Repeat(beats, 4f), word = t < 2f ? Mathf.Sin(t / 2f * Mathf.PI) : .65f * Mathf.Abs(Mathf.Sin((t - 2f) * Mathf.PI));
        if (home.Lid != null) home.Lid.localRotation = Quaternion.AngleAxis(-34f * word * power, Vector3.Cross(Vector3.up, home.Towards));
        foreach (var pupil in home.Pupils)
        {
            var ball = pupil.parent;
            pupil.position = ball.position + (VanceJuice.Eye - ball.position).normalized * 1.02f;
        }
        foreach (var worker in home.Crew)
        {
            worker.T.localPosition = worker.At + Vector3.up * .8f * Mathf.Abs(Mathf.Sin(beats * Mathf.PI / 2f + worker.Seed * .1f));
            worker.T.localRotation = Quaternion.Euler(0f, worker.Yaw + beats * 45f * power, 0f);
            Hold(worker, 2);
        }
    }

    // The rooms under the street shoot up through the hatch and whirl over it, and the crew rides on them.
    private static void Spout(Home home, float age, float power, bool struck, int now)
    {
        Vector3 Spiral(float seed, out float up)
        {
            up = Mathf.Repeat(seed * .31f + age * .17f, 1f);
            float turn = age * 2.1f + seed * 2.4f, far = 1.6f + 6.5f * up;
            return new Vector3(Mathf.Cos(turn) * far, 1f + 15f * up, Mathf.Sin(turn) * far);
        }
        foreach (var piece in home.Pieces)
        {
            var at = Spiral(piece.Seed, out float up);
            Put(piece, at, Quaternion.AngleAxis(age * 70f + piece.Seed * 80f, new Vector3(Mathf.Sin(piece.Seed), 1f, Mathf.Cos(piece.Seed))), Mathf.Min(.75f, 3.2f / Mathf.Max(1f, piece.Size.magnitude)) * power * Mathf.Clamp01(up * 8f) * Mathf.Clamp01((1f - up) * 6f));
        }
        for (int i = 0; i < home.Crew.Count; i++)
        {
            var worker = home.Crew[i];
            worker.T.localPosition = Spiral(i * 1.1f + .4f, out float up);
            worker.T.localRotation = Quaternion.Euler(18f * Mathf.Sin(age * 3f + i), age * 130f + i * 60f, 18f * Mathf.Cos(age * 2.6f + i));
            worker.T.localScale = Vector3.one * (1.5f * power * Mathf.Clamp01(up * 8f) * Mathf.Clamp01((1f - up) * 6f) + .001f);
            Hold(worker, 2);
        }
        if (Time.unscaledTime > home.NextSpray && power > .2f)
        {
            home.NextSpray = Time.unscaledTime + .06f;
            VanceJuice.Splash(home.Pivot + Vector3.up * .4f, Vector3.up * 17f, 3.2f, 5, .20f, VanceTripKit.Glow("supper-water-" + now % 3, Color.HSVToRGB(.42f + .06f * (now % 3), .55f, 1f), 1.1f), home.Pivot.y - .5f, 2.6f);
        }
        if (!struck || now % 4 != 0 || power < .4f) return;
        SupperFx.Play("burst", home.Pivot, .9f, .8f, 60f);
        VanceJuice.Burst(VanceJuice.Dirt.Dust, home.Pivot, 4f, 2.5f);
    }

    internal static void Clear()
    {
        foreach (var home in Homes) Show(home);
        Homes.Clear();
        foreach (var own in Own) if (own != null) Object.Destroy(own);
        Own.Clear();
        foreach (var model in Models) if (model != null) Object.Destroy(model);
        Models.Clear();
        Baked.Clear();
        _drawn = null;
        if (_root != null) Object.Destroy(_root.gameObject);
        _root = null;
    }
}
