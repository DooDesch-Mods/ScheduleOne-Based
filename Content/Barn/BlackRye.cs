using Based.Content.MotelRoom;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Growing;
using Il2CppScheduleOne.StationFramework;
using UnityEngine;
using Object = UnityEngine.Object;
using NativeItem = Il2CppScheduleOne.ItemFramework.ItemDefinition;
using NativeQualityItem = Il2CppScheduleOne.ItemFramework.QualityItemDefinition;
using NativeRegistry = Il2CppScheduleOne.Registry;
using NativeStorable = Il2CppScheduleOne.ItemFramework.StorableItemDefinition;
using Pot = Il2CppScheduleOne.ObjectScripts.Pot;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// Black rye: the seed from the sack in the Barn's cellar, the plant and its ears. All three are copies of the game's coca
// chain (seed, plant, leaf), because a plant's script decides what a harvest gives and the coca plant hands out whatever its
// harvestable names. The ears go into the lab oven like cocaine base does and come out as Daily Bread (DailyBread.cs).
// S1API has builders for seeds and quality items, but none for a plant with its own growth stages; the three definitions
// hang on each other, so they are made in one place.
internal static class BlackRye
{
    // Saved in inventories, pots and ovens; never rename them.
    internal const string SeedId = "based_ryeseed", EarId = "based_blackrye";

    // The game's coca plant needs 36 hours and gives 12 leaves; OG Kush 9 hours for 12 buds.
    internal const int GrowHours = 24, Ears = 8, EarsAfterOffering = 12;
    // Minutes in the lab oven, the same as cocaine base.
    private const int BakeMinutes = 360;
    // Set once the first seeds were taken; employees are offered the seed from then on.
    internal const string FoundFact = "barn.ryefound";
    // Set by the offering in the Barn (more ears per plant).
    internal const string YieldFact = "barn.ryeyield";

    private static SeedDefinition? _seed;
    private static NativeQualityItem? _ear;
    private static CocaPlant? _plant;
    private static CookableModule? _bake;
    private static bool _failed;
    private static string _outcome = "not built";
    private static float _next;
    private static bool _offered;
    private static readonly Dictionary<string, (string Name, string Description)> ItemTexts = new();

    internal static bool Found => Mod.Engine.GetFact(FoundFact).Value > 0;
    internal static int EarsPerPlant => Mod.Engine.GetFact(YieldFact).Value > 0 ? EarsAfterOffering : Ears;

    // With every Main scene, before the save's items are read: the game drops runtime items at each scene change.
    internal static void Register()
    {
        if (_failed) return;
        if (_seed == null || _ear == null)
        {
            try { Build(); }
            catch (Exception error)
            {
                _failed = true;
                _outcome = "failed";
                Mod.Error("Black rye could not be built; the seed sack stays closed: " + error);
                return;
            }
        }
        int back = 0;
        foreach (var item in new NativeItem[] { _seed!, _ear! })
        {
            if (!NativeRegistry.ItemExists(item.ID))
            {
                NativeRegistry.Instance.AddToRegistry(item);
                back++;
            }
            ApplyRegisteredText(item);
        }
        Mod.Log("Black rye registered: " + _outcome + ", " + back + " item(s) put into the registry.");
    }

    internal static CookableModule? Baking => _bake;

    internal static bool Ready => !_failed && _seed != null && _ear != null;

    /// <summary>The oven turns an ear into this item.</summary>
    internal static void BakesInto(NativeStorable bread)
    {
        if (_bake == null) { Mod.Error("Black rye: no oven module on the ears; they cannot be baked."); return; }
        _bake.Product = bread;
    }

    private static T Vanilla<T>(string id) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase =>
        NativeRegistry.GetItem(id)?.TryCast<T>() ?? throw new InvalidOperationException("the game's item " + id + " is not in the registry or not a " + typeof(T).Name);

