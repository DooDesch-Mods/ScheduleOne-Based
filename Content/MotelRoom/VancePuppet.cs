using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.AvatarFramework;
using Il2CppScheduleOne.AvatarFramework.Animation;
using UnityEngine;
using NativeAvatar = Il2CppScheduleOne.AvatarFramework.Avatar;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// A living copy of an avatar for the trips: the game's own skinned body with its animator switched off, held in a pose and
// bent every frame. Its body is ill the way the Vigil makes the player ill (VanceBadTrip): thin long arms, big hands, eyes
// that swell and pulse, a head that snaps round without a neck getting in its way.
//
// The root stands at the feet and faces its +z. All settings may change per frame before Draw().
internal sealed class VancePuppet
{
    internal readonly GameObject Body;
    internal readonly NativeAvatar Avatar;

    /// <summary>How ill the body is, 0 as the game has it, 1 like the player at the height of a bad trip.</summary>
    internal float Ill = 1f;
    /// <summary>Length of the arms and of the neck against their own.</summary>
    internal float Reach = 1f, NeckLength = 1f;
    /// <summary>How far the eyes stand out, 1 is a bad trip.</summary>
    internal float Eyes = 1f;
    /// <summary>What the head turns to; null leaves it as posed. How fast the snaps come, in seconds between two.</summary>
    internal Vector3? LookAt;
    internal float SnapEvery = .5f, Tilt;
    /// <summary>What a hand reaches for; null lets the arm hang as posed.</summary>
    internal Vector3? LeftTo, RightTo;

    /// <summary>Which way the fingers point while the arm reaches; null leaves the hand as it hangs.</summary>
    internal Vector3? LeftPoint, RightPoint;

    /// <summary>The elbows bend, so a hand also ends on a point that is nearer than the arm is long.</summary>
    internal bool Bends;

    private readonly VanceBadTrip.Limb? _belly, _leftArm, _rightArm, _leftLeg, _rightLeg;
    private readonly VanceBadTrip.Bulge? _leftEye, _rightEye;
    private readonly VanceBadTrip.Part? _headPart;
    private readonly Transform? _head;
    private readonly Vector3 _headAt;
    private readonly Quaternion _faceTurn;
    private readonly Arm? _leftAim, _rightAim;
    private readonly Leg? _leftStep, _rightStep;
    private readonly float _seed;
    private Quaternion _turn, _turnTo;
    private float _nextSnap, _nextColour;
    private bool _turned;

    // An arm that reaches: the way it is posed (in the body's space) and the way it points now.
    private sealed class Arm
    {
        internal Transform Upper = null!, Fore = null!, Hand = null!;
        internal Transform? Finger;
        internal Vector3 UpperPosed, ForePosed, UpperNow, ForeNow, PointNow;
        internal Quaternion HandRest;
        internal float Side;
        internal bool Pointed;
    }

    // A leg that walks: its joints with the turns they are posed in, the foot's turn against the body and its length.
    private sealed class Leg
    {
        internal Transform Upper = null!, Lower = null!, Foot = null!;
        internal Quaternion UpperRest, LowerRest, FootRest;
        internal float Length;
    }

    internal Transform? LeftHand => _leftAim?.Hand;
    internal Vector3 LeftShoulder => _leftAim != null ? _leftAim.Upper.position : Body.transform.position;
    internal Vector3 RightShoulder => _rightAim != null ? _rightAim.Upper.position : Body.transform.position;
    internal Transform? RightHand => _rightAim?.Hand;

    /// <summary>The way the fingers of the right hand point.</summary>
    internal Vector3 RightFingers => _rightAim == null ? Body.transform.forward :
        _rightAim.Finger != null ? (_rightAim.Finger.position - _rightAim.Hand.position).normalized : (_rightAim.Hand.position - _rightAim.Fore.position).normalized;
    internal Transform? Head => _head;

