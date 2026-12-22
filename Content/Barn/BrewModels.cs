using Based.Content.MotelRoom;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.ObjectScripts;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// How the brew kettle and the beer barrel look (Assets/barn/make_brewery.py): the vanilla cauldron under them is switched
// off for the eye, its slots and scripts stay. What stands on a station follows its slots and its cook time, so every peer
// sees the same: ears in the hopper, flame and foam while it cooks, wort in the bucket, bottles in the crate.
internal static class BrewModels
{
    private const string Part = "Based_Brewery";

    // The same places as in make_brewery.py, in the station's own space; z points to the player who works there.
    internal static readonly Vector3 CrankAt = new(.781f, 1.085f, .18f), ValveAt = new(-.66f, .98f, -.295f), KnobAt = new(.34f, .30f, .428f), NeedleAt = new(0f, .8014f, .381f),
        PaddleAt = new(.16f, .56f, -.10f), SpoutAt = new(-.16f, 1.262f, -.16f), HopperAt = new(.72f, 1.30f, -.06f), ChuteAt = new(.34f, .93f, -.06f), BucketAt = new(-.66f, .287f, .07f),
        OutletAt = new(-.62f, .53f, .07f), TapAt = new(0f, .540f, .35f), BungAt = new(0f, 1.106f, -.09f), MalletAt = new(-.52f, 0f, .30f), GrateAt = new(0f, .197f, .458f), CrateAt = new(.66f, .402f, .02f);
    internal const float KettleZ = -.04f, Slot = .092f, Bottom = .535f, Full = .845f;
    internal static readonly Quaternion PaddleRest = Quaternion.Euler(-10f, 0f, 14f), MalletRest = Quaternion.Euler(0f, 0f, -9f);

    internal sealed class Station
    {
        internal Cauldron Native = null!;
        internal Transform Root = null!;
        internal bool Kettle, Worked;
        internal readonly Dictionary<string, Transform> Parts = new();
        internal readonly List<Transform> Ears = new(), Bottles = new(), Flames = new(), Bubbles = new();
        internal readonly List<float> BubbleAge = new();
        internal Transform? Water, Stream;
        internal Light? Fire;
        internal Transform? Pile;
        internal AudioSource? Hum;
        internal float Seed, NextPuff, Gas, Spin, NextGlug, GlugAt = -9f;

        internal Transform? this[string part] => Parts.TryGetValue(part, out var found) && found != null ? found : null;
        internal Vector3 World(Vector3 local) => Root.TransformPoint(local);
    }

    private static readonly List<Station> Stations = new();

    internal static Station? Of(Cauldron native) => Stations.FirstOrDefault(s => s.Native != null && s.Native.Pointer == native.Pointer && s.Root != null);

