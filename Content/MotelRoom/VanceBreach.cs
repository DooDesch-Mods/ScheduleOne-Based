using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The last bricks of 1994. When the third stretch of the tunnel stands, the hole into the sewer is still closed by loose
// bricks; the first player who comes near sees them struck three times from nowhere and then come down. The host records
// it (Milestone.Breach) and the bricks fall for everyone; from then on the hole is simply open. The wall is this peer's
// own scenery, and it opens here even when the host cannot be asked, so it never locks anyone in.
internal static class VanceBreach
{
    private const float South = 89.75f, North = 91.15f, Bottom = -7.5f, Top = -5.6f, West = -53.62f, East = -53.5f;
    private const float Reach = 4.6f, SeenFrom = 30f;
    private static readonly Vector3 Middle = new((West + East) / 2f, (Bottom + Top) / 2f, (South + North) / 2f);

    // The blows, and when the bricks give after the first of them.
    private static readonly (float At, float Power)[] Blows = { (0f, .6f), (.55f, .8f), (1f, 1f) };
    private const float Falls = 1.35f;

    private static GameObject? _wall;
    private static readonly List<Transform> Bricks = new();
    private static readonly List<Transform> Beds = new();
    private static readonly List<Vector3> Places = new();
    private static float _struckAt = -1f, _nextLook;
    private static int _blow;
    private static bool _down;
    private static string _state = "no wall";

    internal static void Tick(bool tunnelStands)
    {
        if (_struckAt >= 0f) { Strike(); return; }
        if (Time.unscaledTime < _nextLook) return;
        _nextLook = Time.unscaledTime + (_wall != null ? .1f : 1f);
        bool open = _down || VanceStory.Has(VanceStory.Milestone.Breach);
        if (!tunnelStands || open && _wall == null)
        {
            if (_wall != null) Clear("the tunnel does not reach the bricks now");
            else if (open) _state = "open";
            return;
        }
        var player = Player.Local;
        if (player == null) return;
        if (_wall == null)
        {
            if (Vector3.Distance(player.transform.position, Middle) < SeenFrom) Build();
            return;
        }
        // Recorded by the host while the wall still stands here: another player brought it down.
        if (open) Begin("another player came first");
        else if (Vector3.Distance(player.transform.position, Middle) < Reach) Begin("the player came near");
    }

    // Courses of single bricks laid half over half, a little crooked: nobody mixed the mortar well in 1994. The bricks are
    // models with a map of their own on every side, so they look the same in the wall, pushed out of it and on the floor.
    private const float Course = .076f;
    private const int PerCourse = 6, Wholes = 6, Halves = 2;

    private static void Build()
    {
        var rng = new System.Random(1994);
        _wall = new GameObject("Based_VanceLastBricks");
        Bricks.Clear();
        Beds.Clear();
        int courses = Mathf.RoundToInt((Top - Bottom) / Course);
        float height = (Top - Bottom) / courses, pitch = (North - South) / PerCourse;
        for (int course = 0; course < courses; course++)
        {
            float y = Bottom + (course + .5f) * height;
            if (course % 2 == 0)
            {
                for (int i = 0; i < PerCourse; i++) Lay(rng, y, South + (i + .5f) * pitch, false);
                continue;
            }
            Lay(rng, y, South + pitch * .25f, true);
            for (int i = 1; i < PerCourse; i++) Lay(rng, y, South + i * pitch, false);
            Lay(rng, y, North - pitch * .25f, true);
        }
        if (Bricks.Count == 0) Mod.Warn("Vance breach: the brick models are missing; the hole stays open to the eye and closed to the feet.");
        VanceTripKit.Blocker(_wall.transform, "Closed", Middle, new Vector3(.3f, Top - Bottom, North - South));
        Places.Clear();
        foreach (var brick in Bricks) Places.Add(brick.position);
        _state = "stands with " + Bricks.Count + " bricks";
        Mod.Log("Vance breach: the last bricks stand in the hole (" + Bricks.Count + ").");
    }

