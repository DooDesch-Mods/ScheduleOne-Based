using Based.Content.Bungalow;
using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.MotelRoom;

// The back room behind the motel room, on the slope west of the row: a timber platform on six posts at the room's floor
// height, closed with walls and a flat roof cut from the neighbouring motel unit, under the motel's eave. On the order day two
// woodcutters fell the pines on the slope; the first night clears and stakes it, the
// second stands the posts, lays the floor with a railing and breaks through the room's back wall, the third closes walls
// and roof, the fourth fits the door frames, the switch, two lamps, wallpaper and carpet.
public static class MotelBackRoom
{
    public const string ExtensionId = "motel-backroom";
    public const string FellingState = "felling";
    public const string ClearingState = "clearing";
    public const string PostsState = "posts";
    public const string WallsState = "walls";
    public const string CompleteState = "complete";

    private const string Property = "@Properties/MotelRoom";
    private const string Room = Property + "/MotelRoom/";
    private const string Unit = Room + "Motel Unit/Motel unit/";
    private const string Motel = "Map/Hyland Point/Region_Northtown/Motel/";
    private const string Anchor = Room + "Step";
    private static readonly Vector3 PropertyPivot = new(-70f, 0f, 84f);
    private const float PropertyYaw = 90f;
    private static readonly SiteKit Kit = new(Property, Anchor, PropertyPivot, PropertyYaw, "Cube", "Cube (1)", "Quad", "Quad (1)");

    // The FenceBars railing of the docks mezzanine; its pivot sits 0.7 m above the floor the piece stands on.
    private const string Fence = "Map/Hyland Point/Region_Docks/Dark Market Area/Docks Warehouse/InteriorDisable/Mezzanine/docks mezzanine/FenceBars";
    private static readonly Vector3 FencePivot = new(-39.8f, 2.45f, 34.812f);
    private const float FenceAboveFloor = .7f, GuardHeight = 2f;

    internal const float Floor = .72f;
    private const float Ceiling = 3.30f, RoofBottom = 3.32f, RoofTop = 3.52f;
    // Inner faces: the west wall, the room's back wall, and the south and north walls in line with the room's.
    private const float West = -80.74f, East = -74.24f, South = 81.66f, North = 86.66f;
    // Outer faces. The room's back wall faces the slope at RoomWall; its inner face is RoomInner.
    private const float WestOut = -81.09f, SouthOut = 81.30f, NorthOut = 87.02f, RoomWall = -74.23f, RoomInner = -73.89f;
    // The breakthrough in the room's back wall, 2 m wide, its head 0.35 m under the back room's ceiling.
    internal const float GapSouth = 82.16f, GapNorth = 84.16f, GapTop = 2.95f;
    // Platform: beams across the slope, joists along it, boards on top.
    private const float BeamBottom = .30f, BeamTop = .50f, JoistTop = .67f;

    // The neighbour's unit north of the room, the same mesh as the room's. Its back wall's outer face and south end, and
    // its roof's back slope: eave, ridge and pitch of the slope's top, measured in the game.
    private const string NeighbourUnit = Motel + "Benji's Room/Motel Unit/Motel unit/Motel_Unit1";
    private const float UnitWall = -74.23f, UnitSouth = 87.02f, UnitLength = 5.72f;
    private const float EaveX = -75.06f, RidgeX = -69.98f, RidgeY = 6.00f, Pitch = 23.95f;
    // The roof reaches this far past the west wall.
    private const float Overhang = .1f;
    // The brick band at the foot of the neighbour's back wall stands this far outside the wall's outer face: measured
    // 7.58 cm at the west wall, 7.57 cm at the south wall and 7.55 cm at the north wall, and 7.58 cm at the room's own
    // back wall (RoomWall).
    private const float BrickBand = .0757f;

    private const string Concrete = "concrete_grey2", Plaster = "Plaster1", Fascia = "Wood1";
    private const string Trim = "wood_mediumbrown", Wallpaper = "wallpaper light yellow", Carpet = "carpet green mat";
    private const string CeilingTiles = "ceiling";

    // The room's back wall as the breakthrough helper sees it: brick with the motel's plaster outside and the room's
    // wallpaper and skirting inside. The stumps are as narrow as the annex's.
    private static readonly WallSpec BackWall = new(false, RoomWall, RoomInner, true, Floor,
        "Brick", 1f, Wallpaper, 1f, Plaster, 1f, Trim, Floor + .1f, 1f, SiteKit.Timber, 1f);

    // The back room's own grid, turned like the room's grid 0, its edges on the back room's walls: tile (x, y) has its
    // centre at (West + 0.25 + 0.5 y, 86.41 - 0.5 x). On grid 0 these tiles would have negative coordinates, which the
    // heatmap's mask and quad do not cover, so the temperature view would leave the back room's floor uncoloured.
    private const int GridIndex = 0;
    private static readonly Vector3 GridOrigin = new(West + .25f, .721f, 86.41f);
    private const int TileXMin = 0, TileXMax = 9, TileYMin = 0, TileYMax = 12;

