using System.Globalization;
using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Doors;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The scratched marks of the trips: Mr. Vance's own strokes, arrows and LANDLORD (Art/vance-marks). A mark that leads to
// something the player has not seen glows green; one that only leads back to something they know, or that they have walked
// past, is dried dark red and scraped out.
internal static class VanceMarks
{
    internal static readonly string[] Tallies = { "tally-3", "tally-4", "tally-5" };
    internal static readonly string[] Arrows = { "arrow-a", "arrow-b" };
    internal const string Word = "landlord", Block = "block";

    internal static readonly Color Fresh = new(.55f, 1f, .5f), Dried = new(.42f, .035f, .02f);

    /// <summary>The material of a mark, fresh, dried or only glimmering; plain colour when its picture is missing.</summary>
    internal static Material Of(string mark, bool seen, bool faint = false)
    {
        string name = "mark-" + mark + (seen ? "-x" : "");
        var map = VanceTripKit.Cached(name, () => VanceQuestItems.Png("labels." + name, FilterMode.Trilinear) ?? Texture2D.whiteTexture);
        var material = faint && !seen ? VanceTripKit.Glow(name + "-faint", Fresh * .45f, .35f, map) : VanceTripKit.Glow(name, seen ? Dried : Fresh, seen ? .55f : 2.2f, map);
        // The strokes are thin: a low threshold keeps them whole when a far mark is drawn from a small mip.
        material.SetFloat("_Cutoff", .22f);
        return material;
    }

    /// <summary>A mark on a surface, in the parent's space; up is the picture's top.</summary>
    internal static MeshRenderer Put(Transform parent, string mark, bool seen, Vector3 at, Vector3 normal, Vector3 up, float height, float roll = 0f)
    {
        float width = mark is Word or Block ? height * 4f : height;
        var go = VanceTripKit.Panel(parent, "Mark " + mark, at, normal, new Vector2(width, height), Of(mark, seen));
        go.transform.localRotation = Quaternion.LookRotation(-normal, up) * Quaternion.Euler(0f, 0f, roll);
        return go.GetComponent<MeshRenderer>();
    }
}

// The way to a trip's entrance, scratched into the world before the player walks it: the walkable route from where they
// stand to the entrance, with a mark every few steps on the walls beside it and arrows on the ground.
//
// The route runs over the game's walking map. Mr. Vance's tunnel has none, so it is a fixed line that joins the cellar and
// the sewer's west arm. A mark the player has passed dries; walking off the route lays a new one from there.
internal static class VanceTripTrail
{
    private const float FloorEvery = 3f, WallReach = 5f, OffRoute = 9f, OffSeconds = 2.5f, MaxLength = 420f, FaintLength = 14f;
    private const int PerFrame = 6, MaxMarks = 260;

    private sealed class Mark
    {
        public MeshRenderer Face = null!;
        public string Kind = "";
        public float At; // metres along the route
        public bool Seen;
        public float LitAt; // when it catches
        public Vector3 Size;
        public bool Lit, Settled;
    }

    private static readonly List<Mark> Marks = new();
    private static List<Vector3> _route = new();
    private static List<float> _along = new();
    private static GameObject? _root;
    private static int _target, _step;
    private static bool _seen, _laying, _guess, _faint, _kindles;
    private static float _next, _progress, _offSince, _nextLook, _retryAt, _laidAt;
    private static System.Random _rng = new(1);

    internal static int Count => Marks.Count;
    private static float Length => _along.Count == 0 ? 0f : _along[^1];
    private static float LaidLength => Mathf.Min(Length, _faint ? FaintLength : MaxLength);

    /// <summary>When the last mark of the way has caught; now or earlier when it stands already.</summary>
    internal static float KindledAt => _kindles ? _laidAt + CatchDelay(LaidLength) + .3f : 0f;

    // The near marks catch at a running pace, the far ones nobody watches much faster.
    private static float CatchDelay(float s) => .2f + Mathf.Min(s, 25f) / 5f + Mathf.Max(0f, s - 25f) / 90f;

    // The tunnel's middle line from the cellar to the west arm (Art/SecretD/tunnel/BRIEF.md: the route's points from the
    // cellar's hole), its floor falling evenly along the stair.
    private static readonly Vector3[] Tunnel = MakeTunnel();

