using Based.Runtime;
using Il2CppScheduleOne.VoiceOver;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The Sewer King of the throne trip: a giant, ill copy of the game's own King that really walks. He stands up however the
// real one lies about, strides with his own legs, reaches for the player with both arms and screams at them all the time
// with the King's own voice, slowed down until it is no longer a man's.
//
// All points and turns are in the trip world's own space unless a name says otherwise.
internal static class VanceKing
{
    // As high as the nave allows, and smaller where the tunnels' vault comes down.
    private const float NaveScale = 4.4f, PipeScale = 3f;
    // Ground covered by one full turn of the stride (two steps) for each unit of scale.
    private const float CycleLength = 1.8f;

    internal static readonly string[] Shouts =
    {
        "Come back here!", "My chair! Mine!", "I hear your pockets jingle!", "Those teeth are mine!", "Nobody leaves the sewer!",
        "Run! It makes the meat soft!", "I can taste the street on you!", "Sit down! SIT DOWN!",
    };

    private static Transform? _root, _body;
    private static VancePuppet? _puppet;
    private static Light? _glow;
    private static VODatabase? _voice;
    private static float _phase, _yaw, _scale = NaveScale, _pace, _nextNoise, _nextShout, _sway;
    private static int _shout, _noises;

    internal static bool StandIn { get; private set; }
    internal static bool There => _body != null;
    internal static Vector3 At { get; private set; }
    internal static Vector3 World => _root != null ? _root.TransformPoint(At) : Vector3.zero;
    internal static Vector3 HeadWorld => _puppet?.Head != null ? _puppet.Head.position : World + Vector3.up * 1.7f * _scale;

    internal static void Build(Transform root, Vector3 start)
    {
        _root = root;
        At = start;
        _yaw = _phase = _pace = 0f;
        _scale = NaveScale;
        _noises = 0;
        _shout = UnityEngine.Random.Range(0, Shouts.Length);
        _nextShout = Time.time + 7f;
        _nextNoise = Time.time + 2f;
        var king = VanceTripFigures.Find<Il2CppScheduleOne.NPCs.CharacterClasses.SewerKing>();
        var mouth = king != null ? king.VoiceOverEmitter : null;
        if (mouth != null) _voice = mouth._currentDatabase != null ? mouth._currentDatabase : mouth._defaultDatabase;
        if (_voice == null) Mod.Warn("Vance throne: the Sewer King has no voice to scream with; only the noises are left.");
        _puppet = VancePuppet.Of(king != null ? king.Avatar : null, root, start, 0f, "King", scale: NaveScale);
        StandIn = _puppet == null;
        if (_puppet != null)
        {
            _body = _puppet.Body.transform;
            _puppet.Ill = .8f;
            _puppet.Reach = 1.35f;
            _puppet.Eyes = 1.3f;
            _puppet.SnapEvery = .35f;
            _puppet.LitEyes();
            _puppet.Feel("Angry");
        }
        else
        {
            _body = VanceTripFigures.Robed(null, root, start, 0f, "King", sitting: false, scale: NaveScale).transform;
            Mod.Warn("Vance throne: the Sewer King could not be copied; a giant robed figure chases instead.");
        }
        _glow = VanceTripKit.Lamp(_body, "KingGlow", new Vector3(0f, 1.25f, .55f), new Color(1f, .3f, .14f), 13f, 3f);
    }

    /// <summary>Stands and turns to a point; sunk is how deep the feet are under the floor.</summary>
    internal static void Stand(Vector3 player, float sunk, float dt)
    {
        _pace = Mathf.MoveTowards(_pace, 0f, dt * 2.5f);
        Turn(player - At, 200f, dt);
        Pose(player, reach: false, sunk, dt);
    }

    /// <summary>One frame of the hunt: on to a point at a speed, reaching for the player when told to.</summary>
    internal static void Walk(Vector3 to, Vector3 player, float speed, bool reach, float dt)
    {
        var way = to - At;
        way.y = 0f;
        if (way.sqrMagnitude > .0001f)
        {
            At += way.normalized * Mathf.Min(speed * dt, way.magnitude);
            Turn(way, 280f, dt);
        }
        _pace = Mathf.MoveTowards(_pace, way.magnitude > .3f ? Mathf.Clamp(speed / 5.5f, .25f, 1.25f) : 0f, dt * 2.5f);
        float before = Mathf.Cos(_phase);
        _phase += speed * dt * 2f * Mathf.PI / (CycleLength * _scale);
        if (Math.Sign(before) != Math.Sign(Mathf.Cos(_phase)) && _root != null)
        {
            VanceTripKit.Play("stomp", _root, At, 1f, false);
            VanceJuiceMoments.Footfall(World);
            VanceThroneTunnel.Splash(At, .35f);
        }
        Pose(player, reach, 0f, dt);
    }

    private static void Turn(Vector3 way, float speed, float dt)
    {
        way.y = 0f;
        if (way.sqrMagnitude < .01f) return;
        _yaw = Mathf.MoveTowardsAngle(_yaw, Quaternion.LookRotation(way).eulerAngles.y, speed * dt);
    }