    private static void Lay(System.Random rng, float y, float z, bool half)
    {
        string name = half ? "tunnel_lastbrick_half_" + (1 + rng.Next(Halves)) : "tunnel_lastbrick_" + (1 + rng.Next(Wholes));
        var at = new Vector3(Middle.x + ((float)rng.NextDouble() - .5f) * .022f, y, z);
        var brick = SecretDAssets.Spawn("tunnel", name, _wall!.transform, at, Quaternion.identity);
        var skin = brick != null ? brick.GetComponentInChildren<Renderer>() : null;
        if (brick == null || skin == null) return;
        var size = skin.bounds.size;
        // The long side runs along the wall; which end and which bed look where is left to chance.
        var turn = Quaternion.Euler(rng.Next(2) * 180f, rng.Next(2) * 180f, 0f) * Quaternion.Euler(0f, size.x > size.z ? 90f : 0f, 0f);
        var crooked = Quaternion.Euler(0f, ((float)rng.NextDouble() - .5f) * 4f, ((float)rng.NextDouble() - .5f) * 1.6f);
        brick.transform.rotation = crooked * turn * brick.transform.rotation;
        skin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        MotelCellarLights.Own(skin);
        Bricks.Add(brick.transform);
        Beds.Add(Bed(brick.transform, new Vector3(Middle.x, y, z), half));
    }

    // Every brick carries the mortar around it, set back so the joints read as joints. A blow then moves both, and the wall
    // cracks open between them; one sheet for the whole wall would swallow the bricks a blow pushes back.
    private static Transform Bed(Transform brick, Vector3 at, bool half)
    {
        float height = (Top - Bottom) / Mathf.RoundToInt((Top - Bottom) / Course), pitch = (North - South) / PerCourse;
        var bed = VanceTripKit.Box(_wall!.transform, "Mortar", at, new Vector3((East - West) * .55f, height, half ? pitch * .5f : pitch), VanceTripKit.Mat("breach-mortar", Color.white, .02f,
            VanceTripKit.Cached("breach-mortar", () => VanceTripKit.Speckle("breach-mortar", new Color(.33f, .31f, .27f), new Color(.2f, .185f, .16f), .3f, 94)), new Vector2(.5f, .2f)), false);
        MotelCellarLights.Own(bed.GetComponent<MeshRenderer>());
        bed.transform.SetParent(brick, true);
        return bed.transform;
    }

    private static void Begin(string why)
    {
        _struckAt = Time.unscaledTime;
        _blow = 0;
        _state = "is struck";
        Mod.Log("Vance breach: the bricks are struck (" + why + ").");
    }

    private static void Strike()
    {
        float age = Time.unscaledTime - _struckAt;
        if (_wall == null) { _struckAt = -1f; return; }
        while (_blow < Blows.Length && age >= Blows[_blow].At)
        {
            Push(Blows[_blow++].Power);
        }
        if (age < Falls) return;
        _struckAt = -1f;
        Fall();
    }

    // Every blow pushes the bricks a little further out of their courses.
    private static void Push(float power)
    {
        VanceJuiceMoments.WallStrike(Middle, power);
        for (int i = 0; i < Bricks.Count; i++)
        {
            if (Bricks[i] == null) continue;
            float middle = 1f - Mathf.Clamp01(new Vector2(Places[i].y - Middle.y, Places[i].z - Middle.z).magnitude / 1.1f);
            Bricks[i].position += new Vector3((.012f + .05f * middle) * power, 0f, 0f);
            Bricks[i].Rotate(UnityEngine.Random.insideUnitSphere * (5f * middle), Space.World);
        }
    }