    // The post lines across the slope and the ground under each post at the south and north line, measured in the game;
    // each post reaches 0.2 m into it.
    private static readonly float[] PostX = { -75.9f, -78.4f, -80.95f };
    private static readonly float[] PostZ = { 81.45f, 86.87f };
    private static readonly float[,] PostGround = { { -.47f, -.71f }, { -2.35f, -2.77f }, { -3.39f, -3.64f } };

    public static readonly Bounds BackRoom = BoundsOf(West, .4f, South, East, Ceiling, North);
    // The inner side of the room's back wall south of the niche, where the breakthrough goes.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[] { BoundsOf(RoomInner, Floor, 81.9f, -72.9f, 3.52f, 84.4f) };

    // The pine on the slope inside the back room and the one at its north edge.
    internal static readonly Vector2[] Pines = { new(-79.27f, 83.40f), new(-77.46f, 87.82f) };

    public const string SwitchId = "backroom-switch";

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the motel back room; inspect the MapExpansions validation errors.");
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var definition = new ExpansionDefinition
        {
            Id = MotelDefinition.BackRoomExpansionId, DisplayName = "Motel back room", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(BuildState(FellingState, 0));
        definition.WorldStates.Add(BuildState(ClearingState, 1));
        definition.WorldStates.Add(BuildState(PostsState, 2));
        definition.WorldStates.Add(BuildState(WallsState, 3));
        definition.WorldStates.Add(BuildState(CompleteState, 4));
        return definition;
    }

    // Stage 0 is the order day, 1 the cleared slope, 2 the platform with the breakthrough, 3 walls and roof, 4 the
    // finished back room.
    private static WorldStateDefinition BuildState(string id, int stage)
    {
        var state = new WorldStateDefinition { Id = id };
        if (stage < 4) SiteTable(state);
        if (stage == 0) return state;

        // The roof ladder that stood here already moved to the annex's west wall when the annex was finished.
        for (int i = 0; i < Pines.Length; i++) MapTrees.Remove(state, "pine-" + i, Pines[i].x, Pines[i].y);
        // Terrain grass on the slope would grow through the beams where they come close to the ground.
        state.Rules.Add(new ObjectRule
        {
            Id = "grass", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.ClearDetails,
            Area = BoundsOf(WestOut - .3f, -20f, SouthOut - .3f, RoomWall, 20f, NorthOut + .3f)
        });

        var geometry = Kit.Boxes("backroom-shell");
        if (stage == 1) Clearing(state, geometry);
        else
        {
            Platform(geometry);
            if (stage == 2) Railing(state, geometry);
            else
            {
                Shell(state, geometry);
                CanalWindow(state, geometry, stage);
            }
            Breakthrough(state, geometry, stage);
            Navigation(state);
        }
        if (stage == 4) Finish(state, geometry);
        state.Copies.Add(geometry);
        return state;
    }

    // The foreman's table on the flat lawn south of the annex, west of the worn path, with a bucket and a jerry can
    // between the table and the skip bin.
    private static void SiteTable(WorldStateDefinition state)
    {
        // Turned along the path, its block spans x -68.90..-67.80, z 68.97..71.23: west of the path's painted edge, which
        // runs from x -67.63 at z 70.3 to about -67.79 at the table's north end. The terrain under its four legs lies
        // within 3 cm of level.
        Kit.Table(state, "backroom-kit", new Vector3(-68.35f, 0f, 70.1f), 90f);
        Kit.Bucket(state, "backroom-kit-bucket", new Vector3(-68.2f, 0f, 71.6f), 35f);
        Kit.JerryCan(state, "backroom-kit-can", new Vector3(-68.3f, 0f, 73.4f), 60f);
    }

    // Night 1: the slope is clear and staked out at the six posts.
    private static void Clearing(WorldStateDefinition state, CopyDefinition geometry)
    {
        for (int i = 0; i < PostX.Length; i++)
            for (int j = 0; j < PostZ.Length; j++)
                Stake(geometry, "stake-" + i + "-" + j, new Vector3(PostX[i], PostGround[i, j], PostZ[j]));
        Kit.Cone(state, "backroom-cone", new Vector3(-75.2f, 0f, 80.9f));
    }

    // From night 2: six posts on the slope carry three beams across it and a ledger on the room's back wall; joists run
    // along the slope and the boards lie on them at the room's floor height.
    private static void Platform(CopyDefinition geometry)
    {
        const float half = .09f;
        for (int i = 0; i < PostX.Length; i++)
        {
            float x = PostX[i];
            Solid(geometry, "beam-" + i, Timber, x - half, BeamBottom, SouthOut + .06f, x + half, BeamTop, NorthOut - .06f);
            for (int j = 0; j < PostZ.Length; j++)
                Solid(geometry, "post-" + i + "-" + j, Timber, x - half + .005f, PostGround[i, j] - .2f, PostZ[j] - half + .005f,
                    x + half - .005f, BeamBottom, PostZ[j] + half - .005f);
        }
        Solid(geometry, "ledger", Timber, RoomWall - .16f, BeamBottom + .02f, SouthOut + .06f, RoomWall, BeamTop, NorthOut - .06f);
        int n = 0;
        for (float z = SouthOut + .1f; z < NorthOut - .05f; z += .6f)
            Face(geometry, "joist-" + n++, Timber, WestOut + .02f, BeamTop, z - .025f, RoomWall - .16f, JoistTop, z + .025f);
        Face(geometry, "joist-north", Timber, WestOut + .02f, BeamTop, NorthOut - .1f, RoomWall - .16f, JoistTop, NorthOut - .05f);
        // The boards stop 1 cm inside the outer wall faces of night 3, so no edge of theirs lies in a wall's plane.
        Solid(geometry, "boards", Boards, WestOut + .01f, JoistTop, SouthOut + .01f, RoomWall, Floor, NorthOut - .01f);
    }