    private static Vector3[] MakeTunnel()
    {
        const float stairFrom = 1.57f, stairTo = 14.46f, fall = 5.1f;
        var plan = new[]
        {
            (0f, -.07f, 0f), (1.2f, 1.13f, 0f), (2.4f, 2.32f, .11f), (3.6f, 3.43f, .56f), (4.8f, 4.48f, 1.14f), (6f, 5.57f, 1.65f), (7.2f, 6.66f, 2.14f),
            (8.4f, 7.67f, 2.79f), (9.6f, 8.50f, 3.65f), (10.8f, 9.20f, 4.62f), (12f, 9.98f, 5.53f), (13.2f, 10.98f, 6.20f), (14.4f, 12.14f, 6.45f), (15.1f, 12.9f, 6.45f)
        };
        var points = new List<Vector3> { new(-69.6f, MotelCellar.CellarFloor, 84f) };
        foreach (var (s, x, z) in plan)
            points.Add(new Vector3(MotelTunnel.Origin.x + x, MotelTunnel.Origin.y - fall * Mathf.Clamp01((s - stairFrom) / (stairTo - stairFrom)), MotelTunnel.Origin.z + z));
        points.Add(new Vector3(-52.2f, -7.5f, 90.45f)); // through the breach, in the west arm
        return points.ToArray();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The route
    // ---------------------------------------------------------------------------------------------------------------

    private static float Measure(List<Vector3>? path)
    {
        if (path == null) return float.MaxValue;
        float sum = 0f;
        for (int i = 1; i < path.Count; i++) sum += Vector3.Distance(path[i - 1], path[i]);
        return sum;
    }

    /// <summary>The walking map's way between two points, or null when it does not join them.</summary>
    internal static List<Vector3>? Walk(Vector3 from, Vector3 to, out string why)
    {
        why = "";
        foreach (string agent in new[] { "Humanoid", "Employee" })
        {
            var filter = new NavMeshQueryFilter { agentTypeID = NavMeshUtility.GetNavMeshAgentID(agent), areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(from, out NavMeshHit a, 3f, filter)) { why += agent + ": no map at the start; "; continue; }
            if (!NavMesh.SamplePosition(to, out NavMeshHit b, 3f, filter)) { why += agent + ": no map at the end; "; continue; }
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(a.position, b.position, filter, path) || path.status != NavMeshPathStatus.PathComplete)
            {
                why += agent + ": " + path.status + "; ";
                continue;
            }
            var points = new List<Vector3> { from };
            foreach (var corner in path.corners) points.Add(corner);
            points.Add(to);
            return points;
        }
        return null;
    }

    /// <summary>The shortest way on foot, over the walking map and through Mr. Vance's tunnel once it is dug.</summary>
    internal static List<Vector3>? Route(Vector3 from, Vector3 to, out string how)
    {
        var best = Walk(from, to, out string why);
        how = best != null ? "walking map" : "";
        if (MotelTunnel.Finished() >= 3)
        {
            int last = VanceStory.Has(VanceStory.Milestone.Breach) ? Tunnel.Length - 1 : Tunnel.Length - 2;
            foreach (var (startLeg, i) in Joins(from, last))
            foreach (var (endLeg, k) in Joins(to, last))
            {
                var path = new List<Vector3>(startLeg);
                for (int n = i; ; n += Math.Sign(k - i))
                {
                    path.Add(Tunnel[n]);
                    if (n == k) break;
                }
                for (int n = endLeg.Count - 1; n >= 0; n--) path.Add(endLeg[n]);
                if (Measure(path) >= Measure(best)) continue;
                best = path;
                how = "through the tunnel";
            }
        }
        if (best == null) how = why;
        return best;
    }

    // The ways from a point onto the tunnel's line: its nearest point from inside, or its two ends over the walking map.
    private static List<(List<Vector3> Leg, int Index)> Joins(Vector3 at, int last)
    {
        var joins = new List<(List<Vector3>, int)>();
        if (MotelTunnel.Zone.Contains(at + Vector3.up * .3f))
        {
            int nearest = 0;
            for (int i = 1; i <= last; i++)
                if (Vector3.Distance(Tunnel[i], at) < Vector3.Distance(Tunnel[nearest], at)) nearest = i;
            joins.Add((new List<Vector3> { at }, nearest));
            return joins;
        }
        var top = Walk(at, Tunnel[0], out _);
        if (top != null) joins.Add((top, 0));
        if (last == Tunnel.Length - 1)
        {
            var bottom = Walk(at, Tunnel[last], out _);
            if (bottom != null) joins.Add((bottom, last));
        }
        return joins;
    }

