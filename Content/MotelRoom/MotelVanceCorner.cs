using Based.Core;
using Based.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Mr. Vance's lair in the finished cellar: a mouldy mattress, two buckets with flies, a wall of tally marks and
// "LANDLORD", a CRT that only shows static, a shelf of year-labelled jars, rat skeletons, bent spoons, burnt foil and
// polaroids of people asleep. Everything is built at runtime from primitives and procedural textures, in world
// coordinates under one root at the origin. The space around Vance (-72.55, -2.4, 85.95) stays free and everything
// inside the walking area stays below y -2.05. Every peer builds it from its own snapshot.
internal static partial class MotelVanceCorner
{
    private const string Name = "Based_MotelVanceCorner";
    private const float CheckInterval = 1f;
    private const float Floor = -2.4f;
    private const float TvStaticStep = .05f, TvVolume = .035f;
    private const float AnimateRange = 20f;

    private sealed class Fly
    {
        public Transform Body = null!;
        public Vector3 Centre;
        public float Phase;
        public float Speed;
        public float Radius;
    }

    private static GameObject? _root;
    private static float _next;
    private static bool? _shown;
    private static bool _buildFailed;
    private static bool _active;
    private static bool _animateBroken;

    private static Shader? _lit;
    private static Shader? _unlit;
    private static System.Random _rng = new(1337);
    private static readonly List<Object> Assets = new();
    private static readonly List<Fly> Flies = new();

    private static int _props;
    private static int _cursedOk;
    private static int _cursedTotal;
    private static string _polaroid = "n/a";
    private static string _tvLook = "n/a";

    // 4 mm above the floor: on the dug shell's uneven floor a corner of the base would otherwise lie in its plane.
    private static readonly Vector3 TvAt = new(-71.25f, Floor + .004f, 86.165f + MotelCellar.NorthShift);
    private static Texture2D? _tvTex;
    private static Color32[]? _tvPixels;
    private static Light? _tvLight;
    private static float _tvNext;
    private static uint _tvSeed = 2463534242u;