    private VancePuppet(GameObject body, NativeAvatar avatar, string name)
    {
        Body = body;
        Avatar = avatar;
        _seed = UnityEngine.Random.Range(0f, 40f);
        var root = body.transform;
        _belly = VanceBadTrip.Limb.Of(root, name, "Spine", "Spine1");
        _leftArm = VanceBadTrip.Limb.Of(root, name, "LeftArm", "LeftForeArm", "LeftHand");
        _rightArm = VanceBadTrip.Limb.Of(root, name, "RightArm", "RightForeArm", "RightHand");
        _leftLeg = VanceBadTrip.Limb.Of(root, name, "LeftUpLeg", "LeftLeg", "LeftFoot");
        _rightLeg = VanceBadTrip.Limb.Of(root, name, "RightUpLeg", "RightLeg", "RightFoot");
        _leftAim = ArmOf(avatar, "Left");
        _rightAim = ArmOf(avatar, "Right");
        _leftStep = LegOf(avatar, "Left");
        _rightStep = LegOf(avatar, "Right");
        _head = VanceTripKit.Bone(avatar, "Head");
        if (_head != null)
        {
            _headPart = new VanceBadTrip.Part(_head);
            _headAt = _head.localPosition;
            // The head bone's turn against a face that looks along the body's +z.
            _faceTurn = Quaternion.Inverse(root.rotation) * _head.rotation;
            _turn = _turnTo = _head.rotation;
        }
        var eyes = avatar.Eyes;
        if (eyes != null && eyes.LeftEye != null) _leftEye = new VanceBadTrip.Bulge(eyes.LeftEye, 2.3f, _seed) { Lit = false };
        if (eyes != null && eyes.RightEye != null) _rightEye = new VanceBadTrip.Bulge(eyes.RightEye, 3.4f, _seed + 1.9f) { Lit = false };
    }

    private Arm? ArmOf(NativeAvatar avatar, string side)
    {
        var arm = new Arm { Upper = VanceTripKit.Bone(avatar, side + "Arm")!, Fore = VanceTripKit.Bone(avatar, side + "ForeArm")!, Hand = VanceTripKit.Bone(avatar, side + "Hand")! };
        if (arm.Upper == null || arm.Fore == null || arm.Hand == null) return null;
        arm.Finger = VanceTripKit.Bone(avatar, side + "HandMiddle1") ?? VanceTripKit.Bone(avatar, side + "HandIndex1");
        arm.HandRest = arm.Hand.localRotation;
        arm.Side = side == "Left" ? -1f : 1f;
        arm.UpperPosed = Body.transform.InverseTransformDirection(arm.Fore.position - arm.Upper.position).normalized;
        arm.ForePosed = Body.transform.InverseTransformDirection(arm.Hand.position - arm.Fore.position).normalized;
        arm.UpperNow = Body.transform.TransformDirection(arm.UpperPosed);
        arm.ForeNow = Body.transform.TransformDirection(arm.ForePosed);
        return arm;
    }

    /// <summary>Makes the eyes glow red like the player's own on a bad trip.</summary>
    internal void LitEyes()
    {
        if (_leftEye != null) _leftEye.Lit = true;
        if (_rightEye != null) _rightEye.Lit = true;
    }

    private Leg? LegOf(NativeAvatar avatar, string side)
    {
        var leg = new Leg { Upper = VanceTripKit.Bone(avatar, side + "UpLeg")!, Lower = VanceTripKit.Bone(avatar, side + "Leg")!, Foot = VanceTripKit.Bone(avatar, side + "Foot")! };
        if (leg.Upper == null || leg.Lower == null || leg.Foot == null) return null;
        leg.UpperRest = leg.Upper.localRotation;
        leg.LowerRest = leg.Lower.localRotation;
        leg.FootRest = Quaternion.Inverse(Body.transform.rotation) * leg.Foot.rotation;
        leg.Length = (leg.Upper.position - leg.Foot.position).magnitude / Mathf.Max(.01f, Body.transform.lossyScale.y);
        return leg;
    }

    /// <summary>
    /// Puts the legs into a walk for this frame: a whole turn of the phase is two steps, amount 0 stands and 1 strides out.
    /// Returns how far the body sinks with the legs apart, so the standing foot stays on the floor.
    /// </summary>
    internal float Stride(float phase, float amount)
    {
        float widest = 32f * amount;
        Step(_leftStep, phase, widest, amount);
        Step(_rightStep, phase + Mathf.PI, widest, amount);
        float length = _leftStep != null ? _leftStep.Length * Body.transform.lossyScale.y : 0f;
        return length * (1f - Mathf.Cos(Mathf.Sin(phase) * widest * Mathf.Deg2Rad));
    }

