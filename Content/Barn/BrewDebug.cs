#if DEBUG
using System.Globalization;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.ObjectScripts;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.UI.Stations;
using UnityEngine;
using Object = UnityEngine.Object;
using NativeProduct = Il2CppScheduleOne.Product.ProductItemInstance;
using NativeRegistry = Il2CppScheduleOne.Registry;

namespace Based.Content.Barn;

// "baseddiag brew ...": the brew kettle and the beer barrel without a mouse. A step works at the station nearest to the
// player. "have" also gives items to a co-op client, where the game's own console does nothing.
internal static class BrewDebug
{
    internal static string Run(List<string> args)
    {
        string what = args.Count > 1 ? args[1] : "status";
        switch (what)
        {
            case "status":
                break;
            case "gear":
                // gear read|shut|talk dan/hank/end-hank|dan|hank|due|answer|pay|take|kettle|barrel|come: the recipe, the clerks and the pickup without their dialogues, Mr. Vance in the cellar.
                switch (args.Count > 2 ? args[2] : "")
                {
                    case "read": BrewGear.Read(); break;
                    case "shut": MotelRoom.VanceQuestUi.CloseReader("a command"); break;
                    case "dan": BrewGear.Ask(1); break;
                    case "hank": BrewGear.Ask(2); break;
                    case "talk": BrewGear.DebugTalk(args[3]); break;
                    case "due": BrewGear.DebugDue(); break;
                    case "answer": BrewGear.Heard("answered by a command"); break;
                    case "pay": BrewGear.Pay(); break;
                    case "take": BrewGear.Take(1); BrewGear.Take(2); break;
                    case "kettle": BrewGear.Sell(BrewStations.KettleId); break;
                    case "barrel": BrewGear.Sell(BrewStations.BarrelId); break;
                    case "come": BarnTasting.Force = true; break;
                }
                return BrewGear.Describe() + " | " + BarnTasting.Describe() + " | " + BarnJournal.Describe();
            case "have":
                if (args.Count < 4) throw new ArgumentException("baseddiag brew have <itemId|bottle> <count>");
                return Have(args[2], int.Parse(args[3], CultureInfo.InvariantCulture));
            case "load":
                Load(Nearest());
                break;
            case "open":
                Nearest().Use();
                break;
            case "begin":
                // begin [good|bad]: the button of the panel, and a script's hand that works well or badly.
                BrewWork.Hand = args.Count > 2 ? args[2] : "";
                try { Singleton<CauldronInterface>.Instance.BeginButtonPressed(); }
                finally { BrewWork.Hand = ""; }
                break;
            case "close":
                if (BrewWork.Active) BrewWork.Leave("closed by a command");
                Il2CppScheduleOne.SceneState.Current.InGame.PopUntilDefault();
                break;
            case "drink":
                if (args.Count > 2 && args[2] == "go") BeerDrink.Press();
                return BeerDrink.Describe();
            case "escape":
                BrewWork.Leave("stopped");
                break;
            case "start":
                BrewStations.Start(Nearest(), args.Count > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 0);
                break;
            case "done":
                var busy = Nearest();
                if (!Runtime.NativeBus.IsHost) throw new InvalidOperationException("only the host ends a round");
                if (busy.RemainingCookTime <= 0) throw new InvalidOperationException("nothing is brewing there");
                busy.RemainingCookTime = 1;
                break;
            case "take":
                return Take(Nearest());
            case "chemist":
                return Assign();
            case "clear":
                foreach (var station in Object.FindObjectsOfType<Cauldron>().Where(s => BrewStations.IdOf(s) != null).ToList())
                {
                    foreach (var slot in station.IngredientSlots) if (slot.Quantity > 0) slot.ChangeQuantity(-slot.Quantity);
                    if (station.LiquidSlot.Quantity > 0) station.LiquidSlot.ChangeQuantity(-station.LiquidSlot.Quantity);
                    if (station.OutputSlot.Quantity > 0) station.OutputSlot.ChangeQuantity(-station.OutputSlot.Quantity);
                    station.RemainingCookTime = 0;
                }
                break;
            default:
                throw new ArgumentException("baseddiag brew [status|have <itemId|bottle> <count>|load|open|begin [good/bad]|close|escape|start [better]|done|take|chemist|clear]");
        }
        return BrewStations.Describe() + " | " + Beer.Describe() + " | " + BrewWork.Describe() + " | " + BrewModels.Describe()
            + " | oven window " + (Singleton<Il2CppScheduleOne.UI.Stations.LabOvenCanvas>.InstanceExists && Singleton<Il2CppScheduleOne.UI.Stations.LabOvenCanvas>.Instance.IsOpen ? "open" : "closed");
    }