    private static void Build()
    {
        var cocaSeed = Vanilla<SeedDefinition>("cocaseed");
        var leaf = Vanilla<NativeQualityItem>("cocaleaf");
        var paste = Vanilla<NativeStorable>("cocainebase");
        if (cocaSeed.PlantPrefab == null) throw new InvalidOperationException("the coca seed has no plant");

        var ear = Object.Instantiate(leaf);
        Name(ear, EarId, "Black Rye", "An ear of black rye. Something else grows between the grains. Bake it in a lab oven.", "rye");
        ear.StoredItem = Dressed(leaf.StoredItem, "stored", "sheaf", new Vector3(0f, .002f, 0f), Quaternion.Euler(0f, 45f, 0f), .62f);
        ear.Equippable = Dressed(leaf.Equippable, "held", "sheaf", new Vector3(0f, -.01f, .01f), Quaternion.identity, .85f);
        ear.StationItem = OvenItem(paste);
        _ear = ear;

        _plant = Plant(cocaSeed.PlantPrefab, ear);
        var seed = Object.Instantiate(cocaSeed);
        Name(seed, SeedId, "Black Rye Seed", "Rye from a sack in the Barn's cellar. The sack says 1971. Grows in any pot.", "seed");
        seed.PlantPrefab = _plant;
        _plant.SeedDefinition = seed;
        seed.FunctionSeedPrefab = Vial(cocaSeed.FunctionSeedPrefab, "vial");
        seed.StoredItem = Vial(cocaSeed.StoredItem, "seed-stored");
        seed.Equippable = Vial(cocaSeed.Equippable, "seed-held");
        var sowing = seed.Equippable != null ? seed.Equippable.TryCast<Il2CppScheduleOne.Equipping.Equippable_Seed>() : null;
        if (sowing != null) sowing.Seed = seed;
        else Mod.Error("Black rye: the seed's hand model has no sowing script; it cannot be sown by hand.");
        _seed = seed;
        _outcome = "grows " + GrowHours + " h, " + Ears + " ears, " + EarsAfterOffering + " after the offering";
    }

    internal static void Name(NativeStorable item, string id, string name, string description, string icon)
    {
        item.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        item.name = id;
        if (!DooDesch.Compat.GameCompat.Set(item, id, "_id", "ID") || item.ID != id)
            throw new InvalidOperationException("could not assign the native item id " + id);
        ItemTexts[id] = (name, description);
        // 0.4.8 item getters read LocalizedString. After registration use S1API's display-text contract.
        if (!DooDesch.Compat.GameCompat.Is048)
        {
            DooDesch.Compat.GameCompat.Set(item, Text.T(name), "Name");
            DooDesch.Compat.GameCompat.Set(item, Text.T(description), "Description");
        }
        var sprite = BreadModels.Icon(icon);
        // 0.4.8 made Icon get-only over _icon; 0.4.7 has only the public Icon field.
        if (sprite != null) DooDesch.Compat.GameCompat.Set(item, sprite, "_icon", "Icon");
    }

    internal static void ApplyRegisteredText(NativeItem item)
    {
        if (!DooDesch.Compat.GameCompat.Is048 || !ItemTexts.TryGetValue(item.ID, out var text)) return;
        var registered = NativeRegistry.GetItem(item.ID);
        if (registered == null || registered.Pointer != item.Pointer)
        {
            Mod.Warn("The item " + item.ID + " was not registered from the expected definition; its text is unchanged.");
            return;
        }
        var definition = S1API.Items.ItemManager.GetDefinition(item.ID);
        if (definition == null) { Mod.Warn("S1API could not resolve the registered item " + item.ID); return; }
        definition.Name = Text.T(text.Name);
        definition.Description = Text.T(text.Description);
    }

    // A copy of a vanilla prefab that shows one of the rye models instead of its own.
    internal static T Dressed<T>(T original, string part, string model, Vector3 at, Quaternion turn, float scale) where T : Component
    {
        if (original == null || BreadModels.Node(model) == null) return original!;
        var copy = BreadModels.Copy(original.gameObject, EarId + "-" + part);
        BreadModels.Strip(copy);
        BreadModels.Put(model, copy.transform, at, turn, scale);
        return copy.GetComponent<T>();
    }