    internal static void Tick()
    {
        if (_active) Animate();
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        bool show = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId).Stage == UpgradeStage.Complete && Runtime.StorySwitch.On;
        if (_shown != show)
        {
            Mod.Log("Motel Vance corner " + (show ? "shown" : "hidden") + ".");
            _shown = show;
        }
        if (!show)
        {
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            _active = false;
            return;
        }
        if (_root != null)
        {
            if (!_root.activeSelf) _root.SetActive(true);
            _active = true;
            return;
        }
        _active = false;
        if (_buildFailed) return;
        _root = Build();
        if (_root == null) _buildFailed = true;
        else _active = true;
    }

    internal static void Reset()
    {
        _root = null;
        _shown = null;
        ShelfJars.Clear();
        _jarGlass = _jarLabel = null;
        _buildFailed = false;
        _active = false;
        _animateBroken = false;
        _next = 0;
        ClearBuildState();
    }

    /// <summary>One line for the debug console: built, active, props, cursed looks applied and the polaroid render.</summary>
    internal static string Describe() =>
        "vance corner: built=" + (_root != null) + ", active=" + _active + ", props=" + _props + ", models=" + _models + ", cursed=" + _cursedOk + "/" +
        _cursedTotal + ", polaroidRender=" + _polaroid + ", tvLook=" + _tvLook + (_buildFailed ? ", BUILD FAILED" : "") +
        (_animateBroken ? ", ANIMATION STOPPED" : "");

    private static void ClearBuildState()
    {
        foreach (var asset in Assets)
            if (asset != null) Object.Destroy(asset);
        Assets.Clear();
        Flies.Clear();
        Flames.Clear();
        _props = 0;
        _models = 0;
        _cursedOk = 0;
        _cursedTotal = 0;
        _polaroid = "n/a";
        _tvLook = "n/a";
        _tvTex = null;
        _tvPixels = null;
        _tvLight = null;
    }

    // ---------------------------------------------------------------- build

    private static GameObject? Build()
    {
        _lit = Shader.Find("Universal Render Pipeline/Lit");
        _unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (_lit == null || _unlit == null)
        {
            Mod.Warn("Motel Vance corner skipped: the URP " + (_lit == null ? "Lit" : "Unlit") + " shader is not loaded.");
            return null;
        }
        ClearBuildState();
        _rng = new System.Random(1337);
        var root = new GameObject(Name);
        var t = root.transform;
        MotelCellarLiner.Ensure();
        bool models = SecretDAssets.Available;
        Guard("mattress", () => { if (!models || !ModelMattress(t)) BuildMattress(t); });
        Guard("buckets and flies", () => { if (!models || !ModelBuckets(t)) BuildBuckets(t); });
        // With the dug walls the scratches are part of the north wall (MotelCellarLiner); the flat panel would float.
        Guard("north wall marks", () => { if (!MotelCellarLiner.HasTally) BuildNorthWall(t); });
        Guard("CRT TV", () => BuildTv(t, models));
        Guard("shelf and jars", () => { if (!models || !ModelShelf(t)) BuildShelf(t); });
        Guard("rat skeletons", () => { if (!models || !ModelRats(t)) BuildRats(t); });
        Guard("spoons and foil", () => { if (!models || !ModelSpoons(t)) BuildSpoons(t); });
        Guard("polaroids", () => BuildPolaroids(t, models));
        Guard("candles", () => BuildCandles(t));
        Mod.Log("Motel Vance corner built: " + _props + " props (" + _models + " models), cursed looks " + _cursedOk + "/" + _cursedTotal
                + ", polaroid render " + _polaroid + ".");
        return root;
    }

    // His own light: two heaps of candles, one at his feet that lights his face from below and throws his shadow over the
    // wall behind him, one under the scratched word. Without them he is a black shape at night.
    private static readonly List<(Light Light, float Full, float Seed)> Flames = new();

    private static void BuildCandles(Transform root)
    {
        var glow = new Color(1f, .66f, .34f);
        AddFlame(root, "CandlesFeet", new Vector3(-72.86f, Floor, 85.2f), 20f, 1.5f, .62f, glow, 3.2f, 1.9f, LightShadows.Hard);
        AddFlame(root, "CandlesWall", new Vector3(-71.86f, Floor, 86.0f), 140f, 1.2f, .5f, glow, 1.7f, 1.2f, LightShadows.None);
    }

    // The light of the first heap reaches above the ground, so it casts shadows and the ground keeps it from the motel room.
    private static void AddFlame(Transform root, string name, Vector3 at, float yaw, float scale, float height, Color colour, float range,
        float intensity, LightShadows shadows)
    {
        if (VanceTripKit.Model("23_candles", root, at, Quaternion.Euler(0f, yaw, 0f), scale) == null)
        {
            Mod.Warn("Motel Vance corner: the candle model is missing; " + name + " and its light are left out.");
            return;
        }
        var light = VanceTripKit.Lamp(root, name, at + Vector3.up * height, colour, range, intensity);
        light.shadows = shadows;
        Flames.Add((light, intensity, at.x * 7f));
        _props++;
        _models++;
    }

    // Slow and shallow: a flame that breathes, never a flash.
    private static void Flicker(float time)
    {
        foreach (var (light, full, seed) in Flames)
            if (light != null) light.intensity = full * (.78f + .3f * Mathf.PerlinNoise(time * 2.6f, seed) + .06f * Mathf.PerlinNoise(time * 9f, seed));
    }

    // A failing part is logged and skipped so the rest of the lair still stands.
    private static void Guard(string part, Action build)
    {
        try
        {
            build();
        }
        catch (Exception error)
        {
            Mod.Error("Motel Vance corner: " + part + " failed: " + error);
        }
    }

    private static void BuildMattress(Transform root)
    {
        var side = Lit("Based_VanceMattressSide", new Color(.06f, .07f, .05f), .05f);
        Prim(PrimitiveType.Cube, "Mattress", root, new Vector3(-73.4f, Floor + .09f, 84.825f), new Vector3(.9f, .18f, 1.85f), side,
            collider: true, shadow: true);
        var top = Lit("Based_VanceMattressTop", Color.white, .05f, MouldTexture());
        Face("MattressTop", root, new Vector3(-73.4f, Floor + .184f, 84.825f), new Vector2(.9f, 1.85f), top, Quaternion.Euler(90f, 0f, 0f));
    }

    private static void BuildBuckets(Transform root)
    {
        var bucket = Lit("Based_VanceBucket", new Color(.28f, .25f, .21f), .25f);
        var sludge = Lit("Based_VanceBucketSludge", new Color(.09f, .06f, .04f), .6f);
        var lid = Lit("Based_VanceBucketLid", new Color(.4f, .4f, .38f), .3f);
        var fly = Lit("Based_VanceFly", new Color(.01f, .01f, .01f), .7f);
        float[] xs = { -73.6f, -73.25f };
        int[] flyCount = { 6, 5 };
        for (int i = 0; i < xs.Length; i++)
        {
            Prim(PrimitiveType.Cylinder, "Bucket" + (i + 1), root, new Vector3(xs[i], Floor + .175f, 86.15f + MotelCellar.NorthShift), new Vector3(.3f, .175f, .3f), bucket,
                shadow: true);
            if (i == 0)
                Prim(PrimitiveType.Cylinder, "BucketSludge", root, new Vector3(xs[i], Floor + .3505f, 86.15f + MotelCellar.NorthShift), new Vector3(.26f, .002f, .26f), sludge);
            else
                Prim(PrimitiveType.Cylinder, "BucketLid", root, new Vector3(xs[i], Floor + .356f, 86.15f + MotelCellar.NorthShift), new Vector3(.32f, .006f, .32f), lid);
            for (int f = 0; f < flyCount[i]; f++)
            {
                var body = Prim(PrimitiveType.Sphere, "Fly", root, new Vector3(xs[i], Floor + .47f, 86.15f + MotelCellar.NorthShift), Vector3.one * .015f, fly);
                Flies.Add(new Fly
                {
                    Body = body.transform,
                    Centre = new Vector3(xs[i], Floor + .47f + Rf(-.03f, .05f), 86.15f + MotelCellar.NorthShift),
                    Phase = Rf(0f, 6.28f),
                    Speed = Rf(3f, 7f),
                    Radius = Rf(.05f, .14f)
                });
            }
        }
    }

    private static void BuildNorthWall(Transform root)
    {
        var mat = new Material(_lit!) { name = "Based_VanceTally" };
        mat.SetColor("_BaseColor", Color.white);
        mat.SetTexture("_BaseMap", TallyTexture());
        mat.SetFloat("_Smoothness", .1f);
        // Alpha clip leaves the bare wall between the scratches. When the keyword is stripped the clear texels carry a
        // concrete colour, so the panel still reads as a scratched slab.
        mat.SetFloat("_AlphaClip", 1f);
        mat.SetFloat("_Cutoff", .5f);
        mat.EnableKeyword("_ALPHATEST_ON");
        mat.renderQueue = 2450;
        Assets.Add(mat);
        Face("TallyWall", root, new Vector3(-72.45f, -1.2f, 86.396f + MotelCellar.NorthShift), new Vector2(1.7f, 2f), mat);
    }

    private static void BuildTv(Transform root, bool models)
    {
        var tv = new GameObject("CrtTv");
        tv.transform.SetParent(root, false);
        tv.transform.position = TvAt;
        _props++;

        // Screen: 64x48 static texture on an unlit surface, refreshed every TvStaticStep in Animate.
        _tvPixels = new Color32[64 * 48];
        _tvTex = new Texture2D(64, 48, TextureFormat.RGBA32, false) { name = "Based_VanceTvStatic", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
        Assets.Add(_tvTex);
        RefreshStatic();
        var screenMat = new Material(_unlit!) { name = "Based_VanceTvScreen" };
        screenMat.SetColor("_BaseColor", Color.white);
        screenMat.SetTexture("_BaseMap", _tvTex);
        Assets.Add(screenMat);

        float fz = 85.94f + MotelCellar.NorthShift;
        float cx = -71.31f, cy = Floor + .235f;
        if (models && ModelTv(tv.transform, screenMat, out var modelScreen))
        {
            if (modelScreen != Vector3.zero) { cx = modelScreen.x; cy = modelScreen.y; fz = modelScreen.z; }
        }
        else
        {
            var shell = Lit("Based_VanceTvShell", new Color(.6f, .56f, .46f), .3f);
            var dark = Lit("Based_VanceTvDark", new Color(.03f, .03f, .03f), .5f);
            Prim(PrimitiveType.Cube, "TvBody", tv.transform, TvAt + new Vector3(0f, .225f, 0f), new Vector3(.5f, .45f, .45f), shell,
                collider: true, shadow: true);
            Face("TvBezel", tv.transform, new Vector3(cx, cy, fz - .003f), new Vector2(.36f, .3f), dark);
            Face("TvScreen", tv.transform, new Vector3(cx, cy, fz - .006f), new Vector2(.31f, .24f), screenMat);
            // Knobs on the right of the bezel.
            for (int k = 0; k < 2; k++)
                Prim(PrimitiveType.Cylinder, "TvKnob" + k, tv.transform, new Vector3(-71.065f, Floor + .3f - k * .08f, fz - .004f),
                    new Vector3(.032f, .008f, .032f), dark, rot: Quaternion.Euler(90f, 0f, 0f));
        }
        _tvLook = "static over the whole screen";
        Mod.Log("Motel Vance corner: the TV shows static over the whole screen.");

        var lightGo = new GameObject("TvLight");
        lightGo.transform.SetParent(tv.transform, false);
        lightGo.transform.position = new Vector3(cx, cy, fz - .12f);
        _tvLight = lightGo.AddComponent<Light>();
        _tvLight.type = LightType.Point;
        _tvLight.color = new Color(.72f, .84f, 1f);
        _tvLight.range = 2.6f;
        _tvLight.intensity = .5f;
        _tvLight.shadows = LightShadows.None;

        var hiss = MakeHiss();
        if (hiss == null)
        {
            Mod.Warn("Motel Vance corner: the TV hiss clip could not be made, the TV stays silent.");
            return;
        }
        Assets.Add(hiss);
        var source = tv.AddComponent<AudioSource>();
        source.clip = hiss;
        source.loop = true;
        source.spatialBlend = 1f;
        source.minDistance = .4f;
        source.maxDistance = 5f;
        // Logarithmic: at his mattress it is a hiss in the corner, across the room it is nearly gone.
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        GameSound.Adopt(source, TvVolume);
        source.playOnAwake = true;
        source.Play();
        Mod.Log("Motel Vance corner: TV hiss playing (" + hiss.length.ToString("0.0") + " s loop, volume " + TvVolume.ToString("0.000") + ", logarithmic from " + source.minDistance.ToString("0.0") + " m to " + source.maxDistance.ToString("0") + " m).");
    }

    private static void BuildShelf(Transform root)
    {
        var wood = Lit("Based_VanceShelfWood", Color.white, .1f, WoodTexture());
        var metal = Lit("Based_VanceJarLid", new Color(.2f, .2f, .19f), .6f, null, .7f);
        var tooth = Lit("Based_VanceTooth", new Color(.92f, .87f, .7f), .4f);
        var glass = Lit("Based_VanceJarGlass", new Color(.62f, .78f, .72f), .9f);

        float[] boards = { -2.0f, -1.55f, -1.1f };
        foreach (float y in boards)
            Prim(PrimitiveType.Cube, "ShelfBoard", root, new Vector3(-70f, y, 86.25f + MotelCellar.NorthShift), new Vector3(1.39f, .03f, .3f), wood, shadow: true);
        Prim(PrimitiveType.Cube, "ShelfPostW", root, new Vector3(-70.68f, -1.675f, 86.25f + MotelCellar.NorthShift), new Vector3(.04f, 1.45f, .28f), wood, shadow: true);
        Prim(PrimitiveType.Cube, "ShelfPostE", root, new Vector3(-69.32f, -1.675f, 86.25f + MotelCellar.NorthShift), new Vector3(.04f, 1.45f, .28f), wood, shadow: true);

        var shelf = new GameObject("ShelfCollider");
        shelf.transform.SetParent(root, false);
        shelf.transform.position = new Vector3(-70f, -1.675f, 86.25f + MotelCellar.NorthShift);
        var box = shelf.AddComponent<BoxCollider>();
        box.size = new Vector3(1.4f, 1.45f, .3f);
        _props++;

        int year = 1995;
        for (int b = 0; b < boards.Length; b++)
        {
            float top = boards[b] + .015f;
            for (int j = 0; j < 10; j++, year++)
            {
                float x = -70.6f + j * .133f + Rf(-.004f, .004f);
                float z = 86.17f + MotelCellar.NorthShift + Rf(-.012f, .012f);
                var jar = Prim(PrimitiveType.Cylinder, "Jar" + year, root, new Vector3(x, top + .045f, z), new Vector3(.06f, .045f, .06f), glass);
                Prim(PrimitiveType.Cylinder, "JarLid", root, new Vector3(x, top + .0925f, z), new Vector3(.062f, .0025f, .062f), metal);
                var labelMat = Lit("Based_VanceJarLabel" + year, Color.white, .1f, LabelTexture(year.ToString()));
                Face("JarLabel", root, new Vector3(x, top + .042f, z - .0305f), new Vector2(.03f, .015f), labelMat);
                for (int k = 0; k < 3; k++)
                    Prim(PrimitiveType.Sphere, "Tooth", root, new Vector3(x + Rf(-.014f, .014f), top + .006f + k * .002f, z + Rf(-.014f, .014f)),
                        new Vector3(.007f, .009f, .006f), tooth, rot: Quaternion.Euler(Rf(0f, 90f), Rf(0f, 180f), Rf(0f, 90f)));
                Curse(jar.GetComponent<MeshRenderer>(), CursedLook.FleshNoise);
            }
        }
    }

    private static void BuildRats(Transform root)
    {
        var bone = Lit("Based_VanceBone", new Color(.88f, .85f, .76f), .3f);
        const int count = 7;
        for (int i = 0; i < count; i++)
        {
            float s = .6f + i * .08f;
            int spine = 8 + Mathf.RoundToInt(i * 4f / (count - 1));
            float x = -71.9f + i * (1f / (count - 1));
            float headZ = 85.75f + MotelCellar.NorthShift;
            float y = Floor + .01f;
            float wobble = Rf(0f, 6f);
            Prim(PrimitiveType.Sphere, "RatSkull", root, new Vector3(x, y, headZ), new Vector3(.02f, .014f, .03f) * s, bone);
            for (int k = 0; k < spine; k++)
            {
                float z = headZ - .02f * s - k * .013f * s;
                float lateral = Mathf.Sin(k * .55f + wobble) * .008f * s;
                Prim(PrimitiveType.Sphere, "RatSpine", root, new Vector3(x + lateral, y, z), new Vector3(.009f, .007f, .011f) * s, bone);
                if (k >= 1 && k <= 3)
                {
                    float yaw = 16f * (k - 2);
                    Prim(PrimitiveType.Cube, "RatRibL", root, new Vector3(x + lateral - .013f * s, y, z), new Vector3(.026f, .002f, .0025f) * s, bone,
                        rot: Quaternion.Euler(0f, yaw, 0f));
                    Prim(PrimitiveType.Cube, "RatRibR", root, new Vector3(x + lateral + .013f * s, y, z), new Vector3(.026f, .002f, .0025f) * s, bone,
                        rot: Quaternion.Euler(0f, -yaw, 0f));
                }
            }
            for (int k = 0; k < 3; k++)
            {
                float z = headZ - .02f * s - (spine + k) * .013f * s;
                Prim(PrimitiveType.Sphere, "RatTail", root, new Vector3(x, y, z), new Vector3(.004f, .003f, .012f) * s, bone);
            }
        }
    }

    private static void BuildSpoons(Transform root)
    {
        var metal = Lit("Based_VanceSpoon", new Color(.55f, .56f, .58f), .8f, null, .8f);

        // Stuck in the north wall: only the bowl and 2 cm of handle stick out, tipped slightly down.
        var wall = new GameObject("WallSpoon");
        wall.transform.SetParent(root, false);
        wall.transform.position = new Vector3(-70f, -.85f, 86.4f + MotelCellar.NorthShift);
        wall.transform.rotation = Quaternion.LookRotation(new Vector3(0f, -.2f, -1f));
        _props++;
        Prim(PrimitiveType.Cylinder, "WallSpoonHandle", wall.transform, new Vector3(0f, 0f, .0075f), new Vector3(.008f, .0125f, .008f), metal,
            rot: Quaternion.Euler(90f, 0f, 0f), local: true);
        Prim(PrimitiveType.Sphere, "WallSpoonBowl", wall.transform, new Vector3(0f, 0f, .045f), new Vector3(.032f, .01f, .05f), metal, local: true);

        // Bent spoons on the floor at the foot of the mattress.
        var baseAt = new Vector3(-72.7f, Floor + .005f, 83.6f);
        Vector2[] offsets = { new(-.2f, 0f), new(.15f, .1f), new(-.05f, -.15f), new(.25f, -.05f) };
        for (int i = 0; i < offsets.Length; i++)
        {
            var spoon = new GameObject("BentSpoon" + i);
            spoon.transform.SetParent(root, false);
            spoon.transform.position = baseAt + new Vector3(offsets[i].x, 0f, offsets[i].y);
            spoon.transform.rotation = Quaternion.Euler(0f, Rf(0f, 360f), 0f);
            _props++;
            Prim(PrimitiveType.Sphere, "SpoonBowl", spoon.transform, Vector3.zero, new Vector3(.026f, .006f, .038f), metal, local: true);
            Prim(PrimitiveType.Cylinder, "SpoonHandleA", spoon.transform, new Vector3(0f, 0f, .044f), new Vector3(.008f, .025f, .008f), metal,
                rot: Quaternion.Euler(90f, 0f, 0f), local: true);
            var pivot = new GameObject("SpoonBend");
            pivot.transform.SetParent(spoon.transform, false);
            pivot.transform.localPosition = new Vector3(0f, 0f, .069f);
            pivot.transform.localRotation = Quaternion.Euler(0f, Rf(30f, 50f) * (i % 2 == 0 ? 1f : -1f), 0f);
            _props++;
            Prim(PrimitiveType.Cylinder, "SpoonHandleB", pivot.transform, new Vector3(0f, 0f, .025f), new Vector3(.008f, .025f, .008f), metal,
                rot: Quaternion.Euler(90f, 0f, 0f), local: true);
        }

        // Crumpled foil with burn marks.
        var foil = Lit("Based_VanceFoil", Color.white, .5f, FoilTexture(), .6f);
        Vector3[] foilAt =
        {
            new(-72.75f, Floor + .008f, 83.5f), new(-72.5f, Floor + .008f, 83.72f), new(-72.95f, Floor + .008f, 83.68f)
        };
        for (int i = 0; i < foilAt.Length; i++)
        {
            Prim(PrimitiveType.Sphere, "Foil" + i, root, foilAt[i], new Vector3(.07f, .014f, .05f), foil,
                rot: Quaternion.Euler(Rf(-8f, 8f), Rf(0f, 360f), Rf(-8f, 8f)));
            Prim(PrimitiveType.Sphere, "FoilFold" + i, root, foilAt[i] + new Vector3(Rf(-.02f, .02f), .006f, Rf(-.015f, .015f)),
                new Vector3(.045f, .012f, .04f), foil, rot: Quaternion.Euler(Rf(-12f, 12f), Rf(0f, 360f), Rf(-12f, 12f)));
        }
    }

    private static void BuildPolaroids(Transform root, bool models)
    {
        var frameMat = Lit("Based_VanceFrame", new Color(.86f, .84f, .76f), .3f);
        // In front of the dug wall when it stands; on the bare concrete face otherwise.
        float wallX = MotelCellarLiner.Built ? WestWallFront : -73.877f;
        for (int i = 0; i < 8; i++)
        {
            bool newest = i == 7;
            float scale = newest ? 1.5f : 1f;
            float z = newest ? 84.15f : 84.75f + i * .125f + Rf(-.02f, .02f);
            float y = newest ? -1.3f : Rf(-1.55f, -1.15f);
            float roll = newest ? -3f : Rf(-9f, 9f);

            var pol = new GameObject("Polaroid" + i);
            pol.transform.SetParent(root, false);
            // On the dug shell the wall is uneven: each photo goes where the wall actually is.
            pol.transform.position = MotelCellarLiner.Surface(new Vector3(-72.6f, y, z), Vector3.left, out var onWall)
                ? onWall + Vector3.right * .006f
                : new Vector3(wallX, y, z);
            pol.transform.rotation = Quaternion.Euler(0f, -90f, 0f) * Quaternion.Euler(0f, 0f, roll);
            _props++;

            Texture2D photo;
            if (newest)
            {
                var captured = CapturePlayerRoom();
                if (captured == null)
                {
                    _polaroid = "fallback";
                    photo = RoomPhotoFallback();
                }
                else
                {
                    _polaroid = "ok";
                    photo = captured;
                    Assets.Add(captured);
                }
            }
            else
            {
                photo = SleeperPhoto(i);
            }
            if (models && ModelPolaroid(pol.transform, photo, scale)) continue;
            var photoMat = Lit("Based_VancePhoto" + i, Color.white, .35f, photo);
            Face("PolaroidFrame", pol.transform, Vector3.zero, new Vector2(.088f, .107f) * scale, frameMat, local: true);
            Face("PolaroidPhoto", pol.transform, new Vector3(0f, .007f * scale, -.004f), new Vector2(.075f, .075f) * scale, photoMat, local: true);
        }
    }

    // ---------------------------------------------------------------- animation

    // Flies and the TV static, only while the root is shown and the player is within range.
    private static void Animate()
    {
        if (_animateBroken || _root == null) return;
        try
        {
            var cam = Camera.main;
            if (cam != null && (cam.transform.position - TvAt).sqrMagnitude > AnimateRange * AnimateRange) return;

            float t = Time.time;
            Flicker(t);
            for (int i = 0; i < Flies.Count; i++)
            {
                var f = Flies[i];
                if (f.Body == null) continue;
                float a = t * f.Speed + f.Phase + Mathf.Sin(t * 1.3f + f.Phase) * .8f;
                float jx = Mathf.PerlinNoise(t * 5f + f.Phase * 3f, f.Phase) - .5f;
                float jy = Mathf.PerlinNoise(f.Phase, t * 5f + 7f) - .5f;
                float jz = Mathf.PerlinNoise(t * 5f + 13f, f.Phase + 5f) - .5f;
                f.Body.position = f.Centre + new Vector3(Mathf.Cos(a) * f.Radius + jx * .05f, Mathf.Sin(a * 1.7f + f.Phase) * .04f + jy * .05f,
                    Mathf.Sin(a) * f.Radius + jz * .05f);
            }
            if (Time.unscaledTime >= _tvNext)
            {
                _tvNext = Time.unscaledTime + TvStaticStep;
                RefreshStatic();
            }
        }
        catch (Exception error)
        {
            _animateBroken = true;
            Mod.Error("Motel Vance corner: animation stopped after an error: " + error);
        }
    }

    // New 64x48 noise with a rolling brightness band; the light flickers with it.
    private static void RefreshStatic()
    {
        if (_tvTex == null || _tvPixels == null) return;
        var px = _tvPixels;
        uint s = _tvSeed;
        float roll = Time.unscaledTime * 9f;
        for (int y = 0; y < 48; y++)
        {
            float gain = 1f + .25f * Mathf.Sin(y * .45f + roll);
            for (int x = 0; x < 64; x++)
            {
                s ^= s << 13;
                s ^= s >> 17;
                s ^= s << 5;
                float g = (30f + (s & 255u) * .85f) * gain;
                byte v = (byte)Mathf.Clamp(g, 0f, 255f);
                px[y * 64 + x] = new Color32((byte)(v * .9f), (byte)(v * .96f), v, 255);
            }
        }
        s ^= s << 13;
        s ^= s >> 17;
        s ^= s << 5;
        _tvSeed = s;
        _tvTex.SetPixels32(px);
        _tvTex.Apply(false);
        if (_tvLight != null) _tvLight.intensity = .5f * (.6f + .8f * (((s >> 8) & 255u) / 255f));
    }

    // ---------------------------------------------------------------- helpers

    private static float Rf(float min, float max) => min + (float)_rng.NextDouble() * (max - min);

    private static void Curse(Renderer? renderer, CursedLook look)
    {
        _cursedTotal++;
        if (renderer != null && CursedShaders.TryApply(renderer, look)) _cursedOk++;
        else Mod.Warn("Motel Vance corner: the cursed look " + look + " was not applied to '" + (renderer != null ? renderer.name : "null") + "'.");
    }

    private static Material Lit(string name, Color colour, float smoothness, Texture2D? map = null, float metallic = 0f)
    {
        var m = new Material(_lit!) { name = name };
        m.SetColor("_BaseColor", colour);
        if (map != null) m.SetTexture("_BaseMap", map);
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", metallic);
        Assets.Add(m);
        return m;
    }

    private static Texture2D Tex(string name, int w, int h, Color32[] px, FilterMode filter, TextureWrapMode wrap = TextureWrapMode.Clamp)
    {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name, wrapMode = wrap, filterMode = filter };
        t.SetPixels32(px);
        t.Apply();
        Assets.Add(t);
        return t;
    }

    private static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat,
        bool collider = false, bool shadow = false, Quaternion? rot = null, bool local = false)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        if (!collider) Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        if (local) go.transform.localPosition = pos;
        else go.transform.position = pos;
        go.transform.localRotation = rot ?? Quaternion.identity;
        go.transform.localScale = scale;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = shadow ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        _props++;
        return go;
    }

    // A flat quad; the unrotated quad faces -z (south). Colliders are removed.
    private static GameObject Face(string name, Transform parent, Vector3 pos, Vector2 size, Material mat, Quaternion? rot = null, bool local = false) =>
        Prim(PrimitiveType.Quad, name, parent, pos, new Vector3(size.x, size.y, 1f), mat, rot: rot, local: local);

    // ---------------------------------------------------------------- procedural textures

    private static float Fbm(float x, float y, int seed)
    {
        float v = 0f, a = .5f, f = 1f;
        for (int o = 0; o < 3; o++)
        {
            v += a * Mathf.PerlinNoise(x * f + seed * 17.3f, y * f + seed * 9.7f);
            f *= 2f;
            a *= .5f;
        }
        return v / .875f;
    }

    private static float Ellipse(float x, float z, float cx, float cz, float rx, float rz)
    {
        float dx = (x - cx) / rx, dz = (z - cz) / rz;
        return 1f - Mathf.SmoothStep(.6f, 1f, Mathf.Sqrt(dx * dx + dz * dz));
    }

    // Black-green mould blotches with a darker body-shaped imprint. u runs across x, v runs north along z.
    private static Texture2D MouldTexture()
    {
        const int W = 128, H = 256;
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            float u = (x + .5f) / W, v = (y + .5f) / H;
            var c = new Color(.1f, .11f, .08f);
            c = Color.Lerp(c, new Color(.1f, .27f, .09f), Mathf.SmoothStep(.45f, .72f, Fbm(u * 5f, v * 9f, 1)) * .9f);
            c = Color.Lerp(c, new Color(.015f, .02f, .015f), Mathf.SmoothStep(.55f, .78f, Fbm(u * 14f, v * 24f, 2)) * .85f);
            float grain = .8f + .4f * Fbm(u * 40f, v * 70f, 3);
            c = new Color(c.r * grain, c.g * grain, c.b * grain, 1f);
            float mx = (u - .5f) * .9f, mz = v * 1.85f;
            float imprint = Mathf.Max(Mathf.Max(Ellipse(mx, mz, 0f, 1.47f, .11f, .12f), Ellipse(mx, mz, 0f, .98f, .22f, .38f)),
                Mathf.Max(Ellipse(mx, mz, -.09f, .3f, .08f, .3f), Ellipse(mx, mz, .09f, .3f, .08f, .3f)));
            c = Color.Lerp(c, new Color(.008f, .01f, .008f, 1f), imprint * .75f);
            px[y * W + x] = c;
        }
        return Tex("Based_VanceMould", W, H, px, FilterMode.Bilinear);
    }

    private static Texture2D WoodTexture()
    {
        const int W = 128, H = 32;
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            float n = Mathf.PerlinNoise(x * .04f + 3f, y * .6f);
            float k = .55f + .45f * n;
            px[y * W + x] = new Color32((byte)(86 * k), (byte)(58 * k), (byte)(34 * k), 255);
        }
        return Tex("Based_VanceWood", W, H, px, FilterMode.Bilinear, TextureWrapMode.Repeat);
    }

    private static Texture2D FoilTexture()
    {
        const int S = 64;
        var px = new Color32[S * S];
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            float u = x / (float)S, v = y / (float)S;
            float k = .45f + .55f * Fbm(u * 9f, v * 9f, 4);
            var c = new Color(.72f * k, .74f * k, .76f * k, 1f);
            float burn = Mathf.SmoothStep(.55f, .72f, Fbm(u * 4f, v * 4f, 5));
            c = Color.Lerp(c, new Color(.1f, .06f, .035f, 1f), burn * .9f);
            px[y * S + x] = c;
        }
        return Tex("Based_VanceFoil", S, S, px, FilterMode.Bilinear);
    }

    private static Texture2D LabelTexture(string text)
    {
        const int W = 32, H = 16;
        var px = new Color32[W * H];
        for (int i = 0; i < px.Length; i++) px[i] = new Color32(226, 216, 190, 255);
        int total = text.Length * 6 - 1;
        int ox = (W - total) / 2, oy = (H - 7) / 2;
        for (int c = 0; c < text.Length; c++)
        {
            var g = Glyph(text[c]);
            for (int r = 0; r < 7; r++)
            for (int k = 0; k < 5; k++)
                if (g[r][k] == 'X') px[(oy + 6 - r) * W + ox + c * 6 + k] = new Color32(48, 32, 22, 255);
        }
        return Tex("Based_VanceLabel" + text, W, H, px, FilterMode.Point);
    }

    private static Texture2D NightPhoto(string name, float[] lum, int w, int h)
    {
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float dx = (x / (float)w - .5f) * 2f, dy = (y / (float)h - .5f) * 2f;
            float vignette = Mathf.Clamp01(1.15f - (dx * dx + dy * dy) * .55f);
            float l = Mathf.Clamp01(lum[y * w + x] * vignette + ((float)_rng.NextDouble() - .5f) * .06f);
            px[y * w + x] = new Color(l * .92f, l * .97f, l * 1.05f, 1f);
        }
        return Tex(name, w, h, px, FilterMode.Bilinear);
    }

    private static void Blur(float[] l, int w, int h, int passes)
    {
        var tmp = new float[l.Length];
        for (int p = 0; p < passes; p++)
        {
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                int n = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, yy = y + dy;
                    if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                    sum += l[yy * w + xx];
                    n++;
                }
                tmp[y * w + x] = sum / n;
            }
            System.Array.Copy(tmp, l, l.Length);
        }
    }

    // Dark, blurred flash photo of a figure lying under a lighter lump.
    private static Texture2D SleeperPhoto(int index)
    {
        const int S = 64;
        var lum = new float[S * S];
        float cx = 32f + Rf(-6f, 6f), cy = 28f + Rf(-5f, 5f);
        float angle = Rf(-.3f, .3f), ca = Mathf.Cos(angle), sa = Mathf.Sin(angle);
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            // Sheets and pillow catch the flash too; the room behind falls off with the vignette.
            float l = .42f + .16f * Fbm(x * .05f, y * .05f, 10 + index) + .05f * (y / (float)S);
            float rx = x - cx, ry = y - cy;
            float lx = rx * ca + ry * sa, ly = -rx * sa + ry * ca;
            float body = 1f - Mathf.SmoothStep(.6f, 1f, Mathf.Sqrt(lx * lx / (22f * 22f) + ly * ly / (9f * 9f)));
            float hx = lx + 21f, head = 1f - Mathf.SmoothStep(.6f, 1f, Mathf.Sqrt(hx * hx / (7f * 7f) + ly * ly / (7f * 7f)));
            // Taken with the flash: the sleeper is bright, the room behind falls off to black.
            lum[y * S + x] = l + .45f * Mathf.Max(body, head);
        }
        Blur(lum, S, S, 2);
        return NightPhoto("Based_VancePhoto" + index, lum, S, S);
    }

    // Used when the camera render fails: a crude lit room with a bed and a window.
    private static Texture2D RoomPhotoFallback()
    {
        const int S = 64;
        var lum = new float[S * S];
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            float l = y < 22 ? .1f : .22f;
            l += .06f * Fbm(x * .06f, y * .06f, 20);
            if (x > 8 && x < 34 && y > 20 && y < 34) l += .2f;
            if (x > 44 && x < 56 && y > 30 && y < 52) l += .3f;
            lum[y * S + x] = l;
        }
        Blur(lum, S, S, 1);
        return NightPhoto("Based_VancePhotoRoomFallback", lum, S, S);
    }

    // Renders the room above once, then turns it into a dark, grainy, desaturated night photo.
    private static Texture2D? CapturePlayerRoom()
    {
        GameObject? camGo = null;
        RenderTexture? rt = null;
        var previous = RenderTexture.active;
        try
        {
            camGo = new GameObject("Based_PolaroidCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            var from = new Vector3(-68.5f, 2.25f, 82f);
            camGo.transform.position = from;
            camGo.transform.rotation = Quaternion.LookRotation(new Vector3(-71.5f, .9f, 85.6f) - from);
            cam.fieldOfView = 75f;
            cam.nearClipPlane = .05f;
            cam.farClipPlane = 40f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            rt = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;

            RenderTexture.active = rt;
            var tex = new Texture2D(256, 256, TextureFormat.RGBA32, false) { name = "Based_VancePhotoRoom", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
            tex.Apply();

            Color32[] px = tex.GetPixels32();
            float mean = 0f;
            for (int i = 0; i < px.Length; i++) mean += (px[i].r + px[i].g + px[i].b) / 3f;
            mean /= px.Length;
            if (mean < 3f)
            {
                Mod.Warn("Motel Vance corner: the polaroid render came out black (mean " + mean.ToString("0.0") + "), using the procedural photo.");
                Object.Destroy(tex);
                return null;
            }
            for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                var p = px[y * 256 + x];
                float l = (.299f * p.r + .587f * p.g + .114f * p.b) / 255f;
                l = .1f + Mathf.Pow(l, .75f) * .95f;
                float dx = (x / 255f - .5f) * 2f, dy = (y / 255f - .5f) * 2f;
                l *= Mathf.Clamp01(1.2f - (dx * dx + dy * dy) * .6f);
                l = Mathf.Clamp01(l + ((float)_rng.NextDouble() - .5f) * .1f);
                px[y * 256 + x] = new Color(l * .92f, l * .97f, l * 1.05f, 1f);
            }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
        catch (Exception error)
        {
            Mod.Warn("Motel Vance corner: the polaroid render failed, using the procedural photo: " + error.Message);
            return null;
        }
        finally
        {
            RenderTexture.active = previous;
            if (camGo != null) Object.Destroy(camGo);
            if (rt != null)
            {
                rt.Release();
                Object.Destroy(rt);
            }
        }
    }

    // Filtered white noise: a one-pole low pass mixed with some raw noise, normalised to 0.9.
    private static AudioClip? MakeHiss()
    {
        try
        {
            const int N = 44100;
            var data = new float[N];
            var rng = new System.Random(77);
            float lp = 0f, peak = .0001f;
            for (int i = 0; i < N; i++)
            {
                float w = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp += .3f * (w - lp);
                data[i] = lp * .75f + w * .25f;
                peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            }
            for (int i = 0; i < N; i++) data[i] *= .9f / peak;
            var clip = AudioClip.Create("Based_TvHiss", N, 1, N, false);
            clip.SetData(data, 0);
            return clip;
        }
        catch (Exception error)
        {
            Mod.Error("Motel Vance corner: building the TV hiss failed: " + error);
            return null;
        }
    }

    // Thousands of tally strokes in groups of five, with LANDLORD scratched over them. Transparent texels hold a dark
    // concrete colour.
    private static Texture2D TallyTexture()
    {
        const int W = 1024, H = 1200;
        var px = new Color32[W * H];
        for (int i = 0; i < px.Length; i++) px[i] = new Color32(70, 68, 64, 0);

        for (int pass = 0; pass < 2; pass++)
        {
            float shiftX = pass == 0 ? 0f : 15f, shiftY = pass == 0 ? 0f : 12f;
            float keep = pass == 0 ? .95f : .35f;
            for (int gy = 20; gy < H - 20; gy += 24)
            for (int gx = 18; gx < W - 30; gx += 30)
            {
                if (_rng.NextDouble() > keep) continue;
                float ox = gx + shiftX + Rf(-3f, 3f), oy = gy + shiftY + Rf(-3f, 3f), h0 = Rf(15f, 20f);
                bool partial = _rng.NextDouble() < .12;
                int strokes = partial ? 1 + _rng.Next(3) : 4;
                for (int k = 0; k < strokes; k++)
                {
                    float x = ox + k * 5f + Rf(-.7f, .7f);
                    Line(px, W, H, x, oy, x + Rf(-1f, 1f), oy + h0 + Rf(-2f, 2f), Grey(), _rng.NextDouble() < .3);
                }
                if (!partial) Line(px, W, H, ox - 3f, oy + Rf(2f, 5f), ox + 18f, oy + h0 - Rf(2f, 5f), Grey(), false);
            }
        }

        // Each word is stamped twice: a dark halo clears the tally marks under it, then the letters are scratched in.
        (float x, float y, float cell, float angle)[] words =
        {
            (500f, 1010f, 13f, -4f), (480f, 760f, 9f, 6f), (560f, 520f, 11f, -9f), (410f, 270f, 7f, 3f), (600f, 110f, 9f, -2f)
        };
        for (int pass = 0; pass < 2; pass++)
            foreach (var w in words)
                Stamp(px, W, H, "LANDLORD", w.x, w.y, w.cell, w.angle, pass == 0);

        return Tex("Based_VanceTally", W, H, px, FilterMode.Bilinear);
    }

    private static Color32 Grey()
    {
        byte g = (byte)Rf(150f, 225f);
        return new Color32(g, g, (byte)(g - 3), 255);
    }

    private static void Dot(Color32[] px, int w, int h, int x, int y, Color32 c)
    {
        if ((uint)x < (uint)w && (uint)y < (uint)h) px[y * w + x] = c;
    }

    // A scratchy line: pixels drop out at random so it never looks drawn with a ruler.
    private static void Line(Color32[] px, int w, int h, float x0, float y0, float x1, float y1, Color32 c, bool thick)
    {
        int steps = (int)Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0)) + 1;
        for (int i = 0; i <= steps; i++)
        {
            if (_rng.NextDouble() < .07) continue;
            float t = i / (float)steps;
            int x = (int)Mathf.Lerp(x0, x1, t), y = (int)Mathf.Lerp(y0, y1, t);
            Dot(px, w, h, x, y, c);
            if (thick) Dot(px, w, h, x + 1, y, c);
        }
    }

    private static void Disc(Color32[] px, int w, int h, float cx, float cy, float r, Color32 c)
    {
        int x0 = (int)(cx - r), x1 = (int)(cx + r) + 1, y0 = (int)(cy - r), y1 = (int)(cy + r) + 1;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            float dx = x - cx, dy = y - cy;
            if (dx * dx + dy * dy <= r * r) Dot(px, w, h, x, y, c);
        }
    }

    // Draws a word from the 5x7 font, rotated by angle degrees around its centre (cx, cy), y up.
    private static void Stamp(Color32[] px, int w, int h, string word, float cx, float cy, float cell, float angle, bool halo)
    {
        float rad = angle * Mathf.Deg2Rad, ca = Mathf.Cos(rad), sa = Mathf.Sin(rad);
        int total = word.Length * 6 - 1;
        int sub = Mathf.Max(1, Mathf.RoundToInt(cell / 3f));
        float radius = halo ? cell * .85f : Mathf.Max(1.2f, cell / sub * .6f);
        var colour = halo ? new Color32(34, 33, 31, 255) : new Color32(238, 238, 232, 255);
        for (int ci = 0; ci < word.Length; ci++)
        {
            var g = Glyph(word[ci]);
            for (int r = 0; r < 7; r++)
            for (int c = 0; c < 5; c++)
            {
                if (g[r][c] != 'X') continue;
                float lx = (ci * 6 + c - total / 2f + .5f) * cell, ly = (3.5f - r - .5f) * cell;
                for (int sy = 0; sy < sub; sy++)
                for (int sx = 0; sx < sub; sx++)
                {
                    if (!halo && _rng.NextDouble() < .08) continue;
                    float ux = lx + ((sx + .5f) / sub - .5f) * cell, uy = ly + ((sy + .5f) / sub - .5f) * cell;
                    Disc(px, w, h, cx + ux * ca - uy * sa, cy + ux * sa + uy * ca, radius, colour);
                }
            }
        }
    }

    // Built-in 5x7 pixel font: the letters of LANDLORD and the digits.
    private static string[] Glyph(char c)
    {
        switch (c)
        {
            case 'L': return new[] { "X....", "X....", "X....", "X....", "X....", "X....", "XXXXX" };
            case 'A': return new[] { ".XXX.", "X...X", "X...X", "XXXXX", "X...X", "X...X", "X...X" };
            case 'N': return new[] { "X...X", "XX..X", "X.X.X", "X..XX", "X...X", "X...X", "X...X" };
            case 'D': return new[] { "XXXX.", "X...X", "X...X", "X...X", "X...X", "X...X", "XXXX." };
            case 'O': return new[] { ".XXX.", "X...X", "X...X", "X...X", "X...X", "X...X", ".XXX." };
            case 'R': return new[] { "XXXX.", "X...X", "X...X", "XXXX.", "X.X..", "X..X.", "X...X" };
            case '0': return new[] { ".XXX.", "X...X", "X..XX", "X.X.X", "XX..X", "X...X", ".XXX." };
            case '1': return new[] { "..X..", ".XX..", "..X..", "..X..", "..X..", "..X..", ".XXX." };
            case '2': return new[] { ".XXX.", "X...X", "....X", "...X.", "..X..", ".X...", "XXXXX" };
            case '3': return new[] { "XXXX.", "....X", "....X", ".XXX.", "....X", "....X", "XXXX." };
            case '4': return new[] { "...X.", "..XX.", ".X.X.", "X..X.", "XXXXX", "...X.", "...X." };
            case '5': return new[] { "XXXXX", "X....", "XXXX.", "....X", "....X", "X...X", ".XXX." };
            case '6': return new[] { ".XXX.", "X....", "X....", "XXXX.", "X...X", "X...X", ".XXX." };
            case '7': return new[] { "XXXXX", "....X", "...X.", "..X..", ".X...", ".X...", ".X..." };
            case '8': return new[] { ".XXX.", "X...X", "X...X", ".XXX.", "X...X", "X...X", ".XXX." };
            case '9': return new[] { ".XXX.", "X...X", "X...X", ".XXXX", "....X", "...X.", ".XX.." };
            default: return new[] { ".....", ".....", ".....", ".....", ".....", ".....", "....." };
        }
    }
}
