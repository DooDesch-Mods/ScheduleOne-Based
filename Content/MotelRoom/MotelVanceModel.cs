using System.IO;
using System.Text;
using Based.Core;
using Based.Runtime;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Mr. Vance's own body (Secret D bundle, group "vance", Art/SecretD/vance) on the vanilla avatar's skeleton. The model is
// skinned to the same Mixamo bones; each of its skinned meshes is bound to his live bones by name, with bind poses taken
// from the vanilla body's own, so the vanilla animator, look controller and bone distortions move it. The vanilla body,
// face, hair and clothes are switched off and kept off.
//
// His two clips (kneel_scratch, stand_up) are baked by the bundle build into bone rotations relative to the rest pose in
// the model's root space. While one plays, the animator is off and the clip's frame is put on the bones after every
// Update; once he stands, the animator takes over again.
internal static class MotelVanceModel
{
    private const string Group = "vance";
    private const float HeadTilt = 11f, HeadLead = .25f;

    private enum Mode { Off, Kneel, StandUp, Standing, KneelDown }

    private sealed class Clip
    {
        public string Name = "";
        public float Fps;
        public int Frames;
        public string[] Bones = Array.Empty<string>();
        public Vector3[] Hips = Array.Empty<Vector3>();
        public Quaternion[] Rotations = Array.Empty<Quaternion>();
        public float Length => (Frames - 1) / Fps;
    }

    private sealed class Target
    {
        public string Name = "";
        public Transform Bone = null!;
        public int Depth;
        public Quaternion Rest;
    }

    private static NativeNpc? _native;
    private static Transform? _container;
    private static Animator? _animator;
    private static readonly List<SkinnedMeshRenderer> Ours = new();
    private static readonly List<Renderer> Hidden = new();
    private static readonly HashSet<IntPtr> OurPointers = new();
    private static readonly List<Target> Targets = new();
    private static readonly Dictionary<string, Clip> Clips = new();
    private static readonly Dictionary<string, Dictionary<string, int>> ClipBones = new();
    private static Transform? _hips, _head;
    private static Vector3 _hipsRest;
    // The model's root space in the container's space: rotation alone, and the full matrix for the hips offset.
    private static Quaternion _modelToContainer = Quaternion.identity;
    private static Matrix4x4 _rootToContainer = Matrix4x4.identity;
    private static Mode _mode = Mode.Off;
    private static float _clipStart, _nextScan;
    private static bool _shown = true;
    private static Vector3? _lookAt;
    private static string _state = "not attached";

    private const string OwnPrefix = "Based_Vance_";

    internal static bool Active => Ours.Count > 0;

    /// <summary>A part of his own model, on him or on a copy. On him it is switched off while nobody is near him.</summary>
    internal static bool IsOwn(Renderer part) => part.name.StartsWith(OwnPrefix, StringComparison.Ordinal);
    internal static bool HasLamp { get; private set; }