    // The ear on the oven's tray: the cocaine base's piece with its rigidbody and its cook settings.
    private static StationItem OvenItem(NativeStorable paste)
    {
        if (paste.StationItem == null) throw new InvalidOperationException("the cocaine base has no station item");
        var copy = BreadModels.Copy(paste.StationItem.gameObject, EarId + "-station");
        var item = copy.GetComponent<StationItem>();
        _bake = copy.GetComponentInChildren<CookableModule>(true) ?? throw new InvalidOperationException("the cocaine base's station item cannot be cooked");
        _bake.CookTime = BakeMinutes;
        _bake.ProductQuantity = 1;
        _bake.LiquidColor = new Color(.20f, .13f, .08f, .6f);
        _bake.SolidColor = new Color(.13f, .08f, .05f, .6f);
        var body = copy.GetComponentInChildren<Rigidbody>(true);
        var box = body != null ? body.GetComponent<BoxCollider>() : null;
        if (body != null && box != null && BreadModels.Node("kernel") != null)
        {
            BreadModels.Strip(copy);
            const float size = .78f;
            float own = body.transform.localScale.x;
            BreadModels.Put("kernel", body.transform, new Vector3(0f, -.012f * size / own, 0f), Quaternion.identity, size / own);
            box.center = Vector3.zero;
            box.size = new Vector3(.026f, .024f, .108f) * (size / own);
        }
        else Mod.Warn("Black rye: the oven piece keeps the look of cocaine base (" + (body == null ? "no rigidbody" : box == null ? "no box" : "no model") + ").");
        if (_bake.ProductShardPrefab != null && BreadModels.Node("loaf") != null)
        {
            var shard = BreadModels.Copy(_bake.ProductShardPrefab.gameObject, "based_dailybread-chunk");
            // An employee's finished loaves jump onto the tray; the player cuts them himself (BreadLoaves). The shard only falls; without the product's own script it is a plain piece.
            foreach (var script in shard.GetComponentsInChildren<MonoBehaviour>(true)) if (script != null) Object.DestroyImmediate(script);
            BreadModels.Strip(shard);
            BreadModels.Put("loaf", shard.transform, new Vector3(0f, -.012f, 0f), Quaternion.identity, .45f);
            _bake.ProductShardPrefab = shard.GetComponent<Rigidbody>();
        }
        return item;
    }

    // The seed's vial with its own paper label and black seed.
    private static T Vial<T>(T original, string part) where T : Component
    {
        if (original == null) return original!;
        var copy = BreadModels.Copy(original.gameObject, SeedId + "-" + part);
        var label = BreadModels.Texture("seed-label");
        int painted = 0;
        foreach (var renderer in copy.GetComponentsInChildren<MeshRenderer>(true))
        {
            var material = renderer.sharedMaterial;
            if (material == null) continue;
            if (material.name.StartsWith("coca seed label", StringComparison.Ordinal))
            {
                if (label != null) { renderer.sharedMaterial = Tinted(material, Color.white, label); painted++; }
            }
            else if (material.name.StartsWith("coca seed inner", StringComparison.Ordinal)) { renderer.sharedMaterial = Tinted(material, new Color(.10f, .07f, .11f), null); painted++; }
            else if (material.name.StartsWith("coca seed", StringComparison.Ordinal)) { renderer.sharedMaterial = Tinted(material, new Color(.16f, .11f, .17f), null); painted++; }
        }
        if (painted == 0) Mod.Warn("Black rye: the vial '" + part + "' took no paint; it looks like coca seed.");
        return copy.GetComponent<T>();
    }

    private static readonly Dictionary<string, Material> Paints = new();

    private static Material Tinted(Material vanilla, Color colour, Texture2D? texture)
    {
        if (Paints.TryGetValue(vanilla.name, out var known) && known != null) return known;
        var paint = new Material(vanilla) { name = "Based_rye_" + vanilla.name };
        paint.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        foreach (string slot in new[] { "_BaseColor", "_Color" }) if (paint.HasProperty(slot)) paint.SetColor(slot, colour);
        if (texture != null)
            foreach (string slot in new[] { "_BaseMap", "_MainTex" }) if (paint.HasProperty(slot)) paint.SetTexture(slot, texture);
        return Paints[vanilla.name] = paint;
    }

    // The coca plant with rye in every growth stage. The last stage keeps its sites, one per ear: the game switches on as many
    // of them as the harvest gives.
    private static CocaPlant Plant(Plant original, NativeStorable ear)
    {
        var copy = BreadModels.Copy(original.gameObject, "based_blackrye-plant");
        var plant = copy.GetComponent<CocaPlant>() ?? throw new InvalidOperationException("the coca seed's plant is no coca plant");
        plant.GrowthTime = GrowHours;
        plant.BaseYieldQuantity = Ears;
        plant.HarvestTarget = Text.T("ears");
        var harvestable = BreadModels.Copy(plant.Harvestable.gameObject, "based_blackrye-harvest").GetComponent<PlantHarvestable>();
        harvestable.Product = ear;
        plant.Harvestable = harvestable;
        foreach (var site in copy.GetComponentsInChildren<PlantHarvestable>(true)) site.Product = ear;
        if (BreadModels.Node("rye-1") == null) return plant;

        int stages = plant.GrowthStages.Length;
        const int models = 12;
        for (int i = 0; i < stages; i++)
        {
            var stage = plant.GrowthStages[i];
            bool last = i == stages - 1;
            BreadModels.Strip(stage.gameObject);
            // The model stands in metres, whatever the plant's own model root is scaled to.
            float own = stage.transform.lossyScale.y;
            float scale = own > .001f ? 1f / own : 1f;
            int model = last ? models : Mathf.Clamp(Mathf.RoundToInt((i + 1f) / stages * models), 1, models - 1);
            BreadModels.Put("rye-" + model, stage.transform, Vector3.zero, Quaternion.identity, scale);
            if (last) Sites(stage, scale);
        }
        return plant;
    }

