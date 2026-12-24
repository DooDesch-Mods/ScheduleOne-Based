using Based.Content.MotelRoom;
using Based.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.PlayerScripts;
using S1API.Building;
using S1API.Items;
using S1API.Items.Buildable;
using S1API.Shops;
using UnityEngine;
using Listing = Il2CppScheduleOne.UI.Phone.PhoneShopInterface.Listing;
using NativeRegistry = Il2CppScheduleOne.Registry;
using NativeStorable = Il2CppScheduleOne.ItemFramework.StorableItemDefinition;
using NativeSupplier = Il2CppScheduleOne.Economy.Supplier;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// The old church's furniture for any property: a candle stand that switches on and off like the floor lamp it is made from,
// and an inverted cross that hangs like a picture. Both are S1API copies of the vanilla items, so placing, saving and co-op
// are the game's own; only what is drawn is swapped when an item or its placing ghost appears. Mr. Vance sells them once the
// first offering is over.
internal static class BarnDecor
{
    // Saved with placed items and inventories; never rename them.
    internal const string StandId = "based_candlestand", CrossId = "based_invertedcross";
    internal const float StandPrice = 25f, CrossPrice = 20f;

    /// <summary>The wicks of the stand's five candles (TIPS in make_models.py).</summary>
    internal static readonly Vector3[] Tips = { new(0f, 1.46f, 0f), new(.20f, 1.33f, 0f), new(-.20f, 1.36f, 0f), new(.36f, 1.20f, 0f), new(-.36f, 1.16f, 0f) };

    private const string Part = "Based_BarnDecor";
    // The models face -z with their backs at z 0; a picture faces +z. Turned about x, the cross hangs upside down.
    private static readonly Quaternion Hanging = Quaternion.Euler(180f, 0f, 0f);
    // The back stands a little inside the wall.
    private static readonly Vector3 OnWall = new(0f, 0f, -.004f);

    private sealed class Stand
    {
        internal ToggleableItem Item = null!;
        internal GameObject Flames = null!;
        internal readonly List<Transform> Quads = new();
        internal float Seed;
    }

    private static readonly Dictionary<string, S1API.Items.Buildable.BuildableItemDefinition> Kept = new();
    private static readonly Dictionary<string, Il2CppScheduleOne.ItemFramework.ItemDefinition> Built = new();
    private static readonly List<Stand> Stands = new();
    private static bool _listening, _failed;
    private static float _next;
    private static string _sold = "not yet";

    // -------------------------------------------------------------------------------------------------------------------
    // The items
    // -------------------------------------------------------------------------------------------------------------------

    // With every Main scene, before the save's items are read: the game drops runtime items at each scene change.
    internal static void Register()
    {
        if (_failed) return;
        if (!_listening)
        {
            _listening = true;
            BuildEvents.OnBuildableItemInitialized += Appeared;
        }
        if (Built.Count == 0)
        {
            try
            {
                Build(StandId, "floorlamp", "Candle Stand", "Wrought iron with five candles, from the old church.", ItemCategory.Lighting, "candlestand", StandPrice);
                Build(CrossId, "artworkmenace", "Inverted Cross", "Two hewn beams and a rope, from the old church. It hangs the right way round.", ItemCategory.Decoration, "cross", CrossPrice);
            }
            catch (Exception error)
            {
                _failed = true;
                Mod.Error("Barn decor could not be built; Mr. Vance does not sell it: " + error);
                return;
            }
        }
        int back = 0;
        foreach (var pair in Built)
        {
            if (pair.Value == null) { Mod.Error("Barn decor: " + pair.Key + " lost its definition after the scene change."); continue; }
            if (NativeRegistry.ItemExists(pair.Key)) continue;
            NativeRegistry.Instance.AddToRegistry(pair.Value);
            back++;
        }
        Mod.Log("Barn decor registered: " + string.Join(", ", Built.Keys) + ", " + back + " put back into the registry.");
    }

