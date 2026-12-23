using Based.Content.MotelRoom;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// The table's ride in the Last Supper: where it is at a second and how it leans, the loop, and what flies past it - burning
// rings on the bars of the music, streaks of wind, sparks off the candles and a sea of clouds over the town.
internal static class SupperRide
{
    /// <summary>The ride starts at this second; bar n of its music begins at Start + n * SupperSounds.Bar.</summary>
    internal const float Start = 14f;
    internal const float DiveAt = Start + 8f * SupperSounds.Bar, LoopFrom = Start + 16.6f * SupperSounds.Bar, LoopTo = Start + 18.2f * SupperSounds.Bar;
    internal const float CloudAt = Start + 23.6f * SupperSounds.Bar, GloryAt = Start + 25f * SupperSounds.Bar, StopAt = Start + SupperSounds.Bars * SupperSounds.Bar;
    private const float LoopHigh = 13f, CloudLow = 60f, CloudTop = 72f;
    /// <summary>The table shoots through under the bridge between the towers.</summary>
    internal const float BridgeAt = 40f;

    // The middle of the nave, and the place over it where the table comes to rest.
    internal static readonly Vector3 Nave = new(191.95f, .1f, -11f), Rest = new(191.95f, 88f, -11f);

    // Where the table is at a second, without the loop. Between two of them it goes in a smooth bow. Up out of the nave, a dive
    // into the street between the shops, round the block, under the bridge between the two towers, the loop over the canal, over
    // the hill of the villas and in a wide turn up through the clouds.
    private static readonly (float At, Vector3 Place)[] Way =
    {
        (0f, Nave), (Start, Nave),
        (15.20f, new(191.9f, 12.0f, -11.0f)), (17.00f, new(191.0f, 42.0f, -7.0f)), (19.50f, new(184.0f, 56.0f, 4.0f)), (22.70f, new(172.0f, 58.0f, 22.0f)), (25.50f, new(160.0f, 57.0f, 40.0f)),
        (27.91f, new(150.0f, 53.0f, 50.0f)), (28.59f, new(142.0f, 42.5f, 50.1f)), (29.27f, new(134.0f, 32.1f, 50.2f)), (29.95f, new(125.9f, 21.7f, 50.3f)), (30.63f, new(116.6f, 12.4f, 50.4f)),
        (31.31f, new(105.0f, 6.4f, 50.5f)), (31.99f, new(92.0f, 5.4f, 50.5f)), (32.67f, new(78.8f, 5.2f, 50.5f)), (33.35f, new(65.7f, 6.2f, 50.5f)), (34.03f, new(52.6f, 7.2f, 50.5f)),
        (34.71f, new(39.7f, 8.3f, 52.3f)), (35.39f, new(31.7f, 9.2f, 62.0f)), (36.07f, new(30.7f, 9.6f, 75.1f)), (36.75f, new(33.7f, 9.7f, 87.7f)), (37.43f, new(44.8f, 9.2f, 93.8f)),
        (38.11f, new(57.7f, 8.0f, 92.2f)), (38.79f, new(65.3f, 4.8f, 82.6f)), (39.47f, new(66.1f, 2.5f, 71.8f)), (40.15f, new(65.8f, 2.7f, 58.7f)), (40.83f, new(67.1f, 5.2f, 45.9f)),
        (41.51f, new(68.0f, 7.4f, 33.0f)), (42.19f, new(66.8f, 8.9f, 20.0f)), (42.87f, new(61.5f, 9.0f, 8.0f)), (45.65f, new(59.0f, 9.5f, -5.0f)), (46.35f, new(58.0f, 9.5f, -21.0f)),
        (47.08f, new(62.4f, 11.4f, -38.1f)), (47.80f, new(73.0f, 12.9f, -51.5f)), (48.52f, new(90.5f, 13.0f, -54.1f)), (49.24f, new(107.9f, 12.7f, -52.2f)), (49.97f, new(119.5f, 11.6f, -39.2f)),
        (50.69f, new(125.7f, 11.1f, -22.6f)), (51.41f, new(128.0f, 13.6f, -5.2f)), (52.14f, new(128.0f, 17.7f, 12.2f)), (52.86f, new(123.3f, 23.8f, 27.9f)), (53.58f, new(111.9f, 31.5f, 36.6f)),
        (54.31f, new(98.3f, 40.0f, 38.0f)), (55.03f, new(86.7f, 48.5f, 28.3f)), (55.75f, new(81.6f, 55.3f, 12.8f)), (56.48f, new(86.2f, 62.7f, -2.3f)), (57.20f, new(98.0f, 69.0f, -14.0f)),
        (60.00f, new(138.0f, 84.0f, -14.0f)), (62.40f, new(172.0f, 90.0f, -11.0f)),
        (StopAt, Rest), (200f, Rest)
    };

