using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.Weather;
using MapExpansions;
using UnityEngine;
using UnityEngine.Events;
using static Based.Content.SiteKit;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The vent grate low in the annex's west plinth, on the slope. It is part of the finished annex and looks like any vent.
// Once the cellar waits to be found, amber light comes out through its slats on rainy nights between 20:00 and 04:00 and
// falls on the wet ground, and the player can look through it. Looking finds the cellar, and the light goes for good.
// While the cellar waits, the grate can be looked through at any time; without the light it only tells the player to
// come back on a rainy night.
// Every peer decides from its own snapshot, clock and weather (weather and time are synced by the game); only the
// discovery goes to the host.
internal static class MotelSecret
{
    private const string Name = "Based_MotelSecretLight", LookName = "Based_MotelSecretLook";
    private const float CheckInterval = .5f;
    private const int NightFrom = 2000, NightTo = 400;

    // The grate: 40 cm wide and 25 cm high, its foot clear of the slope where the ground rises to its north end, between the
    // shrub and the roof ladder.
    private const float Face = MotelAnnex.BandWest - .002f;
    private const float GrateSouth = 77.6f, GrateNorth = 78.0f, GrateBottom = -.07f, GrateTop = .18f;
    private const float FrameWidth = .03f;
    private const int Slats = 5;
    private const string Metal = "metal_darkgrey_mat", Dark = "metal light black";
    private static readonly Color Amber = new(1f, .62f, .22f);
    private const float LightIntensity = 2.2f, LightRange = 3.0f;

    // In front of the grate on the slope, where the journal marks it.
    internal static Vector3 VentAt => new(Face - .5f, GrateBottom, (GrateSouth + GrateNorth) * .5f);

    private static GameObject? _root, _look;
    private static Light? _light;
    private static Material? _glow;
    private static float _next;
    private static bool? _shown, _ready;
    private static bool _buildFailed;
    private static string _why = "not checked yet";

#if DEBUG
    // A test shows or hides the light regardless of night, rain and readiness; null leaves it to them.
    internal static bool? Forced;
#endif

    // The grate's geometry on the plinth's face, and with the cellar the same grate on the inside of the cellar's west wall.
    // Boxes without colliders: nothing on the slope's path changes.
    internal static void Grate(CopyDefinition geometry, bool cellar)
    {
        GrateBoxes(geometry, "vent", Face, -1f);
        if (cellar) GrateBoxes(geometry, "vent-inside", MotelCellar.InnerWestFace, 1f);
    }

    // One grate on a wall face at x, standing out towards side (-1 west, +1 east).
    private static void GrateBoxes(CopyDefinition geometry, string id, float x, float side)
    {
        // No two parts face the same way within 2 mm where they overlap: the back plate stays 3 mm inside the frame's
        // edges, the frame reaches 3 mm behind the plate into the plinth, its sides stand between its top and bottom, and
        // the slats start 3 mm in front of the plate's back.
        float X(float depth) => x + side * depth;
        const float inset = .003f;
        Face(geometry, id + "-back", Dark, X(.002f), GrateBottom + inset, GrateSouth + inset, X(.004f), GrateTop - inset, GrateNorth - inset);
        Face(geometry, id + "-frame-bottom", Metal, X(-.001f), GrateBottom, GrateSouth, X(.022f), GrateBottom + FrameWidth, GrateNorth);
        Face(geometry, id + "-frame-top", Metal, X(-.001f), GrateTop - FrameWidth, GrateSouth, X(.022f), GrateTop, GrateNorth);
        Face(geometry, id + "-frame-south", Metal, X(-.001f), GrateBottom + FrameWidth, GrateSouth, X(.022f), GrateTop - FrameWidth, GrateSouth + FrameWidth);
        Face(geometry, id + "-frame-north", Metal, X(-.001f), GrateBottom + FrameWidth, GrateNorth - FrameWidth, X(.022f), GrateTop - FrameWidth, GrateNorth);
        float inner = GrateTop - GrateBottom - 2f * FrameWidth, pitch = inner / Slats;
        for (int i = 0; i < Slats; i++)
        {
            float bottom = GrateBottom + FrameWidth + i * pitch + pitch * .3f;
            Face(geometry, id + "-slat-" + i, Metal, X(.005f), bottom, GrateSouth + FrameWidth, X(.016f), bottom + pitch * .45f, GrateNorth - FrameWidth);
        }
    }

