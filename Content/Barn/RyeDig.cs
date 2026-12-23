using Based.Content.MotelRoom;
using Based.Runtime;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.State;
using Il2CppScheduleOne.UI;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// Taking the seed out of the sack by hand: the mouse digs into the rye and pulls fistfuls out of it until the day's seed is
// together. The deeper the hand was, the more seeds it brings up. The seeds come at the end, so stopping half way takes
// nothing. It runs as an input state of its own like the work at the kettle: the mouse is free, Escape stops.
internal static class RyeDig
{
    private const float Settle = .45f, Deepest = .085f, Lift = .115f;
    private const string BlockName = "Based_RyeDig";

    // In the sack's own space: its front is -x, the rye's surface a hand's breadth under the rim.
    private static readonly Vector3 Eye = new(-.50f, .60f, 0f), Look = new(.02f, .215f, 0f);
    private const float Surface = .204f, Wide = .070f;

    private static Transform? _sack;
    private static State? _state;
    private static Il2CppSystem.Action? _left;
    private static Action? _done;
    private static Transform? _fist;
    private static readonly List<Transform> Kernels = new();
    private static AudioSource? _rustle;
    private static float _from, _deep, _best, _nextGrain, _pace;
    private static float? _over;
    private static int _seeds, _handfuls;
    private static bool _held, _grabbed, _full, _auto;
    private static Vector2 _pointer;
    private static Vector3 _hand;

    internal static bool Active => _sack != null;
    /// <summary>Dev: the next digging is done by a script's hand.</summary>
    internal static bool Hand;

    private static float Age => Time.unscaledTime - _from;
    private static Material Rye => VanceTripKit.Mat("rye-kernel", new Color(.085f, .060f, .085f), .5f);
    private static Material Pale => VanceTripKit.Mat("rye-kernel-pale", new Color(.36f, .24f, .15f), .3f);

    // -------------------------------------------------------------------------------------------------------------------
    // Begin and end
    // -------------------------------------------------------------------------------------------------------------------

    internal static bool Begin(Transform sack, Action done)
    {
        if (Active || BrewWork.Active || !PlayerSingleton<PlayerCamera>.InstanceExists)
        {
            Mod.Warn("Rye sack: the digging does not start (" + (Active ? "it runs already" : BrewWork.Active ? "the player brews" : "there is no camera") + ").");
            return false;
        }
        (_sack, _done) = (sack, done);
        (_auto, Hand) = (Hand, false);
        _from = Time.unscaledTime;
        _seeds = _handfuls = 0;
        _deep = _best = _pace = 0f;
        _over = null;
        _held = _grabbed = _full = false;
        _hand = new Vector3(0f, Surface + Lift, 0f);
        TripSounds.Warm("chime");
        _state = new State("RyeDig", SceneState.Current.InGame.Cast<IStateMachine>(), StateProperties.EPreset.Task);
        _state.EnableAutoExitListener();
        _left = (Il2CppSystem.Action)(System.Action)(() => Leave("stopped"));
        _state.add_OnRemovedFromStack(_left);
        _state.PushToDefaultParent();
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        camera.AddActiveUIElement(BlockName);
        var eye = sack.TransformPoint(Eye);
        camera.OverrideTransform(eye, Quaternion.LookRotation(sack.TransformPoint(Look) - eye), Settle);
        camera.OverrideFOV(46f, Settle);
        MakeFist();
        VanceJuice.Sound(sack.TransformPoint(Look), .35f, "Bush rustle 2", "Bush rustle 4");
        Tell();
        Mod.Log("Rye sack: the digging begins.");
        return true;
    }

