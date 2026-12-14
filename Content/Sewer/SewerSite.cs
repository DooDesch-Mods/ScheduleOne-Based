using Based.Core;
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
                OrderDayWorldState: SewerHall.OrderState)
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
        PhaseTitles = new Dictionary<string, string>
        {
            ["hall-breach"] = "Breakthrough",
            ["hall-shell"] = "Shell"
        },
        Plan = new PlanRoom[]
        {
            new(PlanRoomKind.Existing, SewerHall.OfficeWest, SewerHall.OfficeSouth, SewerHall.OfficeEast, SewerHall.OfficeNorth, "Sewer Office")
        },
        // The hall's four places along its north wall, facing the door; the office has no places of its own.
        StaffPlaces = new StaffPlace[]
        {
            new(new(48.4f, SewerHall.Floor, 88.6f), new(48.4f, SewerHall.Floor, 80f)),
            new(new(49.9f, SewerHall.Floor, 88.6f), new(49.9f, SewerHall.Floor, 80f)),
            new(new(52.3f, SewerHall.Floor, 88.6f), new(52.3f, SewerHall.Floor, 80f)),
            new(new(53.8f, SewerHall.Floor, 88.6f), new(53.8f, SewerHall.Floor, 80f))
        },
        RegisterWorld = SewerHall.Register,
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
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, SewerHall.OfficeWest, SewerHall.OfficeSouth, SewerHall.OfficeEast, SewerHall.OfficeNorth, "Sewer Office"),
                    new(PlanRoomKind.Opening, SewerHall.DoorWest, SewerHall.OfficeNorth, SewerHall.DoorEast, SewerHall.HallSouth),
                    new(PlanRoomKind.New, SewerHall.HallWest, SewerHall.HallSouth, SewerHall.HallEast, SewerHall.HallNorth, "North hall")
                }
            }
        }
    };

    // The host saves the King's defeat; a client sees it as the King's body switched off, which the game sends to every
    // peer once the save is loaded.
    private static string KingStanding()
    {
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
