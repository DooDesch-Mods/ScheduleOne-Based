using Based.Core;
using Based.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The harvest in the west arm: Mr. Vance stands with his face to the wall. He licks it, spits on it, scrapes it with his
// spoon and breaks a lump out of it, then turns round with it. The wall is measured once: his feet, his mouth, his hands
// and everything that flies off come from the same point on it.
internal static class VanceHarvest
{
    internal const float Length = 17.5f;
    private const float LickLean = 12f;
    private static VancePuppet? _vance;
    private static bool _found;
    private static Vector3 _stand, _contact, _normal, _across;
    private static float _floor, _pressLean = LickLean, _lean, _yaw, _start = -1f, _turnPhase;
    private static Vector3 _eye;
    private static GameObject? _lump, _spoon, _spit;
    private static float _spitAt = -1f;

    private static Vector3 HandPoint => _contact - Vector3.up * .28f + _across * .2f;

    /// <summary>Where his feet are; the place itself until he was put there.</summary>
    internal static Vector3 Stand => _stand;

    /// <summary>Where the candle light stands: on the floor behind his right side, so it falls on the wall he works on.</summary>
    internal static Vector3 Light => _stand + _normal * .45f + _across * .75f + Vector3.up * .55f;

    /// <summary>Puts him at the wall nearest to the place on the floor. False when he could not be copied.</summary>
    internal static bool Build(Transform parent, Vector3 place)
    {
        Reset();
        _vance = VancePuppet.Of(MotelVance.Native?.Avatar, parent, parent.InverseTransformPoint(place), 0f, "Harvest");
        Measure(place);
        BuildLump(parent);
        BuildSpit(parent);
        if (_vance == null) return false;
        _vance.Ill = 0f;
        _vance.Eyes = 0f;
        _vance.SnapEvery = .05f;
        _vance.Bends = true;
        _vance.LookAt = _contact;
        // Beside him and not under his hand: the bones of the copy have a scale of their own.
        _spoon = SecretDAssets.Spawn("corner", "spoon_bent", parent, _contact, Quaternion.identity);
        if (_spoon == null) Mod.Warn("Vance harvest: there is no spoon model; he scrapes with his nails.");
        else
        {
            _spoon.transform.localScale *= 1.25f;
            _spoon.SetActive(false);
        }
        VanceTripKit.Lamp(parent, "HarvestFill", parent.InverseTransformPoint(_contact + _normal * 1.7f + _across * 1f + Vector3.up * .5f), new Color(1f, .74f, .42f), 4.5f, 1.3f);
        _yaw = Yaw(-_normal);
        _lean = 2f;
        Pose();
        return true;
    }

    // The nearest wall at the height of his mouth, and the step back from it at which leaning in brings his mouth onto it.
    private static void Measure(Vector3 place)
    {
        _floor = place.y;
        float high = 1.62f, ahead = .14f;
        if (_vance?.Head != null)
        {
            var body = _vance.Body.transform;
            var head = body.InverseTransformPoint(_vance.Head.position);
            high = head.y + .07f;
            ahead = head.z + .13f;
        }
        float lean = LickLean * Mathf.Deg2Rad;
        float level = high * Mathf.Cos(lean) - ahead * Mathf.Sin(lean);
        float back = high * Mathf.Sin(lean) + ahead * Mathf.Cos(lean);
        float best = 4.5f;
        _found = false;
        for (int i = 0; i < 8; i++)
        {
            var way = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
            if (!Ray(place + Vector3.up * level, way, best, out var hit) || Mathf.Abs(hit.normal.y) > .75f) continue;
            best = hit.distance;
            _contact = hit.point;
            _normal = Vector3.ProjectOnPlane(hit.normal, Vector3.up).normalized;
            _found = true;
        }
        if (!_found)
        {
            _contact = place + new Vector3(0f, level, back);
            _normal = Vector3.back;
            Mod.Warn("Vance harvest: no wall within 4.5 m of " + place + "; he works on the air.");
        }
        // A wall that comes forward at the bottom keeps his feet off it; he leans further then.
        if (Ray(_contact + _normal * 1.2f - Vector3.up * (level - .25f), -_normal, 1.2f, out var low))
            back = Mathf.Max(back, 1.2f - low.distance + .2f);
        _pressLean = Mathf.Clamp(Mathf.Asin(Mathf.Clamp((back - ahead) / high, 0f, .5f)) * Mathf.Rad2Deg, 4f, 26f);
        _stand = _contact + _normal * back;
        _stand.y = _floor;
        if (Ray(_stand + Vector3.up * .8f, Vector3.down, 1.6f, out var ground)) _stand.y = ground.point.y;
        _contact.y = _stand.y + level;
        _across = Vector3.Cross(Vector3.up, -_normal);
        Mod.Log("Vance harvest: wall " + (_found ? "found" : "missing") + " at " + _contact + ", his feet at " + _stand + " (" + back.ToString("0.00") + " m off, leans " + _pressLean.ToString("0") + " degrees).");
    }

