using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The weight behind what happens in Mr. Vance's story: kicks and tremors of the camera, dust, blood and sludge from the
// game's own particles, chips that fly and bounce, dirt on the lens and layered hits. Everything here is this peer's own
// view; nothing is sent. The moments (VanceJuiceMoments) call these parts, and between them the view rests.
//
// The game writes the camera's parent for the look and the scenes; the camera itself keeps its own small turn. This class
// is the only writer of that turn and adds the lean of the bad trip (VanceBadTrip.Tilt) to its own.
internal static class VanceJuice
{
    // ---------------------------------------------------------------------------------------------------------------
    // The camera
    // ---------------------------------------------------------------------------------------------------------------

    // Springs that a kick sets swinging and that come to rest within half a second.
    private const float TurnStiffness = 190f, TurnDamping = 15f, ZoomStiffness = 110f, ZoomDamping = 13f;
    private const float ShakeFade = 1.15f;

    private static Vector3 _turn, _turnSpeed;
    private static float _zoom, _zoomSpeed, _shake, _seed;
    private static float _zoomWritten;
    private static bool _written;

    // A slow push of the camera over a while, on top of the springs: the turn in degrees and the zoom at each share of it.
    private sealed class Sweep
    {
        internal string Key = "";
        internal float From, Seconds;
        internal Func<float, (Vector3 Turn, float Zoom)> At = _ => default;
    }

    private static readonly List<Sweep> Sweeps = new();
    private static readonly List<(float At, string What, Action Run)> Later = new();

    /// <summary>Knocks the camera by about so many degrees: up is negative pitch, roll tilts it.</summary>
    internal static void Kick(float pitch, float yaw = 0f, float roll = 0f) => _turnSpeed += new Vector3(pitch, yaw, roll) * 21f;

    /// <summary>A tremor from 0 to 1; several add up to at most 1.</summary>
    internal static void Shake(float amount) => _shake = Mathf.Min(1f, _shake + amount);

    /// <summary>Knocks the field of view by about so many degrees; negative jumps in.</summary>
    internal static void Punch(float degrees) => _zoomSpeed += degrees * 16f;

    /// <summary>A slow push of the view; one with the same key replaces the last.</summary>
    internal static void Push(string key, float seconds, Func<float, (Vector3 Turn, float Zoom)> at)
    {
        Sweeps.RemoveAll(s => s.Key == key);
        Sweeps.Add(new Sweep { Key = key, From = Time.unscaledTime, Seconds = seconds, At = at });
    }

    internal static void EndPush(string key) => Sweeps.RemoveAll(s => s.Key == key);

    /// <summary>Runs a part of a moment after some seconds.</summary>
    internal static void After(float seconds, string what, Action run) => Later.Add((Time.unscaledTime + seconds, what, run));

    /// <summary>1 next to the player, 0 from the given distance on.</summary>
    internal static float Closeness(Vector3 at, float reach)
    {
        if (!PlayerSingleton<PlayerCamera>.InstanceExists) return 0f;
        float share = 1f - Vector3.Distance(PlayerSingleton<PlayerCamera>.Instance.transform.position, at) / reach;
        return Mathf.Clamp01(share);
    }

    internal static Vector3 Eye => PlayerSingleton<PlayerCamera>.InstanceExists ? PlayerSingleton<PlayerCamera>.Instance.transform.position : Vector3.zero;
    internal static Vector3 Ahead => PlayerSingleton<PlayerCamera>.InstanceExists ? PlayerSingleton<PlayerCamera>.Instance.transform.forward : Vector3.forward;

