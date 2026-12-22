using System;
using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Rusty caged wall lamps on the cellar's walls: one in each room, a weak one over the stair's landing and one on each
// side of the passage, each with a short cable stub up the wall. They cast shadows, so the concrete slabs keep their
// light out of the rooms above. Without the Secret D models they fall back to bare bulbs at the same spots. Every peer
// builds them from its own snapshot.
internal static class MotelCellarLights
{
    private const string Name = "Based_MotelCellarLights";
    private const string Group = "cellar";
    private const float CheckInterval = 1f;
    private static readonly Color Bulb = new(1f, .78f, .5f);

    // Where each lamp hangs: a ray from inside the room onto its wall (the dug wall where the liner stands, else the spot
    // given), and its light.
    private sealed record Lamp(string Id, Vector3 From, Vector3 ToWall, Vector3 Fallback, float Range, float Intensity, bool Shadows = true);

    private static readonly Lamp[] Lamps =
    {
        new("annex", new Vector3(-69.6f, -.3f, 78.2f), Vector3.right, new Vector3(MotelCellar.AnnexEast - .015f, -.3f, 78.2f), 4f, .6f),
        // South of his corner on the west wall, so the mattress and the polaroids sit in its pool.
        new("room", new Vector3(-72.6f, -.3f, 83.3f), Vector3.left, new Vector3(-73.86f, -.3f, 83.3f), 2.8f, .8f),
        // On the slot's north wall over the landing, 1.9 m over it, under the annex's slab: from there it also lights the
        // slab's underside over the lower flight, which stayed black and read as a dark wedge in the stair's south wall.
        // No shadows: its light cannot leave the slot anyway.
        new("stair", new Vector3(-73.45f, .2f, 81.15f), Vector3.forward, new Vector3(-73.45f, .2f, MotelCellar.SlotNorth - .002f), 2.6f, .35f, Shadows: false),
        // One weak, grimy lamp on each side of the passage, just west of its clay collar, so both collars read at night.
        // They cast shadows: unshaded, their light would reach the rooms above.
        new("passage-room", new Vector3(-70.25f, -.45f, 82.4f), Vector3.back, new Vector3(-70.25f, -.45f, MotelCellar.RoomSouth + .002f), 3f, .9f),
        new("passage-annex", new Vector3(-70.25f, -.45f, 80f), Vector3.forward, new Vector3(-70.25f, -.45f, MotelCellar.FalseFace - .002f), 3f, .9f)
    };

    // Underground the sky's ambient light still fills the cellar evenly. While this peer's camera is in the cellar, the
    // ambient colours the weather sets are turned down after it ran, so the dim bulbs and his head lamp make the light.
    private const float CellarAmbient = .12f;
    private static readonly Color MinCeilings = new(.42f, .39f, .34f), MinWalls = new(.17f, .16f, .14f);
    private static readonly Bounds Inside = new(new Vector3(-71.0f, -1.0f, 81.2f), new Vector3(5.9f, 2.9f, 10.6f));
    private static readonly Bounds Near = new(new Vector3(-71.0f, .6f, 81.2f), new Vector3(7f, 6.2f, 12f));
    private static Color _sky, _equator, _ground, _wroteSky;
    private static bool _dark;
    private static float _nextProbeSweep;
    private static int _ownAmbient = -1;

    private static Color Max(Color a, Color b) => new(Mathf.Max(a.r, b.r), Mathf.Max(a.g, b.g), Mathf.Max(a.b, b.b), 1f);

    // The world's light probes hang over the ground; the cellar's renderers sampled them from below and took the surface's
    // night, so faces turned black and each panel came out a little brighter or darker than its neighbour. The cellar's
    // own renderers get one fixed underground ambient of their own instead, the same wherever the camera stands, so the
    // stair seen from the annex does not take the night sky's blue: dim on the walls, more on faces that look down, so the
    // ceilings and the slabs' undersides read. People keep their probes. The scene-wide sweep costs 20 to 30 ms, so it runs
    // once each time this peer's camera comes near the cellar; while it stays near, props placed since are caught every 10 s
    // from the colliders inside the cellar.
    private static readonly Bounds Approach = new(Inside.center, Inside.size + new Vector3(60f, 30f, 60f));
    private static bool _near;
    private static readonly System.Collections.Generic.HashSet<int> SeenItems = new();
    private static readonly Color AmbientWalls = new(.05f, .043f, .033f), AmbientCeilings = new(.18f, .155f, .115f);
    // Timber (the passage frame, the lower flight's frame) gets more side light: its posts stand in the open, their feet
    // far below the bulbs, and with the walls' light the dark wood went black from the knee down.
    private const float TimberSide = 2.4f;
    private static UnityEngine.Rendering.SphericalHarmonicsL2? _underground, _undergroundTimber;
    private static bool _undergroundFailed;

