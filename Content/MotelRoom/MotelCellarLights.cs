using System;
using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Three rusty cage lamps on the cellar's walls, one in each room and a weak one over the stair's landing, each with its
// cable running up the wall. They cast shadows, so the concrete slabs keep their light out of the rooms above. Without
// the Secret D models they fall back to bare bulbs at the same spots. Every peer builds them from its own snapshot.
internal static class MotelCellarLights
{
    private const string Name = "Based_MotelCellarLights";
    private const string Group = "cellar";
    private const float CheckInterval = 1f;
    private static readonly Color Bulb = new(1f, .78f, .5f);

    // Where each lamp hangs: a ray from inside the room onto its wall (the dug wall where the liner stands, else the spot
    // given), the ceiling its cable runs up to, and its light.
    private sealed record Lamp(string Id, Vector3 From, Vector3 ToWall, Vector3 Fallback, float Ceiling, float Range, float Intensity, bool Shadows = true,
        bool Cable = true);

    private static readonly Lamp[] Lamps =
    {
        new("annex", new Vector3(-69.6f, -.3f, 78.2f), Vector3.right, new Vector3(-68.215f, -.3f, 78.2f), .42f, 4f, .6f),
        // South of his corner on the west wall, so the mattress and the polaroids sit in its pool.
        new("room", new Vector3(-72.6f, -.3f, 83.3f), Vector3.left, new Vector3(-73.86f, -.3f, 83.3f), .42f, 2.8f, .8f),
        // On the slot's north wall over the landing, 1.9 m over it, under the annex's slab: from there it also lights the
        // slab's underside over the lower flight, which stayed black and read as a dark wedge in the stair's south wall.
        // Seen from the stair it hangs in profile against its wall. No shadows: its light cannot leave the slot anyway.
        new("stair", new Vector3(-73.45f, .2f, 81.15f), Vector3.forward, new Vector3(-73.45f, .2f, MotelCellar.SlotNorth - .002f), MotelCellar.SlotTop, 2.6f, .35f, Shadows: false),
        // One weak, grimy lamp on each side of the passage, just west of its clay collar and flush on the wall without a
        // cable, so both collars read at night. They cast shadows: unshaded, their light would reach the rooms above.
        new("passage-room", new Vector3(-70.25f, -.45f, 82.4f), Vector3.back, new Vector3(-70.25f, -.45f, MotelCellar.RoomSouth + .002f), MotelCellar.SlabBottom, 3f, .9f, Cable: false),
        new("passage-annex", new Vector3(-70.25f, -.45f, 80f), Vector3.forward, new Vector3(-70.25f, -.45f, MotelCellar.FalseFace - .002f), MotelCellar.SlabBottom, 3f, .9f, Cable: false)
    };

    // Underground the sky's ambient light still fills the cellar evenly. While this peer's camera is in the cellar, the
    // ambient colours the weather sets are turned down after it ran, so the dim bulbs and his head lamp make the light.
    private const float CellarAmbient = .12f;
    private static readonly Color MinCeilings = new(.42f, .39f, .34f), MinWalls = new(.17f, .16f, .14f);
    private static readonly Bounds Inside = new(new Vector3(-71.0f, -1.0f, 81.2f), new Vector3(5.9f, 2.9f, 10.6f));
    private static Color _sky, _equator, _ground, _wroteSky;
    private static bool _dark;
    private static float _nextProbeSweep;
    private static int _ownAmbient = -1;

    private static Color Max(Color a, Color b) => new(Mathf.Max(a.r, b.r), Mathf.Max(a.g, b.g), Mathf.Max(a.b, b.b), 1f);

    // The world's light probes hang over the ground; the cellar's renderers sampled them from below and took the surface's
    // night, so faces turned black and each panel came out a little brighter or darker than its neighbour. The cellar's
    // own renderers take the ambient set above instead. People keep their probes. New props are caught every 10 s.
    private static void OwnAmbient()
    {
        _nextProbeSweep = Time.unscaledTime + 10f;
        int changed = 0, total = 0;
        foreach (var r in Object.FindObjectsOfType<MeshRenderer>())
        {
            if (r == null || !Inside.Contains(r.bounds.center)) continue;
            total++;
            if (r.lightProbeUsage == UnityEngine.Rendering.LightProbeUsage.Off) continue;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            changed++;
        }
        changed += MotelCellarLiner.OwnAmbient();
        if (changed > 0 || _ownAmbient < 0)
            Mod.Log("Motel cellar: " + changed + " renderers switched from the world's light probes to the cellar's ambient (" + total + " in the cellar).");
        _ownAmbient = total;
    }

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

