using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.Barn;

// The cellar under the barn, 17.5 m by 14 m, entered by a stair in the north aisle. The first night opens the floor and
// digs a shored pit at the stair's foot, where the end of a burnt church pew sticks out of the earth. The second digs the
// whole room out and lays its brick walls under a propped ceiling; a niche with old wax comes to light. The third pours
// the floor and clears the props.
//
// The barn's floor stays as it is but for the stair's opening. The slab under it reaches up into it, so neither the
// ground nor the slab's top shows. Boxes whose faces share a plane meet exactly, with a block 4 mm under the joint.
public static class BarnCellar
{
    public const string ExtensionId = "barn-cellar";
    public const string ShaftExtensionId = "barn-cellar-shaft";
    public const string OrderState = "order";
    public const string DigState = "dig";
    public const string WallsState = "walls";
    public const string CompleteState = "complete";
    public const string SwitchId = "cellar-switch";
    public static readonly Vector3 SwitchSpot = new(West, Floor + 1.30f, -5.90f);

    private const string Property = BarnGreenhouse.Property;
    private static SiteKit Kit => BarnGreenhouse.Kit;

    // These materials tile in world space, so two boxes of one material in one plane show no seam.
    // BarnCellarLook gives the earth its dug look.
    internal const string Earth = "dirt_material";
    private const string Concrete = "concrete_grey2", Brick = "brick warehouse", Charred = "wood light black";

    private const float BarnFloor = .1f;
    public const float Floor = -3f;
    private const float Ceiling = -.2f, SlabTop = .05f, WallTop = .04f, WallBottom = Floor - .1f, Thick = .3f, Under = .004f;
    public const float West = 183.20f, East = 200.70f, South = -18.10f, North = -4.10f;
    // The first night's pit reaches only this far.
    private const float PitEast = 190.70f, PitSouth = -10.10f;

    // The stair falls west from the aisle to the landing at the west wall, on whole tiles of the barn's grid. Its south
    // side is a wall between stair and room; from the landing the way turns south around that wall's end.
    private const float StairWest = 184.30f, StairEast = 188.20f, ShaftSouth = -5.40f, CoreSouth = -5.60f;
    private const int Risers = 16;
    private const float Riser = (BarnFloor - Floor) / Risers, Tread = (StairEast - StairWest) / (Risers - 1);
    private const float Curb = .1f, CurbTop = .22f, RailTop = 1.10f;
    // The slab's edge at the head of the stair.
    private const float HeadEdge = StairEast - .015f;

    private const float TileSize = .5f;
    private static readonly Vector3 GridOrigin = new(West + TileSize * .5f, Floor + .001f, South + TileSize * .5f);
    // Columns stand on whole tiles, two rows of three under the ceiling's beams.
    private static readonly int[] ColumnTilesX = { 8, 17, 26 }, ColumnTilesZ = { 9, 18 };
    private static float TileX(int x) => GridOrigin.x + x * TileSize;
    private static float TileZ(int y) => GridOrigin.z + y * TileSize;

    // The niche in the east wall.
    internal const float NicheSouth = -11.50f, NicheNorth = -10.50f, NicheBottom = -2.00f, NicheTop = -1.05f, NicheBack = East + .40f;

    // The barn's lamp that hangs over the aisle beside the stair; while it hangs there the shaft's tiles stay closed.
    private const string ShaftKeeper = Property + "/BarnBuilding/Interior/LightZone/LowerLights/Rustic Hanging Light (1)";

    // The shaft, its entry and the strip along the barn's north wall. The edges stay 5 cm off the grid's lines.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[] { BoundsOf(182.75f, BarnFloor, -5.45f, 189.15f, 2.3f, -3.55f) };

    internal static readonly Vector3 PitTable = new(188.9f, Floor, -7.3f), RoomTable = new(191.95f, Floor, -11.1f);

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the Barn cellar; inspect the MapExpansions validation errors.");
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var definition = new ExpansionDefinition
        {
            Id = BarnDefinition.CellarExpansionId, DisplayName = "Barn cellar", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(Order());
        definition.WorldStates.Add(Dig());
        definition.WorldStates.Add(Walls());
        definition.WorldStates.Add(Complete());
        return definition;
    }

    private static WorldStateDefinition Order()
    {
        var state = new WorldStateDefinition { Id = OrderState };
        Kit.Table(state, "cellar-order", new Vector3(186.2f, BarnFloor, -4.4f), 0f);
        Kit.Cone(state, "cellar-order-cone-west", new Vector3(183.3f, BarnFloor, -5.1f));
        Kit.Cone(state, "cellar-order-cone-east", new Vector3(188.9f, BarnFloor, -5.1f));
        return state;
    }

