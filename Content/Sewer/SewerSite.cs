using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Map;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.Sewer;

public static class SewerDefinition
{
    public const string BaseId = "jen.seweroffice";
    public const string PermitId = "jen.seweroffice-permit";
    public const string HallId = "jen.seweroffice-hall";
    public const string HallExpansionId = "based_sewer_hall";
    public const int PermitPrice = 1000;
    public const int HallPrice = 7000;
    public const string RoomId = "jen.seweroffice-room";
    public const string RoomExpansionId = "based_sewer_room";
    public const int RoomPrice = 4000;

    public static BaseDefinition Create() =>
        new(BaseId, "seweroffice", new[]
        {
            new UpgradeDefinition(PermitId, PermitPrice, 0, 0, Array.Empty<string>(),
                Array.Empty<ConstructionPhase>(), Array.Empty<UpgradeEffect>()),
            // The crew opens the north wall on the first night and walls the hall on the second; the third finishes it.
            new UpgradeDefinition(HallId, 0, HallPrice, 3, new[] { PermitId }, new[]
            {
                new ConstructionPhase("hall-breach", 1, SewerHall.BreachState),
                new ConstructionPhase("hall-shell", 2, SewerHall.ShellState)
            }, new[] { new UpgradeEffect("world-state", HallExpansionId, SewerHall.CompleteState) },
                OrderDayWorldState: SewerHall.OrderState),
            // The mushroom room: the first night breaks the old west door open and digs the room, the second finishes it.
            new UpgradeDefinition(RoomId, 0, RoomPrice, 2, new[] { PermitId }, new[]
            {
                new ConstructionPhase("room-breach", 1, SewerChamber.BreachState)
            }, new[] { new UpgradeEffect("world-state", RoomExpansionId, SewerChamber.CompleteState) },
                OrderDayWorldState: SewerChamber.OrderState),
            // The loading hatch over the mushroom room takes one night.
            new UpgradeDefinition(SewerDock.UpgradeId, 0, SewerDock.Price, 1, new[] { PermitId, RoomId },
                Array.Empty<ConstructionPhase>(), new[]
                {
                    new UpgradeEffect("world-state", SewerDock.ExpansionId, SewerDock.CompleteState),
                    new UpgradeEffect("world-state", RoomExpansionId, SewerDock.RoomState)
                },
                OrderDayWorldState: SewerDock.OrderState)
        });
}

// Jen sold the sewer key, so she sells what lies behind it: the rights to dig, then the builds in any order. She
// offers them only once the Sewer King is beaten.
internal static class SewerSite
{
    internal const string VendorContainerId = "based_sewer_plan";

