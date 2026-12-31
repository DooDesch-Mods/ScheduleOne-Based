using System.Reflection;
using Based.Content;
using Based.Core;
using Based.UI;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppScheduleOne;
using Il2CppScheduleOne.Building;
using Il2CppScheduleOne.Core.Equipping.Framework;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.Equipping;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.ItemFramework;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.UI;
using UnityEngine;
using UnityEngine.Events;

namespace Based.Runtime;

// The plan as an item. To the game it is a wall decoration: the definition is a clone of a vanilla artwork, so placing,
// saving, co-op and picking it up by right click are the game's own. The look comes from the item id on every peer.
// Each site has its own item, so a folder knows which plan it opens and carries that property's name.
internal static class ProjectFolder
{
    private sealed class Folder
    {
        public SiteDefinition Site = null!;
        public BuildableItemDefinition? Definition;
        public readonly List<BuildableItem> Hung = new();
        public bool Gift;
    }

    private const string IconResource = "Based.Assets.folder-icon.png";
    private const float Standoff = .002f, BoxDepth = .02f, TalkDepth = .04f, InteractionRange = 4f, ClickCooldown = .35f;
    private const float HeldScale = .173f;
    private const float HeldSearchInterval = .25f;
    private static Transform? _heldModel;
    private static float _nextHeldSearch;
    private static readonly Vector3 HeldOffset = new(.13f, .23f, .013f);
    private static readonly string[] WallDonors = { "artworklines", "artworkmillie", "artworkoffer", "artworkbeachday", "artworkmenace", "artworkrapscallion" };
    private static readonly string[] HandDonors = { "friendlynote1", "friendlynote2", "friendlynote3" };
    private static readonly Dictionary<string, Folder> Folders = new(StringComparer.Ordinal);
    private static Sprite? _icon;
    private static Transform? _holder;
    private static IntPtr _placing;
    private static float _nextClick;
    private static bool _failed;

    private static Folder Of(SiteDefinition site)
    {
        if (!Folders.TryGetValue(site.FolderItemId, out var folder))
            Folders[site.FolderItemId] = folder = new Folder { Site = site };
        return folder;
    }

    // The site whose folder this item is, or nothing for every other item.
    internal static SiteDefinition? SiteOf(string? itemId) =>
        itemId == null ? null : Mod.Sites.FirstOrDefault(site => site.FolderItemId == itemId);

    // The site of the folder in the hand.
    internal static SiteDefinition? HeldSite
    {
        get
        {
            var inventory = PlayerSingleton<PlayerInventory>.Instance;
            return inventory == null || inventory.EquippedItem == null ? null : SiteOf(inventory.EquippedItem.ID);
        }
    }

