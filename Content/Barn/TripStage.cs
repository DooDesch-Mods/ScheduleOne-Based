using Based.Content.MotelRoom;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.FX;
using Il2CppScheduleOne.PlayerScripts;
using MelonLoader;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// What the trips of the Barn share: one place that bends the picture of this peer's own camera, the materials that shine
// through fog, the sounds, and the setting that tames all of it.
//
// The town itself stays where it is. The whole world leans, stretches and hops because the camera sees it through a bent
// view matrix; the bend turns about the eye, so what the player looks at from near stays under the crosshair and nothing
// that is walked on, aimed at or sent to others moves.
internal static class TripStage
{
    private const string Label = "based_barntrip";
    private const int Priority = 21;

    private static MelonPreferences_Entry<bool>? _reduced;

    internal static void Initialize()
    {
        var category = MelonPreferences.CreateCategory("Based", "Based");
        _reduced = category.CreateEntry("ReducedTripEffects", false, "Reduced trip effects",
            "Trips sway, pump and swim far less. For players who feel sick from camera movement.");
    }

#if DEBUG
    internal static void Reduce(bool on)
    {
        if (_reduced != null) _reduced.Value = on;
    }
#endif

    /// <summary>How much the camera may move: 1, or little of it with "Reduced trip effects".</summary>
    internal static float Motion => _reduced is { Value: true } ? .22f : 1f;

    // -------------------------------------------------------------------------------------------------------------------
    // The picture. A trip writes these every frame it runs; what it leaves alone falls back to the normal look.
    // -------------------------------------------------------------------------------------------------------------------

    internal sealed class Picture
    {
        // The world's height about the eye, its lean along the world's x and z for each metre of height, a hop in metres,
        // the turn of the picture in degrees.
        internal float Stretch = 1f, LeanX, LeanZ, Hop, Roll, Fov;
        // Colour: a filter, saturation and split edges. Swim is the game's own rippling, 1 is what a shroom does.
        internal Color Tint = Color.white;
        internal float Saturation, Split, Swim, Glow, Ripple = 1f;
    }

    private static Picture? _wanted;
    private static bool _held, _bent, _swims;
    private static float _calm = 1f, _baseBlend = .016f, _baseAmplitude = .19f;

    /// <summary>The picture of this frame; the last one to set it wins.</summary>
    internal static void Show(Picture picture) => _wanted = picture;

    /// <summary>True while a menu, a talk or a scene owns the camera; the bends wait for it.</summary>
    internal static bool Occupied
    {
        get
        {
            var camera = PlayerSingleton<PlayerCamera>.Instance;
            return camera.ActiveUIElementCount > 0 || camera.transformOverriden || VanceScene.Active || VanceTrips.Fading;
        }
    }

