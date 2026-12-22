using Based.Content.MotelRoom;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// A liquid on its way down, with the timing of the one the game pours at its stations (PourableModule,
// "Gasoline_StationItem"): drops that leave slowly, grow and fall in one strand. They are round, shiny and drawn out along
// their way, so they melt into a jet with light on it that tears into beads further down.
// The drops are moved here and not by a particle system, so a drop ends on the liquid it falls into and the caller learns
// where it landed.
internal static class BrewFlow
{
    // The game's own numbers.
    private const float Speed = .3f, Gravity = .3f * 9.81f;
    // Denser and narrower than there, because a round drop hides less than a soft one.
    private const float Rate = 85f, Cone = 7f, Life = 1.1f, Small = .072f, Large = .090f;
    private const int Most = 130;

    private sealed class Drop
    {
        internal Transform T = null!;
        internal MeshRenderer R = null!;
        internal Vector3 Speed;
        internal float Age = -1f, Size, Floor;
    }

    private static readonly List<Drop> Drops = new();
    private static readonly Dictionary<Color, Material> Paints = new();
    private static Transform? _root;
    private static float _due;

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
            _due += dt * Rate * Mathf.Lerp(.6f, 1f, _strength);
            while (_due >= 1f)
            {
                _due -= 1f;
                Leave(_due / Rate);
            }
        }
        else _due = 0f;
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
        drop.R.sharedMaterial = Paint(_colour);
        drop.Age = 0f;
        drop.Floor = _floor;
        drop.Size = UnityEngine.Random.Range(Small, Large) * _wide * Mathf.Lerp(.55f, 1.1f, _strength);
        var side = UnityEngine.Random.insideUnitCircle * Mathf.Tan(Cone * Mathf.Deg2Rad) * .5f;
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
        _root = null;
        Drops.Clear();
        _on = false;
        _due = 0f;
        _lands = null;
    }
}