    public static SiteDefinition Create() => new()
    {
        Base = SewerDefinition.Create(),
        UpgradeId = SewerDefinition.PermitId,
        Menu = true,
        PropertyName = "Sewer Office",
        VendorNpcId = Runtime.JenDesk.JenId,
        VendorContainerId = VendorContainerId,
        VendorLine = "The King's gone, so the place is yours. Here's what the rock allows.",
        Title = "Expansion: Sewer Office",
        FolderItemId = "based_sewer_folder",
        BoardSurfaceId = "based-sewer-plan-board",
        BuyFirst = "Get into the Sewer Office first.",
        QuestMarker = new Vector3(51.1f, -9f, 72f),
        Withheld = KingStanding,
        WithheldLine = "Not while the Sewer King's in there. Get rid of him, then we'll talk.",
        PhaseSounds = new Dictionary<string, Based.Runtime.WorkSound>
        {
            ["hall-breach"] = Based.Runtime.WorkSound.Breach,
            ["room-breach"] = Based.Runtime.WorkSound.Breach
        },
        PhaseTitles = new Dictionary<string, string>
        {
            ["hall-breach"] = "Breakthrough",
            ["hall-shell"] = "Shell",
            ["room-breach"] = "Breakthrough"
        },
        Plan = new PlanRoom[]
        {
            new(PlanRoomKind.Existing, SewerHall.OfficeWest, SewerHall.OfficeSouth, SewerHall.OfficeEast, SewerHall.OfficeNorth, "Sewer Office")
        },
        // The office has no places of its own; each room brings its own.
        StaffPlaces = HallPlaces.Concat(RoomPlaces).ToArray(),
        RegisterWorld = () =>
        {
            SewerHall.Register();
            SewerChamber.Register();
            SewerDock.Register();
        },
        Crew = SewerCrew.Instance,
        FollowUps = new[]
        {
            new SiteFollowUp(SewerDefinition.HallId, "North hall: Sewer Office", "Ready to move in",
                new[] { "Four more employees can work here." })
            {
                Name = "North hall",
                QuestType = typeof(SewerHallQuest),
                OrderEntry = "Order the north hall from Jen",
                Staff = 4,
                Floor = SewerHall.Floor,
                KeepClear = SewerHall.KeepClear,
                Places = HallPlaces,
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, SewerHall.OfficeWest, SewerHall.OfficeSouth, SewerHall.OfficeEast, SewerHall.OfficeNorth, "Sewer Office"),
                    new(PlanRoomKind.Opening, SewerHall.DoorWest, SewerHall.OfficeNorth, SewerHall.DoorEast, SewerHall.HallSouth),
                    new(PlanRoomKind.New, SewerHall.HallWest, SewerHall.HallSouth, SewerHall.HallEast, SewerHall.HallNorth, "North hall")
                }
            },
            new SiteFollowUp(SewerDefinition.RoomId, "Mushroom room: Sewer Office", "Ready to move in",
                new[] { "Two more employees can work here.", "It stays as cool as the office, so mushrooms grow without an air conditioner." })
            {
                Name = "Mushroom room",
                QuestType = typeof(SewerRoomQuest),
                OrderEntry = "Order the mushroom room from Jen",
                Staff = 2,
                Floor = SewerHall.Floor,
                KeepClear = SewerChamber.KeepClear,
                Places = RoomPlaces,
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, SewerHall.OfficeWest, SewerHall.OfficeSouth, SewerHall.OfficeEast, SewerHall.OfficeNorth, "Sewer Office"),
                    new(PlanRoomKind.Opening, SewerChamber.RoomEast, SewerChamber.DoorSouth, SewerChamber.WallInner, SewerChamber.DoorNorth),
                    new(PlanRoomKind.New, SewerChamber.RoomWest, SewerChamber.RoomSouth, SewerChamber.RoomEast, SewerChamber.RoomNorth, "Mushroom room")
                }
            },
            new SiteFollowUp(SewerDock.UpgradeId, "Loading hatch: Sewer Office", "Ready for deliveries",
                new[] { "Deliveries park in the alley behind the restaurant.", "Employees take the goods at the pallet in the mushroom room." })
            {
                Name = "Loading hatch",
                Floor = SewerHall.Floor,
                KeepClear = SewerDock.KeepClear,
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, SewerHall.OfficeWest, SewerHall.OfficeSouth, SewerHall.OfficeEast, SewerHall.OfficeNorth, "Sewer Office"),
                    new(PlanRoomKind.Existing, SewerChamber.RoomWest, SewerChamber.RoomSouth, SewerChamber.RoomEast, SewerChamber.RoomNorth, "Mushroom room"),
                    new(PlanRoomKind.New, SewerDock.HatchWest, SewerDock.HatchSouth, SewerDock.HatchEast, SewerDock.HatchNorth, "Hatch")
                },
                PurchaseLine = "Keep the alley clear, or the van can't back in.",
                VehicleClear = new[] { SewerDock.Bay },
                VehicleBlocked = "Move {0} out of the alley."
            }
        }
    };

    // The hall's four places along its north wall, facing the door.
    private static readonly StaffPlace[] HallPlaces =
    {
        new(new(48.4f, SewerHall.Floor, 88.6f), new(48.4f, SewerHall.Floor, 80f)),
        new(new(49.9f, SewerHall.Floor, 88.6f), new(49.9f, SewerHall.Floor, 80f)),
        new(new(52.3f, SewerHall.Floor, 88.6f), new(52.3f, SewerHall.Floor, 80f)),
        new(new(53.8f, SewerHall.Floor, 88.6f), new(53.8f, SewerHall.Floor, 80f))
    };

    // The mushroom room's two places at its west wall, facing the room.
    private static readonly StaffPlace[] RoomPlaces =
    {
        new(new(40.8f, SewerHall.Floor, 74.8f), new(44f, SewerHall.Floor, 74.8f)),
        new(new(40.8f, SewerHall.Floor, 78.3f), new(44f, SewerHall.Floor, 78.3f))
    };

    // The host saves the King's defeat; a client sees it as the King's body switched off, which the game sends to every
    // peer once the save is loaded.
    // The game never tells a player who joins later that the King fell, so the host keeps it as a fact of Based's own state.
    private const string KingFact = "sewer.king";

    /// <summary>Host: carries the King's defeat into the shared state once the game records it.</summary>
    internal static void ShareKing()
    {
        if (!NativeBus.IsHost || Mod.Engine.GetFact(KingFact).Value == 1 || KingStanding().Length > 0) return;
        var set = Mod.Engine.SetFact(KingFact, 1);
        Mod.Log("Sewer site: the King is beaten; every player hears of it (" + set.Reason + ").");
        if (set.Applied) Mod.Changed();
    }

    internal static string KingStanding()
    {
        if (Mod.Engine.GetFact(KingFact).Value == 1) return "";
        if (!NetworkSingleton<SewerManager>.InstanceExists) return "the sewer is not loaded";
        var sewer = NetworkSingleton<SewerManager>.Instance;
        if (sewer.HasSewerKingBeenDefeated) return "";
        var king = sewer.SewerKingNPC;
        if (king != null && !king.gameObject.activeSelf) return "";
        return "the Sewer King still holds the office";
    }

#if DEBUG
    // Beats the King the way the game records it: the saved flag on the host and his body switched off.
    internal static string DebugDefeatKing()
    {
        if (!NetworkSingleton<SewerManager>.InstanceExists) return "no SewerManager in this scene";
        var sewer = NetworkSingleton<SewerManager>.Instance;
        sewer._HasSewerKingBeenDefeated_k__BackingField = true;
        if (sewer.SewerKingNPC != null) sewer.SewerKingNPC.gameObject.SetActive(false);
        return "the Sewer King counts as beaten (flag " + sewer.HasSewerKingBeenDefeated + ")";
    }
#endif
}

public sealed class SewerHallQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => SewerDefinition.BaseId;
    protected override string? UpgradeId => SewerDefinition.HallId;
}

public sealed class SewerRoomQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => SewerDefinition.BaseId;
    protected override string? UpgradeId => SewerDefinition.RoomId;
}
