using Based.Core;
using UnityEngine;

namespace Based.Content.Barn;

public static class BarnDefinition
{
    public const string BaseId = "ray.barn";
    public const string PermitId = "ray.barn-permit";
    public const string GreenhouseId = "ray.barn-greenhouse";
    public const string GreenhouseExpansionId = "based_barn_greenhouse";
    public const int PermitPrice = 1500;
    public const int GreenhousePrice = 4500;

    public static BaseDefinition Create() =>
        new(BaseId, "barn", new[]
        {
            new UpgradeDefinition(PermitId, PermitPrice, 0, 0, Array.Empty<string>(),
                Array.Empty<ConstructionPhase>(), Array.Empty<UpgradeEffect>()),
            new UpgradeDefinition(GreenhouseId, 0, GreenhousePrice, 2, new[] { PermitId },
                new[] { new ConstructionPhase("greenhouse-frame", 1, BarnGreenhouse.FrameState) },
                new[] { new UpgradeEffect("world-state", GreenhouseExpansionId, BarnGreenhouse.CompleteState) },
                OrderDayWorldState: BarnGreenhouse.OrderState)
        });
}

// Ray sells the builds of the Barn: one permit, then one build at a time.
internal static class BarnSite
{
    internal const string VendorContainerId = "based_barn_plan";

    public static SiteDefinition Create() => new()
    {
        Base = BarnDefinition.Create(),
        UpgradeId = BarnDefinition.PermitId,
        Menu = true,
        PropertyName = "Barn",
        VendorNpcId = Runtime.PlanCopies.RayId,
        VendorContainerId = VendorContainerId,
        VendorLine = "Sure thing. Here's what the lot allows.",
        Title = "Expansion: Barn",
        FolderItemId = "based_barn_folder",
        BoardSurfaceId = "based-barn-plan-board",
        BuyFirst = "Buy the Barn first.",
        QuestMarker = new Vector3(192.77f, .1f, -17.5f),
        PhaseTitles = new Dictionary<string, string> { ["greenhouse-frame"] = "Frames" },
        Plan = new PlanRoom[] { new(PlanRoomKind.Existing, 182.70f, -18.50f, 201.20f, -3.50f, "Barn") },
        // Outside along the barn's south wall, west of the greenhouse's passage.
        StaffPlaces = new StaffPlace[]
        {
            new(new(184.6f, .07f, -19.4f), new(186.2f, .04f, -19.4f)),
            new(new(186.2f, .04f, -19.4f), new(184.6f, .07f, -19.4f)),
            new(new(187.9f, .01f, -19.4f), new(186.2f, .04f, -19.4f))
        },
        RegisterWorld = BarnGreenhouse.Register,
        Crew = BarnCrew.Instance,
        FollowUps = new[]
        {
            new SiteFollowUp(BarnDefinition.GreenhouseId, "Greenhouse: Barn", "Ready to move in",
                new[] { "Three more employees can work here." })
            {
                Name = "Greenhouse",
                QuestType = typeof(BarnGreenhouseQuest),
                OrderEntry = "Order the greenhouse from Ray",
                Staff = 3,
                Floor = BarnGreenhouse.Floor,
                KeepClear = BarnGreenhouse.KeepClear,
                VehicleClear = new[] { BarnGreenhouse.Site },
                VehicleBlocked = "Move {0} off the building site.",
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, 182.70f, -18.50f, 201.20f, -3.50f, "Barn"),
                    new(PlanRoomKind.New, BarnGreenhouse.West, BarnGreenhouse.South, BarnGreenhouse.East, BarnGreenhouse.North, "Greenhouse"),
                    new(PlanRoomKind.New, 192.17f, BarnGreenhouse.North, 193.37f, -18.50f)
                }
            }
        }
    };
}

public sealed class BarnGreenhouseQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => BarnDefinition.BaseId;
    protected override string? UpgradeId => BarnDefinition.GreenhouseId;
}
