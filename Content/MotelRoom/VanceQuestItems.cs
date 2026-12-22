using Based.Core;
using S1API.Items;
using UnityEngine;
using NativeStorable = Il2CppScheduleOne.ItemFramework.StorableItemDefinition;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The five things Mr. Vance's hidden quest puts into a player's hands: the congregation flyer, the hymn note and the three
// jars. Each is a plain S1API item (no hand model, stack of one) with an icon drawn at load, so the game keeps them in the
// hotbar and in the save like any other item. The pick-ups in the world (VanceQuestWorld) hand them over.
internal static class VanceQuestItems
{
    internal const string Flyer = "based_vance_flyer", Hymn = "based_vance_hymn";
    internal const string JarWall = "based_vance_jar_wallsweat", JarSpoon = "based_vance_jar_spoondust", JarCandy = "based_vance_jar_cavecandy";
    // The polaroid Mr. Vance takes of a player asleep on his mattress after the first trip (VanceTripWake).
    internal const string Polaroid = "based_vance_polaroid";

    // The favours' items: the five letters from Donna's porch and the tooth from his bucket.
    internal const string Letters = "based_vance_letters", Tooth = "based_vance_tooth";

    // The Sewer King's note on his throne after the throne trip (VanceThroneTrip).
    internal const string KingNote = "based_vance_kingnote";

    internal static readonly string[] Ids = { Flyer, Hymn, JarWall, JarSpoon, JarCandy, Letters, Tooth, Polaroid, KingNote };

    // What a note says when it is read in the hand. The years order the jars: Wall Sweat 1994, Spoon Dust 1997, Cave Candy 2003.
    internal const string FlyerTitle = "Congregation of the Long Night";
    internal const string FlyerBody = "Vigil every night.\nRoom One.\nBring nothing. Bring yourself.\nWe do not sleep.\n\n1994";
    internal const string HymnTitle = "Hymn, in pencil";
    internal const string HymnBody = "The wall weeps first,\nthe spoon comes after,\nthe sweet one last.\nWe count the years, we count the years.";

    internal sealed record Item(string Id, string Name, string Description, Color Tint, bool Paper);

    internal static readonly Item[] All =
    {
        new(Flyer, "Congregation flyer, 1994", "A flyer for the Congregation of the Long Night. Left click to read, or hang it on a wall.", new Color(.86f, .82f, .7f), true),
        new(Hymn, "Hymn note", "A hymn in pencil on a torn page. Left click to read, or hang it on a wall.", new Color(.8f, .76f, .62f), true),
        new(JarWall, "Jar: Wall Sweat, 1994", "A jar from Mr. Vance's shelf. The label says Wall Sweat, 1994.", new Color(.62f, .5f, .18f), false),
        new(JarSpoon, "Jar: Spoon Dust, 1997", "A jar from Mr. Vance's shelf. The label says Spoon Dust, 1997.", new Color(.82f, .84f, .86f), false),
        new(JarCandy, "Jar: Cave Candy, 2003", "A jar from Mr. Vance's shelf. The label says Cave Candy, 2003.", new Color(.78f, .42f, .5f), false),
        new(Letters, "Five letters, 1994", "Five yellowed envelopes addressed to Room One. Mr. Vance wants them.", new Color(.84f, .78f, .6f), true),
        new(Tooth, "Mr. Vance's tooth", "A tooth from Mr. Vance's bucket. It is still wet.", new Color(.9f, .86f, .7f), false),
        new(Polaroid, "Polaroid", "You, asleep on Mr. Vance's mattress. Left click to look, or hang it on a wall.", new Color(.93f, .92f, .88f), true),
        new(KingNote, "Note from the King", "A greasy note from the throne. Left click to read, or hang it on a wall.", new Color(.78f, .72f, .52f), true)
    };

    private static bool _registered;
    private static readonly Dictionary<string, string> Outcome = new();
    private static readonly Dictionary<string, NativeStorable> Built = new();

    internal static Item? Of(string? id) => id == null ? null : Array.Find(All, i => i.Id == id);