    private static bool Carried(SiteDefinition site)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        return inventory != null && inventory.GetAmountOfItem(site.FolderItemId) > 0;
    }

    private static List<BuildableItem> Hung(SiteDefinition site)
    {
        var hung = Of(site).Hung;
        hung.RemoveAll(item => item == null || item.IsDestroyed);
        return hung;
    }

    // Offered only while nothing else tells the player how the work is going. Doubles would do no harm.
    // A bought permit keeps it on offer, since the folder is where its builds are ordered.
    internal static bool Offered(SiteDefinition site)
    {
        var first = Mod.StageOf(site, site.UpgradeId);
        bool started = first is UpgradeStage.RightsOwned or UpgradeStage.Constructing
            || first == UpgradeStage.Complete && site.Upgrade.IsPermit
            || Mod.Constructing(site) != null;
        return started && Hung(site).Count == 0 && !Carried(site);
    }

    // A folder in the pocket or on a wall: the player still has the plans.
    internal static bool Present(SiteDefinition site) => Hung(site).Count > 0 || Carried(site);

    internal static bool Fits(SiteDefinition site)
    {
        var definition = Of(site).Definition;
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        return definition != null && inventory != null && inventory.CanItemFitInInventory(definition.GetDefaultInstance(1), 1);
    }

    internal static void GiveAfterPayment(SiteDefinition site) => Of(site).Gift = true;

    internal static void Register()
    {
        if (_failed) return;
        foreach (var site in Mod.Sites)
        {
            var folder = Of(site);
            if (folder.Definition == null && !Build(folder)) return;
            if (!Registry.ItemExists(site.FolderItemId))
            {
                Registry.Instance.AddToRegistry(folder.Definition);
                Mod.Log("Project folder item registered: " + site.FolderItemId + ".");
                ApplyText(site);
                continue;
            }
            var found = Registry.GetItem(site.FolderItemId);
            if (found != null && !string.Equals(found.ID, site.FolderItemId, StringComparison.OrdinalIgnoreCase))
                MelonLoader.MelonLogger.Error("[Based] The project folder's id " + site.FolderItemId + " collides with " + found.ID + "; the item is unavailable.");
        }
    }

    // Name and description through S1API's wrapper, which keeps them where the 0.4.8 getters read them. On 0.4.7 the
    // fields are already written in Build.
    private static void ApplyText(SiteDefinition site)
    {
        if (!DooDesch.Compat.GameCompat.Is048) return;
        var item = S1API.Items.ItemManager.GetItemDefinition(site.FolderItemId);
        if (item == null)
        {
            Mod.Warn("The project folder item " + site.FolderItemId + " is not known to S1API after registering; it keeps the cloned artwork's name and description.");
            return;
        }
        item.Name = DisplayName(site);
        item.Description = Text.T("Left click to read, or hang it on a wall.");
        Mod.Log("Project folder text set for " + site.FolderItemId + ".");
    }

    internal static void Reset()
    {
        foreach (var folder in Folders.Values)
        {
            folder.Hung.Clear();
            folder.Gift = false;
        }
        _placing = IntPtr.Zero;
        PlanBoard.Reset();
    }

    internal static void Tick()
    {
        foreach (var site in Mod.Sites)
        {
            var folder = Of(site);
            if (folder.Gift && Mod.Engine.GetUpgrade(site.Base.Id, site.UpgradeId).Stage != UpgradeStage.RightsMissing)
            {
                folder.Gift = false;
                Give(site);
            }
            if (folder.Hung.RemoveAll(item => item == null || item.IsDestroyed) > 0) Mod.Log("A project folder left the wall: " + site.Base.Id + ".");
        }
        var held = HeldSite;
        SyncPlacement(held != null);
        foreach (var site in Mod.Sites)
        {
            var hung = Of(site).Hung;
            bool readable = held == site;
            for (int i = 0; !readable && i < hung.Count; i++) readable = PlanBoard.Readable(hung[i].transform.position);
            PlanBoard.Tick(site, held == site || hung.Count > 0, readable);
        }
        if (held != null) PollClick(held);
    }

    // Returns what the plan shows when the item could not be handed over, or nothing.
    internal static string Give(SiteDefinition site)
    {
        var definition = Of(site).Definition;
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        if (definition == null || inventory == null)
        {
            Mod.Warn("Project folder for " + site.Base.Id + " not given: the " + (definition == null ? "item" : "inventory") + " is not ready.");
            return Text.T("No room for the project folder.");
        }
        var item = definition.GetDefaultInstance(1);
        if (!inventory.CanItemFitInInventory(item, 1))
        {
            Mod.Log("Project folder for " + site.Base.Id + " not given: the inventory is full.");
            Notify(site, Text.T("No room for the project folder."));
            return Text.T("No room for the project folder.");
        }
        inventory.AddItemToInventory(item);
        Notify(site, Text.T("Left click to read, or hang it on a wall."));
        Mod.Log("Project folder added to the inventory: " + site.Base.Id + ".");
        return "";
    }

    internal static void NoteClosed() => _nextClick = Time.unscaledTime + ClickCooldown;

    // The item carries its property's name.
    private static string DisplayName(SiteDefinition site) => Text.T("{0} - Project folder", Text.T(site.PropertyName));

    private static void Notify(SiteDefinition site, string line)
    {
        if (Notices.Send(DisplayName(site), line, _icon, 8f, false)) Mod.Log("Project folder notice shown: " + line);
    }

    // The ghost shows on a wall that takes the item, where the game's own click hangs it. Anywhere else the click reads it.
    private static void PollClick(SiteDefinition site)
    {
        if (BuildPlan.Site != null || Time.unscaledTime < _nextClick) return;
        if (!GameInput.GetButtonDown(GameInput.ButtonCode.PrimaryClick) || GameInput.IsTyping) return;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        if (camera == null || camera.activeUIElements.Count > 0) return;
        if (AimedAtWall()) { Mod.Log("Left click hangs the project folder."); return; }
        Open(site, "left click in hand");
    }

    private static void Open(SiteDefinition site, string how)
    {
        if (BuildPlan.Site != null) { Mod.Log("Project folder ignored (" + how + "): the plan is already open."); return; }
        Mod.Log("Project folder opened by " + how + ".");
        BuildPlan.Open(site, standalone: true);
    }

    internal static void DebugOpen(SiteDefinition site) => Open(site, "console");

    private static bool AimedAtWall()
    {
        var manager = NetworkSingleton<BuildManager>.Instance;
        if (manager == null || !manager.isBuilding || manager.currentBuildHandler == null) return false;
        var update = manager.currentBuildHandler.GetComponent<BuildUpdate_Surface>();
        return update != null && update.validPosition;
    }