    /// <summary>Puts the model on Mr. Vance. False (and the vanilla look stays) when anything it needs is missing.</summary>
    internal static bool Attach(NativeNpc native)
    {
        if (ReferenceEquals(_native, native) && Active) return true;
        Detach();
        _native = native;
        try
        {
            if (!SecretDAssets.Available) return Fail("no Secret D models");
            var avatar = native.Avatar;
            _animator = avatar != null ? avatar.GetComponentInChildren<Animator>(true) : null;
            if (avatar == null || _animator == null) return Fail("no avatar or animator");
            _container = _animator.transform;
            var vanilla = VanillaBody(avatar.transform);
            if (vanilla == null) return Fail("no vanilla body mesh with bones");
            var rest = VanillaRest(vanilla, _container);
            if (rest.Count == 0) return Fail("the vanilla body has no readable bind poses");

            var source = SecretDAssets.Find(Group, "vance_body");
            if (source == null) return Fail("no vance_body in the bundle");
            var copy = Object.Instantiate(source.root.gameObject);
            copy.name = "Based_VanceModelImport";
            try
            {
                var skins = copy.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                SkinnedMeshRenderer? body = null;
                foreach (var skin in skins) if (skin.name == "vance_body") body = skin;
                if (body == null || body.sharedMesh == null) return Fail("the vance model has no skinned vance_body mesh");
                if (!Align(body, copy.transform, rest, out var residual)) return Fail("the model's skeleton does not match the vanilla one");
                foreach (var skin in skins)
                    if (skin.sharedMesh != null) Bind(skin, copy.transform, rest);
                if (Ours.Count == 0) return Fail("no skinned mesh could be bound");
                foreach (var foot in Feet) foot.Find(rest);
                LoadClips();
                BuildTargets(rest);
                Hide(avatar.transform);
                _mode = Clips.ContainsKey("kneel_scratch") ? Mode.Kneel : Mode.Standing;
                _clipStart = Time.time;
                if (_mode == Mode.Kneel) _animator.enabled = false;
                _state = "on: " + Ours.Count + " meshes (" + string.Join(", ", Ours.Select(o => o.name.Replace("Based_Vance_", ""))) + "), "
                    + Hidden.Count + " vanilla parts off, clips " + (Clips.Count == 0 ? "none" : string.Join(", ", Clips.Keys))
                    + ", skeleton residual " + residual.ToString("0.000") + " m";
                Mod.Log("Mr. Vance's own model " + _state + ".");
                return true;
            }
            finally
            {
                Object.Destroy(copy);
            }
        }
        catch (Exception error)
        {
            Mod.Error("Mr. Vance's own model failed to attach; he keeps the vanilla look: " + error);
            Detach();
            _state = "failed: " + error.Message;
            return false;
        }
    }

    private static bool Fail(string why)
    {
        Mod.Warn("Mr. Vance keeps the vanilla look: " + why + ".");
        Detach();
        _state = "off: " + why;
        return false;
    }

    internal static void Detach()
    {
        foreach (var r in Ours) if (r != null) Object.Destroy(r.gameObject);
        foreach (var r in Hidden) if (r != null) r.enabled = true;
        if (_animator != null) _animator.enabled = true;
        Ours.Clear();
        Hidden.Clear();
        OurPointers.Clear();
        Targets.Clear();
        _native = null;
        _container = null;
        _animator = null;
        _hips = _head = null;
        foreach (var foot in Feet) foot.Clear();
        _mode = Mode.Off;
        _lookAt = null;
        HasLamp = false;
    }

    internal static void Reset()
    {
        Detach();
        Clips.Clear();
        ClipBones.Clear();
        _cracks = null;
        MotelVanceCracks.Reset();
        _state = "not attached";
    }

    internal static string Describe() => "vance model: " + _state + ", mode " + _mode + ".";

    /// <summary>Every frame from Mr. Vance's tick: keeps the vanilla parts off and his own on while he is shown.</summary>
    internal static void Keep(bool shown)
    {
        if (!Active) return;
        if (Time.unscaledTime >= _nextScan && _native != null && _native.Avatar != null)
        {
            _nextScan = Time.unscaledTime + 2f;
            Hide(_native.Avatar.transform);
        }
        foreach (var r in Hidden) if (r != null && r.enabled) r.enabled = false;
        if (_shown == shown) return;
        _shown = shown;
        foreach (var r in Ours) if (r != null) r.enabled = shown;
    }