    private static Cauldron Nearest()
    {
        var me = Player.Local.transform.position;
        return Object.FindObjectsOfType<Cauldron>().Where(s => !s.isGhost && BrewStations.IdOf(s) != null).OrderBy(s => (s.transform.position - me).sqrMagnitude).FirstOrDefault()
            ?? throw new InvalidOperationException("no brew kettle or beer barrel in this world");
    }

    private static void Load(Cauldron station)
    {
        bool kettle = BrewStations.IdOf(station) == BrewStations.KettleId;
        var item = NativeRegistry.GetItem(kettle ? BlackRye.EarId : Beer.WortId).GetDefaultInstance(kettle ? BrewStations.EarsNeeded : 1);
        var slot = station.IngredientSlots[0];
        if (slot.GetCapacityForItem(item) < item.Quantity) throw new InvalidOperationException("the slot does not take " + item.Quantity + " x " + item.ID);
        slot.InsertItem(item);
    }

    private static string Have(string id, int count)
    {
        var item = id == "bottle" ? Beer.Bottles(count, Il2CppScheduleOne.ItemFramework.EQuality.Standard) : NativeRegistry.GetItem(id)?.GetDefaultInstance(count);
        if (item == null) throw new ArgumentException("no item " + id);
        PlayerSingleton<PlayerInventory>.Instance.AddItemToInventory(item);
        return Pockets(item.ID);
    }

    private static string Take(Cauldron station)
    {
        var slot = station.OutputSlot;
        if (slot.Quantity == 0) throw new InvalidOperationException("the station gives nothing");
        var item = slot.ItemInstance.GetCopy(slot.Quantity);
        PlayerSingleton<PlayerInventory>.Instance.AddItemToInventory(item);
        slot.ChangeQuantity(-slot.Quantity);
        return Pockets(item.ID);
    }

    // Every chemist of the Barn gets all brewing stations and is paid for the day.
    private static string Assign()
    {
        var stations = Object.FindObjectsOfType<Cauldron>().Where(s => !s.isGhost && BrewStations.IdOf(s) != null).ToList();
        var chemists = Object.FindObjectsOfType<Il2CppScheduleOne.Employees.Chemist>().Where(c => c.AssignedProperty != null && c.AssignedProperty.PropertyCode == "barn").ToList();
        if (chemists.Count == 0) throw new InvalidOperationException("the Barn has no chemist; hire one with 'addemployee chemist barn'");
        string told = "";
        foreach (var chemist in chemists)
        {
            var config = chemist.configuration ?? throw new InvalidOperationException(chemist.FirstName + " has no configuration yet");
            foreach (var item in config.Stations.SelectedObjects.ToArray()) config.Stations.RemoveItem(item);
            foreach (var station in stations) config.Stations.AddItem(station.Cast<Il2CppScheduleOne.EntityFramework.BuildableItem>());
            var locker = chemist.AssignedProperty.BuildableItems.ToArray().FirstOrDefault(i => i != null && i.GetComponent<Il2CppScheduleOne.Employees.EmployeeHome>() != null);
            if (locker != null) config.Home.SetObject(locker, true);
            chemist.SetIsPaid();
            told += chemist.FirstName + " assigned " + config.Stations.SelectedObjects.Count + " (" + config.Cauldrons.Count + " cauldrons), locker " + (locker != null) + "; ";
        }
        return told;
    }

    private static string Pockets(string id)
    {
        string bottled = "";
        foreach (var slot in PlayerSingleton<PlayerInventory>.Instance.hotbarSlots)
        {
            var product = slot.ItemInstance?.TryCast<NativeProduct>();
            if (product != null && product.ID == id) bottled += ", " + product.Quantity + " in " + (product.AppliedPackaging != null ? product.AppliedPackaging.ID : "nothing") + " " + product.Quality;
        }
        return "in the pockets: " + PlayerSingleton<PlayerInventory>.Instance.GetAmountOfItem(id) + " x " + id + bottled;
    }
}
#endif