    private sealed class Ring
    {
        internal Transform T = null!;
        internal Material Look = null!;
        internal float At, Hue, Wide;
        internal bool Passed;
    }

    private static Transform? _air, _veil;
    private static readonly List<Ring> Rings = new();
    private static readonly List<(Transform T, Vector3 Seat, float Pace)> Streaks = new();
    private static readonly List<(Transform T, float Turn)> Clouds = new();
    // The wind in each ear: the game's recording, which is faint, and under it a computed rush that carries it.
    private static readonly List<(AudioSource Source, float Side, float Loud)> Winds = new();
    private static Material? _streak, _cloud, _white;
    private static float _yaw, _pitch, _bank, _nextSpark;
    private static int _passed;

    /// <summary>Metres a second, from 0 (still) to 1 (as fast as it gets).</summary>
    internal static float Speed { get; private set; }
    /// <summary>How little the things on the table weigh, 0 to 1.</summary>
    internal static float Light { get; private set; }
    internal static float Bank => _bank;
    internal static float Pitch => _pitch;

    // -------------------------------------------------------------------------------------------------------------------
    // The way
    // -------------------------------------------------------------------------------------------------------------------

    private static Vector3 Along(float age)
    {
        int i = 0;
        while (i < Way.Length - 2 && age >= Way[i + 1].At) i++;
        var (p0, p1, p2, p3) = (Way[Math.Max(0, i - 1)], Way[i], Way[i + 1], Way[Math.Min(Way.Length - 1, i + 2)]);
        float span = p2.At - p1.At, t = Mathf.Clamp01((age - p1.At) / span);
        // The pace at a point is that between its neighbours; where the table rests before or after, it is none.
        if (p1.Place == p2.Place) return p1.Place;
        var m1 = i == 0 || p1.Place == p0.Place ? Vector3.zero : (p2.Place - p0.Place) / (p2.At - p0.At) * span;
        var m2 = p3.Place == p2.Place ? Vector3.zero : (p3.Place - p1.Place) / (p3.At - p1.At) * span;
        float t2 = t * t, t3 = t2 * t;
        return (2f * t3 - 3f * t2 + 1f) * p1.Place + (t3 - 2f * t2 + t) * m1 + (-2f * t3 + 3f * t2) * p2.Place + (t3 - t2) * m2;
    }

    // How far round the loop the table is, 0 to 360 degrees: it comes in and leaves at the pace of the way.
    private static float Round(float age)
    {
        float t = Mathf.Clamp01((age - LoopFrom) / (LoopTo - LoopFrom));
        return 360f * t - 26f * Mathf.Sin(t * Mathf.PI * 2f);
    }

    private static Vector3 Heading(float age)
    {
        var way = Vector3.ProjectOnPlane(Along(age + .55f) - Along(age - .15f), Vector3.up);
        return way.magnitude > .5f ? way.normalized : Vector3.zero;
    }

    internal static Vector3 Place(float age)
    {
        var at = Along(age);
        if (age <= LoopFrom || age >= LoopTo) return at;
        float round = Round(age) * Mathf.Deg2Rad;
        return at + Heading((LoopFrom + LoopTo) * .5f) * Mathf.Sin(round) * LoopHigh + Vector3.up * (1f - Mathf.Cos(round)) * LoopHigh;
    }

