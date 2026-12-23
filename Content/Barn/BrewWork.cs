using Based.Content.MotelRoom;
using Based.Runtime;
using HarmonyLib;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.ObjectScripts;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.State;
using Il2CppScheduleOne.UI;
using Il2CppScheduleOne.UI.Stations;
using UnityEngine;
using Object = UnityEngine.Object;
using Station = Based.Content.Barn.BrewModels.Station;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// The brewing by hand. The kettle: grind the ears with the crank, open the water up to the rivets, stir the mash, keep the
// boil in the green, and when it has simmered long enough drain it into the bucket. The barrel: tip the wort into the funnel,
// drive the bung in, and a day later hammer the tap in and fill the bottles. Each step gives a mark from 0 to 1; their mean raises or lowers the batch by one quality. Nothing is taken from the station before the last
// step is done, so stopping half way costs nothing.
//
// It runs as an input state of its own on top of the station's, like the game's own tasks: the mouse is free, Escape stops.
internal static class BrewWork
{
    private const float Settle = .45f;
    private const string BlockName = "Based_Brewing";

    private enum Step { Grind, Water, Stir, Boil, Draw, Pour, Lock, Hammer, Bottle, Done }

    private static readonly Dictionary<Step, (Vector3 Eye, Vector3 Look, float Fov)> Views = new()
    {
        [Step.Grind] = (new(.40f, 1.90f, .98f), new(.62f, 1.16f, .02f), 52f),
        [Step.Water] = (new(-.05f, 1.72f, 1.12f), new(-.24f, 1.00f, -.14f), 58f),
        [Step.Stir] = (new(0f, 1.78f, .72f), new(0f, .84f, -.06f), 56f),
        [Step.Boil] = (new(.10f, .76f, 1.58f), new(.03f, .56f, 0f), 58f),
        [Step.Draw] = (new(-.46f, 1.24f, .92f), new(-.60f, .44f, .06f), 50f),
        [Step.Pour] = (new(0f, 1.80f, 1.08f), new(0f, 1.30f, -.09f), 58f),
        [Step.Lock] = (new(0f, 1.62f, .82f), new(0f, 1.24f, -.09f), 54f),
        [Step.Hammer] = (new(-.36f, .94f, 1.16f), new(.02f, .58f, .36f), 52f),
        [Step.Bottle] = (new(.12f, .74f, 1.10f), new(.10f, .36f, .42f), 46f),
        [Step.Done] = (new(.34f, .98f, 1.20f), new(.40f, .52f, .10f), 54f)
    };

    private static Station? _s;
    private static Cauldron? _native;
    private static State? _state;
    private static Il2CppSystem.Action? _left;
    private static readonly List<Step> Steps = new();
    private static readonly List<float> Marks = new();
    private static readonly List<Transform> Loose = new();
    private static int _at;
    private static float _from, _spent, _progress, _value, _speed, _nextTick;
    private static float? _over;
    private static bool _closing;

    // What the hand does: the pointer on the screen, pressed this frame, held.
    private static Vector2 _pointer, _lastPointer;
    private static bool _down, _held, _up;
    private static float? _lastAngle;

    // What makes a step feel good: the pace that is kept (0 to 1), a short stop at a hard hit, how many notes were played.
    private static float _groove, _stop, _spin;
    private static int _notes, _run;
    private static readonly int[] Scale = { 0, 2, 4, 7, 9, 12, 14, 16, 19, 21, 24, 26, 28, 31 };

    // One note of the scale on the glass; every good move climbs it.
    internal static void Note(int n, float volume = .3f) => TripSounds.Play("chime", null, null, volume, false, Mathf.Pow(2f, (Scale[Mathf.Clamp(n, 0, Scale.Length - 1)] - 5) / 12f));

    private static void Stop(float seconds) => _stop = Mathf.Max(_stop, Time.unscaledTime + seconds);

    // The edge of the picture lights up; the work in the middle stays clear.
    private static void Flash(Color colour, float power, float seconds) => VanceJuice.Edge(colour, power * .42f, seconds);

    // Golden sparks.
    private static void Glint(Vector3 at, int count) =>
        VanceJuice.Spray(at, Vector3.up * 1.2f + _s!.Root.forward * .5f, .9f, count, .006f, VanceTripKit.Glow("brew-spark", new Color(1f, .72f, .24f), 2.4f), _s.Root.position.y, 1.2f);

    private static readonly Color Gold = new(1f, .74f, .26f);

    // Sparks in the colours of the rye.
    private static void Party(Vector3 at, int count, float up, float spread)
    {
        for (int i = 0; i < 6; i++)
        {
            var colour = Color.HSVToRGB(i / 6f, .72f, 1f);
            VanceJuice.Spray(at, Vector3.up * up, spread, Mathf.Max(1, count / 6), .013f, VanceTripKit.Glow("brew-party-" + i, colour, 2.4f), _s!.Root.position.y, 2.2f);
        }
    }

    // A window of another station that is still open would lie over the work.
    private static void CloseWindows()
    {
        if (Singleton<CauldronInterface>.InstanceExists && Singleton<CauldronInterface>.Instance.IsOpen) Singleton<CauldronInterface>.Instance.Close();
        if (!Singleton<LabOvenCanvas>.InstanceExists || !Singleton<LabOvenCanvas>.Instance.IsOpen) return;
        Mod.Warn("Brewing: the oven's window was still open; it is closed.");
        Singleton<LabOvenCanvas>.Instance.Close();
    }

    // A script's hand (dev): works each step by itself, well or badly.
    private static bool _auto, _autoGood;
    internal static string Hand = "";

    internal static bool Active => _s != null;
    private static Step Now => Steps[_at];
    private static float Age => Time.unscaledTime - _from;

    // -------------------------------------------------------------------------------------------------------------------
    // Begin and end
    // -------------------------------------------------------------------------------------------------------------------

    internal static bool Begin(Cauldron native)
    {
        string? id = BrewStations.IdOf(native);
        var station = native != null ? BrewModels.Of(native) : null;
        if (Active || id == null || station == null || BrewStations.State(native!, id) != Cauldron.EState.Ready)
        {
            Mod.Warn("Brewing: the work does not start (" + (Active ? "it runs already" : station == null ? "the station has no model" : "it is not ready") + ").");
            // Without the model the round starts without the hand work.
            if (!Active && id != null && station == null) BrewStations.Start(native!, 0);
            return false;
        }
        _native = native;
        _s = station;
        station.Worked = true;
        Steps.Clear();
        Marks.Clear();
        if (station.Kettle && BrewStations.WaitsForTap(native!)) Steps.Add(Step.Draw);
        else if (station.Kettle) Steps.AddRange(new[] { Step.Grind, Step.Water, Step.Stir, Step.Boil });
        else if (BrewStations.WaitsForTap(native!)) Steps.AddRange(new[] { Step.Hammer, Step.Bottle, Step.Done });
        else Steps.AddRange(new[] { Step.Pour, Step.Lock });
        _auto = Hand.Length > 0;
        _autoGood = Hand != "bad";
        _closing = false;
        BrewModels.Loop(station, null, 0f);

        CloseWindows();
        TripSounds.Warm("chime", "bell");
        _state = new State("Brewing", SceneState.Current.InGame.Cast<IStateMachine>(), StateProperties.EPreset.Task);
        _state.EnableAutoExitListener();
        _left = (Il2CppSystem.Action)(System.Action)(() => Leave("stopped"));
        _state.add_OnRemovedFromStack(_left);
        _state.PushToDefaultParent();
        PlayerSingleton<PlayerCamera>.Instance.AddActiveUIElement(BlockName);
        _at = -1;
        Mod.Log("Brewing: the work at " + id + " begins, " + Steps.Count + " steps.");
        Next();
        return true;
    }

    // Escape, or the station is gone: everything back as it was.
    internal static void Leave(string why)
    {
        if (!Active) return;
        var native = _native;
        Mod.Log("Brewing: the work ends (" + why + ").");
        Clean();
        if (native != null && why == "stopped" && Singleton<CauldronInterface>.InstanceExists && Used(native)) Singleton<CauldronInterface>.Instance.Open(native);
    }

    private static bool Used(Cauldron native) => native.PlayerUserObject != null && Player.Local != null && native.PlayerUserObject.Pointer == Player.Local.NetworkObject.Pointer;

    private static void Finish()
    {
        var native = _native!;
        float mean = Marks.Count > 0 ? Marks.Average() : .5f;
        // Draining moves what is done already and leaves its quality alone.
        int better = Steps.Contains(Step.Draw) ? 0 : mean >= .8f ? 1 : mean < .4f ? -1 : 0;
        Mod.Log("Brewing: marks " + string.Join(", ", Marks.Select(m => m.ToString("0.00"))) + ", mean " + mean.ToString("0.00") + ", quality " + better.ToString("+0;-0;0") + ".");
        Clean();
        BrewStations.Start(native, better);
        if (Singleton<CauldronInterface>.InstanceExists && Used(native)) Singleton<CauldronInterface>.Instance.Open(native);
    }

