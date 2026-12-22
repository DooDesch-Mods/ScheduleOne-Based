using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.Audio;
using Il2CppScheduleOne.AvatarFramework;
using Il2CppScheduleOne.Core.Avatar;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.FX;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Product;
using Il2CppScheduleOne.Tools;
using Il2CppScheduleOne.UI;
using UnityEngine;
using NativeAvatar = Il2CppScheduleOne.AvatarFramework.Avatar;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// What the Vigil does to whoever took it, on top of what the game's own shroom effect already does.
//
// - The body, seen by everybody: swollen eyes that pulse out of step, twitching pupils, a red glow, a pumping and twitching
//   head, a neck that stretches now and then, sick grey skin and a scared face. The game carries the product a player took
//   to every peer (Player.ConsumedProduct), so each peer draws this from there and nothing is sent.
// - The view and the sound of the local player alone: the picture swims and the world sounds dull the whole time, and every
//   25 to 45 seconds a wave comes: the colours tip over, the picture zooms and tilts, the lids fall, the look drags behind,
//   the heart beats and something whispers at the ear.
//
// Nothing here flashes: every change takes at least half a second. The player keeps control at all times, and while a menu,
// a talk or a fade is on screen the wave leaves the camera alone.
// The game has no S1API hook for any of this; its own smoothers take the values under one label and give them back.
internal static class VanceBadTrip
{
    private const string Label = "based_badtrip";
    private const int Priority = 20;
    private const float PollInterval = .5f, WriteInterval = .08f;
    private const float ViewIn = 4f, ViewOut = 2.5f, BodyIn = 3f, BodyOut = 1.5f;
    private const float WaveMin = 25f, WaveMax = 45f, FirstWave = 9f, WaveLength = 10f, WaveIn = 2.5f, WaveOut = 3f;

    /// <summary>Debug: the local player has the effects without the product.</summary>
    internal static bool Force;

    // ---- the view -------------------------------------------------------------------------------------------------
    private static bool _on, _ownPsychedelic, _lookHeld, _speedHeld, _lidsHeld, _heartHeld;
    private static float _level, _wave, _calm = 1f, _waveAt = -1f, _nextWave, _nextPoll, _nextWrite, _tilt;

    /// <summary>The lean of the trip now, in degrees; VanceJuice writes it along with its own turn of the camera.</summary>
    internal static float Tilt => _tilt;
    private static int _waves, _voicesLeft, _side = 1, _lean = 1;
    private static float _nextVoice;
    private static bool _wanted;
    private static AudioLowPassFilter? _dull;
    private static float _baseBlend, _baseAmplitude;

    // Three moods of a wave: the colour the picture tips into, its saturation and which way it zooms. The colours go above
    // one because a tint only takes light away, and the cellar and the sewer have little of it.
    private static readonly (string Name, Color Tint, float Saturation, float Fov)[] Moods =
    {
        ("sick green", new Color(.92f, 1.32f, .66f), 40f, 16f),
        ("blood", new Color(1.9f, .62f, .5f), -35f, -14f),
        ("bruise", new Color(1.15f, .9f, 1.8f), -70f, 20f)
    };
    private static int _mood;

    // ---- the bodies -----------------------------------------------------------------------------------------------
    private static readonly Dictionary<IntPtr, Body> Bodies = new();

    internal static void Tick()
    {
        if (Time.unscaledTime >= _nextPoll)
        {
            _nextPoll = Time.unscaledTime + PollInterval;
            Poll();
        }
        TickView();
    }

    // After the game's Update and the animator: bones and the camera's roll are written last.
    internal static void LateTick()
    {
        if (Bodies.Count > 0)
        {
            foreach (var key in Bodies.Keys.ToList())
            {
                var body = Bodies[key];
                try
                {
                    if (body.Draw()) continue;
                    body.Restore();
                    Bodies.Remove(key);
                    Mod.Log("Vance bad trip: " + body.Name + " looks normal again.");
                }
                catch (Exception error)
                {
                    Bodies.Remove(key);
                    Mod.Warn("Vance bad trip: the body of " + body.Name + " is given up: " + error.Message);
                }
            }
        }
        LateView();
    }

