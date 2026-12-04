using System;
using System.Collections.Generic;
using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The first time a player reaches the foot of the cellar's lower flight, the lamps stutter, Mr. Vance stands right in
// front of the player's face for a little over a second, the camera shakes and a scream-breath sting plays. Once per player and save:
// the host records the player in the cellar's SeenBy. It runs on the peer whose player walks down, so in co-op each
// player gets it once on their own screen.
internal static class MotelJumpscare
{
    private static readonly Vector3 Foot = new(-73.45f, MotelCellar.CellarFloor, 79.0f);
    private const float Reach = 1.0f, Show = 1.1f, FaceDistance = .45f, FaceDrop = .04f;
    internal const float ShowSeconds = Show;
    private const string BakedPrefix = "Based_VanceBaked_";

    private static bool _doneHere;
    private static GameObject? _apparition;
    private static float _hideAt, _shownAt;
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
            _shownAt = Time.time;
            _hideAt = _shownAt + seconds;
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
        _shownAt = Time.time;
        _hideAt = _shownAt + seconds;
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
        Mod.Log("Cellar scare: apparition gone after " + (Time.time - _shownAt).ToString("0.00") + " s.");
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

    // The sting, built once in code (the game ships no sound that fits): a thump with a sharp hiss on the cut, then a
    // ragged scream-breath held while he stands there. The breath is noise through two throat formants, fluttering like a
    // rattle; the scream is three detuned voices that jump up and sag, driven into soft clipping.
    private static bool Screech()
    {
        if (!PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.InstanceExists)
        {
            Mod.Warn("Cellar scare without the sound: no player camera.");
            return false;
        }
        if (_screech == null)
        {
            var data = Sting(SoundRate);
            _screech = AudioClip.Create("Based_CellarScreech", data.Length, 1, SoundRate, false);
            _screech.SetData(data, 0);
#if DEBUG
            DumpWav(data, SoundRate);
#endif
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

    private const int SoundRate = 44100;
    private const float SoundLength = 1.35f;

    internal static float[] Sting(int rate)
    {
        int length = (int)(rate * SoundLength);
        var data = new float[length];
        var random = new System.Random(1994);
        var throatLow = new Band(rate, 850f, 4f);
        var throatHigh = new Band(rate, 2500f, 6f);
        var hiss = new Band(rate, 6000f, 1.2f);
        float a = 0f, b = 0f, c = 0f, rattle = 0f, peak = 0f;
        for (int i = 0; i < length; i++)
        {
            float t = i / (float)rate;
            float noise = (float)(random.NextDouble() * 2.0 - 1.0);
            rattle += ((float)(random.NextDouble() * 2.0 - 1.0) - rattle) * .02f;
            // The hit: a falling low thump and a burst of hiss in the first tenth of a second.
            float thump = Mathf.Sin(2f * Mathf.PI * (48f * t + 1.4f * (1f - Mathf.Exp(-t / .03f)))) * Mathf.Exp(-t / .14f);
            float cut = hiss.Next(noise) * Mathf.Exp(-t / .05f);
            // The scream: up to its pitch within a fifth of a second, sagging a little towards the end.
            float pitch = Mathf.Lerp(420f, 1050f, Smooth(t / .2f)) * (1f - .18f * Smooth((t - .7f) / .6f))
                * (1f + .025f * Mathf.Sin(2f * Mathf.PI * 7f * t) + .04f * rattle);
            a += pitch / rate;
            b += pitch * 1.493f / rate;
            c += pitch * 2.012f / rate;
            float voice = Saw(a) + .6f * Saw(b) + .35f * Mathf.Sin(2f * Mathf.PI * c);
            float voiceEnvelope = Smooth(t / .03f) * (1f - Smooth((t - 1.0f) / .35f));
            // The breath under it, opening with the scream and rattling at about 28 Hz.
            float flutter = .55f + .45f * Mathf.Sin(2f * Mathf.PI * 28f * t + 3f * rattle);
            float breath = (throatLow.Next(noise) + .7f * throatHigh.Next(noise)) * flutter;
            float breathEnvelope = Smooth(t / .02f) * (.6f + .4f * Mathf.Exp(-t / .25f)) * (1f - Smooth((t - 1.05f) / .3f));
            float mix = thump * .9f + cut * .8f + voice * .3f * voiceEnvelope + breath * 1.1f * breathEnvelope;
            data[i] = (float)Math.Tanh(mix * 2.4f);
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }
        if (peak > 0f)
            for (int i = 0; i < length; i++) data[i] *= .9f / peak;
        return data;
    }

    private static float Smooth(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);
    }

    private static float Saw(float phase) => 2f * (phase - Mathf.Floor(phase + .5f));

    // A band-pass biquad (constant peak gain), one sample at a time.
    private sealed class Band
    {
        private readonly float _b0, _b2, _a1, _a2;
        private float _x1, _x2, _y1, _y2;

        internal Band(int rate, float centre, float q)
        {
            float w = 2f * Mathf.PI * centre / rate, alpha = Mathf.Sin(w) / (2f * q), a0 = 1f + alpha;
            _b0 = alpha / a0;
            _b2 = -alpha / a0;
            _a1 = -2f * Mathf.Cos(w) / a0;
            _a2 = (1f - alpha) / a0;
        }

        internal float Next(float x)
        {
            float y = _b0 * x + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
            _x2 = _x1;
            _x1 = x;
            _y2 = _y1;
            _y1 = y;
            return y;
        }
    }

#if DEBUG
    // The sting as a WAV beside the save data, to listen to outside the game.
    private static void DumpWav(float[] data, int rate)
    {
        string path = System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "Based", "cellar-screech.wav");
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            using var writer = new System.IO.BinaryWriter(System.IO.File.Create(path));
            writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + data.Length * 2);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            writer.Write(data.Length * 2);
            foreach (float sample in data) writer.Write((short)Mathf.Clamp(sample * 32767f, -32768f, 32767f));
            Mod.Log("Cellar scare: sting written to " + path + " (" + (data.Length / (float)rate).ToString("0.00") + " s).");
        }
        catch (Exception error)
        {
            Mod.Warn("Cellar scare: the sting could not be written to " + path + ": " + error.Message);
        }
    }
#endif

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