    internal static void Tick()
    {
        if (_light != null && _root != null && _root.activeSelf)
        {
            // A slow uneven flicker, like a bare bulb on a bad cable.
            float t = Time.time;
            float noise = Mathf.PerlinNoise(t * 3.1f, .4f) * .75f + Mathf.PerlinNoise(t * 23f, 2.1f) * .25f;
            float level = .55f + .5f * noise;
            _light.intensity = LightIntensity * level;
            _glow?.SetColor("_BaseColor", Amber * (1.2f + 1.6f * level));
        }
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        bool ready = Ready();
        if (_ready != ready)
        {
            Mod.Log("Motel vent " + (ready ? "can be looked through: the cellar waits to be found" : "is a plain vent: the cellar is not waiting to be found") + ".");
            _ready = ready;
        }
        if (ready && _look == null) _look = BuildLook();
        if (_look != null && _look.activeSelf != ready) _look.SetActive(ready);
        bool show = ShouldShow(out string why);
        if (_shown != show || why != _why)
        {
            if (_shown != show) Mod.Log("Motel secret light " + (show ? "shown" : "hidden") + ": " + why + ".");
            _shown = show;
            _why = why;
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

    private static bool Ready()
    {
#if DEBUG
        if (Forced == true) return true;
#endif
        return Mod.Engine.IsRevealReady(MotelDefinition.BaseId, MotelDefinition.CellarId);
    }

    private static bool ShouldShow(out string why)
    {
#if DEBUG
        if (Forced != null) { why = "forced " + (Forced.Value ? "on" : "off"); return Forced.Value; }
#endif
        if (!Mod.Engine.IsRevealReady(MotelDefinition.BaseId, MotelDefinition.CellarId)) { why = "the cellar is not waiting to be found"; return false; }
        if (!NetworkSingleton<TimeManager>.InstanceExists) { why = "no time manager"; return false; }
        int time = NetworkSingleton<TimeManager>.Instance.CurrentTime;
        if (time < NightFrom && time >= NightTo) { why = "daytime " + time.ToString("0000"); return false; }
        if (!RainsNow(out string weather)) { why = "dry at " + time.ToString("0000") + " (" + weather + ")"; return false; }
        why = "rain at " + time.ToString("0000") + " (" + weather + ")";
        return true;
    }

    // The weather where the player stands, as the game blends it: the target volume's profile, or its neighbour once
    // the blend is past half way.
    internal static bool RainsNow(out string detail)
    {
#if DEBUG
        if (NightRain.Forced != null) { detail = "forced by baseddiag rain"; return NightRain.Forced.Value; }
#endif
        if (!NetworkSingleton<EnvironmentManager>.InstanceExists) { detail = "no environment manager"; return false; }
        var environment = NetworkSingleton<EnvironmentManager>.Instance;
        if (!environment.HasActiveWeatherVolumes()) { detail = "no active weather volume"; return false; }
        environment.GetCurrentWeather(out string active, out string neighbour, out float blend);
        string id = blend >= .5f && !string.IsNullOrEmpty(neighbour) ? neighbour : active;
        var profile = environment.GetWeatherProfile(id);
        detail = "weather " + id + (blend > 0f ? ", blend " + blend.ToString("0.00") : "");
        return profile?.RainSettings?.IsActive == true;
    }

    private static GameObject? Build()
    {
        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null)
        {
            Mod.Warn("Motel secret light skipped: the URP Unlit shader is not loaded.");
            return null;
        }
        var root = new GameObject(Name);
        _glow = new Material(unlit) { name = "Based_SecretVentGlow" };
        _glow.SetColor("_BaseColor", Amber * 2f);

        // The light between the slats: one strip in each gap, just in front of the dark back plate.
        float inner = GrateTop - GrateBottom - 2f * FrameWidth, pitch = inner / Slats;
        float midZ = (GrateSouth + GrateNorth) * .5f, depth = GrateNorth - GrateSouth - 2f * FrameWidth;
        for (int i = 0; i < Slats; i++)
        {
            float gapBottom = GrateBottom + FrameWidth + i * pitch, gapTop = gapBottom + pitch * .3f;
            GlowStrip(root, "gap-" + i, new Vector3(Face - .005f, (gapBottom + gapTop) * .5f, midZ), new Vector3(.001f, gapTop - gapBottom, depth));
        }

        // Outside, low and a little off the wall, so the light falls on the ground in front of the grate.
        var glow = new GameObject("Glow");
        glow.transform.SetParent(root.transform, false);
        glow.transform.position = new Vector3(Face - .4f, GrateBottom, midZ);
        _light = glow.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = Amber;
        _light.range = LightRange;
        _light.intensity = LightIntensity;
        _light.shadows = LightShadows.None;
        Mod.Log("Motel secret light built at the vent in the annex's west plinth, x " + Face.ToString("0.000") + ", z " + GrateSouth + ".." + GrateNorth + ".");
        return root;
    }

    // The look: a trigger in front of the grate, on the layer doors use, so walking and placing pass through it.
    private static GameObject BuildLook()
    {
        float midZ = (GrateSouth + GrateNorth) * .5f;
        var look = new GameObject(LookName);
        int doorLayer = LayerMask.NameToLayer("Door");
        look.layer = doorLayer >= 0 ? doorLayer : 0;
        look.transform.position = new Vector3(Face - .05f, (GrateBottom + GrateTop) * .5f, midZ);
        var box = look.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(.1f, GrateTop - GrateBottom + .1f, GrateNorth - GrateSouth + .1f);
        var interaction = look.AddComponent<InteractableObject>();
        interaction.SetMessage(Based.UI.Text.T("Look through the vent"));
        interaction.SetInteractableState(InteractableObject.EInteractableState.Default);
        interaction.MaxInteractionRange = 2.2f;
        interaction.onInteractStart.AddListener((UnityAction)Look);
        Mod.Log("Motel vent look built at x " + Face.ToString("0.000") + ", z " + GrateSouth + ".." + GrateNorth + ".");
        return look;
    }

    private static void GlowStrip(GameObject root, string name, Vector3 at, Vector3 size)
    {
        var strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
        strip.name = name;
        Object.Destroy(strip.GetComponent<Collider>());
        strip.transform.SetParent(root.transform, false);
        strip.transform.position = at;
        strip.transform.localScale = size;
        var renderer = strip.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = _glow;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static void Look()
    {
        var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == MotelDefinition.BaseId);
        if (site == null)
        {
            Mod.Error("Look through the motel vent lost: the motel site is not registered.");
            return;
        }
        if (_shown != true)
        {
            Mod.Log("The player looked through the motel vent without its light (" + _why + "): told to come back on a rainy night.");
            Based.UI.Notices.Send(Based.UI.Text.T(site.PropertyName), Based.UI.Text.T("Too dark to see anything. Come back on a rainy night."), null, 6f, false);
            return;
        }
        Mod.Log("The player looked through the motel vent.");
        Secrets.Discover(site, MotelDefinition.CellarId);
        _next = 0;
    }

    internal static void Reset()
    {
        _root = null;
        _look = null;
        _ready = null;
        _light = null;
        _glow = null;
        _shown = null;
        _buildFailed = false;
        _next = 0;
        _why = "not checked yet";
    }

    internal static string Describe() =>
        "light " + (_root == null ? "not built" : _root.activeSelf ? "shown" : "hidden") + " (" + _why + "), look "
        + (_look == null ? "not built" : _look.activeSelf ? "active" : "inactive") + ", ready "
        + Mod.Engine.IsRevealReady(MotelDefinition.BaseId, MotelDefinition.CellarId);
}