    private static bool Ray(Vector3 from, Vector3 way, float reach, out RaycastHit hit) =>
        Physics.Raycast(from, way, out hit, reach, 1 << LayerMask.NameToLayer("Default") | 1 << LayerMask.NameToLayer("Terrain"), QueryTriggerInteraction.Ignore);

    // The lump of cave candy that grows out of the wall beside his mouth.
    private static void BuildLump(Transform parent)
    {
        _lump = new GameObject("CaveCandy");
        _lump.transform.SetParent(parent, false);
        _lump.transform.position = HandPoint;
        _lump.transform.rotation = Quaternion.LookRotation(_normal);
        var candy = VanceTripKit.Mat("HarvestCandy", new Color(.78f, .5f, .16f), .85f);
        var rng = new System.Random(333);
        for (int i = 0; i < 9; i++)
        {
            float Roll(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            float size = Roll(.022f, .045f);
            VanceTripKit.Box(_lump.transform, "Crystal", new Vector3(Roll(-.05f, .05f), Roll(-.05f, .05f), Roll(0f, .03f)), new Vector3(size * .6f, size * .6f, size * 1.8f), candy,
                collider: false, rotation: Quaternion.Euler(Roll(-45f, 45f), Roll(-45f, 45f), Roll(0f, 90f)));
        }
    }

    // What he spat: wet drops flat on the wall round the place he licked. Each runs down it, the big ones furthest.
    private static void BuildSpit(Transform parent)
    {
        _spit = new GameObject("Spit");
        _spit.transform.SetParent(parent, false);
        _spit.transform.position = _contact;
        _spit.transform.rotation = Quaternion.LookRotation(_normal);
        var wet = VanceTripKit.Mat("HarvestSpit", new Color(.52f, .5f, .3f), .96f);
        var rng = new System.Random(94);
        for (int i = 0; i < 11; i++)
        {
            float Roll(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var drop = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(drop.GetComponent<Collider>());
            drop.name = "Drop";
            drop.GetComponent<Renderer>().sharedMaterial = wet;
            drop.transform.SetParent(_spit.transform, false);
            float size = i == 0 ? .05f : Roll(.008f, .028f), off = i == 0 ? 0f : Roll(.03f, .13f), round = Roll(0f, Mathf.PI * 2f);
            drop.transform.localPosition = new Vector3(Mathf.Cos(round) * off, Mathf.Sin(round) * off, .004f);
            drop.transform.localScale = new Vector3(size, size, .012f);
        }
        _spit.SetActive(false);
    }

    private static void SpitLands()
    {
        if (_spit == null) return;
        _spit.SetActive(true);
        _spitAt = Time.unscaledTime;
    }

    private static void SpitRuns()
    {
        if (_spit == null || !_spit.activeSelf) return;
        float share = Mathf.SmoothStep(0f, 1f, (Time.unscaledTime - _spitAt) / 7f);
        for (int i = 0; i < _spit.transform.childCount; i++)
        {
            var drop = _spit.transform.GetChild(i);
            var size = drop.localScale;
            // It grows downwards from where it hit.
            float run = size.x * (1f + 4f * share * (size.x / .05f));
            drop.localPosition += Vector3.down * ((run - size.y) * .5f);
            drop.localScale = new Vector3(size.x, run, size.z);
        }
    }

    internal static bool Play(Vector3 place, Action<string> onEnd)
    {
        if (_contact == Vector3.zero) Measure(place);
        // From his right, where the spoon and the lump are; from the other side when there is no room.
        var right = Clear(1.5f, 1.35f, 1);
        var left = Clear(1.5f, 1.35f, -1);
        float Room(Vector3 eye) => (eye - _contact).magnitude;
        float side = Room(right) >= 1.1f || Room(right) >= Room(left) ? 1f : -1f;
        var wide = side > 0f ? right : left;
        var close = Clear(.62f, .5f, side);
        var mid = Clear(.95f, .8f, side);
        _eye = wide;
        var beats = new List<VanceScene.Beat>
        {
            new(.9f, () => VanceScene.Subtitle(Text.T(VanceFavours.LineHarvest1), 1.8f)),
            new(2.9f, () => VanceScene.Aim(close, _contact - Vector3.up * .04f, 1.1f)),
            new(3.8f, () => { VanceScene.Subtitle(Text.T(VanceFavours.LineHarvest2), 3.4f); Lick(.8f); }),
            new(5.3f, () => Lick(.7f)),
            new(6.6f, () => { VanceSounds.Play(VanceSounds.Kind.Spit, .9f); VanceJuiceMoments.Spit(_contact, _normal, _stand.y); SpitLands(); }),
            new(7.3f, () => VanceScene.Aim(mid, HandPoint + Vector3.up * .08f, 1.1f)),
            new(8.0f, () => { if (_spoon != null) _spoon.SetActive(true); }),
            new(8.6f, () => { VanceScene.Subtitle(Text.T(VanceFavours.LineHarvest3), 3.0f); Scrape(.8f); }),
            new(9.7f, () => Scrape(.7f)),
            new(10.9f, () => { if (_spoon != null) _spoon.SetActive(false); }),
            new(11.6f, () => { VanceScene.Subtitle(Text.T(VanceFavours.LineHarvest4), 3.0f); Break(.6f); }),
            new(12.2f, () => Break(.8f)),
            new(12.8f, () => { Break(1.2f); TakeLump(); }),
            new(13.5f, () => VanceScene.Aim(wide, _stand + Vector3.up * 1.45f, 1.2f)),
            new(14.6f, () => VanceScene.Subtitle(Text.T(VanceFavours.LineHarvest5), 2.8f))
        };
        if (!VanceScene.Begin("harvest", wide, _contact - Vector3.up * .15f, .8f, beats, Length, onEnd)) return false;
        _start = Time.unscaledTime;
        return true;
    }

    // A place for the camera along the wall and off it, pulled in to where nothing stands between it and his face.
    private static Vector3 Clear(float along, float off, float side)
    {
        var from = _contact + _normal * .25f;
        var way = _across * (along * side) + _normal * (off - .25f) + Vector3.up * .08f;
        float reach = way.magnitude;
        if (Ray(from, way / reach, reach + .2f, out var hit)) reach = Mathf.Max(.2f, hit.distance - .2f);
        return from + way.normalized * reach;
    }

    private static void Lick(float volume)
    {
        VanceSounds.Play(VanceSounds.Kind.Lick, volume);
        VanceJuiceMoments.Lick();
    }

    private static void Scrape(float volume)
    {
        VanceSounds.Play(VanceSounds.Kind.Scrape, volume);
        VanceJuiceMoments.ScrapeWall(HandPoint, _normal, _stand.y);
    }

    private static void Break(float power)
    {
        VanceSounds.Play(VanceSounds.Kind.Crack, .6f);
        VanceJuiceMoments.Snap(HandPoint, _normal, _stand.y, power);
    }

    private static void TakeLump()
    {
        var hand = _vance?.RightHand;
        if (_lump == null || hand == null) return;
        _lump.transform.SetParent(hand, true);
        _lump.transform.position = Palm();
    }

    // Where he holds things: on from the wrist, the way his fingers point.
    private static Vector3 Palm() => _vance!.RightHand!.position + _vance.RightFingers * .1f;

    internal static void Tick()
    {
        if (_vance == null || _vance.Body == null) return;
        Pose();
        SpitRuns();
    }

    private static void Pose()
    {
        var vance = _vance!;
        float t = _start < 0f ? -1f : Time.unscaledTime - _start;
        if (t > Length + 1f) t = Length;
        // Waiting, he breathes against the wall.
        float lean = 3f + 1.5f * Mathf.Sin(Time.time * 1.3f), speed = 30f, yaw = Yaw(-_normal);
        Vector3 look = _contact;
        Vector3? right = null, left = null, point = null;
        if (t >= 0f)
        {
            if (t is > .4f and < 2.3f) look = _eye;
            else if (t is >= 2.3f and < 5.9f)
            {
                lean = _pressLean;
                float stroke = t < 5.2f ? (t - 3.8f) / 1.2f : (t - 5.2f) / .7f;
                look = _contact + Vector3.up * Mathf.Lerp(-.16f, .16f, Mathf.SmoothStep(0f, 1f, stroke));
            }
            else if (t is >= 5.9f and < 6.5f) (lean, speed) = (-7f, 60f);
            else if (t is >= 6.5f and < 7.1f) (lean, speed) = (_pressLean * .7f, 200f);
            else if (t is >= 7.1f and < 11f)
            {
                lean = _pressLean * .4f;
                look = HandPoint;
                if (t > 7.7f)
                {
                    float since = t < 9.6f ? t - 8.6f : t - 9.7f;
                    float stroke = since is > 0f and < .72f ? Mathf.Sin(since / .36f * Mathf.PI * 2f) : 0f;
                    right = HandPoint + _normal * .27f + (_across * .09f + Vector3.up * .05f) * stroke;
                    point = -_normal - Vector3.up * .15f + _across * (.35f * stroke);
                }
            }
            else if (t is >= 11f and < 13.6f)
            {
                look = HandPoint;
                float since = t < 12.2f ? t - 11.6f : t < 12.8f ? t - 12.2f : t - 12.8f;
                bool loose = t >= 12.8f, pulls = since is > 0f and < .28f;
                (lean, speed) = pulls || loose ? (loose ? -9f : -3f, 110f) : (_pressLean * .7f, 60f);
                var grip = HandPoint + _normal * (loose ? .42f : .13f);
                right = grip;
                point = loose ? Vector3.up - _normal * .5f : -_normal;
                if (!loose) left = grip - _across * .1f;
            }
            else if (t >= 13.6f)
            {
                var to = Vector3.ProjectOnPlane(_eye - _stand, Vector3.up).normalized;
                yaw = Yaw(to);
                look = _eye;
                lean = 5f;
                right = _stand + Vector3.up * 1.12f + to * .42f;
                point = to + Vector3.up * .8f;
            }
        }
        float seconds = Mathf.Min(Time.deltaTime, .1f);
        _lean = Mathf.MoveTowards(_lean, lean, speed * seconds);
        float before = _yaw;
        _yaw = Mathf.MoveTowardsAngle(_yaw, yaw, 170f * seconds);
        bool turns = Mathf.Abs(Mathf.DeltaAngle(before, _yaw)) > .01f;
        _turnPhase = turns ? _turnPhase + seconds * 9f : 0f;
        var body = vance.Body.transform;
        body.rotation = Quaternion.Euler(0f, _yaw, 0f) * Quaternion.Euler(_lean, 0f, 0f);
        body.position = _stand;
        vance.Stride(_turnPhase, turns ? .35f : 0f);
        vance.LookAt = look;
        vance.RightTo = right;
        vance.LeftTo = left;
        vance.RightPoint = point;
        vance.LeftPoint = left.HasValue ? -_normal : null;
        vance.Draw();
        if (_spoon != null && _spoon.activeSelf && vance.RightHand != null)
        {
            // The handle lies in his hand and the bowl, at the model's -z, on the wall whatever the wrist does.
            var bowl = (vance.RightFingers - _normal).normalized;
            _spoon.transform.position = Palm() - bowl * .06f;
            _spoon.transform.rotation = Quaternion.LookRotation(-bowl, Vector3.up);
        }
    }

    private static float Yaw(Vector3 way) => Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;

    internal static void Reset()
    {
        if (_vance != null && _vance.Body != null) Object.Destroy(_vance.Body);
        if (_lump != null) Object.Destroy(_lump);
        if (_spoon != null) Object.Destroy(_spoon);
        if (_spit != null) Object.Destroy(_spit);
        _vance = null;
        _lump = _spoon = _spit = null;
        _start = -1f;
        _contact = Vector3.zero;
        _found = false;
    }
}