#if DEBUG
    internal static void DebugHang()
    {
        var manager = NetworkSingleton<BuildManager>.Instance;
        var update = manager?.currentBuildHandler?.GetComponent<BuildUpdate_Surface>();
        if (update == null) throw new InvalidOperationException("No wall placement is running.");
        if (!update.validPosition) throw new InvalidOperationException("The aim is not on a wall that takes the folder.");
        update.Place();
        Mod.Log("baseddiag: project folder placed through the game's placement.");
    }

    // Takes the folder into the hand from the hotbar, as the number key would.
    // Equips the hotbar slot that holds the site's folder, or with empty set the first empty slot, so the hands are free.
    internal static int DebugHold(SiteDefinition site, bool empty = false)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance ?? throw new InvalidOperationException("No player inventory.");
        for (int i = 0; i < inventory.hotbarSlots.Count; i++)
        {
            var slot = inventory.hotbarSlots[i];
            if (slot == null) continue;
            if (empty)
            {
                if (slot.ItemInstance != null) continue;
                EquipOnly(inventory, slot);
                return i + 1;
            }
            if (slot.ItemInstance == null || !string.Equals(slot.ItemInstance.ID, site.FolderItemId, StringComparison.OrdinalIgnoreCase)) continue;
            EquipOnly(inventory, slot);
            return i + 1;
        }
        throw new InvalidOperationException(empty ? "No empty hotbar slot." : "The project folder of " + site.Base.Id + " is not on the hotbar; give it first.");
    }

    // Equip alone selects the slot without letting go of the one in hand; the number key deselects that one first.
    // Selecting a selected slot again spawns a second hand model and loses the first, so a selected slot stays as it is.
    internal static void EquipOnly(PlayerInventory inventory, HotbarSlot target)
    {
        for (int i = 0; i < inventory.hotbarSlots.Count; i++)
        {
            var slot = inventory.hotbarSlots[i];
            if (slot == null || slot.Pointer == target.Pointer || !slot.IsSelected) continue;
            slot.Deselect();
            Mod.Log("baseddiag: hotbar slot " + (i + 1) + " let go.");
        }
        if (target.IsSelected) { Mod.Log("baseddiag: the hotbar slot is already in hand."); return; }
        inventory.Equip(target);
    }

    // Hangs a folder on the wall nearest to the player through the game's own spawn, as a placement would.
    // A co-op join test needs one on a wall: its spawn data carries the item to a joining client.
    internal static string DebugWall(SiteDefinition site)
    {
        if (!Il2CppFishNet.InstanceFinder.IsServer) throw new InvalidOperationException("Only the host can hang a folder by console.");
        var definition = Of(site).Definition;
        if (definition == null) throw new InvalidOperationException("The project folder item of " + site.Base.Id + " is not built.");
        var manager = NetworkSingleton<BuildManager>.Instance;
        if (manager == null) throw new InvalidOperationException("The build manager is not ready.");
        var player = Player.Local;
        if (player == null) throw new InvalidOperationException("No local player.");
        Vector3 from = player.transform.position + Vector3.up * 1.4f;
        Surface? best = null;
        Vector3 point = default;
        float bestDistance = float.MaxValue;
        var walls = UnityEngine.Object.FindObjectsOfType<Surface>()
            .Where(s => s.SurfaceType == Surface.ESurfaceType.Wall && s.ParentProperty != null).ToList();
        // A neighbouring property's wall box can enclose the player; the site's own walls come first.
        var own = walls.Where(s => string.Equals(s.ParentProperty.PropertyName, site.PropertyName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (own.Count > 0) walls = own;
        else Mod.Warn("baseddiag: no wall surface of " + site.PropertyName + " loaded; the nearest wall of any property is used.");
        // A wall that reaches the player's chest height comes first, so the folder hangs where a player would put it;
        // a low or high strip of wall is the fallback.
        for (int pass = 0; pass < 2 && best == null; pass++)
        {
            foreach (var surface in walls)
            {
                var collider = surface.GetComponentInChildren<Collider>();
                if (collider == null) continue;
                Vector3 closest = collider.ClosestPoint(from);
                if (pass == 0 && Mathf.Abs(closest.y - from.y) > 0.3f) continue;
                float distance = Vector3.Distance(closest, from);
                // A box around the player has no side to hang on: the closest point is the player itself.
                if (distance < 0.05f || distance >= bestDistance) continue;
                best = surface;
                point = closest;
                bestDistance = distance;
            }
            if (pass == 0 && best == null) Mod.Warn("baseddiag: no wall at chest height near the player; the nearest wall at any height is used.");
        }
        if (best == null) throw new InvalidOperationException("No wall surface in the loaded world.");
        // Same pose as the placement ghost (BuildUpdate_Surface.PositionObjectInFrontOfPlayer): the item's BuildPoint
        // sits on the wall point and looks along the wall normal, which points back toward the player.
        Vector3 normal = from - point;
        normal.y = 0f;
        normal = normal.sqrMagnitude > 0.0001f ? normal.normalized : -best.transform.forward;
        Quaternion rotation = Quaternion.LookRotation(normal, Vector3.up);
        Vector3 position = point;
        var built = definition.BuiltItem;
        var buildPoint = built != null ? built.BuildPoint : null;
        if (buildPoint != null)
        {
            Quaternion localRotation = Quaternion.Inverse(built!.transform.rotation) * buildPoint.rotation;
            rotation *= Quaternion.Inverse(localRotation);
            position = point - rotation * built.transform.InverseTransformPoint(buildPoint.position);
        }
        else Mod.Warn("baseddiag: the folder item has no BuildPoint; it hangs by its root and may sit in the wall.");
        var item = manager.CreateSurfaceItem(definition.GetDefaultInstance(1), best, best.GetRelativePosition(position), best.GetRelativeRotation(rotation));
        string where = best.ParentProperty.PropertyName + " wall " + best.name + " at " + point + " (" + bestDistance.ToString("0.0") + " m away)";
        if (item == null) throw new InvalidOperationException("The game did not create the folder on " + where + ".");
        return where;
    }

    internal static string DebugState(SiteDefinition site)
    {
        var hung = string.Join("; ", Hung(site).Select(i => i.transform.position.ToString()));
        return site.Base.Id + ": holding=" + (HeldSite == site) + ", carried=" + Carried(site) + ", aimedAtWall=" + AimedAtWall()
               + ", hotbar=[" + string.Join(",", HotbarNumbers(site)) + "], hung=[" + hung + "]";
    }

    private static List<int> HotbarNumbers(SiteDefinition site)
    {
        var numbers = new List<int>();
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        if (inventory == null) return numbers;
        for (int i = 0; i < inventory.hotbarSlots.Count; i++)
        {
            var item = inventory.hotbarSlots[i]?.ItemInstance;
            if (item != null && string.Equals(item.ID, site.FolderItemId, StringComparison.OrdinalIgnoreCase)) numbers.Add(i + 1);
        }
        return numbers;
    }

    // A test hand-over puts the folder in one known slot: other folders of the site go, and whatever sat in that
    // slot moves to a free one.
    internal static string DebugSlot(SiteDefinition site, int number)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance ?? throw new InvalidOperationException("No player inventory.");
        var definition = Of(site).Definition ?? throw new InvalidOperationException("The folder item of " + site.Base.Id + " is not registered.");
        if (number < 1 || number > inventory.hotbarSlots.Count) throw new ArgumentException("Hotbar slot 1-" + inventory.hotbarSlots.Count + ".");
        var target = inventory.hotbarSlots[number - 1];
        int removed = 0;
        for (int i = 0; i < inventory.hotbarSlots.Count; i++)
        {
            var slot = inventory.hotbarSlots[i];
            if (i == number - 1 || slot?.ItemInstance == null || !string.Equals(slot.ItemInstance.ID, site.FolderItemId, StringComparison.OrdinalIgnoreCase)) continue;
            slot.ClearStoredInstance();
            removed++;
        }
        if (target.ItemInstance != null && string.Equals(target.ItemInstance.ID, site.FolderItemId, StringComparison.OrdinalIgnoreCase))
            return "already there, " + removed + " other folder(s) removed";
        var moved = target.ItemInstance;
        if (moved != null) target.ClearStoredInstance();
        target.SetStoredItem(definition.GetDefaultInstance(1));
        string result = "placed, " + removed + " other folder(s) removed";
        if (moved == null) return result;
        if (inventory.CanItemFitInInventory(moved, moved.Quantity))
        {
            inventory.AddItemToInventory(moved);
            return result + ", " + moved.Quantity + "x " + moved.ID + " moved to slot " + string.Join(",", Slots(inventory, moved.ID));
        }
        Mod.Warn("baseddiag: " + moved.Quantity + "x " + moved.ID + " from hotbar slot " + number + " found no free slot and is gone.");
        return result + ", " + moved.ID + " lost (inventory full)";
    }

    private static IEnumerable<int> Slots(PlayerInventory inventory, string id)
    {
        for (int i = 0; i < inventory.hotbarSlots.Count; i++)
            if (inventory.hotbarSlots[i]?.ItemInstance?.ID == id) yield return i + 1;
    }
#endif

    // Placing runs while the folder is in the hand, as for a painting. It only stops a placement it started itself.
    private static void SyncPlacement(bool holding)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        IntPtr wanted = holding && inventory.Equippable != null ? inventory.EquippedItem.Pointer : IntPtr.Zero;
        if (_placing != IntPtr.Zero && _placing != wanted) StopPlacing();
        if (wanted == IntPtr.Zero || _placing != IntPtr.Zero) return;
        _placing = wanted;
        var manager = NetworkSingleton<BuildManager>.Instance;
        if (manager == null) { Mod.Warn("Project folder cannot be hung: the build manager is not ready."); return; }
        manager.StartBuilding(inventory.EquippedItem);
        Mod.Log("Project folder placement started.");
    }

    private static void StopPlacing()
    {
        IntPtr was = _placing;
        _placing = IntPtr.Zero;
        var manager = NetworkSingleton<BuildManager>.Instance;
        if (manager == null || !manager.isBuilding || manager.currentBuildHandler == null)
        {
            Mod.Log("Project folder placement was already over.");
            return;
        }
        var update = manager.currentBuildHandler.GetComponent<BuildUpdate_Surface>();
        if (update == null || update.ItemInstance == null || update.ItemInstance.Pointer != was)
        {
            Mod.Log("The running placement is not the project folder's; left alone.");
            return;
        }
        manager.StopBuilding();
        Mod.Log("Project folder placement stopped.");
    }

    // Hides the artwork the prefab brought and puts the folder where it hung.
    internal static void Dress(SiteDefinition site, BuildableItem item, bool ghost)
    {
        Transform root = item.transform;
        if (root.Find(PlanBoard.ModelName) != null) return;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        var caption = FindNamed(root, "Name");
        if (caption != null) caption.gameObject.SetActive(false);
        var model = PlanBoard.CreateModel(site, root);
        model.transform.localPosition = new Vector3(0f, 0f, Standoff);
        FitBox(item);
        if (ghost)
        {
            model.AddComponent<OverrideGhostMaterial>();
            Mod.Log("Project folder ghost dressed.");
            return;
        }
        foreach (var collider in root.GetComponentsInChildren<Collider>(true))
            if (collider != item.BoundingCollider) collider.enabled = false;
        var box = model.AddComponent<BoxCollider>();
        box.size = new Vector3(PlanBoard.Width, PlanBoard.Height, TalkDepth);
        box.center = new Vector3(0f, 0f, TalkDepth / 2f);
        var interact = model.AddInteraction();
        interact.SetMessage(Text.T("Read plan"));
        interact.MaxInteractionRange = InteractionRange;
        interact.RequiresUniqueClick = true;
        interact.onInteractStart.AddListener((UnityAction)(() => Open(site, "interaction on the wall")));
        Of(site).Hung.Add(item);
        Mod.Log("Project folder hung at " + root.position + ": " + site.Base.Id + ".");
    }

    // The placement code measures wall penetration with this box. The prefab's box is turned about z, which that code ignores.
    private static void FitBox(BuildableItem item)
    {
        var box = item.BoundingCollider;
        if (box == null) { Mod.Warn("The project folder's wall item has no bounding box to resize."); return; }
        box.transform.localRotation = Quaternion.identity;
        box.size = new Vector3(PlanBoard.Width, PlanBoard.Height, BoxDepth);
        box.center = new Vector3(0f, 0f, BoxDepth / 2f);
    }

    // On a wall that takes the folder the ghost stands in for the one in the hand.
    internal static void SwitchHeld(bool onWall)
    {
        if (_heldModel == null && Time.unscaledTime >= _nextHeldSearch)
        {
            _nextHeldSearch = Time.unscaledTime + HeldSearchInterval;
            _heldModel = FindHeldModel();
        }
        if (_heldModel != null && _heldModel.gameObject.activeSelf == onWall) _heldModel.gameObject.SetActive(!onWall);
    }

    // The older route spawns the item under the equip container, the first-person route without a parent.
    private static Transform? FindHeldModel()
    {
        var container = PlayerSingleton<PlayerInventory>.Instance?.EquipContainer;
        var held = container == null ? null : FindNamed(container, PlanBoard.ModelName);
        if (held != null) return held;
        foreach (var item in UnityEngine.Object.FindObjectsOfType<FPEquippedItem>())
        {
            held = FindNamed(item.transform, PlanBoard.ModelName);
            if (held != null) return held;
        }
        return null;
    }

    private static Transform? FindNamed(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var hit = FindNamed(root.GetChild(i), name);
            if (hit != null) return hit;
        }
        return null;
    }

    private static bool Build(Folder folder)
    {
        var site = folder.Site;
        var wall = WallDonors.Select(id => Registry.GetItem(id)?.TryCast<BuildableItemDefinition>())
            .FirstOrDefault(d => d != null && d.BuiltItem != null && d.BuiltItem.TryCast<SurfaceItem>() != null);
        var note = HandDonors.Select(id => Registry.GetItem(id)?.TryCast<StorableItemDefinition>()).FirstOrDefault(d => d != null);
        if (wall == null || note == null)
        {
            _failed = true;
            MelonLoader.MelonLogger.Error("[Based] The project folder is unavailable: this game build has no " + (wall == null ? "wall artwork" : "friendly note") + " to clone.");
            return false;
        }
        _icon ??= LoadIcon();
        var definition = UnityEngine.Object.Instantiate(wall);
        definition.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        definition.name = "Based_ProjectFolder_" + site.FolderItemId;
        // 0.4.8 made ID and Icon get-only over _id and _icon, and Name and Description read a LocalizedString; the text
        // is set through S1API once the definition is registered (ApplyText). 0.4.7 has plain public fields.
        DooDesch.Compat.GameCompat.Set(definition, site.FolderItemId, "_id", "ID");
        DooDesch.Compat.GameCompat.Set(definition, _icon != null ? _icon : note.Icon, "_icon", "Icon");
        if (!DooDesch.Compat.GameCompat.Is048)
        {
            DooDesch.Compat.GameCompat.Set(definition, DisplayName(site), "Name");
            DooDesch.Compat.GameCompat.Set(definition, Text.T("Left click to read, or hang it on a wall."), "Description");
        }
        definition.Category = note.Category;
        definition.StackLimit = 1;
        definition.UsableInFilters = note.UsableInFilters;
        definition.legalStatus = note.legalStatus;
        definition.AvailableInDemo = note.AvailableInDemo;
        definition.EquipMode = note.EquipMode;
        definition.Equippable = note.Equippable;
        definition.EquippableData = note.EquippableData;
        definition.CustomItemUI = note.CustomItemUI;
        definition.CustomInfoContent = note.CustomInfoContent;
        definition.BasePurchasePrice = 0f;
        definition.ShopCategories = note.ShopCategories;
        definition.RequiresLevelToPurchase = note.RequiresLevelToPurchase;
        definition.RequiredRank = note.RequiredRank;
        definition.ResellMultiplier = 0f;
        definition.StoredItem = note.StoredItem;
        definition.PickpocketDifficultyMultiplier = note.PickpocketDifficultyMultiplier;
        definition.StationItem = note.StationItem;
        definition.CombatUtility = note.CombatUtility;
        definition.BuildSoundType = BuildableItemDefinition.EBuildSoundType.Cardboard;
        DressHand(site, definition);
        folder.Definition = definition;
        Mod.Log("Project folder item " + site.FolderItemId + " built from " + wall.ID + " and " + note.ID + ".");
        return true;
    }

    // An item takes one of two routes into the hand, chosen by the donor. Both get a private copy wearing the folder.
    private static void DressHand(SiteDefinition site, BuildableItemDefinition definition)
    {
        if (definition.EquippableData != null && definition.EquippableData.FirstPersonEquippedItemPrefab != null)
        {
            var data = UnityEngine.Object.Instantiate(definition.EquippableData);
            data.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            data.name = "Based_FolderEquippableData";
            var prefab = CloneForHand(site, data.FirstPersonEquippedItemPrefab.gameObject).GetComponent<FPEquippedItem>();
            if (prefab == null) Mod.Warn("The cloned first-person prefab lost its component; the hand shows the donor.");
            else
            {
                data.FirstPersonEquippedItemPrefab = prefab;
                definition.EquippableData = data;
            }
        }
        if (definition.Equippable != null)
            definition.Equippable = CloneForHand(site, definition.Equippable.gameObject).GetComponent<Equippable>();
    }

    // The clone sits under an inactive parent so its Awake never runs. Deactivating the clone itself would carry over to every copy.
    private static GameObject CloneForHand(SiteDefinition site, GameObject donor)
    {
        if (_holder == null)
        {
            var holder = new GameObject("Based_FolderHeldDonor");
            holder.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(holder);
            _holder = holder.transform;
        }
        var clone = UnityEngine.Object.Instantiate(donor, _holder);
        clone.name = "Based_FolderHeld";
        foreach (var renderer in clone.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
        var model = PlanBoard.CreateModel(site, clone.transform);
        model.transform.localPosition = HeldOffset;
        // The note's sheet is turned about its height; the folder's face points the other way round than the sheet's.
        model.transform.localRotation = new Quaternion(3.700832E-08f, -0.99805033f, 0.06241523f, 2.9098615E-07f) * Quaternion.Euler(0f, 180f, 0f);
        model.transform.localScale = Vector3.one * HeldScale;
        model.layer = clone.layer;
        return clone;
    }

    private static Sprite? LoadIcon()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(IconResource);
        if (stream == null) { Mod.Warn("Project folder icon resource is missing; the note's icon stays."); return null; }
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
        if (!ImageConversion.LoadImage(texture, (Il2CppStructArray<byte>)buffer.ToArray(), false))
        {
            Mod.Warn("Project folder icon could not be decoded; the note's icon stays.");
            return null;
        }
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}

