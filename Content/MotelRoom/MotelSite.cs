using Based.Core;
using UnityEngine;

namespace Based.Content.MotelRoom;

public static class MotelDefinition
{
    public const string BaseId = "donna.motelroom";
    public const string AnnexId = "donna.motel-annex";
    public const string ExpansionId = "based_motel_annex";
    public const int RightsPrice = 1000;
    public const int AnnexPrice = 3000;
    public const string BackRoomId = "donna.motel-backroom";
    public const string BackRoomExpansionId = "based_motel_backroom";
    public const int BackRoomPrice = 2000;

    // The crew fells the pines on the day the annex is ordered; the first night clears the lawn, the second pours the
    // foundation, the third closes walls and roof and breaks through the room's end wall, the fourth hands it over. The
    // back room on the slope follows the same rhythm; the loading dock on the turning circle takes one night.
    public static BaseDefinition Create() =>
        new(BaseId, "motelroom", new[]
        {
            new UpgradeDefinition(AnnexId, RightsPrice, AnnexPrice, 4, Array.Empty<string>(), new[]
            {
                new ConstructionPhase("annex-clearing", 1, MotelAnnex.ClearingState),
                new ConstructionPhase("annex-foundation", 2, MotelAnnex.FoundationState),
                new ConstructionPhase("annex-walls", 3, MotelAnnex.WallsState)
            }, new[] { new UpgradeEffect("world-state", ExpansionId, "complete") }, OrderDayWorldState: MotelAnnex.FellingState),
            new UpgradeDefinition(BackRoomId, 0, BackRoomPrice, 4, new[] { AnnexId }, new[]
            {
                new ConstructionPhase("backroom-clearing", 1, MotelBackRoom.ClearingState),
                new ConstructionPhase("backroom-posts", 2, MotelBackRoom.PostsState),
                new ConstructionPhase("backroom-walls", 3, MotelBackRoom.WallsState)
            }, new[] { new UpgradeEffect("world-state", BackRoomExpansionId, "complete") }, OrderDayWorldState: MotelBackRoom.FellingState),
            new UpgradeDefinition(MotelDock.UpgradeId, 0, MotelDock.Price, 1, new[] { BackRoomId },
                Array.Empty<ConstructionPhase>(), new[] { new UpgradeEffect("world-state", MotelDock.ExpansionId, "complete") })
        });
}

// Donna Martin runs the motel and owns the lawn south of the room; she sells the annex on it.
internal static class MotelSite
{
    // Read by the missing-mods notice, which must not run Create: the site types need S1API.
    internal const string VendorNpcId = "donna_martin";
    internal const string VendorContainerId = "based_motel_plan";
    internal const string RequestChoice = "I want to expand the room.";

