using HarmonyLib;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using S1API.Console;
using S1API.Items;
using S1API.Lifecycle;
using S1API.Products;
using S1API.Properties;
using UnityEngine;
using Object = UnityEngine.Object;
using EQuality = Il2CppScheduleOne.ItemFramework.EQuality;
using NativeInstance = Il2CppScheduleOne.ItemFramework.ItemInstance;
using NativeItem = Il2CppScheduleOne.ItemFramework.ItemDefinition;
using NativePackaging = Il2CppScheduleOne.Product.Packaging.PackagingDefinition;
using NativeProduct = Il2CppScheduleOne.Product.ProductItemInstance;
using NativeQualityInstance = Il2CppScheduleOne.ItemFramework.QualityItemInstance;
using NativeQualityItem = Il2CppScheduleOne.ItemFramework.QualityItemDefinition;
using NativeRegistry = Il2CppScheduleOne.Registry;
using NativeStorable = Il2CppScheduleOne.ItemFramework.StorableItemDefinition;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// Last Rites, the beer brewed from black rye (BrewStations.cs): the wort between kettle and barrel, the young beer that waits
// in the barrel, the bottle and the drink itself. The drink is a product kind of its own through S1API, like Daily Bread. The
// bottle is a packaging of the mod, a copy of the game's baggie: customers only take packaged goods, and what holds a single
// piece can be used straight from the hand.
internal static class Beer
{
    // Saved in inventories, stations, listings and deals; never rename them.
    internal const string WortId = "based_blackwort", YoungId = "based_youngbeer", BottleId = "based_beerbottle";
    internal const string ProductId = "based:last-rites", KindId = "based:beer", EffectId = "based_anthonysfire", ConsoleName = "lastrites";
    private const string Owner = "based", Name = "Last Rites", About = "Pitch-black rye beer. The label is painted by hand and says 1971.";

    internal const int Price = 140, Bottles_ = 8, BottlesWithYeast = 12;
    // Mr. Vance's yeast of 1971, his thanks for the supper.
    internal const string YeastFact = "barn.yeast";
    private const float Addictiveness = .35f;
    private const int PlayerSeconds = 240, CustomerSeconds = 240;

    private static NativeQualityItem? _wort, _young;
    private static NativePackaging? _bottle;
    private static CustomProductDefinition? _product;
    private static NativeStorable? _native;
    private static Sprite? _icon;
    private static bool _listening, _failed;
    private static string _outcome = "not built";
    private static float _next;

    internal static bool HasYeast => Mod.Engine.GetFact(YeastFact).Value > 0;
    internal static int PerBarrel => HasYeast ? BottlesWithYeast : Bottles_;

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        // Products have to stand before the save's items and the product list are read.
        GameLifecycle.OnPreLoad += RegisterProduct;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The items
    // -------------------------------------------------------------------------------------------------------------------

    // With every Main scene, before the save's items are read: the game drops runtime items at each scene change.
    internal static void Register()
    {
        if (_failed) return;
        if (_wort == null || _young == null || _bottle == null)
        {
            try { BuildItems(); }
            catch (Exception error)
            {
                _failed = true;
                _outcome = "failed";
                Mod.Error("The beer's wort and bottle could not be built; nobody can brew: " + error);
                return;
            }
        }
        int back = 0;
        foreach (var item in new NativeItem[] { _wort!, _young!, _bottle! })
        {
            if (!NativeRegistry.ItemExists(item.ID))
            {
                NativeRegistry.Instance.AddToRegistry(item);
                back++;
            }
            BlackRye.ApplyRegisteredText(item);
        }
        Mod.Log("Beer: wort, young beer and bottle registered, " + back + " item(s) put into the registry.");
    }

