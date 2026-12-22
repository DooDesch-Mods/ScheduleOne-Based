using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;
using static Based.Content.Sewer.SewerHall;

namespace Based.Content.Sewer;

// The mushroom room west of the Sewer Office, behind the door the office's builders walled up: 5.5 x 9 m on the office's
// grid, with the office's brick, floor, ceiling and bars, as cool as the office. The old door opens 1.5 m wide at its
// north end; its south half stays walled, flush with the wall. The first night breaks the infill out and digs the room
// out of the rock, the second finishes it.
public static class SewerChamber
{
    public const string OrderState = "order";
    public const string BreachState = "breach";
    public const string CompleteState = "complete";
    public const string ExtensionId = "sewer-chamber";

    // The office's west wall is 1 m thick, its inner face at x 47.15. Behind the old door a block closes it off to x 45.65.
    internal const float WallInner = 47.15f, WallOuter = 46.15f;
    internal const float DoorSouth = 71.55f, DoorNorth = 73.05f;
    // The room continues the office's grid: columns -14 to -4, rows 9 to 26.
    internal const float RoomWest = 40.15f, RoomEast = 45.65f, RoomSouth = DoorSouth, RoomNorth = 80.55f;

    // The west wall at the breakthrough: bare brick through its thickness, the office on its high side.
    private static readonly WallSpec WestWall = new(false, WallOuter, WallInner, true, Floor,
        Brick, 1f, "", 1f, "", 1f, Brick, Floor, 1f, Lintel, 1f);
    private static readonly WallSpec RockFace = new(false, RoomWest - .25f, RoomWest, true, Floor,
        Rock, 4f, Rock, 4f, Rock, 4f, Rock, Floor, 4f, Timber, 1f);
    private static readonly float[] StumpWidths = Breakthrough.StumpWidths.Select(w => w * .22f).ToArray();

    // In front of the old door, where the bricks fall, and the table's corner.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[]
    {
        BoundsOf(WallInner, Floor, DoorSouth - .2f, 48.5f, Ceiling, DoorNorth + .2f),
        BoundsOf(52.7f, Floor, 69.05f, OfficeEast, Ceiling, 70.3f)
    };

    // The way through the door, from 1.15 m inside the office to 1.15 m inside the room.
    // Top of the passage floor: 2 mm above the 1 cm of wall the cut leaves standing.
    private const float PassageTop = Floor + .012f;
    private static readonly Bounds Doorway = BoundsOf(RoomEast - 1.15f, Floor + .02f, DoorSouth, WallInner + 1.15f, Floor + 2f, DoorNorth);
    private static readonly Bounds OpeningSpace = BoundsOf(WallInner - .35f, Floor - .1f, DoorSouth - .06f, WallInner + .35f, DoorTop + .06f, DoorNorth + .06f);

    internal static bool OpeningOpen() =>
        MapExpansionsApi.GetWorldState(SewerDefinition.RoomExpansionId) is { } state && state != OrderState
        && MapExpansionsApi.IsWorldStateApplied(SewerDefinition.RoomExpansionId);

    // Where the finished room's lamps hang, X and Z.
    internal static readonly (string Name, float X, float Z)[] Lamps = { ("s", 42.9f, 74f), ("n", 42.9f, 78.2f) };

    internal static bool InOpening(Vector3 point) => OpeningSpace.Contains(point) && OpeningOpen();
    internal static bool OverlapsOpening(Bounds bounds) => OpeningSpace.Intersects(bounds) && OpeningOpen();
    internal static bool BlocksDoorway(Bounds bounds) => Doorway.Intersects(bounds) && OpeningOpen();

    // The room's inside, for the sky box and the light probe.
    internal static readonly Bounds Room = BoundsOf(RoomWest - .5f, Floor - .6f, RoomSouth - .5f, WallInner - .05f, Ceiling + .4f, RoomNorth + .5f);
    internal static readonly Vector3 ProbeAt = new(42.9f, Floor + 1.3f, 76f);

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the sewer mushroom room; inspect the MapExpansions validation errors.");
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var definition = new ExpansionDefinition
        {
            Id = SewerDefinition.RoomExpansionId, DisplayName = "Sewer Office mushroom room", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(BuildState(OrderState, 0));
        definition.WorldStates.Add(BuildState(BreachState, 1));
        definition.WorldStates.Add(BuildState(CompleteState, 2));
        // The loading hatch's order day keeps the finished room; its completion cuts the shaft through the ceiling.
        definition.WorldStates.Add(BuildState(SewerDock.OrderState, 2));
        definition.WorldStates.Add(BuildState(SewerDock.RoomState, 2, hatch: true));
        return definition;
    }

