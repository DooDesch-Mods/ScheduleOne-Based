using Based.Core;
using MapExpansions;
using UnityEngine;

namespace Based.Content.Backrooms;

public static class BackroomsDefinition
{
    public const string BaseId = "backrooms.motel";
    // The Backrooms mod registers this expansion with one state per finished build, because the room is its own. Its
    // tiles, walls and the junk in the way are there; Based holds the price, the nights, the folder and the journal.
    public const string ExpansionId = "backrooms_giant_base";
    public const string ClosedState = "closed";

    public static readonly string[] Ids = { "backrooms.hall-20", "backrooms.hall-30", "backrooms.hall-40" };
    public static readonly string[] States = { "hall-20", "hall-30", "hall-40" };
    private static readonly int[] Prices = { 15000, 35000, 80000 };
    private static readonly int[] Nights = { 4, 7, 14 };

    // Until a build is done the floor stays as the build before left it; what goes during the nights is only junk, and
    // the Backrooms mod reads the nights through BasedApi.Builds.
    public static BaseDefinition Create() => new(BaseId, "motelroom", Enumerable.Range(0, Ids.Length).Select(i =>
    {
        string before = i == 0 ? ClosedState : States[i - 1];
        return new UpgradeDefinition(Ids[i], 0, Prices[i], Nights[i], i == 0 ? Array.Empty<string>() : new[] { Ids[i - 1] }, new[]
        {
            new ConstructionPhase(Ids[i] + "-sort", 1, before),
            new ConstructionPhase(Ids[i] + "-haul", Nights[i] / 2, before),
            new ConstructionPhase(Ids[i] + "-scrub", Nights[i] - 1, before)
        }, new[] { new UpgradeEffect("world-state", ExpansionId, States[i]) });
    }).ToArray());
}

// The hall behind the yellow room of the Backrooms mod. Nobody sells it: its folder lies in the room, and the number in
// it belongs to a crew that never asks where it is working.
internal static class BackroomsSite
{
    // As the Backrooms mod builds it (Motel/MotelPlan.cs there): the yellow room and the hall north of it.
    private const float Floor = -18.78f;
    private const float RoomWest = -76.8f, RoomEast = -68.8f, RoomSouth = 91f, RoomNorth = 99f;
    private const float Middle = (RoomWest + RoomEast) / 2f;

    // Employees each build adds, and where they wait: along the west wall of what that build cleared.
    private static readonly int[] Staff = { 2, 3, 5 };

    private static StaffPlace[] Places()
    {
        var places = new List<StaffPlace>();
        for (int build = 0; build < Staff.Length; build++)
            for (int i = 0; i < Staff[build]; i++)
            {
                var at = new Vector3(Middle - 10f - build * 5f + 1.2f, Floor, RoomNorth + 2.5f + i * 1.6f);
                places.Add(new StaffPlace(at, at + Vector3.right, BackroomsDefinition.Ids[build]));
            }
        return places.ToArray();
    }

    private static PlanRoom[] PlanOf(int build)
    {
        float side = 20f + build * 10f;
        var rooms = new List<PlanRoom> { new(PlanRoomKind.Existing, RoomWest, RoomSouth, RoomEast, RoomNorth, "Yellow room") };
        if (build > 0) rooms.Add(new(PlanRoomKind.Existing, Middle - side / 2f + 5f, RoomNorth, Middle + side / 2f - 5f, RoomNorth + side - 10f));
        rooms.Add(new(PlanRoomKind.New, Middle - side / 2f, RoomNorth, Middle + side / 2f, RoomNorth + side, "Hall"));
        return rooms.ToArray();
    }

    private static SiteFollowUp Further(int build, string name, Type quest) =>
        new(BackroomsDefinition.Ids[build], name, "Swept, scrubbed and never spoken of",
            new[] { "You can keep using what is already clear." })
        {
            Name = name,
            QuestType = quest,
            OrderEntry = "Call the clean-up crew",
            Floor = Floor,
            Staff = Staff[build],
            Plan = PlanOf(build),
            PurchaseLine = build == 1 ? "Same people, more of them. Same rule: nobody was ever here." : "Two weeks. Some of it moved since last time. They charge for that."
        };

    public static SiteDefinition Create() => new()
    {
        Base = BackroomsDefinition.Create(),
        UpgradeId = BackroomsDefinition.Ids[0],
        Found = true,
        PropertyName = "Yellow Room",
        Title = "Clean-up: The first hall",
        FolderItemId = "based_backrooms_folder",
        BoardSurfaceId = "based-backrooms-plan-board",
        QuestType = typeof(BackroomsHallQuest),
        OrderEntry = "Call the clean-up crew",
        BuyFirst = "Buy the Motel Room first.",
        Floor = Floor,
        FirstStaff = Staff[0],
        StaffPlaces = Places(),
        QuestMarker = new Vector3(-69.6f, 1.8f, 86.4f),
        PhaseTitles = BackroomsDefinition.Ids.SelectMany(id => new[]
        {
            (id + "-sort", "Sorting what can be moved"), (id + "-haul", "Hauling it out"), (id + "-scrub", "Scrubbing the carpet")
        }).ToDictionary(t => t.Item1, t => t.Item2),
        PhaseSounds = BackroomsDefinition.Ids.SelectMany(id => new[] { id + "-sort", id + "-haul", id + "-scrub" })
            .ToDictionary(id => id, _ => Based.Runtime.WorkSound.Interior),
        Restrictions = new[] { "The crew asks no questions. That is what you pay for." },
        Plan = PlanOf(0),
        RegisterWorld = () => { },
        FollowUps = new[]
        {
            Further(1, "Clean-up: The wide hall", typeof(BackroomsWideHallQuest)),
            Further(2, "Clean-up: The whole hall", typeof(BackroomsWholeHallQuest))
        }
    };

    // Without the Backrooms mod nobody registers the hall. The site stays, so a save keeps its paid builds and journal
    // pages, and an empty stand-in takes the states. Runs once every mod had its turn to register.
    internal static void StandIn()
    {
        if (MapExpansionsApi.Expansions.Contains(BackroomsDefinition.ExpansionId)) return;
        var empty = new ExpansionDefinition { Id = BackroomsDefinition.ExpansionId, DisplayName = "Yellow Room (Backrooms mod missing)", Version = "1.0.0", Source = null };
        empty.WorldStates.Add(new WorldStateDefinition { Id = BackroomsDefinition.ClosedState });
        foreach (string state in BackroomsDefinition.States) empty.WorldStates.Add(new WorldStateDefinition { Id = state });
        if (MapExpansionsApi.Register(empty)) Mod.Log("The Backrooms mod is not there; its hall stays closed and paid builds are kept.");
        else Mod.Warn("The stand-in for the Backrooms mod's hall was refused; a save with that hall cannot be shown.");
    }
}

public sealed class BackroomsHallQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => BackroomsDefinition.BaseId;
}

public sealed class BackroomsWideHallQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => BackroomsDefinition.BaseId;
    protected override string? UpgradeId => BackroomsDefinition.Ids[1];
}

public sealed class BackroomsWholeHallQuest : Based.Runtime.ConstructionQuest
{
    protected override string BaseId => BackroomsDefinition.BaseId;
    protected override string? UpgradeId => BackroomsDefinition.Ids[2];
}
