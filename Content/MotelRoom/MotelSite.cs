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
    // The cellar behind the wall: hidden until the player finds it, three nights after the loading dock.
    public const string CellarId = "donna.motel-cellar";
    public const int CellarPrice = 2500;
    public const int CellarRevealNights = 3;
    // Mr. Vance's back rent, paid to Donna once he asked for it; a permit, so it needs no work and has no page.
    public const string BackRentId = "donna.motel-vance-rent";
    public const int BackRent = 1994;
    // The cellar's story steps: 1 the player talked to Vance, 2 the rent is paid, 3 the player told him.
    public const int StoryTalked = 1, StoryPaid = 2, StoryTold = 3;
    // Mr. Vance's tunnel into the sewer: three stages he digs himself, each in the night after the players filled his
    // bucket. No crew, no price, no page in the folder; MotelTunnel starts each one. The bucket's count is the cellar's
    // offerings, counted up for good, so the stages need 3, then 3 + 8, then 3 + 8 + 15.
    public static readonly string[] TunnelIds = { "vance.tunnel-1", "vance.tunnel-2", "vance.tunnel-3" };
    public static readonly int[] TunnelDemands = { 3, 8, 15 };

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
                Array.Empty<ConstructionPhase>(), new[] { new UpgradeEffect("world-state", MotelDock.ExpansionId, "complete") }),
            // The cellar changes the annex's own world: its states are finished annexes with the cellar's stage in them.
            new UpgradeDefinition(CellarId, 0, CellarPrice, 3, new[] { AnnexId, BackRoomId, MotelDock.UpgradeId }, new[]
            {
                new ConstructionPhase("cellar-dig", 1, MotelCellar.DigState),
                new ConstructionPhase("cellar-shell", 2, MotelCellar.ShellState)
            }, new[] { new UpgradeEffect("world-state", ExpansionId, MotelCellar.State) },
                Hidden: true, RevealAfterSleeps: CellarRevealNights),
            new UpgradeDefinition(BackRentId, BackRent, 0, 0, new[] { CellarId }, Array.Empty<ConstructionPhase>(), Array.Empty<UpgradeEffect>()),
            Tunnel(0, new[] { CellarId, BackRentId }),
            Tunnel(1, new[] { TunnelIds[0] }),
            Tunnel(2, new[] { TunnelIds[1] })
        });

    private static UpgradeDefinition Tunnel(int stage, string[] prerequisites) =>
        new(TunnelIds[stage], 0, 0, 1, prerequisites, Array.Empty<ConstructionPhase>(),
            new[] { new UpgradeEffect("world-state", ExpansionId, MotelTunnel.States[stage]) });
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
        PhaseSounds = new Dictionary<string, Based.Runtime.WorkSound>
        {
            ["annex-clearing"] = Based.Runtime.WorkSound.Breach,
            ["backroom-clearing"] = Based.Runtime.WorkSound.Breach,
            ["cellar-dig"] = Based.Runtime.WorkSound.Breach
        },
        PhaseTitles = new Dictionary<string, string>
        {
            ["annex-clearing"] = "Clearing",
            ["annex-foundation"] = "Foundation",
            ["annex-walls"] = "Walls and roof",
            ["backroom-clearing"] = "Clearing",
            ["backroom-posts"] = "Posts",
            ["backroom-walls"] = "Walls and roof",
            ["cellar-dig"] = "Digging",
            ["cellar-shell"] = "Walls and stairs"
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
            new(new Vector3(-73.4f, MotelAnnex.Floor, 76.4f), Requires: MotelDefinition.AnnexId),
            new(new Vector3(-72.4f, MotelAnnex.Floor, 76.4f), Requires: MotelDefinition.AnnexId),
            new(new Vector3(-80.2f, MotelBackRoom.Floor, 86.0f), new Vector3(-77.5f, MotelBackRoom.Floor, 84.2f), MotelDefinition.BackRoomId),
            new(MotelCellar.StaffPlace, Requires: MotelDefinition.CellarId)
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
            },
            // The cellar's employee comes with the story: once the player told Mr. Vance his back rent is paid (story step 3).
            new SiteFollowUp(MotelDefinition.CellarId, "Cellar: Motel Room", "Ready to go down",
                new[] { "Keep the north wall west of the opening clear." })
            {
                Name = "Cellar",
                QuestType = typeof(MotelCellarQuest),
                OrderEntry = "Have Donna's crew open the wall",
                Staff = 1,
                StaffAfterStory = 3,
                Floor = MotelCellar.CellarFloor,
                KeepClear = MotelCellar.KeepClear,
                Plan = new PlanRoom[]
                {
                    new(PlanRoomKind.New, -73.89f, 75.94f, -67.893f, 80.70f, "Cellar"),
                    new(PlanRoomKind.New, -73.89f, 81.66f, -67.893f, 86.66f),
                    new(PlanRoomKind.Opening, -69.95f, 80.73f, -69.84f, 81.60f)
                },
                PurchaseLine = "Nobody goes into that wall until my guys are done.",
                MissedLine = "That little vent by the ladder behind your annex was glowing all night in the rain again. Whatever you're cooking under there runs on my power. Next rainy night after 8, go look through it, or I send my guys and bill you for it.",
                Find = new SiteFind(typeof(MotelVentQuest), "The glowing vent", "Donna says the vent behind the annex glows on rainy nights.",
                    "Look through the vent by the annex ladder on a rainy night (8 PM - 4 AM)", MotelSecret.VentAt),
                MissedFact = VanceStory.KeyHint("donna"),
                MissedStages = new[]
                {
                    "Power bill's up again. Something on the west side of your annex was glowing half the night. Whatever it is, it runs on my power.",
                    "Rained again, and your annex lit up like a jukebox. Down low on the slope side, by that bush. You're the tenant. Go look.",
                    "Last time I say it. The little vent at the bottom of your annex wall, between the bush and the roof ladder. Wet night, after dark. Take a peek through it. I'm not crawling around in the mud for you."
                },
                DiscoveredLine = "So there is something under your annex. It's on no plan of mine and on no insurance of mine. My guys open it for $2,500. Cash. The folder's in your room."
            }
        },
        Stories = new[]
        {
            new SiteStory(MotelDefinition.CellarId, typeof(MotelVanceQuest), "Room One", "Something has lived under Room One since 1994. It says it owes Donna rent.",
                new[] { "Let Mr. Vance talk", "Pay Donna thirty years of rent ($1,994)", "Tell Mr. Vance" })
            {
                StartAt = MotelDefinition.StoryTalked,
                OwnJournal = true,
                Payment = new StoryPayment(MotelDefinition.BackRentId, MotelDefinition.StoryTalked, MotelDefinition.StoryPaid,
                    "based_motel_backrent", "Pay Mr. Vance's back rent ($1,994)",
                    "The guy in the walls is real? ...Of course he is. $1,994, and I never saw him. You never saw me take it either.",
                    "Paid in full. Thirty years late, and he still owes me for the smell.")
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

public sealed class MotelCellarQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => MotelDefinition.BaseId;
    protected override string? UpgradeId => MotelDefinition.CellarId;
}

public sealed class MotelVentQuest : Based.Runtime.FindQuest
{
    protected override string BaseId => MotelDefinition.BaseId;
    protected override string UpgradeId => MotelDefinition.CellarId;
}