    /// <summary>Puts the table in its place, leaning into its turns, its nose along the way.</summary>
    internal static void Move(Transform table, float age, float dt)
    {
        var at = Along(age);
        var way = Along(age + .25f) - Along(age - .05f);
        var ahead = Heading(age);
        float still = 1f - Mathf.Clamp01((age - StopAt + .1f) / .3f), up = Mathf.Clamp01((age - Start) / 1f);
        float want = ahead != Vector3.zero && age > Start + .8f ? Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg : _yaw;
        float before = _yaw;
        _yaw = Mathf.LerpAngle(_yaw, want, Mathf.Clamp01(dt * 4.5f));
        float turned = dt > 0f ? Mathf.DeltaAngle(before, _yaw) / dt : 0f, tame = TripStage.Motion < 1f ? .3f : 1f;
        _bank = Mathf.Lerp(_bank, Mathf.Clamp(-turned * .55f, -48f, 48f) * still * tame, Mathf.Clamp01(dt * 4f));
        float slope = -Mathf.Atan2(way.y, Mathf.Max(new Vector2(way.x, way.z).magnitude, .30f * 14f)) * Mathf.Rad2Deg;
        // The nose goes a little less steep than the way, or the player would see nothing but sky.
        _pitch = Mathf.Lerp(_pitch, Mathf.Clamp(slope * .72f, -34f, 46f) * still * up * tame, Mathf.Clamp01(dt * 4f));
        float calm = Mathf.Clamp01((age - 17f) / 3f) * (1f - Speed * .8f);
        var turn = Quaternion.Euler(_pitch + 1.8f * Mathf.Sin(age * .8f) * calm, _yaw, _bank + 2f * Mathf.Sin(age * .63f) * calm);
        // Without strong camera movement the table keeps its level in the loop.
        if (age > LoopFrom && age < LoopTo && tame >= 1f) turn = Quaternion.AngleAxis(-Round(age), Vector3.Cross(Vector3.up, Heading((LoopFrom + LoopTo) * .5f))) * turn;
        table.SetPositionAndRotation(Place(age) + Vector3.up * .22f * Mathf.Sin(age * 1.1f) * calm, turn);
        float pace = (Place(age + .06f) - Place(age - .06f)).magnitude / .12f;
        Speed = Mathf.Lerp(Speed, Mathf.InverseLerp(4f, 34f, pace), Mathf.Clamp01(dt * 5f));
        float Window(float from, float to, float soft) => Mathf.SmoothStep(0f, 1f, (age - from) / soft) * (1f - Mathf.SmoothStep(0f, 1f, (age - to) / soft));
        Light = Mathf.Max(Window(Start + 2.3f * SupperSounds.Bar, Start + 5f * SupperSounds.Bar, .7f), Window(DiveAt, DiveAt + 1.9f, .4f), Window(LoopFrom + .8f, LoopTo - .7f, .4f), Window(CloudAt, GloryAt, .5f) * .6f);
    }

    /// <summary>Debug: the lean of a second without the way to it.</summary>
    internal static void Settle(float age)
    {
        var ahead = Heading(age);
        if (ahead != Vector3.zero && age > Start + .8f) _yaw = Mathf.Atan2(ahead.x, ahead.z) * Mathf.Rad2Deg;
        (_pitch, _bank) = (0f, 0f);
        foreach (var ring in Rings)
        {
            ring.Passed = ring.At < age;
            if (ring.T != null) ring.T.gameObject.SetActive(false);
        }
    }