    private static void Build(string id, string source, string name, string description, ItemCategory category, string model, float price)
    {
        var builder = S1API.Items.Buildable.BuildableItemCreator.CloneFrom(source).WithBasicInfo(id, Text.T(name), Text.T(description), category).WithPricing(price);
        var icon = BreadModels.Icon(model);
        if (icon != null) builder.WithIcon(icon);
        builder.WithGhostVisual(ghost => Dress(ghost, id) ?? throw new InvalidOperationException("the ghost of " + id + " took no model"));
        Kept[id] = builder.Build();
        var native = NativeRegistry.GetItem(id) ?? throw new InvalidOperationException(id + " is missing from the registry after its build");
        native.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Built[id] = native;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // What is drawn
    // -------------------------------------------------------------------------------------------------------------------

    // Swaps the vanilla model below its own child, which the game switches off as a whole when the item is out of sight.
    private static GameObject? Dress(Transform root, string id)
    {
        var known = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == Part);
        if (known != null) return known.gameObject;
        bool stand = id == StandId;
        var shown = root.Find(stand ? "Floor lamp" : "Picture frame (vertical)");
        if (shown == null)
        {
            VanceStory.WarnOnce("decor-" + id, "Barn decor: the vanilla item under " + id + " is built differently; it keeps its look.");
            return null;
        }
        foreach (var renderer in shown.GetComponentsInChildren<MeshRenderer>(true)) renderer.enabled = false;
        var label = root.Find("Name");
        if (label != null) label.gameObject.SetActive(false);
        foreach (var head in shown.GetComponentsInChildren<MeshCollider>(true)) head.enabled = false;
        var part = new GameObject(Part);
        part.transform.SetParent(root, false);
        var drawn = stand ? BreadModels.Put("candlestand", part.transform, Vector3.zero, Quaternion.identity, 1f) : BreadModels.Put("cross", part.transform, OnWall, Hanging, 1f);
        if (drawn == null) VanceStory.WarnOnce("decor-model", "Barn decor: the models are missing; " + id + " shows nothing.");
        part.transform.SetParent(shown, true);
        return part;
    }

    // Runs for every placed item in the world, on the host and on clients, when it is built and when it is loaded.
    private static void Appeared(BuildEventArgs args)
    {
        string? id = args.ItemId;
        if (id != StandId && id != CrossId || args.GameObject == null) return;
        var root = args.GameObject.transform;
        var part = Dress(root, id!);
        if (part == null) return;
        if (id == CrossId)
        {
            // The game switches these renderers back on when the item comes into sight.
            var item = args.GameObject.GetComponent<BuildableItem>();
            if (item != null && item.MeshesToCull != null) item.MeshesToCull.Clear();
            return;
        }
        var lamp = args.GameObject.GetComponent<ToggleableItem>();
        if (lamp == null) { Mod.Warn("Barn decor: a candle stand without the lamp's switch stays dark."); return; }
        if (Stands.Any(s => s.Item != null && s.Item.Pointer == lamp.Pointer)) return;
        foreach (var light in part.transform.parent.GetComponentsInChildren<Light>(true))
        {
            light.transform.position = root.position + root.up * 1.52f;
            light.color = new Color(1f, .68f, .36f);
        }
        var stand = new Stand { Item = lamp, Flames = new GameObject("Flames"), Seed = Stands.Count * 7.3f };
        stand.Flames.transform.SetParent(part.transform, false);
        var fire = VanceTripKit.Glow("candle-flame", new Color(1f, .74f, .40f), 2.6f, VanceTripKit.Cached("offering-flame", BarnOfferingTrip.FlamePicture));
        foreach (var tip in Tips) stand.Quads.Add(VanceTripKit.Panel(stand.Flames.transform, "Flame", tip, Vector3.back, new Vector2(.042f, .09f), fire).transform);
        stand.Flames.SetActive(lamp.IsOn);
        Stands.Add(stand);
    }