    // The thigh swings, the knee bends while the leg comes forward, the sole stays level but for the push at the end.
    private void Step(Leg? leg, float phase, float widest, float amount)
    {
        if (leg == null) return;
        var across = Body.transform.right;
        float lift = Mathf.Max(0f, Mathf.Cos(phase));
        leg.Upper.localRotation = leg.UpperRest;
        leg.Upper.Rotate(across, -Mathf.Sin(phase) * widest - lift * 12f * amount, Space.World);
        leg.Lower.localRotation = leg.LowerRest;
        leg.Lower.Rotate(across, lift * 58f * amount, Space.World);
        leg.Foot.rotation = Quaternion.AngleAxis(lift * 22f * amount, across) * Body.transform.rotation * leg.FootRest;
    }

    // Someone knocked out lies about like a rag doll, and the bones have come away from where they belong. The joints are
    // put back as the player's own body has them; the hips follow once the pose is on.
    private static void PickUp(NativeAvatar source, NativeAvatar avatar, string name)
    {
        var donor = Il2CppScheduleOne.PlayerScripts.Player.Local != null ? Il2CppScheduleOne.PlayerScripts.Player.Local.Avatar : null;
        if (donor == null || donor.Pointer == source.Pointer)
        {
            Mod.Warn("Vance trips: " + name + " does not stand and there is no other body to take the joints from; only the pose is put right.");
            return;
        }
        VanceTripGags.OwnHeadForNow(donor);
        VanceBadTrip.Unbend(donor);
        var joints = new Dictionary<string, Transform>();
        foreach (var t in donor.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("mixamorig", StringComparison.Ordinal)) joints[t.name] = t;
        int put = 0;
        foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
        {
            if (!joints.TryGetValue(t.name, out var from)) continue;
            if (!t.name.EndsWith(":Hips", StringComparison.Ordinal)) t.localPosition = from.localPosition;
            t.localRotation = from.localRotation;
            put++;
        }
        Mod.Log("Vance trips: " + source.name + " lies or sits in the game; its copy " + name + " is stood up, " + put + " joints put back.");
    }

    // The hips so high that the ankles come to rest over the root.
    private static void OntoFeet(NativeAvatar avatar, Transform root)
    {
        var hips = VanceTripKit.Bone(avatar, "Hips");
        var left = VanceTripKit.Bone(avatar, "LeftFoot");
        var right = VanceTripKit.Bone(avatar, "RightFoot");
        if (hips == null || left == null || right == null) return;
        var ankles = root.InverseTransformPoint((left.position + right.position) * .5f);
        hips.position += root.TransformPoint(new Vector3(0f, .09f, 0f)) - root.TransformPoint(ankles);
    }