    internal static void Tick()
    {
        if (_wanted == null && !_held) return;
        if (!Singleton<PostProcessingManager>.InstanceExists || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var post = Singleton<PostProcessingManager>.Instance;
        if (_wanted == null)
        {
            Release();
            return;
        }
        if (!_held)
        {
            _held = true;
            var active = post.GetPsychedelicEffectDataPreset("Active");
            if (active == null) Mod.Warn("Barn trips: the game's preset 'Active' is missing; its usual values are used.");
            else (_baseBlend, _baseAmplitude) = (active.Blend, active.Amplitude);
        }
        _calm = Mathf.MoveTowards(_calm, Occupied && !Scene ? 0f : 1f, Time.deltaTime / .5f);
        var p = _wanted;
        post.ColorFilterController.AddOverride(p.Tint, Priority, Label);
        post.SaturationController.AddOverride(p.Saturation, Priority, Label);
        post.ChromaticAberrationController.AddOverride(p.Split, Priority, Label);
        PlayerSingleton<PlayerCamera>.Instance.FoVChangeSmoother.AddOverride(p.Fov * _calm * Motion, Priority, Label);
        bool swims = p.Swim > .01f;
        if (swims != _swims)
        {
            _swims = swims;
            post.SetPsychedelicEffectActive(swims);
        }
    }

    /// <summary>A trip that moves the camera itself keeps its bends.</summary>
    internal static bool Scene;

    internal static void LateTick()
    {
        var p = _wanted;
        _wanted = null;
        if (p == null || !PlayerSingleton<PlayerCamera>.InstanceExists)
        {
            Straighten();
            return;
        }
        _last = p;
        if (_swims && Singleton<PostProcessingManager>.InstanceExists)
        {
            var picture = Singleton<PostProcessingManager>.Instance.GetActivePsychedelicEffectProperties();
            if (picture != null)
            {
                float tame = Mathf.Lerp(.35f, 1f, Motion);
                picture.Blend = _baseBlend * p.Swim * tame;
                picture.Amplitude = _baseAmplitude * p.Ripple * tame;
            }
        }
        float move = _calm * Motion;
        var camera = PlayerSingleton<PlayerCamera>.Instance.Camera;
        if (camera == null) return;
        bool bends = move > .001f && (Mathf.Abs(p.Stretch - 1f) > .0005f || Mathf.Abs(p.LeanX) > .0005f || Mathf.Abs(p.LeanZ) > .0005f || Mathf.Abs(p.Hop) > .0005f || Mathf.Abs(p.Roll) > .01f);
        if (!bends)
        {
            Straighten();
            return;
        }
        var eye = camera.transform.position;
        var bend = Matrix4x4.identity;
        bend.m01 = p.LeanX * move;
        bend.m11 = 1f + (p.Stretch - 1f) * move;
        bend.m21 = p.LeanZ * move;
        var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, p.Roll * move)) * Matrix4x4.TRS(eye, camera.transform.rotation, Vector3.one).inverse;
        camera.worldToCameraMatrix = view * Matrix4x4.Translate(eye + Vector3.up * p.Hop * move) * bend * Matrix4x4.Translate(-eye);
        _bent = true;
    }

    private static Picture? _last;

    private static void Straighten()
    {
        if (!_bent) return;
        _bent = false;
        if (PlayerSingleton<PlayerCamera>.InstanceExists && PlayerSingleton<PlayerCamera>.Instance.Camera != null) PlayerSingleton<PlayerCamera>.Instance.Camera.ResetWorldToCameraMatrix();
    }

    private static void Release()
    {
        if (!_held) return;
        _held = false;
        Straighten();
        if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.FoVChangeSmoother.RemoveOverride(Label);
        if (!Singleton<PostProcessingManager>.InstanceExists) return;
        var post = Singleton<PostProcessingManager>.Instance;
        post.ColorFilterController.RemoveOverride(Label);
        post.SaturationController.RemoveOverride(Label);
        post.ChromaticAberrationController.RemoveOverride(Label);
        if (_swims) post.SetPsychedelicEffectActive(false);
        _swims = false;
        var normal = post.GetPsychedelicEffectDataPreset("Default");
        if (normal != null) post.SetPsychedelicEffectProperties(normal);
        Mod.Log("Barn trips: the picture is normal again.");
    }

    internal static void Reset()
    {
        _wanted = null;
        Scene = false;
        Release();
        Beings.Clear();
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Things in the air
    // -------------------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, Material> Airy = new();

    /// <summary>A picture that needs no light and that fog does not swallow; its alpha is see-through.</summary>
    internal static Material Air(string name, Texture2D? map, Color colour)
    {
        if (Airy.TryGetValue(name, out var known) && known != null) return known;
        var shader = Shader.Find("Sprites/Default");
        if (shader == null)
        {
            VanceTripKit.WarnOnce("trip-air", "Barn trips: the game has no sprite shader; the pictures in the air glow instead.");
            return VanceTripKit.Glow("air-" + name, colour, 1f, map);
        }
        var material = new Material(shader) { name = "Based_Air_" + name, color = colour };
        if (map != null) material.mainTexture = map;
        material.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Airy[name] = material;
        return material;
    }

    /// <summary>A flat picture, one metre wide, without a collider; it faces the way its forward points away from.</summary>
    internal static Transform Quad(Transform? parent, string name, Material material)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return go.transform;
    }

    /// <summary>The ground under a point, seen from some metres above it; false over a hole or on a steep place.</summary>
    internal static bool Ground(Vector3 at, float above, float below, out Vector3 ground)
    {
        ground = at;
        if (!Physics.Raycast(at + Vector3.up * above, Vector3.down, out RaycastHit hit, above + below, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || hit.normal.y < .6f) return false;
        ground = hit.point;
        return true;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The people around
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>A person near the player whose head a trip turns or swells.</summary>
    internal sealed class Being
    {
        internal NativeNpc Npc = null!;
        internal Transform? Head, Neck;
        internal Vector3 HeadSize;
        internal Transform? Worn;
        internal float Weight, Seed;
        internal bool Near;
    }

    private static readonly Dictionary<IntPtr, Being> Beings = new();
    private static float _nextLook;

    /// <summary>The people within reach, looked for twice a second.</summary>
    internal static IEnumerable<Being> People(float reach)
    {
        if (Time.time >= _nextLook)
        {
            _nextLook = Time.time + .5f;
            var eye = VanceJuice.Eye;
            foreach (var being in Beings.Values) being.Near = false;
            var all = Il2CppScheduleOne.NPCs.NPCManager.NPCRegistry;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                var npc = all[i];
                if (npc == null || npc.Avatar == null || !npc.isVisible || npc.isInBuilding || (npc.transform.position - eye).sqrMagnitude > reach * reach) continue;
                if (!Beings.TryGetValue(npc.Pointer, out var being))
                {
                    being = new Being { Npc = npc, Head = VanceTripKit.Bone(npc.Avatar, "Head"), Neck = VanceTripKit.Bone(npc.Avatar, "Neck"), Seed = Beings.Count * 1.37f };
                    if (being.Head == null) VanceTripKit.WarnOnce("trip-head", "Barn trips: " + npc.name + " has no head bone; the head stays as it is.");
                    else being.HeadSize = being.Head.localScale;
                    Beings[npc.Pointer] = being;
                }
                being.Near = true;
            }
        }
        return Beings.Values.Where(b => b.Npc != null && b.Head != null);
    }

    /// <summary>Gives every head its size back and takes off what a trip put on it.</summary>
    internal static void LetPeopleGo()
    {
        foreach (var being in Beings.Values)
        {
            if (being.Head != null) being.Head.localScale = being.HeadSize;
            if (being.Worn != null) Object.Destroy(being.Worn.gameObject);
        }
        Beings.Clear();
        _nextLook = 0f;
    }

    internal static string Describe()
    {
        string F(float v) => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        return "picture: " + (_held ? "held" : "normal") + (_bent ? ", bent" : "") + (_last != null && _held ? " stretch " + F(_last.Stretch) + " lean " + F(_last.LeanX) + "/" + F(_last.LeanZ) + " hop " + F(_last.Hop) + " swim " + F(_last.Swim) : "")
            + ", motion " + F(Motion) + ", people " + Beings.Count;
    }
}