    /// <summary>
    /// Starts standing up or kneeling down; the clip runs on its own from here. While he stands up his head turns to
    /// <paramref name="lookAt"/> before his body does.
    /// </summary>
    internal static void SetStanding(bool stand, Vector3? lookAt)
    {
        _lookAt = lookAt;
        if (!Active || _animator == null) return;
        bool standingNow = _mode == Mode.Standing || _mode == Mode.StandUp;
        if (stand == standingNow) return;
        _clipStart = Time.time;
        if (stand)
        {
            _mode = Clips.ContainsKey("stand_up") ? Mode.StandUp : Mode.Standing;
            if (_mode == Mode.Standing) Release();
        }
        else
        {
            _animator.enabled = false;
            _mode = Clips.ContainsKey("stand_up") ? Mode.KneelDown : Mode.Kneel;
        }
        Mod.Log("Mr. Vance's model: " + _mode + ".");
        if ((_mode == Mode.StandUp || _mode == Mode.KneelDown) && Clips.TryGetValue("stand_up", out var clip))
        {
            _cracks ??= MotelVanceCracks.Moments(clip.Bones, clip.Rotations, clip.Frames, clip.Fps);
            // Kneeling down runs the stand-up clip backwards, its cracks too.
            var moments = _mode == Mode.StandUp ? _cracks : _cracks.Select(m => clip.Length - m).OrderBy(m => m).ToArray();
            MotelVanceCracks.Begin(_mode.ToString(), moments, _hips ?? _container!);
        }
    }

    private static float[]? _cracks;

    // ---- his feet -------------------------------------------------------------------------------------------------

    // A foot's ankle and toe bone, and the short jerk that goes on top of the animator's pose.
    private sealed class Foot
    {
        private const float Seconds = .7f;
        public readonly string Side;
        public Transform? Toe;
        public Matrix4x4 ToeHome;
        private Transform? _ankle;
        private Quaternion _written, _before;
        private float _from = -10f, _power;
        private bool _on;

        internal Foot(string side) => Side = side;

        internal void Find(Dictionary<string, (Transform Bone, Matrix4x4 Home)> rest)
        {
            if (rest.TryGetValue("mixamorig:" + Side + "ToeBase", out var toe)) (Toe, ToeHome) = toe;
            else Mod.Warn("Mr. Vance's model: no " + Side + " toe bone.");
            if (rest.TryGetValue("mixamorig:" + Side + "Foot", out var ankle)) _ankle = ankle.Bone;
            else Mod.Warn("Mr. Vance's model: no " + Side + " foot bone; that foot does not jerk.");
        }

        internal void Clear()
        {
            Toe = _ankle = null;
            _on = false;
            _from = -10f;
        }

        internal void Jerk(float degrees) => (_from, _power) = (Time.time, degrees);

        internal void Tick(Vector3 right)
        {
            if (_ankle == null) return;
            // A bone the animator did not write this frame still holds the last jerk; it goes back first.
            if (_on && Quaternion.Angle(_ankle.localRotation, _written) < .01f) _ankle.localRotation = _before;
            float t = (Time.time - _from) / Seconds;
            _on = t >= 0f && t < 1f;
            if (!_on) return;
            _before = _ankle.localRotation;
            float angle = _power * (1f - t) * (1f - t) * Mathf.Abs(Mathf.Cos(t * 13f)) * Mathf.Min(1f, t * 14f);
            _ankle.rotation = Quaternion.AngleAxis(-angle, right) * _ankle.rotation;
            _written = _ankle.localRotation;
        }
    }

    private static readonly Foot[] Feet = { new("Left"), new("Right") };

    /// <summary>The toe bone of a foot and its place at rest in his own space (bone to container).</summary>
    internal static bool Toe(bool left, out Transform? bone, out Matrix4x4 home)
    {
        var foot = Feet[left ? 0 : 1];
        (bone, home) = (foot.Toe, foot.ToeHome);
        return bone != null;
    }

    /// <summary>He jerks a foot up from the ankle; only while the animator holds him.</summary>
    internal static void JerkFoot(bool left, float degrees) => Feet[left ? 0 : 1].Jerk(degrees);

    /// <summary>Where his body looks, level; null without his model.</summary>
    internal static Vector3? Facing
    {
        get
        {
            if (!Active || _container == null) return null;
            var ahead = _container.forward;
            ahead.y = 0f;
            return ahead.sqrMagnitude < .001f ? null : ahead.normalized;
        }
    }

    internal static bool Shown => _shown;

    /// <summary>True while one of his own clips moves him instead of the animator.</summary>
    internal static bool Posing => Active && _mode != Mode.Standing;