    public static SiteDefinition Create() => new()
    {
        Base = MotelDefinition.Create(),
        UpgradeId = MotelDefinition.AnnexId,
        PropertyName = "Motel Room",
        VendorNpcId = VendorNpcId,
        VendorContainerId = VendorContainerId,
        RequestChoice = RequestChoice,
        ProgressChoice = "How is the construction going?",
        VendorLine = "The lawn behind your room is mine. Build on it, but keep it quiet at night. Here's the plan.",
        Title = "Expansion: Motel Room",
        FolderItemId = "based_motel_folder",
        BoardSurfaceId = "based-motel-plan-board",
        QuestType = typeof(MotelAnnexQuest),
        OrderEntry = "Order the annex from Donna",
        BuyFirst = "Buy the Motel Room first.",
        QuestMarker = new Vector3(-71.4f, MotelAnnex.Floor, 78.2f),
        PhaseTitles = new Dictionary<string, string>
        {
            ["annex-clearing"] = "Clearing",
            ["annex-foundation"] = "Foundation",
            ["annex-walls"] = "Walls and roof",
            ["backroom-clearing"] = "Clearing",
            ["backroom-posts"] = "Posts",
            ["backroom-walls"] = "Walls and roof"
        },
        Restrictions = new[] { "You can keep using the room.", "Keep the red wall at the foot of the bed clear." },
        KeepClear = MotelAnnex.KeepClear,
        // The new rooms are drawn where they stand, since the trash of the last night falls inside them. The rooms that
        // already stand only show the layout: they move up against the new ones, so the drawing shows one wall between
        // them instead of the end wall's metre of brick, and the opening marks that wall.
        Plan = new PlanRoom[]
        {
            new(PlanRoomKind.Existing, -73.89f, 80.69f, -67.893f, 85.69f, "Motel Room"),
            new(PlanRoomKind.New, -73.89f, 75.94f, -67.893f, 80.69f, "Annex"),
            new(PlanRoomKind.Opening, -69.893f, 80.63f, -68.393f, 80.75f)
        },
        // Two in the annex's south-west corner, away from the breakthrough and the outer door, and one in the back room's
        // north-west corner.
        StaffPlaces = new StaffPlace[]
        {
            new Vector3(-73.4f, MotelAnnex.Floor, 76.4f),
            new Vector3(-72.4f, MotelAnnex.Floor, 76.4f),
            new(new Vector3(-80.2f, MotelBackRoom.Floor, 86.0f), new Vector3(-77.5f, MotelBackRoom.Floor, 84.2f))
        },
        FirstStaff = 2,
        RegisterWorld = () =>
        {
            MotelAnnex.Register();
            MotelBackRoom.Register();
            MotelDock.Register();
        },
        Crew = MotelCrew.Instance,
        FollowUps = new[]
        {
            new SiteFollowUp(MotelDefinition.BackRoomId, "Back room: Motel Room", "Ready to move in",
                new[] { "One more employee can work here." })
            {
                Name = "Back room",
                QuestType = typeof(MotelBackRoomQuest),
                OrderEntry = "Order the back room from Donna",
                Staff = 1,
                Floor = MotelBackRoom.Floor,
                KeepClear = MotelBackRoom.KeepClear,
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, -74.24f, 81.66f, -68.243f, 86.66f, "Motel Room"),
                    new(PlanRoomKind.Existing, -74.24f, 76.91f, -68.243f, 81.66f, "Annex"),
                    new(PlanRoomKind.Opening, -70.243f, 81.6f, -68.743f, 81.72f),
                    new(PlanRoomKind.New, -80.74f, 81.66f, -74.24f, 86.66f, "Back room"),
                    new(PlanRoomKind.Opening, -74.3f, 82.16f, -74.18f, 84.16f)
                }
            },
            new SiteFollowUp(MotelDock.UpgradeId, "Loading dock: Motel Room", "Ready for deliveries",
                new[] { "Deliveries park on the turning circle.", "Keep the turning circle clear." })
            {
                Name = "Loading dock",
                Floor = .01f,
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.Existing, -73.89f, 81.66f, -67.893f, 86.66f, "Motel Room"),
                    new(PlanRoomKind.New, -61.9f, 81.0f, -58.8f, 87.2f, "Loading dock")
                },
                PurchaseLine = "Keep the turning circle clear, or the delivery van can't back in.",
                VehicleClear = new[] { MotelDock.Bay },
                VehicleBlocked = "Move {0} off the turning circle."
            }
        },
#if DEBUG
        // A lambda, so MapExpansions types load only when the probe runs.
        Room = new SiteRoom(MotelDefinition.ExpansionId, "complete", MotelAnnex.ExtensionId, MotelAnnex.Annex,
            () => MotelAnnex.Create().WorldStates.Single(x => x.Id == "complete").PropertyExtensions
                .SelectMany(extension => extension.Surfaces.Select(surface => (extension.Id, surface.Id))).ToArray()),
#endif
    };
}

public sealed class MotelAnnexQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => MotelDefinition.BaseId;
}

public sealed class MotelBackRoomQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => MotelDefinition.BaseId;
    protected override string? UpgradeId => MotelDefinition.BackRoomId;
}