    private static void BuildItems()
    {
        var leaf = NativeRegistry.GetItem("cocaleaf")?.TryCast<NativeQualityItem>() ?? throw new InvalidOperationException("the game's coca leaf is not in the registry");
        var baggie = NativeRegistry.GetItem("baggie")?.TryCast<NativePackaging>() ?? throw new InvalidOperationException("the game's baggie is not in the registry");

        var wort = Object.Instantiate(leaf);
        BlackRye.Name(wort, WortId, "Black Wort", "A bucket of black rye brew. Pour it into a beer barrel.", "wort");
        wort.StackLimit = 5;
        wort.StationItem = null;
        wort.StoredItem = BlackRye.Dressed(leaf.StoredItem, WortId + "-stored", "wort", Vector3.zero, Quaternion.identity, .5f);
        wort.Equippable = BlackRye.Dressed(leaf.Equippable, WortId + "-held", "wort", new Vector3(0f, -.10f, .06f), Quaternion.identity, .7f);
        _wort = wort;

        // Only the barrel ever holds it; the slot it lies in is not shown.
        var young = Object.Instantiate(leaf);
        BlackRye.Name(young, YoungId, "Young Beer", "Beer in the barrel, not bottled yet.", "beer");
        young.StackLimit = 20;
        young.StationItem = null;
        var nothing = BreadModels.Copy(leaf.StoredItem.gameObject, YoungId + "-stored");
        BreadModels.Strip(nothing);
        young.StoredItem = nothing.GetComponent<Il2CppScheduleOne.Storage.StoredItem>();
        _young = young;

        var bottle = Object.Instantiate(baggie);
        BlackRye.Name(bottle, BottleId, "Beer Bottle", "A brown bottle with a swing top.", "beer");
        bottle.Quantity = 1;
        bottle.StoredItem_Filled = Shell(baggie.StoredItem_Filled, "stored");
        bottle.Equippable_Filled = Shell(baggie.Equippable_Filled, "held");
        _bottle = bottle;
        _icon = BreadModels.Icon("beer");
    }

    // The baggie's prefab without the baggie: S1API puts the bottle where the baggie's content goes.
    private static T Shell<T>(T original, string part) where T : Component
    {
        if (original == null) throw new InvalidOperationException("the baggie has no " + part + " model");
        var copy = BreadModels.Copy(original.gameObject, BottleId + "-" + part);
        BreadModels.Strip(copy);
        return copy.GetComponent<T>();
    }

    private static void RegisterProduct()
    {
        if (_failed || _bottle == null) return;
        if (_product == null)
        {
            try { BuildProduct(); }
            catch (Exception error)
            {
                _failed = true;
                _outcome = "failed";
                Mod.Error("Last Rites could not be built; a barrel gives nothing: " + error);
                return;
            }
        }
        // S1API puts the same definition back after this handler when a second save of the session is loaded.
        if (_native == null) _native = NativeRegistry.GetItem(ProductId)?.TryCast<NativeStorable>();
        if (_native == null) Mod.Error("Last Rites is missing from the registry after its build; a barrel gives nothing.");
        else DailyBread.Localize(_native, Name, About);
    }

    private static void BuildProduct()
    {
        var template = ItemManager.GetDefinition("shroom") as ProductDefinition ?? throw new InvalidOperationException("the game's shroom is no product or not registered");
        var bottle = ProductPopulator.GetPackaging(BottleId) ?? throw new InvalidOperationException("the beer bottle is not registered as a packaging");
        var kind = new ProductKindBuilder(KindId).WithCompatibilityDrugType(DrugType.Shrooms).Build();
        if (_icon != null)
            new ProductKindMetadataBuilder(kind).WithDisplayName(Text.T("Beer")).WithColor(new Color(.36f, .20f, .10f)).WithIcon(_icon)
                .WithSortOrder(501).WithProductManagerVisibility().Build();
        var effect = new CustomEffectBuilder()
            .WithBasicInfo(EffectId, Text.T("St. Anthony's Fire"), Text.T("The whole town dances, and the streets run over with beer."))
            .WithTier(5).WithAddictiveness(.2f).WithValue(0, 1f, .5f)
            .WithColors(new Color(.40f, .20f, .08f), new Color(.98f, .62f, .18f))
            .ForDrugs(DrugType.Shrooms)
            .WithBehavior(_ => AnthonysFire.PlayerStarts())
            .WithClearBehavior(_ => AnthonysFire.PlayerEnds("it wore off"))
            .WithNpcBehavior(npc => AnthonysFire.CustomerStarts(npc.ID))
            .WithNpcClearBehavior(npc => AnthonysFire.CustomerEnds(npc.ID))
            .Build();
        Look();
        _product = CustomProductItemCreator.CreateBuilder(ProductId, kind)
            .WithName(Name)
            .WithDescription(About)
            .WithProductPrice(Price)
            .WithProperties(effect)
            .WithLegalStatus(LegalStatus.Illegal)
            .WithBaseAddictiveness(Addictiveness)
            .WithDefaultQuality(Quality.Standard)
            .WithValidPackaging(bottle)
            .WithRepresentationsFrom(template)
            .WithEffectDurations(PlayerSeconds, CustomerSeconds)
            .Build();
        ConsoleItemAliases.Register(ConsoleName, ProductId);
        _outcome = "$" + Price;
        Mod.Log("Last Rites registered as " + ProductId + ", $" + Price + ".");
    }