    // Night 2: the platform is open, with a railing on its three free sides.
    // A post's base plate is 0.20 m square around the rail line. The rail lines lie 12 cm inside the outer faces, so each
    // plate ends 1 cm inside the boards' edge; at the room's back wall the last post stands 1 cm clear of its brick band.
    private static void Railing(WorldStateDefinition state, CopyDefinition geometry)
    {
        const float guard = .12f, plateHalf = .10f;
        float railY = Floor + FenceAboveFloor;
        float east = RoomWall - BrickBand - plateHalf - .01f;
        FenceRun(state, geometry, "west", false, WestOut + guard, SouthOut + guard, NorthOut - guard, railY, startPost: false, endPost: false);
        FenceRun(state, geometry, "south", true, SouthOut + guard, WestOut + guard, east, railY);
        FenceRun(state, geometry, "north", true, NorthOut - guard, WestOut + guard, east, railY);
    }

    // From night 3: the walls are the outer face of the neighbour's back wall, from its foot to the roof, one unit long
    // in the west wall and a unit and a piece in the south and north walls; inside they are plastered. Under the platform
    // a rim board closes each wall's hollow from below. The roof is the neighbour's back slope laid flat in two strips,
    // its eave over the west wall, closed with a wooden fascia and soffit, over a plastered ceiling.
    private static void Shell(WorldStateDefinition state, CopyDefinition geometry)
    {
        float tail = RoomWall - WestOut - UnitLength;
        var west = WallSlice("wall-west", new Vector3(WestOut, 0f, SouthOut), 0f, UnitLength);
        // The canal window's opening, in the neighbour's place: the slice's south end at SouthOut lies at UnitSouth.
        west.Cuts.Add(BoundsOf(UnitWall - 1f, WindowBottom, UnitSouth + WindowSouth - SouthOut, UnitWall + 1f, WindowTop,
            UnitSouth + WindowNorth - SouthOut));
        state.Copies.Add(west);
        var south = WallSlice("wall-south-0", new Vector3(RoomWall, 0f, SouthOut), -90f, UnitLength);
        // Its first 8 cm south of the wall's face stand inside the annex's west wall, whose plinth lies in the same plane.
        south.Cuts.Add(BoundsOf(UnitWall - 1f, -1f, UnitSouth - 1f, UnitWall, 9f, UnitSouth + .08f));
        state.Copies.Add(south);
        state.Copies.Add(WallSlice("wall-south-1", new Vector3(RoomWall - UnitLength, 0f, SouthOut), -90f, tail));
        state.Copies.Add(WallSlice("wall-north-0", new Vector3(WestOut, 0f, NorthOut), 90f, UnitLength));
        state.Copies.Add(WallSlice("wall-north-1", new Vector3(WestOut + UnitLength, 0f, NorthOut), 90f, tail));

        Block(geometry, "wall-south", WestOut, 0f, SouthOut, RoomWall, RoofBottom, South);
        Block(geometry, "wall-north", WestOut, 0f, North, RoomWall, RoofBottom, NorthOut);
        Block(geometry, "wall-west", WestOut, 0f, South, West, RoofBottom, North);
        const float skin = .01f;
        // The plaster starts 3 mm inside the boards, out of the plane of their underside. On the west wall it runs round
        // the canal window; under the window it ends inside the sill.
        float plasterFoot = JoistTop + .003f;
        Face(geometry, "plaster-west", Plaster, West - skin, plasterFoot, South, West, RoofBottom, WindowSouth);
        Face(geometry, "plaster-west-north", Plaster, West - skin, plasterFoot, WindowNorth, West, RoofBottom, North);
        Face(geometry, "plaster-west-low", Plaster, West - skin, plasterFoot, WindowSouth, West, WindowBottom - .02f, WindowNorth);
        Face(geometry, "plaster-west-high", Plaster, West - skin, WindowTop, WindowSouth, West, RoofBottom, WindowNorth);
        Face(geometry, "plaster-south", Plaster, West, JoistTop + .003f, South - skin, East, RoofBottom, South);
        Face(geometry, "plaster-north", Plaster, West, JoistTop + .003f, North, East, RoofBottom, North + skin);
        const float rimBottom = 0f;
        // Its top stays 3 mm under the joists' top, which run into it, and its east end 3 mm short of the ledger's face:
        // one plane would flicker.
        Face(geometry, "rim-west", Timber, WestOut + .01f, rimBottom, South, West, JoistTop - .003f, North);
        Face(geometry, "rim-south", Timber, WestOut + .01f, rimBottom, SouthOut + .01f, RoomWall - .003f, JoistTop - .003f, South);
        Face(geometry, "rim-north", Timber, WestOut + .01f, rimBottom, North, RoomWall - .003f, JoistTop - .003f, NorthOut - .01f);
        // Each wall slice's brick band stands BrickBand outside WestOut, SouthOut and NorthOut and ends in the other wall's
        // plaster plane, so at the two outer corners a square notch would show the rim board between the bands. A brick
        // post fills each, its outer faces in the bands' planes and its top level with the bands' flat top ledge at
        // y .7155; a taller post stands above the ledge as a brick stub at the corner.
        const float brickTop = .7155f;
        Face(geometry, "brick-corner-sw", "Brick", WestOut - BrickBand, 0f, SouthOut - BrickBand, WestOut, brickTop, SouthOut);
        Face(geometry, "brick-corner-nw", "Brick", WestOut - BrickBand, 0f, NorthOut, WestOut, brickTop, NorthOut + BrickBand);
        // The rim boards stand 8.57 cm inside the bands' outer faces, so seen from the slope the walls would overhang the
        // frame and the wall slices' open feet (at y 0) would show as a dark slot. A sill beam under the three walls, its
        // outer faces in the bands' planes and its top at their foot, carries them flush. The west sill runs over both
        // corners; the south and north sills start at its inner face, so no two undersides share a plane.
        const float sillDepth = .12f;
        Face(geometry, "sill-west", Timber, WestOut - BrickBand, rimBottom - sillDepth, SouthOut - BrickBand, West, rimBottom,
            NorthOut + BrickBand);
        Face(geometry, "sill-south", Timber, West, rimBottom - sillDepth, SouthOut - BrickBand, RoomWall - .003f, rimBottom, South);
        Face(geometry, "sill-north", Timber, West, rimBottom - sillDepth, North, RoomWall - .003f, rimBottom, NorthOut + BrickBand);

        float slope = Mathf.Cos(Pitch * Mathf.Deg2Rad), eaveX = WestOut - Overhang;
        float upper = RidgeX - .07f, joint = eaveX + (upper - EaveX) / slope;
        const float middle = -73.5f;
        state.Copies.Add(RoofSlice("roof-0", EaveX, upper, eaveX));
        state.Copies.Add(RoofSlice("roof-1", middle, middle + (RoomWall - .01f - joint) * slope, joint));
        Block(geometry, "roof", eaveX, RoofBottom, SouthOut, RoomWall, RoofTop, NorthOut);

        // The fascia covers the strips' cut edges and the gap over the wall heads; the soffit closes the overhang.
        const float board = .02f;
        Face(geometry, "fascia-west", Fascia, eaveX - board, RoofBottom - board, SouthOut - board, eaveX, RoofTop + .01f, NorthOut + board);
        Face(geometry, "fascia-south", Fascia, eaveX, RoofBottom, SouthOut - board, RoomWall, RoofTop + .01f, SouthOut);
        Face(geometry, "fascia-north", Fascia, eaveX, RoofBottom, NorthOut, RoomWall, RoofTop + .01f, NorthOut + board);
        Face(geometry, "soffit-west", Fascia, eaveX, RoofBottom - board, SouthOut, WestOut, RoofBottom, NorthOut);
        Face(geometry, "ceiling", Plaster, West, Ceiling, South, East, RoofBottom, North);
    }