    private static void Clean()
    {
        if (_s != null)
        {
            BrewModels.Heap(_s, 0f);
            BrewModels.Fill(_s, 0f);
            BrewModels.Slide(_s, 0f, 0f, 9f);
            foreach (var bit in _s.Flow) BrewModels.On(bit, false);
            for (int i = 0; i < _s.FlowAt.Count; i++) _s.FlowAt[i] = -1f;
            BrewModels.Lights(_s, 0);
            BrewModels.Shine(_s, 0f);
        }
        VanceJuice.HoldEdge(0f);
        BrewFlow.Clear();
        BrewInk.End();
        if (_closing) return;
        _closing = true;
        var station = _s;
        _s = null;
        _native = null;
        foreach (var piece in Loose) if (piece != null) Object.Destroy(piece.gameObject);
        Loose.Clear();
        _pail = _skin = null;
        Quiet();
        if (station != null && station.Root != null)
        {
            BrewModels.Loop(station, null, 0f);
            Rest(station);
            station.Worked = false;
        }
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

    private static void Rest(Station s)
    {
        void Back(string part, Vector3 at, Quaternion turn)
        {
            var t = s[part];
            if (t == null) return;
            t.localPosition = at;
            t.localRotation = turn;
            t.localScale = Vector3.one;
        }
        Back("kettle", Vector3.zero, Quaternion.identity);
        Back("crank", BrewModels.CrankAt, Quaternion.identity);
        Back("pinion", BrewModels.PinionAt, Quaternion.identity);
        Back("valve", BrewModels.ValveAt, Quaternion.identity);
        Back("knob", BrewModels.KnobAt, Quaternion.identity);
        Back("paddle", BrewModels.PaddleAt, BrewModels.PaddleRest);
        Back("wort", BrewModels.BucketAt, Quaternion.identity);
        Back("mallet", BrewModels.MalletAt, BrewModels.MalletRest);
        Back("tap", BrewModels.TapAt, Quaternion.identity);
        Back("taphandle", BrewModels.TapAt + new Vector3(0f, .050f, .079f), Quaternion.identity);
        Back("airlock", BrewModels.BungAt, Quaternion.identity);
        Back("airlockglass", BrewModels.BungAt, Quaternion.identity);
        for (int i = 0; i < s.Ears.Count; i++) s.Ears[i].localPosition = BrewModels.EarPlace(i);
        for (int i = 0; i < s.Bottles.Count; i++)
        {
            s.Bottles[i].localPosition = BrewModels.BottlePlace(i);
            s.Bottles[i].localRotation = Quaternion.Euler(0f, i * 47f % 40f - 20f, 0f);
        }
        BrewModels.Boil(s, BrewModels.Full, 0f, 5f);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The steps
    // -------------------------------------------------------------------------------------------------------------------

    private static void Mark(float value)
    {
        value = Mathf.Clamp01(value);
        Marks.Add(value);
        bool great = value >= .8f, bad = value < .4f;
        Shout(great ? Text.T("PERFECT") : bad ? Text.T("OOPS") : Text.T("GOOD"), great ? new Color(1f, .82f, .30f) : bad ? new Color(1f, .36f, .26f) : new Color(.72f, .95f, .60f));
        VanceJuice.Sound(null, great ? .55f : .3f, great ? "glossy_success_13" : bad ? "Metal Squeak" : "Metal light ding");
        if (!great) return;
        VanceJuice.Punch(-4f);
        Flash(Gold, .5f, .7f);
        for (int i = 0; i < 4; i++)
        {
            int n = 5 + i * 2;
            VanceJuice.After(.05f + i * .07f, "a perfect step", () => Note(n, .22f));
        }
    }

    private static void Next()
    {
        _at++;
        _from = Time.unscaledTime;
        _spent = _progress = _value = _speed = 0f;
        _nextTick = 0f;
        _over = null;
        _lastAngle = null;
        _groove = _spin = 0f;
        _notes = _run = 0;
        _grabbed = false;
        VanceJuice.HoldEdge(0f);
        if (_at >= Steps.Count) { Finish(); return; }
        var view = Views[Now];
        var eye = _s!.World(view.Eye);
        PlayerSingleton<PlayerCamera>.Instance.OverrideTransform(eye, Quaternion.LookRotation(_s.World(view.Look) - eye), Settle);
        PlayerSingleton<PlayerCamera>.Instance.OverrideFOV(view.Fov, Settle);
        Enter();
        Mod.Log("Brewing: step " + Now + ".");
    }

    // The step is over: its end stays on the screen for a moment.
    private static void Over(float seconds) => _over ??= Time.unscaledTime + seconds;

    internal static void Tick()
    {
        if (!Active) return;
        var s = _s!;
        if (_native == null || s.Root == null)
        {
            Leave("the station is gone");
            return;
        }
        float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
        _spent += dt;
        Read();
        BrewFlow.Tick(dt);
        // A hard hit holds the picture for a blink.
        if (Time.unscaledTime < _stop) return;
        if (_over.HasValue)
        {
            Idle(s, dt);
            if (Time.unscaledTime >= _over.Value) Next();
            return;
        }
        if (Age < Settle) { Idle(s, dt); return; }
        switch (Now)
        {
            case Step.Grind: Grind(s, dt); break;
            case Step.Water: Fill(s, dt); break;
            case Step.Stir: Stir(s, dt); break;
            case Step.Boil: Heat(s, dt); break;
            case Step.Draw: Draw(s, dt); break;
            case Step.Pour: Pour(s, dt); break;
            case Step.Lock: Lock(s, dt); break;
            case Step.Hammer: Hammer(s, dt); break;
            case Step.Bottle: Bottle(s, dt); break;
            case Step.Done: Done(s, dt); break;
        }
    }

    // What goes on by itself in the pauses.
    private static void Idle(Station s, float dt)
    {
        if (s.Kettle)
        {
            BrewModels.Burn(s, Now == Step.Boil && _over.HasValue ? .45f : 0f, dt);
            if (Now == Step.Boil && _over.HasValue) BrewModels.Boil(s, _level, .7f, dt);
            // The wheel runs out by itself, the last of the grist comes down.
            if (Now == Step.Grind)
            {
                _spin *= Mathf.Exp(-dt * 1.4f);
                BrewModels.Turn(s, _spin * dt);
                BrewModels.Slide(s, _over.HasValue ? Mathf.Clamp01(Mathf.Abs(_spin) / 900f) * .5f : 0f, _progress, dt);
                Drop(s, dt);
            }
            if (Now == Step.Water && _over.HasValue) BrewModels.Lights(s, _lit, _state2, .9f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 14f)));
            if (s["mash"] is { } mash && mash.gameObject.activeSelf) mash.Rotate(0f, _speed * dt * .5f, 0f, Space.Self);
        }
    }

    private static void Enter()
    {
        var s = _s!;
        switch (Now)
        {
            case Step.Grind:
                Tell(Text.T("Hold and turn the crank"));
                _landed = 0;
                _shown = 0f;
                for (int i = 0; i < s.Ears.Count; i++)
                {
                    BrewModels.On(s.Ears[i], true);
                    s.Ears[i].localPosition = BrewModels.EarPlace(i) + Vector3.up * (.75f + i * .34f);
                }
                BrewModels.On(s["wort"], false);
                break;
            case Step.Water:
                Tell(Text.T("Hold the red wheel until the water reaches the rivets"));
                break;
            case Step.Stir:
                // The grist comes off the floor with the first turns; the water is still clear.
                BrewInk.Begin(s.Root);
                BrewModels.Lights(s, 0);
                var top = s.World(new Vector3(0f, _level, BrewModels.KettleZ));
                VanceJuice.Sound(top, .6f, "Small_Single_Splash_01");
                VanceJuice.Splash(top, Vector3.up * 1.3f, .7f, 16, .010f, BrewModels.Water, top.y - .02f, 1f);
                BrewModels.Puff(s, new Vector3(0f, .95f, BrewModels.KettleZ), .9f);
                Tell(Text.T("Hold and stir in circles, but do not spill"));
                break;
            case Step.Boil:
                Tell(Text.T("Hold to open the gas. Keep the needle in the green"));
                _value = .12f;
                VanceJuice.Sound(s.World(BrewModels.KnobAt), .5f, "Metal light ding");
                break;
            case Step.Draw:
                Tell(Text.T("Hold to open the tap, let go at the upper hoop"));
                BrewModels.On(s["wort"], false);
                BrewModels.Level(s["mash"], BrewModels.Full - .02f, 1f);
                Pail(BrewModels.BucketAt);
                Skin(0f, 0f, Vector3.forward);
                break;
            case Step.Pour:
                Tell(Text.T("Hold the bucket over the funnel and tip it with A and D"));
                BrewModels.On(s["airlock"], false);
                BrewModels.On(s["airlockglass"], false);
                Pail(PailRest - Vector3.up * PailHalf);
                Skin(1f, 0f, Vector3.forward);
                _hand = PailRest;
                _tilt = _turning = 0f;
                Loose.Add(Put("funnel", BrewModels.BungAt, Quaternion.identity));
                _swallow = BrewModels.Round(s.Root, "Swallow", BrewModels.BungAt, .1f, .003f, BrewModels.Black);
                Loose.Add(_swallow);
                break;
            case Step.Lock:
                Tell(Text.T("Hold the bung and pull it down into the hole"));
                foreach (var piece in Loose) if (piece != null) Object.Destroy(piece.gameObject);
                Loose.Clear();
                _pail = _skin = null;
                _stage = _slow = _blows = 0;
                _depth = 0f;
                _hand = BungRest;
                BrewModels.On(s["airlock"], true);
                if (s["airlock"] is { } bung) bung.localPosition = _hand;
                BrewModels.On(s["airlockglass"], false);
                break;
            case Step.Hammer:
                Tell(Text.T("Hold, draw the mallet back and strike fast"));
                BrewModels.On(s["cork"], true);
                BrewModels.On(s["tap"], false);
                BrewModels.On(s["taphandle"], false);
                _speed = 0f;
                break;
            case Step.Bottle:
                Tell(Text.T("Hold to pour, let go at the neck ({0}/{1})", 0, Count));
                _bottle = null;
                _filled = 0;
                _streak = 0;
                break;
            case Step.Done:
                Tell("");
                break;
        }
    }

    private static Transform Put(string model, Vector3 at, Quaternion turn)
    {
        var drawn = BreadModels.Put(model, _s!.Root, at, turn, 1f);
        return drawn != null ? drawn.transform : new GameObject("Based_" + model).transform;
    }

    // ---- the kettle -------------------------------------------------------------------------------------------------

    private const float Turns = 7f;
    private static int _landed;
    private static float _shown;

    // The sheaves fall into the hopper one after another and burst into grain.
    private static void Drop(Station s, float dt)
    {
        for (int i = 0; i < s.Ears.Count; i++)
        {
            var ear = s.Ears[i];
            if (!ear.gameObject.activeSelf) continue;
            float floor = BrewModels.GrainHigh(_shown) + .03f;
            float y = ear.localPosition.y - dt * (3.4f + Age * 1.5f);
            ear.localPosition = new Vector3(ear.localPosition.x, y, ear.localPosition.z);
            ear.Rotate(0f, 260f * dt, 0f, Space.World);
            if (y > floor) continue;
            BrewModels.On(ear, false);
            var at = s.World(new Vector3(BrewModels.HopperAt.x, floor, BrewModels.HopperAt.z));
            VanceJuice.Sound(at, .42f, "Wood4", "Wood3");
            VanceJuice.Sound(at, .35f, VanceSounds.Kind.Crack, 1.1f + _landed * .06f);
            VanceJuice.Spray(at, Vector3.up * 1.5f, .8f, 9, .012f, _landed % 2 == 0 ? BrewModels.Grist : BrewModels.Meal, s.Root.position.y, 2f);
            VanceJuice.Kick(.9f, 0f, _landed % 2 == 0 ? .5f : -.5f);
            _landed++;
        }
        float left = Mathf.Max(0f, _landed / (float)Mathf.Max(1, s.Ears.Count) - _progress);
        _shown = Mathf.Lerp(_shown, left, dt * 11f);
        BrewModels.Fill(s, _shown, Mathf.Clamp01(Mathf.Abs(_spin) / 900f) * .0022f);
    }