    private static void Pose(Vector3 player, bool reach, float sunk, float dt)
    {
        if (_body == null || _root == null) return;
        float room = At.z < 14f ? Mathf.Lerp(NaveScale, PipeScale, Mathf.InverseLerp(8f, 12.5f, Mathf.Abs(At.x))) : PipeScale;
        _scale = Mathf.MoveTowards(_scale, room, dt * 2.2f);
        _body.localScale = Vector3.one * _scale;
        _sway = Mathf.Sin(_phase) * 5f * _pace;
        _body.localRotation = Quaternion.Euler(8f * _pace, _yaw, _sway);
        float drop = _puppet != null ? _puppet.Stride(_phase, Mathf.Min(1.1f, _pace)) : -Mathf.Abs(Mathf.Sin(_phase)) * .3f * _pace;
        _body.localPosition = At + Vector3.down * (sunk + drop);
        if (_glow != null) _glow.intensity = 2.6f + .8f * Mathf.Sin(Time.time * 2.4f);
        if (_puppet == null) return;
        var chest = _root.TransformPoint(player + Vector3.up * 1.3f);
        _puppet.LookAt = chest;
        if (reach)
        {
            // One hand after the other, past the player and back.
            var side = _body.right * Mathf.Sin(Time.time * 5f) * .9f;
            _puppet.LeftTo = chest - side + Vector3.up * .3f;
            _puppet.RightTo = chest + side + Vector3.up * .3f;
        }
        else
        {
            float swing = Mathf.Sin(_phase) * .75f * _pace;
            Vector3 Hanging(int hand) => (_body!.rotation * new Vector3(hand * .22f, -1f, .12f - hand * -swing)) * 3f * _scale;
            _puppet.LeftTo = _puppet.LeftShoulder + Hanging(-1);
            _puppet.RightTo = _puppet.RightShoulder + Hanging(1);
        }
        _puppet.Draw();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The screaming
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Every frame of the hunt: screams, noises in the ears and shouted lines, one after the other without an end.</summary>
    internal static void Rave()
    {
        if (Time.time >= _nextNoise)
        {
            _nextNoise = Time.time + UnityEngine.Random.Range(1.3f, 3f);
            float dice = UnityEngine.Random.value;
            if (dice < .62f) Scream();
            else if (dice < .85f) Growl();
            else
            {
                var kinds = new[] { VanceSounds.Kind.Breath, VanceSounds.Kind.Smack, VanceSounds.Kind.Lick, VanceSounds.Kind.Gasp };
                VanceSounds.Ear(kinds[UnityEngine.Random.Range(0, kinds.Length)], UnityEngine.Random.value < .5f ? -.9f : .9f, .8f);
            }
        }
        if (Time.time >= _nextShout && !VanceTripUi.Talking)
        {
            _nextShout = Time.time + UnityEngine.Random.Range(8f, 12f);
            VanceTripUi.Say(Text.T(VanceThroneTrip.SpeakerKing), Text.T(Shouts[_shout++ % Shouts.Length]), 2.2f);
            Scream();
        }
    }

    private static readonly EVOLineType[] Cries = { EVOLineType.Angry, EVOLineType.Hurt, EVOLineType.VeryHurt, EVOLineType.Scared, EVOLineType.Die, EVOLineType.Grunt, EVOLineType.Command };

    /// <summary>One scream from his mouth: his own voice far too low, or for once far too high, and its echo in the pipes.</summary>
    internal static void Scream(float volume = 1f)
    {
        var clip = Cry();
        if (clip == null)
        {
            Growl();
            return;
        }
        _noises++;
        float pitch = UnityEngine.Random.value < .78f ? UnityEngine.Random.Range(.46f, .62f) : UnityEngine.Random.Range(1.35f, 1.6f);
        var mouth = HeadWorld;
        VanceJuice.Hit(mouth, volume, pitch, clip, 65f);
        // The same cry again a little off, so it is more than one throat.
        VanceJuice.Hit(mouth, volume * .7f, pitch * .88f, clip, 65f);
        VanceJuice.After(.38f, "the echo of a scream", () => VanceJuice.Hit(mouth, volume * .35f, pitch * .97f, clip, 65f));
        float near = VanceJuice.Closeness(mouth, 18f);
        if (near > 0f) VanceJuice.Shake(.35f * near);
    }

    private static AudioClip? Cry()
    {
        if (_voice == null) return null;
        int first = UnityEngine.Random.Range(0, Cries.Length);
        for (int k = 0; k < Cries.Length; k++)
        {
            var clip = _voice.GetRandomClip(Cries[(first + k) % Cries.Length]);
            if (clip != null) return clip;
        }
        VanceTripKit.WarnOnce("king-voice", "Vance throne: the Sewer King's voice has none of the cries; only the noises are left.");
        _voice = null;
        return null;
    }

    private static void Growl()
    {
        _noises++;
        var kinds = new[] { VanceSounds.Kind.Gulp, VanceSounds.Kind.Smack, VanceSounds.Kind.Breath, VanceSounds.Kind.Squelch, VanceSounds.Kind.Scrape, VanceSounds.Kind.Crack };
        VanceJuice.Hit(HeadWorld, 1f, UnityEngine.Random.Range(.42f, .7f), VanceSounds.ClipOf(kinds[UnityEngine.Random.Range(0, kinds.Length)]), 45f);
    }

    /// <summary>A last scream from far below, for whoever got away.</summary>
    internal static void Below(Vector3 at)
    {
        var clip = Cry();
        if (clip != null) VanceJuice.Hit(at, .5f, .42f, clip, 20f);
    }

    internal static void Clear()
    {
        _root = _body = null;
        _puppet = null;
        _glow = null;
    }

    internal static string Describe()
    {
        if (_body == null) return "no King";
        string height = "";
        if (_puppet?.Head != null) height = ", head " + (_puppet.Head.position.y - (_root != null ? _root.position.y : 0f)).ToString("0.0") + " m up";
        return "King " + (StandIn ? "stand-in" : "himself") + " at " + At.ToString("F1") + ", scale " + _scale.ToString("0.0") + height + ", " + _noises + " screams and noises";
    }
}