    /// <summary>Every frame: the flames of lit stands near the player turn to the eye and flicker.</summary>
    internal static void Tick()
    {
        if (Time.unscaledTime >= _next)
        {
            _next = Time.unscaledTime + 2f;
            Stands.RemoveAll(s => s.Item == null || s.Flames == null);
            Sell();
        }
        if (Stands.Count == 0 || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform.position;
        float now = Time.time;
        foreach (var stand in Stands)
        {
            if (stand.Item == null || stand.Flames == null) continue;
            bool lit = stand.Item.IsOn;
            if (stand.Flames.activeSelf != lit) stand.Flames.SetActive(lit);
            var root = stand.Flames.transform;
            if (!lit || (root.position - eye).sqrMagnitude > 30f * 30f) continue;
            for (int i = 0; i < stand.Quads.Count; i++)
            {
                float tall = .09f * (.78f + .44f * Mathf.PerlinNoise(now * 3.1f, stand.Seed + i * 1.9f));
                var foot = root.TransformPoint(Tips[i]);
                var away = Vector3.ProjectOnPlane(foot - eye, Vector3.up);
                stand.Quads[i].localScale = new Vector3(.042f, tall, 1f);
                stand.Quads[i].position = foot + Vector3.up * (tall * .42f);
                if (away.sqrMagnitude > .001f) stand.Quads[i].rotation = Quaternion.LookRotation(away, Vector3.up);
            }
        }
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Mr. Vance's shop
    // -------------------------------------------------------------------------------------------------------------------

    // Both of his lists: the dead drop order on the phone reads the first every time it opens, his shop at a meeting the second.
    private static void Sell()
    {
        if (_failed || Runtime.StorySwitch.Off || !BarnOffering.Held) return;
        var supplier = MotelVance.Native?.TryCast<NativeSupplier>();
        var data = supplier?.SupplierData;
        if (supplier == null || data == null || data.DeliveryShopListings == null) { _sold = "no supplier"; return; }
        var listed = data.DeliveryShopListings;
        var missing = Built.Where(b => b.Value != null && !listed.Any(l => l?.Item != null && l.Item.ID == b.Key)).ToList();
        if (missing.Count > 0)
        {
            var longer = new Il2CppReferenceArray<Listing>(listed.Length + missing.Count);
            for (int i = 0; i < listed.Length; i++) longer[i] = listed[i];
            for (int i = 0; i < missing.Count; i++) longer[listed.Length + i] = new Listing(missing[i].Value.Cast<NativeStorable>());
            data.DeliveryShopListings = longer;
            Mod.Log("Barn decor: Mr. Vance takes orders for " + string.Join(", ", missing.Select(m => m.Key)) + " (" + longer.Length + " goods).");
        }
        _sold = "orders";
        if (supplier.Shop == null) return;
        var shop = ShopManager.GetShopByName(supplier.Shop.ShopName);
        if (shop == null) return;
        foreach (var pair in Kept)
            if (!shop.HasItem(pair.Key)) Mod.Log("Barn decor: " + pair.Key + (shop.AddItem(pair.Value) ? " lies" : " could not be put") + " in Mr. Vance's shop.");
        _sold = "orders and shop";
    }

    internal static void Reset()
    {
        Stands.Clear();
        _next = 0f;
        _sold = "not yet";
    }

    internal static string Describe() => "decor: registry " + NativeRegistry.ItemExists(StandId) + "/" + NativeRegistry.ItemExists(CrossId) + ", stands " + Stands.Count
        + " lit " + Stands.Count(s => s.Item != null && s.Item.IsOn) + ", crosses " + Object.FindObjectsOfType<SurfaceItem>().Count(s => s.ItemInstance != null && s.ItemInstance.ID == CrossId)
        + ", sold " + _sold;
}