    private static void Grind(Station s, float dt)
    {
        Drop(s, dt);
        // The wheel is heavy: the hand gives it speed, let go it runs on by itself.
        float hand = Circle(BrewModels.CrankAt, dt, 330f) / Mathf.Max(dt, .001f);
        if (Mathf.Abs(hand) > 30f) _spin = Mathf.Lerp(_spin, hand, dt * 9f);
        else _spin *= Mathf.Exp(-dt * (_held ? 5f : .9f));
        float pace = Mathf.Abs(_spin);
        BrewModels.Turn(s, _spin * dt);
        s["kettle"]?.SetLocalPositionAndRotation(UnityEngine.Random.insideUnitSphere * Mathf.Min(pace, 900f) * .0000028f, Quaternion.identity);
        _groove = Mathf.Clamp01(_groove + dt * (pace > 380f ? .55f : -.8f));
        float before = _progress, most = _landed / (float)Mathf.Max(1, s.Ears.Count);
        _progress = Mathf.Min(most, _progress + pace * dt / (360f * Turns) * (1f + _groove * .5f));
        bool bites = _progress > before;
        BrewModels.Heap(s, _progress);
        BrewModels.Slide(s, bites ? Mathf.Clamp01(pace / 800f) : 0f, _progress, dt);
        BrewModels.Loop(s, pace > 40f ? "Sand pour" : null, Mathf.Clamp01(pace / 600f) * .30f, .6f + Mathf.Clamp01(pace / 1000f) * .8f);
        var rollers = s.World(new Vector3(BrewModels.HopperAt.x, 1.22f, BrewModels.HopperAt.z));
        // The kernels crackle between the rollers, faster and higher with the wheel.
        if (bites && pace > 60f && Time.unscaledTime >= _nextTick)
        {
            _nextTick = Time.unscaledTime + Mathf.Lerp(.20f, .055f, pace / 900f);
            VanceJuice.Sound(rollers, .14f + .10f * _groove, VanceSounds.Kind.Crack, 1.25f + pace / 1100f);
            VanceJuice.Spray(s.World(new Vector3(BrewModels.HopperAt.x, BrewModels.GrainHigh(_shown) + .02f, BrewModels.HopperAt.z)), Vector3.up * (.5f + pace / 1000f), .35f, 1, .011f, BrewModels.Meal, s.Root.position.y, 1.2f);
            VanceJuice.Shake(.02f + .03f * _groove);
        }
        // Every eighth a sheaf is through: a crunch, and a note that climbs while the wheel keeps its pace.
        int parts = BrewStations.EarsNeeded;
        if ((int)(_progress * parts + .001f) > (int)(before * parts + .001f))
        {
            int n = (int)(_progress * parts + .001f);
            _run = _groove > .45f ? _run + 1 : 0;
            Note(n, .20f + .18f * _groove);
            var gears = s.World(BrewModels.PinionAt + Vector3.forward * .03f);
            VanceJuice.Sound(rollers, .7f, VanceSounds.Kind.Crack, .7f + n * .05f);
            VanceJuice.Kick(-1.1f, UnityEngine.Random.Range(-.7f, .7f), UnityEngine.Random.Range(-1f, 1f));
            VanceJuice.Punch(-1.2f - _groove);
            VanceJuice.Burst(VanceJuice.Dirt.Dust, s.World(BrewModels.ChuteAt), .30f, 1.6f);
            if (_groove > .45f) Glint(gears, 8);
            if (_run > 1) Shout(Text.T("CRUNCH x{0}", _run), Color.Lerp(Gold, new Color(1f, .40f, .30f), _run / 8f));
        }
        if (_progress < 1f) return;
        BrewModels.Loop(s, null, 0f);
        VanceJuice.Sound(rollers, .6f, "Wood impact 2");
        VanceJuice.Burst(VanceJuice.Dirt.Dust, s.World(new Vector3(.15f, .85f, BrewModels.KettleZ)), .8f, 2f);
        Mark(_spent < 13f ? 1f : _spent < 22f ? .7f : .5f);
        Over(1f);
    }

    // The ring of rivets inside sits at .838; the marks are the liquid's height.
    private const float WaterLow = .800f, WaterHigh = .860f, Brim = .925f;

    private static int _lit, _state2;
    private static float _holding;