    private static void SweepNear()
    {
        bool near = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists
            && Approach.Contains(PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform.position);
        if (!near)
        {
            if (_near) Mod.Log("Motel cellar: camera left the cellar's surroundings; prop sweeps paused.");
            _near = false;
            _nextProbeSweep = Time.unscaledTime + 1f;
            return;
        }
        if (!_near || _ownAmbient < 0)
        {
            _near = true;
            OwnAmbient();
            return;
        }
        _nextProbeSweep = Time.unscaledTime + 10f;
        OwnPlaced();
    }

    // Placed props inside the cellar, found from their colliders; far cheaper than a scene-wide renderer sweep.
    private static void OwnPlaced()
    {
        int changed = 0;
        SeenItems.Clear();
        foreach (var c in Physics.OverlapBox(Inside.center, Inside.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Collide))
        {
            if (c == null) continue;
            var item = c.GetComponentInParent<Il2CppScheduleOne.EntityFramework.BuildableItem>();
            if (item == null || !SeenItems.Add(item.GetInstanceID())) continue;
            foreach (var r in item.GetComponentsInChildren<MeshRenderer>(true))
                if (r != null && Inside.Contains(r.bounds.center) && Own(r)) changed++;
        }
        if (changed > 0) Mod.Log("Motel cellar: " + changed + " renderer(s) of " + SeenItems.Count + " placed prop(s) switched to the cellar's ambient.");
    }

    private static void OwnAmbient()
    {
        _nextProbeSweep = Time.unscaledTime + 10f;
        int changed = 0, total = 0;
        foreach (var r in Object.FindObjectsOfType<MeshRenderer>())
        {
            if (r == null || !Inside.Contains(r.bounds.center)) continue;
            total++;
            if (Own(r)) changed++;
        }
        changed += MotelCellarLiner.OwnAmbient();
        if (changed > 0 || _ownAmbient < 0)
            Mod.Log("Motel cellar: " + changed + " renderers switched from the world's light probes to the cellar's ambient (" + total + " in the cellar, "
                + (_undergroundFailed ? "flat scene ambient" : "fixed underground light") + ").");
        _ownAmbient = total;
    }

    /// <summary>Gives a cellar renderer the cellar's own ambient light. Returns true when it changed.</summary>
    internal static bool Own(Renderer r)
    {
        var custom = UnityEngine.Rendering.LightProbeUsage.CustomProvided;
        if (r.lightProbeUsage == custom || (_undergroundFailed && r.lightProbeUsage == UnityEngine.Rendering.LightProbeUsage.Off)) return false;
        if (_underground == null && !_undergroundFailed) _undergroundFailed = !BuildUnderground();
        if (_undergroundFailed)
        {
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            return true;
        }
        try
        {
            var sh = MotelCellarLiner.IsTimber(r) ? _undergroundTimber!.Value : _underground!.Value;
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.CopySHCoefficientArraysFrom(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Rendering.SphericalHarmonicsL2>(new[] { sh }));
            r.SetPropertyBlock(block);
            r.lightProbeUsage = custom;
        }
        catch (Exception error)
        {
            Mod.Error("Motel cellar: the underground light could not be set on " + r.name + "; the cellar takes the scene's ambient: " + error.Message);
            _undergroundFailed = true;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        }
        return true;
    }