    private static void Fall()
    {
        _down = true;
        _state = "open";
        // The mortar breaks to dust; it goes with the wall.
        foreach (var bed in Beds)
            if (bed != null && _wall != null) bed.SetParent(_wall.transform, true);
        Beds.Clear();
        foreach (var brick in Bricks)
        {
            if (brick == null) continue;
            brick.SetParent(null, true);
            float high = Mathf.InverseLerp(Bottom, Top, brick.position.y);
            // He pushes from the tunnel, so most of it goes into the sewer and some of it back at the player's feet.
            float way = UnityEngine.Random.value < .8f ? 1f : -.5f;
            var speed = new Vector3(way * UnityEngine.Random.Range(1.2f, 3.6f) * (.5f + high), UnityEngine.Random.Range(0f, 1.8f), UnityEngine.Random.Range(-.9f, .9f));
            VanceJuice.ThrowBlock(brick, speed, Bottom, UnityEngine.Random.Range(5f, 8f), .8f, "Generic smooth hammer impact 1", "Generic smooth hammer impact 2", "Generic smooth hammer impact 3");
        }
        Bricks.Clear();
        VanceJuiceMoments.WallDown(Middle);
        if (_wall != null) Object.Destroy(_wall);
        _wall = null;
        Mod.Log("Vance breach: the wall is down; the sewer lies open.");
        if (VanceStory.Has(VanceStory.Milestone.Breach)) return;
        VanceStory.Request("breach", 0, (ok, reason) =>
        {
            if (!ok) Mod.Warn("Vance breach: the host did not record the breakthrough (" + reason + ").");
        });
    }

    internal static void Listen() => VanceStory.Handle("breach", (_, player, _) =>
    {
        if (VanceStory.Has(VanceStory.Milestone.Breach)) return (true, "open-already");
        if (MotelTunnel.Finished() < 3) return (false, "tunnel-stage-3-not-done");
        // Not a step of the story: the day of the last milestone, which the chapters wait on, stays as it is.
        VanceStory.HostSet(VanceStory.KeyMilestones, (int)(VanceStory.Done | VanceStory.Milestone.Breach), "the wall fell for " + player);
        return (true, "open");
    });

    private static void Clear(string why)
    {
        if (_wall != null) Object.Destroy(_wall);
        _wall = null;
        Bricks.Clear();
        Places.Clear();
        _struckAt = -1f;
        _state = "no wall";
        Mod.Log("Vance breach: the bricks are gone (" + why + ").");
    }

    internal static void Reset()
    {
        if (_wall != null) Object.Destroy(_wall);
        _wall = null;
        Bricks.Clear();
        Places.Clear();
        _struckAt = -1f;
        _blow = 0;
        _nextLook = 0f;
        _down = false;
        _state = "no wall";
    }

    internal static string Describe() => "breach: " + _state + ", recorded " + VanceStory.Has(VanceStory.Milestone.Breach) + ".";

#if DEBUG
    private static string Skins()
    {
        int with = 0, without = 0;
        foreach (var brick in Object.FindObjectsOfType<MeshRenderer>())
        {
            if (!brick.name.StartsWith("Based_SecretD_tunnel_lastbrick", StringComparison.Ordinal)) continue;
            var skin = brick.sharedMaterial;
            if (skin != null && skin.GetTexture("_BaseMap") != null && skin.GetTexture("_BumpMap") != null) with++;
            else without++;
        }
        return " Bricks with their map " + with + ", without " + without + ".";
    }
#endif

#if DEBUG
    internal static string Debug(string what)
    {
        switch (what)
        {
            case "now":
                if (_wall == null) Build();
                Begin("console");
                break;
            // One blow, or the fall, at a time, so that every stage can be looked at.
            case "hit":
                if (_wall == null) Build();
                Push(Blows[Mathf.Min(_blow++, Blows.Length - 1)].Power);
                break;
            case "fall":
                if (_wall == null) Build();
                Fall();
                break;
            case "again":
                Reset();
                VanceStory.HostSet(VanceStory.KeyMilestones, (int)(VanceStory.Done & ~VanceStory.Milestone.Breach), "console breach again");
                break;
        }
        return Describe() + Skins();
    }
#endif
}
