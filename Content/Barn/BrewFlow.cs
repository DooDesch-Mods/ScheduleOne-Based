using Based.Content.MotelRoom;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// A liquid on its way down, with the timing of the one the game pours at its stations (PourableModule,
// "Gasoline_StationItem"): drops that leave slowly, grow and fall in one strand. One smooth, shiny skin is
// drawn over the drops that left one after the other, so they read as a jet with light on it; every eighth drop flies beside it
// as a bead of its own.
// The drops are moved here and not by a particle system, so a drop ends on the liquid it falls into and the caller learns
// where it landed.
internal static class BrewFlow
{
    // The game's own numbers.
    private const float Speed = .3f, Gravity = .3f * 9.81f;
    // Denser and narrower than there, because a round drop hides less than a soft one.
    private const float Rate = 85f, Cone = 1.6f, LooseCone = 16f, Life = 1.1f, Small = .072f, Large = .090f;
    private const int Most = 130, Sides = 12, LooseEvery = 8;

    private sealed class Drop
    {
        internal Transform T = null!;
        internal MeshRenderer R = null!;
        internal Vector3 Speed;
        internal float Age = -1f, Size, Floor;
        // The place in the strand; -1 for a bead beside it. Neighbours in the strand differ by one.
        internal int Place = -1;
        internal Color Colour;
    }

    private static readonly List<Drop> Drops = new();
    private static readonly Dictionary<Color, Material> Paints = new();
    private static Transform? _root;
    private static float _due;
    // The newest place in the strand, the newest one that has landed, and all drops so far.
    private static int _place, _landed = -1, _count;
    private static bool _ran;
    private static Mesh? _skin;
    private static MeshRenderer? _skinRenderer;

    // What the pouring step asks for this frame.
    private static bool _on;
    private static Vector3 _from, _forward;
    private static float _strength, _wide, _floor;
    private static Color _colour;
    private static Func<Vector3, bool>? _lands;

    internal static readonly Color Wort = new(.17f, .075f, .035f), Water = new(.36f, .66f, .62f);
    internal static int Alive => Drops.Count(d => d.Age >= 0f);

    /// <summary>Lets liquid run this frame. Strength (0 to 1) is how much, wide scales the drops, floor is where they end;
    /// lands may end a drop earlier (true) and hears of every drop that crosses its place.</summary>
    internal static void Run(Vector3 from, Vector3 forward, float strength, float wide, Color colour, float floor, Func<Vector3, bool>? lands = null) =>
        (_on, _from, _forward, _strength, _wide, _colour, _floor, _lands) = (true, from, forward.normalized, Mathf.Clamp01(strength), wide, colour, floor, lands);

    internal static void Tick(float dt)
    {
        if (!_on && Drops.Count == 0) return;
        if (_on)
        {
            // After a pause a new strand begins.
            if (!_ran) _place += 2;
            _due += dt * Rate * Mathf.Lerp(.6f, 1f, _strength);
            while (_due >= 1f)
            {
                _due -= 1f;
                Leave(_due / Rate);
            }
        }
        else _due = 0f;
        _ran = _on;
        _on = false;
        foreach (var drop in Drops)
        {
            if (drop.Age < 0f) continue;
            drop.Age += dt;
            drop.Speed += Vector3.down * Gravity * dt;
            var at = drop.T.position + drop.Speed * dt;
            if (drop.Age > Life || at.y <= drop.Floor || _lands != null && _lands(at))
            {
                drop.Age = -1f;
                if (drop.Place >= 0) _landed = Mathf.Max(_landed, drop.Place);
                drop.T.gameObject.SetActive(false);
                continue;
            }
            float size = drop.Size * Mathf.Lerp(.45f, 1f, Mathf.Clamp01(drop.Age / (Life * .16f)));
            drop.T.position = at;
            // Faster drops draw out and thin, which closes the strand.
            float pull = 1f + drop.Speed.magnitude * .75f;
            drop.T.rotation = Quaternion.FromToRotation(Vector3.up, drop.Speed);
            drop.T.localScale = new Vector3(size / Mathf.Sqrt(pull), size * pull, size / Mathf.Sqrt(pull));
        }
        Skin();
    }