    /// <summary>After every Update: the cellar's ambient light while this peer's camera is inside it.</summary>
    internal static void LateTick()
    {
        bool inside = _root != null && _root.activeSelf
            && PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists
            && Inside.Contains(PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform.position);
        if (inside)
        {
            // A value other than the last one written here is the weather's fresh colour.
            if (!_dark || RenderSettings.ambientSkyColor != _wroteSky)
            {
                _sky = RenderSettings.ambientSkyColor;
                _equator = RenderSettings.ambientEquatorColor;
                _ground = RenderSettings.ambientGroundColor;
            }
            RenderSettings.ambientSkyColor = _wroteSky = _sky * CellarAmbient;
            RenderSettings.ambientEquatorColor = Max(_equator * CellarAmbient, MinWalls);
            // The ground colour lights faces that look down; at night it is near black and the ceilings, the slabs' undersides
            // and the stair's head read as a void. They get the sky's share, and never less than a dim floor.
            RenderSettings.ambientGroundColor = Max(Color.Lerp(_ground, _sky, .7f) * CellarAmbient, MinCeilings);
            if (!_dark) Mod.Log("Motel cellar: ambient light at " + (CellarAmbient * 100f).ToString("0") + "% while the camera is in the cellar.");
            if (!_dark) EnterFiltering();
            _dark = true;
            if (Time.unscaledTime >= _nextProbeSweep) OwnAmbient();
        }
        else if (_dark)
        {
            RenderSettings.ambientSkyColor = _sky;
            RenderSettings.ambientEquatorColor = _equator;
            RenderSettings.ambientGroundColor = _ground;
            _dark = false;
            Mod.Log("Motel cellar: ambient light back to the weather's.");
            LeaveFiltering();
        }
    }

    // With the game's anisotropic filtering off, the dug earth blurs into streaks wherever a wall is seen at a grazing angle,
    // along the stair and under the slabs. While the camera is in the cellar, textures that ask for it (the cellar's, see
    // MotelCellarLiner) get it; on leaving, the game's setting comes back.
    private static AnisotropicFiltering? _gameFiltering;

    private static void EnterFiltering()
    {
        if (QualitySettings.anisotropicFiltering != AnisotropicFiltering.Disable) return;
        _gameFiltering = QualitySettings.anisotropicFiltering;
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
        Mod.Log("Motel cellar: anisotropic filtering on for the cellar's textures while the camera is inside (the game's setting is Disable).");
    }

    private static void LeaveFiltering()
    {
        if (_gameFiltering == null) return;
        QualitySettings.anisotropicFiltering = _gameFiltering.Value;
        _gameFiltering = null;
        Mod.Log("Motel cellar: anisotropic filtering back to the game's setting.");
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
        // A dim glow, not a bright disc: the bulbs are weak and dusty.
        glass.SetColor("_BaseColor", Bulb * .55f);
        var root = new GameObject(Name);
        // The liner's dug walls are what the lamps hang on; it builds itself here if it has not yet.
        MotelCellarLiner.Ensure();
        int models = 0;
        foreach (var lamp in Lamps)
        {
            var wall = MotelCellarLiner.Surface(lamp.From, lamp.ToWall, out var onLiner) ? onLiner : lamp.Fallback;
            var inward = -lamp.ToWall;
            Vector3 glowAt;
            try
            {
                glowAt = WallLamp(root.transform, lamp, wall, inward, glass, out bool model);
                if (model) models++;
            }
            catch (Exception error)
            {
                Mod.Error("Motel cellar lamp " + lamp.Id + " failed; a bare bulb hangs in its place: " + error);
                glowAt = BareBulb(root.transform, lamp.Id, wall + inward * .12f, glass);
            }
            var glow = new GameObject("Light-" + lamp.Id);
            glow.transform.SetParent(root.transform, false);
            glow.transform.position = glowAt;
            var light = glow.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = Bulb;
            light.range = lamp.Range;
            light.intensity = lamp.Intensity;
            light.shadows = lamp.Shadows ? LightShadows.Hard : LightShadows.None;
            Lights.Add((light, lamp.Intensity));
        }
        Mod.Log("Motel cellar lights built: " + Lamps.Length + " lamps, " + models + " as wall lamps.");
        return root;
    }

