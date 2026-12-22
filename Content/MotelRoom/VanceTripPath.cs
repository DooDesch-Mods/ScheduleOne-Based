using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Text = Based.UI.Text;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// What the trips leave in the real world.
//
// For the tripping player only (built on that peer while the path is wanted): glowing tally marks and the word LANDLORD on
// the walls round the player, put on the surfaces that lie towards the trip's entrance, and a large LANDLORD with a block of
// tallies at the entrance itself: trip 1 the cellar wall, trip 2 the breach at the tunnel's end in the west arm, trip 3 the
// goblin's crawl hatch west of the Sewer Office. Within reach of the entrance the eyes close (VanceTrips).
//
// For everyone: Mr. Vance's live tally on the cellar wall, one stroke for every night he stayed awake (every game night,
// less the one night he slept after "Let them sleep"); from the morning after the last talk one stroke in red and the barn
// polaroid of 1971 below it; from the morning after "Wake them" the empty robes in the west arm.
internal static class VanceTripPath
{
    internal const string Landlord = "LANDLORD";
    internal const string BarnCaption = "1971";

    internal sealed class Entrance
    {
        public int Trip;
        public Vector3 Mark;   // the point on the surface the big LANDLORD sits on
        public Vector3 Normal; // the surface's outward normal there
        public Vector3 Stand;  // feet of a player standing at it
        public float Yaw;      // facing the mark
        public bool Probed;
    }

    // Trip 1: the cellar's west wall south of the mattress; 2: the brick breach of the tunnel in the west arm's cap; 3: the crawl
    // space door (6) of the goblin's hide building, the hatch nearest the Sewer Office's hallway; behind it is solid ground, so the
    // player stands in the tunnel west of it. Marks and normals are probed
    // against the real surface once the place is loaded (Probe); these are the starting guesses.
    internal static readonly Entrance[] Entrances =
    {
        new() { Trip = 1, Mark = new Vector3(-73.85f, -1.25f, 82.55f), Normal = Vector3.right, Stand = new Vector3(-72.85f, MotelCellar.CellarFloor, 82.55f), Yaw = 270f },
        new() { Trip = 2, Mark = new Vector3(-53.62f, -6.55f, 90.45f), Normal = Vector3.left, Stand = new Vector3(-54.7f, -7.5f, 90.45f), Yaw = 90f },
        new() { Trip = 3, Mark = new Vector3(38.97f, -8.4f, 75.28f), Normal = Vector3.left, Stand = new Vector3(37.95f, -9.0f, 75.28f), Yaw = 90f },
    };

    private const float Reach = 1.6f, NearEntrance = 5f, DecalEvery = .45f, DecalRange = 7f;
    private const int MaxDecals = 36;

    private sealed class Decal
    {
        public GameObject Go = null!;
        public float Born;
    }

    private static readonly List<Decal> Decals = new();
    private static GameObject? _entranceMark, _liveTally, _barn;
    private static int _markFor, _liveStrokes = -1, _liveRed = -1;
    private static float _nextDecal, _nextSlow;
    private static bool _wanted;
    private static GameObject? _robes;
    private static string _robesState = "none";
    private static int _decalsPlaced;

    /// <summary>Debug: the path shows without Vigil or night.</summary>
    internal static bool Force;

    internal static Entrance Of(int trip) => Entrances[Math.Max(1, Math.Min(3, trip)) - 1];