    // -------------------------------------------------------------------------------------------------------------------
    // Building
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>Hides the cauldron and puts the kettle or the barrel in its place; also for the ghost while placing.</summary>
    internal static GameObject? Dress(Transform root, string id)
    {
        var known = root.Find(Part);
        if (known != null) return known.gameObject;
        var shown = root.Find("Cauldron");
        if (shown == null)
        {
            VanceStory.WarnOnce("brew-" + id, "Brewing: the vanilla cauldron under " + id + " is built differently; it keeps its look.");
            return null;
        }
        bool kettle = id == BrewStations.KettleId;
        var part = new GameObject(Part) { layer = shown.gameObject.layer };
        part.transform.SetParent(root, false);
        if (Whole(part.transform, kettle, null) == 0)
        {
            VanceStory.WarnOnce("brew-model", "Brewing: the models are missing; " + id + " looks like a cauldron.");
            Object.DestroyImmediate(part);
            return null;
        }
        // The vanilla parts keep their scripts; only what is drawn and what is in the way goes.
        for (int i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            if (child == part.transform || child.name is "Arrow" or "FootprintTiles" or "IntObj" or "Bounds") continue;
            foreach (var renderer in child.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
            foreach (var canvas in child.GetComponentsInChildren<Canvas>(true)) canvas.enabled = false;
            foreach (var light in child.GetComponentsInChildren<Light>(true)) light.enabled = false;
            foreach (var collider in child.GetComponentsInChildren<Collider>(true)) if (!collider.isTrigger) collider.enabled = false;
        }
        foreach (var name in new[] { "LiquidVisuals", "OutputVisuals" }) root.Find(name)?.gameObject.SetActive(false);
        return part;
    }

    // Everything of a station; with a station given the moving parts are kept there, else they only stand in place.
    private static int Whole(Transform parent, bool kettle, Station? station)
    {
        int put = 0;
        void Place(string name, Vector3 at, Quaternion turn, string? model = null)
        {
            var drawn = BreadModels.Put(model ?? name, parent, at, turn, 1f);
            if (drawn == null) return;
            put++;
            if (station != null) station.Parts[name] = drawn.transform;
        }
        if (kettle)
        {
            Place("kettle", Vector3.zero, Quaternion.identity);
            Place("crank", CrankAt, Quaternion.identity);
            Place("valve", ValveAt, Quaternion.identity);
            Place("knob", KnobAt, Quaternion.identity);
            Place("needle", NeedleAt, Quaternion.identity);
            Place("paddle", PaddleAt, PaddleRest);
        }
        else
        {
            Place("barrel", Vector3.zero, Quaternion.identity);
            Place("cork", TapAt, Quaternion.identity);
            Place("airlock", BungAt, Quaternion.identity);
            Place("airlockglass", BungAt, Quaternion.identity);
            Place("mallet", MalletAt, MalletRest);
            Place("crate", Vector3.zero, Quaternion.identity);
        }
        return put;
    }

    internal static void Appeared(Cauldron native, string id)
    {
        var root = native.transform;
        if (Of(native) != null) return;
        var old = root.Find(Part);
        if (old != null) Object.DestroyImmediate(old.gameObject);
        var part = Dress(root, id);
        if (part == null) return;
        for (int i = part.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(part.transform.GetChild(i).gameObject);
        bool kettle = id == BrewStations.KettleId;
        var station = new Station { Native = native, Root = part.transform, Kettle = kettle, Seed = Stations.Count * 5.7f };
        Whole(part.transform, kettle, station);
        if (kettle) KettleParts(station);
        else BarrelParts(station);
        // The game shows and hides a station with the distance; its own renderers must stay off when it comes back.
        var item = native.Cast<BuildableItem>();
        if (item.MeshesToCull != null) item.MeshesToCull.Clear();
        var culled = item.GameObjectsToCull;
        var longer = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<GameObject>((culled?.Length ?? 0) + 1);
        for (int i = 0; culled != null && i < culled.Length; i++) longer[i] = culled[i];
        longer[longer.Length - 1] = part;
        item.GameObjectsToCull = longer;
        Stations.Add(station);
        Show(station, 0f);
    }

    private static void KettleParts(Station s)
    {
        Solid(s.Root, new Vector3(0f, .245f, -.04f), new Vector3(.98f, .49f, .98f));
        Solid(s.Root, new Vector3(0f, .70f, KettleZ), new Vector3(.76f, .48f, .76f));
        Solid(s.Root, new Vector3(.72f, .70f, -.06f), new Vector3(.40f, 1.40f, .40f));
        Solid(s.Root, new Vector3(-.66f, .68f, -.40f), new Vector3(.10f, 1.36f, .10f));
        Solid(s.Root, new Vector3(-.66f, .26f, .07f), new Vector3(.34f, .52f, .30f));
        Keep(s, "mash", "mash", new Vector3(0f, Full, KettleZ), Quaternion.identity);
        Keep(s, "wort", "wort", BucketAt, Quaternion.identity);
        s.Water = Round(s.Root, "Water", new Vector3(0f, Full, KettleZ), .7f, .006f, Water);
        s.Pile = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
        s.Pile.name = "Grist";
        Object.Destroy(s.Pile.GetComponent<Collider>());
        s.Pile.SetParent(s.Root, false);
        s.Pile.GetComponent<MeshRenderer>().sharedMaterial = Grist;
        Heap(s, 0f);
        s.Stream = Round(s.Root, "Stream", SpoutAt, .022f, .3f, Water);
        for (int i = 0; i < BrewStations.EarsNeeded; i++)
        {
            var ear = BreadModels.Put("sheaf", s.Root, EarPlace(i), Quaternion.Euler(70f, i * 137f, 0f), .55f);
            if (ear != null) s.Ears.Add(ear.transform);
        }
        var flame = VanceTripKit.Glow("brew-gas", new Color(1f, .82f, .58f), 2.6f, VanceTripKit.Cached("offering-flame", BarnOfferingTrip.FlamePicture));
        for (int i = 0; i < 12; i++)
        {
            float a = i / 12f * Mathf.PI * 2f;
            s.Flames.Add(VanceTripKit.Panel(s.Root, "Flame", new Vector3(Mathf.Cos(a) * .13f, .18f, Mathf.Sin(a) * .13f + .02f), Vector3.back, new Vector2(.05f, .11f), flame).transform);
        }
        s.Fire = VanceTripKit.Lamp(s.Root, "Fire", new Vector3(0f, .2f, .25f), new Color(1f, .58f, .24f), 2.4f, 0f);
        for (int i = 0; i < 16; i++)
        {
            var bubble = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            bubble.name = "Bubble";
            Object.Destroy(bubble.GetComponent<Collider>());
            bubble.transform.SetParent(s.Root, false);
            bubble.GetComponent<MeshRenderer>().sharedMaterial = Foam;
            bubble.SetActive(false);
            s.Bubbles.Add(bubble.transform);
            s.BubbleAge.Add(-1f);
        }
    }

    private static void BarrelParts(Station s)
    {
        Solid(s.Root, new Vector3(0f, .74f, -.09f), new Vector3(.66f, .66f, .94f));
        Solid(s.Root, new Vector3(0f, .28f, -.09f), new Vector3(.78f, .56f, .66f));
        Solid(s.Root, new Vector3(CrateAt.x, .28f, CrateAt.z), new Vector3(.33f, .56f, .42f));
        Keep(s, "tap", "tap", TapAt, Quaternion.identity);
        Keep(s, "taphandle", "taphandle", TapAt + new Vector3(0f, .050f, .079f), Quaternion.identity);
        for (int i = 0; i < Beer.BottlesWithYeast; i++)
        {
            var bottle = BreadModels.Put("beer", s.Root, BottlePlace(i), Quaternion.Euler(0f, i * 47f % 40f - 20f, 0f), 1f);
            if (bottle != null) s.Bottles.Add(bottle.transform);
        }
        var glass = s["airlockglass"];
        if (glass != null) foreach (var renderer in glass.GetComponentsInChildren<MeshRenderer>(true)) renderer.sharedMaterial = VanceTripKit.Mat("brew-glass", new Color(.52f, .62f, .64f), .95f);
        s.Stream = Round(s.Root, "Stream", TapAt, .010f, .1f, Black);
    }

    private static void Keep(Station s, string key, string model, Vector3 at, Quaternion turn)
    {
        var drawn = BreadModels.Put(model, s.Root, at, turn, 1f);
        if (drawn != null) s.Parts[key] = drawn.transform;
    }

    internal static Vector3 BottlePlace(int i) => CrateAt + new Vector3((i % 3 - 1) * Slot, 0f, (1.5f - i / 3) * Slot);
    internal static Vector3 EarPlace(int i) => HopperAt + new Vector3(Mathf.Cos(i * 2.4f) * .07f, i * .012f, Mathf.Sin(i * 2.4f) * .07f);

    internal static Material Water => VanceTripKit.Mat("brew-water", new Color(.25f, .31f, .31f), .92f);

    // Clear water while it runs in, and the brown of the grain the longer it is stirred.
    internal static void Darken(Transform? water, float share)
    {
        if (water == null) return;
        var mashed = VanceTripKit.Mat("brew-mashed", Color.white, .85f);
        mashed.color = Color.Lerp(Water.color, new Color(.12f, .065f, .045f), Mathf.Clamp01(share * 1.5f));
        water.GetComponent<MeshRenderer>().sharedMaterial = mashed;
    }

    internal static Material Black => VanceTripKit.Mat("brew-black", new Color(.10f, .055f, .04f), .85f);
    internal static Material Foam => VanceTripKit.Mat("brew-foam", new Color(.70f, .55f, .38f), .35f);
    internal static Material Grist => VanceTripKit.Mat("brew-grist", new Color(.23f, .16f, .15f), .05f);
    internal static Material Wood => VanceTripKit.Mat("brew-wood", new Color(.48f, .32f, .19f), .1f);

    private static void Solid(Transform root, Vector3 centre, Vector3 size)
    {
        var go = new GameObject("Solid") { layer = root.gameObject.layer };
        go.transform.SetParent(root, false);
        go.transform.localPosition = centre;
        go.AddComponent<BoxCollider>().size = size;
    }

    internal static Transform Round(Transform parent, string name, Vector3 at, float wide, float tall, Material material)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = at;
        go.transform.localScale = new Vector3(wide, tall * .5f, wide);
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        go.SetActive(false);
        return go.transform;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // What the station shows
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>How wide the kettle is inside at a height.</summary>
    internal static float Inside(float y)
    {
        (float Y, float R)[] wall = { (.50f, 0f), (.52f, .31f), (.59f, .370f), (.67f, .394f), (.76f, .392f), (.88f, .366f), (.93f, .374f), (1.2f, .374f) };
        for (int i = 1; i < wall.Length; i++)
            if (y <= wall[i].Y) return Mathf.Lerp(wall[i - 1].R, wall[i].R, Mathf.InverseLerp(wall[i - 1].Y, wall[i].Y, y));
        return .374f;
    }

    /// <summary>Puts a liquid's surface at a height; hidden when wide is 0.</summary>
    internal static void Level(Transform? surface, float y, float wide = 1f, bool primitive = false)
    {
        if (surface == null) return;
        bool on = wide > .01f;
        if (surface.gameObject.activeSelf != on) surface.gameObject.SetActive(on);
        if (!on) return;
        float across = Inside(y) * 2f * wide * .995f;
        surface.localPosition = new Vector3(0f, y, KettleZ);
        surface.localScale = primitive ? new Vector3(across, .003f, across) : new Vector3(across, 1f, across);
    }

    internal static void On(Transform? part, bool on)
    {
        if (part != null && part.gameObject.activeSelf != on) part.gameObject.SetActive(on);
    }

    /// <summary>The ground rye on the kettle's floor below the chute, from nothing to all of it.</summary>
    internal static void Heap(Station s, float share)
    {
        if (s.Pile == null) return;
        On(s.Pile, share > .01f);
        float wide = .46f * Mathf.Pow(share, .4f);
        s.Pile.localPosition = new Vector3(.10f, Bottom - .01f, KettleZ);
        s.Pile.localScale = new Vector3(wide, .24f * Mathf.Pow(share, .7f), wide);
    }

    /// <summary>The gas flame from 0 to 1, turned to the eye.</summary>
    internal static void Burn(Station s, float gas, float dt)
    {
        s.Gas = Mathf.MoveTowards(s.Gas, gas, dt * 4f);
        var eye = VanceJuice.Eye;
        for (int i = 0; i < s.Flames.Count; i++)
        {
            var flame = s.Flames[i];
            On(flame, s.Gas > .02f);
            if (s.Gas <= .02f) continue;
            float tall = (.07f + .17f * s.Gas) * (.75f + .5f * Mathf.PerlinNoise(Time.time * 9f, s.Seed + i * 1.7f));
            var foot = s.Root.TransformPoint(new Vector3(Mathf.Cos(i / 12f * Mathf.PI * 2f) * .13f, .142f, Mathf.Sin(i / 12f * Mathf.PI * 2f) * .13f + .02f));
            flame.localScale = new Vector3(.05f + .02f * s.Gas, tall, 1f);
            flame.position = foot + Vector3.up * tall * .45f;
            var away = Vector3.ProjectOnPlane(foot - eye, Vector3.up);
            if (away.sqrMagnitude > .001f) flame.rotation = Quaternion.LookRotation(away, Vector3.up);
        }
        if (s.Fire != null) s.Fire.intensity = s.Gas * (2.6f + .7f * Mathf.PerlinNoise(Time.time * 7f, s.Seed));
    }

    /// <summary>Bubbles that swell and burst on the liquid; wild from 0 to 1.</summary>
    internal static void Boil(Station s, float y, float wild, float dt)
    {
        for (int i = 0; i < s.Bubbles.Count; i++)
        {
            var bubble = s.Bubbles[i];
            float age = s.BubbleAge[i];
            if (age < 0f)
            {
                if (wild <= .02f || UnityEngine.Random.value > wild * dt * 5f) continue;
                float a = UnityEngine.Random.value * Mathf.PI * 2f, d = Mathf.Sqrt(UnityEngine.Random.value) * Inside(y) * .88f;
                bubble.localPosition = new Vector3(Mathf.Cos(a) * d, y, KettleZ + Mathf.Sin(a) * d);
                s.BubbleAge[i] = 0f;
                On(bubble, true);
                continue;
            }
            age += dt * (1.4f + wild * 2f);
            if (age >= 1f)
            {
                s.BubbleAge[i] = -1f;
                On(bubble, false);
                continue;
            }
            s.BubbleAge[i] = age;
            float size = (.02f + .045f * wild) * Mathf.Sqrt(age) * (1f + (i % 5) * .15f);
            bubble.localScale = new Vector3(size, size * .7f, size);
        }
    }

    internal static void Needle(Station s, float heat)
    {
        var needle = s["needle"];
        // From the front the dial runs clockwise from the lower left to the lower right.
        if (needle != null) needle.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(135f, -135f, heat) * -1f);
    }

    internal static void Puff(Station s, Vector3 local, float scale) => VanceJuice.Burst(VanceJuice.Dirt.Steam, s.World(local), scale, 2.5f);

    internal static void Tick()
    {
        if (Stations.Count == 0) return;
        Stations.RemoveAll(s => s.Native == null || s.Root == null);
        var eye = VanceJuice.Eye;
        float dt = Time.deltaTime;
        foreach (var s in Stations)
        {
            if (s.Worked || !s.Root.gameObject.activeInHierarchy) continue;
            float far = (s.Root.position - eye).sqrMagnitude;
            if (far > 40f * 40f) continue;
            Show(s, dt);
            if (far < 12f * 12f) Live(s, dt);
        }
    }

    // What stands on it while nobody works there.
    private static void Show(Station s, float dt)
    {
        var native = s.Native;
        bool cooking = native.RemainingCookTime > 0;
        if (s.Kettle)
        {
            int ears = 0;
            foreach (var slot in native.IngredientSlots) ears += slot.Quantity;
            for (int i = 0; i < s.Ears.Count; i++) On(s.Ears[i], i < ears && !cooking);
            On(s["wort"], native.OutputSlot.Quantity > 0);
            On(s.Stream, false);
            Level(s.Water, Full, 0f, true);
            Level(s["mash"], Full - .02f, cooking ? 1f : 0f);
            float heat = cooking ? .35f + .35f * Mathf.Clamp01(native.RemainingCookTime / (float)BrewStations.KettleMinutes) : .06f;
            Needle(s, heat + .01f * Mathf.PerlinNoise(Time.time * 2f, s.Seed));
            Burn(s, cooking ? .35f : 0f, dt);
            Boil(s, Full - .02f, cooking ? .35f : 0f, dt);
            if (cooking && s["mash"] is { } mash) mash.Rotate(0f, dt * 7f, 0f, Space.Self);
            return;
        }
        int bottles = native.OutputSlot.Quantity;
        bool young = BrewStations.WaitsForTap(native), tapped = bottles > 0 || young && cooking;
        On(s["cork"], !tapped);
        On(s["tap"], tapped);
        On(s["taphandle"], tapped);
        On(s["airlock"], cooking || young || tapped);
        On(s["airlockglass"], cooking || young || tapped);
        On(s.Stream, false);
        for (int i = 0; i < s.Bottles.Count; i++) On(s.Bottles[i], i < bottles);
    }

    // The small noises: steam over the kettle, the airlock's glug on the barrel.
    private static void Live(Station s, float dt)
    {
        bool cooking = s.Native.RemainingCookTime > 0;
        float now = Time.time;
        if (s.Kettle)
        {
            if (cooking && now >= s.NextPuff)
            {
                s.NextPuff = now + UnityEngine.Random.Range(1.3f, 2.4f);
                Puff(s, new Vector3(UnityEngine.Random.Range(-.15f, .15f), .98f, KettleZ), .7f);
            }
            Loop(s, cooking ? "Pot of liquid boil loop" : null, .22f);
            return;
        }
        var glass = s["airlockglass"];
        if (!cooking || BrewStations.WaitsForTap(s.Native) || glass == null) return;
        if (now >= s.NextGlug)
        {
            s.NextGlug = now + UnityEngine.Random.Range(1.1f, 3.6f);
            s.GlugAt = now;
            VanceJuice.Sound(s.World(BungAt), .28f, VanceSounds.Kind.Gulp, UnityEngine.Random.Range(1.5f, 2.1f));
        }
        float age = now - s.GlugAt;
        float hop = age < .35f ? Mathf.Sin(age / .35f * Mathf.PI) : 0f;
        glass.localPosition = BungAt + Vector3.up * hop * .012f;
        glass.localScale = new Vector3(1f + hop * .10f, 1f - hop * .06f, 1f + hop * .10f);
    }

    /// <summary>One looping sound at the station; null ends it.</summary>
    internal static void Loop(Station s, string? clip, float volume, float pitch = 1f)
    {
        if (s.Hum != null && (clip == null || !s.Hum.name.EndsWith(clip, StringComparison.Ordinal)))
        {
            Object.Destroy(s.Hum.gameObject);
            s.Hum = null;
        }
        if (clip == null) return;
        if (s.Hum == null)
        {
            s.Hum = VanceTripKit.Play(clip, s.Root, new Vector3(0f, .8f, 0f), volume, true);
            if (s.Hum == null) return;
        }
        s.Hum.volume = volume;
        s.Hum.pitch = pitch;
    }

    internal static void Reset() => Stations.Clear();

    internal static string Describe() => "models: " + string.Join(", ", Stations.Where(s => s.Root != null).Select(s => (s.Kettle ? "kettle" : "barrel") + " " + s.Parts.Count + " parts, ears "
        + s.Ears.Count(e => e.gameObject.activeSelf) + ", bottles " + s.Bottles.Count(b => b.gameObject.activeSelf) + ", " + string.Join("+", s.Parts.Where(p => p.Value != null && p.Value.gameObject.activeSelf).Select(p => p.Key))));
}
