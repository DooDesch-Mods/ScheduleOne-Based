using Based.Content.MotelRoom;
using UnityEngine;
using NativeAvatar = Il2CppScheduleOne.AvatarFramework.Avatar;

namespace Based.Content.SiteCrews;

// The game has no animation for clapping or for hands over the ears, so both are laid over the running animation: after the
// animator has posed the arms, two bones and the triangle to the target aim each hand. Every peer does it on its own.
internal sealed class CrewArms
{
    internal enum Pose { None, Clap, Ears }

    private sealed class Arm
    {
        internal Transform Upper = null!, Fore = null!, Hand = null!;
        internal Transform? Finger, Thumb;
        internal float Side;
    }

    private const float Blend = .25f;
    private readonly Transform _body;
    private readonly Arm? _left, _right;
    private readonly Transform? _head;
    private readonly float _rate = UnityEngine.Random.Range(2.5f, 3.3f);
    private Pose _pose;
    private float _until, _weight, _beat;

    internal CrewArms(NativeAvatar? avatar, Transform body)
    {
        _body = body;
        if (avatar != null)
        {
            _left = ArmOf(avatar, "Left", -1f);
            _right = ArmOf(avatar, "Right", 1f);
            _head = VanceTripKit.Bone(avatar, "Head");
        }
        if (_left == null || _right == null || _head == null)
            Mod.Warn("Crew arms: " + body.name + " has no full set of arm bones; it neither claps nor covers its ears.");
    }

    private static Arm? ArmOf(NativeAvatar avatar, string side, float sign)
    {
        var upper = VanceTripKit.Bone(avatar, side + "Arm");
        var fore = VanceTripKit.Bone(avatar, side + "ForeArm");
        var hand = VanceTripKit.Bone(avatar, side + "Hand");
        if (upper == null || fore == null || hand == null) return null;
        return new Arm
        {
            Upper = upper, Fore = fore, Hand = hand, Side = sign,
            Finger = VanceTripKit.Bone(avatar, side + "HandMiddle1") ?? VanceTripKit.Bone(avatar, side + "HandIndex1"),
            Thumb = VanceTripKit.Bone(avatar, side + "HandThumb2") ?? VanceTripKit.Bone(avatar, side + "HandThumb1")
        };
    }

    internal void Play(Pose pose, float seconds)
    {
        _pose = pose;
        _until = Time.time + seconds;
        _beat = UnityEngine.Random.value;
    }

    internal void LateTick()
    {
        if (_pose == Pose.None || _left == null || _right == null || _head == null) return;
        bool on = Time.time < _until;
        _weight = Mathf.MoveTowards(_weight, on ? 1f : 0f, Time.deltaTime / Blend);
        if (!on && _weight <= 0f) { _pose = Pose.None; return; }
        Vector3 ahead = _body.forward, up = _body.up, right = _body.right;
        if (_pose == Pose.Ears)
        {
            var above = (up - ahead * .25f).normalized;
            Aim(_left, _head.position + up * .1f - right * .17f, above, -right - up * .4f);
            Aim(_right, _head.position + up * .1f + right * .17f, above, right - up * .4f);
            return;
        }
        float before = _beat;
        _beat = Mathf.Repeat(_beat + Time.deltaTime * _rate, 1f);
        // The hands meet at the start of the beat, spring apart and come back.
        float apart = .035f + .13f * Mathf.Pow(Mathf.Sin(_beat * Mathf.PI), .8f);
        var chest = (_left.Upper.position + _right.Upper.position) / 2f + ahead * .33f - up * .1f;
        var fingers = (ahead * .7f + up * .75f).normalized;
        Aim(_left, chest - right * apart, fingers, -right * .7f - up);
        Aim(_right, chest + right * apart, fingers, right * .7f - up);
        if (_beat < before && _weight > .8f) VanceJuice.Hit(chest, .5f, UnityEngine.Random.Range(.88f, 1.15f), VanceTripKit.Clip("clap"), 18f);
    }

    private void Aim(Arm arm, Vector3 target, Vector3 point, Vector3 elbowTo)
    {
        float a = (arm.Fore.position - arm.Upper.position).magnitude, b = (arm.Hand.position - arm.Fore.position).magnitude;
        var to = target - arm.Upper.position;
        float far = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + .01f, a + b - .002f);
        var way = to.normalized;
        var elbow = Vector3.ProjectOnPlane(elbowTo, way).normalized;
        float cos = Mathf.Clamp((a * a + far * far - b * b) / (2f * a * far), -1f, 1f);
        Turn(arm.Upper, arm.Fore, way * cos + elbow * Mathf.Sqrt(1f - cos * cos));
        Turn(arm.Fore, arm.Hand, (arm.Upper.position + way * far - arm.Fore.position).normalized);
        if (arm.Finger == null) return;
        Turn(arm.Hand, arm.Finger, point);
        if (arm.Thumb == null) return;
        // With the thumb towards the body the palm looks inwards.
        var axis = (arm.Finger.position - arm.Hand.position).normalized;
        var thumb = Vector3.ProjectOnPlane(arm.Thumb.position - arm.Hand.position, axis);
        var wanted = Vector3.ProjectOnPlane(-_body.forward, axis);
        if (thumb.sqrMagnitude < 1e-8f || wanted.sqrMagnitude < 1e-6f) return;
        arm.Hand.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(thumb, wanted, axis) * _weight, axis) * arm.Hand.rotation;
    }

    private void Turn(Transform bone, Transform next, Vector3 way)
    {
        var along = next.position - bone.position;
        if (along.sqrMagnitude > 1e-8f)
            bone.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(along, way), _weight) * bone.rotation;
    }
}