    // Stage 0 is the order day, 1 the breakthrough with the dug room, 2 the finished room, with the loading hatch's shaft
    // through its ceiling when hatch is set.
    private static WorldStateDefinition BuildState(string id, int stage, bool hatch = false)
    {
        var state = new WorldStateDefinition { Id = id };
        if (stage < 2) SiteTable(state);
        if (stage == 0) return state;

        var geometry = Kit.Boxes("sewer-chamber");
        Opening(state, geometry, stage < 2 ? LintelTop : DoorTop);
        // The graffiti spot of the old door goes with it.
        state.Rules.Add(Rule("west-door-spray", "SpraySurface (74)", "Spray surfaces", ObjectEffect.Remove,
            BoundsOf(WallInner - .4f, Floor, DoorSouth - .9f, WallInner + .4f, Ceiling, DoorNorth + .2f)));
        if (stage == 1)
        {
            RoughOpening(state, geometry);
            Dug(state, geometry);
        }
        else Finished(state, geometry, hatch);
        Navigation(state);
        state.Copies.Add(geometry);
        return state;
    }

    // The cut through the west wall at the old door: the office's room mesh and colliders, the infill and the block
    // behind it, the stain on the floor. The cut's sides get brick of their own through the wall and rock or brick
    // through the block behind it.
    private static void Opening(WorldStateDefinition state, CopyDefinition geometry, float top)
    {
        var cut = BoundsOf(RoomEast - .05f, Floor + .01f, DoorSouth, WallInner + .1f, top, DoorNorth);
        state.Rules.Add(Rule("west-wall", "Roon", "Sewer property", ObjectEffect.Cut, cut));
        state.Rules.Add(Rule("west-infill", "Wall", "Sewer property", ObjectEffect.Cut, cut));
        // The sides stand 3 mm proud of the opening's planes: the end of the room's south wall and the cut edges of the
        // office's wall lie in those planes and would show through as dark hairlines.
        const float inset = .003f, skin = .015f;
        Face(geometry, "reveal-south", Brick, RoomEast + inset, Floor, DoorSouth - skin, WallInner - inset, top, DoorSouth + inset);
        Face(geometry, "reveal-north", Brick, RoomEast + inset, Floor, DoorNorth - inset, WallInner - inset, top, DoorNorth + skin);
        Face(geometry, "reveal-head", Brick, RoomEast + inset, top - inset, DoorSouth, WallInner - inset, top + skin, DoorNorth);
        // The passage's floor through the wall. The cut leaves the wall's lowest centimetre, so the passage stands a
        // little proud of both floors and covers that strip.
        Solid(geometry, "passage-floor", OfficeFloor, RoomEast - .005f, Floor - .2f, DoorSouth, WallInner + .005f, PassageTop, DoorNorth);
    }

    // Until the frame goes in, the brick stands torn at both sides of the old door, a lintel carries the head, and the
    // bricks of the infill lie in the office.
    private static void RoughOpening(WorldStateDefinition state, CopyDefinition geometry)
    {
        const int seed = 3109;
        Breakthrough.Stump(geometry, "bt-south", WestWall, DoorSouth, 1, StumpWidths, 1.6f, seed);
        Breakthrough.Stump(geometry, "bt-north", WestWall, DoorNorth, -1, StumpWidths, 1.0f, seed + 3);
        Breakthrough.Feet(geometry, "bt", WestWall, DoorSouth, DoorNorth, StumpWidths.Sum(), seed);
        Breakthrough.Header(geometry, "header", WestWall, RoomEast + .01f, DoorTop, DoorSouth + .004f, WallInner - .01f, LintelTop - .004f, DoorNorth - .004f, "bt-");
        Face(geometry, "head-back", Brick, RoomEast, LintelTop, DoorSouth, WallOuter, Ceiling, DoorNorth);
        Kit.Rubble(state, "bt-rubble", WestWall, 47.75f, 72.5f, .35f, seed);
    }

