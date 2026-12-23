using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.Barn;

// The cellar under the barn, 17.5 m by 14 m, entered by a stair under the one to the hayloft. The first night opens the
// floor and digs a shored pit at the stair's foot, where the end of a burnt church pew sticks out of the earth. The second
// digs the whole room out and lays its brick walls under a propped ceiling; an altar niche comes to light. The third pours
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
    public static readonly Vector3 SwitchSpot = new(East, Floor + 1.30f, -7.25f);

    private const string Property = BarnGreenhouse.Property;
    private static SiteKit Kit => BarnGreenhouse.Kit;

    // These materials tile in world space, so two boxes of one material in one plane show no seam.
    // BarnCellarLook gives the earth its dug look.
    internal const string Earth = "dirt_material";
    private const string Concrete = "concrete_grey2", Brick = "brick warehouse";

    private const float BarnFloor = .1f;
    public const float Floor = -3f;
    private const float Ceiling = -.2f, SlabTop = .05f, WallTop = .04f, WallBottom = Floor - .1f, Thick = .3f, Under = .004f;
    public const float West = 183.20f, East = 200.70f, South = -18.10f, North = -4.10f;
    // The stair lies along the east wall under the stair to the hayloft and falls north, as that one does. Its parts are
    // given along the flight: u runs from the landing's end up to the head and on, v from the east wall into the room (< 0).
    // Side is the flight's edge, Core the room's face of the wall between stair and room.
    private const float LandingEnd = -7.60f, Foot = 1.1f, Head = 5.0f, Side = -1.3f, Core = -1.5f;
    // The first night's pit in the same measures.
    private const float PitLong = 7.5f, PitDeep = -6.0f;
    private const int Risers = 16;
    private const float Riser = (BarnFloor - Floor) / Risers, Tread = (Head - Foot) / (Risers - 1);
    private const float Curb = .1f, CurbTop = .22f, RailTop = 1.10f;
    // The slab's edge at the head of the stair.
    private const float HeadEdge = Head - .015f;
    private const float CoreFace = East + Core, HeadZ = LandingEnd - Head, FootZ = LandingEnd - Foot;

    private static Vector3 Along(float u, float v, float y = Floor) => new(East + v, y, LandingEnd - u);
    private static void FlightSolid(CopyDefinition g, string id, string material, float u0, float y0, float v0, float u1, float y1, float v1) =>
        Solid(g, id, material, East + v0, y0, LandingEnd - u0, East + v1, y1, LandingEnd - u1);
    private static void FlightFace(CopyDefinition g, string id, string material, float u0, float y0, float v0, float u1, float y1, float v1) =>
        Face(g, id, material, East + v0, y0, LandingEnd - u0, East + v1, y1, LandingEnd - u1);
    private static void FlightBlock(CopyDefinition g, string id, float u0, float y0, float v0, float u1, float y1, float v1) =>
        Block(g, id, East + v0, y0, LandingEnd - u0, East + v1, y1, LandingEnd - u1);

    private const float TileSize = .5f;
    private static readonly Vector3 GridOrigin = new(West + TileSize * .5f, Floor + .001f, South + TileSize * .5f);
    // Columns stand on whole tiles, two rows of three under the ceiling's beams.
    private static readonly int[] ColumnTilesX = { 8, 17, 26 }, ColumnTilesZ = { 9, 19 };
    private static float TileX(int x) => GridOrigin.x + x * TileSize;
    private static float TileZ(int y) => GridOrigin.z + y * TileSize;

    // The altar niche in the west wall: the middle of its sill's top edge in the wall's face, turned to the room. In its
    // own measures x runs south, y up and z into the room, as in the model "shrine".
    internal static readonly Vector3 Niche = new(West, -2.00f, -11.00f);
    internal static readonly Quaternion NicheTurn = Quaternion.Euler(0f, 90f, 0f);
    internal static Vector3 InNiche(float x, float y, float z) => Niche + NicheTurn * new Vector3(x, y, z);

    // The church pew of each night: the middle of its seat. In the pit its broken end sticks in the earth.
    internal static readonly Vector3 PitPew = Along(PitLong - .30f, -4.95f, Floor + .95f), RoomPew = new(West + .42f, Floor + .443f, -7.9f);
    internal static readonly Quaternion PitPewTurn = Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(9f, 0f, 14f), RoomPewTurn = Quaternion.Euler(0f, 270f, 0f);

    // The stringer of the loft's stair, which hangs over the shaft; while it stands the tiles before the head stay closed.
    private const string ShaftKeeper = Property + "/BarnBuilding/Interior/StairEdge";

    // The shaft and the way onto its head. The edges stay 5 cm off the grid's lines.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[] { BoundsOf(199.15f, BarnFloor, -14.05f, 201.2f, 2.3f, -8.15f) };

    internal static readonly Vector3 OrderTable = new(200.5f, BarnFloor, -13.35f), PitTable = Along(5.7f, -3.2f), RoomTable = new(191.95f, Floor, -11.1f);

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
        Kit.Table(state, "cellar-order", OrderTable, 90f);
        Kit.Cone(state, "cellar-order-cone-west", new Vector3(199.75f, BarnFloor, -11.95f));
        Kit.Cone(state, "cellar-order-cone-east", new Vector3(200.35f, BarnFloor, -10.75f));
        return state;
    }

    private static WorldStateDefinition Dig()
    {
        var state = new WorldStateDefinition { Id = DigState };
        Opening(state);
        var g = Kit.Boxes("cellar-pit");
        FlightSolid(g, "floor", Earth, -Thick, Floor - .2f, PitDeep - Thick, PitLong + Thick, Floor, Thick);
        FlightSolid(g, "wall-north", Earth, -Thick, WallBottom, PitDeep - Thick, 0f, WallTop, Thick);
        FlightSolid(g, "wall-south", Earth, PitLong, WallBottom, PitDeep - Thick, PitLong + Thick, WallTop, Thick);
        FlightSolid(g, "wall-west", Earth, -.02f, WallBottom, PitDeep - Thick, PitLong + .02f, WallTop, PitDeep);
        FlightSolid(g, "wall-head", Earth, Head, WallBottom, Core, PitLong + .02f, WallTop, Core + Thick);
        Shaft(g, Earth, finished: false);
        Slab(g, pit: true);
        Stair(g, wood: true);
        Barrier(g, finished: false);
        Shoring(g);
        state.Copies.Add(g);
        Kit.Table(state, "cellar-pit-kit", PitTable, 180f);
        Kit.JerryCan(state, "cellar-pit-can", Along(7.0f, -2.0f), 110f);
        Kit.Cinderblock(state, "cellar-pit-block-0", Along(.40f, -4.85f), 172f);
        Kit.Cinderblock(state, "cellar-pit-block-1", Along(.42f, -5.45f), 187f);
        Mound(state, "cellar-pit-spoil", Along(1.55f, -5.52f), .62f, .34f, 421);
        Mound(state, "cellar-pit-spoil-pew", Along(PitLong - .28f, -5.25f), .60f, .42f, 422);
        Lamp(state, 0, Along(3.2f, -3.7f, Ceiling), null);
        Navigation(state, pit: true);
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
        Slab(g, pit: false);
        Stair(g, wood: true);
        // From the room one looks at the back of the wooden flight.
        FlightFace(g, "stair-back", Boards, Head - .04f, WallBottom, Side - .02f, Head - .004f, BarnFloor - Riser - .01f, .02f);
        Barrier(g, finished: false);
        Formwork(g);
        // The pew's own model comes with BarnCellarFinds; it cannot be walked through.
        Block(g, "pew-block", RoomPew.x - .24f, Floor, RoomPew.z - .78f, RoomPew.x + .22f, Floor + .5f, RoomPew.z + .62f);
        state.Copies.Add(g);
        Kit.Table(state, "cellar-room-kit", RoomTable, 0f);
        Kit.Stock(state, "cellar-room-stock", new Vector3(187.0f, Floor, -9.7f), 8f, 8);
        Kit.JerryCan(state, "cellar-room-can", new Vector3(193.7f, Floor, -10.7f), 60f);
        for (int i = 0; i < 6; i++)
            Kit.Cinderblock(state, "cellar-room-block-" + i, new Vector3(195.3f + (i % 3) * .46f, Floor + i / 3 * .21f, -16.6f), 90f + i * 2f);
        Kit.Offcuts(state, "cellar-room-rubble", 193.0f, Floor, -17.3f, .45f, 431, Brick, Brick);
        Kit.Offcuts(state, "cellar-room-wood", 188.4f, Floor, -14.6f, .4f, 432);
        for (int i = 0; i < LampSpots.Length; i++) Lamp(state, i, LampSpots[i], null);
        Navigation(state, pit: false);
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
        Slab(g, pit: false);
        Stair(g, wood: false);
        Barrier(g, finished: true);
        foreach (int z in ColumnTilesZ)
        {
            Solid(g, "beam-" + z, Concrete, West - .02f, Ceiling - .3f, TileZ(z) - .22f, East + .02f, Ceiling + .02f, TileZ(z) + .22f);
            foreach (int x in ColumnTilesX)
                Solid(g, "column-" + x + "-" + z, Concrete, TileX(x) - .2f, Floor - .05f, TileZ(z) - .2f, TileX(x) + .2f, Ceiling + .02f, TileZ(z) + .2f);
        }
        state.Copies.Add(g);

        // The barn's own switch on the east wall, beside the landing.
        var plate = Kit.Copy(SwitchId, Property + "/BarnBuilding/Interior/LightZone/LowerLights (1)/ModularSwitch",
            new Vector3(187.30f, 1.35f, -13.75f), SwitchSpot, 0f);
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
        const float shrine = .75f;
        WallSurfaces.Add(extension, "cellar-west-south", PropertySurfaceFace.Right, West, South + .05f, Niche.z - shrine, low, high);
        WallSurfaces.Add(extension, "cellar-west-north", PropertySurfaceFace.Right, West, Niche.z + shrine, North - .05f, low, high);
        WallSurfaces.Add(extension, "cellar-south", PropertySurfaceFace.Front, South, West + .05f, East - .05f, low, high);
        WallSurfaces.Add(extension, "cellar-north", PropertySurfaceFace.Back, North, West + .05f, East - .05f, low, high);
        WallSurfaces.Add(extension, "cellar-stair", PropertySurfaceFace.Left, CoreFace, HeadZ + .05f, FootZ - .05f, low, high);
        WallSurfaces.Add(extension, "cellar-east-south", PropertySurfaceFace.Left, East, South + .05f, HeadZ - .05f, low, high);
        WallSurfaces.Add(extension, "cellar-east-north", PropertySurfaceFace.Left, East, SwitchSpot.z + .30f, North - .05f, low, high);
        state.PropertyExtensions.Add(extension);
        Navigation(state, pit: false);
        return state;
    }

    // Every tile of the room but the stair's, those under the columns and those in the ways off the landing, west and north.
    private static bool Free(int x, int y)
    {
        float west = West + x * TileSize, south = South + y * TileSize;
        bool stair = west > CoreFace - .01f, before = west > CoreFace - TileSize - .01f;
        if (stair && south > HeadZ - .01f && south < LandingEnd + TileSize - .01f) return false;
        if (before && south > FootZ + .09f && south < LandingEnd + TileSize - .01f) return false;
        return !(ColumnTilesX.Contains(x) && ColumnTilesZ.Contains(y));
    }

    // The opening in the barn's floor and in the ground under it. A ground cell opens when its middle lies in the area, so the
    // area reaches under the slab, or a strip of grass would be left inside the shaft. The tiles before the stair's head stay closed for building.
    private static void Opening(WorldStateDefinition state)
    {
        state.Rules.Add(new ObjectRule
        {
            Id = "cellar-floor-opening", Name = "LowerFloor", Parent = "Interior", Side = WorldSide.Main, Effect = ObjectEffect.Cut,
            Area = BoundsOf(East + Side - .02f, -1f, HeadZ, East + .02f, .5f, FootZ + .02f)
        });
        state.Rules.Add(new ObjectRule
        {
            Id = "cellar-ground-opening", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.CutHoles,
            Area = BoundsOf(East + Side - .35f, -1f, HeadZ - .35f, East, 1f, FootZ + .30f)
        });
        var shaft = new PropertyExtensionDefinition { Id = ShaftExtensionId, PropertyCode = "barn", GridIndex = 0 };
        var closed = new PropertyFixtureDefinition { Id = "cellar-stair", Path = ShaftKeeper };
        for (int x = 33; x <= 36; x++)
            for (int y = 9; y <= 11; y++) closed.Tiles.Add(new GridCoordinate(x, y));
        // The stringer's middle lies north of these rows, where the barn's grid has no tiles. A fixture's object has to
        // hang over the box around its tiles, so the box takes in one cell there.
        closed.Tiles.Add(new GridCoordinate(35, 14));
        shaft.Fixtures.Add(closed);
        state.PropertyExtensions.Add(shaft);
    }

    // The room's floor and its walls but the south one. The west wall holds the niche; the shaft interrupts the east one.
    private static void Room(CopyDefinition g, string floor)
    {
        Solid(g, "floor", floor, West - Thick, Floor - .2f, South - Thick, East + Thick, Floor, North + Thick);
        Solid(g, "wall-north", Brick, West - .02f, WallBottom, North, East + .02f, WallTop, North + Thick);
        Solid(g, "wall-east-south", Brick, East, WallBottom, South - Thick, East + Thick, WallTop, HeadZ);
        Solid(g, "wall-east-north", Brick, East, WallBottom, LandingEnd, East + Thick, WallTop, North + Thick);
        // The hole for the niche narrows once towards the top, so that its corners stay behind the stones of the arch.
        const float wide = .50f, narrow = .345f, back = West - Thick;
        float low = Niche.y - .05f, waist = Niche.y + .74f, top = Niche.y + .92f, south = South - Thick, north = North + Thick;
        Solid(g, "wall-west-low", Brick, back, WallBottom, south, West, low, north);
        Solid(g, "wall-west-high", Brick, back, top, south, West, WallTop, north);
        foreach (var (id, half, y0, y1) in new[] { ("mid", wide, low, waist), ("arch", narrow, waist, top) })
        {
            Solid(g, "wall-west-" + id + "-south", Brick, back, y0, south, West, y1, Niche.z - half);
            Solid(g, "wall-west-" + id + "-north", Brick, back, y0, Niche.z + half, West, y1, north);
        }
        foreach (var (id, half, y) in new[] { ("low", wide, low), ("waist", wide, waist), ("top", narrow, top) })
        {
            Face(g, "joint-niche-" + id + "-south", Brick, West - .2f, y - .04f, south, West - Under, y + .04f, Niche.z - half - Under);
            Face(g, "joint-niche-" + id + "-north", Brick, West - .2f, y - .04f, Niche.z + half + Under, West - Under, y + .04f, north);
        }
        // The niche itself is the model "shrine" (BarnCellarFinds); these keep hands and bottles out of the wall.
        Block(g, "niche-back", West - .60f, Niche.y - .2f, Niche.z - .7f, West - .30f, Niche.y + 1.1f, Niche.z + .7f);
        Block(g, "niche-sill", back, Niche.y - .1f, Niche.z - .67f, West + .115f, Niche.y, Niche.z + .67f);
    }

    // The walls around the stair. The two along the flight run from the cellar's floor to the curb over the barn's floor;
    // until the last night the curb is a frame of timber on top of them.
    private static void Shaft(CopyDefinition g, string wall, bool finished)
    {
        float top = finished ? CurbTop : Ceiling + .01f;
        FlightSolid(g, "shaft-east", wall, Foot, WallBottom, 0f, Head, top, Curb);
        FlightSolid(g, "shaft-east-landing", wall, 0f, WallBottom, 0f, Foot, WallTop, Curb);
        FlightFace(g, "joint-shaft-east", wall, Foot - .1f, WallBottom + Under, Under, Foot + .1f, Ceiling + .02f, Curb - .01f);
        FlightSolid(g, "shaft-east-back", wall, -.02f, WallBottom, Curb - .01f, Head + .1f, WallTop - .01f, Thick - .02f);
        // Behind the edge where the landing's wall meets the brick.
        FlightFace(g, "joint-shaft-landing", wall, -.1f, WallBottom + Under, Under, .1f, WallTop - .02f, Curb - .02f);

        FlightSolid(g, "shaft-west", wall, Foot, WallBottom, Side - Curb, Head, top, Side);
        FlightSolid(g, "shaft-west-room", wall, Foot, WallBottom, Core, Head, Ceiling + .02f, Side - Curb);
        FlightFace(g, "joint-shaft-west", wall, Foot + Under, WallBottom + Under, Side - Curb - .04f, Head - Under, Ceiling + .01f, Side - Curb + .04f);
        if (finished)
        {
            // The curb over the landing is the slab's edge as well. Its corners meet the other two in one plane.
            FlightSolid(g, "curb-foot", Concrete, Foot - Curb, Ceiling, Side - Curb, Foot, CurbTop, Curb);
            FlightFace(g, "joint-curb-under", Concrete, Foot - Curb - .1f, Ceiling + Under, Side - Curb + Under, Foot - Under, SlabTop - .02f, Curb - Under);
            foreach (var (id, v0, v1) in new[] { ("west", Side - Curb, Side), ("east", 0f, Curb) })
                FlightFace(g, "joint-curb-" + id, Concrete, Foot - .05f, Ceiling + .02f, v0 + Under, Foot + .05f, CurbTop - Under, v1 - Under);
            return;
        }
        const float proud = .012f;
        FlightSolid(g, "curb-west", Timber, Foot - .02f, Ceiling - .03f, Side - Curb, Head + .006f, CurbTop - .006f, Side + proud);
        FlightSolid(g, "curb-east", Timber, Foot - .02f, Ceiling - .03f, -proud, Head + .006f, CurbTop - .006f, Curb);
        FlightSolid(g, "curb-foot", Timber, Foot - Curb, Ceiling - .04f, Side - Curb - .006f, Foot + proud, CurbTop, Curb + .006f);
    }

    // The slab under the barn's floor, around the opening. In the pit the strip behind the stair's head is a short one.
    private static void Slab(CopyDefinition g, bool pit)
    {
        const float edge = Side - Curb;
        // The slab's ends along the flight and its side in the room.
        float near = pit ? -.02f : LandingEnd - North - .02f, far = pit ? PitLong + .02f : LandingEnd - South + .02f, headTo = pit ? Head + .3f : far;
        float side = pit ? PitDeep - .02f : West - East - .02f;
        FlightSolid(g, "slab", Concrete, near, Ceiling, side, far, SlabTop, edge);
        FlightSolid(g, "slab-landing", Concrete, near, Ceiling, edge, Foot - Curb, SlabTop, .02f);
        FlightSolid(g, "slab-head", Concrete, HeadEdge, Ceiling, edge, headTo, SlabTop, .02f);
        FlightFace(g, "joint-slab-landing", Concrete, near, Ceiling + Under, edge - .1f, Foot - Curb - Under, SlabTop - .02f, edge + .1f);
        FlightFace(g, "joint-slab-head", Concrete, Head + Under, Ceiling + Under, edge - .1f, headTo, SlabTop - .02f, edge + .1f);
    }

    // Every step stands on the cellar's floor. The wooden one is boards on hidden blocks.
    private static void Stair(CopyDefinition g, bool wood)
    {
        const float into = .02f, board = .045f;
        for (int k = 1; k < Risers; k++)
        {
            float back = Head - (k - 1) * Tread, front = back - Tread, top = BarnFloor - k * Riser;
            if (!wood)
            {
                FlightSolid(g, "step-" + k, Concrete, front, WallBottom, Side - into, back, top, into);
                continue;
            }
            FlightBlock(g, "step-" + k, front, WallBottom, Side - into, back, top, into);
            // Tread boards lap over the riser below them by 2.5 cm.
            FlightFace(g, "tread-" + k, Boards, front - .025f, top - board, Side - into, back + .01f, top, into);
            FlightFace(g, "riser-" + k, Timber, front + .004f, top - Riser - .01f, Side - into, front + .02f, top - board + .01f, into);
        }
        // The first riser and the edge of the barn's floor over it.
        FlightFace(g, "stair-head", wood ? Timber : Concrete, HeadEdge - .006f, BarnFloor - Riser - .02f, Side - into, Head + .1f, BarnFloor - .012f, into * .5f);
        if (wood) FlightFace(g, "stair-nosing", Boards, HeadEdge - .035f, BarnFloor - .03f, Side - .006f, Head + .13f, BarnFloor + .022f, .006f);
        else FlightFace(g, "stair-nosing", Timber, HeadEdge - .02f, BarnFloor - .04f, Side - .006f, Head + .12f, BarnFloor + .012f, .006f);
    }

    // Posts and rails on the curb of the open side, from the head to where the loft's stair comes down over it. While the
    // crew works there is one board between rough posts.
    private static void Barrier(CopyDefinition g, bool finished)
    {
        const float half = .045f, foot = CurbTop - .02f, v = Side - Curb * .5f, from = 2.15f, to = Head - .055f;
        float postTop = finished ? RailTop - .03f : RailTop;
        foreach (var (id, u) in new[] { ("foot", from), ("middle", (from + to) * .5f), ("head", to) })
            FlightFace(g, "rail-post-" + id, Timber, u - half, foot, v - half, u + half, postTop, v + half);
        if (finished)
        {
            FlightFace(g, "rail-top", Timber, from - .055f, RailTop - .045f, v - .055f, to + .055f, RailTop, v + .055f);
            foreach (var (id, y) in new[] { ("low", .44f), ("high", .74f) })
                FlightFace(g, "rail-" + id, Timber, from, y, v - .018f, to, y + .09f, v + .018f);
        }
        else FlightFace(g, "rail-board", Boards, from, .88f, v - .012f, to, 1.02f, v + .012f);
        FlightBlock(g, "rail-block", Foot, foot, v - half, to + half, RailTop, v + half);
    }

    // Posts, headers and boards that hold the pit's earth. The miners' stretches of the west and the north wall stay bare.
    private static void Shoring(CopyDefinition g)
    {
        const float post = .07f, head = .16f;
        void AlongU(string id, float v, float inward, float from, float to, float[] posts, bool boards)
        {
            float a = v - .05f * inward, b = v + .09f * inward;
            foreach (float u in posts)
            {
                FlightFace(g, id + "-post-" + u, Timber, u - post, Floor - .05f, a, u + post, Ceiling + .01f, b);
                FlightBlock(g, id + "-post-block-" + u, u - post, Floor, a, u + post, Ceiling, b);
            }
            FlightFace(g, id + "-head", Timber, from, Ceiling - head, v - .05f * inward, to, Ceiling + .012f, v + .11f * inward);
            if (!boards) return;
            for (int i = 0; i < 6; i++)
                FlightFace(g, id + "-board-" + i, Boards, posts[0], Floor + .12f + i * .27f, v - .02f * inward, posts[^1], Floor + .34f + i * .27f, v + .03f * inward);
        }
        void AlongV(string id, float u, float inward, float from, float to, float[] posts, bool boards)
        {
            float a = u - .05f * inward, b = u + .09f * inward;
            foreach (float v in posts)
            {
                FlightFace(g, id + "-post-" + v, Timber, a, Floor - .05f, v - post, b, Ceiling + .01f, v + post);
                FlightBlock(g, id + "-post-block-" + v, a, Floor, v - post, b, Ceiling, v + post);
            }
            FlightFace(g, id + "-head", Timber, u - .05f * inward, Ceiling - head + .012f, from, u + .11f * inward, Ceiling + .012f, to);
            if (!boards) return;
            for (int i = 0; i < 6; i++)
                FlightFace(g, id + "-board-" + i, Boards, u - .02f * inward, Floor + .12f + i * .27f, posts[0], u + .03f * inward, Floor + .34f + i * .27f, posts[^1]);
        }
        AlongU("shore-west", PitDeep, 1f, -.02f, PitLong + .02f, new[] { .12f, 2.55f, 5.0f, PitLong - .12f }, false);
        AlongU("shore-core", Core, -1f, Head - .1f, PitLong + .02f, new[] { Head + .15f, PitLong - .12f }, true);
        AlongV("shore-north", 0f, 1f, PitDeep - .02f, Core - .3f, new[] { -4.9f, -1.9f }, false);
        AlongV("shore-south", PitLong, -1f, PitDeep - .02f, Core + .02f, new[] { -3.9f, Core - .15f }, true);
        // One header across the pit's middle carries the slab.
        FlightFace(g, "shore-cross", Timber, 3.8f, Ceiling - .2f, PitDeep - .02f, 3.96f, Ceiling + .014f, Core + .02f);
    }

    private static readonly float[] PropsX = { 184.7f, 187.0f, 189.5f, 194.4f, 196.9f, 199.4f };
    // Between the beams' formwork, which stands .245 m to each side of their middle.
    private static readonly (float From, float To)[] Bays = { (South, -13.595f), (-13.105f, -8.595f), (-8.105f, North) };

    // Boards under the wet ceiling, on joists and props, and around the columns and beams.
    private static void Formwork(CopyDefinition g)
    {
        for (int b = 0; b < Bays.Length; b++)
        {
            var (from, to) = Bays[b];
            // The stair's shaft takes the middle bay's east end.
            bool shaft = b == 1;
            Face(g, "form-sheet-" + b, Boards, West - .01f, Ceiling - .025f, from - .01f, shaft ? CoreFace : East + .01f, Ceiling + .01f, to + .01f);
            float middle = (from + to) * .5f;
            foreach (float x in PropsX)
            {
                if (shaft && x > CoreFace) continue;
                // The joists end 6 mm behind the boards' edge, so that no end shares its plane.
                Face(g, "form-joist-" + b + "-" + x, Timber, x - .05f, Ceiling - .13f, from - .004f, x + .05f, Ceiling - .015f, to + .004f);
                Face(g, "form-prop-" + b + "-" + x, Timber, x - .06f, Floor - .05f, middle - .06f, x + .06f, Ceiling - .12f, middle + .06f);
                Face(g, "form-foot-" + b + "-" + x, Boards, x - .14f, Floor - .01f, middle - .14f, x + .14f, Floor + .035f, middle + .14f);
                Block(g, "form-prop-block-" + b + "-" + x, x - .06f, Floor, middle - .06f, x + .06f, Ceiling, middle + .06f);
            }
        }
        Face(g, "form-sheet-head", Boards, CoreFace, Ceiling - .025f, Bays[1].From - .01f, East + .01f, Ceiling + .01f, HeadZ - .01f);
        foreach (int z in ColumnTilesZ)
        {
            float at = TileZ(z);
            Solid(g, "form-beam-" + z, Boards, West - .01f, Ceiling - .33f, at - .245f, East + .01f, Ceiling + .012f, at + .245f);
            foreach (int x in ColumnTilesX)
            {
                float cx = TileX(x);
                Solid(g, "form-column-" + x + "-" + z, Boards, cx - .22f, Floor - .05f, at - .22f, cx + .22f, Ceiling - .31f, at + .22f);
                foreach (float y in new[] { .35f, 1.15f, 1.95f })
                    Face(g, "form-band-" + x + "-" + z + "-" + y, Timber, cx - .26f, Floor + y, at - .26f, cx + .26f, Floor + y + .08f, at + .26f);
            }
        }
    }

    // Under the ceiling between the beams, away from the props.
    private static readonly Vector3[] LampSpots =
    {
        new(186.0f, Ceiling, -15.8f), new(191.95f, Ceiling, -15.8f), new(197.9f, Ceiling, -15.8f),
        new(186.0f, Ceiling, -11.1f), new(191.95f, Ceiling, -12.2f), new(197.9f, Ceiling, -11.1f),
        new(186.0f, Ceiling, -6.4f), new(191.95f, Ceiling, -6.4f), new(197.9f, Ceiling, -6.4f)
    };

    private static void Lamp(WorldStateDefinition state, int index, Vector3 at, string? lightSwitch)
    {
        var lamp = Kit.Copy("cellar-lamp-" + index, Property + "/BarnBuilding/Interior/LightZone/LowerLights (1)/Rustic Hanging Light (2)",
            new Vector3(194.2f, 3.98f, -16.05f), at + new Vector3(0f, .005f, 0f), 0f, .75f);
        lamp.LightsOn = true;
        if (lightSwitch != null) lamp.LightSwitch = lightSwitch;
        state.Copies.Add(lamp);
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
    // on the steps to it. Obstacles over the shaft take the old map off it: one carves every surface with less than an
    // agent's height under it, and all steps lie deeper. Unity widens it by the agent's radius. The loft's stair above keeps
    // its map as well, so the obstacles are flat and hang lower one after the other, under that stair; further north the stair
    // itself leaves no room for an old map.
    private static void Navigation(WorldStateDefinition state, bool pit)
    {
        const float over = BarnFloor + 1.9f - .02f;
        Carve(state, "cellar-carve", over, over + .2f, HeadZ + .25f, HeadZ + .9f);
        Carve(state, "cellar-carve-low", 1.44f, 1.49f, HeadZ + 1.25f, HeadZ + 1.85f);
        Carve(state, "cellar-carve-lower", 1.10f, 1.15f, HeadZ + 1.75f, HeadZ + 2.4f);

        float west = pit ? East + PitDeep : West, south = pit ? LandingEnd - PitLong : South, north = pit ? LandingEnd : North;
        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        state.NavigationBounds = BoundsOf(west - .3f, Floor - .2f, south - .3f, East + .3f, .35f, north + .3f);
        const float shaft = East + Side - Curb;
        state.NavigationExistingFloor.Add(BoundsOf(182.5f, BarnFloor, -18.5f, shaft, .9f, -3.5f));
        state.NavigationExistingFloor.Add(BoundsOf(shaft, BarnFloor, -18.5f, 201.3f, .9f, HeadZ - .8f));
        // It ends where the loft's stair begins. The volume's top lies under that stair's second step, so its steps keep the map they have.
        state.NavigationExistingFloor.Add(BoundsOf(shaft, BarnFloor, FootZ + .45f, 201.3f, .9f, -3.5f));
        float middle = Side * .5f, landing = Foot * .5f;
        state.NavigationProbes.Add(Along(Head + .5f, middle, BarnFloor));
        state.NavigationProbes.Add(Along(Head - 2.5f * Tread, middle, BarnFloor - 3f * Riser));
        state.NavigationProbes.Add(Along(landing, middle));
        state.NavigationProbes.Add(Along(landing, Core - .6f));
        if (pit)
        {
            state.NavigationProbes.Add(Along(4.0f, -4.7f));
            state.NavigationProbes.Add(Along(1.6f, -5.2f));
            return;
        }
        foreach (var (x, z) in new[] { (East - .7f, HeadZ - 1.6f), (West + 1.6f, South + .8f), (East - .7f, South + .7f), (East - .7f, North - .7f), (West + .7f, North - .7f) })
            state.NavigationProbes.Add(new Vector3(x, Floor, z));
    }

    private static void Carve(WorldStateDefinition state, string id, float low, float high, float south, float north)
    {
        const float radius = .3f, speck = .004f, x0 = East + Side - Curb + radius, x1 = East + Curb - radius;
        var carve = Kit.Boxes(id);
        carve.Obstacle = true;
        // Two specks of glass give the obstacle its size.
        Face(carve, "low", "window_glass_material", x0, low, south, x0 + speck, low + speck, south + speck);
        Face(carve, "high", "window_glass_material", x1 - speck, high - speck, north - speck, x1, high, north);
        state.Copies.Add(carve);
    }
}
