using Based.Content.MotelRoom;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.FX;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// Enlightenment, the trip of Daily Bread: four minutes for the eyes. The colours start to glow and the walls breathe under a
// tone that climbs for ever; black rye shoots out of the ground wherever the player looks and leans to them, and the sky is
// a church window; everybody wears a halo, turns the head at once and whispers the player's name, and the sun is an eye;
// a procession in hoods comes closer whenever nobody looks; Mr. Vance kneels down behind the roofs, as tall as a house. A
// blow ends it, and one candle burns on for a while.
//
// Everything is this peer's own picture. Two players on the same bread see the procession at the same place, because it
// follows the same one of them and stands still for the eyes of both.
internal static class BreadTrip
{
    internal const float RyeAt = 40f, HaloAt = 100f, HoodsAt = 150f, VanceAt = 200f, BlowAt = 230f, Length = 240f;
    internal const string LineHarvest = "Good harvest, Landlord.";

    private static bool _on, _blown;
    private static float _began, _dark = 1f;
    private static readonly HashSet<string> Fired = new();
    private static GameObject? _root;
    private static AudioSource? _tone, _choir;

    internal static bool Active => _on;
    internal static float Age => _on ? Time.time - _began : -1f;

    // -------------------------------------------------------------------------------------------------------------------
    // Begin and end
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Begin()
    {
        if (_on) return;
        Clear();
        _on = true;
        _blown = false;
        _dark = 1f;
        _began = Time.time;
        _root = new GameObject("Based_BreadTrip");
        TripSounds.Warm("endless", "bell");
        WarmWindow();
        _iris ??= System.Threading.Tasks.Task.Run(PaintEye);
        Mod.Log("Bread trip: it begins.");
    }

    internal static void End(string why)
    {
        if (!_on) return;
        _on = false;
        Mod.Log("Bread trip: over (" + why + ") after " + (Time.time - _began).ToString("0") + " s, " + _grown + " rye plants.");
        Clear();
    }

    /// <summary>Debug: puts the trip at a second; what comes before it counts as seen.</summary>
    internal static void Jump(float second)
    {
        if (!_on) Begin();
        _began = Time.time - second;
        Fired.Clear();
        if (second > VanceAt + 10f) Fired.Add("knees");
        if (second > BlowAt + 9f) Fired.Add("blow");
        Mod.Log("Bread trip: at second " + second.ToString("0") + ".");
    }

