using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using S1API.Console;
using S1API.Items;
using S1API.Lifecycle;
using S1API.Products;
using S1API.Properties;
using UnityEngine;
using NativeRegistry = Il2CppScheduleOne.Registry;
using NativeStorable = Il2CppScheduleOne.ItemFramework.StorableItemDefinition;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// Daily Bread, the drug baked from black rye: a product kind of its own through S1API, with its own look loose and packaged
// and its own effect (Enlightenment.cs). It borrows the scripts of the game's shroom, which is eaten as well.
internal static class DailyBread
{
    // Saved in inventories, listings and deals; never rename them.
    internal const string ProductId = "based:daily-bread", KindId = "based:bread", EffectId = "based_enlightenment", ConsoleName = "dailybread";
    private const string Owner = "based";

    // Shroom $65, meth $70, cocaine $150.
    internal const int Price = 110;
    private const float Addictiveness = .35f;
    private const int PlayerSeconds = 240, CustomerSeconds = 240;

    private static bool _listening, _failed;
    private static CustomProductDefinition? _product;
    private const string Name = "Daily Bread", About = "A small black loaf with a cross cut into it. Baked from black rye.";
    private static NativeStorable? _native;
    private static string _outcome = "not built";
    private static float _next;

    internal static bool Ready => _product != null;

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        // Products have to stand before the save's items and the product list are read.
        GameLifecycle.OnPreLoad += Register;
    }

    private static void Register()
    {
        if (_failed) return;
        if (!BlackRye.Ready)
        {
            Mod.Error("Daily Bread is not built: there is no black rye to bake it from.");
            return;
        }
        if (_product == null)
        {
            try { Build(); }
            catch (Exception error)
            {
                _failed = true;
                _outcome = "failed";
                Mod.Error("Daily Bread could not be built; black rye cannot be baked: " + error);
                return;
            }
        }
        // A second save of the same session finds the registry without the bread here: S1API puts the same definition back
        // after this handler.
        if (_native == null) _native = NativeRegistry.GetItem(ProductId)?.TryCast<NativeStorable>();
        if (_native == null) Mod.Error("Daily Bread is missing from the registry after its build; black rye cannot be baked.");
        else
        {
            Localize(_native, Name, About);
            BlackRye.BakesInto(_native);
        }
    }

    // S1API compares a product's name and description between host and client and refuses the join when they differ, so it is
    // built with the English texts; the player's language goes on the game's own definition alone.
    internal static void Localize(NativeStorable item, string name, string about)
    {
        if (!DooDesch.Compat.GameCompat.Is048)
        {
            DooDesch.Compat.GameCompat.Set(item, Text.T(name), "Name");
            DooDesch.Compat.GameCompat.Set(item, Text.T(about), "Description");
            return;
        }
        // This only changes the native presentation, not the English network definition.
        var registered = NativeRegistry.GetItem(item.ID);
        if (registered == null || registered.Pointer != item.Pointer) return;
        var definition = S1API.Items.ItemManager.GetDefinition(item.ID);
        if (definition == null) { Mod.Warn("S1API could not resolve the product " + item.ID); return; }
        definition.Name = Text.T(name);
        definition.Description = Text.T(about);
    }

    private static void Build()
    {
        var template = ItemManager.GetDefinition("shroom") as ProductDefinition ?? throw new InvalidOperationException("the game's shroom is no product or not registered");
        var baggie = ProductPopulator.GetPackaging("baggie") ?? throw new InvalidOperationException("the packaging baggie is missing");
        var jar = ProductPopulator.GetPackaging("jar") ?? throw new InvalidOperationException("the packaging jar is missing");
        var icon = BreadModels.Icon("bread");
        var kind = new ProductKindBuilder(KindId).WithCompatibilityDrugType(DrugType.Shrooms).Build();
        if (icon != null)
            new ProductKindMetadataBuilder(kind).WithDisplayName(Text.T("Bread")).WithColor(new Color(.55f, .36f, .22f)).WithIcon(icon)
                .WithSortOrder(500).WithProductManagerVisibility().Build();
        var effect = new CustomEffectBuilder()
            .WithBasicInfo(EffectId, Text.T("Enlightenment"), Text.T("Candlelight, a choir, and someone at the edge of the room."))
            .WithTier(4).WithAddictiveness(.2f).WithValue(0, 1f, .4f)
            .WithColors(new Color(.62f, .40f, .20f), new Color(.93f, .73f, .38f))
            .ForDrugs(DrugType.Shrooms)
            .WithBehavior(_ => Enlightenment.PlayerStarts())
            .WithClearBehavior(_ => Enlightenment.PlayerEnds("it wore off"))
            .WithNpcBehavior(npc => Enlightenment.CustomerStarts(npc.ID))
            .WithNpcClearBehavior(npc => Enlightenment.CustomerEnds(npc.ID))
            .Build();
        Look(icon);
        _product = CustomProductItemCreator.CreateBuilder(ProductId, kind)
            .WithName(Name)
            .WithDescription(About)
            .WithProductPrice(Price)
            .WithProperties(effect)
            .WithLegalStatus(LegalStatus.Illegal)
            .WithBaseAddictiveness(Addictiveness)
            .WithDefaultQuality(Quality.Standard)
            .WithValidPackaging(baggie, jar)
            .WithRepresentationsFrom(template)
            .WithEffectDurations(PlayerSeconds, CustomerSeconds)
            .Build();
        ConsoleItemAliases.Register(ConsoleName, ProductId);
        _outcome = "$" + Price;
        Mod.Log("Daily Bread registered as " + ProductId + ", $" + Price + ", " + (icon != null ? "own icon" : "the shroom's icon") + ".");
    }

    // A loaf of ten centimetres in the hand; smaller ones fill the packaging.
    private static void Look(Sprite? icon)
    {
        var loaf = BreadModels.Source("based_dailybread-loaf", "loaf", .55f);
        if (loaf == null)
        {
            Mod.Error("Daily Bread has no model; it looks like a shroom.");
            return;
        }
        var look = new ProductPresentationProfileBuilder()
            .WithLooseVisual(() => loaf)
            .WithHeldVisual(() => loaf, new ProductPresentationTransform(new Vector3(0f, -.02f, 0f), new Vector3(-18f, 25f, 0f), Vector3.one))
            .WithFunctionalProductConvexMeshColliders();
        if (icon != null) look.WithIcon(() => icon);
        ProductPresentationProfileRegistry.RegisterForProduct(Owner, ProductId, look.Build());

        // One loaf stands upright in a baggie, its cross to the front; five lie on each other in a jar. The baggie's content
        // is placed from its middle, the jar's from its floor. A baggie is flat along x and bulges 3.7 cm to either side, so
        // the loaf's height lies along x too.
        var bagged = BreadModels.Source("based_dailybread-bagged", "loaf", .46f);
        var stacked = BreadModels.Source("based_dailybread-stacked", "loaf", .62f);
        ProductPresentationTransform At(float x, float y, float z, float tilt, float yaw) => new(new Vector3(x, y, z), new Vector3(tilt, yaw, 0f), Vector3.one);
        ProductPackagingContentProfileRegistry.Register(Owner, ProductId, "baggie",
            new ProductPackagingContentProfileBuilder().WithContent(() => bagged).AddPlacement(At(.0145f, -.022f, 0f, -84f, 90f)).Build());
        ProductPackagingContentProfileRegistry.Register(Owner, ProductId, "jar",
            new ProductPackagingContentProfileBuilder().WithContent(() => stacked)
                .AddPlacements(At(-.012f, .003f, .008f, 0f, 10f), At(.014f, .037f, -.006f, 4f, 80f), At(-.010f, .073f, -.010f, -5f, 140f),
                    At(.008f, .109f, .012f, 6f, 200f), At(-.004f, .144f, 0f, -7f, 290f)).Build());
    }

    // The game discovers a product when it is harvested; bread is discovered by the first one a player holds.
    internal static void Tick()
    {
        if (_product == null || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        if (!PlayerSingleton<PlayerInventory>.InstanceExists || !NetworkSingleton<Il2CppScheduleOne.Product.ProductManager>.InstanceExists) return;
        if (PlayerSingleton<PlayerInventory>.Instance.GetAmountOfItem(ProductId) == 0 || Discovered) return;
        NetworkSingleton<Il2CppScheduleOne.Product.ProductManager>.Instance.DiscoverProduct(ProductId);
        Mod.Log("Daily Bread discovered.");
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

    internal static string Describe() => "daily bread: " + _outcome + ", discovered " + Discovered + ", registry " + NativeRegistry.ItemExists(ProductId);
}
