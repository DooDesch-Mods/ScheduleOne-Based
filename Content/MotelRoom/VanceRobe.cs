using Based.Core;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.Avatar;
using Il2CppScheduleOne.Clothing;
using Il2CppScheduleOne.Core.Avatar;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using S1API.Items.Clothing;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The congregation robe: the reward of "Wake them". A clothing item for the waist slot whose avatar object is a copy of the
// game's belt object with the priest gown's mesh and materials (the gown Mr. Vance wears is an NPC-only accessory, so the
// player's outfit cannot take it directly). The copy is registered with the avatar library under its own id, on every peer,
// so other players see it on the one who wears it.
internal static class VanceRobe
{
    internal const string ItemId = "based_congregation_robe", AvatarId = "based_congregation_robe";
    internal const string ItemName = "Congregation robe";
    internal const string ItemDescription = "A robe of the Congregation of the Long Night. It smells of damp stone.";
    internal const string FactRobe = "vance.robe";

    private const string BeltId = "belt", GownPath = "Avatar/Accessories/Waist/PriestGown/PriestGown";

    private static bool _registered;
    private static string _outcome = "not registered";
    private static GameObject? _holder;

    internal static string Outcome => _outcome;

    // Called when the Main scene loads, before the save's items are read, so a robe in a saved inventory or outfit is found.
    internal static void Register()
    {
        if (_registered) return;
        _registered = true;
        try { _outcome = Build(); }
        catch (Exception error)
        {
            _outcome = "failed: " + error.Message;
            Mod.Error("The congregation robe could not be registered: " + error);
            return;
        }
        Mod.Log("The congregation robe is registered: " + _outcome + ".");
    }

    private static string Build()
    {
        var belt = Il2CppScheduleOne.Registry.GetItem(BeltId)?.TryCast<ClothingDefinition>() ?? throw new InvalidOperationException("the belt (the object the robe is copied from) is not in the registry");
        var beltObject = belt.ClothingAvatarObject ?? throw new InvalidOperationException("the belt has no avatar object");
        var gown = Resources.Load(GownPath)?.TryCast<GameObject>() ?? throw new InvalidOperationException("the priest gown prefab " + GownPath + " did not load");
        var gownRenderer = gown.GetComponentInChildren<SkinnedMeshRenderer>(true) ?? throw new InvalidOperationException("the priest gown has no skinned mesh");
        if (gownRenderer.sharedMesh == null) throw new InvalidOperationException("the priest gown's skinned mesh has no mesh");

        if (_holder == null)
        {
            _holder = new GameObject("Based_RobeHolder");
            _holder.SetActive(false);
            Object.DontDestroyOnLoad(_holder);
        }
        var copy = Object.Instantiate(beltObject.gameObject, _holder.transform);
        copy.name = "Based_CongregationRobe";
        var avatarObject = copy.GetComponent<AvatarObject>() ?? throw new InvalidOperationException("the copied belt has no avatar object");
        avatarObject._id = AvatarId;
        DooDesch.Compat.GameCompat.SetText(avatarObject, ItemName, "_name", "_localizedName");

        var renderers = copy.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        if (renderers.Length == 0) throw new InvalidOperationException("the copied belt has no skinned mesh to put the gown on");
        renderers[0].sharedMesh = gownRenderer.sharedMesh;
        var materials = gownRenderer.sharedMaterials;
        var own = new Material[materials.Length];
        for (int i = 0; i < materials.Length; i++) own[i] = materials[i] != null ? new Material(materials[i]) { name = "Based_Robe_" + i } : null!;
        renderers[0].sharedMaterials = own;
        // The belt's buckle and any further piece have no place on a gown.
        for (int i = 1; i < renderers.Length; i++) renderers[i].gameObject.SetActive(false);

        var library = AvatarObjectLibrary._avatarObjects;
        string libraryOutcome;
        if (library == null) throw new InvalidOperationException("the avatar library has no object list");
        if (library.ContainsKey(AvatarId)) libraryOutcome = "already in the avatar library";
        else
        {
            library.Add(AvatarId, avatarObject);
            libraryOutcome = "added to the avatar library";
        }

        var builder = ClothingItemCreator.CloneFrom(BeltId) ?? throw new InvalidOperationException("S1API could not clone the belt");
        builder.WithBasicInfo(ItemId, Text.T(ItemName), Text.T(ItemDescription), S1API.Items.ItemCategory.Clothing).Build();
        var definition = Il2CppScheduleOne.Registry.GetItem(ItemId)?.TryCast<ClothingDefinition>() ?? throw new InvalidOperationException("the robe is missing from the registry after its build");
        definition.ClothingAvatarObject = avatarObject;
        definition.Slot = EClothingSlot.Waist;
        definition.Colorable = true;
        definition.DefaultColor = EClothingColor.Black;
        definition.BasePurchasePrice = 0f;
        var icon = Icon();
        if (icon != null) DooDesch.Compat.GameCompat.Set(definition, icon, "_icon", "Icon");
        return "mesh " + gownRenderer.sharedMesh.name + ", " + own.Length + " material(s), " + libraryOutcome + ", " + (icon != null ? "drawn icon" : "belt icon");
    }

