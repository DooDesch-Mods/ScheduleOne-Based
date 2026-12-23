using Based.Content.MotelRoom;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Map.Infrastructure;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// St. Anthony's Fire, the trip of Last Rites: four minutes for the body. The horizon sways on a heartbeat; houses, cars and
// lamps pump to a drinking song and the lamps bow; heads swell like foam and the player jumps twice as high; black beer
// rises to the knees with barrels on it; a line of hoods dances behind the player; hiccups make the whole town hop, and the
// last one lets everything run out as out of a bath.
//
// The song sets the beat: everything that pumps reads the song's own place, so it never runs apart from what is heard.
internal static class BeerTrip
{
    internal const float SongAt = 30f, HeadsAt = 80f, FloodAt = 120f, LineAt = 170f, HiccupAt = 210f, DrainAt = 234f, Length = 240f;
    private static readonly float[] Hiccups = { 210f, 216f, 221f, 225f, 228f, 230.5f, 232.5f, DrainAt };
    internal static readonly string[] Sung = { "Black is the bread, black is the beer!", "One for the landlord!", "Nobody sleeps!", "Another round!", "Nineteen seventy-one!" };

    private static bool _on;
    private static float _began, _fade;
    private static readonly HashSet<string> Fired = new();
    private static GameObject? _root;
    private static AudioSource? _song, _heart, _slosh;
    private static AudioLowPassFilter? _wall;

    internal static bool Active => _on;
    internal static float Age => _on ? Time.time - _began : -1f;

    // The beat now: how hard it hits (1 on the one of a bar), which beat of the bar, and which bar.
    private static float _hit, _swing;
    private static int _beat;

    // -------------------------------------------------------------------------------------------------------------------
    // Begin and end
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Begin()
    {
        if (_on) return;
        Clear();
        _on = true;
        _began = Time.time;
        _fade = 0f;
        _root = new GameObject("Based_BeerTrip");
        TripSounds.Warm("heart", "song", "hiccup", "drain", "ringing");
        _foam ??= System.Threading.Tasks.Task.Run(PaintFoam);
        Mod.Log("Beer trip: it begins.");
    }

    internal static void End(string why)
    {
        if (!_on) return;
        _on = false;
        Mod.Log("Beer trip: over (" + why + ") after " + (Time.time - _began).ToString("0") + " s.");
        Clear();
    }

    /// <summary>Debug: puts the trip at a second; what comes before it counts as seen.</summary>
    internal static void Jump(float second)
    {
        if (!_on) Begin();
        _began = Time.time - second;
        Fired.Clear();
        foreach (float at in Hiccups) if (second > at + 1f) Fired.Add("hic " + at);
        if (second < FloodAt) _level = 0f;
        else _level = 1f;
        Mod.Log("Beer trip: at second " + second.ToString("0") + ".");
    }

    private static void Clear()
    {
        Light();
        LampsBack();
        Barrels.Clear();
        Line.Clear();
        Trail.Clear();
        Fired.Clear();
        if (_root != null) Object.Destroy(_root);
        _root = null;
        _song = _heart = _slosh = null;
        _wall = null;
        _flood = _foamTop = _whirl = null;
        _level = _hop = _hopSpeed = 0f;
        TripStage.LetPeopleGo();
    }