    private static Vector3 PointAt(float s, out Vector3 way)
    {
        int i = 1;
        while (i < _along.Count - 1 && _along[i] < s) i++;
        var a = _route[i - 1];
        var b = _route[i];
        float span = Mathf.Max(.0001f, _along[i] - _along[i - 1]);
        way = b - a;
        way.y = 0f;
        way = way.sqrMagnitude > .0001f ? way.normalized : Vector3.forward;
        return Vector3.Lerp(a, b, (s - _along[i - 1]) / span);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Laying and drying
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Keeps the trail to an entrance laid from the player's feet; seen marks lead to a trip they know.</summary>
    internal static void Tick(int target, Vector3 goal, bool seen, bool faint, Vector3 feet)
    {
        if (_root == null || target != _target || seen != _seen || faint != _faint)
        {
            if (Time.unscaledTime < _retryAt && faint == _faint) return;
            bool opens = _root == null || faint != _faint;
            _faint = faint;
            Lay(target, goal, seen, feet, opens ? "the path opens" : "the way changed", kindle: opens && !faint);
        }
        Kindle();
        if (_laying) for (int i = 0; i < PerFrame && _laying; i++) Next();
        if (Time.unscaledTime < _nextLook || _route.Count < 2) return;
        _nextLook = Time.unscaledTime + .2f;

        float nearest = float.MaxValue, at = 0f;
        for (float s = 0f; s <= Length; s += .75f)
        {
            float d = Vector3.Distance(PointAt(s, out _), feet);
            if (d >= nearest) continue;
            nearest = d;
            at = s;
        }
        if (nearest < 4f && at > _progress)
        {
            _progress = at;
            foreach (var mark in Marks)
            {
                if (mark.Seen || mark.At > _progress - 1.5f || mark.Face == null) continue;
                mark.Seen = true;
                mark.Face.sharedMaterial = VanceMarks.Of(mark.Kind, true);
            }
        }
        bool off = nearest > OffRoute || (_guess && (nearest > 4f || _progress > Length - 3f));
        if (!off) _offSince = 0f;
        else if (_offSince <= 0f) _offSince = Time.unscaledTime;
        else if (Time.unscaledTime - _offSince > OffSeconds) Lay(target, goal, seen, feet, "the player is " + nearest.ToString("0", CultureInfo.InvariantCulture) + " m off the way");
        // Glimmering, only the next stretch shows; it grows on as the player walks it.
        if (_faint && !_laying && _progress > FaintLength * .6f && Length > FaintLength) Lay(target, goal, seen, feet, "the glimmer moves on");
    }

    // Lights the marks whose time has come, each with a scratch and a jump in size, and lets the glimmering ones beat.
    private static void Kindle()
    {
        foreach (var mark in Marks)
        {
            if (mark.Settled || mark.Face == null) continue;
            if (!mark.Lit)
            {
                if (Time.unscaledTime < mark.LitAt) continue;
                mark.Lit = true;
                mark.Face.enabled = true;
                if (mark.At < 25f) VanceJuiceMoments.MarkLit(mark.Face.transform.position, mark.At / 25f);
            }
            float t = (Time.unscaledTime - mark.LitAt) / .35f;
            float size = 1f + .9f * Mathf.Pow(1f - Mathf.Clamp01(t), 2f);
            if (_faint) size += .12f * VanceFeeding.Beat;
            else mark.Settled = t >= 1f;
            mark.Face.transform.localScale = mark.Size * size;
        }
    }

    private static void Lay(int target, Vector3 goal, bool seen, Vector3 feet, string why, bool kindle = false)
    {
        Clear();
        _kindles = kindle;
        _laidAt = Time.unscaledTime;
        _target = target;
        _seen = seen;
        _offSince = 0f;
        var route = Route(feet, goal, out string how);
        _guess = route == null;
        if (route == null)
        {
            // No way on foot is known from here: point at the entrance over the next metres and try again as they move.
            var toward = Vector3.ClampMagnitude(goal - feet, 14f);
            route = new List<Vector3> { feet, feet + new Vector3(toward.x, 0f, toward.z) };
            VanceTripKit.WarnOnce("trail " + target + " " + Vector3Int.RoundToInt(feet / 20f), "Vance trips: no way on foot from " + feet.ToString("F1") + " to entrance " + target + " (" + how + "); the marks point straight at it.");
            how = "straight, no way known";
        }
        _route = new List<Vector3>();
        _along = new List<float>();
        float sum = 0f;
        foreach (var p in route)
        {
            if (_route.Count > 0)
            {
                float step = Vector3.Distance(_route[^1], p);
                if (step < .05f) continue;
                sum += step;
            }
            _route.Add(p);
            _along.Add(sum);
        }
        if (_route.Count < 2)
        {
            Mod.Log("Vance trips: no trail to entrance " + target + " (" + why + "): the player stands on it.");
            _route.Clear();
            _along.Clear();
            _retryAt = Time.unscaledTime + 3f;
            return;
        }
        _root = new GameObject("Based_TripTrail");
        _rng = new System.Random(target * 7919 + (int)sum);
        _next = 1.6f;
        _step = 0;
        _progress = 0f;
        _laying = true;
        Mod.Log("Vance trips: the trail to entrance " + target + " is laid ahead: " + sum.ToString("0", CultureInfo.InvariantCulture) + " m " + how + ", " + (seen ? "dried (a trip they know)" : "fresh (not seen yet)") + " (" + why + ").");
    }

    // The next mark along the route: every third on the ground as an arrow, the others on the wall beside it when there is one.
    private static void Next()
    {
        float end = LaidLength;
        if (_next >= end || Marks.Count >= MaxMarks)
        {
            _laying = false;
            Mod.Log("Vance trips: the trail stands with " + Marks.Count + " marks (" + Marks.Count(m => m.Kind.StartsWith("arrow", StringComparison.Ordinal)) + " arrows, " + Marks.Count(m => m.Kind == VanceMarks.Word) + " LANDLORD).");
            return;
        }
        float s = _next;
        var at = PointAt(s, out var way);
        // The closer the entrance, the denser the scratching; a long way is spread so it still reaches the end.
        float left = Length - s;
        _next += left < 9f ? .8f : Mathf.Max(FloorEvery * .55f, end / (MaxMarks * .8f)) * (.85f + (float)_rng.NextDouble() * .3f);
        int step = _step++;
        bool arrow = step % 3 == 0;
        bool word = step % 9 == 4;
        if (!arrow && OnWall(at, way, s, word)) return;
        OnGround(at, way, s, word ? VanceMarks.Word : VanceMarks.Arrows[_rng.Next(VanceMarks.Arrows.Length)]);
    }

    private static bool OnWall(Vector3 at, Vector3 way, float s, bool word)
    {
        var eye = at + Vector3.up * (1.15f + (float)_rng.NextDouble() * .55f);
        int first = _rng.Next(2) == 0 ? 1 : -1;
        foreach (int side in new[] { first, -first })
        {
            // Slightly ahead of square, so the player sees the mark before they are beside it.
            var look = Quaternion.AngleAxis(side * 70f, Vector3.up) * way;
            if (!Surface(eye, look, WallReach, out var hit) || Mathf.Abs(hit.normal.y) > .45f) continue;
            var normal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
            var along = Vector3.Cross(Vector3.up, normal);
            string kind = VanceMarks.Tallies[_rng.Next(VanceMarks.Tallies.Length)];
            float height = .34f + (float)_rng.NextDouble() * .2f;
            if (word && Flat(hit.point, normal, along, .75f))
            {
                kind = VanceMarks.Word;
                height = .36f;
            }
            else if (!Flat(hit.point, normal, along, height * .45f)) continue;
            Add(kind, s, hit.point + normal * .025f, normal, Vector3.up, height, ((float)_rng.NextDouble() - .5f) * 14f);
            return true;
        }
        return false;
    }

    // Whether the wall runs on to both sides of a point without a corner, a gap or a step.
    private static bool Flat(Vector3 point, Vector3 normal, Vector3 along, float half)
    {
        foreach (int side in new[] { 1, -1 })
        {
            var from = point + normal * .3f + along * side * half;
            if (!Surface(from, -normal, .5f, out var hit) || Mathf.Abs(hit.distance - .3f) > .06f) return false;
        }
        return true;
    }

    private static void OnGround(Vector3 at, Vector3 way, float s, string kind)
    {
        var from = at + Vector3.up * 1.2f;
        if (!Surface(from, Vector3.down, 3f, out var hit) || hit.normal.y < .6f) return;
        var (point, normal) = (hit.point, hit.normal);
        // The sewer's channel is under water nobody sees through: there the mark floats on it.
        if (Physics.Raycast(from, Vector3.down, out var water, hit.distance, LayerMask.GetMask("Water"), QueryTriggerInteraction.Collide) && water.normal.y > .6f)
            (point, normal) = (water.point, water.normal);
        var up = Vector3.ProjectOnPlane(way, normal).normalized;
        float height = kind == VanceMarks.Word ? .42f : .62f;
        Add(kind, s, point + normal * .03f, normal, up, height, ((float)_rng.NextDouble() - .5f) * 10f);
    }

    private static bool Surface(Vector3 from, Vector3 way, float range, out RaycastHit hit)
    {
        if (!Physics.Raycast(from, way, out hit, range, Physics.DefaultRaycastLayers & ~LayerMask.GetMask("Player", "NPC", "Vehicle"), QueryTriggerInteraction.Ignore)) return false;
        if (hit.rigidbody != null && !hit.rigidbody.isKinematic) return false;
        // A door leaf swings away from under its mark.
        return hit.collider.GetComponentInParent<DoorController>() == null && hit.collider.GetComponentInParent<Player>() == null;
    }

    private static void Add(string kind, float s, Vector3 at, Vector3 normal, Vector3 up, float height, float roll)
    {
        var face = VanceMarks.Put(_root!.transform, kind, _seen, at, normal, up, height, roll);
        if (_faint) face.sharedMaterial = VanceMarks.Of(kind, _seen, faint: true);
        face.enabled = !_kindles;
        Marks.Add(new Mark
        {
            Face = face, Kind = kind, At = s, Seen = _seen, Size = face.transform.localScale,
            Lit = !_kindles, LitAt = _kindles ? _laidAt + CatchDelay(s) : 0f, Settled = !_kindles && !_faint
        });
    }

    internal static void Clear()
    {
        if (_root != null) Object.Destroy(_root);
        _root = null;
        Marks.Clear();
        _route.Clear();
        _along.Clear();
        _laying = false;
        _target = 0;
        _progress = 0f;
    }

    internal static string Describe() => _root == null
        ? "no trail"
        : "trail to entrance " + _target + (_seen ? " dried" : " fresh") + ": " + Marks.Count + " marks over " + Length.ToString("0", CultureInfo.InvariantCulture) + " m, walked " + _progress.ToString("0", CultureInfo.InvariantCulture)
          + " m, " + Marks.Count(m => m.Seen) + " dried" + (_guess ? ", straight (no way known)" : "") + (_laying ? ", still laying" : "");

#if DEBUG
    /// <summary>Console: the way between two points with its corners, to see where the walking map joins.</summary>
    internal static string DebugRoute(Vector3 from, Vector3 to)
    {
        var route = Route(from, to, out string how);
        if (route == null) return "trip route: none from " + from + " to " + to + " (" + how + ")";
        return "trip route: " + Measure(route).ToString("0.0", CultureInfo.InvariantCulture) + " m " + how + ", " + route.Count + " points: " + string.Join(" ", route.Select(p => p.ToString("F1")));
    }

    /// <summary>Console: puts the player on the trail, this many metres along it, looking down the way.</summary>
    internal static string DebugWalk(float s)
    {
        if (_route.Count < 2) return "trip walk: no trail";
        s = Mathf.Clamp(s, 0f, Length);
        var at = PointAt(s, out var way);
        // The route starts with the short step onto the walking map, which can point anywhere: look at where it goes on.
        var ahead = PointAt(Mathf.Min(Length, s + 4f), out _) - at;
        ahead.y = 0f;
        if (ahead.sqrMagnitude > .25f) way = ahead;
        VanceTripWorld.Put(at + Vector3.up * .1f, Quaternion.LookRotation(way).eulerAngles.y);
        return "trip walk: " + s + " of " + Length.ToString("0", CultureInfo.InvariantCulture) + " m at " + at.ToString("F1");
    }
#endif
}