    private static void Fill(Station s, float dt)
    {
        bool open = _held;
        // Held longer the valve opens wider: quicker, and harder to stop in time.
        _holding = open ? _holding + dt : 0f;
        _speed = Mathf.MoveTowards(_speed, open ? 1f + Mathf.Clamp01(_holding - .8f) * .7f : 0f, dt * (open ? 2.2f : 6f));
        s["valve"]?.SetLocalPositionAndRotation(BrewModels.ValveAt, Quaternion.Euler(0f, 0f, _speed * -260f));
        if (_down) VanceJuice.Sound(s.World(BrewModels.ValveAt), .4f, "Metal Squeak");
        _progress = Mathf.Min(1f, _progress + _speed * dt / 4.2f);
        float y = Mathf.Lerp(BrewModels.Bottom, Brim + .012f, Mathf.Pow(_progress, .92f));
        BrewModels.Level(s.Water, y, _progress > 0f ? 1f : 0f);
        s.Water?.Rotate(0f, (6f + 40f * _speed) * dt, 0f, Space.Self);
        BrewModels.Heap(s, y < .72f ? 1f : 0f);
        // The rivets light up with the water, each with its note; the whole ring is lit where it belongs.
        int lit = Mathf.Clamp(Mathf.FloorToInt(Mathf.InverseLerp(BrewModels.Bottom + .02f, WaterLow, y) * BrewModels.Rivets), 0, BrewModels.Rivets);
        int state = y > WaterHigh ? 2 : lit == BrewModels.Rivets ? 1 : 0;
        if (lit > _lit && lit % 2 == 0) Note(lit / 2, .16f);
        if (state != _state2 && state == 1)
        {
            Flash(new Color(.45f, 1f, .35f), .35f, .5f);
            VanceJuice.Punch(-2f);
        }
        if (state != _state2 && state == 2)
        {
            VanceJuice.Sound(s.World(BrewModels.ValveAt), .7f, "Metal Squeak");
            VanceJuice.Kick(1.4f, 0f, 1f);
        }
        _lit = lit;
        _state2 = state;
        BrewModels.Lights(s, lit, state, state == 0 ? 0f : .45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 11f)));
        BrewModels.Shine(s, lit / (float)BrewModels.Rivets * .45f, state == 1 ? .32f : state == 2 ? 0f : .1f);
        if (_speed > .05f) BrewFlow.Run(s.World(BrewModels.SpoutAt), Vector3.down, Mathf.Clamp01(_speed), .62f, BrewFlow.Water, s.World(new Vector3(0f, y, 0f)).y);
        BrewModels.Loop(s, _speed > .05f ? "Running water loop" : null, _speed * .26f, .8f + _progress * .7f);
        var land = s.World(new Vector3(BrewModels.SpoutAt.x, y, BrewModels.SpoutAt.z));
        if (_speed > .3f && Time.unscaledTime >= _nextTick)
        {
            _nextTick = Time.unscaledTime + .06f;
            VanceJuice.Splash(land, Vector3.up * 1.1f, .5f, 2, .010f, BrewModels.Water, land.y - .02f, .5f);
            VanceJuice.Shake(.03f);
        }
        if (y >= Brim)
        {
            // Over the rim: a flood on the floor.
            BrewModels.Loop(s, null, 0f);
            VanceJuice.Sound(land, .8f, "Water splash");
            VanceJuice.Splash(s.World(new Vector3(0f, Brim, .34f)), s.Root.forward * 1.3f + Vector3.up * .6f, .7f, 26, .02f, BrewModels.Water, s.Root.position.y, 2f);
            VanceJuice.Kick(2f);
            _level = Brim - .03f;
            Mark(.15f);
            Over(.9f);
            return;
        }
        if (open || _speed > .02f || y < WaterLow - .11f) return;
        _level = y;
        float miss = y < WaterLow ? WaterLow - y : y > WaterHigh ? y - WaterHigh : 0f;
        if (miss <= 0f) Party(s.World(new Vector3(0f, y + .04f, BrewModels.KettleZ)), 24, 2.0f, 1.0f);
        Mark(1f - miss / .09f);
        Over(.9f);
    }

    private static float _level = BrewModels.Full;

    private static void Stir(Station s, float dt)
    {
        var middle = new Vector3(0f, _level, BrewModels.KettleZ);
        float turned = Circle(middle, dt, 420f);
        // The mash is heavy: it takes the hand's speed slowly and turns on when the hand rests.
        // After a stutter the hand has gone on for the whole time of it, longer than the step's own clock counts.
        _speed = Mathf.Lerp(_speed, turned / Mathf.Max(dt, Mathf.Max(Time.unscaledDeltaTime, .001f)), dt * (_held ? 4.5f : 1.1f));
        float pace = Mathf.Abs(_speed);
        _groove = Mathf.Clamp01(_groove + dt * (pace > 260f && pace < 700f ? .5f : -.9f));
        // The blade follows the hand on the liquid.
        var paddle = s["paddle"];
        if (paddle != null)
        {
            float a = _paddleAngle;
            var foot = new Vector3(Mathf.Cos(a) * .22f, _level - .17f, BrewModels.KettleZ + Mathf.Sin(a) * .22f);
            paddle.localPosition = Vector3.Lerp(paddle.localPosition, foot, dt * 14f);
            paddle.localRotation = Quaternion.Slerp(paddle.localRotation, Quaternion.Euler(Mathf.Sin(a) * 13f - 6f, -a * Mathf.Rad2Deg, -Mathf.Cos(a) * 13f), dt * 14f);
        }
        var mash = s["mash"];
        // The black comes off the paddle and is drawn out by the turning water. When it lies everywhere, it clears
        // over the finished mash with its foam, which has lain under it unseen.
        BrewModels.Heap(s, 1f - Mathf.Clamp01(_progress / .22f));
        float up = Mathf.SmoothStep(0f, 1f, (_progress - .72f) / .26f);
        // Under a film that lies black everywhere the water is no longer seen; left there it would stand above the sinking film.
        BrewModels.Level(s.Water, _level, up <= 0f ? 1f : 0f);
        s.Water?.Rotate(0f, -_speed * dt * .5f, 0f, Space.Self);
        BrewModels.Level(mash, _level, up > 0f ? 1f : 0f);
        BrewModels.Ripen(mash, 1f);
        mash?.Rotate(0f, -_speed * dt * .8f, 0f, Space.Self);
        float inside = BrewModels.Inside(_level);
        BrewInk.Stir(new Vector3(0f, _level + Mathf.Lerp(.0018f, .0140f, (_progress - .5f) / .2f), BrewModels.KettleZ), inside * 1.985f, _speed * .8f,
            new Vector2(Mathf.Cos(_paddleAngle), Mathf.Sin(_paddleAngle)) * (.22f / inside), Mathf.Clamp01(pace / 260f) * 2.6f, Mathf.Clamp01((_progress - .34f) / .36f), 1f - up, dt);
        bool wild = pace > 700f;
        if (pace > 60f) _progress = Mathf.Min(1f, _progress + Mathf.Min(pace, 520f) * dt / (360f * 8.5f) * (1f + _groove * .5f));
        // It wakes up: a light in all colours out of the kettle, bubbles of it, and with every half turn the next note.
        float hue = Time.time * (.15f + .5f * _groove);
        BrewModels.Shine(s, (.3f + 1.3f * _groove) * Mathf.Clamp01(_progress * 2f), hue);
        _turned += pace * dt / 180f;
        if (_turned >= 1f && _progress < 1f)
        {
            _turned = 0f;
            _notes++;
            if (wild) VanceJuice.Sound(null, .25f, "Metal Squeak");
            else
            {
                Note(Mathf.RoundToInt(_progress * 12f), .12f + .22f * _groove);
                float a = _paddleAngle + Mathf.PI;
                var from = s.World(new Vector3(Mathf.Cos(a) * .2f, _level + .01f, BrewModels.KettleZ + Mathf.Sin(a) * .2f));
                int tint = _notes % 6;
                VanceJuice.Spray(from, Vector3.up * (1.0f + _groove), .35f, 2 + (int)(_groove * 5f), .015f, VanceTripKit.Glow("brew-party-" + tint, Color.HSVToRGB(tint / 6f, .72f, 1f), 2.4f), s.World(middle).y - .02f, 1.5f);
                VanceJuice.Kick(0f, 0f, (_notes % 2 == 0 ? .35f : -.35f) * (1f + _groove));
            }
        }
        BrewModels.Loop(s, pace > 60f ? "Liquid stirring" : null, Mathf.Clamp01(pace / 500f) * .34f, .75f + _progress * .5f);
        BrewModels.Boil(s, _level, Mathf.Clamp01(pace / 600f) * .5f, dt);
        // It starts to sing: a choir swells with the pace and the progress.
        if (_choir == null) _choir = VanceTripKit.Play("choir", s.Root, middle, .01f, true);
        if (_choir != null)
        {
            _sing = Mathf.Lerp(_sing, _progress * Mathf.Clamp01(pace / 300f) * .42f, dt * 4f);
            GameSound.Drive(_choir, _sing);
            _choir.pitch = .85f + _progress * .45f;
        }
        if (wild && Time.unscaledTime >= _nextTick)
        {
            _nextTick = Time.unscaledTime + .28f;
            _value += 1f;
            var edge = s.World(new Vector3(Mathf.Cos(_paddleAngle) * .36f, Brim, BrewModels.KettleZ + Mathf.Sin(_paddleAngle) * .36f));
            VanceJuice.Sound(edge, .5f, "Small_Single_Splash_01");
            VanceJuice.Splash(edge, (edge - s.World(middle)).normalized * 1.6f + Vector3.up * 1.2f, .5f, 9, .018f, BrewInk.Share > .5f ? BrewModels.Black : BrewModels.Water, s.Root.position.y, 2f);
            VanceJuice.Kick(.8f, 0f, UnityEngine.Random.Range(-1.4f, 1.4f));
            Tell(Text.T("Slower! It spills"));
        }
        if (_progress < 1f) return;
        BrewModels.Loop(s, null, 0f);
        Quiet();
        BrewInk.End();
        BrewModels.Level(s.Water, _level, 0f);
        BrewModels.Level(mash, _level, 1f);
        BrewModels.Puff(s, new Vector3(0f, .95f, BrewModels.KettleZ), 1.2f);
        Party(s.World(middle + Vector3.up * .05f), 42, 2.8f, 1.3f);
        Mark((_spent < 18f ? 1f : .75f) - _value * .12f);
        Over(.8f);
    }

    private static AudioSource? _choir;
    private static float _paddleAngle, _turned, _sing;

    private static void Quiet()
    {
        if (_choir != null) Object.Destroy(_choir.gameObject);
        _choir = null;
        _sing = 0f;
    }

    private const float Green = .62f, Red = .80f, GreenSeconds = 5.5f;
    private static float _foam;

    private static void Heat(Station s, float dt)
    {
        // The flame follows the hand at once, the kettle late: that is the whole art.
        _speed = Mathf.Lerp(_speed, _held ? 1f : 0f, dt * 2.6f);
        _value = Mathf.Clamp(_value + (_speed * .34f - .115f - _value * .06f) * dt, .05f, 1.02f);
        s["knob"]?.SetLocalPositionAndRotation(BrewModels.KnobAt, Quaternion.Euler(0f, 0f, (_held ? 1f : 0f) * 90f));
        if (_down || _up) VanceJuice.Sound(s.World(BrewModels.KnobAt), .35f, "Metal light ding");
        if (_down) VanceJuice.Punch(1.2f);
        BrewModels.Burn(s, _held ? 1f : .16f, dt);
        BrewModels.Needle(s, _value + Mathf.Sin(Time.time * 31f) * .004f);
        BrewModels.Loop(s, "Pot of liquid boil loop", .05f + Mathf.Clamp01(_value) * .24f, .7f + _value * .5f);
        bool inside = _value > Green && _value < Red;
        if (inside)
        {
            float was = _progress;
            _progress += dt / GreenSeconds;
            _groove = Mathf.Clamp01(_groove + dt * .4f);
            if ((int)(_progress * 9f) > (int)(was * 9f))
            {
                Note((int)(_progress * 9f), .16f + .2f * _groove);
                VanceJuice.Punch(-.6f - _groove);
                Glint(s.World(new Vector3(UnityEngine.Random.Range(-.1f, .1f), .20f, .40f)), 6);
            }
        }
        else _groove = Mathf.Max(0f, _groove - dt);
        // The edge of the picture closes in before it boils over.
        VanceJuice.HoldEdge(Mathf.InverseLerp(Red, 1f, _value) * .8f);
        if (_value > Red) VanceJuice.Shake(.02f + Mathf.InverseLerp(Red, 1f, _value) * .05f);
        BrewModels.Shine(s, .4f + _groove * .9f, inside ? .30f + .05f * Mathf.Sin(Time.time * 3f) : _value >= Red ? 0f : .09f);
        float rise = Mathf.InverseLerp(Green - .1f, 1f, _value);
        _foam = Mathf.Lerp(_foam, rise, dt * 5f);
        float y = Mathf.Min(_level + _foam * .10f, Brim + .02f);
        BrewModels.Level(s["mash"], y, 1f);
        s["mash"]?.Rotate(0f, (20f + _value * 60f) * dt, 0f, Space.Self);
        BrewModels.Level(s.Water, _level, 0f);
        BrewModels.Boil(s, y, Mathf.Clamp01(_value * 1.2f - .2f), dt);
        if (inside) VanceJuice.Shake(.012f);
        if (_value > .3f && Time.unscaledTime >= _nextTick)
        {
            _nextTick = Time.unscaledTime + Mathf.Lerp(.9f, .22f, _value);
            BrewModels.Puff(s, new Vector3(UnityEngine.Random.Range(-.2f, .2f), .97f, BrewModels.KettleZ), .5f + _value * .7f);
        }
        if (_value >= 1f)
        {
            // It boils over into the flame.
            _boiledOver++;
            _value = .56f;
            _speed = 0f;
            VanceJuice.Sound(s.World(new Vector3(0f, .9f, 0f)), .9f, "Water splash");
            VanceJuice.Sound(s.World(new Vector3(0f, .2f, .3f)), .6f, VanceSounds.Kind.Gasp, .6f);
            for (int i = 0; i < 5; i++)
            {
                float a = Mathf.PI * (.15f + i * .175f);
                var edge = new Vector3(Mathf.Cos(a) * .40f, Brim + .02f, BrewModels.KettleZ + Mathf.Sin(a) * .40f);
                VanceJuice.Splash(s.World(edge), s.Root.TransformDirection(new Vector3(Mathf.Cos(a), .4f, Mathf.Sin(a))) * 1.1f, .4f, 9, .035f, BrewModels.Foam, s.Root.position.y, 3f);
            }
            VanceJuice.Burst(VanceJuice.Dirt.Steam, s.World(new Vector3(0f, .35f, .45f)), 1.6f);
            VanceJuice.Kick(3.5f, 0f, 2f);
            VanceJuice.Shake(.6f);
            Shout(Text.T("BOILED OVER"), new Color(1f, .36f, .26f));
        }
        if (_progress < 1f) return;
        BrewModels.Loop(s, null, 0f);
        s["knob"]?.SetLocalPositionAndRotation(BrewModels.KnobAt, Quaternion.identity);
        VanceJuice.HoldEdge(0f);
        BrewModels.Puff(s, new Vector3(0f, 1.0f, BrewModels.KettleZ), 1.8f);
        VanceJuice.Kick(-2.4f);
        Mark(1.15f - _boiledOver * .4f - Mathf.Max(0f, _spent - 13f) * .025f);
        Tell(Text.T("It simmers for {0} hours", BrewStations.KettleMinutes / 60));
        Over(2.6f);
    }

    private static int _boiledOver;

    // ---- the bucket -------------------------------------------------------------------------------------------------

    // The empty bucket and the wort's surface in it, which rises, sinks and stays level while the bucket is tipped.
    private static Transform? _pail, _skin;
    private const float PailHalf = .12f, PailRim = .115f, PailWide = .122f, PailFull = .1865f;

    private static void Pail(Vector3 at)
    {
        _pail = Put("bucket", at, Quaternion.identity);
        Loose.Add(_pail);
        _skin = BreadModels.Put("wortskin", _pail, new Vector3(0f, PailFull, 0f), Quaternion.identity, 1f)?.transform;
    }

    private static void Skin(float full, float tilt, Vector3 axis)
    {
        if (_skin == null || _pail == null) return;
        BrewModels.On(_skin, full > .02f);
        float level = Mathf.LerpUnclamped(.030f, PailFull, full), lean = Mathf.Min(Mathf.Abs(tilt), 42f), slope = Mathf.Tan(lean * Mathf.Deg2Rad);
        // Leaning, its low edge stays above the bottom and its high edge below the rim.
        level = Mathf.Max(.028f + .100f * slope, Mathf.Min(level, .232f - .105f * slope));
        float wide = (.087f + .132f * (level - .045f * slope)) / .112f;
        _skin.localPosition = new Vector3(0f, level, 0f);
        _skin.localScale = new Vector3(wide / Mathf.Cos(lean * Mathf.Deg2Rad), 1f, wide);
        _skin.rotation = Quaternion.AngleAxis(tilt - Mathf.Sign(tilt) * lean, axis) * _s!.Root.rotation;
    }

    private static void Draw(Station s, float dt)
    {
        _speed = Mathf.MoveTowards(_speed, _held ? 1f : 0f, dt * (_held ? 3f : 7f));
        if (_down || _up) VanceJuice.Sound(s.World(BrewModels.OutletAt), .25f, "Metal Squeak");
        float before = _progress;
        _progress += _speed * dt / 4f;
        if ((int)(_progress * 8f) > (int)(before * 8f) && _progress <= 1.05f) Note((int)(_progress * 8f), .16f);
        float rim = BrewModels.BucketAt.y + Mathf.Lerp(.03f, PailFull, _progress);
        if (_speed > .05f)
        {
            BrewFlow.Run(s.World(BrewModels.OutletAt), Vector3.down, _speed, .52f, BrewFlow.Wort, s.World(new Vector3(0f, rim, 0f)).y);
            if (Time.unscaledTime >= _nextTick)
            {
                _nextTick = Time.unscaledTime + .09f;
                var land = s.World(new Vector3(BrewModels.OutletAt.x, rim, BrewModels.OutletAt.z));
                VanceJuice.Splash(land, Vector3.up * .55f, .25f, 1, .006f, BrewModels.Black, land.y - .01f, .4f);
            }
        }
        if (_pail != null) _pail.localScale = new Vector3(1f, 1f + .012f * Mathf.Sin(Time.time * 34f) * _speed, 1f);
        Skin(_progress, 0f, Vector3.forward);
        BrewModels.Level(s["mash"], Mathf.Lerp(BrewModels.Full - .02f, .60f, _progress), _progress < 1.3f ? 1f : 0f);
        BrewModels.Shine(s, .7f * _speed, .09f);
        BrewModels.Loop(s, _speed > .05f ? "Liquid fill" : null, .30f * _speed, .7f + _progress * .8f);
        bool over = _progress > 1.17f;
        if (!over && (_held || _speed > .05f || _progress < .86f)) return;
        BrewModels.Loop(s, null, 0f);
        var top = s.World(BrewModels.BucketAt + Vector3.up * .24f);
        if (over)
        {
            VanceJuice.Sound(top, .6f, "Water splash");
            VanceJuice.Splash(top, Vector3.up * 1.1f, .9f, 22, .016f, BrewModels.Black, s.Root.position.y, 2.5f);
            VanceJuice.Kick(1.6f, 0f, 1.2f);
        }
        else VanceJuice.Sound(top, .5f, "Wood impact 1");
        Mark(over ? .2f : 1f - Mathf.Max(0f, Mathf.Abs(_progress - 1f) - .07f) * 3f);
        Tell(Text.T("Carry the bucket to a beer barrel"));
        Over(1.4f);
    }

    // ---- the barrel -------------------------------------------------------------------------------------------------

    private static float _funnel, _spilt, _aside;
    private static Transform? _swallow;

    // The held part: where its middle is, how far it leans, how it was gripped. The game's stations work the same way: the
    // mouse carries it in an upright plane before the player, left and right turn it.
    private static readonly Vector3 PailRest = new(-.40f, 1.44f, BrewModels.BungAt.z);
    private static Vector3 _hand, _grip;
    private static bool _grabbed;
    private static float _tilt, _turning, _axis;

    private static Vector3 Ahead => Vector3.ProjectOnPlane(PlayerSingleton<PlayerCamera>.Instance.Camera.transform.forward, Vector3.up).normalized;

    // The pointer in the upright plane through the bung hole.
    private static Vector3 Point(Station s)
    {
        var ray = PlayerSingleton<PlayerCamera>.Instance.Camera.ScreenPointToRay(new Vector3(_pointer.x, _pointer.y, 0f));
        var plane = new Plane(Ahead, s.World(BrewModels.BungAt));
        return plane.Raycast(ray, out float far) ? ray.GetPoint(far) : s.World(BrewModels.BungAt);
    }

    private static bool Near(Vector3 world, float share)
    {
        var at = PlayerSingleton<PlayerCamera>.Instance.Camera.WorldToScreenPoint(world);
        return (new Vector2(at.x, at.y) - _pointer).magnitude < Screen.height * share;
    }

    // Moves the held part after the mouse; let go it returns to its rest.
    private static void Carry(Station s, float dt, Vector3 rest, float reach, Func<Vector3, Vector3> within)
    {
        if (_down && Near(s.World(_hand), reach))
        {
            _grabbed = true;
            _grip = s.World(_hand) - Point(s);
            VanceJuice.Sound(s.World(_hand), .25f, "Wood impact 1");
        }
        if (!_held) _grabbed = false;
        var target = _grabbed ? s.Root.InverseTransformPoint(Point(s) + _grip) : rest + Vector3.up * Mathf.Sin(Time.time * 2.2f) * .008f;
        target.z = BrewModels.BungAt.z;
        _hand = Vector3.Lerp(_hand, _grabbed ? within(target) : target, Mathf.Clamp01(dt * (_grabbed ? 16f : 6f)));
    }

    private static void Pour(Station s, float dt)
    {
        Carry(s, dt, PailRest, .20f, at => new Vector3(Mathf.Clamp(at.x, -.60f, .60f), Mathf.Clamp(at.y, 1.36f, 1.78f), at.z));
        _turning = Mathf.Lerp(_turning, _grabbed ? -_axis * 125f : 0f, Mathf.Clamp01(dt * 7f));
        _tilt = Mathf.Clamp(_tilt + _turning * dt, -150f, 150f);
        if (!_grabbed) _tilt = Mathf.Lerp(_tilt, 0f, Mathf.Clamp01(dt * 6f));
        var axis = Ahead;
        var turn = Quaternion.AngleAxis(_tilt, axis) * s.Root.rotation;
        var middle = s.World(_hand);
        if (_pail != null) _pail.SetPositionAndRotation(middle - turn * Vector3.up * PailHalf, turn);
        // The fuller it is the earlier it runs.
        float left = 1f - _progress, starts = Mathf.Lerp(88f, 27f, Mathf.Pow(left, .7f)), past = Mathf.Abs(_tilt) - starts;
        float flow = left > 0f && past > 0f ? Mathf.Clamp01(.22f + past / 45f) : 0f;
        Skin(left, _tilt, axis);
        var low = Vector3.ProjectOnPlane(Vector3.down, turn * Vector3.up).normalized;
        var lip = middle + turn * Vector3.up * PailRim + low * PailWide;
        var hole = s.World(BrewModels.BungAt);
        float beside = Vector3.ProjectOnPlane(lip + low * .02f - hole, Vector3.up).magnitude;
        bool hits = beside < .105f;
        float part = flow * dt * .27f;
        _progress = Mathf.Min(1f, _progress + part);
        float into = hits ? flow : 0f;
        // The funnel swallows at its own pace; more than it holds runs over the barrel.
        _funnel = Mathf.Max(0f, _funnel + (into - .62f) * dt * 1.1f);
        if (flow > 0f)
        {
            float wood = hole.y - .03f;
            BrewFlow.Run(lip, low + Vector3.down * .25f, flow, .62f, BrewFlow.Wort, s.Root.position.y, at =>
            {
                var flat = s.Root.InverseTransformPoint(at) - BrewModels.BungAt;
                float aside = new Vector2(flat.x, flat.z).magnitude;
                // The funnel's slope: the further from its middle the higher it catches.
                return aside < .106f && flat.y < .025f + aside * .70f || at.y < wood && Mathf.Abs(flat.x) < .33f;
            });
            if (!hits)
            {
                _aside += part;
                if (Time.unscaledTime >= _nextTick)
                {
                    _nextTick = Time.unscaledTime + .12f;
                    var wet = new Vector3(lip.x, Mathf.Abs(s.Root.InverseTransformPoint(lip).x) < .33f ? wood : s.Root.position.y + .01f, lip.z);
                    VanceJuice.Splash(wet, Vector3.up * .9f, .7f, 3, .012f, BrewModels.Black, s.Root.position.y, 2f);
                    VanceJuice.Sound(wet, .3f, "Small_Single_Splash_01");
                    Tell(Text.T("Keep it over the funnel"));
                }
            }
        }
        BrewModels.Loop(s, flow > .02f ? "Liquid fill" : null, .14f + flow * .20f, .6f + _progress * .9f);
        if (_swallow != null)
        {
            float full = Mathf.Clamp01(_funnel / .30f), high = .062f + .056f * full;
            BrewModels.On(_swallow, into > .02f || _funnel > .01f);
            float across = Mathf.Lerp(.062f, .205f, full);
            _swallow.localPosition = BrewModels.BungAt + Vector3.up * high;
            _swallow.localScale = new Vector3(across, .0015f, across);
            _swallow.Rotate(0f, 420f * dt, 0f);
        }
        // The barrel swallows: every eighth a gulp, higher the fuller it is.
        if (into > .02f && (int)(_progress * 8f) > _notes)
        {
            _notes = (int)(_progress * 8f);
            VanceJuice.Sound(s.World(BrewModels.BungAt), .45f, VanceSounds.Kind.Gulp, .8f + _notes * .09f);
            Note(_notes, .16f);
            VanceJuice.Kick(.5f, 0f, _notes % 2 == 0 ? .4f : -.4f);
        }
        if (_funnel > .30f)
        {
            _funnel = 0f;
            _spilt++;
            var at = s.World(BrewModels.BungAt + Vector3.up * .12f);
            VanceJuice.Sound(at, .6f, "Water splash");
            VanceJuice.Splash(at, Vector3.up * 1.3f, 1.1f, 20, .022f, BrewModels.Black, s.Root.position.y, 2.5f);
            VanceJuice.Kick(1.6f, 0f, 1.5f);
            Tell(Text.T("Too fast! Let the funnel swallow"));
        }
        if (_progress < 1f) return;
        BrewModels.Loop(s, null, 0f);
        Mod.Log("Brewing: poured, " + (_aside * 100f).ToString("0") + " % beside the funnel, " + _spilt + " x over its rim.");
        Mark((_spent < 22f ? 1f : .8f) - _spilt * .25f - Mathf.Max(0f, _aside - .04f) * 2.2f);
        Over(.8f);
    }

    // ---- the bung ----------------------------------------------------------------------------------------------------

    // First the hand brings it down into the hole, then the mallet drives it in, then the glass goes on top.
    private static int _stage, _slow;
    private static float _swing, _swingFrom, _peak, _fastest;
    private static Vector2 _pointerFrom;
    private const float Loosely = .045f, BungTop = .040f, FullSwing = 85f, Reach = 300f;
    private static readonly Vector3 BungRest = BrewModels.BungAt + new Vector3(-.13f, .27f, 0f);

    private static void Lock(Station s, float dt)
    {
        var bung = s["airlock"];
        var glass = s["airlockglass"];
        var mallet = s["mallet"];
        var hole = BrewModels.BungAt;
        if (_stage == 0)
        {
            Carry(s, dt, BungRest, .16f, at =>
            {
                float aside = Mathf.Abs(at.x - hole.x);
                // Close over the hole it slides to the middle; beside it the wood stops it.
                if (aside < .055f && at.y < hole.y + .15f) at.x = hole.x;
                return new Vector3(Mathf.Clamp(at.x, -.45f, .45f), Mathf.Clamp(at.y, hole.y + (aside < .055f ? Loosely - .01f : .055f), hole.y + .42f), at.z);
            });
            if (bung != null) bung.localPosition = _hand;
            if (_hand.y > hole.y + Loosely + .003f || Mathf.Abs(_hand.x - hole.x) > .012f) return;
            _stage = 1;
            _grabbed = false;
            _swing = 34f;
            _peak = _fastest = _depth = 0f;
            VanceJuice.Sound(s.World(hole), .4f, "Wood impact 1");
            VanceJuice.Kick(.8f);
            Tell(Text.T("Hold, raise the mallet and strike down fast"));
            return;
        }
        if (bung != null) bung.localPosition = hole + Vector3.up * Mathf.Lerp(Loosely, 0f, _depth);
        if (_stage == 1)
        {
            bool hits = Swung(Vector2.up, dt);
            Swing(mallet, hole, Mathf.Max(0f, _swing));
            if (!hits) return;
            if (_peak > 14f) Strike(s, s.World(hole + Vector3.up * BungTop));
            _peak = 0f;
            _fastest = 0f;
            if (_depth < 1f) return;
            _stage = 2;
            _value = 0f;
            BrewModels.On(glass, true);
            return;
        }
        // The mallet goes back, the glass comes down.
        if (mallet != null)
        {
            mallet.localPosition = Vector3.Lerp(mallet.localPosition, BrewModels.MalletAt, Mathf.Clamp01(dt * 8f));
            mallet.localRotation = Quaternion.Slerp(mallet.localRotation, BrewModels.MalletRest, Mathf.Clamp01(dt * 8f));
        }
        _value = Mathf.Min(1f, _value + dt / .34f);
        if (glass != null) glass.localPosition = hole + Vector3.up * Mathf.Lerp(.22f, 0f, _value * _value);
        if (_value < 1f) return;
        var at = s.World(hole);
        VanceJuice.Sound(at, .8f, "Cork pop");
        VanceJuice.Punch(-4f);
        Flash(Gold, .4f, .5f);
        Party(at, 24, 2.2f, 1.1f);
        VanceJuice.After(.55f, "the first glug", () => VanceJuice.Sound(at, .5f, VanceSounds.Kind.Gulp, 1.7f));
        Mark(1f - _slow * .15f - Mathf.Max(0, _blows - _slow - 4) * .1f);
        Tell(Text.T("One day and it is beer"));
        Over(1.7f);
    }

    // The hand swings the mallet: along is the way on the screen that draws it back. True in the frame it comes down; _peak
    // says how far it was drawn back and _fastest how quickly it fell.
    private static bool Swung(Vector2 along, float dt)
    {
        _along = along;
        if (_down) (_swingFrom, _pointerFrom) = (_swing, _pointer);
        float target = 34f + Mathf.Sin(Time.time * 2.2f) * 1.5f;
        if (_held)
        {
            target = _swingFrom + Vector2.Dot(_pointer - _pointerFrom, along) / Screen.height * Reach;
            // Past either end the hand turns round where it is, without a way back to make up for.
            float kept = Mathf.Clamp(target, -30f, FullSwing);
            _swingFrom += kept - target;
            target = kept;
        }
        float was = _swing;
        _swing = Mathf.Lerp(_swing, target, Mathf.Clamp01(dt * (_held ? 32f : 7f)));
        if (_held)
        {
            if (_swing > was) { _peak = Mathf.Max(_peak, _swing); if (_swing - was > .5f) _fastest = 0f; }
            else _fastest = Mathf.Max(_fastest, (was - _swing) / Mathf.Max(dt, .001f));
        }
        return _held && _swing <= 0f && (was > 0f || _peak > 0f);
    }

    private static Vector2 _along = Vector2.up;

    // The mallet turns about its grip at the player's right hand; at 0 degrees its head lies on the bung.
    private static void Swing(Transform? mallet, Vector3 hole, float degrees)
    {
        if (mallet == null) return;
        float a = degrees * Mathf.Deg2Rad, top = BungTop + Mathf.Lerp(Loosely, 0f, _depth);
        var grip = hole + new Vector3(-.33f, top + .083f, 0f);
        var handle = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
        mallet.localPosition = Vector3.Lerp(mallet.localPosition, grip, .5f);
        mallet.localRotation = Quaternion.LookRotation(new Vector3(handle.y, -handle.x, 0f), handle);
    }

    private static void Strike(Station s, Vector3 at)
    {
        float power = Mathf.InverseLerp(170f, 720f, _fastest);
        _blows++;
        Mod.Log("Brewing: blow " + _blows + " on the bung with " + _fastest.ToString("0") + " degrees a second, power " + power.ToString("0.00") + ".");
        if (power < .22f)
        {
            _slow++;
            VanceJuice.Sound(at, .25f, "Wood impact 1");
            Shout(Text.T("TOO SLOW!"), new Color(1f, .52f, .34f));
            return;
        }
        _depth = Mathf.Min(1f, _depth + Mathf.Lerp(.24f, .50f, power));
        VanceJuice.Sound(at, .4f + power * .3f, "Wood impact 3", "Wood impact 2");
        VanceJuice.Sound(at, .22f * power, "Generic smooth hammer impact 1", "Generic smooth hammer impact 2");
        VanceJuice.Kick(1.4f + 2.6f * power, 0f, power * 1.5f);
        VanceJuice.Shake(.12f + .3f * power);
        VanceJuice.Punch(-4f * power);
        VanceJuice.Burst(VanceJuice.Dirt.Dust, at, .25f, 1.6f);
        VanceJuice.Spray(at, Vector3.up * 1.1f, .8f, 3 + (int)(power * 8f), .010f, BrewModels.Wood, s.Root.position.y, 2.5f);
        Note(Mathf.Min(10, 2 + (int)(_depth * 8f)), .24f);
        Stop(.03f + .05f * power);
        if (power > .7f) { Flash(Gold, .5f, .35f); Glint(at, 12); }
        Shout(power > .7f ? Text.T("BAM!") : Text.T("THUD"), power > .7f ? new Color(1f, .82f, .30f) : new Color(.9f, .86f, .76f));
    }

    private static float _depth;

    private static void Hammer(Station s, float dt)
    {
        var mallet = s["mallet"];
        var tap = s["tap"];
        var handle = s["taphandle"];
        if (!(tap?.gameObject.activeSelf ?? true))
        {
            // The tap is set against the cork.
            _depth = 0f;
            _swing = 34f;
            _peak = _fastest = 0f;
            _slow = _blows = 0;
            BrewModels.On(s["cork"], false);
            BrewModels.On(tap, true);
            BrewModels.On(handle, true);
        }
        float back = Mathf.Lerp(.085f, 0f, _depth);
        if (tap != null) tap.localPosition = BrewModels.TapAt + Vector3.forward * back;
        if (handle != null) handle.localPosition = BrewModels.TapAt + new Vector3(0f, .050f, .079f + back);
        var hit = BrewModels.TapAt + new Vector3(-.02f, .005f, .145f + back);
        // The mallet's grip and turn: at 0 degrees its face lies on the tap, drawn back its head comes towards the player.
        (Vector3 At, Quaternion Turn) Held(float degrees) => (hit + new Vector3(-.30f, .02f, .092f) + new Vector3(-.02f, .05f, .10f) * (degrees / FullSwing), Quaternion.Euler(0f, -degrees, -90f));
        // The way the head takes on the screen is the way the mouse takes.
        Vector2 Head(float degrees)
        {
            var (grip, turn) = Held(degrees);
            var seen = PlayerSingleton<PlayerCamera>.Instance.Camera.WorldToScreenPoint(s.World(grip + turn * new Vector3(0f, .33f, 0f)));
            return new Vector2(seen.x, seen.y);
        }
        bool struck = Swung((Head(FullSwing * .7f) - Head(0f)).normalized, dt);
        if (mallet != null)
        {
            var (grip, turn) = Held(Mathf.Max(0f, _swing));
            // From its place beside the barrel it comes into the hand; then it follows the hand at once.
            float near = Mathf.Clamp01(dt * (Age < Settle + .5f ? 14f : 60f));
            mallet.localPosition = Vector3.Lerp(mallet.localPosition, grip, near);
            mallet.localRotation = Quaternion.Slerp(mallet.localRotation, turn, near);
        }
        if (!struck) return;
        float power = Mathf.InverseLerp(170f, 720f, _fastest);
        bool swung = _peak > 14f;
        _peak = 0f;
        float fell = _fastest;
        _fastest = 0f;
        if (!swung) return;
        int blow = _blows++;
        var at = s.World(hit);
        if (power < .22f)
        {
            _slow++;
            VanceJuice.Sound(at, .3f, "Wood impact 1");
            Shout(Text.T("TOO SLOW!"), new Color(1f, .52f, .34f));
            Mod.Log("Brewing: blow " + (blow + 1) + " on the tap with " + fell.ToString("0") + " degrees a second is too slow.");
            return;
        }
        _force += power;
        _depth = Mathf.Min(1f, _depth + Mathf.Lerp(.20f, .42f, power));
        VanceJuice.Sound(at, .65f + power * .35f, "Generic smooth hammer impact 1", "Generic smooth hammer impact 2", "Generic smooth hammer impact 3");
        VanceJuice.Sound(at, .5f * power, "Wood impact 3");
        VanceJuice.Kick(-2f - 4f * power, 0f, power * 3f);
        VanceJuice.Shake(.2f + .45f * power);
        VanceJuice.Punch(-6f * power);
        if (power > .5f) Stop(.04f + .07f * power);
        if (power > .7f)
        {
            Flash(Gold, .7f, .45f);
            Glint(at, 18);
            Note(2 + blow * 2, .3f);
        }
        VanceJuice.Spray(at, s.Root.forward * 1.6f + Vector3.up * .8f, 1f, 4 + (int)(power * 10), .012f, BrewModels.Wood, s.Root.position.y, 3f);
        bool through = _depth >= 1f;
        // Until it sits, the pressure sprays past the thread.
        int drops = through ? 46 : 10 + (int)((1f - power) * 26f);
        VanceJuice.Splash(s.World(BrewModels.TapAt + Vector3.forward * .04f), s.Root.forward * (through ? 1.5f : 1.1f) + Vector3.up * (through ? 2.2f : 1.1f), through ? 1.2f : .8f, drops, .008f, through ? BrewModels.Foam : BrewModels.Black, s.Root.position.y, 2.5f);
        VanceJuice.Sound(at, .5f, "Small_Single_Splash_01");
        Shout(power > .7f ? Text.T("BAM!") : Text.T("THUD"), power > .7f ? new Color(1f, .82f, .30f) : new Color(.9f, .86f, .76f));
        Mod.Log("Brewing: blow " + (blow + 1) + " with " + power.ToString("0.00") + " (" + fell.ToString("0") + " degrees a second), the tap sits at " + _depth.ToString("0.00") + ".");
        if (!through) return;
        if (tap != null) tap.localPosition = BrewModels.TapAt;
        if (handle != null) handle.localPosition = BrewModels.TapAt + new Vector3(0f, .050f, .079f);
        VanceJuice.Sound(at, 1f, "Cork pop");
        VanceJuice.After(.15f, "the tap sits", () => VanceJuice.Sound(null, .5f, "success_elegant_19"));
        Mark(1f - _slow * .15f - Mathf.Max(0, _blows - _slow - 4) * .1f);
        Over(1.1f);
    }

    private static int _blows;
    private static float _force;

    private static Transform? _bottle, _ring;
    private static int _filled, _streak, _missed;
    private static float _beer, _head, _slide;
    private static int Count => _native != null && _native.LiquidSlot != null ? Mathf.Max(1, _native.LiquidSlot.Quantity) : Beer.PerBarrel;

    private const float Neck = .90f;

    private static readonly Vector3 Mouth = new(0f, .215f, 0f);

    private static void Bottle(Station s, float dt)
    {
        var handle = s["taphandle"];
        // The hammer goes back to its place beside the barrel.
        var mallet = s["mallet"];
        if (mallet != null)
        {
            mallet.localPosition = Vector3.Lerp(mallet.localPosition, BrewModels.MalletAt, Mathf.Clamp01(dt * 7f));
            mallet.localRotation = Quaternion.Slerp(mallet.localRotation, BrewModels.MalletRest, Mathf.Clamp01(dt * 7f));
        }
        if (_bottle == null)
        {
            _bottle = Put("beer-open", BrewModels.GrateAt + Vector3.left * .5f, Quaternion.identity);
            Loose.Add(_bottle);
            _ring = BrewModels.Round(_bottle, "Level", Vector3.zero, .0705f, .010f, VanceTripKit.Glow("brew-level", new Color(1f, .56f, .12f), 2.6f));
            _ring.gameObject.SetActive(true);
            _beer = _head = 0f;
            _slide = 0f;
        }
        if (_slide < 1f)
        {
            _slide = Mathf.Min(1f, _slide + dt / .16f);
            _bottle.localPosition = BrewModels.GrateAt + Vector3.left * .5f * (1f - _slide) * (1f - _slide);
            if (_slide >= 1f) VanceJuice.Sound(s.World(BrewModels.GrateAt), .35f, "Glass_Bottle_Impact_Hit_And_Bounce_02", "Glass_Bottle_Impact_Hit_And_Bounce_03");
        }
        bool pour = _held && _slide >= 1f && _beer < 1.04f;
        float quick = 1f + Mathf.Min(_filled, 8) * .06f;
        _speed = Mathf.MoveTowards(_speed, pour ? 1f : 0f, dt * (pour ? 9f : 14f));
        if (handle != null) handle.localRotation = Quaternion.Euler(0f, _speed * 90f, 0f);
        _beer += _speed * dt * .78f * quick;
        if (_ring != null)
        {
            float t = Mathf.Clamp01(_beer / Neck);
            float y = Mathf.Lerp(.012f, .178f, t);
            _ring.localPosition = new Vector3(0f, y, 0f);
            float wide = y < .134f ? .0705f : Mathf.Lerp(.0680f, .0310f, Mathf.InverseLerp(.134f, .180f, y));
            _ring.localScale = new Vector3(wide, .005f + .004f * _speed, wide);
        }
        // It leans while it fills; its mouth stays under the tap.
        _bottle.localRotation = Quaternion.Euler(0f, 0f, -14f * _speed + Mathf.Sin(Time.time * 47f) * .5f * _speed);
        if (_slide >= 1f) _bottle.localPosition = BrewModels.GrateAt + Mouth - _bottle.localRotation * Mouth;
        if (_speed > .05f)
            BrewFlow.Run(s.World(new Vector3(0f, BrewModels.TapAt.y - .062f, BrewModels.GrateAt.z)), Vector3.down, _speed, .20f, BrewFlow.Wort, s.World(new Vector3(0f, BrewModels.GrateAt.y + .200f, 0f)).y);
        // A bottle that fills sounds higher and higher: that tells when to let go.
        BrewModels.Loop(s, _speed > .05f ? "Liquid fill" : null, .30f * _speed, .65f + _beer * 1.15f);
        if (_beer > 1.03f && _head == 0f)
        {
            _head = 1f;
            _missed++;
            _streak = 0;
            var mouth = _bottle.TransformPoint(Mouth);
            VanceJuice.Sound(mouth, .6f, "Small_Single_Splash_01");
            VanceJuice.Splash(mouth, Vector3.up * 2.4f, .8f, 26, .016f, BrewModels.Foam, s.World(BrewModels.GrateAt).y, 2f);
            VanceJuice.Kick(2f, 0f, -1.5f);
            Shout(Text.T("FOAM!"), new Color(1f, .74f, .44f));
        }
        if (_held || _speed > .05f || _beer < Neck - .20f) return;
        // Let go: the top snaps shut and the bottle flies into the crate.
        float miss = Mathf.Abs(_beer - Neck);
        bool great = miss < .075f && _head == 0f;
        if (great) _streak++;
        else if (_head == 0f) _streak = 0;
        int place = _filled++;
        var shut = place < s.Bottles.Count ? s.Bottles[place] : null;
        var from = _bottle.localPosition;
        Loose.Remove(_bottle);
        Object.Destroy(_bottle.gameObject);
        _bottle = null;
        var here = s.World(from + Vector3.up * .2f);
        VanceJuice.Hit(here, .9f, 1f + Mathf.Min(_streak, 10) * .07f, VanceTripKit.Clip("Pop_Off_Plastic_Lid_02"));
        VanceJuice.Kick(-1.1f, 0f, UnityEngine.Random.Range(-1f, 1f));
        VanceJuice.Burst(VanceJuice.Dirt.Steam, here, .18f, 1f);
        if (great)
        {
            Note(Mathf.Min(_streak, 12), .32f);
            Flash(Color.Lerp(Gold, new Color(1f, .40f, .9f), Mathf.Min(1f, _streak / 8f)), .25f + .05f * Mathf.Min(_streak, 8), .35f);
            VanceJuice.Punch(-1.5f - .25f * Mathf.Min(_streak, 8));
            Stop(.045f);
        }
        if (great) Shout(_streak > 1 ? Text.T("PERFECT x{0}", _streak) : Text.T("PERFECT"), Color.Lerp(new Color(1f, .82f, .30f), new Color(1f, .40f, .9f), Mathf.Min(1f, _streak / 8f)));
        _great += great ? 1f : miss < .16f && _beer <= 1.03f ? .6f : 0f;
        if (shut != null)
        {
            shut.gameObject.SetActive(true);
            shut.localPosition = from;
            Flying.Add((shut, from, BrewModels.BottlePlace(place), Time.unscaledTime));
        }
        Tell(Text.T("Hold to pour, let go at the neck ({0}/{1})", _filled, Count));
        if (_filled < Count) return;
        BrewModels.Loop(s, null, 0f);
        if (handle != null) handle.localRotation = Quaternion.identity;
        Marks.Add(Mathf.Clamp01(_great / Mathf.Max(1, _filled)));
        Over(.45f);
    }

    private static float _great;
    private static readonly List<(Transform T, Vector3 From, Vector3 To, float At)> Flying = new();

    private static void Fly()
    {
        for (int i = Flying.Count - 1; i >= 0; i--)
        {
            var (t, from, to, at) = Flying[i];
            float share = (Time.unscaledTime - at) / .34f;
            if (t == null) { Flying.RemoveAt(i); continue; }
            if (share < 1f)
            {
                t.localPosition = Vector3.Lerp(from, to, share) + Vector3.up * Mathf.Sin(share * Mathf.PI) * .42f;
                t.localRotation = Quaternion.Euler(0f, 0f, share * -360f);
                continue;
            }
            t.localPosition = to;
            t.localRotation = Quaternion.identity;
            Flying.RemoveAt(i);
            VanceJuice.Sound(t.position, .45f, "Glass_Bottle_Impact_Hit_And_Bounce_03", "Glass_Bottle_Impact_Hit_And_Bounce_04");
            VanceJuice.Kick(.5f);
        }
    }

    private static void Done(Station s, float dt)
    {
        if (_progress == 0f)
        {
            float mean = Marks.Average();
            Shout(mean >= .8f ? Text.T("HEAVENLY BREW") : Text.T("{0} BOTTLES", _filled), new Color(1f, .82f, .30f));
            VanceJuice.Sound(null, .7f, mean >= .8f ? "glossy_success_13" : "success_elegant_19");
            VanceJuice.Punch(-7f);
            Flash(Gold, .7f, 1.2f);
            TripSounds.Play("bell", null, null, .35f, false);
            Party(s.World(BrewModels.CrateAt + Vector3.up * .2f), 90, 3.0f, 1.5f);
            for (int i = 0; i < 8; i++)
            {
                int n = 3 + i;
                VanceJuice.After(.10f + i * .075f, "the batch is done", () => Note(n, .24f));
            }
        }
        _progress += dt;
        for (int i = 0; i < Mathf.Min(_filled, s.Bottles.Count); i++)
            if (!Flying.Any(f => f.T == s.Bottles[i]))
                s.Bottles[i].localPosition = BrewModels.BottlePlace(i) + Vector3.up * Mathf.Max(0f, Mathf.Sin(_progress * 11f - i * .5f)) * .03f * Mathf.Clamp01(1.4f - _progress);
        if (_progress >= 1.5f) Over(.01f);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The hand
    // -------------------------------------------------------------------------------------------------------------------

    private static void Read()
    {
        _lastPointer = _pointer;
        bool before = _held;
        Fly();
        if (_auto) { Bot(); }
        else
        {
            Vector3 mouse = GameInput.GetPointerPosition();
            _pointer = new Vector2(mouse.x, mouse.y);
            _held = GameInput.GetButton(GameInput.ButtonCode.PrimaryClick);
            _axis = GameInput.MotionAxis.x;
        }
        _down = _held && !before;
        _up = !_held && before;
        if (Singleton<CursorManager>.InstanceExists) Singleton<CursorManager>.Instance.SetCursorAppearance(_held ? CursorManager.ECursorType.Grab : CursorManager.ECursorType.OpenHand);
    }

    // How far the held pointer went round a place on the screen, in the direction the part turns, limited to a pace.
    private static float Circle(Vector3 local, float dt, float most)
    {
        var camera = PlayerSingleton<PlayerCamera>.Instance.Camera;
        var middle = camera.WorldToScreenPoint(_s!.World(local));
        var arm = _pointer - new Vector2(middle.x, middle.y);
        if (!_held || arm.magnitude < Screen.height * .02f)
        {
            _lastAngle = null;
            return 0f;
        }
        float angle = Mathf.Atan2(arm.y, arm.x) * Mathf.Rad2Deg;
        // Seen by the player the station's x runs to the left.
        _paddleAngle = Mathf.Atan2(-arm.y, -arm.x);
        float turned = _lastAngle.HasValue ? Mathf.DeltaAngle(_lastAngle.Value, angle) : 0f;
        _lastAngle = angle;
        return -Mathf.Clamp(turned, -most * 4f * dt, most * 4f * dt);
    }

    // Puts the script's pointer on a place in the world.
    private static void Show(Vector3 world)
    {
        var at = PlayerSingleton<PlayerCamera>.Instance.Camera.WorldToScreenPoint(world);
        _pointer = new Vector2(at.x, at.y);
    }

    // Works the step like a careful hand, or like a clumsy one.
    private static void Bot()
    {
        float now = Time.unscaledTime;
        switch (Now)
        {
            case Step.Grind or Step.Stir:
                var camera = PlayerSingleton<PlayerCamera>.Instance.Camera;
                var middle = camera.WorldToScreenPoint(_s!.World(Now == Step.Grind ? BrewModels.CrankAt : new Vector3(0f, _level, BrewModels.KettleZ)));
                float a = now * (Now == Step.Grind ? 9f : _autoGood ? 7.5f : 16f);
                _pointer = new Vector2(middle.x, middle.y) + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Screen.height * .14f;
                _held = true;
                break;
            case Step.Water:
                float y = Mathf.Lerp(BrewModels.Bottom, Brim + .012f, Mathf.Pow(_progress, .92f));
                _held = _autoGood ? y < WaterLow + .012f : y < Brim + .01f;
                break;
            case Step.Boil:
                _held = _autoGood ? _value + _speed * .10f < .71f : _boiledOver < 1 || _value + _speed * .10f < .71f;
                break;
            case Step.Pour:
                Show(_grabbed ? _s!.World(new Vector3(_autoGood ? -.165f : -.02f, 1.50f, BrewModels.BungAt.z)) - _grip : _s!.World(_hand));
                _held = Age > .6f;
                float runs = Mathf.Abs(_tilt) - Mathf.Lerp(88f, 27f, Mathf.Pow(1f - _progress, .7f));
                bool there = _grabbed && Mathf.Abs(_hand.y - 1.50f) < .03f;
                _axis = !there ? 0f : !_autoGood || runs < 10f ? -1f : runs > 17f ? 1f : 0f;
                break;
            case Step.Draw:
                _held = _autoGood ? _progress < .97f : _progress < 1.2f;
                break;
            case Step.Lock when _stage == 0:
                Show(_grabbed ? _s!.World(BrewModels.BungAt) - _grip : _s!.World(_hand));
                _held = Age > .8f;
                break;
            case Step.Lock or Step.Hammer:
                // Up, then down: quickly, or too slowly for the first two blows of the clumsy hand.
                float fall = _autoGood || _slow > 1 ? .10f : .95f, beat = .45f + fall, t = (now - _from) % beat;
                _held = Now == Step.Hammer ? Age > .7f : _stage == 1;
                _pointer = new Vector2(Screen.width * .5f, Screen.height * .5f) + _along * Screen.height * (t < .45f ? Mathf.Lerp(-.2f, .2f, t / .45f) : Mathf.Lerp(.2f, -.2f, (t - .45f) / fall));
                break;
            case Step.Bottle:
                _held = _slide >= 1f && (_autoGood ? _beer < Neck - .035f : _beer < 1.05f);
                break;
            default:
                _held = false;
                break;
        }
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Words
    // -------------------------------------------------------------------------------------------------------------------

    private static void Tell(string text)
    {
        if (!Singleton<HUD>.InstanceExists) return;
        if (text.Length == 0) Singleton<HUD>.Instance.HideTopScreenText();
        else Singleton<HUD>.Instance.ShowTopScreenText(text);
    }

    private sealed class Cry
    {
        internal Transform T = null!;
        internal Il2CppTMPro.TextMeshPro Words = null!;
        internal float At, Lean;
    }

    private static readonly List<Cry> Cries = new();

    // A word that jumps at the player and flies off.
    internal static void Shout(string text, Color colour)
    {
        if (!PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var eye = PlayerSingleton<PlayerCamera>.Instance.Camera.transform;
        var words = VanceTripKit.Words(eye, "Based_Shout", new Vector3(UnityEngine.Random.Range(-.02f, .02f), .058f, .35f), Vector3.back, text, .9f, colour, 3f);
        words.fontStyle = Il2CppTMPro.FontStyles.Bold | Il2CppTMPro.FontStyles.Italic;
        words.transform.localRotation = Quaternion.identity;
        // An older word makes room above the new one.
        foreach (var older in Cries) if (older.T != null) older.T.localPosition += Vector3.up * .030f;
        Cries.Add(new Cry { T = words.transform, Words = words, At = Time.unscaledTime, Lean = UnityEngine.Random.Range(-9f, 9f) });
    }

    internal static void TickWords()
    {
        for (int i = Cries.Count - 1; i >= 0; i--)
        {
            var cry = Cries[i];
            float age = Time.unscaledTime - cry.At;
            if (cry.T == null || age > .95f)
            {
                if (cry.T != null) Object.Destroy(cry.T.gameObject);
                Cries.RemoveAt(i);
                continue;
            }
            float pop = age < .12f ? Mathf.Lerp(.2f, 1.35f, age / .12f) : Mathf.Lerp(1.35f, 1f, Mathf.Clamp01((age - .12f) / .12f));
            cry.T.localScale = Vector3.one * pop * .24f;
            cry.T.localRotation = Quaternion.Euler(0f, 0f, cry.Lean * (1f + age));
            cry.T.localPosition += Vector3.up * Time.unscaledDeltaTime * .022f;
            cry.Words.alpha = Mathf.Clamp01((.95f - age) / .3f);
        }
    }

    internal static void Reset()
    {
        if (Active)
        {
            Mod.Warn("Brewing: the scene changed during the work; it is dropped.");
            Clean();
        }
        Cries.Clear();
        Flying.Clear();
        Quiet();
    }

    /// <summary>Clears what one batch leaves in the counters; called when a round of work begins.</summary>
    internal static void Fresh()
    {
        _boiledOver = _blows = _filled = _streak = _missed = 0;
        _great = _force = _funnel = _spilt = _aside = _depth = _foam = _turned = _holding = 0f;
        _lit = _state2 = 0;
        _stop = 0f;
        _level = BrewModels.Full;
        _bottle = null;
        Flying.Clear();
        Quiet();
    }

    internal static string Describe() => "work: " + (Active ? Now + " " + _progress.ToString("0.00") + (_over.HasValue ? " over" : "") : "none") + ", marks " + string.Join("/", Marks.Select(m => m.ToString("0.00")));
}

// Escape at the station itself, or the station's use ends for another reason: the hand work ends with it.
[HarmonyPatch(typeof(Cauldron), nameof(Cauldron.OnEndUse))]
internal static class BrewEndUsePatch
{
    private static void Prefix(Cauldron __instance)
    {
        if (BrewStations.IdOf(__instance) != null) BrewWork.Leave("the player leaves the station");
    }
}