    // -------------------------------------------------------------------------------------------------------------------
    // What flies past
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Build(Transform root, float yaw)
    {
        Clear();
        _yaw = yaw;
        _air = new GameObject("Ride").transform;
        _air.SetParent(root, false);
        var ring = VanceTripKit.Cached("supper-ring", RingPicture);
        foreach (int bar in new[] { 1, 6, 7, 9, 10, 11, 12, 13, 14, 19, 20, 21, 22, 26, 27, 28 })
        {
            float at = Start + bar * SupperSounds.Bar;
            var ahead = Place(at + .1f) - Place(at - .1f);
            if (ahead.sqrMagnitude < .001f) continue;
            float hue = bar * .13f;
            var look = new Material(TripStage.Air("supper-ring", ring, Color.white)) { name = "Based_Ring" };
            var t = TripStage.Quad(_air, "Ring", look);
            // Round the player's eyes, not round the table's middle.
            t.position = Place(at) + Vector3.up * 1.6f;
            t.rotation = Quaternion.LookRotation(ahead);
            t.gameObject.SetActive(false);
            Rings.Add(new Ring { T = t, Look = look, At = at, Hue = hue, Wide = Place(at).y < 14f ? 10.5f : 15f });
        }
        _streak = new Material(TripStage.Air("supper-streak", VanceTripKit.Cached("supper-streak", StreakPicture), Color.white)) { name = "Based_Streak" };
        var rng = new System.Random(17);
        float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();
        for (int i = 0; i < 46; i++)
        {
            float a = R(0f, Mathf.PI * 2f), far = R(2.6f, 9f);
            Streaks.Add((TripStage.Quad(_air, "Streak", _streak), new Vector3(Mathf.Cos(a) * far, Mathf.Sin(a) * far, R(0f, 60f)), R(1f, 1.7f)));
        }
        // The sea of clouds: thick where the table breaks through it, on the way up and in the fall.
        _cloud = new Material(TripStage.Air("supper-cloud", VanceTripKit.Cached("supper-cloud", CloudPicture), Color.white)) { name = "Based_Cloud", renderQueue = 3030 };
        var through = Place(CloudAt);
        for (int i = 0; i < 120; i++)
        {
            var middle = i % 3 == 0 ? through : Rest;
            float a = i * 2.39996f, far = 150f * Mathf.Sqrt((i + .5f) / 120f) * R(.8f, 1.2f);
            var cloud = TripStage.Quad(_air, "Cloud", _cloud);
            cloud.position = new Vector3(middle.x + Mathf.Cos(a) * far, R(CloudLow, CloudTop), middle.z + Mathf.Sin(a) * far);
            float wide = R(26f, 58f);
            cloud.localScale = new Vector3(wide, wide * R(.42f, .62f), 1f);
            Clouds.Add((cloud, R(-14f, 14f)));
        }
        _white = new Material(TripStage.Air("supper-veil", null, Color.white)) { name = "Based_Veil", renderQueue = 3990 };
        _veil = TripStage.Quad(_air, "Veil", _white);
        _veil.gameObject.SetActive(false);
        foreach (float ear in new[] { -.75f, .75f })
        {
            Wind(VanceTripKit.Play("Monotone_Wind_01", _air, null, 0f, true), ear, 1f);
            Wind(TripSounds.Play("airflow", _air, null, 0f, true), ear, .34f);
        }
    }

    private static void Wind(AudioSource? source, float ear, float loud)
    {
        if (source == null) return;
        source.dopplerLevel = 0f;
        source.panStereo = ear;
        // The two ears hear different places of the recording.
        if (ear > 0f) source.time = source.clip.length * .43f;
        Winds.Add((source, ear, loud));
    }

    internal static void Tick(float age, float dt, float fall)
    {
        if (_air == null) return;
        var camera = PlayerSingleton<PlayerCamera>.Instance.transform;
        var eye = camera.position;
        float gust = .85f + .15f * Mathf.PerlinNoise(age * 1.7f, 3f), blow = Mathf.Clamp01(Mathf.Max(Speed, fall)) * gust;
        // The ear that is turned to the wind hears more of it.
        var way = Place(age + .06f) - Place(age - .06f);
        float side = way.sqrMagnitude > .001f ? Vector3.Dot(way.normalized, camera.right) : 0f;
        foreach (var (source, ear, loud) in Winds)
        {
            if (source == null) continue;
            float sign = Mathf.Sign(ear);
            Runtime.GameSound.Drive(source, loud * blow * blow * (1f + .5f * side * sign));
            source.pitch = .75f + .75f * blow + .03f * sign;
        }
        Pass(age);
        Streak(eye, age, way, Mathf.Max(Speed, fall), fall);
        // Clouds that are not seen yet cost nothing.
        bool cloudy = age > DiveAt + 4f;
        foreach (var (cloud, turn) in Clouds)
        {
            if (cloud.gameObject.activeSelf != cloudy) cloud.gameObject.SetActive(cloudy);
            if (!cloudy) continue;
            var to = cloud.position - eye;
            if (to.sqrMagnitude > 1f) cloud.rotation = Quaternion.LookRotation(to) * Quaternion.Euler(0f, 0f, turn);
        }
        float seen = Mathf.Clamp01((age - DiveAt - 4f) / 4f), inside = Mathf.Clamp01(1f - Mathf.Abs(eye.y - (CloudLow + CloudTop) * .5f) / 8f) * seen;
        if (_cloud != null) _cloud.color = Color.Lerp(new Color(.74f, .70f, .95f), new Color(1f, .82f, .72f), .5f + .5f * Mathf.Sin(age * .4f)) with { a = .55f * seen };
        if (_veil == null || _white == null) return;
        if (_veil.gameObject.activeSelf != inside > .01f) _veil.gameObject.SetActive(inside > .01f);
        _white.color = new Color(.86f, .84f, .96f, inside * .82f);
        _veil.localScale = Vector3.one * 6f;
    }

