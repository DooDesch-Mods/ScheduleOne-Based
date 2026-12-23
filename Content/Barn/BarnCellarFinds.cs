using Based.Content.MotelRoom;
using MapExpansions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// What comes to light in the cellar: the altar niche in the west wall with its slab of 1971 and burnt-down candles, and
// the burnt end of a church pew, in the pit and in the walled room. Every peer places its own; nothing of it is used or
// synced. In the finished cellar somebody has lit the candles, and the sack of rye stands beside them (RyeSack). The same
// tick wakes trash that hangs in the air of the stair's opening after the barn's floor went.
internal static class BarnCellarFinds
{
    private const float CheckInterval = 1f;
    private static readonly Bounds Shaft = SiteKit.BoundsOf(199.4f, BarnCellar.Floor, -12.6f, 200.7f, .45f, -8.7f);

    // Each candle's wick in the niche's own measures, as the model "shrine" has them (station_shrine.py, CANDLES).
    private static readonly Vector3[] Wicks =
    {
        new(.364f, .194f, -.159f), new(.274f, .094f, -.049f), new(.174f, .254f, -.169f), new(.074f, .064f, -.059f),
        new(-.026f, .154f, -.149f), new(.364f, .054f, .031f), new(-.046f, .114f, .031f)
    };
    private const float FlameWide = .040f, FlameTall = .085f, Glow = 1.15f, Seen = 26f;

    private static GameObject? _root, _sack;
    private static readonly List<Transform> Flames = new();
    private static Light? _light;
    private static float _next;
    private static string? _built;

    internal static void Tick()
    {
        Flicker();
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        string? state = MapExpansionsApi.IsWorldStateApplied(BarnDefinition.CellarExpansionId)
            ? MapExpansionsApi.GetWorldState(BarnDefinition.CellarExpansionId) : null;
        bool open = state is BarnCellar.DigState or BarnCellar.WallsState or BarnCellar.CompleteState;
        if (open) MotelCellarTrash.Wake(Shaft.Contains, "Barn cellar");
        BarnCellarLook.Tick(open);
        BarnLamps.Tick();
        TickSack(state == BarnCellar.CompleteState);
        string? wanted = open ? state : null;
        if (wanted == _built) return;
        if (_root != null) { Mod.Log("Barn cellar finds cleared."); Object.Destroy(_root); }
        _root = null;
        _light = null;
        Flames.Clear();
        _built = wanted;
        if (wanted != null) Build(wanted);
    }

    private static void TickSack(bool wanted)
    {
        if (wanted == (_sack != null)) return;
        if (!wanted)
        {
            Object.Destroy(_sack);
            _sack = null;
            return;
        }
        _sack = new GameObject("Based_BarnCellarSack");
        _sack.transform.SetPositionAndRotation(BarnCellar.Niche, BarnCellar.NicheTurn);
        RyeSack.Build(_sack.transform);
        BarnCellarLook.OwnAll(_sack);
        Mod.Log("Barn cellar: the sack of rye stands in the niche" + (RyeSack.Empty ? ", empty for today." : "."));
    }

    private static void Build(string state)
    {
        _root = new GameObject("Based_BarnCellarFinds");
        var root = _root.transform;
        bool shrine = state != BarnCellar.DigState, pew = state != BarnCellar.CompleteState;
        if (shrine && BreadModels.Put("shrine", root, BarnCellar.Niche, BarnCellar.NicheTurn, 1f) == null) Mod.Error("Barn cellar finds: no model of the niche; the wall has a bare hole.");
        if (pew)
        {
            bool pit = state == BarnCellar.DigState;
            if (BreadModels.Put("pew", root, pit ? BarnCellar.PitPew : BarnCellar.RoomPew, pit ? BarnCellar.PitPewTurn : BarnCellar.RoomPewTurn, 1f) == null)
                Mod.Error("Barn cellar finds: no model of the pew.");
        }
        BarnCellarLook.OwnAll(_root);
        if (state == BarnCellar.CompleteState) Light(root);
        Mod.Log("Barn cellar finds placed: " + (shrine ? "the niche, " + (Flames.Count > 0 ? Flames.Count + " candles lit" : "its candles dead") : "no niche yet") + (pew ? ", the pew." : "."));
    }

    private static void Light(Transform root)
    {
        var niche = new GameObject("NicheFire").transform;
        niche.SetParent(root, false);
        niche.localPosition = BarnCellar.Niche;
        niche.localRotation = BarnCellar.NicheTurn;
        var fire = VanceTripKit.Glow("candle-flame", new Color(1f, .74f, .40f), 2.6f, VanceTripKit.Cached("offering-flame", BarnOfferingTrip.FlamePicture));
        foreach (var wick in Wicks) Flames.Add(VanceTripKit.Panel(niche, "Flame", wick, Vector3.back, new Vector2(FlameWide, FlameTall), fire).transform);
        _light = VanceTripKit.Lamp(niche, "NicheLight", new Vector3(.12f, .36f, .06f), new Color(1f, .62f, .28f), 3.6f, Glow);
    }

    // The flames turn to the eye, each with its own rhythm. Now and then a breath of air bows them all at once and the
    // light in the niche sinks with them.
    private static void Flicker()
    {
        if (Flames.Count == 0 || _light == null || !PlayerSingletonReady(out var eye)) return;
        if ((BarnCellar.Niche - eye).sqrMagnitude > Seen * Seen) return;
        float now = Time.time, breath = Mathf.Clamp01((Mathf.PerlinNoise(now * .23f, 41.7f) - .66f) * 6f);
        for (int i = 0; i < Flames.Count; i++)
        {
            var flame = Flames[i];
            if (flame == null) continue;
            float tall = FlameTall * (.76f + .46f * Mathf.PerlinNoise(now * 3.1f, i * 1.9f)) * (1f - .55f * breath);
            var foot = BarnCellar.InNiche(Wicks[i].x, Wicks[i].y, Wicks[i].z);
            var away = Vector3.ProjectOnPlane(foot - eye, Vector3.up);
            flame.localScale = new Vector3(FlameWide * (1f + .25f * breath), tall, 1f);
            flame.position = foot + Vector3.up * (tall * .42f);
            if (away.sqrMagnitude < .001f) continue;
            float lean = 5f * (Mathf.PerlinNoise(now * 1.7f, i * 3.3f + 9f) - .5f) + 24f * breath * Mathf.PerlinNoise(now * 5f, i);
            flame.rotation = Quaternion.LookRotation(away, Vector3.up) * Quaternion.Euler(0f, 0f, lean);
        }
        _light.intensity = Glow * (.80f + .32f * Mathf.PerlinNoise(now * 4.3f, 2.2f)) * (1f - .6f * breath);
    }

    private static bool PlayerSingletonReady(out Vector3 eye)
    {
        eye = default;
        if (!Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists) return false;
        eye = Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform.position;
        return true;
    }

    // A new scene destroys the finds; the next tick builds them again.
    internal static void Reset()
    {
        _root = _sack = null;
        _light = null;
        Flames.Clear();
        _built = null;
        RyeSack.Reset();
        _next = 0;
        BarnCellarLook.Reset();
        BarnLamps.Reset();
    }
}