    // Wall light everywhere, plus a light from below for faces that look down. Which way the light's direction points is
    // read back from the harmonics, so the down-facing side gets it.
    private static bool BuildUnderground()
    {
        try
        {
            var dirs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(new[] { Vector3.down, Vector3.up, Vector3.right });
            var res = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color>(3);
            var probe = new UnityEngine.Rendering.SphericalHarmonicsL2();
            probe.AddDirectionalLight(Vector3.up, Color.white, 1f);
            probe.Evaluate(dirs, res);
            var dir = res[0].r > res[1].r ? Vector3.up : Vector3.down;
            float gain = Mathf.Max(res[0].r, res[1].r);
            if (gain < 1e-4f)
            {
                Mod.Warn("Motel cellar: the harmonics gave no light for a test light (" + res[0].r + ", " + res[1].r + "); the cellar takes the scene's ambient.");
                return false;
            }
            var sh = new UnityEngine.Rendering.SphericalHarmonicsL2();
            sh.AddAmbientLight(AmbientWalls);
            sh.AddDirectionalLight(dir, (AmbientCeilings - AmbientWalls) * (1f / gain), 1f);
            sh.Evaluate(dirs, res);
            _underground = sh;
            Mod.Log("Motel cellar: underground light built: ceilings " + Rgb(res[0]) + ", floors " + Rgb(res[1]) + ", walls " + Rgb(res[2]) + ".");
            var timberWalls = AmbientWalls * TimberSide;
            var timber = new UnityEngine.Rendering.SphericalHarmonicsL2();
            timber.AddAmbientLight(timberWalls);
            timber.AddDirectionalLight(dir, (AmbientCeilings - timberWalls) * (1f / gain), 1f);
            timber.Evaluate(dirs, res);
            _undergroundTimber = timber;
            Mod.Log("Motel cellar: underground light for timber built: undersides " + Rgb(res[0]) + ", tops " + Rgb(res[1]) + ", sides " + Rgb(res[2]) + ".");
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Motel cellar: the underground light could not be built; the cellar takes the scene's ambient: " + error);
            return false;
        }
    }

    private static string Rgb(Color c) => "(" + c.r.ToString("0.000") + ", " + c.g.ToString("0.000") + ", " + c.b.ToString("0.000") + ")";

    private static GameObject? _root;
    private static float _next, _flickerUntil, _nextFlicker;
    private static bool? _shown;

