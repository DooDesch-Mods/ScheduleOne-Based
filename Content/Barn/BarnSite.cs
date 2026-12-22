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
    public const string CellarId = "ray.barn-cellar";
    public const string CellarExpansionId = "based_barn_cellar";
    public const int CellarPrice = 10000;
    public const string DockId = "ray.barn-dock";
    public const string DockExpansionId = "based_barn_dock";
    public const int DockPrice = 1500;
    public const string LeanToId = "ray.barn-lean-to";
    public const string LeanToExpansionId = "based_barn_lean_to";
    public const int LeanToPrice = 4000;

    public static BaseDefinition Create() =>
        new(BaseId, "barn", new[]
        {
            new UpgradeDefinition(PermitId, PermitPrice, 0, 0, Array.Empty<string>(),
                Array.Empty<ConstructionPhase>(), Array.Empty<UpgradeEffect>()),
            new UpgradeDefinition(GreenhouseId, 0, GreenhousePrice, 2, new[] { PermitId },
                new[] { new ConstructionPhase("greenhouse-frame", 1, BarnGreenhouse.FrameState) },
                new[] { new UpgradeEffect("world-state", GreenhouseExpansionId, BarnGreenhouse.CompleteState) },
                OrderDayWorldState: BarnGreenhouse.OrderState),
            new UpgradeDefinition(CellarId, 0, CellarPrice, 3, new[] { GreenhouseId },
                new[]
                {
                    new ConstructionPhase("cellar-dig", 1, BarnCellar.DigState),
                    new ConstructionPhase("cellar-walls", 2, BarnCellar.WallsState)
                },
                new[] { new UpgradeEffect("world-state", CellarExpansionId, BarnCellar.CompleteState) },
                OrderDayWorldState: BarnCellar.OrderState),
            new UpgradeDefinition(DockId, 0, DockPrice, 1, new[] { PermitId },
                Array.Empty<ConstructionPhase>(), new[] { new UpgradeEffect("world-state", DockExpansionId, "complete") }),
            new UpgradeDefinition(LeanToId, 0, LeanToPrice, 2, new[] { PermitId },
                new[] { new ConstructionPhase("lean-to-frame", 1, BarnLeanTo.FrameState) },
                new[] { new UpgradeEffect("world-state", LeanToExpansionId, BarnLeanTo.CompleteState) },
                OrderDayWorldState: BarnLeanTo.OrderState)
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
        PhaseTitles = new Dictionary<string, string> 
        {
            ["greenhouse-frame"] = "Frames", ["cellar-dig"] = "Digging", ["cellar-walls"] = "Walls and stairs", ["lean-to-frame"] = "Frames"
        },
        Plan = new PlanRoom[] { new(PlanRoomKind.Existing, 182.70f, -18.50f, 201.20f, -3.50f, "Barn") },
        // Outside along the barn's south wall, on both sides of the greenhouse's passage.
        StaffPlaces = new StaffPlace[]
        {
            new(new(184.6f, .07f, -19.4f), new(186.2f, .04f, -19.4f)),
            new(new(186.2f, .04f, -19.4f), new(184.6f, .07f, -19.4f)),
            new(new(187.9f, .01f, -19.4f), new(186.2f, .04f, -19.4f)),
            new(new(195.0f, 0f, -19.4f), new(196.4f, 0f, -19.4f)),
            new(new(196.4f, 0f, -19.4f), new(195.0f, 0f, -19.4f)),
            new(new(189.4f, 0f, -19.4f), new(190.9f, 0f, -19.4f)),
            new(new(190.9f, 0f, -19.4f), new(189.4f, 0f, -19.4f)),
            new(new(197.8f, 0f, -19.4f), new(199.2f, 0f, -19.4f)),
            new(new(199.2f, 0f, -19.4f), new(197.8f, 0f, -19.4f)),
            new(new(200.6f, 0f, -19.4f), new(199.2f, 0f, -19.4f))
        },
        RegisterWorld = () =>
        {
            BarnGreenhouse.Register();
            BarnCellar.Register();
            BarnDock.Register();
            BarnLeanTo.Register();
        },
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
            },
            new SiteFollowUp(BarnDefinition.CellarId, "Cellar: Barn", "Ready to go down",
                new[] { "Five more employees can work here.", "Keep the north aisle by the barn doors clear." })
            {
                Name = "Cellar",
                QuestType = typeof(BarnCellarQuest),
                OrderEntry = "Order the cellar from Ray",
                Staff = 5,
                Floor = BarnCellar.Floor,
                KeepClear = BarnCellar.KeepClear,
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.New, BarnCellar.West, BarnCellar.South, BarnCellar.East, BarnCellar.North, "Cellar")
                }
            },
            new SiteFollowUp(BarnDefinition.DockId, "Loading dock: Barn", "Ready for deliveries",
                new[] { "A third loading bay beside the barn.", "Keep the yard by the loading bays clear." })
            {
                Name = "Loading dock",
                QuestType = typeof(BarnDockQuest),
                OrderEntry = "Order the loading dock from Ray",
                Floor = 0f,
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, 182.70f, -18.50f, 201.20f, -3.50f, "Barn"),
                    new(PlanRoomKind.New, 179.40f, -5.75f, 182.40f, -1.25f, "Loading dock")
                },
                PurchaseLine = "Keep the yard by the loading bays clear, or the delivery van can't back in.",
                VehicleClear = new[] { BarnDock.Bay },
                VehicleBlocked = "Move {0} off the new loading bay."
            },
            new SiteFollowUp(BarnDefinition.LeanToId, "Lean-to: Barn", "Ready to move in",
                new[] { "Two more employees can work here." })
            {
                Name = "Lean-to",
                QuestType = typeof(BarnLeanToQuest),
                OrderEntry = "Order the lean-to from Ray",
                Staff = 2,
                Floor = BarnLeanTo.Floor,
                KeepClear = BarnLeanTo.KeepClear,
                VehicleClear = new[] { BarnLeanTo.Site },
                VehicleBlocked = "Move {0} off the building site.",
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, 182.70f, -18.50f, 201.20f, -3.50f, "Barn"),
                    new(PlanRoomKind.New, BarnLeanTo.West, BarnLeanTo.South, BarnLeanTo.East, BarnLeanTo.North, "Lean-to"),
                    new(PlanRoomKind.Opening, 192.17f, -3.51f, 193.37f, -3.39f)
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

public sealed class BarnCellarQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => BarnDefinition.BaseId;
    protected override string? UpgradeId => BarnDefinition.CellarId;
}

public sealed class BarnLeanToQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => BarnDefinition.BaseId;
    protected override string? UpgradeId => BarnDefinition.LeanToId;
}

public sealed class BarnDockQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => BarnDefinition.BaseId;
    protected override string? UpgradeId => BarnDefinition.DockId;
}