    internal static void Leave(string why)
    {
        if (!Active) return;
        Mod.Log("Rye sack: the digging ends (" + why + ") after " + _handfuls + " handfuls, " + _seeds + " seeds.");
        _sack = null;
        _done = null;
        if (_fist != null) Object.Destroy(_fist.gameObject);
        if (_rustle != null) Object.Destroy(_rustle.gameObject);
        _fist = null;
        _rustle = null;
        Kernels.Clear();
        if (_state != null)
        {
            if (_left != null) _state.remove_OnRemovedFromStack(_left);
            if (_state.IsActive) _state.PopFromDefaultParent();
            _state = null;
            _left = null;
        }
        if (Singleton<HUD>.InstanceExists) Singleton<HUD>.Instance.HideTopScreenText();
        if (Singleton<CursorManager>.InstanceExists) Singleton<CursorManager>.Instance.SetCursorAppearance(CursorManager.ECursorType.Default);
        if (!PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        camera.RemoveActiveUIElement(BlockName);
        camera.StopTransformOverride(.3f);
        camera.StopFOVOverride(.3f);
    }

    // The scene is gone and with it the sack, the state and the camera's block.
    internal static void Reset()
    {
        if (Active) Mod.Warn("Rye sack: the scene changed during the digging; it is dropped.");
        _sack = _fist = null;
        _done = null;
        _state = null;
        _left = null;
        _rustle = null;
        Kernels.Clear();
    }

    private static void Tell()
    {
        if (Singleton<HUD>.InstanceExists) Singleton<HUD>.Instance.ShowTopScreenText(Text.T("Hold, dig in deep and pull out a fistful ({0}/{1})", _seeds, RyeSack.PerDay));
    }

    // A fistful: kernels in a loose ball. How many are shown says how much the hand holds.
    private static void MakeFist()
    {
        _fist = new GameObject("Based_Fistful").transform;
        _fist.SetParent(_sack, false);
        var rng = new System.Random(71);
        float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();
        for (int i = 0; i < 54; i++)
        {
            var kernel = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.Destroy(kernel.GetComponent<Collider>());
            kernel.name = "Kernel";
            kernel.transform.SetParent(_fist, false);
            // From the middle outwards, flatter than wide, heaped on top.
            float d = .024f * Mathf.Pow(i / 54f, .45f), a = i * 2.4f, up = R(-1f, 1f);
            kernel.transform.localPosition = new Vector3(Mathf.Cos(a) * d * Mathf.Sqrt(1f - up * up * .6f), up * d * .62f, Mathf.Sin(a) * d * Mathf.Sqrt(1f - up * up * .6f));
            kernel.transform.localRotation = Quaternion.Euler(R(0f, 360f), R(0f, 360f), R(0f, 360f));
            kernel.transform.localScale = new Vector3(R(.0044f, .0056f), R(.0048f, .0062f), R(.0044f, .0056f));
            var renderer = kernel.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = i % 5 == 3 ? Pale : Rye;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            kernel.SetActive(false);
            Kernels.Add(kernel.transform);
        }
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Every frame
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Tick()
    {
        if (!Active) return;
        if (_sack == null || _fist == null) { Leave("the sack is gone"); return; }
        float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
        if (_over.HasValue)
        {
            if (Time.unscaledTime < _over.Value) return;
            var done = _done;
            Leave("done");
            done?.Invoke();
            return;
        }
        if (Age < Settle) return;
        bool before = _held;
        Read();
        if (Singleton<CursorManager>.InstanceExists) Singleton<CursorManager>.Instance.SetCursorAppearance(_held ? CursorManager.ECursorType.Grab : CursorManager.ECursorType.OpenHand);
        var target = Pointed();
        if (_held && !before)
        {
            // The hand is where the mouse is; it is pressed over the sack, not into it from the side.
            _grabbed = Mathf.Abs(target.z) < Wide * 1.9f && target.y > Surface - .06f;
            _full = false;
            _best = 0f;
        }
        if (!_held && _grabbed) Drop();
        target.z = Mathf.Clamp(target.z, -Wide, Wide);
        target.y = Mathf.Clamp(target.y, Surface - Deepest, Surface + Lift + .05f);
        // Rye is heavy: under the surface the hand comes after the mouse slowly.
        float drag = _grabbed && _hand.y < Surface ? 9f : 20f;
        var was = _hand;
        _hand = Vector3.Lerp(_hand, target, Mathf.Clamp01(dt * drag));
        _pace = Mathf.Lerp(_pace, (_hand - was).magnitude / Mathf.Max(dt, .001f), dt * 12f);
        _deep = _grabbed ? Mathf.Clamp01((Surface - _hand.y) / Deepest) : 0f;
        if (_grabbed) Dig(dt, was);
        Rustle();
        Show();
    }

    private static void Read()
    {
        if (_auto) { Bot(); return; }
        Vector3 mouse = GameInput.GetPointerPosition();
        _pointer = new Vector2(mouse.x, mouse.y);
        _held = GameInput.GetButton(GameInput.ButtonCode.PrimaryClick);
    }

    // The pointer in the upright plane through the sack's middle, square to its front.
    private static Vector3 Pointed()
    {
        var ray = PlayerSingleton<PlayerCamera>.Instance.Camera.ScreenPointToRay(new Vector3(_pointer.x, _pointer.y, 0f));
        var plane = new Plane(_sack!.right, _sack.TransformPoint(new Vector3(0f, Surface, 0f)));
        if (!plane.Raycast(ray, out float far)) return _hand;
        var at = _sack.InverseTransformPoint(ray.GetPoint(far));
        at.x = 0f;
        return at;
    }

    private static void Dig(float dt, Vector3 was)
    {
        var top = _sack!.TransformPoint(new Vector3(_hand.x, Surface + .004f, _hand.z));
        float floor = _sack.position.y;
        bool under = _hand.y < Surface;
        if (under && was.y >= Surface)
        {
            _full = false;
            _best = 0f;
            VanceJuice.Sound(top, .45f, "Gravel drag 1", "Gravel drag 3", "Gravel drag 5");
            VanceJuice.Kick(.5f);
            VanceJuice.Spray(top, Vector3.up * .55f, .5f, 9, .0055f, Rye, floor, 1.6f);
        }
        if (under)
        {
            if (_deep > _best)
            {
                // Each quarter deeper is a push that is felt and heard.
                if ((int)(_deep * 4f) > (int)(_best * 4f))
                {
                    VanceJuice.Punch(-.7f - _deep);
                    VanceJuice.Kick(.35f + .5f * _deep);
                    VanceJuice.Sound(top, .22f + .25f * _deep, "Gravel drag 2", "Gravel drag 4", "Gravel drag 6");
                }
                _best = _deep;
            }
            if (_pace > .04f && Time.unscaledTime >= _nextGrain)
            {
                _nextGrain = Time.unscaledTime + .05f;
                VanceJuice.Spray(top, Vector3.up * (.25f + _pace), .45f, 2, .005f, UnityEngine.Random.value < .25f ? Pale : Rye, floor, 1.3f);
            }
            return;
        }
        if (was.y < Surface && _best > .22f)
        {
            // Out of the rye with a full hand.
            _full = true;
            VanceJuice.Sound(top, .4f, "Bush rustle 1", "Bush rustle 3", "Bush rustle 5");
            VanceJuice.Punch(1.2f);
            VanceJuice.Kick(-1.2f - _best);
            VanceJuice.Spray(top, Vector3.up * (.6f + .5f * _best), .55f, 8 + (int)(12f * _best), .0055f, Rye, floor, 1.8f);
        }
        if (!_full) return;
        // What does not fit into the hand trickles back.
        if (Time.unscaledTime >= _nextGrain)
        {
            _nextGrain = Time.unscaledTime + .045f;
            VanceJuice.Spray(_sack.TransformPoint(_hand - Vector3.up * .012f), Vector3.down * .15f, .10f + _pace * .3f, 1, .005f, Rye, floor, 1.2f);
        }
        if (_hand.y >= Surface + Lift * .86f) Keep();
    }

    // The fistful is lifted over the rim: it counts.
    private static void Keep()
    {
        int got = Mathf.Min(RyeSack.PerDay - _seeds, _best > .8f ? 4 : _best > .5f ? 3 : 2);
        _seeds += got;
        _handfuls++;
        _full = _grabbed = false;
        var at = _sack!.TransformPoint(_hand);
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform;
        // The grains jump out of the hand into the pocket under the picture's lower edge.
        VanceJuice.Spray(at, (eye.position - eye.up * .22f - at) * 2.6f + Vector3.up * .9f, .30f, 16, .0055f, Rye, _sack.position.y - .5f, .8f);
        VanceJuice.Spray(at, Vector3.up * .8f, .5f, got * 3, .005f, VanceTripKit.Glow("brew-spark", new Color(1f, .72f, .24f), 2.4f), _sack.position.y, 1.0f);
        VanceJuice.Sound(at, .5f, "Sand pour");
        VanceJuice.Punch(-2f);
        BrewWork.Shout("+" + got, _best > .8f ? new Color(1f, .82f, .30f) : new Color(.72f, .95f, .60f));
        for (int i = 0; i < got; i++)
        {
            int n = _seeds - got + i;
            VanceJuice.After(i * .06f, "a seed is counted", () => BrewWork.Note(n, .22f));
        }
        Mod.Log("Rye sack: fistful " + _handfuls + " from " + (_best * 100f).ToString("0") + " % deep brings " + got + " seeds, " + _seeds + " in all.");
        _best = 0f;
        Tell();
        if (_seeds < RyeSack.PerDay) return;
        VanceJuice.Sound(null, .5f, "glossy_success_13");
        VanceJuice.Edge(new Color(1f, .74f, .26f), .22f, .7f);
        _over = Time.unscaledTime + .75f;
    }

    // Let go too early: the grain falls back into the sack.
    private static void Drop()
    {
        if (_full)
        {
            var at = _sack!.TransformPoint(_hand);
            VanceJuice.Spray(at, Vector3.down * .2f, .25f, 22, .0055f, Rye, _sack.position.y, 1.4f);
            VanceJuice.Sound(at, .35f, "Sand pour");
        }
        _full = _grabbed = false;
        _best = 0f;
    }

    private static void Rustle()
    {
        if (_rustle == null)
        {
            var clip = VanceTripKit.Clip("Sand pour");
            if (clip == null) { VanceTripKit.WarnOnce("rye-rustle", "Rye sack: the game's 'Sand pour' is missing; the rye does not rustle."); return; }
            var go = new GameObject("Based_RyeRustle");
            go.transform.SetParent(_sack, false);
            _rustle = go.AddComponent<AudioSource>();
            _rustle.clip = clip;
            _rustle.loop = true;
            _rustle.spatialBlend = 0f;
            GameSound.Adopt(_rustle, 0f);
            _rustle.Play();
        }
        GameSound.Drive(_rustle, _deep > 0f ? Mathf.Clamp01(_pace * 3.5f) * .38f : 0f);
        _rustle.pitch = 1.15f - .4f * _deep;
    }

    private static void Show()
    {
        _fist!.localPosition = _hand;
        _fist.localRotation = Quaternion.Euler(0f, _hand.z * 300f, Mathf.Sin(Time.unscaledTime * 7f) * 3f);
        int shown = _full ? 14 + (int)(40f * _best) : 0;
        for (int i = 0; i < Kernels.Count; i++)
            if (Kernels[i].gameObject.activeSelf != i < shown) Kernels[i].gameObject.SetActive(i < shown);
    }

    // The script's hand: down into the rye and up over the rim, again and again.
    private static void Bot()
    {
        float t = (Age - Settle) % 1.5f;
        _held = t is > .08f and < 1.42f;
        float y = t < .75f ? Mathf.Lerp(Surface + .05f, Surface - Deepest, t / .6f) : Mathf.Lerp(Surface - Deepest, Surface + Lift + .03f, (t - .75f) / .35f);
        var at = PlayerSingleton<PlayerCamera>.Instance.Camera.WorldToScreenPoint(_sack!.TransformPoint(new Vector3(0f, y, .02f * Mathf.Sin(Age))));
        _pointer = new Vector2(at.x, at.y);
    }
}