    private static void Sites(PlantGrowthStage stage, float scale)
    {
        int placed = 0;
        for (int i = 0; i < stage.GrowthSites.Length; i++)
        {
            var site = stage.GrowthSites[i];
            var place = BreadModels.Node("ear-" + i.ToString("00"));
            var harvestable = site != null ? site.GetComponentInChildren<PlantHarvestable>(true) : null;
            if (site == null || place == null || harvestable == null) continue;
            site.SetParent(stage.transform, false);
            site.localPosition = place.localPosition * scale;
            site.localRotation = place.localRotation;
            site.localScale = Vector3.one * scale;
            var holder = harvestable.transform;
            holder.localPosition = Vector3.zero;
            holder.localRotation = Quaternion.identity;
            holder.localScale = Vector3.one;
            for (int c = holder.childCount - 1; c >= 0; c--) Object.DestroyImmediate(holder.GetChild(c).gameObject);
            var drawn = BreadModels.Put(place.name, holder, Vector3.zero, Quaternion.identity, 1f);
            if (drawn == null) continue;
            // Wider than the ear, so the shears find it.
            var box = drawn.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, .115f, 0f);
            box.size = new Vector3(.055f, .17f, .055f);
            placed++;
        }
        if (placed < EarsAfterOffering) Mod.Error("Black rye: only " + placed + " of " + stage.GrowthSites.Length + " ears found their place on the plant.");
    }

    // -------------------------------------------------------------------------------------------------------------------
    // In the running game
    // -------------------------------------------------------------------------------------------------------------------

    internal static void Tick()
    {
        if (Time.unscaledTime < _next || !Ready) return;
        _next = Time.unscaledTime + 2f;
        Offer();
        SetYield();
    }

    // Botanists choose from the game's list of seeds, and every pot copied that list when it was built.
    private static void Offer()
    {
        if (_offered || !Found || !Singleton<Il2CppScheduleOne.Management.ManagementUtilities>.InstanceExists) return;
        var seeds = Singleton<Il2CppScheduleOne.Management.ManagementUtilities>.Instance.Seeds;
        if (seeds == null) return;
        _offered = true;
        for (int i = 0; i < seeds.Count; i++) if (seeds[i] != null && seeds[i].ID == SeedId) return;
        seeds.Add(_seed!);
        int pots = 0;
        foreach (var pot in Object.FindObjectsOfType<Pot>(true))
        {
            var options = pot.Configuration?.TryCast<Il2CppScheduleOne.Management.PotConfiguration>()?.Seed?.Options;
            if (options == null) continue;
            options.Add(_seed!);
            pots++;
        }
        Mod.Log("Black rye: employees can sow it, " + pots + " pot(s) offer the seed.");
    }

    // The host reads the yield at the moment a plant is grown, so plants that stand already follow as well.
    private static void SetYield()
    {
        int ears = EarsPerPlant;
        if (_plant == null || _plant.BaseYieldQuantity == ears) return;
        _plant.BaseYieldQuantity = ears;
        int standing = 0;
        foreach (var plant in Object.FindObjectsOfType<CocaPlant>(true))
        {
            if (plant.SeedDefinition == null || plant.SeedDefinition.ID != SeedId) continue;
            plant.BaseYieldQuantity = ears;
            standing++;
        }
        Mod.Log("Black rye: " + ears + " ears per plant, " + standing + " standing plant(s) changed.");
    }

    internal static void Reset()
    {
        _next = 0;
        _offered = false;
    }

    internal static string Describe() => "black rye: " + _outcome + ", found " + Found + ", offered to employees " + _offered + ", ears per plant " + EarsPerPlant
        + ", bakes into " + (_bake != null && _bake.Product != null ? _bake.Product.ID : "nothing")
        + ", registry " + NativeRegistry.ItemExists(SeedId) + "/" + NativeRegistry.ItemExists(EarId);
}
