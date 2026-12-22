using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using S1API.Items;
using S1API.Items.Ingredient;
using UnityEngine;
using Object = UnityEngine.Object;
using NativeStorable = Il2CppScheduleOne.ItemFramework.StorableItemDefinition;

namespace Based.Content.MotelRoom;

// Mr. Vance's three wares: clones of vanilla mixers with the same price and the same effect, under his names. Their
// shelf, station and in-hand models wear textures made like their icons (Art/SecretD/icons/make_model_textures.py),
// so every view matches the inventory icon. Should a clone not reach the game's list of mixing ingredients, it stays
// an item to sell and the log says so; the mixing station is not patched for it.
internal static class MotelVanceWares
{
    // One retexture per vanilla material of the source models, by material name. Materials not listed (the pill
    // pack's glass, particles) keep the vanilla look.
    private sealed class WareLook
    {
        public readonly Dictionary<string, string> Textures;
        // Motor oil never shows its can in the mixing station: the station pours it into its own jug in this colour.
        public readonly Color? Liquid;

        public WareLook(Dictionary<string, string> textures, Color? liquid = null)
        {
            Textures = textures;
            Liquid = liquid;
        }
    }

    private static readonly (string Id, string Source, string Name, string Description, WareLook Look)[] Wares =
    {
        ("based_wallsweat", "motoroil", "Wall Sweat", "Scraped off a cellar wall. Mixes like motor oil.", new WareLook(new()
        {
            ["metal cannister label mat"] = "wallsweat-label",
            ["metal cannister metal mat"] = "wallsweat-metal",
            ["metal cannister lid mat"] = "wallsweat-lid",
        }, new Color(0.62f, 0.50f, 0.18f))),
        ("based_spoondust", "paracetamol", "Spoon Dust", "Ground off the cellar walls with a spoon. Mixes like paracetamol.", new WareLook(new()
        {
            ["round pill pack metal mat"] = "spoondust-foil",
            ["Pills"] = "spoondust-pill",
            ["pill white mat"] = "spoondust-pill",
        })),
        ("based_cavecandy", "donut", "Cave Candy", "Kept in a jar under Room One. Mixes like a donut.", new WareLook(new()
        {
            ["donut mat"] = "cavecandy-donut",
        }))
    };

    private static readonly Dictionary<string, Texture2D?> Textures = new();
    private static readonly Dictionary<string, Material> Materials = new();

    internal static readonly string[] Ids = Wares.Select(w => w.Id).ToArray();
    internal const string WallSweat = "based_wallsweat", SpoonDust = "based_spoondust", CaveCandy = "based_cavecandy";