    /// <summary>True once the cellar is finished; he lives in it from then on.</summary>
    internal static bool Shown => _shown == true;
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
            if (Time.unscaledTime >= _nextProbeSweep) SweepNear();
            return;
        }
        if (_buildFailed) return;
        _root = Build();
        if (_root == null) _buildFailed = true;
    }

    // The ambient light fades with the camera's height over the stair instead of switching at one line: none above the
    // annex floor (crouching included), the full cellar share once the camera stands at the cellar's eye height. The share
    // is written every frame, so a camera standing on the boundary sees no jump.
    private const float BlendTop = 1.4f, BlendBottom = -.6f;
    private static float _blend;
    private static readonly Dictionary<string, (float At, int Skipped)> BlendLogs = new();

    private static float CellarShare()
    {
        if (_root == null || !_root.activeSelf || !PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists) return 0f;
        return ShareAt(PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform.position);
    }

    /// <summary>The cellar's share of the ambient light for a camera at this point.</summary>
    internal static float ShareAt(Vector3 at) => Near.Contains(at) || MotelTunnel.Contains(at) ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BlendTop, BlendBottom, at.y)) : 0f;

    // Each line at most every 5 s, so a player pacing on the stair's head does not fill the log.
    private static void LogBlend(string line)
    {
        BlendLogs.TryGetValue(line, out var last);
        if (last.At > 0f && Time.unscaledTime - last.At < 5f)
        {
            BlendLogs[line] = (last.At, last.Skipped + 1);
            return;
        }
        Mod.Log(line + (last.Skipped > 0 ? " (" + last.Skipped + " more times in the 5 s before, not logged)" : ""));
        BlendLogs[line] = (Time.unscaledTime, 0);
    }

    /// <summary>After every Update: the cellar's ambient light, faded in by how deep this peer's camera is.</summary>
    internal static void LateTick()
    {
        float share = CellarShare();
        if (share > 0f)
        {
            // A value other than the last one written here is the weather's fresh colour.
            if (!_dark || RenderSettings.ambientSkyColor != _wroteSky)
            {
                _sky = RenderSettings.ambientSkyColor;
                _equator = RenderSettings.ambientEquatorColor;
                _ground = RenderSettings.ambientGroundColor;
            }
            var sky = _sky * CellarAmbient;
            var equator = Max(_equator * CellarAmbient, MinWalls);
            // The ground colour lights faces that look down; at night it is near black and the ceilings, the slabs' undersides
            // and the stair's head read as a void. They get the sky's share, and never less than a dim floor.
            var ground = Max(Color.Lerp(_ground, _sky, .7f) * CellarAmbient, MinCeilings);
            RenderSettings.ambientSkyColor = _wroteSky = Color.Lerp(_sky, sky, share);
            RenderSettings.ambientEquatorColor = Color.Lerp(_equator, equator, share);
            RenderSettings.ambientGroundColor = Color.Lerp(_ground, ground, share);
            if (!_dark && share < 1f) LogBlend("Motel cellar: ambient light fading towards " + (CellarAmbient * 100f).ToString("0") + "% as the camera goes down the stair.");
            if (share >= 1f && _blend < 1f) LogBlend("Motel cellar: ambient light at the cellar's " + (CellarAmbient * 100f).ToString("0") + "%.");
            _dark = true;
        }
        else if (_dark)
        {
            RenderSettings.ambientSkyColor = _sky;
            RenderSettings.ambientEquatorColor = _equator;
            RenderSettings.ambientGroundColor = _ground;
            _dark = false;
            LogBlend("Motel cellar: ambient light back to the weather's.");
        }
        _blend = share;
        // The stair is seen at grazing angles from the annex as well, so the filter covers the annex too.
        bool near = _root != null && _root.activeSelf
            && PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists
            && (Near.Contains(PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform.position)
                || MotelTunnel.Contains(PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform.position));
        if (near && !_filtering) EnterFiltering();
        else if (!near) LeaveFiltering();
    }

    // With the game's anisotropic filtering off, the dug earth blurs into streaks wherever a wall is seen at a grazing angle,
    // along the stair and under the slabs. While the camera is in the cellar or the annex over it, textures that ask for it
    // (the cellar's, see MotelCellarLiner) get it; on leaving, and when the scene ends, the game's setting comes back. The
    // game never saves this setting, so a quit while inside leaves nothing behind. The camera dithers meanwhile as well: the
    // dim lamp pools on dark earth otherwise step into visible rings.
    private static bool _filtering;
    private static AnisotropicFiltering? _gameFiltering;
    private static UnityEngine.Rendering.Universal.UniversalAdditionalCameraData? _ditherCamera;
    private static bool _gameDithering;

    private static void EnterFiltering()
    {
        _filtering = true;
        if (QualitySettings.anisotropicFiltering == AnisotropicFiltering.Disable)
        {
            _gameFiltering = QualitySettings.anisotropicFiltering;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
            Mod.Log("Motel cellar: anisotropic filtering on for the cellar's textures while the camera is inside (the game's setting is Disable).");
        }
        else Mod.Log("Motel cellar: anisotropic filtering left as the game has it (" + QualitySettings.anisotropicFiltering + ").");
        try
        {
            var cam = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.Camera;
            var data = cam != null ? cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>() : null;
            if (data == null) { Mod.Warn("Motel cellar: the player camera has no URP camera data; no dithering against the lamp pools' banding."); return; }
            if (data.dithering) { Mod.Log("Motel cellar: the player camera dithers already."); return; }
            _ditherCamera = data;
            _gameDithering = false;
            data.dithering = true;
            Mod.Log("Motel cellar: camera dithering on while the camera is inside.");
        }
        catch (System.Exception e) { Mod.Error("Motel cellar: camera dithering could not be switched on: " + e.Message); }
    }

    private static void LeaveFiltering()
    {
        if (!_filtering) return;
        _filtering = false;
        if (_gameFiltering != null)
        {
            QualitySettings.anisotropicFiltering = _gameFiltering.Value;
            _gameFiltering = null;
            Mod.Log("Motel cellar: anisotropic filtering back to the game's setting.");
        }
        if (_ditherCamera != null)
        {
            try
            {
                _ditherCamera.dithering = _gameDithering;
                Mod.Log("Motel cellar: camera dithering back to the game's setting.");
            }
            catch (System.Exception e) { Mod.Warn("Motel cellar: camera dithering not restored, the camera is gone: " + e.Message); }
            _ditherCamera = null;
        }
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
        // The cage sits on a short bracket at the wall; an older model also carries a cable stub, shown as modelled.
        var cable = SecretDAssets.Has(Group, "wall_lamp_cable") ? SecretDAssets.Part(body, Group, "wall_lamp", "wall_lamp_cable") : null;
        if (cable != null)
        {
            NoShadows(cable);
            var c = Bounds(cable);
            Mod.Log("Motel cellar lamp " + lamp.Id + ": cable stub as modelled, " + c.size.y.ToString("0.00") + " m up to " + c.max.y.ToString("0.00") + ".");
        }
        else Mod.Log("Motel cellar lamp " + lamp.Id + ": cage on its bracket, no cable.");
        var size = Bounds(body).size;
        Mod.Log("Motel cellar lamp " + lamp.Id + " on the wall at " + wall.ToString("F2") + ", facing " + inward + ", " + size.ToString("F2")
            + " m, bulb " + (bulb != null) + ", cable " + (cable != null) + ".");
        model = true;
        return glowAt;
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
        _blend = 0;
        BlendLogs.Clear();
        _nextProbeSweep = 0;
        _ownAmbient = -1;
        _near = false;
        SeenItems.Clear();
        LeaveFiltering();
    }
}
