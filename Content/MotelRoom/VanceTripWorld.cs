using Based.Core;
using HarmonyLib;
using Il2CppScheduleOne.Audio;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// A pocket world far under the map, built on this peer only and without networking (the Backrooms pattern). Each world has
// a slot: slot n sits at Base + n * Spacing along x, so two worlds never overlap. Several players who enter the same slot
// share it, because every peer builds the same rooms at the same coordinates and the game already syncs where players
// stand. Other peers see a player in the pocket band as gone from the surface.
//
// The API: Open(slot, name) builds an empty root and hands it to the caller's builder; Enter(world point, yaw, look)
// teleports the local player in and starts the light override; Leave(world point, yaw) teleports out and gives the light
// back; Close() drops the root. While the player is inside, the game's out-of-bounds warp (y < -20) and the surface zone
// ambience are held off, and every frame the sun and moon are dimmed and the ambient and fog set to the world's Look.
internal static class VanceTripWorld
{
    internal static readonly Vector3 Base = new(-1500f, -3000f, -1500f);
    internal const float Spacing = 600f, Band = 400f;

    /// <summary>The light inside a world: flat ambient and the colour the game's screen fog fades to.</summary>
    internal struct Look
    {
        public Color Ambient;
        public Color Fog;
        public bool KeepSun;
    }

    private static GameObject? _root;
    private static int _slot = -1;
    private static string _name = "";
    private static Look _look;
    private static Light[] _sun = Array.Empty<Light>();
    private static float _rescan;
    private static bool _reflectionKilled;
    private static float _savedReflection;
    private static UnityEngine.Rendering.DefaultReflectionMode _savedReflectionMode;
    private static UnityEngine.Rendering.AmbientMode _savedAmbientMode;
    private static Color _savedAmbient;
    private static float _savedFarClip = -1f;

    /// <summary>True while the local player is inside a pocket world.</summary>
    internal static bool Inside { get; private set; }

    internal static Transform? Root => _root != null ? _root.transform : null;
    internal static int Slot => _slot;
    internal static string Name => _name;

    internal static Vector3 Origin(int slot) => Base + new Vector3(slot * Spacing, 0f, 0f);

    /// <summary>True for a point in the band the pocket worlds use, on any peer.</summary>
    internal static bool InBand(Vector3 p) => p.y < Base.y + Band && p.y > Base.y - Band;

    /// <summary>The world slot a point in the band belongs to, or -1.</summary>
    internal static int SlotOf(Vector3 p) => InBand(p) ? Mathf.RoundToInt((p.x - Base.x) / Spacing) : -1;

    /// <summary>Drops the world built before and returns a fresh root at the slot's origin for the caller to build in.</summary>
    internal static Transform Open(int slot, string name, Look look)
    {
        Close("a new world opens");
        VanceTripKit.SweepCopyMaterials();
        _root = new GameObject("Based_VanceWorld_" + name);
        _root.transform.position = Origin(slot);
        _slot = slot;
        _name = name;
        _look = look;
        Mod.Log("Vance world: '" + name + "' opened in slot " + slot + " at " + Origin(slot) + ".");
        return _root.transform;
    }

    /// <summary>Changes the light of the open world (a room with its own mood).</summary>
    internal static void SetLook(Look look) => _look = look;

    /// <summary>Console: another ambient light for the open world, its lamps scaled by a factor.</summary>
    internal static string TryLook(Color ambient, float lamps)
    {
        if (_root == null) return "trip look: no world is open";
        _look.Ambient = ambient;
        int n = 0;
        foreach (var light in _root.GetComponentsInChildren<Light>(true))
        {
            light.intensity *= lamps;
            n++;
        }
        return "trip look: ambient " + ambient + ", " + n + " lamps times " + lamps;
    }

    internal static void Close(string why)
    {
        if (Inside) Mod.Warn("Vance world: '" + _name + "' closes while the player is still inside (" + why + ").");
        if (_root != null)
        {
            Object.Destroy(_root);
            Mod.Log("Vance world: '" + _name + "' closed (" + why + ").");
        }
        _root = null;
        _slot = -1;
        _name = "";
    }

    /// <summary>Teleports the local player with the feet on a world point, turned to yaw. False when the player is not there to move.</summary>
    internal static bool Put(Vector3 point, float yaw)
    {
        if (!PlayerSingleton<PlayerMovement>.InstanceExists)
        {
            Mod.Warn("Vance world: no teleport to " + point + ", the player's movement is missing.");
            return false;
        }
        PlayerSingleton<PlayerMovement>.Instance.Teleport(point + Vector3.up * .05f, Quaternion.Euler(0f, yaw, 0f), true);
        return true;
    }