// Runs on every peer for a placed folder and for one restored from a save, so the item id is all that has to travel.
[HarmonyPatch(typeof(SurfaceItem), nameof(SurfaceItem.InitializeSurfaceItem))]
internal static class DressHungFolder
{
    private static void Postfix(SurfaceItem __instance, ItemInstance instance)
    {
        var site = ProjectFolder.SiteOf(instance?.ID);
        if (site == null) return;
        try { ProjectFolder.Dress(site, __instance, ghost: false); }
        catch (Exception error) { Mod.Warn("Dressing a hung project folder failed: " + error); }
    }
}

[HarmonyPatch(typeof(BuildStart_Surface), nameof(BuildStart_Surface.CreateGhostModel))]
internal static class DressFolderGhost
{
    private static void Postfix(BuildableItemDefinition itemDefinition, SurfaceItem __result)
    {
        var site = ProjectFolder.SiteOf(itemDefinition?.ID);
        if (__result == null || site == null) return;
        try { ProjectFolder.Dress(site, __result, ghost: true); }
        catch (Exception error) { Mod.Warn("Dressing the project folder ghost failed: " + error); }
    }
}

[HarmonyPatch(typeof(BuildUpdate_Surface), nameof(BuildUpdate_Surface.LateUpdate))]
internal static class SwitchFolderGhostAndHand
{
    private static void Postfix(BuildUpdate_Surface __instance)
    {
        var item = __instance.ItemInstance;
        if (ProjectFolder.SiteOf(item?.ID) == null) return;
        try
        {
            var ghost = __instance.GhostModel;
            var model = ghost == null ? null : ghost.transform.Find(PlanBoard.ModelName);
            if (model != null && model.gameObject.activeSelf != __instance.validPosition) model.gameObject.SetActive(__instance.validPosition);
            ProjectFolder.SwitchHeld(__instance.validPosition);
        }
        catch (Exception error) { Mod.Warn("Switching the project folder between ghost and hand failed: " + error); }
    }
}