    // Called when the Main scene loads, before the save's items are read; the items stay registered for later loads.
    internal static void Register()
    {
        if (_registered)
        {
            // The game drops every runtime item from the registry before a scene change (Registry.RemoveRuntimeItems), so
            // a load through the menu finds them gone: the kept definitions go back in, as the project folder does.
            int back = 0;
            var dead = new List<string>();
            foreach (var pair in Built)
            {
                if (pair.Value == null) { dead.Add(pair.Key); continue; }
                if (Il2CppScheduleOne.Registry.ItemExists(pair.Key)) continue;
                Il2CppScheduleOne.Registry.Instance.AddToRegistry(pair.Value);
                back++;
            }
            if (dead.Count > 0) Mod.Error("Vance quest items lost their definitions after the scene change: " + string.Join(", ", dead) + ".");
            Mod.Log("Vance quest items are registered again: " + back + " put back, " + (Built.Count - back - dead.Count) + " still there.");
            return;
        }
        _registered = true;
        foreach (var item in All)
        {
            try { Outcome[item.Id] = Build(item); }
            catch (Exception error)
            {
                Outcome[item.Id] = "failed";
                Mod.Error("Vance quest item " + item.Id + " could not be registered: " + error);
            }
        }
        Mod.Log("Vance quest items registered: " + string.Join(", ", All.Select(i => i.Id + " " + Outcome[i.Id])) + ".");
    }

    private static string Build(Item item)
    {
        S1API.Items.Storable.ItemCreator.CreateItem(item.Id, Text.T(item.Name), Text.T(item.Description), ItemCategory.Decoration,
            stackLimit: 1, basePurchasePrice: 0f, resellMultiplier: 0f);
        var built = Il2CppScheduleOne.Registry.GetItem(item.Id)?.TryCast<NativeStorable>()
            ?? throw new InvalidOperationException("the item is missing from the registry after its build");
        // Kept for the next Main scene, which finds the registry without it; nothing else holds it, so the unload of unused
        // assets on that scene change must leave it alone.
        built.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Built[item.Id] = built;
        var icon = Icon(item);
        if (icon != null)
        {
            icon.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            if (icon.texture != null) icon.texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            DooDesch.Compat.GameCompat.Set(built, icon, "_icon", "Icon");
        }
        return icon != null ? "own icon" : "vanilla icon";
    }

    /// <summary>A PNG of Assets/vance-quest (resource name below it, without ".png"), or null with a warning.</summary>
    internal static Texture2D? Png(string name, FilterMode filter)
    {
        string resource = "Based.Assets.vance-quest." + name + ".png";
        using var stream = typeof(VanceQuestItems).Assembly.GetManifestResourceStream(resource);
        if (stream == null)
        {
            Mod.Warn("Vance quest: resource " + resource + " is missing.");
            return null;
        }
        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Based_VanceQuest_" + name, filterMode = filter, wrapMode = TextureWrapMode.Clamp };
        if (!ImageConversion.LoadImage(texture, (Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)buffer.ToArray(), false))
        {
            Mod.Warn("Vance quest: resource " + resource + " did not decode.");
            UnityEngine.Object.Destroy(texture);
            return null;
        }
        texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return texture;
    }

    /// <summary>Puts a freshly rendered icon (named like Assets/vance-quest/icons) on its item for this session.</summary>
    internal static bool UseIcon(string iconName, Texture2D texture)
    {
        var item = Array.Find(All, i => IconName(i.Id) == iconName);
        var built = item != null ? Il2CppScheduleOne.Registry.GetItem(item.Id)?.TryCast<NativeStorable>() : null;
        if (built == null)
        {
            Mod.Warn("Vance quest: no registered item for the icon " + iconName + ".");
            return false;
        }
        texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
        sprite.name = "Based_VanceQuest_" + item!.Id;
        sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        DooDesch.Compat.GameCompat.Set(built, sprite, "_icon", "Icon");
        return true;
    }

    private static string IconName(string id) => id switch
    {
        Flyer => "flyer",
        Hymn => "hymn",
        Letters => "letters",
        Tooth => "tooth",
        JarWall => "jar-wallsweat",
        JarSpoon => "jar-spoondust",
        Polaroid => "polaroid",
        KingNote => "kingnote",
        _ => "jar-cavecandy"
    };

    // The item's rendered icon (Assets/vance-quest/icons), or null: the clone then keeps the vanilla icon.
    private static Sprite? Icon(Item item)
    {
        var rendered = Png("icons." + IconName(item.Id), FilterMode.Bilinear);
        if (rendered == null)
        {
            Mod.Error("Vance quest item " + item.Id + " has no icon of its own (" + IconName(item.Id) + ").");
            return null;
        }
        var own = Sprite.Create(rendered, new Rect(0f, 0f, rendered.width, rendered.height), new Vector2(.5f, .5f), 100f);
        own.name = "Based_VanceQuest_" + item.Id;
        own.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return own;
    }

    internal static string Describe() =>
        "vance quest items: " + string.Join(", ", All.Select(i => i.Id + "=" + (Outcome.TryGetValue(i.Id, out var o) ? o : "not built")));
}