    /// <summary>Moves the local player into the open world. The warp guard and the light override start first.</summary>
    internal static bool Enter(Vector3 point, float yaw)
    {
        if (_root == null)
        {
            Mod.Warn("Vance world: enter refused, no world is open.");
            return false;
        }
        Inside = true;
        if (!Put(point, yaw))
        {
            Inside = false;
            return false;
        }
        if (PlayerSingleton<PlayerCamera>.InstanceExists && PlayerSingleton<PlayerCamera>.Instance.Camera != null)
        {
            var camera = PlayerSingleton<PlayerCamera>.Instance.Camera;
            if (_savedFarClip < 0f) _savedFarClip = camera.farClipPlane;
        }
        _savedAmbientMode = RenderSettings.ambientMode;
        _savedAmbient = RenderSettings.ambientLight;
        _rescan = 0f;
        Mod.Log("Vance world: the player entered '" + _name + "' at " + point + ".");
        return true;
    }

    /// <summary>Moves the local player out to a surface point and hands the light back to the game.</summary>
    internal static bool Leave(Vector3 point, float yaw, string why)
    {
        bool was = Inside;
        bool moved = Put(point, yaw);
        Inside = false;
        Restore();
        Mod.Log("Vance world: the player left '" + _name + "' to " + point + " (" + why + (was ? "" : ", was not inside") + (moved ? "" : ", NOT moved") + ").");
        return moved;
    }

    private static void Restore()
    {
        foreach (var light in _sun)
            if (light != null) light.enabled = true;
        _sun = Array.Empty<Light>();
        if (_reflectionKilled)
        {
            RenderSettings.reflectionIntensity = _savedReflection;
            RenderSettings.defaultReflectionMode = _savedReflectionMode;
            _reflectionKilled = false;
        }
        RenderSettings.ambientMode = _savedAmbientMode;
        RenderSettings.ambientLight = _savedAmbient;
        if (_savedFarClip > 0f && PlayerSingleton<PlayerCamera>.InstanceExists && PlayerSingleton<PlayerCamera>.Instance.Camera != null)
            PlayerSingleton<PlayerCamera>.Instance.Camera.farClipPlane = _savedFarClip;
        _savedFarClip = -1f;
    }

    // After the game's environment wrote its sky light for this frame: inside a world the sun and the moon go dark and the
    // ambient and the screen fog take the world's look. The game rewrites all of it every frame, so stopping is enough to
    // give it back; reflection settings and the lights' enabled flags it does not rewrite are restored on leaving.
    internal static void LateTick()
    {
        if (!Inside) return;
        if (Time.unscaledTime >= _rescan)
        {
            _rescan = Time.unscaledTime + 2f;
            var player = PlayerSingleton<PlayerMovement>.InstanceExists ? PlayerSingleton<PlayerMovement>.Instance.transform.root : null;
            var found = new List<Light>();
            foreach (var light in Object.FindObjectsOfType<Light>())
                if (light != null && light.type == LightType.Directional && (player == null || light.transform.root != player)) found.Add(light);
            foreach (var light in _sun)
                if (light != null && !found.Contains(light)) light.enabled = true;
            _sun = found.ToArray();
        }
        foreach (var light in _sun)
            if (light != null) light.enabled = _look.KeepSun;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = _look.Ambient;
        RenderSettings.fog = false;
        Shader.SetGlobalColor("_FogColor", _look.Fog);
        if (!_reflectionKilled)
        {
            _savedReflection = RenderSettings.reflectionIntensity;
            _savedReflectionMode = RenderSettings.defaultReflectionMode;
            RenderSettings.reflectionIntensity = 0f;
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
            _reflectionKilled = true;
        }
    }

    /// <summary>The scene ends: nothing is restored into a dead scene, the flags just fall back.</summary>
    internal static void Reset()
    {
        if (Inside) Mod.Warn("Vance world: the scene changed while the player was inside '" + _name + "'.");
        Inside = false;
        _sun = Array.Empty<Light>();
        _reflectionKilled = false;
        _savedFarClip = -1f;
        _root = null;
        _slot = -1;
        _name = "";
    }

    internal static string Describe() =>
        "world: " + (_root != null ? "'" + _name + "' in slot " + _slot : "none open") + ", player " + (Inside ? "inside" : "outside") + ", " + _sun.Length + " sky lights held";
}

// Vanilla warps the owner back to the NavMesh every frame once the player is below y -20 (Player.Update). Inside a pocket
// world that would throw the player out at once, so the warp is skipped while the flag is set; the pause menu's "Unstuck"
// uses the same method and works again as soon as the player is out. S1API has no hook for the out-of-bounds warp.
[HarmonyPatch(typeof(PlayerMovement), nameof(PlayerMovement.WarpToNavMesh))]
internal static class VanceTripWarpPatch
{
    private static bool Prefix()
    {
        if (!VanceTripWorld.Inside) return true;
        VanceTripKit.WarnOnce("warp", "Vance world: the game's out-of-bounds warp is held off while the player is in the Vance world.");
        return false;
    }
}

// The surface's zone ambience (birds, waves) tests only the camera's x and z, so it would play at full volume under the map.
// It is muted while the local player is in a pocket world. S1API has no hook for zone ambience.
[HarmonyPatch(typeof(AudioZone), nameof(AudioZone.GetFalloffFactor))]
internal static class VanceTripAmbiencePatch
{
    private static void Postfix(ref float __result)
    {
        if (VanceTripWorld.Inside) __result = 0f;
    }
}
