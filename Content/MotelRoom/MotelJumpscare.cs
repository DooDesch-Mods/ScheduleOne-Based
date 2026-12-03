using System;
using System.Collections.Generic;
using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The first time a player reaches the foot of the cellar's lower flight, the bulbs stutter, Mr. Vance stands one metre in
// front of the player's face for a third of a second, the camera shakes and a screech plays. Once per player and save:
// the host records the player in the cellar's SeenBy. It runs on the peer whose player walks down, so in co-op each
// player gets it once on their own screen.
internal static class MotelJumpscare
{
    private static readonly Vector3 Foot = new(-73.45f, MotelCellar.CellarFloor, 79.0f);
    private const float Reach = 1.0f, Show = .35f, FaceDistance = .45f, FaceDrop = .04f;
    private const string BakedPrefix = "Based_VanceBaked_";

    private static bool _doneHere;
    private static GameObject? _apparition;
    private static float _hideAt;
    private static AudioClip? _screech;
    private static AudioSource? _source;

    internal static void Tick()
    {
        if (_apparition != null && Time.time >= _hideAt) HideApparition();
        if (_doneHere) return;
        var state = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId);
        if (state.Stage != UpgradeStage.Complete) return;
        var player = Il2CppScheduleOne.PlayerScripts.Player.Local;
        if (player == null) return;
        string id = NativeBus.LocalPlayerId;
        if (id.Length > 0 && state.SeenBy.Contains(id))
        {
            _doneHere = true;
            Mod.Log("Cellar scare: " + id + " had it already in this save.");
            return;
        }
        // The player's transform sits about a metre above the feet: on the cellar floor or the flight's last steps it
        // stands 0.3 to 1.6 m above the floor, on the landing higher.
        var at = player.transform.position;
        float above = at.y - Foot.y;
        if (above < .3f || above > 1.6f || new Vector2(at.x - Foot.x, at.z - Foot.z).magnitude > Reach) return;
        Play(Show, record: true);
    }

    // `record` sends the one-time event to the host; the debug replay leaves the save alone.
    internal static void Play(float seconds, bool record)
    {
        _doneHere = true;
        if (record)
        {
            var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == MotelDefinition.BaseId);
            if (site != null) Secrets.MarkSeen(site, MotelDefinition.CellarId);
            else Mod.Warn("Cellar scare not recorded: the motel site is not registered.");
        }
        MotelCellarLights.Flicker(1.4f);
        bool shown = ShowApparition(seconds);
        bool shaken = Shake();
        bool heard = Screech();
        Mod.Log("Cellar scare played for " + NativeBus.LocalPlayerId + (record ? "" : " (replay)") + ": apparition " + shown + ", shake " + shaken + ", sound " + heard + ".");
    }

    // A frozen copy of Mr. Vance, standing, baked from his drawn parts: his face fills the view a hand's breadth away.
    private static bool ShowApparition(float seconds)
    {
        bool shown = false;
        MotelVanceModel.WithStandingPose(() => shown = BuildApparition(seconds));
        return shown;
    }

    private static bool BuildApparition(float seconds)
    {
        HideApparition();
        var native = MotelVance.Native;
        if (native?.Avatar == null)
        {
            Mod.Warn("Cellar scare without the apparition: Mr. Vance is not in this save yet.");
            return false;
        }
        if (!PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists)
        {
            Mod.Warn("Cellar scare without the apparition: no player camera.");
            return false;
        }
        var camera = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform;
        var root = new GameObject("Based_VanceApparition");
        var avatarRoot = native.Avatar.transform;
        root.transform.SetPositionAndRotation(avatarRoot.position, avatarRoot.rotation);
        var used = new List<string>();
        var skipped = new List<string>();
        // Skinned parts (body, clothes) are baked in their current pose; plain mesh parts on his bones (eyes, hair,
        // head lamp, accessories) are copied as they are.
        // Lower levels of detail would draw over level 0 in the same place.
        var lower = new HashSet<IntPtr>();
        foreach (var group in native.Avatar.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (var r in lods[i].renderers)
                    if (r != null) lower.Add(r.Pointer);
        }
        foreach (var renderer in native.Avatar.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null) continue;
            if (lower.Contains(renderer.Pointer))
            {
                skipped.Add(renderer.name + " (lower detail)");
                continue;
            }
            if (!renderer.gameObject.activeInHierarchy || !renderer.enabled)
            {
                skipped.Add(renderer.name + " (off)");
                continue;
            }
            Mesh? mesh;
            if (renderer.TryCast<SkinnedMeshRenderer>() is { } skinned)
            {
                if (skinned.sharedMesh == null)
                {
                    skipped.Add(renderer.name + " (no mesh)");
                    continue;
                }
                mesh = new Mesh { name = BakedPrefix + skinned.name };
                skinned.BakeMesh(mesh, true);
            }
            else if (renderer.TryCast<MeshRenderer>() != null)
            {
                mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null)
                {
                    skipped.Add(renderer.name + " (no mesh)");
                    continue;
                }
            }
            else
            {
                skipped.Add(renderer.name + " (" + renderer.GetIl2CppType().Name + ")");
                continue;
            }
            var part = new GameObject(renderer.name);
            part.transform.SetPositionAndRotation(renderer.transform.position, renderer.transform.rotation);
            // A baked mesh already carries the part's scale; a copied one takes it from the transform.
            if (!mesh.name.StartsWith(BakedPrefix, System.StringComparison.Ordinal)) part.transform.localScale = renderer.transform.lossyScale;
            part.transform.SetParent(root.transform, true);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var copy = part.AddComponent<MeshRenderer>();
            copy.sharedMaterials = renderer.sharedMaterials;
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            copy.SetPropertyBlock(block);
            used.Add(renderer.name);
        }
        if (used.Count == 0)
        {
            Object.Destroy(root);
            Mod.Warn("Cellar scare without the apparition: Mr. Vance has no drawn body parts; left out " + string.Join(", ", skipped) + ".");
            return false;
        }
        Mod.Log("Cellar scare apparition: " + used.Count + " parts (" + string.Join(", ", used) + "); left out "
            + (skipped.Count == 0 ? "nothing" : string.Join(", ", skipped)) + ".");
        var flat = Vector3.ProjectOnPlane(camera.forward, Vector3.up);
        if (flat.sqrMagnitude < .01f) flat = camera.up;
        flat.Normalize();
        var facing = Quaternion.LookRotation(-flat);
        var head = MotelVanceModel.Head ?? native.Avatar.GetComponentInChildren<Animator>(true)?.GetBoneTransform(HumanBodyBones.Head);
        if (head != null)
        {
            // His head right in front of the player's eyes, a little below them; the rest of him hangs below the view.
            var headInRoot = root.transform.InverseTransformPoint(head.position);
            var face = camera.position + flat * FaceDistance + Vector3.down * FaceDrop;
            root.transform.SetPositionAndRotation(face - facing * headInRoot, facing);
            // The stair foot is dark: his face needs its own light, or it is only a black shape. It comes from the front and
            // a little above, so the eye sockets stay readable instead of merging into one dark band like a mask; a neutral
            // white keeps the skin's own grey-green and the milky eye white.
            var glow = new GameObject("FaceGlow");
            glow.transform.SetParent(root.transform, false);
            glow.transform.position = face - flat * .3f + Vector3.up * .1f;
            var light = glow.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(.92f, .92f, .88f);
            light.range = 1.4f;
            light.intensity = 1.6f;
            light.shadows = LightShadows.None;
            _apparition = root;
            _hideAt = Time.time + seconds;
            Mod.Log("Cellar scare: his face at " + FaceDistance.ToString("0.00") + " m in front of the camera (" + (MotelVanceModel.Active ? "own model" : "vanilla look") + ").");
            return true;
        }
        Mod.Warn("Cellar scare: no head bone; the apparition stands on the floor a metre away instead of face to face.");
        var feet = camera.position + flat * 1.0f;
        // He stands on the floor in front of the player; the player's transform sits about a metre above it.
        if (Physics.Raycast(feet + Vector3.up * .5f, Vector3.down, out var ground, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            feet.y = ground.point.y;
        else
        {
            feet.y = camera.position.y - 1.6f;
            Mod.Warn("Cellar scare: no floor under the apparition's spot " + feet + "; it stands 1.6 m under the camera.");
        }
        root.transform.SetPositionAndRotation(feet, facing);
        _apparition = root;
        _hideAt = Time.time + seconds;
        return true;
    }

    private static void HideApparition()
    {
        if (_apparition == null) return;
        // Only the baked meshes belong to the apparition; copied parts share Mr. Vance's own meshes.
        foreach (var filter in _apparition.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh != null && filter.sharedMesh.name.StartsWith(BakedPrefix, System.StringComparison.Ordinal))
                Object.Destroy(filter.sharedMesh);
        Object.Destroy(_apparition);
        _apparition = null;
    }

    private static bool Shake()
    {
        if (!PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists)
        {
            Mod.Warn("Cellar scare without the shake: no player camera.");
            return false;
        }
        PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.StartCameraShake(1.4f, .6f, true);
        return true;
    }

    // A rising scrape over a noise burst, built once in code: the game ships no sound that fits.
    private static bool Screech()
    {
        if (!PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists)
        {
            Mod.Warn("Cellar scare without the sound: no player camera.");
            return false;
        }
        if (_screech == null)
        {
            const int rate = 44100;
            int length = (int)(rate * .7f);
            var data = new float[length];
            var random = new System.Random(1994);
            float phase = 0f, low = 0f;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                float pitch = Mathf.Lerp(160f, 980f, Mathf.Clamp01(t / .45f)) * (1f + .03f * Mathf.Sin(t * 90f));
                phase += pitch / rate;
                float saw = 2f * (phase - Mathf.Floor(phase + .5f));
                float noise = (float)(random.NextDouble() * 2.0 - 1.0);
                low += (noise - low) * .25f;
                float envelope = Mathf.Clamp01(t / .015f) * Mathf.Clamp01((.7f - t) / .25f);
                data[i] = Mathf.Clamp((saw * .55f + low * .6f) * envelope, -1f, 1f);
            }
            _screech = AudioClip.Create("Based_CellarScreech", length, 1, rate, false);
            _screech.SetData(data, 0);
        }
        if (_source == null)
        {
            var holder = new GameObject("Based_CellarScreech");
            Object.DontDestroyOnLoad(holder);
            _source = holder.AddComponent<AudioSource>();
            _source.spatialBlend = 0f;
            _source.playOnAwake = false;
            _source.volume = .75f;
        }
        _source.transform.position = PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance.transform.position;
        _source.PlayOneShot(_screech);
        return true;
    }

    // Debug: lets the scare fire again on this peer.
    internal static void Rearm() => _doneHere = false;

    internal static string Describe()
    {
        var state = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId);
        return "cellar scare: done here=" + _doneHere + ", seen by " + (state.SeenBy.Count == 0 ? "nobody" : string.Join(", ", state.SeenBy)) + ", local id " + NativeBus.LocalPlayerId;
    }

    internal static void Reset()
    {
        HideApparition();
        _doneHere = false;
    }
}