    // The skin over the strand: a ring around every drop, evened out along the strand. An end in the air is round; at the lip it
    // leaves and where it lands the strand stays open and as wide as it is.
    private static void Skin()
    {
        if (_root == null) return;
        if (_skin == null || _skinRenderer == null)
        {
            var go = new GameObject("Strand");
            go.transform.SetParent(_root, false);
            _skin = new Mesh { name = "Based_BrewStrand" };
            _skin.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = _skin;
            _skinRenderer = go.AddComponent<MeshRenderer>();
            _skinRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        var line = Drops.Where(d => d.Age >= 0f && d.Place >= 0).OrderBy(d => d.Place).ToArray();
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var corners = new List<int>();
        for (int from = 0; from < line.Length;)
        {
            int to = from;
            while (to + 1 < line.Length && line[to + 1].Place == line[to].Place + 1) to++;
            if (to - from >= 2) Strand(line, from, to, points, normals, corners);
            from = to + 1;
        }
        _skin.Clear();
        _skinRenderer.enabled = corners.Count > 0;
        if (corners.Count == 0) return;
        _skinRenderer.sharedMaterial = Paint(line[^1].Colour);
        _skin.vertices = (Il2CppStructArray<Vector3>)points.ToArray();
        _skin.normals = (Il2CppStructArray<Vector3>)normals.ToArray();
        _skin.triangles = (Il2CppStructArray<int>)corners.ToArray();
        _skin.RecalculateBounds();
    }

    private static void Strand(Drop[] line, int from, int to, List<Vector3> points, List<Vector3> normals, List<int> corners)
    {
        int n = to - from + 1, first = points.Count;
        bool landed = line[from].Place - 1 <= _landed, leaving = _ran && line[to].Place == _place;
        var at = new Vector3[n];
        var wide = new float[n];
        for (int i = 0; i < n; i++)
        {
            float weight = 0f;
            for (int k = -3; k <= 3; k++)
            {
                // The same reach on both sides, so the ends stay where they are.
                int reach = Mathf.Min(3, Mathf.Min(i, n - 1 - i));
                if (Mathf.Abs(k) > reach) continue;
                float w = 4 - Mathf.Abs(k);
                at[i] += line[from + i + k].T.position * w;
                wide[i] += line[from + i + k].T.localScale.x * .5f * w;
                weight += w;
            }
            at[i] /= weight;
            wide[i] /= weight;
        }
        var side = Vector3.Cross(at[1] - at[0], Mathf.Abs(_forward.x) > .5f ? Vector3.forward : Vector3.right).normalized;
        for (int i = 0; i < n; i++)
        {
            var along = (at[Mathf.Min(i + 1, n - 1)] - at[Mathf.Max(i - 1, 0)]).normalized;
            if (along == Vector3.zero) along = Vector3.down;
            side = (side - along * Vector3.Dot(side, along)).normalized;
            if (side == Vector3.zero) side = Vector3.Cross(along, new Vector3(.6f, .1f, .8f)).normalized;
            var other = Vector3.Cross(along, side);
            float low = landed ? 1f : i / 3f, high = leaving ? 1f : (n - 1 - i) / 3f, end = Mathf.Min(1f, Mathf.Min(low, high));
            float round = Mathf.Sqrt(Mathf.Max(0f, 1f - (1f - end) * (1f - end)));
            for (int k = 0; k < Sides; k++)
            {
                float turn = k * Mathf.PI * 2f / Sides;
                var outward = side * Mathf.Cos(turn) + other * Mathf.Sin(turn);
                points.Add(at[i] + outward * wide[i] * round);
                normals.Add(outward);
                if (i == n - 1) continue;
                int a = first + i * Sides + k, b = first + i * Sides + (k + 1) % Sides;
                corners.Add(a); corners.Add(b); corners.Add(a + Sides);
                corners.Add(b); corners.Add(b + Sides); corners.Add(a + Sides);
            }
        }
    }

    private static void Leave(float ago)
    {
        if (_root == null) _root = new GameObject("Based_BrewFlow").transform;
        var drop = Drops.FirstOrDefault(d => d.Age < 0f);
        if (drop == null)
        {
            if (Drops.Count >= Most) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Drop";
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_root, false);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            drop = new Drop { T = go.transform, R = renderer };
            Drops.Add(drop);
        }
        bool loose = ++_count % LooseEvery == 0;
        drop.Place = loose ? -1 : ++_place;
        drop.Colour = _colour;
        drop.R.enabled = loose;
        drop.R.sharedMaterial = Paint(_colour);
        drop.Age = 0f;
        drop.Floor = _floor;
        drop.Size = UnityEngine.Random.Range(Small, Large) * _wide * Mathf.Lerp(.55f, 1.1f, _strength) * (loose ? .32f : 1f);
        var side = UnityEngine.Random.insideUnitCircle * Mathf.Tan((loose ? LooseCone : Cone) * Mathf.Deg2Rad) * .5f;
        var turn = Quaternion.LookRotation(_forward);
        drop.Speed = turn * new Vector3(side.x * _wide, side.y * _wide, 1f) * Speed;
        drop.T.position = _from + drop.Speed * ago;
        drop.T.localScale = Vector3.one * drop.Size * .45f;
        drop.T.gameObject.SetActive(true);
    }

    private static Material Paint(Color colour)
    {
        if (Paints.TryGetValue(colour, out var known) && known != null) return known;
        var paint = VanceTripKit.Mat("brew-flow-" + ColorUtility.ToHtmlStringRGB(colour), colour, .93f);
        Paints[colour] = paint;
        return paint;
    }

    /// <summary>Ends every drop at once; for the end of the work and a change of scene.</summary>
    internal static void Clear()
    {
        if (_root != null) Object.Destroy(_root.gameObject);
        if (_skin != null) Object.Destroy(_skin);
        _root = null;
        _skin = null;
        _skinRenderer = null;
        Drops.Clear();
        _on = _ran = false;
        _due = 0f;
        _place = 0;
        _landed = -1;
        _lands = null;
    }
}
