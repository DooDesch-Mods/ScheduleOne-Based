using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using S1API.Items;
using S1API.Items.Ingredient;
using UnityEngine;
using Object = UnityEngine.Object;
using NativeStorable = Il2CppScheduleOne.ItemFramework.StorableItemDefinition;

namespace Based.Content.MotelRoom;

// Mr. Vance's three wares: clones of vanilla mixers with the same price and the same effect, under his names and with a
// cursed look on their shelf, station and in-hand models. Should a clone not reach the game's list of mixing
// ingredients, it stays an item to sell and the log says so; the mixing station is not patched for it.
internal static class MotelVanceWares
{
    private static readonly (string Id, string Source, string Name, string Description, CursedLook Look)[] Wares =
    {
        ("based_wallsweat", "motoroil", "Wall Sweat", "Scraped off a cellar wall. Mixes like motor oil.", CursedLook.FleshNoise),
        ("based_spoondust", "paracetamol", "Spoon Dust", "Ground off the cellar walls with a spoon. Mixes like paracetamol.", CursedLook.Eyes),
        ("based_cavecandy", "donut", "Cave Candy", "Kept in a jar under Room One. Mixes like a donut.", CursedLook.Corner)
    };

    internal static readonly string[] Ids = Wares.Select(w => w.Id).ToArray();

    private static bool _registered;
    private static GameObject? _templates;
    private static readonly Dictionary<string, string> Outcome = new();

    // Called when the Main scene loads, before the save's items are read; the items stay registered for later loads.
    internal static void Register()
    {
        if (_registered) return;
        _registered = true;
        foreach (var ware in Wares)
        {
            // Name and description are set once per item; the language is fixed for the whole game session.
            try { Outcome[ware.Id] = Build(ware.Id, ware.Source, Based.UI.Text.T(ware.Name), Based.UI.Text.T(ware.Description), ware.Look); }
            catch (Exception error)
            {
                Outcome[ware.Id] = "failed";
                Mod.Error("Mr. Vance's ware " + ware.Id + " (clone of " + ware.Source + ") could not be registered: " + error);
            }
        }
        Mod.Log("Mr. Vance's wares registered: " + string.Join(", ", Wares.Select(w => w.Id + " '" + Based.UI.Text.T(w.Name) + "' " + Outcome[w.Id])) + ".");
    }

    private static string Build(string id, string source, string name, string description, CursedLook look)
    {
        var original = Il2CppScheduleOne.Registry.GetItem(source)?.TryCast<NativeStorable>()
            ?? throw new InvalidOperationException("the source item " + source + " is not in the registry");
        var builder = MixIngredientItemCreator.CloneFrom(source).WithBasicInfo(id, name, description, ItemCategory.Ingredient);
        int cursed = 0, parts = 0;
        if (original.StoredItem != null)
            builder.WithStoredItem(CursedCopy(original.StoredItem.gameObject, id + "-stored", look, ref cursed, ref parts));
        builder.Build();
        var built = Il2CppScheduleOne.Registry.GetItem(id)?.TryCast<NativeStorable>()
            ?? throw new InvalidOperationException("the clone is missing from the registry after its build");
        var icon = Icon(id);
        // 0.4.8 made Icon get-only over _icon; 0.4.7 has only the public Icon field.
        if (icon != null) DooDesch.Compat.GameCompat.Set(built, icon, "_icon", "Icon");
        // S1API's WithStationItem keeps its copy under an active root, where the copy's drag constraints run without a
        // station and throw every physics step (ifBars/S1API#433). The cursed copy under the inactive holder serves as the
        // template instead, until S1API keeps its cache inactive.
        if (original.StationItem != null)
        {
            var station = CursedCopy(original.StationItem.gameObject, id + "-station", look, ref cursed, ref parts)
                .GetComponent<Il2CppScheduleOne.StationFramework.StationItem>();
            if (station != null) built.StationItem = station;
            else Mod.Warn("Mr. Vance's ware " + id + ": the copied station model of " + source + " has no StationItem; it keeps " + source + "'s.");
        }
        if (original.Equippable != null)
        {
            var held = CursedCopy(original.Equippable.gameObject, id + "-held", look, ref cursed, ref parts);
            var equippable = held.GetComponent<Il2CppScheduleOne.Equipping.Equippable>();
            if (equippable != null) built.Equippable = equippable;
            else Mod.Warn("Mr. Vance's ware " + id + ": the copied hand model of " + source + " has no Equippable; it keeps the plain one.");
        }
        return "cursed " + look + " on " + cursed + "/" + parts + " parts, " + (icon != null ? "own icon" : "vanilla icon");
    }

    // The ware's own cursed icon (Assets/wares/<id>.png); without it the clone keeps the vanilla icon.
    private static Sprite? Icon(string id)
    {
        string resource = "Based.Assets.wares." + id + ".png";
        using var stream = typeof(MotelVanceWares).Assembly.GetManifestResourceStream(resource);
        if (stream == null)
        {
            Mod.Warn("Mr. Vance's ware " + id + ": icon resource " + resource + " is missing; it keeps the vanilla icon.");
            return null;
        }
        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "Based_" + id + "_icon", filterMode = FilterMode.Bilinear };
        if (!ImageConversion.LoadImage(texture, (Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)buffer.ToArray(), false))
        {
            Mod.Warn("Mr. Vance's ware " + id + ": icon " + resource + " did not decode; it keeps the vanilla icon.");
            Object.Destroy(texture);
            return null;
        }
        texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
        sprite.name = "Based_" + id + "_icon";
        sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }

    // A copy of a vanilla prefab under a hidden, inactive holder: the game instantiates it like the original, and the
    // original stays untouched for the vanilla item.
    private static GameObject CursedCopy(GameObject prefab, string copyName, CursedLook look, ref int cursed, ref int parts)
    {
        if (_templates == null)
        {
            _templates = new GameObject("Based_VanceWareTemplates");
            _templates.SetActive(false);
            Object.DontDestroyOnLoad(_templates);
        }
        var copy = Object.Instantiate(prefab, _templates.transform);
        copy.name = copyName;
        foreach (var renderer in copy.GetComponentsInChildren<MeshRenderer>(true))
        {
            parts++;
            if (CursedShaders.TryApply(renderer, look)) cursed++;
        }
        if (parts > 0 && cursed == 0) Mod.Warn("Mr. Vance's ware model " + copyName + ": no part took the " + look + " look.");
        return copy;
    }

    // Whether each ware reached the game's list of mixing ingredients; one that did not only sells.
    internal static string Describe()
    {
        var mixable = new HashSet<string>();
        if (NetworkSingleton<Il2CppScheduleOne.Product.ProductManager>.InstanceExists)
        {
            var list = NetworkSingleton<Il2CppScheduleOne.Product.ProductManager>.Instance.ValidMixIngredients;
            for (int i = 0; list != null && i < list.Count; i++) if (list[i] != null) mixable.Add(list[i].ID);
        }
        return "vance wares: " + string.Join("; ", Wares.Select(w =>
            w.Id + " (" + w.Name + ", from " + w.Source + "): " + (Outcome.TryGetValue(w.Id, out var o) ? o : "not built") + ", "
            + (mixable.Contains(w.Id) ? "mixes" : "sells only")));
    }

    // Logged once per load, so a clone that does not mix shows up without a command.
    internal static void ReportMixing()
    {
        string line = Describe();
        if (line.Contains("sells only")) Mod.Warn(line + ". A ware that sells only has no mixing effect; the mixing station is not patched for it.");
        else Mod.Log(line + ".");
    }
}