    private static void Look()
    {
        var loose = BreadModels.Source("based_lastrites-loose", "beer", 1f);
        var filled = BreadModels.Source("based_lastrites-bottle", "beer", 1f);
        if (loose == null || filled == null)
        {
            Mod.Error("Last Rites has no model; it looks like a shroom.");
            return;
        }
        var look = new ProductPresentationProfileBuilder()
            .WithLooseVisual(() => loose)
            .WithHeldVisual(() => loose, new ProductPresentationTransform(new Vector3(0f, -.11f, 0f), new Vector3(0f, 20f, 0f), Vector3.one))
            .WithFunctionalProductConvexMeshColliders();
        if (_icon != null) look.WithIcon(() => _icon);
        var drink = BeerDrink.Prefab();
        if (drink != null) look.WithConsumptionPrefab(() => drink);
        ProductPresentationProfileRegistry.RegisterForProduct(Owner, ProductId, look.Build());
        ProductPackagingContentProfileRegistry.Register(Owner, ProductId, BottleId,
            new ProductPackagingContentProfileBuilder().WithContent(() => filled)
                .AddPlacement(new ProductPresentationTransform(new Vector3(0f, -.10f, 0f), new Vector3(0f, 90f, 0f), Vector3.one)).Build());
    }

    // -------------------------------------------------------------------------------------------------------------------
    // What the stations make
    // -------------------------------------------------------------------------------------------------------------------

    internal static NativeInstance? Wort(EQuality quality) => Good(_wort, 1, quality);

    internal static NativeInstance? Young(EQuality quality) => Good(_young, PerBarrel, quality);

    internal static NativeInstance? Bottles(int count, EQuality quality)
    {
        var beer = Good(_native, count, quality)?.TryCast<NativeProduct>();
        if (beer == null || _bottle == null) return null;
        beer.SetPackaging(_bottle);
        return beer;
    }

    private static NativeInstance? Good(NativeStorable? item, int count, EQuality quality)
    {
        var made = item != null ? item.GetDefaultInstance(count) : null;
        made?.TryCast<NativeQualityInstance>()?.SetQuality(quality);
        return made;
    }

    internal static Sprite? BottleIcon => _icon;

    // The game discovers a product when it is harvested; the beer is discovered by the first bottle a player holds.
    internal static void Tick()
    {
        if (_product == null || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        if (!PlayerSingleton<PlayerInventory>.InstanceExists || !NetworkSingleton<Il2CppScheduleOne.Product.ProductManager>.InstanceExists) return;
        if (PlayerSingleton<PlayerInventory>.Instance.GetAmountOfItem(ProductId) == 0 || Discovered) return;
        NetworkSingleton<Il2CppScheduleOne.Product.ProductManager>.Instance.DiscoverProduct(ProductId);
        Mod.Log("Last Rites discovered.");
    }

    internal static bool Discovered
    {
        get
        {
            var known = Il2CppScheduleOne.Product.ProductManager.DiscoveredProducts;
            for (int i = 0; known != null && i < known.Count; i++) if (known[i] != null && known[i].ID == ProductId) return true;
            return false;
        }
    }

    internal static string Describe() => "beer: " + _outcome + ", " + PerBarrel + " per barrel, discovered " + Discovered + ", registry " + NativeRegistry.ItemExists(WortId) + "/"
        + NativeRegistry.ItemExists(YoungId) + "/" + NativeRegistry.ItemExists(BottleId) + "/" + NativeRegistry.ItemExists(ProductId);
}

// The game draws an icon for every product in every packaging it knows; the bottle is not on that list and has its own.
[HarmonyPatch(typeof(Il2CppScheduleOne.Product.ProductIconManager), nameof(Il2CppScheduleOne.Product.ProductIconManager.GetIcon))]
internal static class BeerIconPatch
{
    [HarmonyPriority(Priority.First)]
    private static bool Prefix(string packagingID, ref Sprite __result)
    {
        if (packagingID != Beer.BottleId || Beer.BottleIcon == null) return true;
        __result = Beer.BottleIcon;
        return false;
    }
}