    // ---------------------------------------------------------------------------------------------------------------
    // Every frame
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Tick(bool wanted)
    {
        wanted |= Force && VanceTrips.Now == VanceTrips.Phase.Idle;
        if (wanted != _wanted)
        {
            _wanted = wanted;
            if (wanted) Mod.Log("Vance trips: the tally path shows, leading to entrance " + Target() + ".");
            else Clear("the path is no longer wanted");
        }
        if (Time.unscaledTime >= _nextSlow)
        {
            _nextSlow = Time.unscaledTime + 1f;
            SlowTick();
        }
        if (!wanted || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        int target = Target();
        if (target == 0) return;
        var entrance = Of(target);
        if (_entranceMark == null || _markFor != target) BuildEntranceMark(entrance);
        if (Time.unscaledTime >= _nextDecal)
        {
            _nextDecal = Time.unscaledTime + DecalEvery;
            PlaceDecal(entrance);
        }
        for (int i = Decals.Count - 1; i >= 0; i--)
        {
            if (Decals[i].Go != null) continue;
            Decals.RemoveAt(i);
        }
    }

    private static int Target() => Force && VanceTrips.PlannedEntrance() == 0 ? 1 : VanceTrips.PlannedEntrance();

    /// <summary>True when the local player stands within reach of the entrance the path leads to.</summary>
    internal static bool AtEntrance(out int entrance)
    {
        entrance = Target();
        if (entrance == 0 || !PlayerSingleton<PlayerMovement>.InstanceExists) return false;
        var e = Of(entrance);
        var feet = PlayerSingleton<PlayerMovement>.Instance.transform.position;
        var flat = new Vector3(feet.x - e.Mark.x, 0f, feet.z - e.Mark.z);
        return flat.magnitude < Reach && Mathf.Abs(feet.y - 1f - e.Stand.y) < 1.8f;
    }

    /// <summary>True while the local player stands within the given flat distance of any entrance.</summary>
    internal static bool Near(float distance)
    {
        if (!PlayerSingleton<PlayerMovement>.InstanceExists) return false;
        var feet = PlayerSingleton<PlayerMovement>.Instance.transform.position;
        foreach (var e in Entrances)
        {
            var flat = new Vector3(feet.x - e.Stand.x, 0f, feet.z - e.Stand.z);
            if (flat.magnitude < distance && Mathf.Abs(feet.y - 1f - e.Stand.y) < 3f) return true;
        }
        return false;
    }

    private static void SlowTick()
    {
        foreach (var e in Entrances)
            if (!e.Probed) Probe(e);
        LiveTally();
        Robes();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Entrances
    // ---------------------------------------------------------------------------------------------------------------

    // Finds the real surface behind the guessed mark: rays from the stand point towards the wall at three heights; the nearest
    // hit becomes the mark and its normal the facing. Runs until the place is loaded (the cellar may not be dug yet).
    private static void Probe(Entrance e)
    {
        if (!PlayerSingleton<PlayerMovement>.InstanceExists) return;
        var player = PlayerSingleton<PlayerMovement>.Instance.transform.position;
        if (Vector3.Distance(player, e.Mark) > 60f) return;
        var from = e.Mark + e.Normal * 1.2f;
        float best = float.MaxValue;
        RaycastHit chosen = default;
        foreach (float dy in new[] { -.3f, 0f, .3f })
        {
            if (!Physics.Raycast(from + Vector3.up * dy, -e.Normal, out RaycastHit hit, 2.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
            if (hit.distance < best)
            {
                best = hit.distance;
                chosen = hit;
            }
        }
        if (best == float.MaxValue)
        {
            VanceTripKit.WarnOnce("probe " + e.Trip, "Vance trips: no surface found behind entrance " + e.Trip + " at " + e.Mark + "; the guessed mark stays.");
            e.Probed = true;
            return;
        }
        var flatNormal = new Vector3(chosen.normal.x, 0f, chosen.normal.z);
        if (flatNormal.sqrMagnitude < .1f) flatNormal = e.Normal;
        flatNormal.Normalize();
        e.Mark = new Vector3(chosen.point.x, e.Mark.y, chosen.point.z);
        e.Normal = flatNormal;
        var stand = e.Mark + flatNormal * 1.0f;
        // A player may already stand there, and the top of the head is not the floor.
        int solid = Physics.DefaultRaycastLayers & ~LayerMask.GetMask("Player");
        if (Physics.Raycast(stand + Vector3.up * 1.2f, Vector3.down, out RaycastHit ground, 4f, solid, QueryTriggerInteraction.Ignore))
            stand.y = ground.point.y;
        else
        {
            stand.y = e.Stand.y;
            Mod.Log("Vance trips: no floor is loaded in front of entrance " + e.Trip + " yet; the known height " + stand.y + " stays.");
        }
        e.Stand = stand;
        e.Yaw = Quaternion.LookRotation(-flatNormal).eulerAngles.y;
        e.Probed = true;
        VanceJournal.Points["trip" + e.Trip] = e.Stand;
        Mod.Log("Vance trips: entrance " + e.Trip + " probed: mark " + e.Mark + ", normal " + e.Normal + ", stand " + e.Stand + ".");
        if (_markFor == e.Trip) Clear("the entrance moved after probing");
    }

    private static void BuildEntranceMark(Entrance e)
    {
        if (_entranceMark != null) Object.Destroy(_entranceMark);
        _markFor = e.Trip;
        _entranceMark = new GameObject("Based_TripEntrance_" + e.Trip);
        var t = _entranceMark.transform;
        var along = Vector3.Cross(Vector3.up, e.Normal).normalized;
        float slide = Room(e, along, out float lift);
        t.position = e.Mark + along * slide + e.Normal * (.04f + lift);
        t.rotation = Quaternion.LookRotation(e.Normal, Vector3.up);
        var glow = new Color(.62f, 1f, .55f);
        var words = VanceTripKit.Words(t, "Landlord", new Vector3(0f, .75f, 0f), Vector3.forward, Text.T(Landlord), 3.2f, glow, 3f);
        words.fontStyle = Il2CppTMPro.FontStyles.Bold;
        var tally = VanceTripKit.Cached("entrance-tally", () => VanceTripKit.Tally("entrance-tally", 40, 0, new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), 8, 1, 94));
        VanceTripKit.Panel(t, "Tally", new Vector3(0f, .05f, 0f), Vector3.forward, new Vector2(1.6f, .2f), VanceTripKit.Glow("tally-green", glow, 2.2f, tally));
        var light = VanceTripKit.Lamp(t, "Glow", new Vector3(0f, .4f, .5f), glow, 3f, .8f);
        light.renderMode = LightRenderMode.ForcePixel;
        Mod.Log("Vance trips: the entrance mark of trip " + e.Trip + " glows at " + e.Mark + ", moved " + slide.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m along the wall and " + lift.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m off it.");
    }

    // The word is about 1.9 m wide and flat, the walls are rough and end in corners: how far it moves along the wall to clear
    // a corner on one side, and how far off the wall so the bumps behind it stay behind.
    private static float Room(Entrance e, Vector3 along, out float lift)
    {
        const float half = 1f, off = .3f;
        var front = e.Mark + e.Normal * off + Vector3.up * .4f;
        float Free(Vector3 way) => Physics.Raycast(front, way, out RaycastHit side, half * 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? side.distance : half * 2f;
        float right = Free(along), left = Free(-along);
        float slide = 0f;
        if (right < half && left > half) slide = -Mathf.Min(half - right, left - half);
        else if (left < half && right > half) slide = Mathf.Min(half - left, right - half);
        lift = 0f;
        for (int i = -2; i <= 2; i++)
        foreach (float dy in new[] { 0f, .75f })
        {
            var from = e.Mark + along * (slide + i * half * .45f) + e.Normal * off + Vector3.up * dy;
            if (Physics.Raycast(from, -e.Normal, out RaycastHit hit, off, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                lift = Mathf.Max(lift, off - hit.distance);
        }
        return slide;
    }

    // One mark on a surface round the player, picked from rays that fan out towards the entrance; far from the entrance it
    // is a pointer, near it the walls fill up.
    private static void PlaceDecal(Entrance e)
    {
        var camera = PlayerSingleton<PlayerCamera>.Instance.transform;
        var origin = camera.position;
        var toward = e.Mark - origin;
        toward.y = 0f;
        if (toward.magnitude < NearEntrance * .4f) return;
        toward.Normalize();
        var rng = new System.Random(_decalsPlaced * 7919 + 11);
        float yaw = ((float)rng.NextDouble() - .5f) * 110f;
        float pitch = ((float)rng.NextDouble() - .35f) * 50f;
        var direction = Quaternion.AngleAxis(yaw, Vector3.up) * toward;
        direction = Quaternion.AngleAxis(pitch, Vector3.Cross(direction, Vector3.up)) * direction;
        if (!Physics.Raycast(origin, direction, out RaycastHit hit, DecalRange, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return;
        if (hit.distance < 1.2f || hit.collider.GetComponentInParent<Player>() != null) return;
        if (hit.rigidbody != null && !hit.rigidbody.isKinematic) return;
        _decalsPlaced++;
        if (Decals.Count >= MaxDecals)
        {
            var oldest = Decals[0];
            if (oldest.Go != null) Object.Destroy(oldest.Go);
            Decals.RemoveAt(0);
        }
        var go = new GameObject("Based_TripTally");
        go.transform.position = hit.point + hit.normal * .02f;
        var up = Mathf.Abs(hit.normal.y) > .8f ? Vector3.ProjectOnPlane(toward, hit.normal).normalized : Vector3.up;
        go.transform.rotation = Quaternion.LookRotation(hit.normal, up);
        var glow = new Color(.55f, 1f, .5f);
        if (rng.Next(5) == 0)
        {
            VanceTripKit.Words(go.transform, "Landlord", Vector3.zero, Vector3.forward, Text.T(Landlord), 1.4f, glow, 1.6f);
        }
        else
        {
            int strokes = 1 + rng.Next(5);
            var tex = VanceTripKit.Cached("tally-" + strokes, () => VanceTripKit.Tally("tally-" + strokes, strokes, 0, new Color32(255, 255, 255, 255), new Color32(255, 255, 255, 255), 1, 1, strokes * 13));
            float size = .32f + (float)rng.NextDouble() * .2f;
            var panel = VanceTripKit.Panel(go.transform, "Strokes", Vector3.zero, Vector3.forward, new Vector2(size, size), VanceTripKit.Glow("tally-green-" + strokes, glow, 2.2f, tex));
            panel.transform.localRotation *= Quaternion.Euler(0f, 0f, ((float)rng.NextDouble() - .5f) * 14f);
        }
        Decals.Add(new Decal { Go = go, Born = Time.time });
    }

    /// <summary>Removes the tripping player's marks (the path ends or the trip began).</summary>
    internal static void Clear(string why)
    {
        int count = Decals.Count + (_entranceMark != null ? 1 : 0);
        foreach (var d in Decals)
            if (d.Go != null) Object.Destroy(d.Go);
        Decals.Clear();
        if (_entranceMark != null) Object.Destroy(_entranceMark);
        _entranceMark = null;
        _markFor = 0;
        if (count > 0) Mod.Log("Vance trips: the tally path is wiped (" + count + " marks, " + why + ").");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Mr. Vance's live tally, the barn polaroid and the empty robes (everyone)
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The strokes on his wall: one per game night, less the night he slept; the red one counts on top.</summary>
    internal static int Strokes => Math.Max(0, VanceStory.Day) - (VanceStory.Has(VanceStory.Milestone.Trip3) && VanceStory.Chosen == VanceStory.Choice.LetThemSleep && !VanceStory.Asleep ? 1 : 0);

    private static void LiveTally()
    {
        bool cellar = VanceStory.RentTold && MotelCellarLiner.HasTally;
        if (!cellar || !PlayerSingleton<PlayerMovement>.InstanceExists || Vector3.Distance(PlayerSingleton<PlayerMovement>.Instance.transform.position, Entrances[0].Mark) > 40f)
        {
            if (_liveTally != null) DropLive("the cellar is far or not dug");
            return;
        }
        int strokes = Strokes;
        int red = VanceStory.Has(VanceStory.Milestone.BarnPolaroid) ? 1 : 0;
        if (_liveTally != null && strokes == _liveStrokes && red == _liveRed) return;
        DropLive("the count changed");
        var e = Entrances[0];
        if (!e.Probed) return;
        _liveTally = new GameObject("Based_VanceLiveTally");
        var t = _liveTally.transform;
        t.position = e.Mark + e.Normal * .025f + Vector3.down * .55f;
        t.rotation = Quaternion.LookRotation(e.Normal, Vector3.up);
        // 12 groups of five per row, up to 8 rows: 480 nights; past that the wall is full and the newest rows wrap over.
        int shown = Math.Min(strokes, 475) + red;
        var tex = VanceTripKit.Tally("live-" + strokes + "-" + red, shown, red, new Color32(214, 206, 186, 255), new Color32(150, 18, 14, 255), 12, 8, 1994);
        var material = new Material(VanceTripKit.Mat("live-tally-base", Color.white));
        material.name = "Based_Trip_LiveTally";
        material.SetTexture("_BaseMap", tex);
        material.SetFloat("_AlphaClip", 1f);
        material.SetFloat("_Cutoff", .5f);
        material.EnableKeyword("_ALPHATEST_ON");
        // Scratched pale into the dirt: a faint glow of their own keeps the strokes readable in the dark cellar.
        material.SetTexture("_EmissionMap", tex);
        material.SetColor("_EmissionColor", new Color(.32f, .3f, .27f));
        material.EnableKeyword("_EMISSION");
        VanceTripKit.Panel(t, "Strokes", Vector3.zero, Vector3.forward, new Vector2(1.5f, 1.0f), material);
        _liveStrokes = strokes;
        _liveRed = red;
        if (red > 0)
        {
            _barn = new GameObject("Based_VanceBarnPolaroid");
            _barn.transform.SetParent(t, false);
            _barn.transform.localPosition = new Vector3(.55f, -.72f, .005f);
            _barn.transform.localRotation = Quaternion.Euler(0f, 0f, -6f);
            var photo = VanceTripKit.Cached("barn", () => VanceTripKit.Polaroid("barn", VanceTripKit.Barn));
            VanceTripKit.Panel(_barn.transform, "Photo", Vector3.zero, Vector3.forward, new Vector2(.09f * 1.6f, .107f * 1.6f), VanceTripKit.Mat("barn-photo", Color.white, .2f, photo));
            var caption = VanceTripKit.Words(_barn.transform, "Year", new Vector3(0f, -.06f * 1.6f, .002f), Vector3.forward, BarnCaption, .32f, new Color(.18f, .12f, .1f), .2f);
            caption.fontStyle = Il2CppTMPro.FontStyles.Italic;
        }
        Mod.Log("Vance trips: Mr. Vance's live tally shows " + strokes + " strokes" + (red > 0 ? " and one in red, with the barn polaroid of 1971" : "") + ".");
    }

    private static void DropLive(string why)
    {
        if (_liveTally == null) return;
        Object.Destroy(_liveTally);
        _liveTally = null;
        _barn = null;
        _liveStrokes = _liveRed = -1;
        Mod.Log("Vance trips: the live tally is taken down (" + why + ").");
    }

    // The robes the congregation left when it went up the pipes: from the morning after "Wake them", in the west arm.
    private static readonly Vector3[] RobeSpots =
    {
        new(-52.4f, -7.5f, 91.1f), new(-51.2f, -7.5f, 92.0f), new(-50.1f, -7.5f, 91.3f), new(-48.8f, -7.5f, 91.9f),
        new(-47.6f, -7.5f, 91.2f), new(-46.3f, -7.5f, 91.8f), new(-45.0f, -7.5f, 91.4f)
    };

    private static void Robes()
    {
        int day = Mod.Engine.GetFact(VanceTrips.KeyRobesDay).Value;
        bool due = VanceStory.Chosen == VanceStory.Choice.WakeThem && day > 0 && VanceStory.Day > day;
        bool near = PlayerSingleton<PlayerMovement>.InstanceExists && Vector3.Distance(PlayerSingleton<PlayerMovement>.Instance.transform.position, RobeSpots[3]) < 80f;
        if (due && near && _robes == null) BuildRobes();
        else if ((!due || !near) && _robes != null)
        {
            Object.Destroy(_robes);
            _robes = null;
            _robesState = due ? "far" : "not due";
        }
    }

    private static void BuildRobes()
    {
        _robes = new GameObject("Based_VanceEmptyRobes");
        var cloth = VanceTripKit.Mat("robe-cloth", Color.white, .05f, VanceTripKit.Cached("robe", () => VanceTripKit.Speckle("robe", new Color(.32f, .07f, .06f), new Color(.18f, .04f, .04f), .09f, 71)));
        var rope = VanceTripKit.Mat("robe-rope", new Color(.55f, .47f, .32f), .05f);
        int placed = 0;
        for (int i = 0; i < RobeSpots.Length; i++)
        {
            var at = RobeSpots[i];
            if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out RaycastHit ground, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) at.y = ground.point.y;
            var pile = new GameObject("Robe " + i);
            pile.transform.SetParent(_robes.transform, false);
            pile.transform.position = at;
            pile.transform.rotation = Quaternion.Euler(0f, i * 53f, 0f);
            // A robe collapsed where its wearer stood: a flat heap, the hood fallen to one side, the cord across.
            if (VanceTripKit.Part("33_robes", i % 2 == 0 ? "robe_a" : "robe_b", pile.transform, Vector3.zero, Quaternion.identity) != null)
            {
                placed++;
                continue;
            }
            VanceTripKit.Box(pile.transform, "Heap", new Vector3(0f, .05f, 0f), new Vector3(.75f, .1f, .55f), cloth, false, Quaternion.Euler(0f, 0f, 3f));
            var hood = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(hood.GetComponent<Collider>());
            hood.transform.SetParent(pile.transform, false);
            hood.transform.localPosition = new Vector3(.38f, .07f, .12f);
            hood.transform.localScale = new Vector3(.34f, .12f, .3f);
            hood.GetComponent<MeshRenderer>().sharedMaterial = cloth;
            VanceTripKit.Box(pile.transform, "Cord", new Vector3(-.05f, .105f, 0f), new Vector3(.9f, .02f, .03f), rope, false, Quaternion.Euler(0f, 25f, 0f));
            placed++;
        }
        // The candles they carried still burn between the robes; without them the arm is too dark to see what lies there.
        RobeCandles(new Vector3(-50.6f, -7.5f, 92.5f), 35f);
        RobeCandles(new Vector3(-46.9f, -7.5f, 90.8f), 200f);
        _robesState = placed + " robes";
        Mod.Log("Vance trips: " + placed + " empty robes lie in the west arm (the congregation woke).");
    }

    private static void RobeCandles(Vector3 at, float yaw)
    {
        if (Physics.Raycast(at + Vector3.up * 1.5f, Vector3.down, out RaycastHit ground, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) at.y = ground.point.y;
        if (VanceTripKit.Model("23_candles", _robes!.transform, at, Quaternion.Euler(0f, yaw, 0f), 1.3f) == null)
        {
            Mod.Warn("Vance trips: the candle model is missing; the empty robes stay dark.");
            return;
        }
        VanceTripKit.Lamp(_robes.transform, "RobeCandles", at + Vector3.up * .6f, new Color(1f, .66f, .34f), 5f, 1.8f);
    }

    internal static void Refresh(string why)
    {
        DropLive(why);
        if (_robes != null) Object.Destroy(_robes);
        _robes = null;
    }

    internal static void Reset()
    {
        Clear("scene change");
        _liveTally = null;
        _barn = null;
        _robes = null;
        _liveStrokes = _liveRed = -1;
        _wanted = false;
        foreach (var e in Entrances) e.Probed = false;
    }

    internal static string Describe() =>
        "path: " + (_wanted ? "showing" : "off") + (Force ? " (forced)" : "") + ", target " + Target() + ", " + Decals.Count + " marks (" + _decalsPlaced + " placed), entrance mark " + (_entranceMark != null ? "trip " + _markFor : "none")
        + ", live tally " + (_liveTally != null ? _liveStrokes + "+" + _liveRed : "none") + ", robes " + _robesState
        + ", entrances " + string.Join(" ", Entrances.Select(e => e.Trip + (e.Probed ? "@" + e.Stand.ToString("F1") : "?")));
}