    /// <summary>After every Update: the current clip frame, then the crooked head.</summary>
    internal static void LateTick()
    {
        if (!Active || _container == null) return;
        float t = Time.time - _clipStart;
        bool headSet = _animator != null && _animator.enabled;
        switch (_mode)
        {
            case Mode.Kneel:
                headSet |= Pose("kneel_scratch", t, loop: true);
                break;
            case Mode.StandUp:
                if (Clips.TryGetValue("stand_up", out var up) && t < up.Length)
                {
                    headSet |= Pose("stand_up", t, loop: false);
                    LeadWithHead(Mathf.Clamp01(t / HeadLead));
                    MotelVanceCracks.Tick(t);
                }
                else
                {
                    MotelVanceCracks.Tick(float.MaxValue);
                    MotelVanceCracks.End();
                    Pose("stand_up", float.MaxValue, loop: false);
                    _mode = Mode.Standing;
                    _clipStart = Time.time;
                    Release();
                    headSet = false;
                }
                break;
            case Mode.KneelDown:
                if (Clips.TryGetValue("stand_up", out var down) && t < down.Length)
                {
                    headSet |= Pose("stand_up", down.Length - t, loop: false);
                    MotelVanceCracks.Tick(t);
                }
                else
                {
                    MotelVanceCracks.Tick(float.MaxValue);
                    MotelVanceCracks.End();
                    _mode = Mode.Kneel;
                    _clipStart = Time.time;
                    headSet |= Pose("kneel_scratch", 0f, loop: true);
                }
                break;
        }
        if (_mode == Mode.Standing)
            foreach (var foot in Feet) foot.Tick(_container.right);
        if (_head == null) return;
        // The tilt goes on top of a rotation written this frame; on a bone nobody rewrote it would add up.
        if (headSet) _head.localRotation *= Quaternion.Euler(0f, 0f, HeadTilt);
    }

    /// <summary>Puts him in the end pose of stand_up for <paramref name="action"/> (the scare bakes him standing).</summary>
    internal static void WithStandingPose(Action action)
    {
        if (Active && Clips.ContainsKey("stand_up") && _mode != Mode.Standing) Pose("stand_up", float.MaxValue, loop: false);
        action();
    }

    /// <summary>The head bone, for the scare's close-up.</summary>
    internal static Transform? Head => _head;

    /// <summary>His own skinned meshes, for the scare's bake.</summary>
    internal static IReadOnlyList<SkinnedMeshRenderer> Meshes => Ours;

    private static void Release()
    {
        if (_animator == null) return;
        _animator.enabled = true;
        var animation = _native?.Avatar?.Animation;
        if (animation != null) animation.SetCrouched(false);
        else Mod.Warn("Mr. Vance's model: no avatar animation to stand him up after his clip.");
    }

    // The head turns to the player ahead of the clip's body, a jerk rather than a blend.
    private static void LeadWithHead(float weight)
    {
        if (_head == null || _lookAt == null || _container == null) return;
        var to = _lookAt.Value - _head.position;
        if (to.sqrMagnitude < .01f) return;
        var current = _head.rotation;
        // At rest the head looks along the container's forward; turn that forward onto the player.
        var forward = current * Quaternion.Inverse(_container.rotation) * Vector3.forward;
        var turn = Quaternion.FromToRotation(forward, to.normalized);
        float angle = Quaternion.Angle(Quaternion.identity, turn);
        if (angle > 75f) turn = Quaternion.Slerp(Quaternion.identity, turn, 75f / angle);
        _head.rotation = Quaternion.Slerp(current, turn * current, weight * weight);
    }

