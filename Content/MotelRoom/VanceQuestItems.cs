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

    // The favours' items: the five letters from Donna's desk and the tooth from his bucket.
    internal const string Letters = "based_vance_letters", Tooth = "based_vance_tooth";

    // The Sewer King's note on his throne after the throne trip (VanceThroneTrip).
    internal const string KingNote = "based_vance_kingnote";

    internal static readonly string[] Ids = { Flyer, Hymn, JarWall, JarSpoon, JarCandy, Letters, Tooth, Polaroid, KingNote };

    // What a note says when it is read in the hand. The years order the jars: Wall Sweat 1994, Spoon Dust 1997, Cave Candy 2003.
    internal const string FlyerTitle = "Congregation of the Long Night";
    internal const string FlyerBody = "Vigil every night.\nRoom One.\nBring nothing. Bring yourself.\nWe do not sleep.\n\n1994";
    internal const string HymnTitle = "Hymn, in pencil";
    internal const string HymnBody = "The wall weeps first,\nthe spoon comes after,\nthe sweet one last.\nWe count the years, we count the years.";

    // Shape: "" for the paper and jar icons rendered as PNGs; "letters", "tooth", "polaroid" or "kingnote" for the items drawn at load.
    internal sealed record Item(string Id, string Name, string Description, Color Tint, bool Paper, string Shape = "");

    internal static readonly Item[] All =
    {
        new(Flyer, "Congregation flyer, 1994", "A flyer for the Congregation of the Long Night. Left click to read.", new Color(.86f, .82f, .7f), true),
        new(Hymn, "Hymn note", "A hymn in pencil on a torn page. Left click to read.", new Color(.8f, .76f, .62f), true),
        new(JarWall, "Jar: Wall Sweat, 1994", "A jar from Mr. Vance's shelf. The label says Wall Sweat, 1994.", new Color(.62f, .5f, .18f), false),
        new(JarSpoon, "Jar: Spoon Dust, 1997", "A jar from Mr. Vance's shelf. The label says Spoon Dust, 1997.", new Color(.82f, .84f, .86f), false),
        new(JarCandy, "Jar: Cave Candy, 2003", "A jar from Mr. Vance's shelf. The label says Cave Candy, 2003.", new Color(.78f, .42f, .5f), false),
        new(Letters, "Five letters, 1994", "Five yellowed envelopes addressed to Room One. Mr. Vance wants them.", new Color(.84f, .78f, .6f), true, "letters"),
        new(Tooth, "Mr. Vance's tooth", "A tooth from Mr. Vance's bucket. It is still wet.", new Color(.9f, .86f, .7f), false, "tooth"),
        new(Polaroid, "Polaroid", "You, asleep on Mr. Vance's mattress. Left click to look.", new Color(.93f, .92f, .88f), true, "polaroid"),
        new(KingNote, "Note from the King", "A greasy note from the throne. Left click to read.", new Color(.78f, .72f, .52f), true, "kingnote")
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

#if DEBUG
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
#endif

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

    // The item's rendered icon (Assets/vance-quest/icons); without it a 64 x 64 picture drawn here.
    private static Sprite? Icon(Item item)
    {
        if (item.Shape.Length > 0) return DrawnIcon(item);
        var rendered = Png("icons." + IconName(item.Id), FilterMode.Bilinear);
        if (rendered != null)
        {
            var own = Sprite.Create(rendered, new Rect(0f, 0f, rendered.width, rendered.height), new Vector2(.5f, .5f), 100f);
            own.name = "Based_VanceQuest_" + item.Id;
            own.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return own;
        }
        Mod.Warn("Vance quest item " + item.Id + ": no rendered icon, it gets a drawn one.");
        try
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                Color c = Color.clear;
                if (item.Id == Polaroid)
                {
                    // A white frame with a wide strip at the bottom round a dark picture: a body on a stained mattress.
                    bool frame = x >= 12 && x < 52 && y >= 6 && y < 54;
                    bool photo = x >= 16 && x < 48 && y >= 18 && y < 50;
                    if (frame) c = item.Tint;
                    if (photo)
                    {
                        float bx = (x - 32f) / 6f, by = (y - 32f) / 11f;
                        c = bx * bx + by * by < 1f ? new Color(.2f, .24f, .32f) : new Color(.3f, .27f, .16f);
                        if ((x - 32) * (x - 32) + (y - 45) * (y - 45) < 12) c = new Color(.62f, .48f, .38f);
                    }
                }
                else if (item.Paper)
                {
                    bool inside = x >= 14 && x < 50 && y >= 6 && y < 58;
                    if (inside)
                    {
                        c = item.Tint;
                        bool ink = (y - 12) % 7 == 0 && x >= 19 && x < 45 - (y % 3) * 4;
                        if (ink || (y >= 46 && y < 50 && x >= 20 && x < 40)) c = new Color(.18f, .13f, .1f);
                    }
                }
                else
                {
                    bool body = x >= 16 && x < 48 && y >= 6 && y < 46;
                    bool neck = x >= 21 && x < 43 && y >= 46 && y < 52;
                    bool lid = x >= 19 && x < 45 && y >= 52 && y < 58;
                    bool label = x >= 20 && x < 44 && y >= 20 && y < 32;
                    if (body || neck) c = Color.Lerp(item.Tint, new Color(.7f, .85f, .8f), .25f);
                    if (lid) c = new Color(.2f, .2f, .19f);
                    if (label) c = new Color(.88f, .84f, .74f);
                    if (label && (x % 4 == 0) && y % 5 != 0) c = new Color(.19f, .13f, .09f);
                }
                px[y * S + x] = c;
            }
            var texture = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "Based_VanceQuest_" + item.Id, filterMode = FilterMode.Bilinear };
            texture.SetPixels32(px);
            texture.Apply();
            texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, S, S), new Vector2(.5f, .5f), 100f);
            sprite.name = "Based_VanceQuest_" + item.Id;
            sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return sprite;
        }
        catch (Exception error)
        {
            Mod.Warn("Vance quest item " + item.Id + ": its icon could not be drawn, it keeps the default icon: " + error.Message);
            return null;
        }
    }

    // The polaroid, the King's note, the letters' stack of envelopes and the tooth, drawn on a 64 x 64 canvas; no rendered
    // icon exists for them.
    private static Sprite? DrawnIcon(Item item)
    {
        try
        {
            const int S = 64;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                Color c = Color.clear;
                if (item.Shape == "polaroid")
                {
                    // A white instant-photo frame, wider at the bottom, around a dim shot of a figure on a mattress.
                    bool frame = x >= 10 && x < 54 && y >= 4 && y < 60;
                    bool photo = x >= 14 && x < 50 && y >= 18 && y < 56;
                    if (frame) c = item.Tint;
                    if (photo)
                    {
                        c = Color.Lerp(new Color(.1f, .11f, .09f), new Color(.24f, .22f, .16f), (y - 18) / 38f);
                        bool mattress = y >= 22 && y < 30 && x >= 17 && x < 47;
                        float hx = x - 21f, hy = y - 32f;
                        bool head = hx * hx + hy * hy <= 9f;
                        bool body = y >= 29 && y < 34 && x >= 24 && x < 43;
                        if (mattress) c = new Color(.42f, .38f, .26f);
                        if (head || body) c = new Color(.62f, .55f, .46f);
                    }
                }
                else if (item.Shape == "kingnote")
                {
                    // A crumpled, greasy page with a crude crown scrawled at the top and a few lines below it.
                    int edge = (x * 7 + y * 3) % 5 == 0 ? 1 : 0;
                    bool inside = x >= 12 + edge && x < 52 - edge && y >= 6 + edge && y < 58 - edge;
                    if (inside)
                    {
                        float grease = Mathf.PerlinNoise(x * .13f, y * .13f);
                        c = Color.Lerp(item.Tint, new Color(.42f, .34f, .18f), grease > .6f ? .5f : grease * .25f);
                        bool crownBase = y >= 40 && y < 43 && x >= 22 && x < 42;
                        bool crownPeaks = y >= 43 && y < 51 && (Math.Abs(x - 23) <= (51 - y) / 3 || Math.Abs(x - 32) <= (51 - y) / 3 || Math.Abs(x - 41) <= (51 - y) / 3);
                        bool ink = (y - 12) % 6 == 0 && y < 34 && x >= 17 && x < 47 - (y % 4) * 3;
                        if (crownBase || crownPeaks || ink) c = new Color(.16f, .1f, .06f);
                    }
                }
                else if (item.Shape == "letters")
                {
                    // Three envelopes fanned out, the top one with its flap and a seal.
                    for (int k = 0; k < 3; k++)
                    {
                        int dx = k * 5 - 5, dy = k * 3 - 3;
                        bool inside = x >= 8 + dx + 4 && x < 48 + dx + 4 && y >= 16 + dy + 4 && y < 44 + dy + 4;
                        if (!inside) continue;
                        c = Color.Lerp(item.Tint, new Color(.5f, .42f, .3f), .18f * (2 - k));
                        int lx = x - (8 + dx + 4), ly = y - (16 + dy + 4);
                        bool flap = ly >= 28 - Math.Abs(lx - 20) * 28 / 20 && ly < 28 && ly >= 14;
                        if (flap && Math.Abs(ly - (28 - Math.Abs(lx - 20) * 28 / 20)) <= 1) c = new Color(.3f, .22f, .15f);
                        if (k == 2 && lx >= 17 && lx < 24 && ly >= 12 && ly < 19) c = new Color(.6f, .1f, .08f);
                    }
                }
                else
                {
                    // A molar: a rounded crown, two roots.
                    float cx = x - 31.5f, cy = y - 36f;
                    bool crown = cx * cx / (19f * 19f) + cy * cy / (15f * 15f) <= 1f && y >= 28;
                    bool rootL = Math.Abs(x - 24) < 5 - (28 - y) / 8 && y >= 6 && y < 30;
                    bool rootR = Math.Abs(x - 39) < 5 - (28 - y) / 8 && y >= 6 && y < 30;
                    if (crown || rootL || rootR)
                    {
                        c = Color.Lerp(item.Tint, new Color(.5f, .4f, .2f), y < 22 ? .35f : (x + y) % 9 == 0 ? .2f : 0f);
                        if (y > 44 && x > 22 && x < 30) c = Color.Lerp(c, Color.white, .5f);
                    }
                }
                px[y * S + x] = c;
            }
            var texture = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "Based_VanceQuest_" + item.Id, filterMode = FilterMode.Bilinear };
            texture.SetPixels32(px);
            texture.Apply();
            texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, S, S), new Vector2(.5f, .5f), 100f);
            sprite.name = "Based_VanceQuest_" + item.Id;
            sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return sprite;
        }
        catch (Exception error)
        {
            Mod.Warn("Vance quest item " + item.Id + ": its icon could not be drawn, it keeps the default icon: " + error.Message);
            return null;
        }
    }

    internal static string Describe() =>
        "vance quest items: " + string.Join(", ", All.Select(i => i.Id + "=" + (Outcome.TryGetValue(i.Id, out var o) ? o : "not built")));
}