    private static WorldStateDefinition Dig()
    {
        var state = new WorldStateDefinition { Id = DigState };
        Opening(state);
        var g = Kit.Boxes("cellar-pit");
        Solid(g, "floor", Earth, West - Thick, Floor - .2f, PitSouth - Thick, PitEast + Thick, Floor, North + Thick);
        Solid(g, "wall-west", Earth, West - Thick, WallBottom, PitSouth - Thick, West, WallTop, North + Thick);
        Solid(g, "wall-east", Earth, PitEast, WallBottom, PitSouth - Thick, PitEast + Thick, WallTop, North + Thick);
        Solid(g, "wall-south", Earth, West - .02f, WallBottom, PitSouth - Thick, PitEast + .02f, WallTop, PitSouth);
        Solid(g, "wall-north-pit", Earth, StairEast, WallBottom, CoreSouth, PitEast + .02f, WallTop, CoreSouth + Thick);
        Shaft(g, Earth, finished: false);
        Slab(g, PitEast, PitSouth, StairEast + .3f);
        Stair(g, wood: true);
        Barrier(g, finished: false);
        Shoring(g);
        state.Copies.Add(g);
        Pew(state, "pew", new Vector3(PitEast - .30f, Floor + .95f, -9.05f), Quaternion.Euler(9f, 0f, 14f));
        Kit.Table(state, "cellar-pit-kit", PitTable, 90f);
        Kit.JerryCan(state, "cellar-pit-can", new Vector3(190.2f, Floor, -6.1f), 20f);
        Kit.Cinderblock(state, "cellar-pit-block-0", new Vector3(183.60f, Floor, -8.95f), 82f);
        Kit.Cinderblock(state, "cellar-pit-block-1", new Vector3(183.62f, Floor, -9.55f), 97f);
        Mound(state, "cellar-pit-spoil", new Vector3(184.75f, Floor, -9.62f), .62f, .34f, 421);
        Mound(state, "cellar-pit-spoil-pew", new Vector3(PitEast - .28f, Floor, -9.35f), .60f, .42f, 422);
        Lamp(state, 0, new Vector3(186.4f, Ceiling, -7.8f), null);
        Navigation(state, PitEast, PitSouth);
        return state;
    }

    private static WorldStateDefinition Walls()
    {
        var state = new WorldStateDefinition { Id = WallsState };
        Opening(state);
        var g = Kit.Boxes("cellar-room");
        Room(g, Earth);
        // The south wall is still going up: the earth stands bare behind its low end.
        const float course = .11f;
        Solid(g, "earth-south", Earth, West - .02f, WallBottom, South - Thick - .1f, East + .02f, WallTop, South - course + .01f);
        foreach (var (id, from, to, top) in new[] { ("high", West - .02f, 190.20f, WallTop), ("half", 190.20f, 194.70f, -1.35f), ("low", 194.70f, East + .02f, -2.20f) })
            Solid(g, "wall-south-" + id, Brick, from, WallBottom, South - course, to, top, South);
        Shaft(g, Concrete, finished: false);
        Slab(g, East, South, East + .02f);
        Stair(g, wood: true);
        Barrier(g, finished: false);
        Formwork(g);
        state.Copies.Add(g);
        Pew(state, "pew", new Vector3(East - .42f, Floor + .45f, -8.0f), Quaternion.Euler(0f, 90f, 0f));
        Kit.Table(state, "cellar-room-kit", RoomTable, 0f);
        Kit.Stock(state, "cellar-room-stock", new Vector3(186.0f, Floor, -9.7f), 8f, 8);
        Kit.JerryCan(state, "cellar-room-can", new Vector3(193.7f, Floor, -10.7f), 60f);
        for (int i = 0; i < 6; i++)
            Kit.Cinderblock(state, "cellar-room-block-" + i, new Vector3(195.3f + (i % 3) * .46f, Floor + i / 3 * .21f, -16.6f), 90f + i * 2f);
        Kit.Offcuts(state, "cellar-room-rubble", 193.0f, Floor, -17.3f, .45f, 431, Brick, Brick);
        Kit.Offcuts(state, "cellar-room-wood", 188.4f, Floor, -14.6f, .4f, 432);
        for (int i = 0; i < LampSpots.Length; i++) Lamp(state, i, LampSpots[i], null);
        Navigation(state, East, South);
        return state;
    }