    // True when the clip wrote the head bone.
    private static bool Pose(string name, float time, bool loop)
    {
        if (!Clips.TryGetValue(name, out var clip) || _container == null || !ClipBones.TryGetValue(name, out var index)) return false;
        int last = clip.Frames - 1;
        float frame = Mathf.Max(0f, Mathf.Min(time, clip.Length + 1f)) * clip.Fps;
        if (loop && last > 0) frame %= last;
        int f = Mathf.Clamp(Mathf.FloorToInt(frame), 0, last);
        int g = Mathf.Min(f + 1, last);
        float k = Mathf.Clamp01(frame - f);
        int stride = clip.Bones.Length;
        var containerRotation = _container.rotation;
        var inverseModel = Quaternion.Inverse(_modelToContainer);
        bool head = false;
        foreach (var target in Targets)
        {
            if (target.Bone == null || !index.TryGetValue(target.Name, out int i)) continue;
            var delta = Quaternion.Slerp(clip.Rotations[f * stride + i], clip.Rotations[g * stride + i], k);
            target.Bone.rotation = containerRotation * (_modelToContainer * delta * inverseModel) * target.Rest;
            if (target.Bone == _head) head = true;
        }
        if (_hips != null)
        {
            var move = Vector3.Lerp(clip.Hips[f], clip.Hips[g], k);
            _hips.position = _container.TransformPoint(_hipsRest + _rootToContainer.MultiplyVector(move));
        }
        return head;
    }

    // ---------------------------------------------------------------- binding