    // The canal window in the west wall, the room's front window turned to face west: its two sliding sashes (frame and
    // glass, Window.L and Window.R of the unit's mesh) from night 3, its curtains on their rod from night 4. The room's
    // opening is 1.66 m wide between 1.63 and 2.72 m, centred on z 85.469; here it is centred on the back room's centre
    // line, z 84.16. The room's wall is 11 cm thick and the back room's 35 cm, so the sashes keep their depth behind the
    // outer face (-67.793 there, 9.5 mm outside WestOut here) and the rod keeps its place on the inner face (its back at
    // -67.892 there, 5 mm off the paper here). The room's two "Residential Window" quads are switched off night-glow
    // panels for the view from outside, not sashes, and stay out. Plaster lines the reveal; a wooden sill runs 4 cm past
    // each side and stands 4 cm proud of the inner face.
    private const float WindowSouth = 83.33f, WindowNorth = 84.99f, WindowBottom = 1.63f, WindowTop = 2.72f;
    private const float RoomWindowFace = -67.793f, RoomWindowZ = 85.469f, RoomCurtainBack = -67.892f;

    private static void CanalWindow(WorldStateDefinition state, CopyDefinition geometry, int stage)
    {
        const float outerFace = WestOut - .0095f, revealOut = WestOut - .005f, reveal = .02f;
        float centre = (WindowSouth + WindowNorth) * .5f;
        var pane = new Vector3(RoomWindowFace, 0f, RoomWindowZ);
        var paneTarget = new Vector3(outerFace, 0f, centre);
        const string unit = Room + "Motel Unit/Motel unit/Motel_Unit1/";
        state.Copies.Add(Kit.Copy("canal-sash-l", unit + "Window.L", pane, paneTarget, 180f));
        state.Copies.Add(Kit.Copy("canal-sash-r", unit + "Window.R", pane, paneTarget, 180f));

        // The jambs stand in the wall beside the opening, from 1 cm inside the sill to the head; the head spans the
        // opening; both end 1 cm short of the plaster's back, which closes the reveal at the room side.
        Face(geometry, "canal-jamb-south", Plaster, revealOut, WindowBottom - .01f, WindowSouth - reveal, West - .01f, WindowTop, WindowSouth);
        Face(geometry, "canal-jamb-north", Plaster, revealOut, WindowBottom - .01f, WindowNorth, West - .01f, WindowTop, WindowNorth + reveal);
        Face(geometry, "canal-head", Plaster, revealOut, WindowTop, WindowSouth, West - .01f, WindowTop + reveal, WindowNorth);
        Face(geometry, "canal-sill", Trim, revealOut, WindowBottom - .03f, WindowSouth - .04f, West + .04f, WindowBottom, WindowNorth + .04f);

        if (stage < 4) return;
        // The curtains keep their scripts, so they open and close like the room's.
        var curtains = Kit.Copy("canal-curtains", Room + "Curtains", new Vector3(RoomCurtainBack, 0f, RoomWindowZ),
            new Vector3(West + .015f, 0f, centre), 180f);
        curtains.VisualOnly = false;
        state.Copies.Add(curtains);    }