    // The cage lamp on its wall, its bulb glowing and its cable stretched up the wall to the ceiling. Returns where the
    // light goes: just in front of the bulb, so the cage's own bars do not shade it (the lamp casts no shadows either).
    private static Vector3 WallLamp(Transform root, Lamp lamp, Vector3 wall, Vector3 inward, Material glass, out bool model)
    {
        model = false;
        // Fronts come in as the object's +Z (see EXPORT-RULES): the lamp sticks out of the wall along it.
        var body = SecretDAssets.Spawn(Group, "wall_lamp", root, wall, Quaternion.LookRotation(inward));
        if (body == null)
        {
            Mod.Warn("Motel cellar lamp " + lamp.Id + ": no wall lamp model; a bare bulb hangs in its place.");
            return BareBulb(root, lamp.Id, wall + inward * .12f, glass);
        }
        body.name = "Lamp-" + lamp.Id;
        NoShadows(body);
        var bulb = SecretDAssets.Part(body, Group, "wall_lamp", "wall_lamp_bulb");
        Vector3 glowAt;
        if (bulb != null)
        {
            NoShadows(bulb);
            foreach (var r in bulb.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = glass;
            glowAt = Bounds(bulb).center + inward * .06f;
        }
        else
        {
            Mod.Warn("Motel cellar lamp " + lamp.Id + ": the lamp model has no bulb; the light sits in front of its cage.");
            glowAt = Bounds(body).center + inward * .1f;
        }
        var cable = SecretDAssets.Part(body, Group, "wall_lamp", "wall_lamp_cable");
        if (cable != null && !lamp.Cable)
        {
            cable.SetActive(false);
            Mod.Log("Motel cellar lamp " + lamp.Id + ": mounted without its cable.");
        }
        else if (cable != null)
        {
            NoShadows(cable);
            Stretch(cable, lamp.Ceiling, lamp.Id);
        }
        else Mod.Warn("Motel cellar lamp " + lamp.Id + ": the lamp model has no cable.");
        var size = Bounds(body).size;
        Mod.Log("Motel cellar lamp " + lamp.Id + " on the wall at " + wall.ToString("F2") + ", facing " + inward + ", " + size.ToString("F2")
            + " m, bulb " + (bulb != null) + ", cable " + (cable != null) + ".");
        model = true;
        return glowAt;
    }

    // The cable is modelled one metre long, straight up; it is stretched along the axis that points up until its top
    // meets the ceiling, its foot staying where the model put it.
    private static void Stretch(GameObject cable, float ceiling, string id)
    {
        var before = Bounds(cable);
        float height = before.size.y;
        if (height < .05f)
        {
            Mod.Warn("Motel cellar lamp " + id + ": the cable is only " + height.ToString("0.000") + " m tall; left as modelled.");
            return;
        }
        float want = ceiling - before.min.y;
        if (want <= .02f)
        {
            Mod.Warn("Motel cellar lamp " + id + ": the cable's foot at " + before.min.y.ToString("0.00") + " is not under the ceiling at "
                + ceiling.ToString("0.00") + "; left as modelled.");
            return;
        }
        var t = cable.transform;
        int axis = 0;
        float best = 0f;
        for (int i = 0; i < 3; i++)
        {
            var local = Vector3.zero;
            local[i] = 1f;
            float up = Mathf.Abs(Vector3.Dot(t.TransformDirection(local).normalized, Vector3.up));
            if (up <= best) continue;
            best = up;
            axis = i;
        }
        var scale = t.localScale;
        scale[axis] *= want / height;
        t.localScale = scale;
        var after = Bounds(cable);
        t.position += Vector3.up * (before.min.y - after.min.y);
        Mod.Log("Motel cellar lamp " + id + ": cable stretched from " + height.ToString("0.00") + " to " + want.ToString("0.00") + " m, up to "
            + ceiling.ToString("0.00") + ".");
    }

    private static Vector3 BareBulb(Transform root, string id, Vector3 at, Material glass)
    {
        var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        bulb.name = "Bulb-" + id;
        Object.Destroy(bulb.GetComponent<Collider>());
        bulb.transform.SetParent(root, false);
        bulb.transform.position = at;
        bulb.transform.localScale = Vector3.one * .045f;
        var renderer = bulb.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = glass;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return at + Vector3.down * .08f;
    }

    private static void NoShadows(GameObject go)
    {
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static Bounds Bounds(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        var b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
        return b;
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
        _dark = false;
        _nextProbeSweep = 0;
        _ownAmbient = -1;
        LeaveFiltering();
    }
}