    internal static void Reset()
    {
        _on = false;
        Clear();
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Every frame
    // -------------------------------------------------------------------------------------------------------------------

    private static bool At(float second, string key) => Age >= second && Fired.Add(key);

    internal static void Tick()
    {
        if (!_on || _root == null || !PlayerSingleton<PlayerCamera>.InstanceExists || Player.Local == null) return;
        float t = Age, dt = Time.deltaTime;
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform;
        _fade = Mathf.MoveTowards(_fade, 1f, dt / 5f);
        Sound(t);
        Beat(t);
        Walk(t, dt);
        if (t > SongAt) Lamps(eye, t, dt);
        if (t > HeadsAt) Heads(t, dt);
        Lighten(t);
        if (t > FloodAt) Flood(eye, t, dt);
        if (t > LineAt) Conga(t, dt);
        foreach (float at in Hiccups)
            if (At(at, "hic " + at)) Hic(at >= DrainAt);
        // The hop is a spring.
        _hopSpeed += (-_hop * 120f - _hopSpeed * 9f) * Mathf.Min(dt, .03f);
        _hop += _hopSpeed * Mathf.Min(dt, .03f);
        Look(t);
    }

    private static float Out(float t) => Mathf.Clamp01((Length - t) / (Length - DrainAt));

    private static void Look(float t)
    {
        float sway = _fade * Out(t), pump = Mathf.Clamp01((t - SongAt) / 40f) * Out(t), wild = Mathf.Clamp01((t - LineAt) / 15f) * Out(t);
        var warm = Color.Lerp(Color.white, new Color(1.12f, .92f, .62f), sway);
        // The colours turn with each bar once everybody sings.
        var party = Color.HSVToRGB(Mathf.Repeat(_bar * .19f + .05f, 1f), .30f, 1f) * 1.15f;
        warm = Color.Lerp(warm, party, .75f * Mathf.Clamp01((t - HeadsAt) / 10f) * Out(t));
        float swirl = t > DrainAt ? (t - DrainAt) / (Length - DrainAt) : 0f;
        TripStage.Show(new TripStage.Picture
        {
            Tint = warm,
            Saturation = (30f + 25f * wild) * sway,
            Split = (.30f + .35f * _hit * pump) * sway,
            Swim = (.55f + .8f * pump) * sway,
            Ripple = 1f + .3f * wild,
            Stretch = 1f + (.17f * _hit - .045f) * pump,
            LeanX = (.055f * Mathf.Sin(t * .83f) + .10f * _swing * pump) * sway,
            LeanZ = .05f * Mathf.Cos(t * .61f) * sway,
            Roll = (2.6f * Mathf.Sin(t * .72f) + 2.2f * _swing * pump) * sway + (swirl > 0f ? 26f * Mathf.Sin(swirl * Mathf.PI) * Mathf.Sin(t * 3f) : 0f),
            Fov = (4f * Mathf.Sin(t * .9f) - 7f * _hit * pump) * sway,
            Hop = _hop
        });
    }

    private static int _bar;

    private static void Beat(float t)
    {
        float at = _song != null && _song.isPlaying ? _song.time : _heart != null ? _heart.time : t;
        float beats = at / TripSounds.Beat;
        int whole = Mathf.FloorToInt(beats);
        float part = beats - whole;
        if (whole % 3 == 0 && _beat % 3 != 0) _bar++;
        _beat = whole;
        _hit = Mathf.Exp(-part * 4.2f) * (whole % 3 == 0 ? 1f : .38f);
        // One bar to the left, one to the right, as people in a beer tent do.
        _swing = Mathf.Sin(beats / 6f * Mathf.PI * 2f);
    }

    private static void Sound(float t)
    {
        if (_heart == null) _heart = TripSounds.Play("heart", _root!.transform, null, .8f, true);
        if (_heart != null) Runtime.GameSound.Drive(_heart, .85f * Mathf.Clamp01(t / 8f) * (t > SongAt + 10f ? .45f : 1f) * (t > DrainAt ? 0f : 1f));
        if (t < SongAt) return;
        if (_song == null)
        {
            _song = TripSounds.Play("song", _root!.transform, null, .6f, true);
            if (_song == null) return;
            // In step with the heart.
            if (_heart != null) _song.time = _heart.time % _song.clip.length;
            _wall = _song.gameObject.AddComponent<AudioLowPassFilter>();
            if (_wall == null) VanceTripKit.WarnOnce("beer-wall", "Beer trip: no low-pass filter; the song does not sound as behind walls.");
        }
        // First behind walls, then out of every throat.
        float open = Mathf.Clamp01((t - HeadsAt + 4f) / 8f);
        if (_wall != null) _wall.cutoffFrequency = Mathf.Exp(Mathf.Lerp(Mathf.Log(380f), Mathf.Log(22000f), open));
        float full = Mathf.Lerp(.30f, .62f, open) * Mathf.Lerp(1f, 1.35f, Mathf.Clamp01((t - LineAt) / 8f)) * Mathf.Clamp01((t - SongAt) / 6f);
        if (t > DrainAt)
        {
            // It runs out with the beer, like a record that is stopped by hand.
            _song.pitch = Mathf.Max(.05f, 1f - (t - DrainAt) / 3.2f);
            full *= Mathf.Clamp01(1f - (t - DrainAt) / 3.2f);
        }
        Runtime.GameSound.Drive(_song, full);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The body
    // -------------------------------------------------------------------------------------------------------------------

    private static Vector3 _stood;
    private static float _side = 1f;

    // The view springs after every step.
    private static void Walk(float t, float dt)
    {
        var at = Player.Local!.transform.position;
        if (Trail.Count == 0 || (Trail[^1] - at).sqrMagnitude > .25f * .25f)
        {
            if (Trail.Count > 0 && (Trail[^1] - at).sqrMagnitude > 25f) Trail.Clear();
            Trail.Add(at);
            if (Trail.Count > 90) Trail.RemoveAt(0);
        }
        if ((at - _stood).sqrMagnitude < 1.5f * 1.5f) return;
        _stood = at;
        _side = -_side;
        float much = _fade * Out(t) * TripStage.Motion;
        if (TripStage.Occupied) return;
        VanceJuice.Kick(1.5f * much, 0f, 2.6f * _side * much);
        if (_level > .5f)
        {
            VanceJuice.Sound(null, .35f, "footstep_single_water_walk_01", "footstep_single_water_walk_02", "footstep_single_water_walk_03");
            VanceJuice.Splash(new Vector3(at.x, _surface, at.z), Vector3.up * 1.6f, 1.2f, 4, .035f, BrewModels.Foam, _surface - .1f, .8f);
        }
    }

    private static bool _light;
    private static float _gravity;

    // Half the weight is twice the height, and a soft landing.
    private static void Lighten(float t)
    {
        bool wanted = t > HeadsAt && t < DrainAt;
        if (wanted == _light) return;
        if (!wanted) { Light(); return; }
        _light = true;
        _gravity = PlayerMovement.GravityMultiplier;
        PlayerMovement.GravityMultiplier = _gravity * .48f;
    }

    private static void Light()
    {
        if (!_light) return;
        _light = false;
        // Another effect may have set its own weight in the meantime; that one stays.
        if (Mathf.Abs(PlayerMovement.GravityMultiplier - _gravity * .48f) < .01f) PlayerMovement.GravityMultiplier = _gravity;
        else Mod.Log("Beer trip: something else changed the player's weight; it is left as it is.");
    }

    private static float _hop, _hopSpeed;

    private static void Hic(bool last)
    {
        TripSounds.Play("hiccup", _root!.transform, null, last ? 1f : .75f, false, last ? .72f : UnityEngine.Random.Range(.9f, 1.15f));
        _hopSpeed = last ? -6.5f : -3.6f;
        VanceJuice.Kick((last ? -11f : -6f) * TripStage.Motion);
        VanceJuice.Punch((last ? 12f : 6f) * TripStage.Motion);
        BrewWork.Shout(last ? Text.T("HIC!!!") : Text.T("HIC!"), new Color(1f, .80f, .34f));
        if (_level > .5f)
            for (int i = 0; i < (last ? 9 : 5); i++)
            {
                var way = Quaternion.Euler(0f, i * 40f, 0f) * Vector3.forward;
                VanceJuice.Splash(new Vector3(VanceJuice.Eye.x, _surface, VanceJuice.Eye.z) + way * 1.6f, Vector3.up * 3.2f, 1.4f, 5, .05f, BrewModels.Foam, _surface - .1f, 1.2f);
            }
        Mod.Log("Beer trip: " + (last ? "the last hiccup, everything runs out." : "a hiccup."));
        if (!last) return;
        TripSounds.Play("drain", _root.transform, null, .9f, false);
        TripSounds.Play("ringing", null, null, .16f, false);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The lamps
    // -------------------------------------------------------------------------------------------------------------------

    private sealed class Bowing
    {
        internal Transform T = null!;
        internal Quaternion Was;
        internal float Bow;
        internal Vector3 Axis;
    }

    private static readonly Dictionary<IntPtr, Bowing> Bows = new();
    private static StreetLight[]? _lights;
    private static float _nextLamps;

    private static void Lamps(Transform eye, float t, float dt)
    {
        if (_lights == null || Time.time >= _nextLamps)
        {
            _nextLamps = Time.time + .5f;
            _lights ??= Object.FindObjectsOfType<StreetLight>();
            foreach (var lamp in _lights)
                if (lamp != null && !Bows.ContainsKey(lamp.Pointer) && (lamp.transform.position - eye.position).sqrMagnitude < 22f * 22f)
                    Bows[lamp.Pointer] = new Bowing { T = lamp.transform, Was = lamp.transform.rotation };
        }
        foreach (var lamp in Bows.Values)
        {
            if (lamp.T == null) continue;
            var to = Vector3.ProjectOnPlane(eye.position - lamp.T.position, Vector3.up);
            float near = Mathf.Clamp01(1.25f - to.magnitude / 14f) * Out(t);
            lamp.Bow = Mathf.Lerp(lamp.Bow, near, dt * 3.5f);
            if (to.sqrMagnitude > 1f) lamp.Axis = Vector3.Cross(Vector3.up, to.normalized);
            lamp.T.rotation = Quaternion.AngleAxis(24f * lamp.Bow + 6f * _hit * lamp.Bow, lamp.Axis) * lamp.Was;
        }
    }

    private static void LampsBack()
    {
        foreach (var lamp in Bows.Values) if (lamp.T != null) lamp.T.rotation = lamp.Was;
        Bows.Clear();
        _lights = null;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The heads
    // -------------------------------------------------------------------------------------------------------------------

    private static float _nextLine;

    private static void Heads(float t, float dt)
    {
        foreach (var being in TripStage.People(34f))
        {
            being.Weight = Mathf.MoveTowards(being.Weight, being.Near ? Out(t) : 0f, dt / 2.5f);
            if (being.Worn != null || !being.Near) continue;
            being.Worn = Froth(_root!.transform, "Foam", 9, .085f);
        }
        if (Time.time < _nextLine || t > DrainAt) return;
        _nextLine = Time.time + UnityEngine.Random.Range(2.5f, 5f);
        var near = TripStage.People(34f).Where(b => b.Near && (b.Npc.transform.position - VanceJuice.Eye).sqrMagnitude < 18f * 18f).ToArray();
        if (near.Length > 0) near[UnityEngine.Random.Range(0, near.Length)].Npc.DialogueHandler.ShowWorldspaceDialogue(Text.T(Sung[UnityEngine.Random.Range(0, Sung.Length)]), 2.8f);
    }

    /// <summary>A handful of foam: balls that grow into each other.</summary>
    internal static Transform Froth(Transform parent, string name, int balls, float reach, Material? foam = null)
    {
        var root = new GameObject(name).transform;
        root.SetParent(parent, false);
        for (int i = 0; i < balls; i++)
        {
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(ball.GetComponent<Collider>());
            ball.transform.SetParent(root, false);
            float a = i * 2.4f, d = reach * Mathf.Sqrt(i / (float)balls);
            ball.transform.localPosition = new Vector3(Mathf.Cos(a) * d, reach * .45f * (1f - i / (float)balls), Mathf.Sin(a) * d);
            ball.transform.localScale = Vector3.one * reach * (1.15f - .45f * i / balls);
            var renderer = ball.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = foam ?? VanceTripKit.Mat("beer-head", new Color(.93f, .84f, .66f), .3f);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        return root;
    }

    /// <summary>After the animator: the heads swell on the beat and nod from side to side.</summary>
    internal static void LateTick()
    {
        if (!_on || Age < HeadsAt) return;
        foreach (var being in TripStage.People(34f))
        {
            float w = Mathf.SmoothStep(0f, 1f, being.Weight);
            being.Head!.localScale = being.HeadSize * (1f + w * (.95f + .30f * _hit));
            if (being.Weight > 0f && !being.Npc.Avatar.Ragdolled) being.Head.rotation = Quaternion.AngleAxis(17f * _swing * w, being.Npc.Avatar.transform.forward) * being.Head.rotation;
            if (being.Worn == null) continue;
            float size = being.Head.lossyScale.x / Mathf.Max(.001f, being.HeadSize.x);
            being.Worn.SetPositionAndRotation(being.Head.position + (being.Head.position - (being.Neck != null ? being.Neck.position : being.Head.position - Vector3.up * .1f)).normalized * .235f * size, being.Npc.Avatar.transform.rotation);
            being.Worn.localScale = Vector3.one * w * size * (1f + .15f * _hit);
        }
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The flood
    // -------------------------------------------------------------------------------------------------------------------

    private sealed class Keg
    {
        internal Transform T = null!;
        internal Vector3 At, Way;
        internal float Seed, Turn;
        internal bool Ridden;
    }

    private const float Knee = .44f, Wide = 170f;
    private static readonly List<Keg> Barrels = new();
    private static System.Threading.Tasks.Task<Color32[]>? _foam;
    private static Transform? _flood, _foamTop, _whirl;
    private static Material? _foamMat;
    private static float _level, _floor, _surface, _nextGlug;

    // Arms of foam that wind into a black hole.
    private static Texture2D WhirlPicture()
    {
        const int size = 256;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + .5f) / size * 2f - 1f, v = (y + .5f) / size * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
            float arm = .5f + .5f * Mathf.Sin(Mathf.Atan2(v, u) * 5f + 9f * Mathf.Log(r + .06f));
            float hole = Mathf.Clamp01((r - .10f) / .10f), rim = Mathf.Clamp01((1f - r) / .35f);
            float foam = Mathf.Clamp01((arm - .45f) * 5f) * hole, dark = 1f - hole;
            byte light = (byte)(255 * foam);
            px[y * size + x] = new Color32(light, light, light, (byte)(255 * Mathf.Clamp01(rim * Mathf.Max(foam, Mathf.Max(dark, .35f)))));
        }
        return VanceTripKit.Tex("trip-whirl", size, size, px);
    }

    private static void Flood(Transform eye, float t, float dt)
    {
        var body = Player.Local!.transform.position;
        if (_flood == null)
        {
            _flood = TripStage.Quad(_root!.transform, "Beer", VanceTripKit.Mat("trip-flood", new Color(.050f, .024f, .013f), .93f));
            _foamMat = FoamMaterial();
            _foamTop = TripStage.Quad(_root.transform, "Foam", _foamMat);
            _whirl = TripStage.Quad(_root.transform, "Whirl", TripStage.Air("whirl", VanceTripKit.Cached("trip-whirl", WhirlPicture), BrewModels.Foam.GetColor("_BaseColor")));
            _floor = TripStage.Ground(body, .2f, 5f, out var first) ? first.y : body.y - 1f;
            for (int i = 0; i < 7; i++) Launch(eye, i);
            VanceJuice.Sound(null, .7f, "Water splash");
            _slosh = VanceTripKit.Play("Gentle running water LOOPED", _root.transform, null, .35f, true);
        }
        if (TripStage.Ground(body, .2f, 5f, out var ground)) _floor = Mathf.MoveTowards(_floor, ground.y, dt * 2.2f);
        bool drains = t > DrainAt;
        _level = Mathf.MoveTowards(_level, drains ? 0f : 1f, dt / (drains ? 3.6f : 8f));
        float rise = drains ? _level * _level : Mathf.SmoothStep(0f, 1f, _level);
        float slosh = (.028f * Mathf.Sin(t * 1.9f) + .035f * _hit) * rise;
        _surface = _floor - .10f + (Knee + .10f) * rise + slosh;
        var flat = Quaternion.Euler(90f, 0f, 0f);
        _flood.SetPositionAndRotation(new Vector3(eye.position.x, _surface, eye.position.z), flat);
        _flood.localScale = new Vector3(Wide, Wide, 1f);
        _foamTop!.SetPositionAndRotation(new Vector3(eye.position.x, _surface + .012f, eye.position.z), flat);
        _foamTop.localScale = new Vector3(Wide, Wide, 1f);
        // The foam lies still in the world while the sheet moves with the player, and drifts a little.
        const float tile = 7f;
        _foamMat!.mainTextureScale = Vector2.one * (Wide / tile);
        _foamMat.mainTextureOffset = new Vector2((eye.position.x - Wide * .5f) / tile + t * .02f, (eye.position.z - Wide * .5f) / tile + .05f * Mathf.Sin(t * .7f));
        TripStageOn(_whirl!, drains);
        if (drains)
        {
            _whirl!.SetPositionAndRotation(new Vector3(body.x, _surface + .02f, body.z), Quaternion.Euler(90f, (t - DrainAt) * 540f, 0f));
            _whirl.localScale = Vector3.one * Mathf.Lerp(1.5f, 6f, (t - DrainAt) / 3f);
        }
        if (_slosh != null) Runtime.GameSound.Drive(_slosh, .40f * rise);
        if (!drains && Time.time >= _nextGlug)
        {
            _nextGlug = Time.time + UnityEngine.Random.Range(.5f, 1.6f);
            var from = new Vector3(eye.position.x, _surface, eye.position.z) + Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward * UnityEngine.Random.Range(1.5f, 6f);
            VanceJuice.Sound(from, .5f, VanceSounds.Kind.Gulp, UnityEngine.Random.Range(.5f, .9f));
            VanceJuice.Splash(from, Vector3.up * 1.5f, .6f, 5, .05f, BrewModels.Foam, _surface - .1f, .9f);
        }
        foreach (var keg in Barrels)
        {
            if (keg.T == null) continue;
            keg.At += keg.Way * dt * (drains ? 0f : 1f);
            if (drains) keg.At = Vector3.MoveTowards(keg.At, new Vector3(body.x, 0f, body.z), dt * 6f) + Vector3.Cross(Vector3.up, keg.At - body).normalized * dt * 3f;
            else if (new Vector2(keg.At.x - body.x, keg.At.z - body.z).magnitude > 30f) Place(keg, eye);
            float bob = .06f * Mathf.Sin(t * 1.7f + keg.Seed) + .07f * _hit;
            // The stand it lies on in the cellar hangs in the beer, out of sight.
            keg.T.position = new Vector3(keg.At.x, _surface - .60f + bob - (1f - rise) * .9f, keg.At.z);
            keg.Turn += dt * 14f * Mathf.Sin(keg.Seed);
            keg.T.rotation = Quaternion.Euler(7f * Mathf.Sin(t * 1.3f + keg.Seed), keg.Turn, 9f * Mathf.Sin(t * 1.1f + keg.Seed * 2f) + 8f * _swing);
        }
    }

    private static void TripStageOn(Transform part, bool on)
    {
        if (part.gameObject.activeSelf != on) part.gameObject.SetActive(on);
    }

    private static void Launch(Transform eye, int n)
    {
        var drawn = BreadModels.Put("barrel", _root!.transform, Vector3.zero, Quaternion.identity, 1f);
        if (drawn == null) return;
        var keg = new Keg { T = drawn.transform, Seed = n * 2.1f, Turn = n * 77f, Ridden = n == 0 };
        Place(keg, eye);
        if (n == 0)
        {
            // The goblin of the sewer has found itself a horse.
            var goblin = VanceTripFigures.Find<Il2CppScheduleOne.NPCs.CharacterClasses.SewerGoblin>();
            var rider = goblin?.Avatar != null ? new GameObject("Goblin").transform : null;
            if (rider == null) VanceTripKit.WarnOnce("beer-goblin", "Beer trip: the sewer goblin is not in this save; no barrel is ridden.");
            else
            {
                rider.SetParent(drawn.transform, false);
                rider.localPosition = new Vector3(0f, 1.08f - .80f, -.08f);
                if (VanceTripKit.Statue(goblin!.Avatar, rider, "Body", VanceTripKit.Pose.Seated) == null) Mod.Warn("Beer trip: the goblin could not be copied.");
            }
        }
        Barrels.Add(keg);
    }

    private static void Place(Keg keg, Transform eye)
    {
        // It comes into view from the side the player looks at.
        var way = Quaternion.Euler(0f, UnityEngine.Random.Range(-40f, 40f), 0f) * Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized;
        keg.At = eye.position + way * (keg.Ridden ? 9f : UnityEngine.Random.Range(9f, 24f));
        keg.At.y = 0f;
        keg.Way = Quaternion.Euler(0f, UnityEngine.Random.Range(60f, 120f) * (UnityEngine.Random.value < .5f ? -1f : 1f), 0f) * way * UnityEngine.Random.Range(.5f, 1.3f);
    }

    private const int FoamSize = 512;

    private static Material FoamMaterial()
    {
        var picture = VanceTripKit.Tex("trip-foam", FoamSize, FoamSize, _foam!.GetAwaiter().GetResult(), true, TextureWrapMode.Repeat);
        var material = new Material(VanceTripKit.Mat("trip-foam-base", new Color(.86f, .70f, .48f), .15f, picture)) { name = "Based_TripFoam" };
        material.SetFloat("_AlphaClip", 1f);
        material.SetFloat("_Cutoff", .5f);
        material.EnableKeyword("_ALPHATEST_ON");
        material.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return material;
    }

    // Foam as it lies on beer: strings and islands of bubbles with holes in them; it repeats without a seam.
    private static Color32[] PaintFoam()
    {
        const int cells = 26;
        var px = new Color32[FoamSize * FoamSize];
        var rng = new System.Random(8);
        var at = new (float X, float Y, float R)[cells * cells];
        for (int i = 0; i < at.Length; i++) at[i] = ((float)rng.NextDouble(), (float)rng.NextDouble(), .30f + .45f * (float)rng.NextDouble());
        const float round = MathF.PI * 2f;
        for (int y = 0; y < FoamSize; y++)
        for (int x = 0; x < FoamSize; x++)
        {
            float u = x / (float)FoamSize, v = y / (float)FoamSize;
            float drift = MathF.Sin(round * (u + .35f * MathF.Sin(round * v))) + MathF.Sin(round * (2f * v + .3f * MathF.Sin(round * 2f * u))) + .7f * MathF.Sin(round * (3f * u - 2f * v)) + .5f * MathF.Sin(round * (5f * v + 3f * u));
            float cx = u * cells, cy = v * cells;
            int ix = (int)cx, iy = (int)cy;
            float best = -9f, shade = 0f;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                var b = at[(iy + dy + cells) % cells * cells + (ix + dx + cells) % cells];
                float ex = ix + dx + b.X - cx, ey = iy + dy + b.Y - cy, inside = b.R - MathF.Sqrt(ex * ex + ey * ey);
                if (inside > best) (best, shade) = (inside, .74f + .5f * TripMath.Clamp01(inside / b.R) - .12f * (ex + ey));
            }
            float cover = best * 1.1f + drift * .34f - .22f;
            byte tone = (byte)(255 * TripMath.Clamp01(shade));
            px[y * FoamSize + x] = new Color32(tone, tone, tone, (byte)(255 * TripMath.Clamp01(.5f + cover * 5f)));
        }
        return px;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The line of hoods
    // -------------------------------------------------------------------------------------------------------------------

    private const int LineCount = 9;
    private static readonly List<Transform> Line = new();
    private static readonly List<Vector3> Trail = new();
    private static float _nextHood, _nextClap;

    private static float _still, _round;
    private static Vector3 _stoodAt;

    private static void Conga(float t, float dt)
    {
        if (Line.Count < LineCount && t < HiccupAt && Time.time >= _nextHood)
        {
            _nextHood = Time.time + .55f;
            var robed = VanceTripFigures.Robed(null, _root!.transform, Player.Local!.transform.position - Player.Local.transform.forward * (2f + Line.Count), 0f, "Dancer " + Line.Count, false).transform;
            Arms(robed);
            Line.Add(robed);
            VanceJuice.Sound(robed.position, .6f, VanceSounds.Kind.Squelch);
        }
        var here = Player.Local!.transform.position;
        _still = (here - _stoodAt).magnitude > .5f ? 0f : _still + dt;
        if (_still <= 0f) _stoodAt = here;
        // Whoever stands still has the row dancing round them.
        float ring = Mathf.SmoothStep(0f, 1f, (_still - 1.2f) / 1.5f);
        _round += dt * .62f;
        for (int i = 0; i < Line.Count; i++)
        {
            var dancer = Line[i];
            if (dancer == null) continue;
            var (at, way) = Behind(1.25f + i * .88f);
            if (ring > 0f)
            {
                float turn = _round - i * (Mathf.PI * 2f / LineCount);
                var circle = here + new Vector3(Mathf.Sin(turn), 0f, Mathf.Cos(turn)) * 3.1f;
                at = Vector3.Lerp(at, circle, ring);
                way = Vector3.Slerp(way, new Vector3(Mathf.Cos(turn), 0f, -Mathf.Sin(turn)), ring).normalized;
            }
            if (TripStage.Ground(at, .2f, 5f, out var floor)) at.y = floor.y;
            else at.y -= 1f;
            float gone = t > DrainAt ? (t - DrainAt) / 3f : 0f;
            // A player who walks backwards does not walk through them.
            var off = Vector3.ProjectOnPlane(at - Player.Local!.transform.position, Vector3.up);
            if (off.magnitude < 1.2f) at += (off.sqrMagnitude > .001f ? off.normalized : -way) * (1.2f - off.magnitude);
            // Step, step, kick; the row leans one way and then the other, and at the end it goes down with the beer.
            at += Vector3.up * (.13f * _hit - 1.9f * gone * gone) + Vector3.Cross(Vector3.up, way) * .16f * _swing;
            dancer.position = Vector3.Lerp(dancer.position, at, Mathf.Clamp01(dt * Mathf.Lerp(9f, 4f, ring)));
            dancer.rotation = Quaternion.Slerp(dancer.rotation, Quaternion.LookRotation(way) * Quaternion.Euler(6f + 8f * _hit, gone * 720f, (i % 2 == 0 ? 13f : -13f) * _swing), Mathf.Clamp01(dt * 10f));
        }
        if (t < DrainAt && Time.time >= _nextClap && _beat % 3 != 0 && _hit > .3f && Line.Count > 0)
        {
            _nextClap = Time.time + TripSounds.Beat * .8f;
            VanceTripKit.Play("clap", Line[Line.Count / 2], Vector3.up, .45f, false);
        }
    }

    // The place some metres back on the way the player came, and which way that leads.
    private static (Vector3 At, Vector3 Way) Behind(float metres)
    {
        var last = Player.Local!.transform.position;
        for (int i = Trail.Count - 1; i >= 0; i--)
        {
            float part = Vector3.Distance(last, Trail[i]);
            if (part >= metres && part > .001f)
            {
                var flat = Vector3.ProjectOnPlane(last - Trail[i], Vector3.up);
                return (Vector3.Lerp(last, Trail[i], metres / part), flat.sqrMagnitude > .0001f ? flat.normalized : Player.Local.transform.forward);
            }
            metres -= part;
            last = Trail[i];
        }
        // Who has not walked yet has them straight behind.
        var way = Vector3.ProjectOnPlane(Player.Local.transform.forward, Vector3.up).normalized;
        return (last - way * metres, way);
    }

    // Both sleeves reach for the shoulders in front.
    private static void Arms(Transform figure)
    {
        var cloth = VanceTripKit.Mat("robe-cloth", Color.white, .05f, VanceTripKit.Cached("robe", () => VanceTripKit.Speckle("robe", new Color(.32f, .07f, .06f), new Color(.18f, .04f, .04f), .09f, 71)));
        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 from = new(side * .18f, 1.30f, .02f), to = new(side * .17f, 1.38f, .66f);
            var arm = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.Destroy(arm.GetComponent<Collider>());
            arm.name = "Arm";
            arm.transform.SetParent(figure, false);
            arm.transform.localPosition = (from + to) / 2f;
            arm.transform.localRotation = Quaternion.FromToRotation(Vector3.up, to - from);
            arm.transform.localScale = new Vector3(.13f, (to - from).magnitude / 2f + .03f, .13f);
            arm.GetComponent<MeshRenderer>().sharedMaterial = cloth;
        }
    }

    internal static string Describe() => "beer trip: " + (_on ? "second " + Age.ToString("0") : "off") + ", song " + (_song != null && _song.isPlaying) + ", bar " + _bar + ", lamps " + Bows.Count + ", light " + _light
        + ", flood " + _level.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ", barrels " + Barrels.Count + ", dancers " + Line.Count;
}
