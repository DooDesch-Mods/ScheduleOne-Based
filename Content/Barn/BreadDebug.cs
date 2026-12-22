#if DEBUG
using System.Globalization;
using Based.Content.MotelRoom;
using UnityEngine;
using Object = UnityEngine.Object;
using LabOven = Il2CppScheduleOne.ObjectScripts.LabOven;
using NativeProduct = Il2CppScheduleOne.Product.ProductItemInstance;
using NativeRegistry = Il2CppScheduleOne.Registry;
using Pot = Il2CppScheduleOne.ObjectScripts.Pot;

namespace Based.Content.Barn;

// "baseddiag bread ...": the rye chain without waiting a day for a plant.
internal static class BreadDebug
{
    internal static string Run(List<string> args)
    {
        string what = args.Count > 1 ? args[1] : "status";
        bool on = args.Count > 2 && args[^1] is "on" or "1";
        switch (what)
        {
            case "status":
                return BlackRye.Describe() + " | " + DailyBread.Describe() + " | " + Enlightenment.Describe() + " | sack empty " + RyeSack.Empty + " | " + World();
            case "take":
                RyeSack.Take();
                return "asked the sack for seed";
            case "refill":
                RyeSack.Refill();
                return "sack empty " + RyeSack.Empty;
            case "clear":
                return Clear();
            case "hold":
                return Hold(int.Parse(args[2], CultureInfo.InvariantCulture));
            case "sober":
                Il2CppScheduleOne.PlayerScripts.Player.Local.ClearProduct();
                return Enlightenment.Describe();
            case "pots":
                return Sow(args.Count > 2 ? F(args[2]) : 1f);
            case "harvest":
                return Harvest();
            case "bake":
                return Bake(args.Count > 2 && args[2] == "tray");
            case "place":
                if (args.Count < 6) throw new ArgumentException("baseddiag bread place <itemId> <x> <z> <rotation>");
                return Place(args[2], F(args[3]), F(args[4]), int.Parse(args[5], CultureInfo.InvariantCulture));
            case "eat":
                Il2CppScheduleOne.PlayerScripts.Player.Local.ConsumeProduct(Loaf());
                return Enlightenment.Describe();
            case "feed":
                return Feed(args[2]);
            case "effect":
                Enlightenment.Force(on);
                return Enlightenment.Describe();
            case "pray":
                if (args.Count < 4) throw new ArgumentException("baseddiag bread pray <npcId> on|off");
                if (on) Enlightenment.CustomerStarts(args[2]);
                else Enlightenment.CustomerEnds(args[2]);
                return Enlightenment.Describe();
            case "yield":
                VanceStory.HostSet(BlackRye.YieldFact, on ? 1 : 0, "debug");
                return BlackRye.Describe();
            default:
                throw new ArgumentException("baseddiag bread [status|take|refill|pots <0..1>|clear|hold <slot>|sober|harvest|bake [tray]|place <itemId> <x> <z> <rotation>|eat|feed <npcId>|effect on/off|pray <npcId> on/off|yield 0/1]");
        }
    }

    private static float F(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    private static NativeProduct Loaf() => NativeRegistry.GetItem(DailyBread.ProductId)?.GetDefaultInstance(1)?.TryCast<NativeProduct>()
        ?? throw new InvalidOperationException("Daily Bread is not registered or no product");

    // What the checks count: pockets, pots, ovens and the ears on every rye plant.
    private static string World()
    {
        var pockets = Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerInventory>.Instance;
        string text = string.Join(" ", new[] { BlackRye.SeedId, BlackRye.EarId, DailyBread.ProductId }.Select(id => id + "=" + pockets.GetAmountOfItem(id)));
        var pots = Object.FindObjectsOfType<Pot>().Where(p => !p.isGhost).ToArray();
        text += ", pots " + pots.Length + (pots.Length > 0 ? " at " + At(pots[0].transform.position) : "") + ", ovens " + Object.FindObjectsOfType<LabOven>().Count(o => !o.isGhost);
        var rye = pots.Where(IsRye).ToArray();
        var each = rye.Select(p => p.Plant.IsFullyGrown ? p.Plant.FinalGrowthStage.GetComponentsInChildren<Il2CppScheduleOne.Growing.PlantHarvestable>(false).Length : 0).ToArray();
        return text + ", plants " + rye.Length + " ears " + each.Sum() + " each [" + string.Join(",", each) + "]";
    }

    internal static string At(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:0.00}, {1:0.00}, {2:0.00})", v.x, v.y, v.z);

    private static bool IsRye(Pot pot) => pot.Plant != null && pot.Plant.SeedDefinition != null && pot.Plant.SeedDefinition.ID == BlackRye.SeedId;

    private static string Clear()
    {
        int gone = 0;
        foreach (var pot in Object.FindObjectsOfType<Pot>())
        {
            if (!IsRye(pot)) continue;
            Object.Destroy(pot.Plant.gameObject);
            pot.Plant = null;
            gone++;
        }
        return gone + " rye plant(s) taken out";
    }

    // Takes a hotbar slot into the hand; -1 empties it.
    private static string Hold(int slot)
    {
        var pockets = Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerInventory>.Instance;
        if (pockets.EquippedSlotIndex != -1)
        {
            pockets.IndexAllSlots(pockets.EquippedSlotIndex).Deselect();
            pockets.EquippedSlotIndex = -1;
        }
        if (slot >= 0) pockets.Equip(pockets.IndexAllSlots(slot));
        return "in the hand: " + (pockets.isAnythingEquipped ? pockets.equippedSlot.ItemInstance.ID : "nothing");
    }