    // Night 1: the room is dug out of the rock: raw rock all round, a rock floor, the roof on three timber sets, two work
    // lamps over the middle, and the digger's heap at the west face.
    private static void Dug(WorldStateDefinition state, CopyDefinition geometry)
    {
        float west = RoomWest - .25f, east = RoomEast + .25f, south = RoomSouth - .25f, north = RoomNorth + .25f;
        Solid(geometry, "room-floor", Rock, west, Floor - .2f, south, RoomEast, Floor, north);
        Solid(geometry, "room-west", Rock, west, Floor, south, RoomWest, Ceiling + .2f, north);
        Solid(geometry, "room-north", Rock, RoomWest, Floor, RoomNorth, east, Ceiling + .2f, north);
        Solid(geometry, "room-south", Rock, RoomWest, Floor, south, east, Ceiling + .2f, RoomSouth);
        Solid(geometry, "room-east", Rock, RoomEast, Floor, DoorNorth, east, Ceiling + .2f, RoomNorth);
        Solid(geometry, "room-roof", Rock, west, Ceiling, south, east, Ceiling + .2f, north);
        foreach (var (name, z) in new[] { ("a", 74.2f), ("b", 76.9f), ("c", 79.6f) })
            TimberSet(geometry, "room-set-" + name, RoomWest, RoomEast, z, Ceiling);
        WorkLight(state, "room-lamp-a", 43.6f, 75.55f, Ceiling, 4.5f);
        WorkLight(state, "room-lamp-b", 42.2f, 78.25f, Ceiling, 4.5f);
        Kit.Rubble(state, "room-rubble", RockFace, 40.75f, 77.4f, .4f, 3121);
    }

    // Night 2: the office's brick, floor and ceiling, a narrow steel trim round the door and two of the office's bars
    // on its switch. The room joins the office as floor space for furniture and two employees.
    private static void Finished(WorldStateDefinition state, CopyDefinition geometry, bool hatch)
    {
        float west = RoomWest - WallThickness, north = RoomNorth + WallThickness, south = RoomSouth - WallThickness;
        Solid(geometry, "room-wall-west", Brick, west, Floor, south, RoomWest, Ceiling, north);
        Solid(geometry, "room-wall-north", Brick, RoomWest, Floor, RoomNorth, WallOuter, Ceiling, north);
        Solid(geometry, "room-wall-south", Brick, RoomWest, Floor, south, WallOuter, Ceiling, RoomSouth);
        // The east wall runs from the door's north side; the block behind the old door is its brick.
        Solid(geometry, "room-wall-east", Brick, RoomEast, Floor, DoorNorth, WallOuter, Ceiling, RoomNorth);
        Solid(geometry, "room-wall-east-head", Brick, RoomEast, DoorTop, DoorSouth, WallOuter, Ceiling, DoorNorth);
        Solid(geometry, "room-floor", OfficeFloor, west, Floor - .2f, south, RoomEast, Floor, north);
        // The ceiling lies in four parts round the hatch in both finished states. Only the plate over the hole changes, and
        // it is a copy of its own: the room keeps the copy its floor, walls and ceiling surfaces stand on, so furniture
        // in the room does not stand in the way of the hatch.
        Solid(geometry, "room-ceiling", OfficeCeiling, west, Ceiling, south, SewerDock.HoleWest, Ceiling + .2f, north);
        Solid(geometry, "room-ceiling-east", OfficeCeiling, SewerDock.HoleEast, Ceiling, south, WallOuter, Ceiling + .2f, north);
        Solid(geometry, "room-ceiling-south", OfficeCeiling, SewerDock.HoleWest, Ceiling, south, SewerDock.HoleEast, Ceiling + .2f, SewerDock.HoleSouth);
        Solid(geometry, "room-ceiling-north", OfficeCeiling, SewerDock.HoleWest, Ceiling, SewerDock.HoleNorth, SewerDock.HoleEast, Ceiling + .2f, north);
        var opening = Kit.Boxes("sewer-chamber-hatch");
        if (hatch) SewerDock.Below(state, opening, Ceiling + .2f);
        else Solid(opening, "room-ceiling-plate", OfficeCeiling, SewerDock.HoleWest, Ceiling, SewerDock.HoleSouth, SewerDock.HoleEast, Ceiling + .2f, SewerDock.HoleNorth);
        state.Copies.Add(opening);
        Frame(geometry);
        foreach (var (name, x, z) in Lamps)
        {
            var bar = Kit.Copy("room-bar-" + name, Bar, BarPivot, new Vector3(x, BarPivot.y, z), 0f);
            bar.LightsOn = true;
            bar.LightRange = 6.5f;
            bar.LightSwitch = RoomSwitch;
            state.Copies.Add(bar);
        }
        state.PropertyExtensions.Add(Extension());
    }