    /// <summary>Once the camera is in its place of this frame: the white of the clouds stands right before it.</summary>
    internal static void Follow(Transform camera)
    {
        if (_veil != null) _veil.SetPositionAndRotation(camera.position + camera.forward * .6f, camera.rotation);
    }

    // The rings show up some bars before they are reached; the one flown through bursts.
    private static void Pass(float age)
    {
        foreach (var ring in Rings)
        {
            if (ring.T == null) continue;
            float left = ring.At - age;
            bool shown = left < 4.2f && left > -.45f;
            if (ring.T.gameObject.activeSelf != shown) ring.T.gameObject.SetActive(shown);
            if (!shown) continue;
            float near = Mathf.Clamp01((4.2f - left) / 1.2f), gone = Mathf.Clamp01(-left / .45f);
            var colour = Color.HSVToRGB(Mathf.Repeat(ring.Hue + age * .12f, 1f), .62f, 1f);
            ring.Look.color = colour with { a = near * (1f - gone) };
            ring.T.localScale = Vector3.one * ring.Wide * (Mathf.Lerp(.5f, 1f, Mathf.SmoothStep(0f, 1f, near)) + .04f * Mathf.Sin(age * 14f) + 1.1f * gone);
            ring.T.Rotate(0f, 0f, 70f * Time.deltaTime, Space.Self);
            if (left > 0f || ring.Passed) continue;
            ring.Passed = true;
            _passed++;
            SupperFx.Play("whoosh", null, .75f, .92f + .02f * (_passed % 8));
            BrewWork.Note(_passed % 14, .20f);
            VanceJuice.Punch(4.5f * TripStage.Motion);
            VanceJuice.Edge(colour, .34f, .5f);
            VanceJuice.Kick(-1.2f * TripStage.Motion, 0f, (_passed % 2 == 0 ? 1.6f : -1.6f) * TripStage.Motion);
        }
    }