    private static SkinnedMeshRenderer? VanillaBody(Transform avatar)
    {
        SkinnedMeshRenderer? best = null;
        foreach (var skin in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skin.sharedMesh == null || skin.name.StartsWith("Based_", StringComparison.Ordinal)) continue;
            if (skin.name == "Body_LOD0") return skin;
            if (best == null || skin.bones.Length > best.bones.Length) best = skin;
        }
        return best;
    }

    // Each vanilla bone's rest pose as a matrix in the container's space, from the vanilla body's bind poses.
    private static Dictionary<string, (Transform Bone, Matrix4x4 Home)> VanillaRest(SkinnedMeshRenderer vanilla, Transform container)
    {
        var rest = new Dictionary<string, (Transform, Matrix4x4)>();
        var bind = vanilla.sharedMesh.bindposes;
        var bones = vanilla.bones;
        if (bind == null || bones == null || bind.Length != bones.Length)
        {
            Mod.Warn("Mr. Vance's model: the vanilla body has " + (bind?.Length ?? 0) + " bind poses for " + (bones?.Length ?? 0) + " bones.");
            return rest;
        }
        var toContainer = container.worldToLocalMatrix * vanilla.transform.localToWorldMatrix;
        for (int i = 0; i < bones.Length; i++)
            if (bones[i] != null) rest[bones[i].name] = (bones[i], toContainer * bind[i].inverse);
        return rest;
    }

    // Fits the model's skeleton onto the vanilla one: rotation, uniform scale and offset from hips, head and left arm.
    private static bool Align(SkinnedMeshRenderer body, Transform importRoot, Dictionary<string, (Transform Bone, Matrix4x4 Home)> rest, out float residual)
    {
        residual = float.MaxValue;
        var ours = OwnRest(body);
        string[] keys = { "mixamorig:Hips", "mixamorig:Head", "mixamorig:LeftArm" };
        foreach (var key in keys)
            if (!ours.ContainsKey(key) || !rest.ContainsKey(key))
            {
                Mod.Warn("Mr. Vance's model: bone " + key + " is missing on " + (!ours.ContainsKey(key) ? "the model" : "the vanilla body") + ".");
                return false;
            }
        Vector3 o0 = ours[keys[0]], o1 = ours[keys[1]], o2 = ours[keys[2]];
        Vector3 v0 = rest[keys[0]].Home.GetColumn(3), v1 = rest[keys[1]].Home.GetColumn(3), v2 = rest[keys[2]].Home.GetColumn(3);
        float scale = (v1 - v0).magnitude / Mathf.Max(1e-6f, (o1 - o0).magnitude);
        var frameOurs = Quaternion.LookRotation(Vector3.Cross(o2 - o0, o1 - o0), o1 - o0);
        var frameVanilla = Quaternion.LookRotation(Vector3.Cross(v2 - v0, v1 - v0), v1 - v0);
        var turn = frameVanilla * Quaternion.Inverse(frameOurs);
        // Body renderer space to container space.
        var placement = Matrix4x4.TRS(v0 - turn * (o0 * scale), turn, Vector3.one * scale);
        residual = 0f;
        string worst = "";
        foreach (var pair in ours)
        {
            if (!rest.TryGetValue(pair.Key, out var v)) continue;
            float d = (placement.MultiplyPoint3x4(pair.Value) - (Vector3)v.Home.GetColumn(3)).magnitude;
            if (d <= residual) continue;
            residual = d;
            worst = pair.Key;
        }
        var bodyToRoot = importRoot.worldToLocalMatrix * body.transform.localToWorldMatrix;
        _rootToContainer = placement * bodyToRoot.inverse;
        _modelToContainer = _rootToContainer.rotation;
        Mod.Log("Mr. Vance's model: skeleton fitted, scale " + scale.ToString("0.000") + ", largest bone offset " + residual.ToString("0.000") + " m (" + worst + ").");
        if (residual > .05f) Mod.Warn("Mr. Vance's model: bone " + worst + " lies " + residual.ToString("0.000") + " m off the vanilla skeleton; his skin may stretch there.");
        return residual < .25f;
    }

    // The model's own bone positions at rest, in its body renderer's space.
    private static Dictionary<string, Vector3> OwnRest(SkinnedMeshRenderer skin)
    {
        var map = new Dictionary<string, Vector3>();
        var bind = skin.sharedMesh.bindposes;
        var bones = skin.bones;
        for (int i = 0; i < bones.Length && i < bind.Length; i++)
            if (bones[i] != null) map[bones[i].name] = bind[i].inverse.GetColumn(3);
        return map;
    }

    // One of the model's skinned meshes on the live bones. Skinning puts a vertex at bone * bind * v, so for the vertex to
    // land where the fitted model has it at rest, bind = inverse(vanilla rest in container) * (part space in container).
    private static void Bind(SkinnedMeshRenderer skin, Transform importRoot, Dictionary<string, (Transform Bone, Matrix4x4 Home)> rest)
    {
        var bones = skin.bones;
        var partInContainer = _rootToContainer * (importRoot.worldToLocalMatrix * skin.transform.localToWorldMatrix);
        var live = new Transform[bones.Length];
        var bind = new Matrix4x4[bones.Length];
        var missing = new List<string>();
        rest.TryGetValue("mixamorig:Hips", out var hips);
        for (int i = 0; i < bones.Length; i++)
        {
            string name = bones[i] != null ? bones[i].name : "";
            if (!rest.TryGetValue(name, out var v))
            {
                missing.Add(name);
                v = hips;
            }
            live[i] = v.Bone;
            bind[i] = v.Home.inverse * partInContainer;
        }
        var mesh = Object.Instantiate(skin.sharedMesh);
        mesh.name = "Based_" + skin.sharedMesh.name;
        mesh.bindposes = bind;
        mesh.hideFlags |= HideFlags.DontUnloadUnusedAsset;

        var go = new GameObject(OwnPrefix + skin.name);
        go.transform.SetParent(_container, false);
        var renderer = go.AddComponent<SkinnedMeshRenderer>();
        renderer.sharedMesh = mesh;
        renderer.bones = live;
        renderer.rootBone = hips.Bone;
        var materials = skin.sharedMaterials;
        var dressed = new Material[materials.Length];
        for (int m = 0; m < materials.Length; m++)
        {
            var source = materials[m];
            dressed[m] = (source != null ? SecretDAssets.MaterialFor(source.name) : null) ?? source!;
            if (source != null && source.name.StartsWith("vance_lamp_glass", StringComparison.Ordinal)) dressed[m] = DimGlass(dressed[m]);
        }
        renderer.sharedMaterials = dressed;
        renderer.updateWhenOffscreen = true;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        Ours.Add(renderer);
        OurPointers.Add(renderer.Pointer);
        if (skin.name == "vance_lamp") HasLamp = true;
        if (missing.Count > 0) Mod.Warn("Mr. Vance's model: " + skin.name + " uses bones the vanilla skeleton lacks, bound to the hips: " + string.Join(", ", missing.Distinct()) + ".");
    }

    // The head lamp's glass at full glow is a bright disc in the dark ring of its housing and reads as a floating dot from
    // across the room; a weak warm glow keeps it a lamp on his head (the spot light does the lighting).
    private static Material DimGlass(Material glass)
    {
        var m = new Material(glass) { name = glass.name + "_dim" };
        var glow = m.GetColor("_EmissionColor");
        m.SetColor("_EmissionColor", glow * .3f);
        m.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Mod.Log("Mr. Vance's model: head lamp glass glow " + glow + " dimmed to 30%.");
        return m;
    }

    private static void Hide(Transform avatar)
    {
        foreach (var r in avatar.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || OurPointers.Contains(r.Pointer) || HungOnHim(r.transform, avatar)) continue;
            if (Hidden.Any(h => h != null && h.Pointer == r.Pointer)) continue;
            Hidden.Add(r);
            r.enabled = false;
        }
    }

    // What Based hangs on his bones (his nails, what he holds) is no part of the vanilla body.
    private static bool HungOnHim(Transform part, Transform avatar)
    {
        for (var t = part; t != null && t != avatar; t = t.parent)
            if (t.name.StartsWith("Based_", StringComparison.Ordinal)) return true;
        return false;
    }

    private static void BuildTargets(Dictionary<string, (Transform Bone, Matrix4x4 Home)> rest)
    {
        Targets.Clear();
        foreach (var pair in rest)
        {
            var bone = pair.Value.Bone;
            int depth = 0;
            for (var p = bone.parent; p != null && p != _container; p = p.parent) depth++;
            Targets.Add(new Target { Name = pair.Key, Bone = bone, Depth = depth, Rest = pair.Value.Home.rotation });
            if (pair.Key == "mixamorig:Hips")
            {
                _hips = bone;
                _hipsRest = pair.Value.Home.GetColumn(3);
            }
            if (pair.Key == "mixamorig:Head")
            {
                _head = bone;
            }
        }
        // Parents first: a bone's world rotation is set after its parent's.
        Targets.Sort((a, b) => a.Depth.CompareTo(b.Depth));
    }

    // "SDP1", int clipCount; per clip: string name, float fps, int frames, int bones, bone names, then per frame the hips
    // offset (3 floats) and one rotation (4 floats) per bone. Written by BuildSecretDBundle.
    private static void LoadClips()
    {
        if (Clips.Count > 0) return;
        var bytes = SecretDAssets.Bytes("vance_poses");
        if (bytes == null) return;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "SDP1") throw new InvalidDataException("not a pose file");
            int count = reader.ReadInt32();
            for (int c = 0; c < count; c++)
            {
                var clip = new Clip { Name = reader.ReadString(), Fps = reader.ReadSingle(), Frames = reader.ReadInt32() };
                int bones = reader.ReadInt32();
                clip.Bones = new string[bones];
                var index = new Dictionary<string, int>();
                for (int b = 0; b < bones; b++)
                {
                    clip.Bones[b] = reader.ReadString();
                    index[clip.Bones[b]] = b;
                }
                clip.Hips = new Vector3[clip.Frames];
                clip.Rotations = new Quaternion[clip.Frames * bones];
                for (int f = 0; f < clip.Frames; f++)
                {
                    clip.Hips[f] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    for (int b = 0; b < bones; b++)
                        clip.Rotations[f * bones + b] = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                }
                Clips[clip.Name] = clip;
                ClipBones[clip.Name] = index;
                Mod.Log("Mr. Vance's model: clip '" + clip.Name + "' " + clip.Length.ToString("0.00") + " s, " + clip.Frames + " frames, " + bones + " bones.");
            }
        }
        catch (Exception error)
        {
            Clips.Clear();
            ClipBones.Clear();
            Mod.Warn("Mr. Vance's model: his clips did not load (" + error.Message + "); he uses the vanilla crouch.");
        }
    }
}