    // Every ear on every grown rye plant, through the game's own harvest.
    private static string Harvest()
    {
        int plants = 0, ears = 0;
        foreach (var plant in Object.FindObjectsOfType<Il2CppScheduleOne.Growing.Plant>())
        {
            if (plant.SeedDefinition == null || plant.SeedDefinition.ID != BlackRye.SeedId || !plant.IsFullyGrown) continue;
            plants++;
            foreach (var ear in plant.FinalGrowthStage.GetComponentsInChildren<Il2CppScheduleOne.Growing.PlantHarvestable>(false).ToArray())
            {
                ear.Harvest(true);
                ears++;
            }
        }
        return ears + " ear(s) harvested from " + plants + " plant(s), in the pockets "
            + Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerInventory>.Instance.GetAmountOfItem(BlackRye.EarId);
    }

    // Eight ears of premium quality in the nearest lab oven: baked in one go, or only laid out on its tray to be looked at.
    private static string Bake(bool tray)
    {
        var me = Il2CppScheduleOne.PlayerScripts.Player.Local.transform.position;
        var oven = Object.FindObjectsOfType<LabOven>().Where(o => !o.isGhost).OrderBy(o => (o.transform.position - me).sqrMagnitude).FirstOrDefault()
            ?? throw new InvalidOperationException("no lab oven in this world");
        const int count = 8;
        if (tray)
        {
            oven.IngredientSlot.AddItem(NativeRegistry.GetItem(BlackRye.EarId).GetDefaultInstance(count));
            var pieces = oven.CreateStationItems(count)
                ?? throw new InvalidOperationException("the oven at " + At(oven.transform.position) + " took no ears, its slot holds " + (oven.IngredientSlot.ItemInstance?.ID ?? "nothing"));
            oven.Door.SetPosition(1f);
            oven.WireTray.SetPosition(1f);
            // The game draws the pieces of a task only while the task runs; a picture needs them on a layer that always shows.
            var middle = Vector3.zero;
            foreach (var piece in pieces)
            {
                middle += piece.transform.position / pieces.Length;
                foreach (var part in piece.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = 0;
            }
            return pieces.Length + " ear(s) before the oven at " + oven.transform.position.ToString("F2") + ", their middle " + At(middle);
        }
        var bake = BlackRye.Baking ?? throw new InvalidOperationException("the ears have no oven module");
        oven.SendCookOperation(new Il2CppScheduleOne.ObjectScripts.OvenCookOperation(BlackRye.EarId, Il2CppScheduleOne.ItemFramework.EQuality.Premium, count, bake.Product.ID));
        var operation = oven.CurrentOperation ?? throw new InvalidOperationException("the oven took no order");
        int minutes = operation.GetCookDuration();
        operation.UpdateCookProgress(minutes);
        var out_ = operation.GetProductItem(count * operation.Cookable.ProductQuantity);
        var quality = out_.TryCast<Il2CppScheduleOne.ItemFramework.QualityItemInstance>();
        return "oven done after " + minutes + " min: " + out_.Quantity + " x " + out_.ID + ", quality " + (quality != null ? quality.Quality.ToString() : "none") + ", at " + oven.transform.position.ToString("F2");
    }

    private static string Place(string id, float x, float z, int rotation)
    {
        var item = NativeRegistry.GetItem(id)?.TryCast<Il2CppScheduleOne.ItemFramework.BuildableItemDefinition>() ?? throw new ArgumentException("no buildable item " + id);
        Il2CppScheduleOne.Tiles.Tile? best = null;
        float nearest = 1f, feet = Il2CppScheduleOne.PlayerScripts.Player.Local.transform.position.y - 1f;
        foreach (var tile in Object.FindObjectsOfType<Il2CppScheduleOne.Tiles.Tile>())
        {
            var at = tile.transform.position;
            float away = new Vector2(at.x - x, at.z - z).sqrMagnitude;
            // The cellar lies under the barn's floor: only the storey the player stands on counts.
            if (away >= nearest || tile.OwnerGrid == null || Mathf.Abs(at.y - feet) > 1.2f) continue;
            nearest = away;
            best = tile;
        }
        if (best == null) throw new InvalidOperationException("no floor tile near " + x + ", " + z);
        var placed = Il2CppScheduleOne.Building.BuildManager.Instance.CreateGridItem(item.GetDefaultInstance(1), best.OwnerGrid, new Vector2(best.x, best.y), rotation, Il2Cpp.GUIDManager.GenerateUniqueGUID().ToString());
        return id + " placed at " + (placed != null ? placed.transform.position.ToString("F2") : "nowhere");
    }

    private static string Feed(string id)
    {
        var npc = Il2CppScheduleOne.NPCs.NPCManager.GetNPC(id) ?? throw new ArgumentException("no NPC " + id);
        var eating = npc.Behaviour.ConsumeProductBehaviour;
        eating.SetProduct_Server(Loaf(), false);
        eating.Enable_Networked();
        return npc.FullName + " eats Daily Bread at " + npc.transform.position.ToString("F1");
    }

    // Rye in every pot of the world, grown that far; a pot with a plant only has its growth set.
    private static string Sow(float growth)
    {
        int sown = 0, grown = 0;
        string at = "";
        foreach (var pot in Object.FindObjectsOfType<Pot>())
        {
            if (pot.Plant == null)
            {
                pot.PlantSeed_Server(BlackRye.SeedId, growth);
                sown++;
            }
            else
            {
                pot.SetGrowthProgress_Server(growth);
                grown++;
            }
            if (at.Length < 200) at += " " + pot.transform.position.ToString("F1");
        }
        return sown + " pot(s) sown, " + grown + " set to " + growth.ToString("0.00", CultureInfo.InvariantCulture) + ":" + at;
    }
}
#endif