    private static void Streak(Vector3 eye, float age, Vector3 way, float speed, float fall)
    {
        if (_streak == null) return;
        float shown = Mathf.Clamp01((speed - .22f) / .5f);
        _streak.color = new Color(1f, .97f, .92f, .42f * shown);
        var to = fall > .02f ? Vector3.down : way.sqrMagnitude > .0001f ? way.normalized : Vector3.forward;
        var turn = Quaternion.LookRotation(to, Mathf.Abs(to.y) > .95f ? Vector3.forward : Vector3.up);
        foreach (var (t, seat, pace) in Streaks)
        {
            if (t.gameObject.activeSelf != shown > .01f) t.gameObject.SetActive(shown > .01f);
            if (shown <= .01f) continue;
            // From far ahead past the eye and behind it, again and again.
            float along = 46f - Mathf.Repeat(seat.z + age * 62f * pace, 60f);
            var at = eye + turn * new Vector3(seat.x, seat.y, along);
            t.position = at;
            // A flat strip along the way, its face to the eye.
            t.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(at - eye, to) + to * .001f, to);
            t.localScale = new Vector3(.035f, 5f + 8f * speed, 1f);
        }
    }

    /// <summary>Sparks that the wind tears off the candles; they stay behind the table.</summary>
    internal static void Sparks(Transform table, float high)
    {
        if (Speed < .25f || Time.unscaledTime < _nextSpark) return;
        _nextSpark = Time.unscaledTime + .07f;
        var from = table.TransformPoint(new Vector3(0f, high + .55f, -1.55f + 1.55f * UnityEngine.Random.Range(0, 3)));
        VanceJuice.Spray(from, -table.forward * 9f * Speed + Vector3.up * .8f, 1.6f, 2, .014f, VanceTripKit.Glow("brew-spark", new Color(1f, .72f, .24f), 2.4f), -50f, .8f);
    }

    internal static void Clear()
    {
        foreach (var ring in Rings) if (ring.Look != null) Object.Destroy(ring.Look);
        foreach (var own in new[] { _streak, _cloud, _white }) if (own != null) Object.Destroy(own);
        if (_air != null) Object.Destroy(_air.gameObject);
        Rings.Clear();
        Streaks.Clear();
        Clouds.Clear();
        _air = _veil = null;
        _streak = _cloud = _white = null;
        Winds.Clear();
        _pitch = _bank = Speed = Light = 0f;
        _passed = 0;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Pictures
    // -------------------------------------------------------------------------------------------------------------------

    // A ring of flames whose tongues lick outwards.
    private static Texture2D RingPicture()
    {
        const int size = 256;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + .5f) / size * 2f - 1f, v = (y + .5f) / size * 2f - 1f, r = MathF.Sqrt(u * u + v * v), a = MathF.Atan2(v, u);
            float lick = .5f + .28f * MathF.Sin(a * 9f + 1.3f * MathF.Sin(a * 4f)) + .22f * MathF.Sin(a * 17f + 2f);
            const float hoop = .76f;
            float wide = r < hoop ? .055f : .055f + .16f * lick;
            float heat = Math.Clamp(1f - MathF.Abs(r - hoop) / wide, 0f, 1f), core = MathF.Exp(-MathF.Pow((r - hoop) / .022f, 2f));
            float white = MathF.Max(core, heat * heat * .55f);
            px[y * size + x] = new Color(1f, .55f + .45f * white, .45f + .55f * white, r > .995f ? 0f : MathF.Min(1f, heat * heat * .85f + core));
        }
        return VanceTripKit.Tex("supper-ring", size, size, px);
    }

    private static Texture2D StreakPicture()
    {
        const int w = 16, h = 128;
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float u = MathF.Abs((x + .5f) / w * 2f - 1f), v = (y + .5f) / h;
            px[y * w + x] = new Color(1f, 1f, 1f, MathF.Pow(1f - u, 2f) * MathF.Sin(v * MathF.PI));
        }
        return VanceTripKit.Tex("supper-streak", w, h, px);
    }

    // A heap of soft balls, flat below and lit from above.
    private static Texture2D CloudPicture()
    {
        const int w = 256, h = 128;
        var rng = new System.Random(9);
        var balls = new (float X, float Y, float R)[22];
        for (int i = 0; i < balls.Length; i++)
        {
            float x = .14f + .72f * (i + .5f) / balls.Length, top = MathF.Sin((x - .08f) / .84f * MathF.PI);
            balls[i] = (x * 2f, .30f + .34f * top * (float)rng.NextDouble(), .10f + .13f * top);
        }
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float u = (x + .5f) / h, v = (y + .5f) / h, thick = 0f, light = 0f;
            foreach (var (bx, by, br) in balls)
            {
                float d = ((u - bx) * (u - bx) + (v - by) * (v - by)) / (br * br);
                if (d >= 1f) continue;
                float part = (1f - d) * (1f - d);
                thick += part;
                light += part * Math.Clamp(.5f + (v - by) / br * .6f, 0f, 1f);
            }
            float shade = thick > 0f ? .62f + .38f * light / thick : .7f;
            px[y * w + x] = new Color(shade, shade, .5f + .5f * shade, Math.Clamp(thick * 1.1f, 0f, 1f));
        }
        return VanceTripKit.Tex("supper-cloud", w, h, px);
    }
}