    internal static void Tick()
    {
        // After a long frame several parts are due at once; they run in the order of their times.
        if (Later.Count > 0) foreach (var part in Later.Where(l => Time.unscaledTime >= l.At).OrderBy(l => l.At).ToArray())
        {
            var (_, what, run) = part;
            if (!Later.Remove(part)) continue;
            try { run(); }
            catch (Exception error) { Mod.Error("Vance juice: a part of '" + what + "' failed: " + error); }
        }
        TickHush();
        TickLens();
        if (!PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        // The game moves the field of view on from where it stands, so the last knock is taken out before it does.
        if (_zoomWritten != 0f && camera.Camera != null)
        {
            camera.Camera.fieldOfView -= _zoomWritten;
            _zoomWritten = 0f;
        }
        if (_shake > .01f)
        {
            float t = Time.unscaledTime * 19f, power = _shake * _shake * .045f;
            camera.cameraLocalPos += new Vector3(Wobble(t, 11f), Wobble(t, 23f), Wobble(t, 37f)) * power;
        }
    }

    /// <summary>After the game placed the camera: the springs, the tremor and the slow pushes on top of it.</summary>
    internal static void LateTick()
    {
        float dt = Time.timeScale > 0f ? Mathf.Min(Time.unscaledDeltaTime, .05f) : 0f;
        StepChips(dt);
        for (float left = dt; left > 0f; left -= 1f / 120f)
        {
            float h = Mathf.Min(left, 1f / 120f);
            _turnSpeed += (-_turn * TurnStiffness - _turnSpeed * TurnDamping) * h;
            _turn += _turnSpeed * h;
            _zoomSpeed += (-_zoom * ZoomStiffness - _zoomSpeed * ZoomDamping) * h;
            _zoom += _zoomSpeed * h;
        }
        _shake = Mathf.Max(0f, _shake - ShakeFade * dt);
        var turn = _turn;
        float zoom = _zoom;
        if (_shake > .01f)
        {
            float t = Time.unscaledTime * 17f, power = _shake * _shake;
            turn += new Vector3(Wobble(t, 51f) * 3.2f, Wobble(t, 67f) * 2.4f, Wobble(t, 83f) * 4.2f) * power;
        }
        for (int i = Sweeps.Count - 1; i >= 0; i--)
        {
            var sweep = Sweeps[i];
            float share = (Time.unscaledTime - sweep.From) / sweep.Seconds;
            if (share >= 1f) { Sweeps.RemoveAt(i); continue; }
            var add = sweep.At(Mathf.Clamp01(share));
            turn += add.Turn;
            zoom += add.Zoom;
        }
        bool rest = turn.sqrMagnitude < .0004f && Mathf.Abs(zoom) < .02f && _turnSpeed.sqrMagnitude < .01f;
        if (rest && !_written) return;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var camera = PlayerSingleton<PlayerCamera>.Instance.Camera;
        if (camera == null) return;
        if (rest)
        {
            _turn = _turnSpeed = Vector3.zero;
            _zoom = _zoomSpeed = 0f;
            turn = Vector3.zero;
            zoom = 0f;
        }
        camera.transform.localRotation = Quaternion.Euler(turn.x, turn.y, turn.z + VanceBadTrip.Tilt);
        if (zoom != 0f)
        {
            float open = Mathf.Clamp(camera.fieldOfView + zoom, 18f, 135f);
            _zoomWritten = open - camera.fieldOfView;
            camera.fieldOfView = open;
        }
        _peak = Mathf.Max(_peak, turn.magnitude, Mathf.Abs(zoom));
        _written = !rest;
    }

    // The furthest the view was turned (degrees) or opened since it was last described.
    private static float _peak;

    private static float Wobble(float t, float lane) => Mathf.PerlinNoise(t, lane) * 2f - 1f;

    // ---------------------------------------------------------------------------------------------------------------
    // Sound
    // ---------------------------------------------------------------------------------------------------------------

    private static float _hushFrom = -1f, _hushUntil, _hushBefore = 1f;

    /// <summary>Plays one of the game's (or the trips') clips by name, at a place or flat at the camera.</summary>
    internal static void Sound(Vector3? at, float volume, params string[] names) => Hit(at, volume, 1f, VanceTripKit.Clip(names[UnityEngine.Random.Range(0, names.Length)]));

    /// <summary>Plays one of Mr. Vance's own noises, at a place or flat at the camera.</summary>
    internal static void Sound(Vector3? at, float volume, VanceSounds.Kind kind, float pitch = 1f) => Hit(at, volume, pitch, VanceSounds.ClipOf(kind));

    internal static void Hit(Vector3? at, float volume, float pitch, AudioClip? clip, float reach = 26f)
    {
        if (clip == null) return;
        var go = new GameObject("Based_VanceHit_" + clip.name);
        if (at.HasValue) go.transform.position = at.Value;
        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.pitch = pitch * UnityEngine.Random.Range(.94f, 1.06f);
        GameSound.Adopt(source, volume);
        source.spatialBlend = at.HasValue ? .9f : 0f;
        source.minDistance = 2.5f;
        source.maxDistance = reach;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.Play();
        Played++;
        Object.Destroy(go, clip.length / Mathf.Max(.2f, source.pitch) + .3f);
    }

    /// <summary>Takes nearly all sound away for a moment; it comes back at once at the end.</summary>
    internal static void Hush(float seconds)
    {
        if (_hushFrom < 0f) _hushBefore = AudioListener.volume;
        _hushFrom = Time.unscaledTime;
        _hushUntil = _hushFrom + seconds;
    }

    private static void TickHush()
    {
        if (_hushFrom < 0f) return;
        float now = Time.unscaledTime;
        if (now >= _hushUntil)
        {
            AudioListener.volume = _hushBefore;
            _hushFrom = -1f;
            return;
        }
        AudioListener.volume = _hushBefore * Mathf.Lerp(1f, .04f, (now - _hushFrom) / .18f);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Particles of the game
    // ---------------------------------------------------------------------------------------------------------------

    internal enum Dirt { Blood, Sludge, Dust, Smoke, Sparks, Flies, Mortar, Steam }

    // The system in the game's scene that is copied, and the colour it is given (none: its own).
    private static readonly Dictionary<Dirt, (string Name, Color? Colour)> Sources = new()
    {
        [Dirt.Blood] = ("Blood Mist", null),
        [Dirt.Sludge] = ("Blood Mist", new Color(.3f, .25f, .08f, .9f)),
        [Dirt.Dust] = ("HeadPoof", new Color(.46f, .4f, .33f, .55f)),
        // Between bricks the game's hard-edged puffs read as smooth lumps of clay, so this one is drawn as soft haze.
        [Dirt.Mortar] = ("HeadPoof", new Color(.3f, .27f, .23f, .3f)),
        [Dirt.Smoke] = ("HeadPoof", new Color(.12f, .11f, .1f, .7f)),
        [Dirt.Steam] = ("HeadPoof", new Color(.90f, .88f, .85f, .50f)),
        [Dirt.Sparks] = ("FX_Sparks_01", null),
        [Dirt.Flies] = ("Flies", null)
    };

    private static readonly Dictionary<string, ParticleSystem> Found = new();
    private static readonly HashSet<string> Missing = new();
    internal static int Bursts, Played, Chipped;

    /// <summary>Lets the game's own particles go off at a place; false (with a warning once) when the game has none loaded.</summary>
    internal static bool Burst(Dirt dirt, Vector3 at, float scale = 1f, float seconds = 3f, Vector3? towards = null)
    {
        var (name, colour) = Sources[dirt];
        var source = Source(name);
        if (source == null) return false;
        try
        {
            var go = Object.Instantiate(source.gameObject);
            go.name = "Based_VanceBurst_" + dirt;
            go.transform.SetParent(null, false);
            go.transform.position = at;
            if (towards.HasValue && towards.Value.sqrMagnitude > .001f) go.transform.rotation = Quaternion.LookRotation(towards.Value);
            go.transform.localScale = Vector3.one * scale;
            foreach (var audio in go.GetComponentsInChildren<AudioSource>(true)) Object.Destroy(audio);
            go.SetActive(true);
            foreach (var system in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = system.main;
                // A system scales by its own transform only (the game build has no scalingMode), so the nested ones get it too.
                if (system.gameObject != go) system.transform.localScale *= scale;
                if (colour.HasValue) main.startColor = new ParticleSystem.MinMaxGradient(colour.Value);
                if (dirt is Dirt.Mortar or Dirt.Steam && Haze() is { } haze) system.GetComponent<ParticleSystemRenderer>().sharedMaterial = haze;
                system.Clear();
                system.Play();
            }
            if (dirt == Dirt.Flies) After(seconds * .6f, "flies", () =>
            {
                if (go == null) return;
                foreach (var system in go.GetComponentsInChildren<ParticleSystem>(true)) system.Stop();
            });
            Object.Destroy(go, seconds);
            Bursts++;
            return true;
        }
        catch (Exception error)
        {
            VanceTripKit.WarnOnce("juice-burst-" + dirt, "Vance juice: " + dirt + " could not go off: " + error.Message);
            return false;
        }
    }

    private static Material? _haze;

    /// <summary>A soft cloud that takes the particles' own colour.</summary>
    internal static Material? Haze()
    {
        if (_haze != null) return _haze;
        var shader = Shader.Find("Sprites/Default");
        if (shader == null)
        {
            VanceTripKit.WarnOnce("juice-haze", "Vance juice: the game has no sprite shader; the mortar dust keeps the hard-edged puffs.");
            return null;
        }
        const int s = 64;
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            float dx = (x + .5f) / s * 2f - 1f, dy = (y + .5f) / s * 2f - 1f;
            float cloud = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy)) * (.55f + .75f * Mathf.PerlinNoise(x * .11f + 7f, y * .11f + 3f));
            px[y * s + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(cloud * cloud * 1.8f));
        }
        _haze = new Material(shader) { name = "Based_VanceHaze", mainTexture = VanceTripKit.Tex("juice-haze", s, s, px) };
        _haze.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return _haze;
    }

    private static ParticleSystem? Source(string name)
    {
        if (Found.TryGetValue(name, out var known) && known != null) return known;
        if (Missing.Contains(name)) return null;
        foreach (var system in Resources.FindObjectsOfTypeAll<ParticleSystem>())
        {
            if (system == null || system.name != name) continue;
            Found[name] = system;
            return system;
        }
        Missing.Add(name);
        Mod.Warn("Vance juice: the game has no particles named '" + name + "' loaded; those bursts stay away.");
        return null;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Chips: small solid pieces that fly, bounce and lie still
    // ---------------------------------------------------------------------------------------------------------------

    private const int MostChips = 260;

    private sealed class Chip
    {
        internal Transform T = null!;
        internal Vector3 Speed, Spin, Size;
        internal float Floor, Until;
        internal int Bounces;
        internal bool Paper;
        // Half the sides of a block that lies down flat, along its own axes; zero for crumbs and paper.
        internal Vector3 Half;
        internal Quaternion? Lie;
        internal float Sway;
        internal string[] Lands = Array.Empty<string>();
        internal float LandVolume;
    }

    private static readonly List<Chip> Chips = new();
    private static float _nextLanding;

    /// <summary>A loose piece from now on: it flies off, bounces on the floor and is gone after some seconds.</summary>
    internal static void Throw(Transform piece, Vector3 speed, float floor, float seconds, float landVolume = 0f, params string[] lands)
    {
        if (Chips.Count >= MostChips)
        {
            if (Chips[0].T != null) Object.Destroy(Chips[0].T.gameObject);
            Chips.RemoveAt(0);
        }
        Chips.Add(new Chip
        {
            T = piece, Speed = speed, Spin = UnityEngine.Random.insideUnitSphere * 900f, Size = piece.localScale, Floor = floor,
            Until = Time.unscaledTime + seconds, Lands = lands, LandVolume = landVolume
        });
        Chipped++;
    }

    /// <summary>A loose block: it rests on its corners while it tumbles and then lies down on one of its sides.</summary>
    internal static void ThrowBlock(Transform piece, Vector3 speed, float floor, float seconds, float landVolume = 0f, params string[] lands)
    {
        Throw(piece, speed, floor, seconds, landVolume, lands);
        var mesh = piece.GetComponentInChildren<MeshFilter>()?.sharedMesh;
        if (mesh == null) return;
        Chips[Chips.Count - 1].Half = Vector3.Scale(mesh.bounds.extents, piece.lossyScale);
    }

    /// <summary>How far a turned block reaches down from its middle.</summary>
    private static float Reach(Quaternion turn, Vector3 half) =>
        Mathf.Abs((turn * Vector3.right).y) * half.x + Mathf.Abs((turn * Vector3.up).y) * half.y + Mathf.Abs((turn * Vector3.forward).y) * half.z;

    /// <summary>The turn in which the block lies on the side it leans to most; it stays on its small end only when it stands upright.</summary>
    private static Quaternion Lying(Quaternion turn, Vector3 half)
    {
        float longest = Mathf.Max(half.x, half.y, half.z), best = -1f;
        var side = Vector3.up;
        foreach (var (axis, length) in new[] { (Vector3.right, half.x), (Vector3.up, half.y), (Vector3.forward, half.z) })
        {
            float up = (turn * axis).y, weight = Mathf.Abs(up);
            if (length >= longest && weight < .97f) continue;
            if (weight <= best) continue;
            best = weight;
            side = turn * axis * Mathf.Sign(up);
        }
        // A degree or two off, as blocks lie on each other's crumbs; it also keeps two tops from sharing one plane.
        return Quaternion.Euler(UnityEngine.Random.Range(-2.5f, 2.5f), 0f, UnityEngine.Random.Range(-2.5f, 2.5f)) * Quaternion.FromToRotation(side, Vector3.up) * turn;
    }

    /// <summary>Several boxes of a material thrown from a place, in a cone round a direction.</summary>
    internal static void Spray(Vector3 at, Vector3 speed, float spread, int count, float size, Material material, float floor, float seconds = 5f, float landVolume = 0f, params string[] lands) =>
        Scatter(PrimitiveType.Cube, at, speed, spread, count, size, material, floor, seconds, landVolume, lands);

    /// <summary>The same with round drops, for what is liquid.</summary>
    internal static void Splash(Vector3 at, Vector3 speed, float spread, int count, float size, Material material, float floor, float seconds = 5f) =>
        Scatter(PrimitiveType.Sphere, at, speed, spread, count, size, material, floor, seconds, 0f, Array.Empty<string>());

    private static void Scatter(PrimitiveType shape, Vector3 at, Vector3 speed, float spread, int count, float size, Material material, float floor, float seconds, float landVolume, string[] lands)
    {
        for (int i = 0; i < count; i++)
        {
            var piece = GameObject.CreatePrimitive(shape);
            piece.name = "Based_VanceChip";
            Object.Destroy(piece.GetComponent<Collider>());
            float s = size * UnityEngine.Random.Range(.55f, 1.4f);
            piece.transform.position = at + UnityEngine.Random.insideUnitSphere * size * 1.5f;
            piece.transform.rotation = UnityEngine.Random.rotation;
            piece.transform.localScale = shape == PrimitiveType.Sphere ? new Vector3(s, s * UnityEngine.Random.Range(.9f, 1.5f), s) : new Vector3(s, s * UnityEngine.Random.Range(.3f, .8f), s * UnityEngine.Random.Range(.5f, 1f));
            var renderer = piece.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Throw(piece.transform, speed + UnityEngine.Random.insideUnitSphere * spread, floor, seconds * UnityEngine.Random.Range(.7f, 1.1f), landVolume, lands);
        }
    }

    /// <summary>Sheets of paper, or the game's own banknotes, thrown up from a place; they flutter down and lie there.</summary>
    internal static void Sheets(Vector3 at, Vector3 speed, float spread, int count, Material material, bool money, float floor, float seconds = 6f)
    {
        var note = money ? Banknote() : null;
        for (int i = 0; i < count; i++)
        {
            GameObject piece;
            if (note != null)
            {
                piece = Object.Instantiate(note);
                piece.transform.localScale = note.transform.lossyScale;
            }
            else
            {
                piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
                piece.GetComponent<MeshRenderer>().sharedMaterial = material;
                piece.transform.localScale = new Vector3(.11f, .0015f, .075f) * UnityEngine.Random.Range(.6f, 1.1f);
            }
            foreach (var collider in piece.GetComponentsInChildren<Collider>(true)) Object.Destroy(collider);
            piece.name = "Based_VanceSheet";
            piece.transform.position = at + UnityEngine.Random.insideUnitSphere * .08f;
            piece.transform.rotation = UnityEngine.Random.rotation;
            piece.SetActive(true);
            Throw(piece.transform, speed + UnityEngine.Random.insideUnitSphere * spread, floor, seconds * UnityEngine.Random.Range(.75f, 1.1f));
            var chip = Chips[Chips.Count - 1];
            chip.Paper = true;
            chip.Sway = UnityEngine.Random.value * 6f;
            chip.Spin *= .45f;
        }
    }

    private static bool _noNote;

    private static GameObject? Banknote()
    {
        if (_noNote) return null;
        var stack = Resources.Load<GameObject>("cash/CashStackVisuals");
        if (stack != null)
            foreach (var filter in stack.GetComponentsInChildren<MeshFilter>(true))
                if (filter.name == "banknote" && filter.sharedMesh != null) return filter.gameObject;
        _noNote = true;
        Mod.Warn("Vance juice: the game's banknote was not found; plain paper flies instead.");
        return null;
    }

    private static void StepChips(float dt)
    {
        if (dt <= 0f) return;
        float now = Time.unscaledTime;
        for (int i = Chips.Count - 1; i >= 0; i--)
        {
            var chip = Chips[i];
            if (chip.T == null) { Chips.RemoveAt(i); continue; }
            float left = chip.Until - now;
            if (left <= 0f)
            {
                Object.Destroy(chip.T.gameObject);
                Chips.RemoveAt(i);
                continue;
            }
            if (left < .6f) chip.T.localScale = chip.Size * (left / .6f);
            bool block = chip.Half != Vector3.zero;
            if (chip.Bounces > 4)
            {
                if (!block) continue;
                chip.Lie ??= Lying(chip.T.rotation, chip.Half);
                chip.T.rotation = Quaternion.RotateTowards(chip.T.rotation, chip.Lie.Value, 420f * dt);
                var down = chip.T.position;
                chip.T.position = new Vector3(down.x, chip.Floor + Reach(chip.T.rotation, chip.Half), down.z);
                continue;
            }
            chip.Speed += Vector3.down * 9.8f * dt;
            if (chip.Paper)
            {
                float drag = Mathf.Exp(-3.2f * dt);
                chip.Speed = new Vector3(chip.Speed.x * drag, Mathf.Max(chip.Speed.y, -1.1f), chip.Speed.z * drag);
                chip.Speed += new Vector3(Mathf.Sin(now * 5f + chip.Sway), 0f, Mathf.Cos(now * 4.1f + chip.Sway * 2f)) * (1.6f * dt);
            }
            var at = chip.T.position + chip.Speed * dt;
            float rest = chip.Floor + (block ? Reach(chip.T.rotation, chip.Half) : chip.Size.y * .5f);
            if (at.y < rest && chip.Speed.y < 0f)
            {
                at.y = rest;
                float hard = -chip.Speed.y;
                chip.Bounces = hard < .7f ? 9 : chip.Bounces + 1;
                chip.Speed = new Vector3(chip.Speed.x * .55f, hard * .34f, chip.Speed.z * .55f);
                chip.Spin *= .5f;
                if (chip.Lands.Length > 0 && hard > .9f && now >= _nextLanding)
                {
                    _nextLanding = now + .07f;
                    Hit(at, chip.LandVolume * Mathf.Clamp01(hard / 4f), 1f, VanceTripKit.Clip(chip.Lands[UnityEngine.Random.Range(0, chip.Lands.Length)]));
                }
            }
            chip.T.position = at;
            chip.T.Rotate(chip.Spin * dt, Space.World);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The lens: drops that run down the screen, and a dark or red edge
    // ---------------------------------------------------------------------------------------------------------------

    private const int MostDrops = 26;

    private sealed class Drop
    {
        internal RawImage Image = null!;
        internal float From, Stay, Fade, Run;
        internal Color Colour;
    }

    private static GameObject? _lens;
    private static RawImage? _edge;
    private static readonly List<Drop> Drops = new();
    private static Color _edgeColour;
    private static float _edgeFrom, _edgeSeconds, _edgePower, _edgeHold, _edgeShown;
    private static readonly List<Texture2D> Blobs = new();
    private static Texture2D? _edgeMap;

    /// <summary>Drops of a colour hit the screen and run down.</summary>
    internal static void Splat(Color colour, int count, float size = 1f)
    {
        if (!Lens()) return;
        for (int i = 0; i < count; i++)
        {
            if (Drops.Count >= MostDrops)
            {
                Object.Destroy(Drops[0].Image.gameObject);
                Drops.RemoveAt(0);
            }
            var go = new GameObject("Drop");
            var rect = go.AddComponent<RectTransform>();
            go.transform.SetParent(_lens!.transform, false);
            // The middle of the screen stays readable: the drops keep to the outer part.
            float turn = UnityEngine.Random.value * Mathf.PI * 2f, out_ = UnityEngine.Random.Range(.55f, 1f);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f + Mathf.Cos(turn) * .5f * out_, .5f + Mathf.Sin(turn) * .5f * out_);
            float s = UnityEngine.Random.Range(28f, 130f) * size;
            rect.sizeDelta = new Vector2(s, s * UnityEngine.Random.Range(.9f, 1.5f));
            go.transform.localRotation = Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(-25f, 25f));
            var image = go.AddComponent<RawImage>();
            image.texture = Blobs[UnityEngine.Random.Range(0, Blobs.Count)];
            image.raycastTarget = false;
            var shade = Color.Lerp(colour, Color.black, UnityEngine.Random.value * .35f);
            shade.a = colour.a;
            image.color = shade;
            Drops.Add(new Drop { Image = image, From = Time.unscaledTime, Stay = UnityEngine.Random.Range(.7f, 1.6f), Fade = UnityEngine.Random.Range(1f, 2.2f), Run = UnityEngine.Random.Range(12f, 70f), Colour = shade });
        }
    }

    /// <summary>The edge of the picture closes in with a colour and lets go again.</summary>
    internal static void Edge(Color colour, float power, float seconds)
    {
        if (!Lens()) return;
        _edgeColour = colour;
        _edgePower = power;
        _edgeFrom = Time.unscaledTime;
        _edgeSeconds = seconds;
    }

    /// <summary>Holds a red edge at a strength until it is set to 0 again.</summary>
    internal static void HoldEdge(float power) => _edgeHold = power;

    private static void TickLens()
    {
        if (_edgeHold > .01f && _lens == null && !Lens()) _edgeHold = 0f;
        if (_lens == null) return;
        float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
        for (int i = Drops.Count - 1; i >= 0; i--)
        {
            var drop = Drops[i];
            float age = now - drop.From;
            if (drop.Image == null) { Drops.RemoveAt(i); continue; }
            if (age >= drop.Stay + drop.Fade)
            {
                Object.Destroy(drop.Image.gameObject);
                Drops.RemoveAt(i);
                continue;
            }
            var rect = drop.Image.rectTransform;
            rect.anchoredPosition += Vector2.down * drop.Run * dt;
            // It hits small, spreads at once, and draws out while it runs.
            float hit = Mathf.Clamp01(age / .08f);
            rect.localScale = new Vector3(Mathf.Lerp(.4f, 1f, hit), Mathf.Lerp(.4f, 1f + age * .22f, hit), 1f);
            var colour = drop.Colour;
            colour.a *= 1f - Mathf.Clamp01((age - drop.Stay) / drop.Fade);
            drop.Image.color = colour;
        }
        if (_edge == null) return;
        float left = _edgeSeconds > 0f ? 1f - (now - _edgeFrom) / _edgeSeconds : 0f;
        float flash = Mathf.Clamp01(left) * _edgePower;
        _edgeShown = Mathf.MoveTowards(_edgeShown, _edgeHold, dt * 1.6f);
        bool held = _edgeShown > flash;
        var shown = held ? new Color(.35f, 0f, 0f) : _edgeColour;
        shown.a = Mathf.Max(flash, _edgeShown);
        _edge.color = shown;
        if (_edge.gameObject.activeSelf != shown.a > .004f) _edge.gameObject.SetActive(shown.a > .004f);
    }

    private static bool Lens()
    {
        if (_lens != null) return true;
        try
        {
            if (Blobs.Count == 0) for (int i = 0; i < 4; i++) Blobs.Add(Blob(41 + i * 7));
            _edgeMap ??= EdgeMap();
            _lens = new GameObject("Based_VanceLens");
            Object.DontDestroyOnLoad(_lens);
            var canvas = _lens.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Under the spoken lines and the black of the trips.
            canvas.sortingOrder = 380;
            var scaler = _lens.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            var go = new GameObject("Edge");
            var rect = go.AddComponent<RectTransform>();
            go.transform.SetParent(_lens.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _edge = go.AddComponent<RawImage>();
            _edge.texture = _edgeMap;
            _edge.raycastTarget = false;
            go.SetActive(false);
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Vance juice: the lens layer could not be built: " + error);
            if (_lens != null) Object.Destroy(_lens);
            _lens = null;
            _edge = null;
            return false;
        }
    }

    // A drop with an uneven rim, a few satellites round it and a lighter spot where it bulges.
    private static Texture2D Blob(int seed)
    {
        const int size = 96;
        var rng = new System.Random(seed);
        var spots = new List<(float X, float Y, float R)> { (0f, 0f, .52f) };
        for (int i = 0; i < 7; i++)
        {
            double turn = rng.NextDouble() * Math.PI * 2.0;
            float away = .42f + (float)rng.NextDouble() * .4f;
            spots.Add(((float)Math.Cos(turn) * away, (float)Math.Sin(turn) * away, .05f + (float)rng.NextDouble() * .15f));
        }
        var map = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Based_VanceDrop", wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) / size * 2f - 1f, v = (y + .5f) / size * 2f - 1f, a = 0f;
                float rim = 1f + .16f * (Mathf.PerlinNoise(u * 2.6f + seed, v * 2.6f) - .5f) * 2f;
                foreach (var (sx, sy, r) in spots)
                {
                    float d = Mathf.Sqrt((u - sx) * (u - sx) + (v - sy) * (v - sy));
                    a = Mathf.Max(a, Mathf.Clamp01((r * rim - d) * 16f));
                }
                float bulge = Mathf.Clamp01(1f - Mathf.Sqrt((u + .16f) * (u + .16f) + (v - .18f) * (v - .18f)) * 3.4f);
                map.SetPixel(x, y, new Color(.8f + bulge * .2f, .8f + bulge * .2f, .8f + bulge * .2f, a));
            }
        map.Apply();
        map.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return map;
    }

    private static Texture2D EdgeMap()
    {
        const int size = 128;
        var map = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Based_VanceEdge", wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) / size * 2f - 1f, v = (y + .5f) / size * 2f - 1f;
                float d = Mathf.Sqrt(u * u + v * v);
                map.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, (d - .55f) / .8f)));
            }
        map.Apply();
        map.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return map;
    }

    // ---------------------------------------------------------------------------------------------------------------

    internal static void Reset()
    {
        if (_hushFrom >= 0f) AudioListener.volume = _hushBefore;
        _hushFrom = -1f;
        if (PlayerSingleton<PlayerCamera>.InstanceExists && PlayerSingleton<PlayerCamera>.Instance.Camera is { } camera)
        {
            if (_written) camera.transform.localRotation = Quaternion.identity;
            if (_zoomWritten != 0f) camera.fieldOfView -= _zoomWritten;
        }
        _turn = _turnSpeed = Vector3.zero;
        _zoom = _zoomSpeed = _shake = _zoomWritten = 0f;
        _written = false;
        Sweeps.Clear();
        Later.Clear();
        foreach (var chip in Chips) if (chip.T != null) Object.Destroy(chip.T.gameObject);
        Chips.Clear();
        Found.Clear();
        Missing.Clear();
        Drops.Clear();
        if (_lens != null) Object.Destroy(_lens);
        _lens = null;
        _edge = null;
        _edgeHold = _edgeShown = _edgePower = _edgeSeconds = 0f;
        VanceJuiceMoments.Reset();
    }

    internal static string Describe()
    {
        float peak = _peak;
        _peak = 0f;
        return "juice: peak " + peak.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ", turn " + _turn.ToString("F2") + ", zoom " + _zoom.ToString("0.0") + ", tremor " + _shake.ToString("0.00") + ", pushes " + Sweeps.Count + ", chips " + Chips.Count
        + ", drops " + Drops.Count + ", hush " + (_hushFrom >= 0f ? "on" : "off") + ", listener " + AudioListener.volume.ToString("0.00") + "; so far " + Bursts + " burst(s), " + Played + " sound(s), " + Chipped + " chip(s)"
        + (Missing.Count > 0 ? "; missing particles: " + string.Join(", ", Missing) : "") + ".";
    }
}