    private static void Poll()
    {
        _wanted = Force || VanceTrips.Vigil();
        var players = Player.PlayerList;
        if (players == null) return;
        var tripping = new HashSet<IntPtr>();
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (p == null || p.Avatar == null) continue;
            if (p.IsLocalPlayer ? !_wanted : !Took(p)) continue;
            tripping.Add(p.Pointer);
            if (Bodies.TryGetValue(p.Pointer, out var known)) { known.Wanted = true; continue; }
            Bodies[p.Pointer] = new Body(p);
            Mod.Log("Vance bad trip: it shows on " + p.PlayerName + (p.IsLocalPlayer ? " (this player)." : "."));
        }
        foreach (var (key, body) in Bodies)
            if (!tripping.Contains(key)) body.Wanted = false;
    }

    private static bool Took(Player player)
    {
        var definition = player.ConsumedProduct?.Definition?.TryCast<ProductDefinition>();
        return definition != null && VanceQuest.Classify(definition) == VanceQuest.Mix.Right;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The view and the sound
    // ---------------------------------------------------------------------------------------------------------------

    private static void TickView()
    {
        if (!_on && !_wanted) return;
        if (!Singleton<PostProcessingManager>.InstanceExists || !PlayerSingleton<PlayerCamera>.InstanceExists)
        {
            VanceTripKit.WarnOnce("badtrip-view", "Vance bad trip: the game's camera or post processing is not there; the view stays normal.");
            return;
        }
        if (!_on) Start();
        float dt = Time.deltaTime;
        _level = Mathf.MoveTowards(_level, _wanted ? 1f : 0f, dt / (_wanted ? ViewIn : ViewOut));
        string? holder = Holder();
        _calm = Mathf.MoveTowards(_calm, holder != null ? 0f : 1f, dt / .6f);
        TellHeld(holder);
        TickWave();
        if (Time.unscaledTime >= _nextWrite || _level <= 0f)
        {
            _nextWrite = Time.unscaledTime + WriteInterval;
            Write();
        }
        TickLook(dt);
        TickVoices();
        if (_level <= 0f && !_wanted) Stop();
    }

    // Something else owns the screen now: a menu, a talk with its camera, or the eyes closing between two worlds.
    private static string? Holder()
    {
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        if (camera.ActiveUIElementCount > 0) return "an open menu (" + string.Join(", ", UiNames(camera)) + ")";
        if (camera.transformOverriden) return "a camera that something else moves";
        if (VanceScene.Active) return "a scene of Mr. Vance";
        return VanceTrips.Fading ? "the way between two worlds" : null;
    }

    private static IEnumerable<string> UiNames(PlayerCamera camera)
    {
        var names = new List<string>();
        for (int i = 0; i < camera.activeUIElements.Count; i++) names.Add(camera.activeUIElements[i]);
        return names;
    }

    private static string? _toldHolder;

    // A due wave waits while something else owns the screen; the log names it once.
    private static void TellHeld(string? holder)
    {
        if (holder == null) { _toldHolder = null; return; }
        if (!_wanted || _waveAt >= 0f || Time.time < _nextWave + 2f || _toldHolder == holder) return;
        _toldHolder = holder;
        Mod.Log("Vance bad trip: the next wave waits for " + holder + ".");
    }

    private static void Start()
    {
        _on = true;
        _level = 0f;
        _calm = 1f;
        _waves = 0;
        _waveAt = -1f;
        _nextWave = Time.time + FirstWave;
        var post = Singleton<PostProcessingManager>.Instance;
        // Under the product the shroom effect switches the swimming picture on and off itself; without it this class does.
        _ownPsychedelic = Player.Local == null || Player.Local.ConsumedProduct == null;
        var active = post.GetPsychedelicEffectDataPreset("Active");
        _baseBlend = active != null ? active.Blend : .016f;
        _baseAmplitude = active != null ? active.Amplitude : .19f;
        if (active == null) Mod.Warn("Vance bad trip: the game's preset 'Active' is missing; its usual values are used.");
        if (_ownPsychedelic)
        {
            post.SetPsychedelicEffectActive(true);
            if (Singleton<AudioManager>.InstanceExists) Singleton<AudioManager>.Instance.SetDistorted(true);
        }
        var ear = Object.FindObjectOfType<AudioListener>();
        if (ear == null) Mod.Warn("Vance bad trip: no audio listener; the sound stays clear.");
        else
        {
            _dull = ear.gameObject.AddComponent<AudioLowPassFilter>();
            if (_dull == null) Mod.Warn("Vance bad trip: the low-pass filter could not be added; the sound stays clear.");
            else _dull.cutoffFrequency = 22000f;
        }
        VoicesClear(true);
        Mod.Log("Vance bad trip: the view starts to go" + (_ownPsychedelic ? " (without the product)." : "."));
    }

    private static void Stop()
    {
        _on = false;
        Release();
        Mod.Log("Vance bad trip: the view is normal again after " + _waves + " wave(s).");
    }

    private static void Release()
    {
        _wave = 0f;
        _waveAt = -1f;
        if (Singleton<PostProcessingManager>.InstanceExists)
        {
            var post = Singleton<PostProcessingManager>.Instance;
            post.ColorFilterController.RemoveOverride(Label);
            post.SaturationController.RemoveOverride(Label);
            post.ChromaticAberrationController.RemoveOverride(Label);
            if (_ownPsychedelic)
            {
                post.SetPsychedelicEffectActive(false);
                var normal = post.GetPsychedelicEffectDataPreset("Default");
                if (normal != null) post.SetPsychedelicEffectProperties(normal);
                if (Singleton<AudioManager>.InstanceExists) Singleton<AudioManager>.Instance.SetDistorted(false);
            }
        }
        if (PlayerSingleton<PlayerCamera>.InstanceExists)
        {
            PlayerSingleton<PlayerCamera>.Instance.FoVChangeSmoother.RemoveOverride(Label);
            Roll(0f);
        }
        Heart(false, 0f);
        Lids(false, 1f);
        Speed(false);
        Drag(false, 0f);
        VoicesClear(false);
        if (_dull != null) Object.Destroy(_dull);
        _dull = null;
    }

    private static void TickWave()
    {
        if (_waveAt < 0f)
        {
            _wave = 0f;
            if (!_wanted || _level < .5f || Time.time < _nextWave || _calm < 1f) return;
            BeginWave();
        }
        float t = Time.time - _waveAt;
        if (t >= WaveLength)
        {
            _waveAt = -1f;
            _wave = 0f;
            _nextWave = Time.time + UnityEngine.Random.Range(WaveMin, WaveMax);
            Mod.Log("Vance bad trip: the wave is over, the next in " + (_nextWave - Time.time).ToString("0") + " s.");
            return;
        }
        float rise = Mathf.SmoothStep(0f, 1f, t / WaveIn), fall = Mathf.SmoothStep(0f, 1f, (WaveLength - t) / WaveOut);
        _wave = Mathf.Min(rise, fall) * _level;
    }

    /// <summary>Starts a wave out of turn, for something the player takes on top. False when there is no bad trip to add to.</summary>
    internal static bool WaveNow(string why)
    {
        if (!_on)
        {
            Mod.Warn("Vance bad trip: no wave for " + why + ", the effect is not running.");
            return false;
        }
        BeginWave();
        Mod.Log("Vance bad trip: the wave comes from " + why + ".");
        return true;
    }

    /// <summary>Gives a trippers avatar its own bones and eyes back until the next frame bends them again, to copy it.</summary>
    internal static void Unbend(NativeAvatar avatar)
    {
        foreach (var body in Bodies.Values) body.Unbend(avatar);
    }

    private static void BeginWave()
    {
        _waves++;
        _waveAt = Time.time;
        _mood = (_waves - 1) % Moods.Length;
        _voicesLeft = 4;
        _nextVoice = Time.time + .8f;
        _side = UnityEngine.Random.value < .5f ? -1 : 1;
        _lean = _side;
        Mod.Log("Vance bad trip: wave " + _waves + " (" + Moods[_mood].Name + ").");
    }

    private static void Write()
    {
        var post = Singleton<PostProcessingManager>.Instance;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        float t = Time.time;
        var mood = Moods[_mood];
        // The steady state: drained colours with a hint of green, split edges, a slow breathing of the picture.
        var steady = Color.Lerp(Color.white, new Color(.86f, 1f, .82f), _level);
        post.ColorFilterController.AddOverride(Color.Lerp(steady, mood.Tint, _wave), Priority, Label);
        post.SaturationController.AddOverride(Mathf.Lerp(Mathf.Lerp(0f, 25f, _level), mood.Saturation, _wave), Priority, Label);
        post.ChromaticAberrationController.AddOverride(Mathf.Lerp(.55f * _level, 1f, _wave), Priority, Label);
        float zoom = Mathf.Sin(t * .9f) * 3f * _level + mood.Fov * _wave;
        camera.FoVChangeSmoother.AddOverride(zoom * _calm, Priority, Label);

        float lids = 1f - _wave * _calm * (.42f + .2f * Mathf.Sin((t - _waveAt) * 1.7f));
        Lids(_wave * _calm > .02f, lids);
        Speed(_wave > .3f);
        // The King's chase has a heart of its own.
        Heart(_level > .1f && !VanceThroneTrip.Running, Mathf.Lerp(.22f * _level, .9f, _wave));
    }

    private static void LateView()
    {
        if (!_on || !Singleton<PostProcessingManager>.InstanceExists || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        // The shroom's own fade writes the same value in a coroutine before this, so the last word is said here. Once the
        // product is gone its fade back starts from the value of this moment and must not be written over.
        if (_wanted || _ownPsychedelic)
        {
            var picture = Singleton<PostProcessingManager>.Instance.GetActivePsychedelicEffectProperties();
            if (picture != null)
            {
                float swim = 1f + .35f * Mathf.Sin(Time.time * .8f);
                picture.Blend = _baseBlend * _level * (2.1f * swim + 2.4f * _wave);
                picture.Amplitude = _baseAmplitude * (1f + .5f * _wave);
            }
        }
        if (_dull != null)
        {
            // Pitch is heard in ratios, so the cutoff falls in them as well: 22 kHz, 3 kHz all the time, 800 Hz in a wave.
            float target = Mathf.Lerp(Mathf.Log(3000f), Mathf.Log(800f), _wave);
            _dull.cutoffFrequency = Mathf.Exp(Mathf.Lerp(Mathf.Log(22000f), target, _level));
        }
        float roll = (Mathf.Sin(Time.time * .55f) * 1.6f * _level + _lean * 13f * _wave) * _calm;
        if (roll != 0f || _tilt != 0f) Roll(roll);
    }

    // The game writes the camera's pitch and position every frame and leaves its roll alone.
    private static void Roll(float degrees)
    {
        _tilt = degrees;
        var camera = PlayerSingleton<PlayerCamera>.Instance.Camera;
        if (camera == null) return;
        var angles = camera.transform.localEulerAngles;
        camera.transform.localRotation = Quaternion.Euler(angles.x, angles.y, degrees);
    }

    // In a wave the look comes after the mouse. The game sums the smoothed mouse up, so the look still ends where the hand
    // sent it, only later.
    private static void TickLook(float dt)
    {
        float drag = _wave * _calm;
        Drag(drag > .03f, 1f - Mathf.Exp(-dt * Mathf.Lerp(60f, 5.5f, drag)));
    }

    private static void Drag(bool on, float share)
    {
        if (!on && !_lookHeld) return;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists) { _lookHeld = false; return; }
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        _lookHeld = on;
        camera.SmoothLook = on;
        camera.SmoothLookSpeed = on ? share : 1f;
    }

    private static void Lids(bool on, float open)
    {
        if (!on && !_lidsHeld) return;
        _lidsHeld = on;
        if (!Singleton<EyelidOverlay>.InstanceExists) return;
        var lids = Singleton<EyelidOverlay>.Instance.OpenMultiplier;
        if (on) lids.AddOverride(open, Priority, Label);
        else lids.RemoveOverride(Label);
    }

    private static void Speed(bool slow)
    {
        if (slow == _speedHeld) return;
        _speedHeld = slow;
        if (!PlayerSingleton<PlayerMovement>.InstanceExists) return;
        var stack = PlayerSingleton<PlayerMovement>.Instance.MoveSpeedMultiplierStack;
        // The King catches up slowly by design, so the chase takes only half of it.
        if (slow) stack.Add(new FloatStack.StackEntry(Label, VanceThroneTrip.Running ? .93f : .85f, FloatStack.EStackMode.Multiplicative, Priority));
        else stack.Remove(Label);
    }

    private static void Heart(bool on, float volume)
    {
        if (!on && !_heartHeld) return;
        _heartHeld = on;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var heart = PlayerSingleton<PlayerCamera>.Instance.HeartbeatSoundController;
        if (heart == null) return;
        if (on)
        {
            heart.VolumeController.AddOverride(volume, Priority, Label);
            heart.PitchController.AddOverride(Mathf.Lerp(.9f, 1.5f, _wave), Priority, Label);
        }
        else
        {
            heart.VolumeController.RemoveOverride(Label);
            heart.PitchController.RemoveOverride(Label);
        }
    }

    // A breath in one ear, then the game's own voices round the head, then his whisper.
    private static void TickVoices()
    {
        if (_waveAt < 0f || _voicesLeft <= 0 || Time.time < _nextVoice) return;
        int turn = 4 - _voicesLeft--;
        _nextVoice = Time.time + UnityEngine.Random.Range(1.6f, 2.4f);
        _side = turn == 0 ? _side : -_side;
        switch (turn)
        {
            case 0: VanceSounds.Ear(VanceSounds.Kind.Breath, _side * .85f, .9f); break;
            case 2: VanceQuestUi.Whisper(); break;
            default:
                var voices = PlayerSingleton<PlayerCamera>.Instance.SchizoVoices;
                if (voices == null) { VanceTripKit.WarnOnce("badtrip-voices", "Vance bad trip: the game's voices are not on the camera."); break; }
                voices.VolumeMultiplier = .9f;
                voices.PitchMultiplier = UnityEngine.Random.Range(.55f, .9f);
                voices.transform.localPosition = new Vector3(_side * .8f, 0f, -.3f);
                voices.Play();
                Mod.Log("Vance bad trip: voices at the " + (_side < 0 ? "left" : "right") + " ear.");
                break;
        }
    }

    // The voices sit inside the head: the filter that dulls the world passes them by.
    private static void VoicesClear(bool clear)
    {
        if (!PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var voices = PlayerSingleton<PlayerCamera>.Instance.SchizoVoices;
        if (voices == null) return;
        foreach (var source in voices.GetComponentsInChildren<AudioSource>(true)) source.bypassListenerEffects = clear;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The body
    // ---------------------------------------------------------------------------------------------------------------

    // A transform this class bends every frame. The animator or the game may write it again in between: whatever is not the
    // value written here last is the new resting value.
    internal sealed class Part
    {
        private readonly Transform _t;
        private Vector3 _scale, _myScale;
        private Quaternion _turn, _myTurn;
        private bool _written;

        internal Part(Transform t) { _t = t; }

        internal void Bend(Vector3 scale, Quaternion turn)
        {
            if (_t == null) return;
            Read();
            _t.localScale = Vector3.Scale(_scale, scale);
            _t.localRotation = _turn * turn;
            _myScale = _t.localScale;
            _myTurn = _t.localRotation;
            _written = true;
        }

        /// <summary>Takes what the game wrote since the last bend as the pose to bend; returns its turn.</summary>
        internal Quaternion Read()
        {
            if (!_written || _t.localScale != _myScale) _scale = _t.localScale;
            if (!_written || _t.localRotation != _myTurn) _turn = _t.localRotation;
            return _turn;
        }

        internal Transform Bone => _t;

        internal void Restore()
        {
            if (_t == null || !_written) return;
            if (_t.localScale == _myScale) _t.localScale = _scale;
            if (_t.localRotation == _myTurn) _t.localRotation = _turn;
            _written = false;
        }
    }

    // Bones that hang on each other, each with a size of its own. Y runs along a bone. A plain scale would be handed down
    // and squash a bent forearm along its length, so every bone is aimed where the pose wants it and sized from what its
    // parent has done to it.
    internal sealed class Limb
    {
        private readonly Part[] _bones;

        private Limb(Part[] bones) { _bones = bones; }

        internal Transform End => _bones[_bones.Length - 1].Bone;

        internal static Limb? Of(Transform root, string body, params string[] names)
        {
            var bones = new List<Part>();
            var missing = new List<string>();
            foreach (string name in names)
            {
                var bone = Find(root, "mixamorig:" + name);
                if (bone != null) bones.Add(new Part(bone));
                else missing.Add(name);
            }
            if (missing.Count == 0) return new Limb(bones.ToArray());
            Mod.Warn("Vance bad trip: " + body + " has no bone " + string.Join(", ", missing) + "; that limb keeps its shape.");
            return null;
        }

        private static Transform? Find(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = Find(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>Gives each bone its size (one is as the game has it). A ragdoll keeps its own turns.</summary>
        internal void Shape(bool ragdoll, params Vector3[] sizes)
        {
            var parent = _bones[0].Bone != null ? _bones[0].Bone.parent : null;
            if (parent == null) return;
            var pose = parent.rotation;
            float unit = parent.TransformVector(Vector3.up).magnitude;
            if (unit < .0001f) return;
            for (int i = 0; i < _bones.Length; i++)
            {
                var bone = _bones[i].Bone;
                if (bone == null) return;
                var own = _bones[i].Read();
                pose *= own;
                parent = bone.parent;
                var turn = own;
                if (!ragdoll && i > 0)
                {
                    var along = parent.InverseTransformVector(pose * Vector3.up);
                    if (along.sqrMagnitude > .000001f) turn = Quaternion.FromToRotation(own * Vector3.up, along.normalized) * own;
                }
                Vector3 size = default;
                for (int axis = 0; axis < 3; axis++)
                {
                    var direction = Vector3.zero;
                    direction[axis] = 1f;
                    size[axis] = sizes[i][axis] * unit / Mathf.Max(.0001f, parent.TransformVector(turn * direction).magnitude);
                }
                _bones[i].Bend(size, Quaternion.Inverse(own) * turn);
            }
        }

        internal void Restore()
        {
            foreach (var bone in _bones) bone.Restore();
        }
    }

    // What a hand holds: the game hangs it on the hand bone, next to the finger bones.
    private sealed class Grip
    {
        private readonly Transform _hand;
        private readonly Dictionary<int, Part> _items = new();

        internal Grip(Transform hand) { _hand = hand; }

        internal void Keep(float scale)
        {
            if (_hand == null) return;
            for (int i = 0; i < _hand.childCount; i++)
            {
                var child = _hand.GetChild(i);
                int id = child.GetInstanceID();
                if (!_items.TryGetValue(id, out var item))
                {
                    if (child.name.StartsWith("mixamorig", StringComparison.Ordinal)) continue;
                    _items[id] = item = new Part(child);
                }
                item.Bend(Vector3.one * scale, Quaternion.identity);
            }
        }

        internal void Restore()
        {
            foreach (var item in _items.Values) item.Restore();
            _items.Clear();
        }
    }

    // One eye, with its own rhythm.
    internal sealed class Bulge
    {
        private readonly Eye _eye;
        private readonly Part _part;
        private readonly float _speed, _phase;
        private float _dilation = .9f, _dilationTo = .9f, _nextDilation, _nextGlance, _shutUntil, _nextShut;
        private Vector2 _glance, _glanceTo;

        /// <summary>Off where many eyes stand together: each would add a light of its own.</summary>
        internal bool Lit = true;

        internal Bulge(Eye eye, float speed, float phase)
        {
            _eye = eye;
            _part = new Part(eye.transform);
            _speed = speed;
            _phase = phase;
            _nextShut = Time.time + UnityEngine.Random.Range(3f, 8f);
        }

        internal void Draw(float level, float fit, bool colour)
        {
            if (_eye == null) return;
            float now = Time.time;
            float pulse = .5f + .5f * Mathf.Sin(now * _speed + _phase);
            float size = 1f + level * (.22f + .26f * pulse + .3f * fit);
            _part.Bend(Vector3.one * size, Quaternion.identity);

            if (now >= _nextDilation)
            {
                _nextDilation = now + UnityEngine.Random.Range(.25f, 1.1f);
                _dilationTo = UnityEngine.Random.value < .3f ? .1f : UnityEngine.Random.Range(.8f, 1f);
            }
            _dilation = Mathf.MoveTowards(_dilation, _dilationTo, Time.deltaTime * 5f);
            _eye.SetDilation(_dilation, false);
            if (now >= _nextGlance)
            {
                _nextGlance = now + UnityEngine.Random.Range(.3f, 1.4f);
                _glanceTo = new Vector2(UnityEngine.Random.Range(-14f, 14f), UnityEngine.Random.Range(-22f, 22f));
            }
            _glance = Vector2.MoveTowards(_glance, _glanceTo * level, Time.deltaTime * 160f);
            _eye.SetPupilOffset(_eye._defaultPupilAngleOffset + _glance, false);

            // Torn open, and now and then one lid alone comes down.
            if (now >= _nextShut)
            {
                _shutUntil = now + .45f;
                _nextShut = now + UnityEngine.Random.Range(4f, 9f);
            }
            float open = now < _shutUntil ? .25f : 1f;
            _eye.SetEyelidRestingState(new EyelidPosition(Mathf.Lerp(.5f, open, level), Mathf.Lerp(.4f, open, level)), false);

            if (!colour) return;
            float glow = level * (.5f + .35f * pulse + .15f * fit);
            _eye.SetEyeballColor(Color.Lerp(Color.white, new Color(1f, .1f, .08f), glow), Mathf.Lerp(Eye.DefaultEyeballEmission, .4f, glow), false);
            _eye.SetEyeLight(new Color(1f, .12f, .06f), Lit ? glow * .9f : 0f);
        }

        internal void Restore()
        {
            _part.Restore();
            if (_eye == null) return;
            _eye.ResetDilation();
            _eye.ResetPupilOffset();
            _eye.ResetEyelidRestingState();
            _eye.ResetEyeballColor();
            _eye.SetEyeLight(Color.white, 0f);
        }
    }

    private sealed class Face
    {
        internal AvatarEffects Effects = null!;
        internal Part? Head, Neck;
        internal Bulge? Left, Right;
        internal Limb? Belly, LeftArm, RightArm, LeftLeg, RightLeg;
        // What the player holds hangs on the hand and keeps its own size.
        internal readonly List<Grip> Held = new();
        internal bool FirstPerson;

        internal void Restore()
        {
            Head?.Restore();
            Neck?.Restore();
            Left?.Restore();
            Right?.Restore();
            foreach (var grip in Held) grip.Restore();
            Belly?.Restore();
            LeftArm?.Restore();
            RightArm?.Restore();
            LeftLeg?.Restore();
            RightLeg?.Restore();
        }
    }

    private sealed class Body
    {
        internal readonly string Name;
        internal bool Wanted = true;
        internal float Level;
        private readonly NativeAvatar _avatar;
        private readonly List<Face> _faces = new();
        private readonly float _seed;
        private float _nextColour, _nextTwitch;
        private Vector3 _twitch, _twitchTo;
        private bool _dressed;

        internal Body(Player player)
        {
            Name = player.PlayerName;
            _avatar = player.Avatar;
            _seed = UnityEngine.Random.Range(0f, 40f);
        }

        // The skin and the scared face are the game's own overrides; the eyes and bones are bent every frame.
        private void Dress()
        {
            _dressed = true;
            var all = new List<AvatarEffects> { _avatar.Effects };
            var mirrors = _avatar.Effects.MirrorEffectsTo;
            for (int i = 0; mirrors != null && i < mirrors.Length; i++)
                if (mirrors[i] != null) all.Add(mirrors[i]);
            foreach (var effects in all)
            {
                var face = new Face { Effects = effects, FirstPerson = effects.DisableHead };
                string whose = Name + (face.FirstPerson ? " (first person)" : "");
                var root = effects.Avatar != null ? effects.Avatar.transform : effects.transform;
                face.LeftArm = Limb.Of(root, whose, "LeftArm", "LeftForeArm", "LeftHand");
                face.RightArm = Limb.Of(root, whose, "RightArm", "RightForeArm", "RightHand");
                if (!face.FirstPerson)
                {
                    face.Belly = Limb.Of(root, whose, "Spine", "Spine1");
                    face.LeftLeg = Limb.Of(root, whose, "LeftUpLeg", "LeftLeg", "LeftFoot");
                    face.RightLeg = Limb.Of(root, whose, "RightUpLeg", "RightLeg", "RightFoot");
                }
                foreach (var limb in new[] { face.LeftArm, face.RightArm })
                    if (limb != null) face.Held.Add(new Grip(limb.End));
                // The smoother holds the player's own skin; its serialized default is plain white.
                var skin = effects.SkinColorSmoother.CurrentValue;
                float grey = skin.grayscale;
                var sick = new Color(grey * 1.05f, grey * 1.25f, grey * 1.02f, 1f);
                effects.SkinColorSmoother.AddOverride(Color.Lerp(skin, sick, .85f), Priority, Label);
                // The first-person body has no head: its neck is scaled to nothing and stays so.
                if (!effects.DisableHead)
                {
                    if (effects.HeadBone != null) face.Head = new Part(effects.HeadBone);
                    if (effects.NeckBone != null) face.Neck = new Part(effects.NeckBone);
                    var eyes = effects.Avatar != null ? effects.Avatar.Eyes : null;
                    if (eyes != null)
                    {
                        if (eyes.LeftEye != null) face.Left = new Bulge(eyes.LeftEye, 2.3f, _seed);
                        if (eyes.RightEye != null) face.Right = new Bulge(eyes.RightEye, 3.4f, _seed + 1.9f);
                    }
                    if (face.Head == null || face.Left == null || face.Right == null)
                        Mod.Warn("Vance bad trip: " + Name + "'s face is incomplete (head " + (face.Head != null) + ", left eye " + (face.Left != null) + ", right eye " + (face.Right != null) + ").");
                }
                _faces.Add(face);
            }
            _avatar.EmotionManager.AddEmotionOverride("Scared", Label, 0f, Priority);
        }

        /// <summary>Draws one frame; false once the effect has faded out or the player is gone.</summary>
        internal bool Draw()
        {
            if (_avatar == null) return false;
            Level = Mathf.MoveTowards(Level, Wanted ? 1f : 0f, Time.deltaTime / (Wanted ? BodyIn : BodyOut));
            if (Level <= 0f && !Wanted) return false;
            if (!_dressed) Dress();
            if (_avatar.IsCulled) return true;

            float now = Time.time + _seed;
            // A fit now and then: the eyes swell further and the head shakes harder.
            float fit = Mathf.SmoothStep(0f, 1f, (Mathf.Sin(now * .62f) - .55f) / .35f) * Level;
            // Two thumps close together, like a heart.
            float beat = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 5.2f)), 6f) + .6f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 5.2f - 1.1f)), 6f);
            float pump = Level * (.05f + .09f * beat + .1f * fit);
            float stretch = Level * Mathf.SmoothStep(0f, 1f, (Mathf.Sin(now * .41f + 1.3f) - .35f) / .5f);
            if (Time.time >= _nextTwitch)
            {
                _nextTwitch = Time.time + (fit > .4f ? UnityEngine.Random.Range(.08f, .2f) : UnityEngine.Random.Range(.5f, 1.8f));
                float reach = fit > .4f ? 11f : 7f;
                _twitchTo = UnityEngine.Random.value < .4f ? Vector3.zero : new Vector3(UnityEngine.Random.Range(-reach, reach), UnityEngine.Random.Range(-reach, reach), UnityEngine.Random.Range(-reach, reach) * 1.4f);
            }
            _twitch = Vector3.MoveTowards(_twitch, _twitchTo * Level, Time.deltaTime * 110f);
            bool colour = Time.time >= _nextColour;
            if (colour) _nextColour = Time.time + .05f;
            // A ragdoll moves its own bones.
            var turn = _avatar.Ragdolled ? Quaternion.identity : Quaternion.Euler(_twitch);
            float neck = 1f + 1.15f * stretch;
            foreach (var face in _faces)
            {
                Shape(face, now, beat, fit, stretch);
                face.Neck?.Bend(new Vector3(1f, neck, 1f), Quaternion.identity);
                face.Head?.Bend(new Vector3(1f + pump, (1f + pump) / neck, 1f + pump), turn);
                face.Left?.Draw(Level, fit, colour);
                face.Right?.Draw(Level, fit, colour);
            }
            return true;
        }

        // Arms and shins like sticks, hands and feet too big for them, a belly that breathes. The arms waste away in turn and
        // grow longer while the neck does. The first-person arms keep their length, so what they hold stays where it is.
        private void Shape(Face face, float now, float beat, float fit, float stretch)
        {
            bool ragdoll = _avatar.Ragdolled;
            Vector3 Bone(float thick, float length) => new(Mathf.Lerp(1f, thick, Level), Mathf.Lerp(1f, length, Level), Mathf.Lerp(1f, thick, Level));
            float hand = face.FirstPerson ? 1.12f + .06f * beat : 1.95f + .18f * beat + .25f * fit;
            void Arm(Limb? limb, float phase)
            {
                float waste = .5f + .5f * Mathf.Sin(now * .9f + phase);
                float thick = face.FirstPerson ? Mathf.Lerp(.55f, .4f, waste) : Mathf.Lerp(.48f, .3f, waste);
                float length = face.FirstPerson ? 1f : 1f + .28f * stretch;
                limb?.Shape(ragdoll, Bone(thick * 1.1f, length), Bone(thick, length), Bone(hand, hand));
            }
            float breath = .5f + .5f * Mathf.Sin(now * 1.7f);
            face.Belly?.Shape(ragdoll, new Vector3(1f + Level * (.1f + .12f * breath), 1f, 1f + Level * (.22f + .3f * breath)), Vector3.one);
            Arm(face.LeftArm, 0f);
            Arm(face.RightArm, 2.2f);
            face.LeftLeg?.Shape(ragdoll, Bone(.72f, 1f), Bone(.5f, 1f), Bone(1.2f, 1.2f));
            face.RightLeg?.Shape(ragdoll, Bone(.72f, 1f), Bone(.5f, 1f), Bone(1.2f, 1.2f));
            float held = 1f / Mathf.Lerp(1f, hand, Level);
            foreach (var grip in face.Held) grip.Keep(held);
        }

        internal void Unbend(NativeAvatar avatar)
        {
            if (_avatar == null || _avatar.Pointer != avatar.Pointer) return;
            foreach (var face in _faces) face.Restore();
        }

        internal void Restore()
        {
            foreach (var face in _faces)
            {
                face.Restore();
                if (face.Effects != null) face.Effects.SkinColorSmoother.RemoveOverride(Label);
            }
            if (_avatar != null && _dressed) _avatar.EmotionManager.RemoveEmotionOverride(Label);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The scene ends: what outlives it is given back, the rest dies with it.</summary>
    internal static void Reset()
    {
        if (_on)
        {
            _on = false;
            try { Release(); }
            catch (Exception error) { Mod.Warn("Vance bad trip: not everything could be given back at the end of the scene: " + error.Message); }
        }
        Bodies.Clear();
        _level = 0f;
        _wanted = false;
        Force = false;
        _lookHeld = _speedHeld = _lidsHeld = _heartHeld = false;
    }

    internal static string Describe() =>
        "bad trip: view " + (_on ? "level " + _level.ToString("0.00") + ", wave " + _wave.ToString("0.00") + " (" + _waves + " so far" + (_waveAt < 0f ? ", next in " + Mathf.Max(0f, _nextWave - Time.time).ToString("0") + " s" : ", " + Moods[_mood].Name) + "), calm " + _calm.ToString("0.0") + ", held by " + (Holder() ?? "nothing") : "off")
        + ", bodies " + (Bodies.Count > 0 ? string.Join(", ", Bodies.Values.Select(b => b.Name + " " + b.Level.ToString("0.00"))) : "none");

#if DEBUG
    // trip bad [status | on | off | wave [1-3] | show <on|off> | values]
    internal static string Debug(string[] args)
    {
        string what = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
        switch (what)
        {
            case "status": return Describe();
            case "on": Force = true; _nextPoll = 0f; return "trip bad on";
            case "off": Force = false; _nextPoll = 0f; return "trip bad off (the Vigil itself: " + VanceTrips.Vigil() + ")";
            case "wave":
                if (!_on) throw new InvalidOperationException("The bad trip is off.");
                if (args.Length > 1 && int.TryParse(args[1], out int mood)) _waves = Mathf.Clamp(mood, 1, Moods.Length) - 1;
                BeginWave();
                return "trip bad wave: " + Moods[_mood].Name;
            case "show":
                bool show = args.Length < 2 || args[1] != "off";
                Player.Local.SetThirdPersonMeshesVisibility(show);
                return "trip bad show: own body " + (show ? "visible" : "hidden");
            case "values": return Values();
            default: throw new ArgumentException("trip bad [status|on|off|wave [1-3]|show <on|off>|values]");
        }
    }

    // The local size of the bones the trip reshapes, and how thick the left upper arm is.
    private static string Limbs(NativeAvatar avatar)
    {
        var parts = new List<string>();
        foreach (string name in new[] { "LeftArm", "RightForeArm", "RightHand", "Spine", "LeftLeg", "RightFoot" })
        {
            var bone = avatar.GetComponentsInChildren<Transform>(true).FirstOrDefault(b => b.name == "mixamorig:" + name);
            if (bone != null) parts.Add(name.ToLowerInvariant() + "=" + bone.localScale.x.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }
        return " " + string.Join(" ", parts);
    }

    // Everything the effect touches, as the game holds it now, so a script can compare before and after.
    private static string Values()
    {
        var post = Singleton<PostProcessingManager>.Instance;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        var avatar = Player.Local.Avatar;
        string F(float v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        string C(Color c) => F(c.r) + "/" + F(c.g) + "/" + F(c.b);
        var head = avatar.Effects;
        return "trip bad values: tint=" + C(post.ColorFilterController.CurrentValue) + " saturation=" + F(post.SaturationController.CurrentValue)
            + " split=" + F(post.ChromaticAberrationController.CurrentValue) + " blend=" + post.GetActivePsychedelicEffectProperties().Blend.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)
            + " zoom=" + F(camera.FoVChangeSmoother.CurrentValue) + " fov=" + F(camera.Camera.fieldOfView) + " roll=" + F(Mathf.DeltaAngle(0f, camera.Camera.transform.localEulerAngles.z))
            + " smooth=" + camera.SmoothLook + " speed=" + F(PlayerSingleton<PlayerMovement>.Instance.MoveSpeedMultiplierStack.Value)
            + " lids=" + F(Singleton<EyelidOverlay>.Instance.OpenMultiplier.CurrentValue) + " heart=" + F(camera.HeartbeatSoundController.VolumeController.CurrentValue)
            + " cutoff=" + (_dull != null ? _dull.cutoffFrequency.ToString("0") : "none")
            + " | skin=" + C(head.SkinColorSmoother.CurrentValue) + " head=" + F(head.HeadBone.localScale.x) + " neck=" + F(head.NeckBone.localScale.y) + Limbs(avatar)
            + " eyes=" + F(avatar.Eyes.LeftEye.transform.localScale.x) + "/" + F(avatar.Eyes.RightEye.transform.localScale.x) + " emotion=" + avatar.EmotionManager.CurrentEmotion;
    }
#endif
}