    /// <summary>
    /// Copies an avatar into the parent at a local point, facing local yaw. Seated, the hips come to rest at seat height and
    /// the feet near the floor. Null (and a log line) when the avatar is missing or cannot be copied.
    /// </summary>
    internal static VancePuppet? Of(NativeAvatar? source, Transform parent, Vector3 at, float yaw, string name, VanceTripKit.Pose pose = VanceTripKit.Pose.Straight, float seat = .5f, float scale = 1f)
    {
        if (source == null)
        {
            Mod.Warn("Vance trips: there is no avatar to copy for " + name + ".");
            return null;
        }
        GameObject? clone = null;
        try
        {
            // The copy is made of the healthy body with its own head; the player's trip bends the original again next frame.
            VanceTripGags.OwnHeadForNow(source);
            VanceBadTrip.Unbend(source);
            clone = Object.Instantiate(source.gameObject);
            clone.name = "Based_Puppet_" + name;
            // The applicators read a parent link that Instantiate does not copy; they are off before their Start runs.
            foreach (var applicator in clone.GetComponentsInChildren<Il2CppScheduleOne.Core.Avatar.AttachmentColorApplicator>(true)) applicator.enabled = false;
            clone.transform.SetParent(parent, false);
            clone.transform.localPosition = at;
            clone.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            clone.transform.localScale = Vector3.one * scale;
            clone.SetActive(true);
            var avatar = clone.GetComponent<NativeAvatar>() ?? clone.GetComponentInChildren<NativeAvatar>(true);
            if (avatar == null)
            {
                Mod.Warn("Vance trips: the copy for " + name + " has no avatar component; it is left out.");
                Object.Destroy(clone);
                return null;
            }
            avatar.CancelInvoke("UpdateAnimationActive");
            avatar.SetVisible(true);
            // Nothing of the game moves the copy any more: no animator, no culling, no hip offset, no gaze, no skin smoother.
            foreach (var animator in clone.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
            foreach (var part in clone.GetComponentsInChildren<AvatarAnimation>(true)) part.enabled = false;
            foreach (var part in clone.GetComponentsInChildren<AvatarLookController>(true)) part.enabled = false;
            foreach (var part in clone.GetComponentsInChildren<AvatarFootstepDetector>(true)) part.enabled = false;
            foreach (var part in clone.GetComponentsInChildren<AvatarEffects>(true)) part.enabled = false;
            avatar.enabled = false;
            // The game does not copy what the body wears along with it; a new face from the emotions would repaint it naked.
            if (avatar.EmotionManager != null) avatar.EmotionManager.enabled = false;
            foreach (var impostor in clone.GetComponentsInChildren<Il2CppScheduleOne.Avatar.Impostors.AvatarImpostor>(true)) impostor.gameObject.SetActive(false);
            foreach (var collider in clone.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            // Nobody talks to a copy.
            foreach (var talk in clone.GetComponentsInChildren<Il2CppScheduleOne.Interaction.InteractableObject>(true)) talk.gameObject.SetActive(false);
            foreach (var body in clone.GetComponentsInChildren<Rigidbody>(true)) body.isKinematic = true;
            foreach (var detail in clone.GetComponentsInChildren<LODGroup>(true)) detail.ForceLOD(0);
            foreach (var skin in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true)) skin.updateWhenOffscreen = true;
            // Mr. Vance's own model is off while nobody is in his cellar, and the copy takes that over.
            foreach (var part in clone.GetComponentsInChildren<Renderer>(true)) if (MotelVanceModel.IsOwn(part)) part.enabled = true;
            // The player's own body lies on a layer their camera does not draw.
            foreach (var t in clone.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;
            foreach (string side in new[] { "LeftHand", "RightHand" })
            {
                var hand = VanceTripKit.Bone(avatar, side);
                for (int i = hand != null ? hand.childCount - 1 : -1; i >= 0; i--)
                    if (!hand!.GetChild(i).name.StartsWith("mixamorig", StringComparison.Ordinal)) hand.GetChild(i).gameObject.SetActive(false);
            }

            bool fallen = source.Ragdolled || !VanceTripKit.StandsUpright(source);
            if (fallen) PickUp(source, avatar, name);
            VanceTripKit.Bend(avatar, pose);
            // From a body that lay down, the first pass brings the spine up and only the second one finds left and right.
            if (fallen) VanceTripKit.Bend(avatar, pose);
            var root = clone.transform;
            var hips = VanceTripKit.Bone(avatar, "Hips");
            if (hips != null)
            {
                // Some avatars look against their root's forward; the bones below the root are turned so that +z is the front.
                var front = Vector3.ProjectOnPlane(hips.forward, root.up);
                float off = Vector3.SignedAngle(front, root.forward, root.up);
                if (Mathf.Abs(off) > 90f)
                    for (int i = 0; i < root.childCount; i++) root.GetChild(i).RotateAround(root.position, root.up, 180f);
                if (fallen && pose != VanceTripKit.Pose.Seated) OntoFeet(avatar, root);
                if (pose == VanceTripKit.Pose.Seated) root.position += root.up * (seat * scale - Vector3.Dot(hips.position - root.position, root.up));
            }
            Sicken(source, avatar);
            var puppet = new VancePuppet(clone, avatar, name);
            Mod.Log("Vance trips: puppet " + name + " made of " + source.name + " (" + pose + ").");
            return puppet;
        }
        catch (Exception error)
        {
            Mod.Error("Vance trips: the puppet " + name + " could not be made: " + error);
            if (clone != null) Object.Destroy(clone);
            return null;
        }
    }

    // The grey-green skin of the bad trip, once and for good.
    private static void Sicken(NativeAvatar source, NativeAvatar avatar)
    {
        var skin = source.Effects != null ? source.Effects.SkinColorSmoother.CurrentValue : new Color(.7f, .55f, .45f);
        float grey = skin.grayscale;
        var sick = Color.Lerp(skin, new Color(grey * 1.05f, grey * 1.25f, grey * 1.02f, 1f), .7f);
        if (avatar.Appearance != null) avatar.Appearance.SetSkinColor(sick);
    }

    internal void Feel(string emotion)
    {
        var manager = Avatar != null ? Avatar.EmotionManager : null;
        if (manager == null) return;
        try
        {
            Il2CppScheduleOne.AvatarFramework.Emotions.AvatarEmotionPreset? wanted = null;
            foreach (var preset in manager.EmotionPresetList)
                if (preset.PresetName == emotion) wanted = preset;
            if (wanted == null)
            {
                Mod.Warn("Vance trips: the game has no emotion '" + emotion + "'; the face stays as it is.");
                return;
            }
            // Putting on a face repaints the body with the clothes the copy knows of, which are none: they are kept and put back.
            var skins = Avatar!.Appearance != null ? Avatar.Appearance._bodyMeshes : null;
            var worn = skins is { Length: > 0 } ? new Material(skins[0].material) : null;
            float foot = skins is { Length: > 0 } ? skins[0].GetBlendShapeWeight(2) : 0f;
            manager.SetEmotion(wanted);
            if (skins == null || worn == null) return;
            foreach (var skin in skins)
            {
                skin.sharedMaterial = worn;
                skin.SetBlendShapeWeight(2, foot);
            }
        }
        catch (Exception error)
        {
            Mod.Warn("Vance trips: the face '" + emotion + "' could not be put on: " + error.Message);
        }
    }

    /// <summary>Turns the face to its target at once, without a snap.</summary>
    internal void FaceNow() => _nextSnap = 0f;

    internal void Draw() => Draw(true);

    /// <summary>The same for a body whose bones somebody else has just set: the arms stay where they are.</summary>
    internal void DrawPosed() => Draw(false);

    private void Draw(bool aims)
    {
        if (Body == null || !Body.activeInHierarchy) return;
        float now = Time.time + _seed;
        float fit = Mathf.SmoothStep(0f, 1f, (Mathf.Sin(now * .62f) - .55f) / .35f);
        float beat = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 5.2f)), 6f) + .6f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 5.2f - 1.1f)), 6f);
        float breath = .5f + .5f * Mathf.Sin(now * 1.7f);
        Vector3 Bone(float thick, float length) => new(Mathf.Lerp(1f, thick, Ill), length, Mathf.Lerp(1f, thick, Ill));

        if (aims)
        {
            Aim(_leftAim, LeftTo, LeftPoint);
            Aim(_rightAim, RightTo, RightPoint);
        }
        _belly?.Shape(false, new Vector3(1f + Ill * (.1f + .12f * breath), 1f, 1f + Ill * (.22f + .3f * breath)), Vector3.one);
        // Stretched arms get thinner still, as if the same flesh went into the length.
        float thin = Mathf.Lerp(.48f, .3f, .5f + .5f * Mathf.Sin(now * .9f)) / Mathf.Sqrt(Mathf.Max(1f, Reach));
        float hand = Mathf.Lerp(1f, 1.8f + .15f * beat, Ill);
        _leftArm?.Shape(false, Bone(thin * 1.1f, Reach), Bone(thin, Reach), Vector3.one * hand);
        _rightArm?.Shape(false, Bone(thin * 1.1f, Reach), Bone(thin, Reach), Vector3.one * hand);
        _leftLeg?.Shape(false, Bone(.72f, 1f), Bone(.5f, 1f), Bone(1.2f, 1f));
        _rightLeg?.Shape(false, Bone(.72f, 1f), Bone(.5f, 1f), Bone(1.2f, 1f));
        DrawHead(1f + Ill * (.05f + .09f * beat));

        bool colour = Time.time >= _nextColour;
        if (colour) _nextColour = Time.time + .05f;
        _leftEye?.Draw(Eyes, fit, colour);
        _rightEye?.Draw(Eyes, fit, colour);
    }

    // The head stands still, then is somewhere else. It turns as far as it has to, neck or no neck.
    private void DrawHead(float size)
    {
        if (_head == null || _headPart == null) return;
        _head.localPosition = _headAt * NeckLength;
        if (LookAt.HasValue || _turned)
        {
            _turned = true;
            if (Time.time >= _nextSnap)
            {
                _nextSnap = Time.time + SnapEvery * UnityEngine.Random.Range(.5f, 1.5f);
                var ahead = LookAt.HasValue ? LookAt.Value - _head.position : Body.transform.forward;
                if (ahead.sqrMagnitude > .0001f)
                {
                    var up = Mathf.Abs(Vector3.Dot(ahead.normalized, Body.transform.up)) > .95f ? Body.transform.forward : Body.transform.up;
                    float jitter = Mathf.Min(1f, SnapEvery) * 5f;
                    _turnTo = Quaternion.LookRotation(ahead, up) * Quaternion.Euler(UnityEngine.Random.Range(-jitter, jitter), UnityEngine.Random.Range(-jitter, jitter), Tilt + UnityEngine.Random.Range(-jitter, jitter) * 1.5f) * _faceTurn;
                }
            }
            _turn = Quaternion.RotateTowards(_turn, _turnTo, Time.deltaTime * 720f);
            var rest = _headPart.Read();
            _headPart.Bend(Vector3.one * size, Quaternion.Inverse(rest) * Quaternion.Inverse(_head.parent.rotation) * _turn);
        }
        else _headPart.Bend(Vector3.one * size, Quaternion.identity);
    }

    private void Aim(Arm? arm, Vector3? target, Vector3? point)
    {
        if (arm == null) return;
        Vector3 upper, fore;
        if (target.HasValue && Bends)
        {
            // Two bones and the triangle they make with the target; the elbow hangs down and a little out.
            float a = (arm.Fore.position - arm.Upper.position).magnitude, b = (arm.Hand.position - arm.Fore.position).magnitude;
            var to = target.Value - arm.Upper.position;
            float far = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + .01f, a + b - .002f);
            var way = to.normalized;
            var elbow = Vector3.ProjectOnPlane(Body.transform.right * (arm.Side * .55f) - Body.transform.up, way).normalized;
            float cos = Mathf.Clamp((a * a + far * far - b * b) / (2f * a * far), -1f, 1f);
            upper = way * cos + elbow * Mathf.Sqrt(1f - cos * cos);
            fore = (way * far - upper * a).normalized;
        }
        else if (target.HasValue)
        {
            var way = (target.Value - arm.Upper.position).normalized;
            // A little sag at the elbow.
            upper = (way - Body.transform.up * .22f).normalized;
            fore = (target.Value - arm.Fore.position).normalized;
        }
        else
        {
            upper = Body.transform.TransformDirection(arm.UpperPosed);
            fore = Body.transform.TransformDirection(arm.ForePosed);
        }
        arm.UpperNow = Vector3.RotateTowards(arm.UpperNow, upper, Time.deltaTime * 3.2f, 0f);
        arm.ForeNow = Vector3.RotateTowards(arm.ForeNow, fore, Time.deltaTime * 4f, 0f);
        Turn(arm.Upper, arm.Fore, arm.UpperNow);
        Turn(arm.Fore, arm.Hand, arm.ForeNow);
        if (arm.Finger == null || !point.HasValue && !arm.Pointed) return;
        if (!arm.Pointed)
        {
            arm.Pointed = true;
            arm.PointNow = (arm.Finger.position - arm.Hand.position).normalized;
        }
        // From the resting hand every frame, so the wrist never winds itself up.
        arm.Hand.localRotation = arm.HandRest;
        var rest = (arm.Finger.position - arm.Hand.position).normalized;
        arm.PointNow = Vector3.RotateTowards(arm.PointNow, point.HasValue ? point.Value.normalized : rest, Time.deltaTime * 6f, 0f);
        Turn(arm.Hand, arm.Finger, arm.PointNow);
    }

    private static void Turn(Transform bone, Transform next, Vector3 way)
    {
        var along = next.position - bone.position;
        if (along.sqrMagnitude > 1e-8f) bone.rotation = Quaternion.FromToRotation(along, way) * bone.rotation;
    }
}