    // A 64 x 64 robe drawn here: a hooded dark shape with a pale cord.
    private static Sprite? Icon()
    {
        try
        {
            const int S = 64;
            var pixels = new Color32[S * S];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float half = y > 44 ? 7f + (58 - y) * .4f : 10f + (44 - y) * .42f;
                bool inside = y >= 4 && y < 58 && Mathf.Abs(x - 32) <= half;
                bool hood = y >= 50 && y < 58 && Mathf.Abs(x - 32) <= 8f - (y - 50) * .5f;
                bool opening = y >= 52 && y < 57 && Mathf.Abs(x - 32) <= 3f;
                Color c = Color.clear;
                if (inside || hood) c = new Color(.2f, .16f, .12f);
                if (inside && y >= 24 && y < 27) c = new Color(.72f, .66f, .5f);
                if (opening) c = new Color(.04f, .03f, .03f);
                pixels[y * S + x] = c;
            }
            var texture = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "Based_Robe_icon", filterMode = FilterMode.Bilinear };
            texture.SetPixels32(pixels);
            texture.Apply();
            texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, S, S), new Vector2(.5f, .5f), 100f);
            sprite.name = "Based_Robe_icon";
            sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return sprite;
        }
        catch (Exception error)
        {
            Mod.Warn("The congregation robe's icon could not be drawn; it keeps the belt's: " + error.Message);
            return null;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Giving it (once per player)
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Whether the finale's choice earned the robe.</summary>
    internal static bool Earned => VanceStory.Has(VanceStory.Milestone.Trip3) && VanceStory.Chosen == VanceStory.Choice.WakeThem;

    /// <summary>Whether this peer's player was given the robe.</summary>
    internal static bool GivenTo(string playerId) => playerId.Length > 0 && Mod.Engine.GetFact(FactRobe).Players.Contains(playerId);

    internal static void Listen() => VanceStory.Handle("robe", HostGive);

    // Host: marks the robe as given to the asking player, once.
    private static (bool Ok, string Reason) HostGive(int peer, string playerId, int arg)
    {
        if (!Earned)
        {
            Mod.Warn("Robe: " + playerId + " asked for the robe but the congregation was not woken (trip 3 " + VanceStory.Has(VanceStory.Milestone.Trip3) + ", choice " + VanceStory.Chosen + ").");
            return (false, "not-earned");
        }
        if (GivenTo(playerId))
        {
            Mod.Log("Robe: " + playerId + " has the robe already.");
            return (false, "already-given");
        }
        var mark = Mod.Engine.MarkFact(FactRobe, playerId);
        if (!mark.Applied)
        {
            Mod.Error("Robe: the gift to " + playerId + " could not be recorded: " + mark.Reason + ".");
            return (false, "not-recorded");
        }
        Mod.Changed();
        Mod.Log("Robe: the host gives the robe to " + playerId + ".");
        return (true, "given");
    }

    /// <summary>
    /// Gives this peer's player the robe once: asks the host, and puts the robe in the inventory when it agrees. Done runs with
    /// the outcome: (true, "given"), (false, "already-given"), (false, "not-earned"), (false, "inventory-full") or another reason.
    /// </summary>
    internal static void Give(Action<bool, string>? done)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        var definition = Il2CppScheduleOne.Registry.GetItem(ItemId);
        if (inventory == null || definition == null)
        {
            Mod.Error("Robe: cannot give it, " + (inventory == null ? "there is no player inventory" : "the item " + ItemId + " is not registered (" + _outcome + ")") + ".");
            done?.Invoke(false, inventory == null ? "no-inventory" : "no-item");
            return;
        }
        if (!inventory.CanItemFitInInventory(definition.GetDefaultInstance(1), 1))
        {
            Mod.Log("Robe: not given, the inventory is full.");
            done?.Invoke(false, "inventory-full");
            return;
        }
        VanceStory.Request("robe", 0, (ok, reason) =>
        {
            if (!ok)
            {
                Mod.Log("Robe: not given: " + reason + ".");
                done?.Invoke(false, reason);
                return;
            }
            var instance = definition.GetDefaultInstance(1);
            if (!inventory.CanItemFitInInventory(instance, 1))
            {
                Mod.Error("Robe: the host recorded the gift but the inventory filled up meanwhile; the robe is lost.");
                done?.Invoke(false, "inventory-full");
                return;
            }
            inventory.AddItemToInventory(instance);
            VanceJuiceMoments.Find("robe");
            Mod.Log("Robe: the congregation robe is in the inventory.");
            done?.Invoke(true, reason);
        });
    }

    internal static void Reset() { }

    internal static string Describe() => "robe: " + _outcome + ", earned " + Earned + ", given to " + Mod.Engine.GetFact(FactRobe).Players.Count + " player(s)";
}