    // A slice of the neighbour's back wall: its outer face from the foot to the roof's underside, `length` metres from its
    // south end. That end's foot lands on `foot`, turned by yaw: 0 faces west, -90 south, 90 north. The cuts are in the
    // neighbour's place in the world.
    private static CopyDefinition WallSlice(string id, Vector3 foot, float yaw, float length)
    {
        var slice = Neighbour(Kit.Copy(id, NeighbourUnit, new Vector3(UnitWall, 0f, UnitSouth), foot, yaw));
        const float outside = .22f, inside = .18f;
        slice.Cuts.Add(BoundsOf(UnitWall - 8f, -1f, UnitSouth - 1f, UnitWall - outside, 9f, UnitSouth + 7f));
        slice.Cuts.Add(BoundsOf(UnitWall + inside, -1f, UnitSouth - 1f, UnitWall + 12f, 9f, UnitSouth + 7f));
        slice.Cuts.Add(BoundsOf(UnitWall - outside, RoofBottom, UnitSouth - 1f, UnitWall + inside, 9f, UnitSouth + 7f));
        if (length < UnitLength - .001f)
            slice.Cuts.Add(BoundsOf(UnitWall - 1f, -1f, UnitSouth + length, UnitWall + 1f, 9f, UnitSouth + 7f));
        return slice;
    }

    // The top of the neighbour's roof at x on its back slope.
    private static float RoofAt(float x) => RidgeY - Mathf.Tan(Pitch * Mathf.Deg2Rad) * (RidgeX - x);

    // The strip of the neighbour's back slope between from and to (x at the slope's top), laid flat with its top at
    // RoofTop, its lower end at westX and its south end over the south wall. Everything more than 10 cm under the slope's
    // top is cut in 20 cm steps: the eave's soffit and the wall heads under it.
    private static CopyDefinition RoofSlice(string id, float from, float to, float westX)
    {
        var strip = Neighbour(Kit.Copy(id, NeighbourUnit, new Vector3(from, RoofAt(from), UnitSouth), new Vector3(westX, RoofTop, SouthOut),
            Quaternion.Euler(0f, 0f, -Pitch)));
        strip.Cuts.Add(BoundsOf(from - 8f, -1f, UnitSouth - 1f, from, 9f, UnitSouth + 7f));
        strip.Cuts.Add(BoundsOf(to, -1f, UnitSouth - 1f, to + 12f, 9f, UnitSouth + 7f));
        const float step = .2f, depth = .1f;
        for (int i = 0; from + i * step < to; i++)
        {
            float x = from + i * step;
            strip.Cuts.Add(BoundsOf(x, -1f, UnitSouth - 1f, Math.Min(x + step, to), RoofAt(x) - depth, UnitSouth + 7f));
        }
        return strip;
    }

    // The neighbour's unit without its front: the windows and the gravel strip at its door.
    private static CopyDefinition Neighbour(CopyDefinition copy)
    {
        copy.Exclude.Add("Window.L");
        copy.Exclude.Add("Window.R");
        copy.Exclude.Add("Rockbed.001");
        return copy;
    }