    // The same steel trim as the north hall's opening, on the office's face and the room's face of the wall.
    private static void Frame(CopyDefinition geometry)
    {
        const float onto = .05f, over = .02f, proud = .022f, gap = .003f;
        foreach (var (face, from, to) in new[] { ("office", WallInner + gap, WallInner + proud), ("room", RoomEast - proud, RoomEast - gap) })
        {
            Face(geometry, "frame-" + face + "-south", Steel, from, Floor, DoorSouth - onto, to, DoorTop - over, DoorSouth + over);
            Face(geometry, "frame-" + face + "-north", Steel, from, Floor, DoorNorth - over, to, DoorTop - over, DoorNorth + onto);
            Face(geometry, "frame-" + face + "-head", Steel, from, DoorTop - over, DoorSouth - onto, to, DoorTop + onto, DoorNorth + onto);
        }
        Face(geometry, "frame-sill", Steel, RoomEast - .01f, PassageTop - .01f, DoorSouth, WallInner + .01f, PassageTop + .006f, DoorNorth);
    }

    // The office's grid runs on through the door's middle row and over the room.
    private static PropertyExtensionDefinition Extension()
    {
        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "seweroffice", GridIndex = 0 };
        for (int x = -3; x <= -1; x++) extension.Tiles.Add(new GridCoordinate(x, 10));
        for (int y = 9; y <= 26; y++)
            for (int x = -14; x <= -4; x++) extension.Tiles.Add(new GridCoordinate(x, y));
        Surface(extension, "room-west", "room-wall-west-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Right);
        Surface(extension, "room-north", "room-wall-north-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Back);
        Surface(extension, "room-south", "room-wall-south-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Front);
        Surface(extension, "room-east", "room-wall-east-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Left);
        Surface(extension, "room-ceiling", "room-ceiling-collision", PropertySurfaceKind.Roof, PropertySurfaceFace.Bottom);
        Surface(extension, "room-ceiling-east", "room-ceiling-east-collision", PropertySurfaceKind.Roof, PropertySurfaceFace.Bottom);
        extension.Bounds.Add(BoundsOf(RoomWest, Floor - .3f, RoomSouth, WallInner, Ceiling, RoomNorth));
        return extension;
    }

    private static void Surface(PropertyExtensionDefinition extension, string id, string box, PropertySurfaceKind kind, PropertySurfaceFace face)
    {
        var surface = new PropertySurfaceDefinition { Id = id, CopyId = "sewer-chamber", BoxId = box, SurfaceType = kind };
        surface.ValidFaces.Clear();
        surface.ValidFaces.Add(face);
        extension.Surfaces.Add(surface);
    }

    // The state's walking map starts in the door, where MapExpansions joins it to the office's.
    private static void Navigation(WorldStateDefinition state)
    {
        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        state.NavigationBounds = BoundsOf(RoomWest - WallThickness - .05f, Floor - .5f, RoomSouth - WallThickness - .05f, WallInner - .15f, Ceiling - .3f, RoomNorth + WallThickness + .05f);
        state.NavigationProbes.Add(new Vector3(48.1f, Floor, 72.3f));
        state.NavigationProbes.Add(new Vector3(45.75f, Floor, 72.3f));
        state.NavigationProbes.Add(new Vector3(41.2f, Floor, 79.5f));
    }
}