    private static void Clear()
    {
        foreach (var plant in Plants) if (plant.T != null) Object.Destroy(plant.T.gameObject);
        Plants.Clear();
        Hoods.Clear();
        Fired.Clear();
        if (_root != null) Object.Destroy(_root);
        _root = null;
        _tone = _choir = null;
        _dome = _eye = _pupil = _vance = _candle = null;
        _grown = 0;
        _turned = 0f;
        _from = Vector3.zero;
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

    internal static void Tick(float level, float flicker)
    {
        if (!_on || _root == null || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        float t = Age, dt = Time.deltaTime;
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform;
        Sound(t);
        if (!_blown)
        {
            Rye(eye, t, dt);
            Sky(eye, t);
            if (t > HaloAt) People(t, dt);
            if (t > HoodsAt) Procession(eye, t, dt);
            if (t > VanceAt) Vance(eye, t, dt);
            Steps(t);
            if (At(BlowAt, "blow")) Blow(eye);
        }
        else After(dt);
        Look(t, level, flicker);
    }

    private static void Look(float t, float level, float flicker)
    {
        float glow = Mathf.Clamp01(t / 30f), cold = Mathf.Clamp01((t - HoodsAt) / 12f), red = Mathf.Clamp01((t - VanceAt) / 8f);
        // Slow colours of glass wander over everything; in the procession they drain, and before Mr. Vance they burn.
        var glass = Color.HSVToRGB(Mathf.Repeat(t * .017f, 1f), Mathf.Lerp(.10f, .34f, Mathf.Clamp01((t - RyeAt) / 20f)), 1f) * 1.16f;
        var tint = Color.Lerp(new Color(1.08f, .90f, .66f), glass, Mathf.Clamp01((t - 12f) / 25f)) * flicker;
        tint = Color.Lerp(tint, new Color(.55f, .56f, .78f) * flicker, cold);
        tint = Color.Lerp(tint, new Color(1.20f, .66f, .50f), red);
        if (_blown) (glow, tint) = (0f, Color.white);
        float breath = Mathf.Sin(t * .85f);
        TripStage.Show(new TripStage.Picture
        {
            Tint = Color.Lerp(Color.white, tint, level) * _dark,
            Saturation = (_blown ? -100f * (1f - _dark) : Mathf.Lerp(Mathf.Lerp(0f, 55f, glow), -28f, cold)) * level,
            Split = (_blown ? 0f : .25f + .45f * glow) * level,
            Swim = (_blown ? 0f : Mathf.Lerp(.15f, 1.5f, glow) * (1f + .4f * breath)) * level,
            Ripple = 1f + .35f * glow,
            Fov = _blown ? 0f : breath * 3.5f * glow * level,
            Stretch = _blown ? 1f : 1f + .035f * Mathf.Sin(t * .85f + .6f) * glow * level,
            LeanX = _blown ? 0f : .03f * Mathf.Sin(t * .31f) * glow * level,
            LeanZ = _blown ? 0f : .03f * Mathf.Cos(t * .27f) * glow * level,
            Roll = _blown ? 0f : 1.4f * Mathf.Sin(t * .23f) * glow * level
        });
    }

    private static void Sound(float t)
    {
        if (_blown) return;
        if (_tone == null) _tone = TripSounds.Play("endless", _root!.transform, null, .4f, true);
        if (_tone != null) Runtime.GameSound.Drive(_tone, .30f * Mathf.Clamp01(t / 14f));
        if (t < RyeAt) return;
        if (_choir == null) _choir = VanceTripKit.Play("choir", _root!.transform, null, .5f, true);
        if (_choir == null) return;
        Runtime.GameSound.Drive(_choir, Mathf.Lerp(.12f, .62f, Mathf.Clamp01((t - RyeAt) / 90f)));
        // The voices sink when the hoods come.
        _choir.pitch = Mathf.MoveTowards(_choir.pitch, t > HoodsAt ? .74f : 1f, Time.deltaTime * .05f);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Black rye
    // -------------------------------------------------------------------------------------------------------------------

    private sealed class Plant
    {
        internal Transform T = null!;
        internal Vector3 At;
        internal Quaternion Stand;
        internal float Born, Size, Seed;
    }

    private const int MostPlants = 64;
    private static readonly List<Plant> Plants = new();
    private static float _nextPlant, _nextCrack;
    private static int _grown;

    private static void Rye(Transform eye, float t, float dt)
    {
        if (t > RyeAt && Time.time >= _nextPlant)
        {
            _nextPlant = Time.time + Mathf.Lerp(.35f, .10f, Mathf.Clamp01((t - RyeAt) / 25f));
            var way = Quaternion.AngleAxis(UnityEngine.Random.Range(-26f, 26f), Vector3.up) * eye.forward;
            way = Quaternion.AngleAxis(UnityEngine.Random.Range(-4f, 24f), eye.right) * way;
            if (Physics.Raycast(eye.position, way, out RaycastHit hit, 24f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.distance > 1.6f
                && hit.collider.GetComponentInParent<Il2CppScheduleOne.NPCs.NPC>() == null && hit.collider.GetComponentInParent<Player>() == null
                && Plants.All(p => (p.At - hit.point).sqrMagnitude > .16f)) Shoot(hit);
        }
        foreach (var plant in Plants)
        {
            if (plant.T == null) continue;
            float age = Time.time - plant.Born;
            // Out of the ground with a snap, over the full size and back.
            float grow = age < .16f ? Mathf.Lerp(0f, 1.35f, age / .16f) : 1f + .35f * Mathf.Exp(-(age - .16f) * 5f) * Mathf.Cos((age - .16f) * 17f);
            var to = Vector3.ProjectOnPlane(eye.position - plant.At, plant.Stand * Vector3.up);
            float near = Mathf.Clamp01(1.2f - to.magnitude / 9f);
            var lean = to.sqrMagnitude > .01f ? Quaternion.AngleAxis((10f + 34f * near) * Mathf.Clamp01(age) + 4f * Mathf.Sin(Time.time * 1.9f + plant.Seed), Vector3.Cross(plant.Stand * Vector3.up, to.normalized)) : Quaternion.identity;
            plant.T.rotation = lean * plant.Stand;
            plant.T.localScale = new Vector3(plant.Size * Mathf.Min(1f, grow), plant.Size * grow, plant.Size * Mathf.Min(1f, grow));
        }
    }

    // The rye of the vision is as black as its name, stalks and all, with a dull shine.
    internal static void Blacken(GameObject plant)
    {
        var black = VanceTripKit.Mat("trip-rye", new Color(.060f, .040f, .075f), .55f);
        foreach (var renderer in plant.GetComponentsInChildren<MeshRenderer>(true))
        {
            var worn = new Material[renderer.sharedMaterials.Length];
            for (int i = 0; i < worn.Length; i++) worn[i] = black;
            renderer.sharedMaterials = worn;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    private static void Shoot(RaycastHit hit)
    {
        Plant plant;
        var stand = Quaternion.FromToRotation(Vector3.up, hit.normal) * Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
        if (Plants.Count >= MostPlants)
        {
            plant = Plants[0];
            Plants.RemoveAt(0);
        }
        else
        {
            var drawn = BreadModels.Put(Plants.Count % 3 == 0 ? "rye-11" : "rye-12", _root!.transform, Vector3.zero, Quaternion.identity, 1f);
            if (drawn == null) return;
            Blacken(drawn);
            plant = new Plant { T = drawn.transform };
        }
        if (plant.T == null) return;
        (plant.At, plant.Stand, plant.Born, plant.Size, plant.Seed) = (hit.point, stand, Time.time, UnityEngine.Random.Range(1.5f, 2.3f) + hit.distance * .09f, UnityEngine.Random.value * 9f);
        plant.T.position = hit.point - hit.normal * .02f;
        plant.T.localScale = Vector3.zero;
        Plants.Add(plant);
        _grown++;
        if (hit.distance < 9f) VanceJuice.Spray(hit.point, hit.normal * 2.2f, 1f, 3, .035f, VanceTripKit.Mat("trip-crumb", new Color(.10f, .09f, .10f), .1f), hit.point.y, 1.4f);
        if (Time.time < _nextCrack) return;
        _nextCrack = Time.time + .22f;
        VanceJuice.Sound(hit.point, .35f, VanceSounds.Kind.Crack, UnityEngine.Random.Range(.8f, 1.5f));
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The sky
    // -------------------------------------------------------------------------------------------------------------------

    private static System.Threading.Tasks.Task<Color32[]>? _window;
    private static System.Threading.Tasks.Task<(Color32[] White, Color32[] Iris)>? _iris;
    private static Texture2D? _windowPicture, _eyePicture, _irisPicture;
    private static Transform? _dome, _eye, _pupil;
    private static Vector3 _eyeWay, _gaze;
    private static float _blink;

    private static void Sky(Transform eye, float t)
    {
        if (t < RyeAt) return;
        float far = Mathf.Min(PlayerSingleton<PlayerCamera>.Instance.Camera.farClipPlane * .9f, 900f);
        if (_dome == null) Dome(_root!.transform);
        TurnDome(eye.position, t, Mathf.Clamp01((t - RyeAt) / 9f) * (1f - .35f * Mathf.Clamp01((t - HoodsAt) / 10f)));
        if (t < HaloAt - 6f) return;
        if (_eye == null)
        {
            if (_eyePicture == null || _irisPicture == null)
            {
                var both = _iris!.GetAwaiter().GetResult();
                _eyePicture = VanceTripKit.Tex("trip-eye", EyeSize, EyeSize, both.White);
                _irisPicture = VanceTripKit.Tex("trip-iris", EyeSize, EyeSize, both.Iris);
            }
            var white = TripStage.Air("sun-eye", _eyePicture, Color.white);
            white.renderQueue = 3010;
            var iris = TripStage.Air("sun-iris", _irisPicture, Color.white);
            iris.renderQueue = 3011;
            _eye = TripStage.Quad(_root!.transform, "Sun", white);
            _pupil = TripStage.Quad(_root.transform, "Iris", iris);
            _eyeWay = SunWay(eye);
        }
        var place = eye.position + _eyeWay * far * .8f;
        float wide = far * .34f, open = Mathf.SmoothStep(0f, 1f, (t - HaloAt + 6f) / 4f);
        // It blinks, slowly, and its look goes where the player's goes.
        if (Time.time > _blink) _blink = Time.time + UnityEngine.Random.Range(5f, 11f);
        float shut = _blink - Time.time;
        open *= shut < .5f ? Mathf.Abs(shut - .25f) / .25f : 1f;
        var turn = Quaternion.LookRotation(_eyeWay, Vector3.up);
        _eye.SetPositionAndRotation(place, turn);
        _eye.localScale = new Vector3(wide, wide * .56f * Mathf.Max(.02f, open), 1f);
        var side = Quaternion.Inverse(turn) * eye.forward;
        _gaze = Vector3.Lerp(_gaze, new Vector3(Mathf.Clamp(side.x, -.8f, .8f) * .16f, Mathf.Clamp(side.y, -.6f, .6f) * .10f, 0f), Time.deltaTime * 2.5f);
        _pupil!.SetPositionAndRotation(place + turn * _gaze * wide, turn);
        float iriSize = wide * .33f * (1f + .06f * Mathf.Sin(t * 1.7f));
        _pupil.localScale = new Vector3(iriSize, iriSize * Mathf.Clamp01(open * 1.3f), 1f);
    }

    internal static void WarmWindow() => _window ??= System.Threading.Tasks.Task.Run(PaintWindow);

    /// <summary>The sky as a church window over the whole town; the Last Supper flies under the same one.</summary>
    internal static void Dome(Transform parent)
    {
        WarmWindow();
        if (_windowPicture == null) _windowPicture = VanceTripKit.Tex("trip-window", WindowSize, WindowSize, _window!.GetAwaiter().GetResult());
        var go = new GameObject("Window");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = DomeMesh();
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = TripStage.Air("window", _windowPicture, Color.white);
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _dome = go.transform;
    }

    internal static void TurnDome(Vector3 eye, float t, float shown)
    {
        if (_dome == null) return;
        float far = Mathf.Min(PlayerSingleton<PlayerCamera>.Instance.Camera.farClipPlane * .9f, 900f);
        _dome.position = eye - Vector3.up * far * .06f;
        _dome.localScale = Vector3.one * far;
        _dome.rotation = Quaternion.Euler(0f, t * 1.1f, 0f);
        TripStage.Air("window", _windowPicture, Color.white).color = new Color(1f, 1f, 1f, shown);
    }

    internal static void CloseDome() => _dome = null;

    private static Vector3 SunWay(Transform eye)
    {
        var sun = Singleton<EnvironmentFX>.InstanceExists ? Singleton<EnvironmentFX>.Instance.SunLight : null;
        var way = sun != null ? -sun.transform.forward : Vector3.zero;
        if (way.y is > .22f and < .8f) return way.normalized;
        // At night, and at noon right over the head, it opens above the roofs before the player.
        return (Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized + Vector3.up * .52f).normalized;
    }

    private static Mesh? _domeMesh;

    private static Mesh DomeMesh()
    {
        if (_domeMesh != null) return _domeMesh;
        // From the zenith to well under the horizon: from the flying table one looks down past the edge of the land.
        const int rings = 18, round = 40;
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int r = 0; r <= rings; r++)
            for (int s = 0; s <= round; s++)
            {
                float down = r / (float)rings * Mathf.PI * .64f, a = s / (float)round * Mathf.PI * 2f, out_ = r / (float)rings * .5f;
                verts.Add(new Vector3(Mathf.Sin(down) * Mathf.Cos(a), Mathf.Cos(down), Mathf.Sin(down) * Mathf.Sin(a)));
                uvs.Add(new Vector2(.5f + out_ * Mathf.Cos(a), .5f + out_ * Mathf.Sin(a)));
                if (r == rings || s == round) continue;
                int i = r * (round + 1) + s, j = i + round + 1;
                tris.AddRange(new[] { i, i + 1, j, j, i + 1, j + 1 });
            }
        _domeMesh = new Mesh { name = "Based_TripDome" };
        _domeMesh.SetVertices(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(verts.ToArray()));
        _domeMesh.SetUVs(0, new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector2>(uvs.ToArray()));
        _domeMesh.SetTriangles(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(tris.ToArray()), 0);
        _domeMesh.RecalculateBounds();
        _domeMesh.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return _domeMesh;
    }

    private const int WindowSize = 2048, EyeSize = 512;

    private static uint Hash(int a, int b)
    {
        unchecked
        {
            uint h = (uint)(a * 73856093) ^ (uint)(b * 19349663) ^ 0x9E3779B9u;
            h ^= h >> 13;
            h *= 0x5bd1e995u;
            return h ^ (h >> 15);
        }
    }

    // A rose window: rings of petals and round panes in lead, jewel colours that are never the same twice, a cross in the
    // middle that stands on its head. Its rim lies under the horizon.
    private static Color32[] PaintWindow()
    {
        float[] ring = { 0f, .10f, .27f, .47f, .69f, .97f };
        int[] parts = { 1, 8, 12, 16, 24 };
        (float R, float G, float B)[] glass = { (.86f, .07f, .10f), (.10f, .22f, .92f), (1f, .66f, .08f), (.06f, .62f, .30f), (.52f, .10f, .80f), (.95f, .30f, .06f), (.05f, .62f, .82f) };
        var px = new Color32[WindowSize * WindowSize];
        for (int y = 0; y < WindowSize; y++)
        for (int x = 0; x < WindowSize; x++)
        {
            float u = (x + .5f) / WindowSize * 2f - 1f, v = (y + .5f) / WindowSize * 2f - 1f;
            float r = MathF.Sqrt(u * u + v * v);
            if (r >= 1f) { px[y * WindowSize + x] = new Color32(0, 0, 0, 0); continue; }
            int k = 0;
            while (k < 4 && r > ring[k + 1]) k++;
            float a = MathF.Atan2(v, u) / (MathF.PI * 2f) + .5f + (k % 2) * .5f / parts[k];
            float cell = a * parts[k];
            int n = (int)MathF.Floor(cell);
            float along = cell - n - .5f, up = (r - ring[k]) / (ring[k + 1] - ring[k]);
            float widthHere = r * MathF.PI * 2f / parts[k], tall = ring[k + 1] - ring[k];
            float lead = TripMath.Min(MathF.Abs(MathF.Abs(along) - .5f) * widthHere, TripMath.Min(up, 1f - up) * tall);
            int pane = 0;
            if (k > 0)
            {
                // A pointed petal in each part and a round pane in the wide rings.
                float half = .40f * MathF.Sqrt(TripMath.Max(0f, 1f - MathF.Pow(MathF.Abs(up * 2f - .8f) / 1.25f, 2.2f)));
                float petal = (half - MathF.Abs(along)) * widthHere;
                lead = TripMath.Min(lead, MathF.Abs(petal));
                pane = petal > 0f ? 1 : 0;
                if (k >= 3)
                {
                    float round = MathF.Sqrt(along * widthHere * along * widthHere + (up - .44f) * tall * (up - .44f) * tall) - .038f;
                    lead = TripMath.Min(lead, MathF.Abs(round));
                    if (round < 0f) pane = 2;
                    if (pane == 1) { lead = TripMath.Min(lead, MathF.Abs(along) * widthHere + (MathF.Abs(up - .44f) < .2f ? 1f : 0f)); pane = along < 0f ? 1 : 3; }
                }
            }
            var c = glass[(int)(Hash(k * 41 + pane, pane == 0 || k < 3 ? n % 2 : n % 4) % (uint)glass.Length)];
            float grain = .74f + .26f * MathF.Sin(u * 61f + 3f * MathF.Sin(v * 23f)) * MathF.Sin(v * 57f + 2f * MathF.Sin(u * 31f)) + .16f * ((Hash(x / 5, y / 5) & 255) / 255f - .5f);
            if (k == 0)
            {
                c = (1f, .82f, .42f);
                if (MathF.Abs(u) < .011f && MathF.Abs(v) < .075f || MathF.Abs(v + .03f) < .011f && MathF.Abs(u) < .042f) c = (.04f, .01f, .02f);
            }
            float line = TripMath.Clamp01((lead - .0032f) / .0028f);
            float thin = TripMath.Clamp01((1f - r) / .05f);
            px[y * WindowSize + x] = new Color32((byte)(255 * TripMath.Clamp01(c.R * grain * line)), (byte)(255 * TripMath.Clamp01(c.G * grain * line)), (byte)(255 * TripMath.Clamp01(c.B * grain * line)), (byte)(255 * thin * TripMath.Lerp(1f, .88f, line)));
        }
        return px;
    }

    // The white of an eye with its veins, and the iris that wanders over it.
    private static (Color32[] White, Color32[] Iris) PaintEye()
    {
        var white = new Color32[EyeSize * EyeSize];
        var ring = new Color32[EyeSize * EyeSize];
        for (int n = 0; n < EyeSize * EyeSize * 2; n++)
        {
            bool iris = n >= EyeSize * EyeSize;
            var px = iris ? ring : white;
            int x = n % EyeSize, y = n / EyeSize % EyeSize;
            float u = (x + .5f) / EyeSize * 2f - 1f, v = (y + .5f) / EyeSize * 2f - 1f;
            if (!iris)
            {
                float lid = 1f - MathF.Pow(MathF.Abs(u), 1.9f), edge = lid - MathF.Abs(v);
                if (edge <= 0f) { px[y * EyeSize + x] = new Color32(0, 0, 0, 0); continue; }
                float vein = MathF.Abs(MathF.Sin(MathF.Atan2(v, u) * 11f + 3f * MathF.Sin(u * 7f + v * 5f) + u * 9f)), out_ = MathF.Sqrt(u * u + v * v);
                float red = TripMath.Clamp01(1f - vein * 7f) * TripMath.Clamp01(out_ * 1.7f - .45f);
                float rim = TripMath.Clamp01(edge * 9f);
                px[y * EyeSize + x] = new Color32((byte)(255 * TripMath.Lerp(.55f, 1f, rim)), (byte)(255 * TripMath.Lerp(.10f, TripMath.Lerp(.90f, .16f, red), rim)), (byte)(255 * TripMath.Lerp(.02f, TripMath.Lerp(.64f, .06f, red), rim)), (byte)(255 * TripMath.Clamp01(edge * 26f)));
                continue;
            }
            float r = MathF.Sqrt(u * u + v * v), a = MathF.Atan2(v, u);
            if (r >= 1f) { px[y * EyeSize + x] = new Color32(0, 0, 0, 0); continue; }
            float ray = .62f + .38f * MathF.Sin(a * 37f + 5f * MathF.Sin(a * 9f)) * TripMath.Clamp01(r * 1.4f);
            float dark = TripMath.Clamp01((r - .40f) / .05f) * TripMath.Clamp01((1f - r) / .16f);
            px[y * EyeSize + x] = new Color32((byte)(255 * dark * ray), (byte)(255 * dark * ray * TripMath.Lerp(.80f, .26f, r)), (byte)(20 * dark), (byte)(255 * TripMath.Clamp01((1f - r) * 30f)));
        }
        return (white, ring);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The people
    // -------------------------------------------------------------------------------------------------------------------

    private static float _turned, _nextName;

    private static void People(float t, float dt)
    {
        if (At(HaloAt, "halo"))
        {
            VanceJuice.Sound(null, .8f, "horror tremolo");
            VanceJuice.Kick(0f, 0f, 2.5f);
        }
        _turned = Mathf.MoveTowards(_turned, 1f, dt / .35f);
        foreach (var being in TripStage.People(34f))
        {
            being.Weight = Mathf.MoveTowards(being.Weight, being.Near ? _turned : 0f, dt / .35f);
            if (being.Worn == null && being.Near)
            {
                var gold = TripStage.Air("halo", VanceTripKit.Cached("trip-halo", HaloPicture), new Color(1f, .84f, .36f));
                gold.renderQueue = 3005;
                being.Worn = TripStage.Quad(_root!.transform, "Halo", gold);
            }
            if (being.Worn == null) continue;
            var over = being.Head!.position + Vector3.up * (.40f + .02f * Mathf.Sin(Time.time * 1.6f + being.Seed));
            var away = over - VanceJuice.Eye;
            being.Worn.SetPositionAndRotation(over, Quaternion.LookRotation(away.sqrMagnitude > .01f ? away : Vector3.forward) * Quaternion.Euler(62f, 0f, 0f));
            being.Worn.localScale = Vector3.one * .62f * being.Weight;
        }
        if (Time.time < _nextName) return;
        _nextName = Time.time + UnityEngine.Random.Range(3.5f, 7f);
        var near = TripStage.People(34f).Where(b => b.Near && (b.Npc.transform.position - VanceJuice.Eye).sqrMagnitude < 15f * 15f).ToArray();
        string name = Player.Local != null ? Player.Local.PlayerName : "";
        if (near.Length == 0 || name.Length == 0) return;
        var who = near[UnityEngine.Random.Range(0, near.Length)];
        who.Npc.DialogueHandler.ShowWorldspaceDialogue("<i>" + name + "...</i>", 2.6f);
        VanceJuice.Sound(who.Head!.position, .55f, VanceSounds.Kind.Breath, 1.4f);
    }

    internal static Texture2D HaloPicture() => VanceTripKit.Tex("trip-halo", 128, 128, Ring(128));

    private static Color32[] Ring(int size)
    {
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + .5f) / size * 2f - 1f, v = (y + .5f) / size * 2f - 1f, r = MathF.Sqrt(u * u + v * v);
            float ring = TripMath.Clamp01(1f - MathF.Abs(r - .74f) / .09f), glow = TripMath.Clamp01(1f - MathF.Abs(r - .74f) / .25f);
            px[y * size + x] = new Color32(255, 255, (byte)(255 * (.7f + .3f * ring)), (byte)(255 * TripMath.Clamp01(ring * 1.6f + glow * glow * .4f)));
        }
        return px;
    }

    /// <summary>After the animator: every head near the player looks at them.</summary>
    internal static void LateTick()
    {
        if (!_on || _blown || _turned <= 0f) return;
        foreach (var being in TripStage.People(34f))
        {
            if (being.Weight <= 0f || being.Npc.Avatar.Ragdolled) continue;
            Face(being, VanceJuice.Eye, being.Weight);
        }
    }

    internal static void Face(TripStage.Being being, Vector3 at, float weight)
    {
        var ahead = being.Npc.Avatar.transform.forward;
        var to = at - being.Head!.position;
        if (to.sqrMagnitude < .04f) return;
        var turn = Quaternion.LookRotation(to) * Quaternion.Inverse(Quaternion.LookRotation(ahead));
        turn.ToAngleAxis(out float angle, out var axis);
        if (angle > 180f) angle -= 360f;
        being.Head.rotation = Quaternion.AngleAxis(Mathf.Clamp(angle, -150f, 150f) * weight, axis) * being.Head.rotation;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The procession
    // -------------------------------------------------------------------------------------------------------------------

    private sealed class Hood
    {
        internal Transform T = null!;
        internal Transform? Flame;
        internal int Row, Side;
        internal float Bow;
    }

    private const int HoodCount = 10;
    private static readonly List<Hood> Hoods = new();
    private static float _nextHood, _nextStep;
    private static Vector3 _from;
    private static bool _close;

    // The one the procession is after, and everybody whose look stops it.
    private static (Vector3 Target, List<(Vector3 At, Vector3 Way)> Eyes) Watched(Transform eye)
    {
        var eyes = new List<(Vector3, Vector3)> { (eye.position, eye.forward) };
        var target = eye.position;
        string first = Player.Local != null ? Player.Local.PlayerCode ?? "" : "";
        foreach (var other in TripBodies.OnBread())
        {
            var place = other.transform.position;
            if ((place - eye.position).sqrMagnitude > 45f * 45f) continue;
            eyes.Add((other.CameraPosition, other.CameraRotation * Vector3.forward));
            if (string.CompareOrdinal(other.PlayerCode ?? "", first) >= 0) continue;
            first = other.PlayerCode ?? "";
            target = other.CameraPosition;
        }
        return (target, eyes);
    }

    private static void Procession(Transform eye, float t, float dt)
    {
        var (target, eyes) = Watched(eye);
        if (At(HoodsAt, "hoods"))
        {
            // They come from the same side for everybody who shares the bread.
            _from = Quaternion.Euler(0f, VanceStory.Day * 73f % 360f, 0f) * Vector3.forward;
            _close = false;
            VanceJuice.Sound(null, .6f, VanceSounds.Kind.Rise, .6f);
        }
        if (Hoods.Count < HoodCount && Time.time >= _nextHood && _from.sqrMagnitude > .1f)
        {
            _nextHood = Time.time + .22f;
            int n = Hoods.Count;
            var place = Place(target, _from, 27f + n / 2 * 1.7f, n % 2 == 0 ? -1 : 1);
            var robed = VanceTripFigures.Robed(null, _root!.transform, place, 0f, "Hood " + n, false, 1.06f);
            var flame = TripStage.Quad(_root.transform, "Flame", VanceTripKit.Glow("offering-flame-glow", new Color(1f, .66f, .30f), 2.4f, VanceTripKit.Cached("offering-flame", BarnOfferingTrip.FlamePicture)));
            if (n is 0 or 5) VanceTripKit.Lamp(flame, "Light", Vector3.zero, new Color(1f, .62f, .30f), 7f, 2f);
            Hoods.Add(new Hood { T = robed.transform, Flame = flame, Row = n / 2, Side = n % 2 == 0 ? -1 : 1 });
        }
        bool moved = false;
        float nearest = 99f;
        foreach (var hood in Hoods)
        {
            if (hood.T == null) continue;
            var at = hood.T.position;
            var to = Vector3.ProjectOnPlane(target - at, Vector3.up);
            nearest = Mathf.Min(nearest, to.magnitude);
            bool seen = eyes.Any(e => Seen(e.At, e.Way, at + Vector3.up * 1.4f));
            if (!seen)
            {
                if (to.magnitude > 44f) at = Place(target, -to.normalized, 24f + hood.Row * 1.7f, hood.Side);
                else
                {
                    float stop = 2.3f + hood.Row * 1.35f;
                    float left = to.magnitude - stop;
                    if (left > .05f)
                    {
                        // Two rows that close in; between houses they go through the walls, they are not from here.
                        var side = Vector3.Cross(Vector3.up, to.normalized) * hood.Side * .85f;
                        var goal = target - to.normalized * stop + side;
                        goal.y = at.y;
                        at = Vector3.MoveTowards(at, goal, Mathf.Min(left, 5.2f * dt));
                        moved = true;
                    }
                }
                if (TripStage.Ground(new Vector3(at.x, target.y - .4f, at.z), 1.2f, 6f, out var floor)) at.y = Mathf.MoveTowards(at.y, floor.y, 8f * dt);
                hood.T.SetPositionAndRotation(at, Quaternion.LookRotation(to.sqrMagnitude > .01f ? to : Vector3.forward));
            }
            hood.Bow = Mathf.MoveTowards(hood.Bow, to.magnitude < 3f + hood.Row * 1.35f ? 1f : 0f, dt / (seen ? 1.4f : .3f));
            hood.T.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(hood.T.forward, Vector3.up)) * Quaternion.Euler(hood.Bow * 15f, 0f, 0f);
            if (hood.Flame == null) continue;
            var hand = hood.T.TransformPoint(new Vector3(0f, 1.30f, .30f));
            float tall = .17f * (.8f + .4f * Mathf.PerlinNoise(Time.time * 8f, hood.Row * 3f + hood.Side));
            var away = Vector3.ProjectOnPlane(hand - eye.position, Vector3.up);
            hood.Flame.SetPositionAndRotation(hand + Vector3.up * tall * .5f, away.sqrMagnitude > .01f ? Quaternion.LookRotation(away) : Quaternion.identity);
            hood.Flame.localScale = new Vector3(.075f, tall, 1f);
        }
        if (moved && Time.time >= _nextStep && Hoods.Count > 0)
        {
            _nextStep = Time.time + .34f;
            VanceJuice.Sound(Hoods[UnityEngine.Random.Range(0, Hoods.Count)].T.position, .5f, VanceSounds.Kind.Scrape, UnityEngine.Random.Range(.9f, 1.3f));
        }
        if (_close || nearest > 3.4f) return;
        _close = true;
        VanceJuice.Sound(null, .8f, VanceSounds.Kind.Breath, .7f);
        VanceJuice.Shake(.2f);
    }

    private static bool Seen(Vector3 from, Vector3 way, Vector3 at) => Vector3.Angle(way, at - from) < 56f;

    private static Vector3 Place(Vector3 target, Vector3 way, float far, int side)
    {
        var at = target + way * far + Vector3.Cross(Vector3.up, way) * side * .85f;
        return TripStage.Ground(at, 1.2f, 8f, out var floor) ? floor : new Vector3(at.x, target.y - 1.65f, at.z);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Mr. Vance behind the roofs
    // -------------------------------------------------------------------------------------------------------------------

    private const float VanceScale = 17f;
    private static Transform? _vance;
    private static Vector3 _vanceAt;

    private static void Vance(Transform eye, float t, float dt)
    {
        if (At(VanceAt, "vance"))
        {
            var way = Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized;
            _vanceAt = eye.position + way * 58f - Vector3.up * 1.65f;
            MotelVanceModel.WithStandingPose(() => _vance = VanceTripFigures.Standing(MotelVance.Native?.Avatar, _root!.transform, Vector3.zero, 0f, "Vance", VanceScale)?.transform);
            if (_vance == null) Mod.Warn("Bread trip: Mr. Vance has no body to copy; nobody kneels behind the roofs.");
            else
            {
                var red = VanceTripKit.Glow("trip-vance-eye", new Color(1f, .30f, .08f), 5f);
                foreach (float x in new[] { -.034f, .034f })
                {
                    var pupil = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    Object.Destroy(pupil.GetComponent<Collider>());
                    pupil.name = "Eye";
                    pupil.transform.SetParent(_vance, false);
                    pupil.transform.localPosition = new Vector3(x, 1.70f, .108f);
                    pupil.transform.localScale = Vector3.one * .020f;
                    pupil.GetComponent<MeshRenderer>().sharedMaterial = red;
                }
                var lamp = VanceTripKit.Lamp(_vance, "Glow", new Vector3(0f, 1.35f, .9f), new Color(1f, .50f, .26f), 34f, 7f);
                lamp.shadows = LightShadows.None;
            }
            VanceJuice.Sound(null, 1f, VanceSounds.Kind.Boom, .45f);
            VanceJuice.Shake(.8f);
        }
        float age = t - VanceAt;
        if (_vance != null)
        {
            // He rises behind the houses, then sinks on his knees and bends down over the player.
            float up = Mathf.SmoothStep(0f, 1f, age / 5f), kneel = Mathf.SmoothStep(0f, 1f, (age - 6f) / 4f);
            var to = Vector3.ProjectOnPlane(eye.position - _vanceAt, Vector3.up);
            float high = Mathf.Lerp(-1.9f, 0f, up) - .46f * kneel;
            _vance.position = _vanceAt + Vector3.up * high * VanceScale;
            _vance.rotation = Quaternion.LookRotation(to) * Quaternion.Euler(20f * kneel + 1.2f * Mathf.Sin(age * .9f), 0f, 1.5f * Mathf.Sin(age * .6f));
        }
        if (age < 11f && Time.time >= _nextStep)
        {
            _nextStep = Time.time + .5f;
            VanceJuice.Shake(.30f);
        }
        if (At(VanceAt + 9.6f, "knees"))
        {
            VanceJuice.Sound(null, 1f, VanceSounds.Kind.Boom, .6f);
            VanceJuice.Shake(1f);
            VanceJuice.Kick(3f);
        }
        if (At(VanceAt + 13f, "harvest"))
        {
            VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(LineHarvest), 5f);
            VanceJuice.Sound(null, .9f, VanceSounds.Kind.Rise, .4f);
        }
        if (age > 13f && age < 19f) VanceJuice.Shake(.012f);
        if (At(VanceAt + 25f, "breath")) VanceJuice.Sound(null, 1f, VanceSounds.Kind.Gasp, .5f);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The blow and the candle
    // -------------------------------------------------------------------------------------------------------------------

    private static Transform? _candle;
    private static Light? _candleLight;
    private static Transform? _candleFlame;
    private static Material? _candleGlow;
    private static float _blowAt;

    private static void Blow(Transform eye)
    {
        _blown = true;
        _blowAt = Time.time;
        VanceTripUi.ClearLines();
        VanceJuice.Sound(null, 1f, VanceSounds.Kind.Thud, .5f);
        VanceJuice.Kick(9f, 0f, 5f);
        // Everything is gone at once.
        foreach (var plant in Plants) if (plant.T != null) Object.Destroy(plant.T.gameObject);
        Plants.Clear();
        Hoods.Clear();
        TripStage.LetPeopleGo();
        for (int i = _root!.transform.childCount - 1; i >= 0; i--) Object.Destroy(_root.transform.GetChild(i).gameObject);
        _tone = _choir = null;
        _dome = _eye = _pupil = _vance = null;
        var at = eye.position + Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized * 3.4f;
        if (TripStage.Ground(at, .2f, 3f, out var floor)) at = floor;
        else at.y -= 1.65f;
        var holder = new GameObject("Candle").transform;
        holder.SetParent(_root.transform, false);
        holder.position = at;
        BreadModels.Put("candlestand", holder, Vector3.zero, Quaternion.identity, 1f);
        _candleGlow = new Material(VanceTripKit.Glow("offering-flame-glow", new Color(1f, .66f, .30f), 2.4f, VanceTripKit.Cached("offering-flame", BarnOfferingTrip.FlamePicture)));
        _candleFlame = TripStage.Quad(holder, "Flame", _candleGlow);
        _candleFlame.localPosition = BarnDecor.Tips.OrderByDescending(tip => tip.y).First() + Vector3.up * .05f;
        _candleLight = VanceTripKit.Lamp(holder, "Light", _candleFlame.localPosition + Vector3.up * .12f, new Color(1f, .70f, .38f), 5f, 1.6f);
        _candle = holder;
        Mod.Log("Bread trip: the blow.");
    }

    private static void After(float dt)
    {
        float age = Time.time - _blowAt;
        _dark = age < .15f ? Mathf.Lerp(1f, .03f, age / .15f) : age < 1.6f ? .03f : Mathf.Clamp01(.03f + (age - 1.6f) / 6f);
        if (_candle == null) return;
        // The picture is dark by a filter over everything; the candle burns against it.
        float flutter = (.7f + .5f * Mathf.PerlinNoise(Time.time * 3f, 2f)) * (age > 8f ? .5f : 1f), against = 1f / Mathf.Max(_dark, .035f);
        if (_candleLight != null) _candleLight.intensity = Mathf.Min(24f, 1.5f * flutter * against);
        if (_candleFlame != null)
        {
            _candleFlame.localScale = new Vector3(.07f, .17f * flutter, 1f);
            var away = Vector3.ProjectOnPlane(_candleFlame.position - VanceJuice.Eye, Vector3.up);
            if (away.sqrMagnitude > .01f) _candleFlame.rotation = Quaternion.LookRotation(away);
            if (_candleGlow != null) _candleGlow.SetColor("_EmissionColor", new Color(1f, .66f, .30f) * 2.4f * against);
        }
        if (age < 8.8f) return;
        VanceJuice.Burst(VanceJuice.Dirt.Smoke, _candle.position + Vector3.up * .3f, .25f, 2f);
        VanceJuice.Sound(_candle.position, .5f, VanceSounds.Kind.Breath, 1.7f);
        Object.Destroy(_candle.gameObject);
        _candle = null;
    }

    // A bell for each step under the window.
    private static Vector3 _stood;

    private static void Steps(float t)
    {
        if (t < RyeAt || Player.Local == null) return;
        var at = Player.Local.transform.position;
        if ((at - _stood).sqrMagnitude < 1.75f * 1.75f) return;
        bool first = (at - _stood).sqrMagnitude > 25f;
        _stood = at;
        if (first) return;
        float[] tones = { 1f, 1.19f, .89f, 1.33f, 1.5f, .75f };
        TripSounds.Play("bell", _root!.transform, null, t > HoodsAt ? .16f : .24f, false, tones[_grown % tones.Length] * (t > HoodsAt ? .5f : 1f));
    }

    internal static string Describe() => "bread trip: " + (_on ? "second " + Age.ToString("0") + (_blown ? ", blown" : "") : "off") + ", rye " + Plants.Count + " of " + _grown + ", window " + (_dome != null)
        + ", eye " + (_eye != null) + ", hoods " + Hoods.Count + (_close ? " close" : "") + ", vance " + (_vance != null) + ", candle " + (_candle != null);
}