    // The room's back wall opens south of the niche. Its outer mesh, its interior and the decal on it are cut there; the
    // wall's two colliders span the whole wall and go, and invisible blocks stand in on both sides, over and under the
    // opening. During the work the opening looks like the annex's and the Sweatshop's: torn brick at both sides, scraps of
    // the wall's foot, a timber header on two props and rubble on the platform. The finished opening has wallpaper in its
    // reveal, a wooden threshold and a trim on both faces.
    private static void Breakthrough(WorldStateDefinition state, CopyDefinition geometry, int stage)
    {
        var gap = BoundsOf(RoomWall - .2f, Floor + .005f, GapSouth, RoomInner + .1f, GapTop, GapNorth);
        Cut(state, "gap-unit", "Motel_Unit1", "Motel unit", gap);
        Cut(state, "gap-interior", "Interior", "Motel unit", gap);
        // The stain decal lies in the wall's own plane, so a cut of it leaves patches that flicker against the wall's
        // patches. Most of it falls in the opening; the rest goes with it.
        state.Rules.Add(new ObjectRule
        {
            Id = "gap-decal", Name = "Quad", Parent = "Decals 0001", Side = WorldSide.Main, Effect = ObjectEffect.Remove, Area = gap
        });
        state.Rules.Add(new ObjectRule
        {
            Id = "gap-outer-collider", Name = "Cube", Parent = "Colliders", Side = WorldSide.Main, Effect = ObjectEffect.Remove,
            Area = BoundsOf(-74.3f, 1.5f, 83.6f, -74.0f, 2.5f, 84.7f)
        });
        state.Rules.Add(new ObjectRule
        {
            Id = "gap-inner-collider", Name = "Cube (2)", Parent = "InteriorColliders", Side = WorldSide.Main, Effect = ObjectEffect.Remove,
            Area = BoundsOf(-74.1f, 1.5f, 83.6f, -73.9f, 2.8f, 84.7f)
        });
        Block(geometry, "back-wall-south", RoomWall, .04f, 81.31f, RoomInner, 4.05f, GapSouth);
        Block(geometry, "back-wall-north", RoomWall, .04f, GapNorth, RoomInner, 4.05f, 87.01f);
        Block(geometry, "back-wall-lintel", RoomWall, GapTop, GapSouth, RoomInner, 4.05f, GapNorth);
        Block(geometry, "back-wall-sill", RoomWall, .04f, GapSouth, RoomInner, Floor - .005f, GapNorth);

        const float sill = Floor + .006f;
        if (stage == 4)
        {
            // The back room's wallpaper is 8 mm on the wall's outer face, so the reveal starts at its face.
            Face(geometry, "gap-jamb-south", Wallpaper, East, sill, GapSouth, RoomInner, GapTop, GapSouth + .02f);
            Face(geometry, "gap-jamb-north", Wallpaper, East, sill, GapNorth - .02f, RoomInner, GapTop, GapNorth);
            Face(geometry, "gap-head", Wallpaper, East, GapTop - .02f, GapSouth + .02f, RoomInner, GapTop, GapNorth - .02f);
            // The threshold starts where the carpet ends; overlapping, their tops would lie 1 mm apart.
            Face(geometry, "gap-threshold", Trim, East, Floor - .005f, GapSouth, RoomInner + .01f, sill, GapNorth);
            // The trim stands 2 cm off each face; its head runs over the two sides, so no two strips overlap. On the back
            // room's side it stands on the carpet.
            foreach ((string face, float from, float to, float foot) in new[] { ("backroom", East - .02f, East, Floor + .005f), ("room", RoomInner, RoomInner + .02f, Floor) })
            {
                Face(geometry, "gap-trim-" + face + "-south", Trim, from, foot, GapSouth - .06f, to, GapTop, GapSouth);
                Face(geometry, "gap-trim-" + face + "-north", Trim, from, foot, GapNorth, to, GapTop, GapNorth + .06f);
                Face(geometry, "gap-trim-" + face + "-head", Trim, from, GapTop, GapSouth - .06f, to, GapTop + .06f, GapNorth + .06f);
            }
            return;
        }
        // The cut shows the wall's core at its sides; the header covers it overhead. The stumps start at the jambs' faces.
        Face(geometry, "gap-jamb-south", Concrete, RoomWall, sill, GapSouth, RoomInner, GapTop, GapSouth + .02f);
        Face(geometry, "gap-jamb-north", Concrete, RoomWall, sill, GapNorth - .02f, RoomInner, GapTop, GapNorth);
        Solid(geometry, "gap-threshold", Concrete, RoomWall - .01f, Floor - .005f, GapSouth, RoomInner + .01f, sill, GapNorth);
        const int seed = 2711;
        float south = GapSouth + .02f, north = GapNorth - .02f, middle = (RoomWall + RoomInner) * .5f;
        var widths = MotelAnnex.StumpWidths;
        Content.Breakthrough.Stump(geometry, "bt-south", BackWall, south, 1, widths, 1.6f, seed);
        Content.Breakthrough.Stump(geometry, "bt-north", BackWall, north, -1, widths, 2.1f, seed + 3);
        Content.Breakthrough.Feet(geometry, "bt", BackWall, south, north, widths.Sum(), seed);
        Content.Breakthrough.Header(geometry, "header", BackWall, RoomWall - .02f, GapTop, GapSouth - .1f, RoomInner + .02f, Ceiling, GapNorth + .1f, "bt-");
        // The props stand 5 mm off the jambs' faces and 3 mm over the floor, out of the stumps' planes.
        Content.Breakthrough.Post(geometry, "post-south", BackWall, middle, south + .065f, GapTop, "bt-", .003f);
        Content.Breakthrough.Post(geometry, "post-north", BackWall, middle, north - .065f, GapTop, "bt-", .003f);
        Kit.Rubble(state, "bt-rubble", BackWall, -74.65f, 82.75f, .35f, seed);
    }