    private static WorldStateDefinition Complete()
    {
        var state = new WorldStateDefinition { Id = CompleteState };
        Opening(state);
        var g = Kit.Boxes("cellar-room");
        Room(g, Concrete);
        Solid(g, "wall-south", Brick, West - .02f, WallBottom, South - Thick, East + .02f, WallTop, South);
        Shaft(g, Concrete, finished: true);
        Slab(g, East, South, East + .02f);
        Stair(g, wood: false);
        Barrier(g, finished: true);
        foreach (int z in ColumnTilesZ)
        {
            Solid(g, "beam-" + z, Concrete, West - .02f, Ceiling - .3f, TileZ(z) - .15f, East + .02f, Ceiling + .02f, TileZ(z) + .15f);
            foreach (int x in ColumnTilesX)
                Solid(g, "column-" + x + "-" + z, Concrete, TileX(x) - .2f, Floor - .05f, TileZ(z) - .2f, TileX(x) + .2f, Ceiling + .02f, TileZ(z) + .2f);
        }
        state.Copies.Add(g);

        // The barn's own switch on the west wall, beside the foot of the stair.
        var plate = Kit.Copy(SwitchId, Property + "/BarnBuilding/Interior/LightZone/LowerLights (1)/ModularSwitch",
            new Vector3(187.30f, 1.35f, -13.75f), SwitchSpot, 180f);
        plate.VisualOnly = false;
        state.Copies.Add(plate);
        for (int i = 0; i < LampSpots.Length; i++) Lamp(state, i, LampSpots[i], "copy:" + SwitchId);

        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "barn", GridIndex = 0, GridOrigin = GridOrigin };
        int columns = Mathf.RoundToInt((East - West) / TileSize), rows = Mathf.RoundToInt((North - South) / TileSize);
        for (int x = 0; x < columns; x++)
            for (int y = 0; y < rows; y++)
                if (Free(x, y)) extension.Tiles.Add(new GridCoordinate(x, y));
        extension.Bounds.Add(BoundsOf(West, Floor - .3f, South, East, Ceiling, North));
        const float low = Floor + .05f, high = Ceiling - .35f;
        WallSurfaces.Add(extension, "cellar-west", PropertySurfaceFace.Right, West, South + .05f, CoreSouth - .55f, low, high);
        WallSurfaces.Add(extension, "cellar-south", PropertySurfaceFace.Front, South, West + .05f, East - .05f, low, high);
        WallSurfaces.Add(extension, "cellar-north", PropertySurfaceFace.Back, North, StairEast + .05f, East - .05f, low, high);
        WallSurfaces.Add(extension, "cellar-stair", PropertySurfaceFace.Back, CoreSouth, StairWest + .05f, StairEast - .05f, low, high);
        WallSurfaces.Add(extension, "cellar-east-south", PropertySurfaceFace.Left, East, South + .05f, NicheSouth - .15f, low, high);
        WallSurfaces.Add(extension, "cellar-east-north", PropertySurfaceFace.Left, East, NicheNorth + .15f, North - .05f, low, high);
        state.PropertyExtensions.Add(extension);
        Navigation(state, East, South);
        return state;
    }

    // Every tile of the room but the stair's, those under the columns and those in the way off the landing.
    private static bool Free(int x, int y)
    {
        float west = West + x * TileSize, south = South + y * TileSize;
        if (west < StairEast - .01f && south > CoreSouth - .01f) return false;
        if (west < StairWest - .01f && south > CoreSouth - TileSize - .01f) return false;
        return !(ColumnTilesX.Contains(x) && ColumnTilesZ.Contains(y));
    }

    // The opening in the barn's floor and in the ground under it. Opened ground cells reach up to one cell past the area;
    // the slab and the walls cover them. The shaft's tiles and those before it stay closed for building.
    private static void Opening(WorldStateDefinition state)
    {
        state.Rules.Add(new ObjectRule
        {
            Id = "cellar-floor-opening", Name = "LowerFloor", Parent = "Interior", Side = WorldSide.Main, Effect = ObjectEffect.Cut,
            Area = BoundsOf(StairWest - .02f, -1f, ShaftSouth - .02f, StairEast, .5f, North + .02f)
        });
        state.Rules.Add(new ObjectRule
        {
            Id = "cellar-ground-opening", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.CutHoles,
            Area = BoundsOf(StairWest, -1f, ShaftSouth, StairEast, 1f, North)
        });
        var shaft = new PropertyExtensionDefinition { Id = ShaftExtensionId, PropertyCode = "barn", GridIndex = 0 };
        var closed = new PropertyFixtureDefinition { Id = "cellar-stair", Path = ShaftKeeper };
        for (int x = 3; x <= 12; x++)
            for (int y = 26; y <= 28; y++) closed.Tiles.Add(new GridCoordinate(x, y));
        // The lamp hangs half a metre south of the shaft's rows. A fixture's object has to hang over the box around its tiles.
        closed.Tiles.Add(new GridCoordinate(11, 25));
        shaft.Fixtures.Add(closed);
        state.PropertyExtensions.Add(shaft);
    }

    // The room's floor and its walls but the south one. The east wall holds the niche.
    private static void Room(CopyDefinition g, string floor)
    {
        Solid(g, "floor", floor, West - Thick, Floor - .2f, South - Thick, East + Thick, Floor, North + Thick);
        Solid(g, "wall-west", Brick, West - Thick, WallBottom, South - Thick, West, WallTop, North + Thick);
        Solid(g, "wall-north", Brick, StairEast, WallBottom, North, East + .02f, WallTop, North + Thick);
        Solid(g, "wall-east-low", Brick, East, WallBottom, South - Thick, East + Thick, NicheBottom, North + Thick);
        Solid(g, "wall-east-high", Brick, East, NicheTop, South - Thick, East + Thick, WallTop, North + Thick);
        foreach (var (id, from, to) in new[] { ("south", South - Thick, NicheSouth), ("north", NicheNorth, North + Thick) })
        {
            Solid(g, "wall-east-" + id, Brick, East, NicheBottom, from, East + Thick, NicheTop, to);
            float a = id == "south" ? from : from + Under, b = id == "south" ? to - Under : to;
            Face(g, "joint-niche-low-" + id, Brick, East + Under, NicheBottom - .1f, a, East + .2f, NicheBottom + .1f, b);
            Face(g, "joint-niche-high-" + id, Brick, East + Under, NicheTop - .1f, a, East + .2f, NicheTop + .1f, b);
        }
        // The niche's lining reaches behind the wall; its sill and its lintel stand out of it.
        const float lining = .06f;
        Solid(g, "niche-back", Concrete, NicheBack, NicheBottom - lining, NicheSouth - lining, NicheBack + .1f, NicheTop + lining, NicheNorth + lining);
        Solid(g, "niche-side-south", Concrete, East + Thick - .02f, NicheBottom - lining, NicheSouth - lining, NicheBack + .02f, NicheTop + lining, NicheSouth);
        Solid(g, "niche-side-north", Concrete, East + Thick - .02f, NicheBottom - lining, NicheNorth, NicheBack + .02f, NicheTop + lining, NicheNorth + lining);
        Solid(g, "niche-sill", Concrete, East - .035f, NicheBottom - .07f, NicheSouth - .08f, NicheBack + .02f, NicheBottom + .012f, NicheNorth + .08f);
        Solid(g, "niche-lintel", Concrete, East - .025f, NicheTop - .012f, NicheSouth - .12f, NicheBack + .02f, NicheTop + .13f, NicheNorth + .12f);
    }

    // The walls around the stair. The two along the flight run from the cellar's floor to the curb over the barn's floor;
    // until the last night the curb is a frame of timber on top of them.
    private static void Shaft(CopyDefinition g, string wall, bool finished)
    {
        float top = finished ? CurbTop : Ceiling + .01f;
        Solid(g, "shaft-north", wall, StairWest, WallBottom, North, StairEast, top, North + Curb);
        Solid(g, "shaft-north-landing", wall, West - .02f, WallBottom, North, StairWest, WallTop, North + Curb);
        Face(g, "joint-shaft-north", wall, StairWest - .1f, WallBottom + Under, North + Under, StairWest + .1f, Ceiling + .02f, North + Curb - .01f);
        Solid(g, "shaft-north-back", wall, West - .02f, WallBottom, North + Curb - .01f, StairEast + .1f, WallTop - .01f, North + Thick);

        Solid(g, "shaft-south", wall, StairWest, WallBottom, ShaftSouth - Curb, StairEast, top, ShaftSouth);
        Solid(g, "shaft-south-room", wall, StairWest, WallBottom, CoreSouth, StairEast, Ceiling + .02f, ShaftSouth - Curb);
        Face(g, "joint-shaft-south", wall, StairWest + Under, WallBottom + Under, ShaftSouth - Curb - .04f, StairEast - Under, Ceiling + .01f, ShaftSouth - Curb + .04f);
        if (finished)
        {
            // The curb over the landing is the slab's edge as well. Its corners meet the other two in one plane.
            Solid(g, "curb-west", Concrete, StairWest - Curb, Ceiling, ShaftSouth - Curb, StairWest, CurbTop, North + Curb);
            Face(g, "joint-curb-under", Concrete, StairWest - Curb - .1f, Ceiling + Under, ShaftSouth - Curb + Under, StairWest - Under, SlabTop - .02f, North + Curb - Under);
            foreach (var (id, z0, z1) in new[] { ("south", ShaftSouth - Curb, ShaftSouth), ("north", North, North + Curb) })
                Face(g, "joint-curb-" + id, Concrete, StairWest - .05f, Ceiling + .02f, z0 + Under, StairWest + .05f, CurbTop - Under, z1 - Under);
            return;
        }
        const float proud = .012f;
        Solid(g, "curb-south", Timber, StairWest - .02f, Ceiling - .03f, ShaftSouth - Curb, StairEast + .006f, CurbTop - .006f, ShaftSouth + proud);
        Solid(g, "curb-north", Timber, StairWest - .02f, Ceiling - .03f, North - proud, StairEast + .006f, CurbTop - .006f, North + Curb);
        Solid(g, "curb-west", Timber, StairWest - Curb, Ceiling - .04f, ShaftSouth - Curb - .006f, StairWest + proud, CurbTop, North + Curb + .006f);
    }

    // The slab under the barn's floor, around the opening. headEast: how far the strip behind the stair's head reaches.
    private static void Slab(CopyDefinition g, float east, float south, float headEast)
    {
        float edge = ShaftSouth - Curb;
        Solid(g, "slab", Concrete, West - .02f, Ceiling, south - .02f, east + .02f, SlabTop, edge);
        Solid(g, "slab-landing", Concrete, West - .02f, Ceiling, edge, StairWest - Curb, SlabTop, North + .02f);
        Solid(g, "slab-head", Concrete, HeadEdge, Ceiling, edge, headEast, SlabTop, North + .02f);
        Face(g, "joint-slab-landing", Concrete, West - .02f, Ceiling + Under, edge - .1f, StairWest - Curb - Under, SlabTop - .02f, edge + .1f);
        Face(g, "joint-slab-head", Concrete, StairEast + Under, Ceiling + Under, edge - .1f, headEast, SlabTop - .02f, edge + .1f);
    }

    // Every step stands on the cellar's floor. The wooden one is boards on hidden blocks.
    private static void Stair(CopyDefinition g, bool wood)
    {
        const float into = .02f, board = .045f;
        for (int k = 1; k < Risers; k++)
        {
            float east = StairEast - (k - 1) * Tread, west = east - Tread, top = BarnFloor - k * Riser;
            if (!wood)
            {
                Solid(g, "step-" + k, Concrete, west, WallBottom, ShaftSouth - into, east, top, North + into);
                continue;
            }
            Block(g, "step-" + k, west, WallBottom, ShaftSouth - into, east, top, North + into);
            // Tread boards lap over the riser below them by 2.5 cm.
            Face(g, "tread-" + k, Boards, west - .025f, top - board, ShaftSouth - into, east + .01f, top, North + into);
            Face(g, "riser-" + k, Timber, west + .004f, top - Riser - .01f, ShaftSouth - into, west + .02f, top - board + .01f, North + into);
        }
        // The first riser and the edge of the barn's floor over it.
        Face(g, "stair-head", wood ? Timber : Concrete, HeadEdge - .006f, BarnFloor - Riser - .02f, ShaftSouth - into, StairEast + .1f, BarnFloor - .012f, North + into * .5f);
        if (wood) Face(g, "stair-nosing", Boards, HeadEdge - .035f, BarnFloor - .03f, ShaftSouth - .006f, StairEast + .13f, BarnFloor + .022f, North + .006f);
        else Face(g, "stair-nosing", Timber, HeadEdge - .02f, BarnFloor - .04f, ShaftSouth - .006f, StairEast + .12f, BarnFloor + .012f, North + .006f);
    }

    // Posts and rails on the curb. While the crew works there is one board between rough posts.
    private static void Barrier(CopyDefinition g, bool finished)
    {
        const float half = .045f, foot = CurbTop - .02f;
        float south = ShaftSouth - Curb * .5f, north = North + Curb * .5f, west = StairWest - Curb * .5f, end = StairEast - .055f;
        float postTop = finished ? RailTop - .03f : RailTop;
        foreach (var (side, z) in new[] { ("south", south), ("north", north) })
        {
            foreach (var (id, x) in new[] { ("corner", west), ("middle", (west + end) * .5f), ("end", end) })
                Face(g, "rail-post-" + side + "-" + id, Timber, x - half, foot, z - half, x + half, postTop, z + half);
            if (finished)
            {
                Face(g, "rail-top-" + side, Timber, west - .055f, RailTop - .045f, z - .055f, end + .055f, RailTop, z + .055f);
                foreach (var (id, y) in new[] { ("low", .44f), ("high", .74f) })
                    Face(g, "rail-" + id + "-" + side, Timber, west, y, z - .018f, end, y + .09f, z + .018f);
            }
            else Face(g, "rail-board-" + side, Boards, west, .88f, z - .012f, end, 1.02f, z + .012f);
            Block(g, "rail-block-" + side, west - half, foot, z - half, end + half, RailTop, z + half);
        }
        if (finished)
        {
            Face(g, "rail-top-west", Timber, west - .048f, RailTop - .051f, south, west + .048f, RailTop - .006f, north);
            foreach (var (id, y) in new[] { ("low", .44f), ("high", .74f) })
                Face(g, "rail-" + id + "-west", Timber, west - .018f, y, south, west + .018f, y + .09f, north);
        }
        else Face(g, "rail-board-west", Boards, west - .012f, .88f, south, west + .012f, 1.02f, north);
        Block(g, "rail-block-west", west - half, foot, south, west + half, RailTop, north);
    }

    // Posts, headers and boards that hold the pit's earth. The miners' stretches of the south and the west wall stay bare.
    private static void Shoring(CopyDefinition g)
    {
        const float post = .07f, head = .16f;
        void AlongX(string id, float z, float inward, float from, float to, float[] posts, bool boards)
        {
            float a = z - .05f * inward, b = z + .09f * inward;
            foreach (float x in posts)
            {
                Face(g, id + "-post-" + x, Timber, x - post, Floor - .05f, a, x + post, Ceiling + .01f, b);
                Block(g, id + "-post-block-" + x, x - post, Floor, a, x + post, Ceiling, b);
            }
            Face(g, id + "-head", Timber, from, Ceiling - head, z - .05f * inward, to, Ceiling + .012f, z + .11f * inward);
            if (!boards) return;
            for (int i = 0; i < 6; i++)
                Face(g, id + "-board-" + i, Boards, posts[0], Floor + .12f + i * .27f, z - .02f * inward, posts[^1], Floor + .34f + i * .27f, z + .03f * inward);
        }
        void AlongZ(string id, float x, float inward, float from, float to, float[] posts, bool boards)
        {
            float a = x - .05f * inward, b = x + .09f * inward;
            foreach (float z in posts)
            {
                Face(g, id + "-post-" + z, Timber, a, Floor - .05f, z - post, b, Ceiling + .01f, z + post);
                Block(g, id + "-post-block-" + z, a, Floor, z - post, b, Ceiling, z + post);
            }
            Face(g, id + "-head", Timber, x - .05f * inward, Ceiling - head + .012f, from, x + .11f * inward, Ceiling + .012f, to);
            if (!boards) return;
            for (int i = 0; i < 6; i++)
                Face(g, id + "-board-" + i, Boards, x - .02f * inward, Floor + .12f + i * .27f, posts[0], x + .03f * inward, Floor + .34f + i * .27f, posts[^1]);
        }
        AlongX("shore-south", PitSouth, 1f, West - .02f, PitEast + .02f, new[] { West + .12f, 185.75f, 188.2f, PitEast - .12f }, false);
        AlongX("shore-north", CoreSouth, -1f, StairEast - .1f, PitEast + .02f, new[] { StairEast + .15f, PitEast - .12f }, true);
        AlongZ("shore-west", West, 1f, PitSouth - .02f, CoreSouth - .3f, new[] { -9.0f, -6.0f }, false);
        AlongZ("shore-east", PitEast, -1f, PitSouth - .02f, CoreSouth + .02f, new[] { -8.0f, CoreSouth - .15f }, true);
        // One header across the pit's middle carries the slab.
        Face(g, "shore-cross", Timber, 187.0f, Ceiling - .2f, PitSouth - .02f, 187.16f, Ceiling + .014f, CoreSouth + .02f);
    }

    private static readonly float[] PropsX = { 184.7f, 187.0f, 189.5f, 194.4f, 196.9f, 199.4f };
    private static readonly (float From, float To)[] Bays = { (South, -13.53f), (-13.17f, -9.03f), (-8.67f, CoreSouth) };

    // Boards under the wet ceiling, on joists and props, and around the columns and beams.
    private static void Formwork(CopyDefinition g)
    {
        for (int b = 0; b < Bays.Length; b++)
        {
            var (from, to) = Bays[b];
            Face(g, "form-sheet-" + b, Boards, West - .01f, Ceiling - .025f, from - .01f, East + .01f, Ceiling + .01f, to + (b == 2 ? 0f : .01f));
            float middle = (from + to) * .5f;
            foreach (float x in PropsX)
            {
                // The joists end 6 mm behind the boards' edge, so that no end shares its plane.
                Face(g, "form-joist-" + b + "-" + x, Timber, x - .05f, Ceiling - .13f, from - .004f, x + .05f, Ceiling - .015f, to + (b == 2 && x < StairEast ? .01f : b == 2 ? North - CoreSouth + .01f : .01f));
                Face(g, "form-prop-" + b + "-" + x, Timber, x - .06f, Floor - .05f, middle - .06f, x + .06f, Ceiling - .12f, middle + .06f);
                Face(g, "form-foot-" + b + "-" + x, Boards, x - .14f, Floor - .01f, middle - .14f, x + .14f, Floor + .035f, middle + .14f);
                Block(g, "form-prop-block-" + b + "-" + x, x - .06f, Floor, middle - .06f, x + .06f, Ceiling, middle + .06f);
            }
        }
        Face(g, "form-sheet-head", Boards, StairEast + .01f, Ceiling - .025f, CoreSouth, East + .01f, Ceiling + .01f, North + .01f);
        foreach (int z in ColumnTilesZ)
        {
            float at = TileZ(z);
            Solid(g, "form-beam-" + z, Boards, West - .01f, Ceiling - .33f, at - .18f, East + .01f, Ceiling + .012f, at + .18f);
            foreach (int x in ColumnTilesX)
            {
                float cx = TileX(x);
                Solid(g, "form-column-" + x + "-" + z, Boards, cx - .23f, Floor - .05f, at - .23f, cx + .23f, Ceiling - .31f, at + .23f);
                foreach (float y in new[] { .35f, 1.15f, 1.95f })
                    Face(g, "form-band-" + x + "-" + z + "-" + y, Timber, cx - .27f, Floor + y, at - .27f, cx + .27f, Floor + y + .08f, at + .27f);
            }
        }
    }

    // Under the ceiling between the beams, away from the props.
    private static readonly Vector3[] LampSpots =
    {
        new(186.0f, Ceiling, -15.8f), new(191.95f, Ceiling, -15.8f), new(197.9f, Ceiling, -15.8f),
        new(186.0f, Ceiling, -11.1f), new(191.95f, Ceiling, -12.2f), new(197.9f, Ceiling, -11.1f),
        new(191.95f, Ceiling, -6.6f), new(197.9f, Ceiling, -6.6f)
    };

    private static void Lamp(WorldStateDefinition state, int index, Vector3 at, string? lightSwitch)
    {
        var lamp = Kit.Copy("cellar-lamp-" + index, Property + "/BarnBuilding/Interior/LightZone/LowerLights (1)/Rustic Hanging Light (2)",
            new Vector3(194.2f, 3.98f, -16.05f), at + new Vector3(0f, .005f, 0f), 0f, .75f);
        lamp.LightsOn = true;
        if (lightSwitch != null) lamp.LightSwitch = lightSwitch;
        state.Copies.Add(lamp);
    }

    // The end of a church pew burnt black, 1.5 m of it, turned about the middle of its seat. Its length runs along x.
    private static void Pew(WorldStateDefinition state, string id, Vector3 seat, Quaternion turn)
    {
        var pew = BarnGreenhouse.TurnedAbout(id, seat, turn);
        const float half = .75f;
        float x = seat.x, y = seat.y, z = seat.z;
        Face(pew, "seat", Charred, x - half, y - .02f, z - .20f, x + half, y + .02f, z + .20f);
        Face(pew, "back", Charred, x - half, y + .10f, z + .17f, x + half - .04f, y + .50f, z + .20f);
        Face(pew, "back-rail", Charred, x - half - .01f, y + .49f, z + .155f, x + half, y + .55f, z + .225f);
        Face(pew, "front-rail", Charred, x - half, y - .10f, z - .19f, x + half, y - .015f, z - .165f);
        // The end panel: a broad foot, a narrower waist and a shoulder over the seat.
        Face(pew, "end-foot", Charred, x - half - .035f, y - .44f, z - .23f, x - half + .01f, y - .36f, z + .25f);
        Face(pew, "end-panel", Charred, x - half - .025f, y - .37f, z - .20f, x - half + .005f, y + .16f, z + .23f);
        Face(pew, "end-shoulder", Charred, x - half - .020f, y + .15f, z - .06f, x - half + .013f, y + .50f, z + .23f);
        Face(pew, "end-cap", Charred, x - half - .04f, y + .49f, z - .09f, x - half + .018f, y + .56f, z + .255f);
        Face(pew, "leg", Charred, x + half - .30f, y - .43f, z - .17f, x + half - .26f, y - .015f, z + .19f);
        state.Copies.Add(pew);
    }

    // A mound of dug earth: tilted blocks sunk into the floor, the biggest in the middle, and clods around its foot.
    private static void Mound(WorldStateDefinition state, string id, Vector3 foot, float radius, float height, int seed)
    {
        var random = new System.Random(seed);
        float Between(float from, float to) => from + (float)random.NextDouble() * (to - from);
        void Lump(int index, float angle, float distance, float half, float top, float tilt)
        {
            var at = foot + new Vector3(Mathf.Cos(angle) * distance, top - half, Mathf.Sin(angle) * distance);
            var lump = BarnGreenhouse.TurnedAbout(id + "-" + index, at, Quaternion.Euler(Between(-tilt, tilt), Between(0f, 90f), Between(-tilt, tilt)));
            float x = half * Between(.9f, 1.25f), z = half * Between(.9f, 1.25f);
            Face(lump, "lump", Earth, at.x - x, at.y - half, at.z - z, at.x + x, at.y + half, at.z + z);
            state.Copies.Add(lump);
        }
        Lump(0, 0f, 0f, radius * .42f, height * .92f, 16f);
        const int around = 7, clods = 7;
        for (int i = 0; i < around; i++)
            Lump(1 + i, (i + Between(-.2f, .2f)) * Mathf.PI * 2f / around, radius * Between(.42f, .56f), radius * Between(.27f, .34f), height * Between(.42f, .62f), 26f);
        for (int i = 0; i < clods; i++)
            Lump(1 + around + i, Between(0f, Mathf.PI * 2f), radius * Between(.88f, 1.1f), Between(.035f, .065f), Between(.035f, .06f), 30f);
    }

    // The barn's floor keeps the game's walking map, apart from the strip before the stair's head, which joins the new map
    // on the steps to it, and the patch west of the shaft. An obstacle over head height takes the old map off the shaft:
    // it carves every surface with less than an agent's height under it, and all steps lie deeper. Unity widens it by the
    // agent's radius. The volume ends at the shaft's north curb; the strip along the barn's wall stays the game's.
    private static void Navigation(WorldStateDefinition state, float east, float south)
    {
        const float radius = .3f, over = BarnFloor + 1.9f - .02f;
        var carve = Kit.Boxes("cellar-carve");
        carve.Obstacle = true;
        // Two specks of glass give the obstacle its size.
        const float speck = .004f;
        float x0 = StairWest - Curb + radius, x1 = StairEast - .35f - radius, z0 = ShaftSouth - Curb + radius, z1 = North + Curb - radius;
        Face(carve, "low", "window_glass_material", x0, over, z0, x0 + speck, over + speck, z0 + speck);
        Face(carve, "high", "window_glass_material", x1 - speck, over + .4f, z1 - speck, x1, over + .4f + speck, z1);
        state.Copies.Add(carve);

        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        state.NavigationBounds = BoundsOf(West - .3f, Floor - .2f, south - .3f, east + .3f, .9f, North + .15f);
        state.NavigationExistingFloor.Add(BoundsOf(182.5f, BarnFloor, -18.5f, 201.3f, .9f, ShaftSouth - Curb));
        state.NavigationExistingFloor.Add(BoundsOf(StairEast + .8f, BarnFloor, ShaftSouth - Curb, 201.3f, .9f, -3.5f));
        float middle = (ShaftSouth + North) * .5f, landing = (West + StairWest) * .5f;
        state.NavigationProbes.Add(new Vector3(StairEast + .5f, BarnFloor, middle));
        state.NavigationProbes.Add(new Vector3(StairEast - 2.5f * Tread, BarnFloor - 3f * Riser, middle));
        state.NavigationProbes.Add(new Vector3(landing, Floor, middle));
        state.NavigationProbes.Add(new Vector3(landing, Floor, CoreSouth - .6f));
        // In the pit the crew's table and its can close the corner east of the stair.
        state.NavigationProbes.Add(south > South ? new Vector3(187.2f, Floor, -8.8f) : new Vector3(east - .6f, Floor, CoreSouth - .6f));
        state.NavigationProbes.Add(new Vector3(West + 1.6f, Floor, south + .8f));
        if (south > South) return;
        state.NavigationProbes.Add(new Vector3(east - .7f, Floor, South + .7f));
        state.NavigationProbes.Add(new Vector3(east - .7f, Floor, North - .7f));
    }
}