    /// <summary>
    /// The mesh and retextured material of one piece of a ware (Cave Candy's donut, Spoon Dust's pill), taken from its
    /// cursed model copies; null when the ware is not built or has no such piece.
    /// </summary>
    internal static (Mesh Mesh, Material Material)? Piece(string id)
    {
        // Spoon Dust: the single pill the station pours, not the blister tray of its stored model.
        if (id == SpoonDust)
        {
            var pill = Resources.Load("ingredients/paracetamol/ParacetamolPill")?.TryCast<GameObject>();
            var renderer = pill != null ? pill.GetComponentInChildren<MeshRenderer>(true) : null;
            var filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;
            if (renderer != null && filter != null && filter.sharedMesh != null && renderer.sharedMaterial != null)
            {
                var look = Wares.First(w => w.Id == id).Look;
                string name = BaseName(renderer.sharedMaterial.name);
                var material = look.Textures.TryGetValue(name, out var texture) ? MaterialFor(id, renderer.sharedMaterial, name, texture) : null;
                Mod.Log("Mr. Vance's ware " + id + ": piece is the pill " + filter.sharedMesh.name + " (" + name + (material != null ? ", retextured" : ", vanilla look") + ").");
                return (filter.sharedMesh, material ?? renderer.sharedMaterial);
            }
            Mod.Warn("Mr. Vance's ware " + id + ": the prefab ingredients/paracetamol/ParacetamolPill " + (pill == null ? "did not load" : "has no mesh") + "; looking in its model copies.");
        }
        string[] hints = id == CaveCandy ? new[] { "donut" } : id == SpoonDust ? new[] { "pill white", "Pills" } : Array.Empty<string>();
        if (_templates == null || hints.Length == 0)
        {
            Mod.Warn("Mr. Vance's ware " + id + ": no piece model (" + (_templates == null ? "the wares are not built" : "this ware has no pieces") + ").");
            return null;
        }
        foreach (var hint in hints)
            foreach (var part in new[] { "stored", "station", "held" })
            {
                var copy = _templates.transform.Find(id + "-" + part);
                if (copy == null) continue;
                foreach (var renderer in copy.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var material = renderer.sharedMaterial;
                    var filter = renderer.GetComponent<MeshFilter>();
                    if (material == null || filter == null || filter.sharedMesh == null) continue;
                    if (material.name.IndexOf(hint, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    return (filter.sharedMesh, material);
                }
            }
        Mod.Warn("Mr. Vance's ware " + id + ": none of its model copies has a piece matching " + string.Join(" or ", hints) + ".");
        return null;
    }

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

    private static string Build(string id, string source, string name, string description, WareLook look)
    {
        var original = Il2CppScheduleOne.Registry.GetItem(source)?.TryCast<NativeStorable>()
            ?? throw new InvalidOperationException("the source item " + source + " is not in the registry");
        var builder = MixIngredientItemCreator.CloneFrom(source).WithBasicInfo(id, name, description, ItemCategory.Ingredient);
        int retextured = 0, slots = 0;
        if (original.StoredItem != null)
            builder.WithStoredItem(LookCopy(original.StoredItem.gameObject, id, "stored", look, ref retextured, ref slots));
        builder.Build();
        var built = Il2CppScheduleOne.Registry.GetItem(id)?.TryCast<NativeStorable>()
            ?? throw new InvalidOperationException("the clone is missing from the registry after its build");
        var icon = Icon(id);
        // 0.4.8 made Icon get-only over _icon; 0.4.7 has only the public Icon field.
        if (icon != null) DooDesch.Compat.GameCompat.Set(built, icon, "_icon", "Icon");
        // S1API's WithStationItem keeps its copy under an active root, where the copy's drag constraints run without a
        // station and throw every physics step (ifBars/S1API#433). The cursed copy under the inactive holder serves as the
        // template instead, until S1API keeps its cache inactive.
        string liquid = "";
        if (original.StationItem != null)
        {
            var copy = LookCopy(original.StationItem.gameObject, id, "station", look, ref retextured, ref slots);
            var station = copy.GetComponent<Il2CppScheduleOne.StationFramework.StationItem>();
            if (station != null) built.StationItem = station;
            else Mod.Warn("Mr. Vance's ware " + id + ": the copied station model of " + source + " has no StationItem; it keeps " + source + "'s.");
            if (look.Liquid is Color colour) liquid = TintLiquid(copy, id, colour);
        }
        if (original.Equippable != null)
        {
            var held = LookCopy(original.Equippable.gameObject, id, "held", look, ref retextured, ref slots);
            var equippable = held.GetComponent<Il2CppScheduleOne.Equipping.Equippable>();
            if (equippable != null) built.Equippable = equippable;
            else Mod.Warn("Mr. Vance's ware " + id + ": the copied hand model of " + source + " has no Equippable; it keeps the plain one.");
        }
        return "retextured " + retextured + "/" + slots + " material slots" + liquid + ", " + (icon != null ? "own icon" : "vanilla icon");
    }

    // The pourable's liquid and pour stream take the ware's colour; the station's jug fills with it.
    private static string TintLiquid(GameObject station, string id, Color colour)
    {
        var pourables = station.GetComponentsInChildren<Il2CppScheduleOne.StationFramework.PourableModule>(true);
        if (pourables == null || pourables.Length == 0)
        {
            Mod.Warn("Mr. Vance's ware " + id + ": the station model has no pourable; its liquid keeps the vanilla colour.");
            return ", no liquid";
        }
        foreach (var pourable in pourables)
        {
            pourable.LiquidColor = colour;
            pourable.PourParticlesColor = colour;
        }
        return ", liquid tinted on " + pourables.Length + " pourable(s)";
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
    // original stays untouched for the vanilla item. Each listed material is swapped for a copy that keeps the vanilla
    // shader, normal map and settings and takes the ware's texture.
    private static GameObject LookCopy(GameObject prefab, string id, string part, WareLook look, ref int retextured, ref int slots)
    {
        if (_templates == null)
        {
            _templates = new GameObject("Based_VanceWareTemplates");
            _templates.SetActive(false);
            Object.DontDestroyOnLoad(_templates);
        }
        var copy = Object.Instantiate(prefab, _templates.transform);
        copy.name = id + "-" + part;
        int before = retextured;
        var unmatched = new HashSet<string>();
        foreach (var renderer in copy.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.TryCast<ParticleSystemRenderer>() != null) continue;
            var shared = renderer.sharedMaterials;
            if (shared == null) continue;
            var swapped = new Material[shared.Length];
            bool changed = false;
            for (int i = 0; i < shared.Length; i++)
            {
                swapped[i] = shared[i];
                if (shared[i] == null) continue;
                slots++;
                string name = BaseName(shared[i].name);
                if (!look.Textures.TryGetValue(name, out var texture))
                {
                    unmatched.Add(name);
                    continue;
                }
                var material = MaterialFor(id, shared[i], name, texture);
                if (material == null) continue;
                swapped[i] = material;
                changed = true;
                retextured++;
            }
            if (changed) renderer.sharedMaterials = swapped;
        }
        if (retextured == before) Mod.Warn("Mr. Vance's ware model " + copy.name + ": no material took the ware's texture (materials: " + string.Join(", ", unmatched) + ").");
        else if (unmatched.Count > 0) Mod.Log("Mr. Vance's ware model " + copy.name + ": kept the vanilla look on " + string.Join(", ", unmatched) + ".");
        return copy;
    }

    // Instances carry " (Instance)" after the asset's name.
    private static string BaseName(string name)
    {
        const string suffix = " (Instance)";
        while (name.EndsWith(suffix, StringComparison.Ordinal)) name = name.Substring(0, name.Length - suffix.Length);
        return name;
    }

    // One material per ware and vanilla material, shared by the stored, station and held copies.
    private static Material? MaterialFor(string id, Material vanilla, string name, string textureName)
    {
        string key = id + "|" + name;
        if (Materials.TryGetValue(key, out var cached) && cached != null) return cached;
        var texture = Texture(textureName);
        if (texture == null) return null;
        var material = new Material(vanilla) { name = "Based_" + id + "_" + name };
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        // The texture carries the colour; the vanilla tint (grey on the foil, off-white on the pills) would darken it.
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
        material.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Materials[key] = material;
        return material;
    }

    // Assets/wares/models/<name>.png, decoded once with mipmaps.
    private static Texture2D? Texture(string name)
    {
        if (Textures.TryGetValue(name, out var cached)) return cached;
        Texture2D? texture = null;
        string resource = "Based.Assets.wares.models." + name + ".png";
        using (var stream = typeof(MotelVanceWares).Assembly.GetManifestResourceStream(resource))
        {
            if (stream == null) Mod.Warn("Mr. Vance's wares: texture resource " + resource + " is missing; that material keeps the vanilla look.");
            else
            {
                using var buffer = new System.IO.MemoryStream();
                stream.CopyTo(buffer);
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Based_ware_" + name, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                if (!ImageConversion.LoadImage(texture, (Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)buffer.ToArray(), true))
                {
                    Mod.Warn("Mr. Vance's wares: texture " + resource + " did not decode; that material keeps the vanilla look.");
                    Object.Destroy(texture);
                    texture = null;
                }
                else texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            }
        }
        Textures[name] = texture;
        return texture;
    }

#if DEBUG
    // Puts the wares where their models show, for review shots: rack = into the nearest storage, mix <id> = the
    // nearest mixing station starts with that ware and a product, end = stops the running task.
    internal static string Show(string mode, string id)
    {
        var player = Il2CppScheduleOne.PlayerScripts.Player.Local;
        if (player == null) return "wares " + mode + ": no local player";
        var at = player.transform.position;
        switch (mode)
        {
            case "rack":
            {
                // Only storage that shows its contents (racks, shelves) puts the stored models on view.
                var shown = new List<Il2CppScheduleOne.Storage.StorageEntity>();
                foreach (var candidate in Object.FindObjectsOfType<Il2CppScheduleOne.Storage.StorageEntity>())
                    if (candidate != null && candidate.GetComponentInChildren<Il2CppScheduleOne.Storage.StorageVisualizer>(true) != null) shown.Add(candidate);
                if (shown.Count == 0) return "wares rack: no storage in the scene shows its contents";
                // Open racks before closets, whose doors hide the shelves.
                var ordered = shown.OrderBy(s => s.name.Contains("Rack") ? 0 : 1).ThenBy(s => (s.transform.position - at).sqrMagnitude).ToList();
                // The first rack that takes all three, so one shot shows them side by side.
                foreach (var storage in ordered)
                {
                    var instances = Ids.Select(w => Il2CppScheduleOne.Registry.GetItem(w)?.GetDefaultInstance(5)).ToList();
                    if (instances.Any(i => i == null)) return "wares rack: a ware is not registered";
                    if (storage.ItemSlots == null || storage.ItemSlots.Count - storage.ItemCount < Ids.Length) continue;
                    foreach (var instance in instances) storage.InsertItem(instance!, true);
                    return "wares rack: 3/3 wares put into " + storage.name + " at " + storage.transform.position;
                }
                return "wares rack: none of the " + ordered.Count + " showing storages has three free slots";
            }
            case "mix":
            {
                if (!Ids.Contains(id)) return "wares mix: unknown ware '" + id + "', one of " + string.Join(", ", Ids);
                // Only the basic station shows the ingredients' station models; the Mk2 mixes without them.
                var all = Object.FindObjectsOfType<Il2CppScheduleOne.ObjectScripts.MixingStation>();
                var manual = new List<Il2CppScheduleOne.ObjectScripts.MixingStation>();
                foreach (var candidate in all) if (candidate != null && candidate.RequiresIngredientInsertion) manual.Add(candidate);
                if (manual.Count == 0) return "wares mix: no mixing station that takes the ingredients by hand (" + all.Length + " stations in the scene); wares station swaps the nearest one for a basic station";
                var station = manual.OrderBy(s => (s.transform.position - at).sqrMagnitude).First();
                var product = Il2CppScheduleOne.Registry.GetItem("ogkush")?.GetDefaultInstance(2);
                var ware = Il2CppScheduleOne.Registry.GetItem(id)?.GetDefaultInstance(2);
                if (product == null || ware == null) return "wares mix: ogkush or " + id + " is not registered";
                station.ProductSlot.SetStoredItem(product);
                station.MixerSlot.SetStoredItem(ware);
                station.Use();
                var ui = Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.UI.Stations.MixingStationInterface>.Instance;
                if (ui == null) return "wares mix: the station opened, but its interface is missing";
                ui.BeginButtonPressed();
                var task = Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.PlayerTasks.TaskManager>.Instance?.CurrentTask;
                var liquids = station.ItemContainer.GetComponentsInChildren<Il2CppScheduleOne.StationFramework.LiquidContainer>(true);
                string liquid = liquids.Length == 0 ? "no liquid" : "liquid " + string.Join(" ", liquids.Select(l => ColorUtility.ToHtmlStringRGB(l.LiquidColor)));
                return "wares mix: " + id + " in " + station.name + " at " + station.transform.position + ", task " + (task != null ? "running" : "not started") + ", " + liquid;
            }
            case "station":
            {
                // A save with only Mk2 stations shows no station models; the nearest one is swapped for a basic station on
                // its own tiles. The Mk2 despawns first, the basic station follows a second later on the freed tiles.
                var mk2 = Nearest(Object.FindObjectsOfType<Il2CppScheduleOne.ObjectScripts.MixingStation>(), at);
                if (mk2 == null) return "wares station: no mixing station in the scene";
                if (mk2.RequiresIngredientInsertion) return "wares station: the nearest station is already a basic one at " + mk2.transform.position;
                var grid = mk2.OwnerGrid;
                var origin = mk2._originCoordinate;
                int rotation = mk2._rotation;
                var basic = Il2CppScheduleOne.Registry.GetItem("mixingstation")?.GetDefaultInstance(1);
                if (grid == null || basic == null) return "wares station: the station has no grid or the basic station is not registered";
                mk2.Destroy();
                MelonLoader.MelonCoroutines.Start(PlaceBasicStation(grid, origin, rotation, basic));
                return "wares station: removed the Mk2 at " + mk2.transform.position + ", the basic station follows on " + origin + " rotation " + rotation;
            }
            case "end":
            {
                var task = Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.PlayerTasks.TaskManager>.Instance?.CurrentTask;
                if (task == null) return "wares end: no task running";
                task.StopTask();
                return "wares end: task stopped";
            }
            default:
                return "wares " + mode + ": unknown, use rack, mix <id> or end";
        }
    }

    private static System.Collections.IEnumerator PlaceBasicStation(Il2CppScheduleOne.Tiles.Grid grid, Vector2 origin, int rotation, Il2CppScheduleOne.ItemFramework.ItemInstance basic)
    {
        yield return new WaitForSeconds(1f);
        try
        {
            var placed = Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.Building.BuildManager>.Instance
                .CreateGridItem(basic, grid, origin, rotation, "", null);
            Mod.Log("baseddiag: wares station: basic station " + (placed != null ? "placed at " + placed.transform.position : "not placed (CreateGridItem returned nothing)") + ".");
        }
        catch (Exception error) { Mod.Error("baseddiag: wares station: placing the basic station failed: " + error); }
    }

    private static T? Nearest<T>(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<T> all, Vector3 at) where T : Component
    {
        T? best = null;
        float bestDistance = float.MaxValue;
        foreach (var item in all)
        {
            if (item == null) continue;
            float distance = (item.transform.position - at).sqrMagnitude;
            if (distance < bestDistance) { best = item; bestDistance = distance; }
        }
        return best;
    }
#endif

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