    // Night 4: wallpaper, carpet, the switch and two lamps, and the back room joins the room as floor space.
    private static void Finish(WorldStateDefinition state, CopyDefinition geometry)
    {
        // Wallpaper 8 mm thick, 2 mm off the walls and the ceiling, standing on the carpet, and the carpet on the boards.
        const float paper = .008f, off = .002f, carpet = Floor + .005f;
        Face(geometry, "paper-west", Wallpaper, West + off, carpet, South + off, West + off + paper, Ceiling, WindowSouth);
        Face(geometry, "paper-west-north", Wallpaper, West + off, carpet, WindowNorth, West + off + paper, Ceiling, North - off);
        Face(geometry, "paper-west-low", Wallpaper, West + off, carpet, WindowSouth, West + off + paper, WindowBottom - .02f, WindowNorth);
        Face(geometry, "paper-west-high", Wallpaper, West + off, WindowTop, WindowSouth, West + off + paper, Ceiling, WindowNorth);
        Face(geometry, "paper-south", Wallpaper, West + off + paper, carpet, South + off, East - off - paper, Ceiling, South + off + paper);
        Face(geometry, "paper-north", Wallpaper, West + off + paper, carpet, North - off - paper, East - off - paper, Ceiling, North - off);
        Face(geometry, "paper-east-south", Wallpaper, East, Floor, South + off, RoomWall - off, Ceiling, GapSouth);
        Face(geometry, "paper-east-north", Wallpaper, East, Floor, GapNorth, RoomWall - off, Ceiling, North - off);
        Face(geometry, "paper-east-head", Wallpaper, East, GapTop, GapSouth, RoomWall - off, Ceiling, GapNorth);
        Face(geometry, "carpet", Carpet, West, Floor, South, East, carpet, North);
        // The ceiling gets the motel room's tiles: the game's "ceiling" texture holds 4 x 4 tiles, so 2.4 m per repeat
        // gives the room's 60 cm tiles. It fits between the walls' paper, so none of its edges lies in their faces.
        geometry.Boxes.Add(new BoxDefinition
        {
            Id = "paper-ceiling", Kind = BoxKind.Panel, Material = CeilingTiles, TileMetres = 2.4f,
            Box = BoundsOf(West + off + paper, Ceiling - off - paper, South + off + paper, East, Ceiling - off, North - off - paper)
        });
        // A 10 cm skirting along the papered walls, as on the false wall in the annex. The south and north strips run
        // the room's full width; the west and east strips end at their backs, so no two strips share a face.
        const float skirt = .012f, skirtTop = carpet + .1f;
        float inWest = West + off + paper, inSouth = South + off + paper, inNorth = North - off - paper;
        Face(geometry, "skirting-south", Trim, inWest, carpet, inSouth, East, skirtTop, inSouth + skirt);
        Face(geometry, "skirting-north", Trim, inWest, carpet, inNorth - skirt, East, skirtTop, inNorth);
        Face(geometry, "skirting-west", Trim, inWest, carpet, inSouth + skirt, inWest + skirt, skirtTop, inNorth - skirt);
        Face(geometry, "skirting-east-south", Trim, East - skirt, carpet, inSouth + skirt, East, skirtTop, GapSouth - .06f);
        Face(geometry, "skirting-east-north", Trim, East - skirt, carpet, GapNorth + .06f, East, skirtTop, inNorth - skirt);

        // The room's switch beside its door, copied onto the back room's east wall, 0.6 m north of the breakthrough's trim.
        state.Copies.Add(new CopyDefinition
        {
            Id = SwitchId, Template = Room + "ModularSwitch", Frame = Property,
            At = new LocalPoint(PropertyPivot + new Vector3(-6.347f, 0f, 1.2f), PropertyYaw),
            IndependentMesh = true, VisualOnly = false, Obstacle = false
        });
        // Two copies of the room's lamp on the one switch, on the room's centre line (z 84.16) at x -79.23 and -75.90, each
        // 1.66 m from the west or east wall, as the annex's two lamps hang about 1.6 m from its walls. The lamp's light only
        // reaches about 2.5 m to the side, so one lamp in the middle of the 6.65 m room leaves the west and east walls dark.
        // The ceiling is one plaster face under one sheet of paper, and the breakthrough's header lies in the east wall,
        // so neither lamp hangs on a seam. The copy stands 0.46 m east and 0.59 m south of its frame point. The room's lamp
        // hangs at its ceiling, 3.52; the back room's ceiling is at 3.30. Each sits 5 mm into the ceiling's paper, so its
        // top is not in the paper's face.
        foreach ((string id, float x) in new[] { ("backroom-lamp", -9.69f), ("backroom-lamp-2", -6.36f) })
        {
            var lamp = Placed(id, Room + "Round Ceiling Light", PropertyPivot + new Vector3(x, Ceiling - 3.52f - .005f, .75f), PropertyYaw);
            lamp.LightsOn = true;
            lamp.LightSwitch = "copy:" + SwitchId;
            state.Copies.Add(lamp);
        }

        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "motelroom", GridIndex = GridIndex, GridOrigin = GridOrigin };
        for (int x = TileXMin; x <= TileXMax; x++)
            for (int y = TileYMin; y <= TileYMax; y++)
                extension.Tiles.Add(new GridCoordinate(x, y));
        extension.Bounds.Add(BoundsOf(West, Floor - .3f, South, East, Ceiling, North));
        const float bottom = Floor + .05f, top = Ceiling - .05f;
        // The canal window splits the west wall into two surfaces, so nothing hangs over the glass.
        WallSurfaces.Add(extension, "backroom-wall-west", PropertySurfaceFace.Right, West, South + .05f, WindowSouth - .05f, bottom, top);
        WallSurfaces.Add(extension, "backroom-wall-west-north", PropertySurfaceFace.Right, West, WindowNorth + .05f, North - .05f, bottom, top);
        WallSurfaces.Add(extension, "backroom-wall-south", PropertySurfaceFace.Front, South, West + .05f, East - .05f, bottom, top);
        WallSurfaces.Add(extension, "backroom-wall-north", PropertySurfaceFace.Back, North, West + .05f, East - .05f, bottom, top);
        WallSurfaces.Add(extension, "backroom-wall-east-north", PropertySurfaceFace.Left, East, GapNorth + .25f, North - .05f, bottom, top);
        state.PropertyExtensions.Add(extension);
    }

    // From night 2 the crew walks on the platform and the floor joins the room's through the breakthrough. The volume
    // starts above the slope, which keeps the world's walking map; a carving block takes that map out where the slope
    // comes within reach of the beams. Through the breakthrough the volume ends 0.14 m past the room's inner wall face,
    // as at the annex.
    private static void Navigation(WorldStateDefinition state)
    {
        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        var carve = Kit.Boxes("backroom-carve");
        carve.Obstacle = true;
        Block(carve, "slope-carve", -76.3f, -1.5f, SouthOut, RoomWall, .25f, NorthOut);
        state.Copies.Add(carve);
        state.NavigationBounds = BoundsOf(WestOut - .2f, .4f, SouthOut - .2f, RoomInner + .14f, 2.5f, NorthOut + .2f);
        state.NavigationExistingFloor.Add(BoundsOf(RoomInner - .1f, Floor - .2f, GapSouth - .3f, -72.9f, Floor + .1f, GapNorth + .3f));
        state.NavigationProbes.Add(new Vector3(-75.0f, Floor, 83.2f));
        state.NavigationProbes.Add(new Vector3(-77.5f, Floor, 84.2f));
        state.NavigationProbes.Add(new Vector3(-80.2f, Floor, 86.0f));
        state.NavigationProbes.Add(new Vector3(-73.3f, Floor, 83.2f));
    }

    // The vanilla piece is 2.5 m long with a post at each end. A run that does not divide evenly ends in a piece laid
    // over the one before it, a few millimetres aside and higher, so neither the sides nor the undersides of the two
    // rails share a plane. Runs that meet at a corner leave
    // the shared post to one of them.
    private static void FenceRun(WorldStateDefinition state, CopyDefinition geometry, string id, bool alongX, float cross, float start, float end,
        float railY, bool startPost = true, bool endPost = true)
    {
        const float piece = 2.5f;
        int full = (int)((end - start + .001f) / piece);
        float rest = end - start - full * piece;
        bool overlaps = rest > .05f;
        int count = overlaps ? full + 1 : full;
        for (int i = 0; i < count; i++)
        {
            bool last = i == count - 1;
            float center = (last ? end - piece : start + i * piece) + piece * .5f;
            float side = cross + (last && overlaps ? .004f : 0f);
            float y = railY + (last && overlaps ? .004f : 0f);
            var target = alongX ? new Vector3(center, y, side) : new Vector3(side, y, center);
            var rail = Kit.Copy(id + "-rail-" + i, Fence, FencePivot, target, alongX ? 90 : 0);
            if (last && overlaps || i == 0 && !startPost) rail.Exclude.Add("FencePost");
            if (last ? !endPost : !(overlaps && i == count - 2 && rest >= 1f)) rail.Exclude.Add("FencePost.004");
            state.Copies.Add(rail);
        }
        // The rails are visual copies without colliders; an invisible wall keeps a jump from carrying over them.
        Block(geometry, id + "-guard",
            alongX ? start : cross - .07f, Floor, alongX ? cross - .07f : start,
            alongX ? end : cross + .07f, Floor + GuardHeight, alongX ? cross + .07f : end);
    }

    private static void Cut(WorldStateDefinition state, string id, string name, string? parent, Bounds area) =>
        state.Rules.Add(new ObjectRule { Id = id, Name = name, Parent = parent, Side = WorldSide.Main, Effect = ObjectEffect.Cut, Area = area });

    // A visual copy whose property pivot lands on at, turned to yaw in the world.
    private static CopyDefinition Placed(string id, string template, Vector3 at, float yaw) => new()
    {
        Id = id, Template = template, Frame = Property,
        At = new LocalPoint(at, yaw),
        IndependentMesh = true, VisualOnly = true, Obstacle = false
    };
}
