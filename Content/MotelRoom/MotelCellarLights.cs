using Based.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Two bare bulbs in the finished cellar, one under each room, and a weak one at the foot of the slot. They cast shadows,
// so the concrete slabs keep their light out of the rooms above. Every peer builds them from its own snapshot.
internal static class MotelCellarLights
{
    private const string Name = "Based_MotelCellarLights";
    private const float CheckInterval = 1f;
    private static readonly Color Bulb = new(1f, .78f, .5f);

    private static readonly (string Id, Vector3 At, float Range, float Intensity)[] Bulbs =
    {
        ("annex", new Vector3(-71.0f, -.1f, 78.2f), 5.5f, 1.4f),
        ("room", new Vector3(-71.0f, -.1f, 84.2f), 5.5f, 1.1f),
        ("stair", new Vector3(-73.4f, -.6f, 81.15f), 3.2f, .6f)
    };

    private static GameObject? _root;
    private static float _next, _flickerUntil, _nextFlicker;
    private static bool? _shown;
    private static bool _buildFailed;
    private static readonly List<(Light Light, float Intensity)> Lights = new();

    // The bulbs stutter for a moment (the cellar scare); afterwards they burn as before.
    internal static void Flicker(float seconds)
    {
        if (Lights.Count == 0)
        {
            Mod.Warn("Motel cellar lights cannot flicker: no bulbs are built.");
            return;
        }
        _flickerUntil = Time.time + seconds;
        _nextFlicker = 0;
    }

    internal static void Tick()
    {
        if (_flickerUntil > 0) Stutter();
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        bool show = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId).Stage == UpgradeStage.Complete;
        if (_shown != show)
        {
            Mod.Log("Motel cellar lights " + (show ? "on" : "off") + ".");
            _shown = show;
        }
        if (!show)
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            return;
        }
        if (_root != null)
        {
            if (!_root.activeSelf) _root.SetActive(true);
            return;
        }
        if (_buildFailed) return;
        _root = Build();
        if (_root == null) _buildFailed = true;
    }

    private static GameObject? Build()
    {
        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null)
        {
            Mod.Warn("Motel cellar lights skipped: the URP Unlit shader is not loaded.");
            return null;
        }
        var glass = new Material(unlit) { name = "Based_CellarBulb" };
        glass.SetColor("_BaseColor", Bulb * 2.2f);
        var root = new GameObject(Name);
        foreach (var (id, at, range, intensity) in Bulbs)
        {
            var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            bulb.name = "Bulb-" + id;
            Object.Destroy(bulb.GetComponent<Collider>());
            bulb.transform.SetParent(root.transform, false);
            bulb.transform.position = at;
            bulb.transform.localScale = Vector3.one * .07f;
            var renderer = bulb.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = glass;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var glow = new GameObject("Light-" + id);
            glow.transform.SetParent(root.transform, false);
            glow.transform.position = at + Vector3.down * .08f;
            var light = glow.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = Bulb;
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.Hard;
            Lights.Add((light, intensity));
        }
        Mod.Log("Motel cellar lights built: " + Bulbs.Length + " bulbs.");
        return root;
    }

    private static void Stutter()
    {
        bool over = Time.time >= _flickerUntil;
        if (!over && Time.time < _nextFlicker) return;
        _nextFlicker = Time.time + UnityEngine.Random.Range(.03f, .09f);
        foreach (var (light, intensity) in Lights)
            if (light != null) light.intensity = over ? intensity : intensity * (UnityEngine.Random.value < .45f ? .02f : UnityEngine.Random.Range(.3f, 1.3f));
        if (over) _flickerUntil = 0;
    }

    internal static void Reset()
    {
        Lights.Clear();
        _flickerUntil = 0;
        _root = null;
        _shown = null;
        _buildFailed = false;
        _next = 0;
    }
}
