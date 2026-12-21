using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.MotelRoom;

// The cellar under the motel room and the annex, entered through the breakthrough's west jamb. A slot in the double wall
// between the two rooms holds the upper flight: it falls west from the jamb to a landing at the annex's west wall, and
// the lower flight turns south from there into the room under the annex. An arch in the footing under the breakthrough
// leads to the room under the motel room. The slot needs 0.9 m and the wall gives 0.72, so the annex's north wall west of
// the breakthrough moves 24 cm south: a false wall in the annex's wallpaper, which hides the slot from the annex.
// The terrain under the footprint opens; the cellar's walls reach one hole cell past the opened area, so no edge shows.
// While the crew digs and builds the shell, boards close the jamb and nothing else changes.
internal static class MotelCellar
{
    public const string DigState = "cellar-dig";
    public const string ShellState = "cellar-shell";
    public const string State = "cellar";
    internal const int Dig = 1, Walls = 2, Done = 3;

    private const string Concrete = "concrete_grey2", Wallpaper = "wallpaper light yellow", Trim = "wood_mediumbrown", Boards = "Wood1";

    internal const float CellarFloor = -2.4f;
    // The concrete under the floors of both rooms; the floors' own meshes do not show from below.
    internal const float SlabBottom = .42f, SlabTop = .50f;
    // The cellar's faces stand 1 cm inside the rooms' faces, so they never share a plane with the units' meshes.
    private const float InnerWest = MotelAnnex.West + .01f, InnerEast = -68.2f;
    // Both rooms are 5.5 x 4.5 m between the faces of their dug walls, eleven by nine half-metre tiles. The room under the
    // motel room keeps its dug shell's width; its north wall stands 9 cm inside the shell as modelled (ShellModelNorth),
    // the shell is pressed to that depth and Mr. Vance's corner moves with its wall (NorthShift).
    internal const float RoomSouth = 81.66f, RoomNorth = 86.31f, ShellModelNorth = 86.4f;
    internal const float NorthShift = RoomNorth - ShellModelNorth;
    // The dig under the annex reaches its south wall's line; the room under the annex stands 20 cm inside it and 10 cm
    // inside the east wall. Its south and east walls are that much thicker.
    internal const float AnnexDug = 75.95f, AnnexSouth = 76.15f, AnnexEast = -68.30f;
    private const float WallThickness = .3f, HoleCell = .25f;

    // The false wall's wallpaper face, its back and the slot behind it.
    internal const float FalseFace = 80.70f;
    internal const float SlotSouth = 80.73f, SlotNorth = 81.60f, SlotTop = MotelAnnex.GapTop;
    // The opening in the jamb, from the floor to the head of an ordinary door.
    internal const float DoorTop = MotelAnnex.Floor + 2.0f;

    // Upper flight: 13 risers from the annex's floor to the landing, twelve treads westwards. Lower flight: four risers
    // from the landing to the floor, three treads southwards.
    private const float Tread = .26f;
    private const int UpperRisers = 13, LowerRisers = 4;
    internal const float LandingY = -1.7f;
    private const float LandingEast = MotelAnnex.GapWest - (UpperRisers - 1) * Tread;

    // 2.3 m from the cellar's floor: the player's capsule (1.85 m) walks through upright under the timber frame's header.
    internal const float ArchWest = -69.6f, ArchEast = -68.4f, ArchTop = -.1f;

    // Where the hired hand works once Vance's back rent is paid: the room under the annex, away from the stair.
    internal static readonly Vector3 StaffPlace = new(-70.6f, CellarFloor, 76.6f);

    // Things placed in front of the annex's north wall would stand inside the false wall, which runs on both sides of the
    // breakthrough.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[]
    {
        BoundsOf(MotelAnnex.West, MotelAnnex.Floor, 80.4f, MotelAnnex.GapWest, MotelAnnex.Ceiling, MotelAnnex.NorthFace),
        BoundsOf(MotelAnnex.GapEast, MotelAnnex.Floor, 80.4f, MotelAnnex.EastFace, MotelAnnex.Ceiling, MotelAnnex.NorthFace)
    };

    // The slot and the arch, in world coordinates, for the cuts of every mesh standing in them.
    internal static Bounds SlotCut => BoundsOf(InnerWest - .03f, -3f, 80.65f, MotelAnnex.GapWest, SlotTop, SlotNorth);
    // The copied unit's lining and carpet end at the false wall's face, not 5 cm before it, so no strip of the unit's brick
    // shows in the north-west corner and the carpet runs under the false wall's skirting.
    internal static Bounds SlotCutLining => BoundsOf(InnerWest - .03f, -3f, FalseFace + .005f, MotelAnnex.GapWest, SlotTop, SlotNorth);
    // The room under the annex, from below its floor up to the slab's underside: the copied unit's meshes that reach down to
    // the lawn's height hung there in the cellar's air.
    internal static Bounds AnnexAirCut => BoundsOf(InnerWest, -3f, AnnexDug, InnerEast, SlabBottom - .005f, FalseFace);
    internal static Bounds ArchCut => BoundsOf(ArchWest, -3f, 80.65f, ArchEast, ArchTop, RoomSouth + .1f);

    // Where the lawn was over the cellar: in its footprint between 0.9 m under the lawn and the ceiling, which no tread of
    // the lower flight reaches, and outside the double wall, where the upper flight's treads are.
    internal static bool InAir(Vector3 p) =>
        p.x > InnerWest && p.x < InnerEast && p.z > AnnexSouth && p.z < RoomNorth && (p.z < FalseFace || p.z > RoomSouth)
        && p.y > -.9f && p.y < SlabBottom;

    internal static float GraffitiShift(int cellar) => cellar == Done ? MotelAnnex.NorthFace - FalseFace : 0f;

    // Adds the cellar's stage to a state of the finished annex.
    internal static void Add(WorldStateDefinition state, CopyDefinition geometry, int cellar, int tunnel = 0)
    {
        if (cellar < Done)
        {
            Face(geometry, "cellar-boards", Boards, MotelAnnex.GapWest + .02f, MotelAnnex.Floor + .01f, MotelAnnex.NorthFace + .02f,
                MotelAnnex.GapWest + .035f, DoorTop + .05f, MotelAnnex.RoomWall - .02f);
            // The second night braces the boards with two battens, while the crew digs behind them.
            if (cellar >= Walls)
                foreach (var (name, y) in new[] { ("low", MotelAnnex.Floor + .35f), ("high", DoorTop - .45f) })
                    Face(geometry, "cellar-batten-" + name, Boards, MotelAnnex.GapWest + .035f, y,
                        MotelAnnex.NorthFace + .05f, MotelAnnex.GapWest + .06f, y + .1f, MotelAnnex.RoomWall - .05f);
            return;
        }
        state.Rules.Add(new ObjectRule
        {
            Id = "cellar-holes", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.CutHoles,
            Area = BoundsOf(InnerWest - WallThickness + HoleCell, -1f, AnnexDug - WallThickness + HoleCell,
                InnerEast + WallThickness - HoleCell, 1f, RoomNorth + WallThickness - HoleCell)
        });
        // The room's floor collider reaches south into the slot; blocks stand in for it around the slot.
        state.Rules.Add(new ObjectRule
        {
            Id = "cellar-room-floor", Name = "Cube", Parent = "InteriorColliders", Side = WorldSide.Main, Effect = ObjectEffect.Remove,
            Area = BoundsOf(-71.0f, .52f, 84.0f, -70.9f, .54f, 84.1f)
        });
        Block(geometry, "room-floor", -74.09f, .51f, SlotNorth, -67.79f, MotelAnnex.Floor, 86.91f);
        Block(geometry, "room-floor-gap", MotelAnnex.GapWest, .51f, 81.41f, -67.79f, MotelAnnex.Floor, SlotNorth);
        // The annex's copy of that collider leaves out the same strip (see MotelAnnex.UnitCopies).
        Block(geometry, "annex-floor", -74.09f, .51f, 75.69f, -67.79f, MotelAnnex.Floor, FalseFace);
        Block(geometry, "annex-floor-gap", MotelAnnex.GapWest, .51f, FalseFace, -67.79f, MotelAnnex.Floor, 81.19f);

        Shell(geometry, tunnel > 0);
        Stairs(geometry);
        Footing(geometry);
        Slot(geometry);
        state.PropertyExtensions.Add(Buildable(annex: false));
        state.PropertyExtensions.Add(Buildable(annex: true));
    }

    public const string ExtensionId = "motel-cellar", AnnexExtensionId = "motel-cellar-annex";

    // Each room of the finished cellar takes furniture on a grid of its own on the cellar's floor, turned like the room's
    // grid 0: grid x runs south from the room's north edge, grid y east from its west edge, half a metre a tile, 9 rows of 11.
    // The edges lie on the faces of the dug walls at the height of a bed: in the room under the motel room on the shell
    // (11 cm inside the west line, 7 cm inside the east line, 5 cm inside the north wall, 10 cm in front of the partition),
    // in the room under the annex 4 cm in front of the concrete, where the liners' relief stands, and 1 cm off the footing's
    // flat face in the north. Tiles are left out only where something stands: Mr. Vance, his buckets, mattress, TV and
    // shelf, the spoons on the floor, the lower flight and the hired hand's place.
    internal const int GridRows = 9, GridColumns = 11;
    internal const float RoomGridWest = -73.77f, RoomGridNorth = 86.26f, AnnexGridWest = -73.84f, AnnexGridNorth = FalseFace - .01f;

    // Footprints (world x0, z0, x1, z1) of what stands on the floor; a tile they cover by more than 5 cm both ways is left out.
    private static readonly (string what, float x0, float z0, float x1, float z1)[] RoomStands =
    {
        ("mattress", -73.85f, 83.90f, -72.95f, 85.75f),
        ("buckets", -73.78f, 85.97f + NorthShift, -73.07f, 86.33f + NorthShift),
        ("Mr. Vance", -72.80f, 85.45f + NorthShift, -72.30f, 86.30f + NorthShift),
        ("TV", -71.50f, 85.94f + NorthShift, -71.00f, 86.39f + NorthShift),
        ("jar shelf", -70.70f, 86.10f + NorthShift, -69.30f, RoomNorth),
        ("spoons and foil", -72.98f, 83.42f, -72.42f, 83.78f),
    };
    private static readonly (string what, float x0, float z0, float x1, float z1)[] AnnexStands =
    {
        ("lower flight", InnerWest, 79.92f, LandingEast, FalseFace),
        ("hired hand", -70.85f, 76.35f, -70.35f, 76.85f),
    };

    internal static bool GridTile(bool annex, int x, int y)
    {
        if (x < 0 || x >= GridRows || y < 0 || y >= GridColumns) return false;
        float west = (annex ? AnnexGridWest : RoomGridWest) + y * GridTileSize, north = (annex ? AnnexGridNorth : RoomGridNorth) - x * GridTileSize;
        foreach (var s in annex ? AnnexStands : RoomStands)
        {
            float overX = Mathf.Min(west + GridTileSize, s.x1) - Mathf.Max(west, s.x0);
            float overZ = Mathf.Min(north, s.z1) - Mathf.Max(north - GridTileSize, s.z0);
            if (overX > .05f && overZ > .05f) return false;
        }
        return true;
    }

    private const float GridTileSize = .5f;

    private static PropertyExtensionDefinition Buildable(bool annex)
    {
        float west = annex ? AnnexGridWest : RoomGridWest, north = annex ? AnnexGridNorth : RoomGridNorth;
        var extension = new PropertyExtensionDefinition
        {
            Id = annex ? AnnexExtensionId : ExtensionId, PropertyCode = "motelroom", GridIndex = 0,
            // 2 cm over the concrete: the dug floor's surface stands 1.5 to 2.6 cm higher, and furniture stands on it.
            GridOrigin = new Vector3(west + GridTileSize / 2f, CellarFloor + .02f, north - GridTileSize / 2f)
        };
        for (int x = 0; x < GridRows; x++)
            for (int y = 0; y < GridColumns; y++)
                if (GridTile(annex, x, y)) extension.Tiles.Add(new GridCoordinate(x, y));
        extension.Bounds.Add(annex
            ? BoundsOf(InnerWest, CellarFloor - .3f, AnnexSouth, InnerEast, SlabBottom, FalseFace)
            : BoundsOf(InnerWest, CellarFloor - .3f, RoomSouth, InnerEast, SlabBottom, RoomNorth));
        return extension;
    }

    // With Mr. Vance's tunnel the east wall of the room under the motel room has his hole in it (MotelTunnel.Hole*).
    private static void Shell(CopyDefinition geometry, bool tunnel)
    {
        float outWest = InnerWest - WallThickness, outEast = InnerEast + WallThickness;
        float outSouth = AnnexDug - WallThickness, outNorth = RoomNorth + WallThickness;
        Solid(geometry, "cellar-floor", Concrete, outWest, CellarFloor - .2f, outSouth, outEast, CellarFloor, outNorth);
        Solid(geometry, "cellar-wall-west", Concrete, outWest, CellarFloor, outSouth, InnerWest, SlabBottom, outNorth);
        if (!tunnel) Solid(geometry, "cellar-wall-east", Concrete, InnerEast, CellarFloor, outSouth, outEast, SlabBottom, outNorth);
        else
        {
            Solid(geometry, "cellar-wall-east", Concrete, InnerEast, CellarFloor, outSouth, outEast, SlabBottom, MotelTunnel.HoleSouth);
            Solid(geometry, "cellar-wall-east-north", Concrete, InnerEast, CellarFloor, MotelTunnel.HoleNorth, outEast, SlabBottom, outNorth);
            Solid(geometry, "cellar-wall-east-head", Concrete, InnerEast, MotelTunnel.HoleTop, MotelTunnel.HoleSouth, outEast, SlabBottom, MotelTunnel.HoleNorth);
        }
        Solid(geometry, "cellar-wall-south", Concrete, InnerWest, CellarFloor, outSouth, InnerEast, SlabBottom, AnnexSouth);
        Solid(geometry, "cellar-wall-east-annex", Concrete, AnnexEast, CellarFloor, AnnexSouth, InnerEast, SlabBottom, FalseFace);
        Solid(geometry, "cellar-wall-north", Concrete, InnerWest, CellarFloor, RoomNorth, InnerEast, SlabBottom, outNorth);
        // The annex's slab runs on over the lower flight's head, up to the slot's south face.
        Face(geometry, "cellar-ceiling-annex", Concrete, InnerWest - .005f, SlabBottom, AnnexDug,InnerEast + .005f, SlabTop, SlotSouth - .01f);
        Face(geometry, "cellar-ceiling-room", Concrete, InnerWest - .005f, SlabBottom, RoomSouth, InnerEast + .005f, SlabTop, RoomNorth);
    }

    // Every step is a solid block from the cellar's floor up to its tread, so no step has an underside to see.
    private static void Stairs(CopyDefinition geometry)
    {
        float upper = (MotelAnnex.Floor - LandingY) / UpperRisers;
        for (int k = 1; k < UpperRisers; k++)
        {
            float east = MotelAnnex.GapWest - (k - 1) * Tread, west = east - Tread;
            Solid(geometry, "stair-upper-" + k, Concrete, west, CellarFloor, SlotSouth, east, MotelAnnex.Floor - k * upper, SlotNorth);
        }
        // The top riser, from the top tread up to the threshold, is the arch's head block; it wore the walls' earth and read
        // as a strip of gravel between the stair and the sill. A face 5 mm in front of it carries the treads' floor.
        Face(geometry, "stair-riser-top", Concrete, MotelAnnex.GapWest - .005f, MotelAnnex.Floor - upper, SlotSouth, MotelAnnex.GapWest,
            MotelAnnex.Floor - .005f, SlotNorth);
        Solid(geometry, "stair-landing", Concrete, InnerWest, CellarFloor, FalseFace, LandingEast, LandingY, SlotNorth);
        float lower = (LandingY - CellarFloor) / LowerRisers;
        for (int j = 1; j < LowerRisers; j++)
        {
            float north = FalseFace - (j - 1) * Tread, south = north - Tread;
            Solid(geometry, "stair-lower-" + j, Concrete, InnerWest, CellarFloor, south, LandingEast, LandingY - j * lower, north);
        }
        // The lower flight leaves the landing through the slot's south side, under the annex's slab. A rough timber header
        // under the slab and a post on the footing's face frame that opening, so it reads as a way down and not as a dark
        // patch in the wall. The header spans only the opening and leaves 2.04 m over the landing, more than the NPCs'
        // 1.9 m navigation height; the post stands beside the upper flight's last tread, inside the strip the
        // navigation keeps clear of the wall anyway.
        // Header and post run up into the slab, so no slit stays open over their back edges.
        const float headBottom = SlabBottom - .08f;
        // The header's end sits 2 cm in the west wall, so no end face shows in the corner.
        Face(geometry, "timber-lower-head", Concrete, InnerWest - .02f, headBottom, FalseFace - .1f, LandingEast, SlabTop - .02f, SlotSouth + .02f);
        Face(geometry, "timber-lower-post", Concrete, LandingEast, LandingY, SlotSouth, LandingEast + .14f, SlabTop - .02f, SlotSouth + .06f);
        // Seen from the room under the annex, the lower flight's open east side was a bare slot in the corner with a hard
        // edge where the north wall ends. A post on that edge and a beam under the slab along the flight frame it like the
        // passage's timbers. The post stands on the cellar's floor beside the top tread, outside the flight.
        float foot = FalseFace - (LowerRisers - 1) * Tread;
        Solid(geometry, "timber-lower-corner", Concrete, LandingEast, CellarFloor, FalseFace - .14f, LandingEast + .14f, SlabTop - .02f, FalseFace);
        Face(geometry, "timber-lower-side", Concrete, LandingEast, headBottom, foot, LandingEast + .14f, SlabTop - .02f, FalseFace - .14f);
    }

    // The footing under the double wall, between the two rooms: beside the upper flight, and with the arch under the
    // breakthrough. Its top stops 1 cm under the floors, which cover it.
    private static void Footing(CopyDefinition geometry)
    {
        const float top = MotelAnnex.Floor - .01f;
        // The footing beside the upper flight reaches into the false wall above the floor; stopping under it left a 1 cm slit
        // into the void under the annex's floor, seen from the stair.
        Solid(geometry, "footing-south", Concrete, LandingEast, CellarFloor, FalseFace, MotelAnnex.GapWest, MotelAnnex.Floor + .01f, SlotSouth);
        Solid(geometry, "footing-north", Concrete, InnerWest, CellarFloor, SlotNorth, MotelAnnex.GapWest, top, RoomSouth);
        Solid(geometry, "arch-head", Concrete, MotelAnnex.GapWest, ArchTop, FalseFace, InnerEast, top, RoomSouth);
        Solid(geometry, "arch-west", Concrete, MotelAnnex.GapWest, CellarFloor, FalseFace, ArchWest, ArchTop, RoomSouth);
        Solid(geometry, "arch-east", Concrete, ArchEast, CellarFloor, FalseFace, InnerEast, ArchTop, RoomSouth);
    }

    // The slot above the annex's floor, and the false wall that hides it. The false wall covers the annex's whole north wall,
    // east of the breakthrough and over it too, so the breakthrough's frame lies in one plane.
    private static void Slot(CopyDefinition geometry)
    {
        const float floor = MotelAnnex.Floor, ceiling = MotelAnnex.Ceiling, gapWest = MotelAnnex.GapWest, gapEast = MotelAnnex.GapEast;
        const float west = MotelAnnex.West, east = MotelAnnex.EastFace;
        // The side walls' skirting stands about 17 cm over the floor; the false wall's meets it at the same height.
        const float Skirting = .17f;
        // Like the east part, it reaches 2 cm into the west wall, so no crack opens where the two faces meet.
        Face(geometry, "false-wall", Wallpaper, west - .02f, floor, FalseFace, gapWest, ceiling, FalseFace + .015f);
        Face(geometry, "false-wall-core", Concrete, west, floor, FalseFace + .015f, gapWest, ceiling, SlotSouth);
        Face(geometry, "false-wall-skirting", Trim, west, floor, FalseFace - .012f, gapWest - .06f, floor + Skirting, FalseFace);
        Face(geometry, "false-wall-head", Wallpaper, gapWest, MotelAnnex.GapTop, FalseFace, gapEast, ceiling, FalseFace + .015f);
        // East of the breakthrough it reaches 2 cm into the east wall, so the corner shows no seam.
        Face(geometry, "false-wall-east", Wallpaper, gapEast, floor, FalseFace, east + .02f, ceiling, FalseFace + .015f);
        Face(geometry, "false-wall-east-skirting", Trim, gapEast + .06f, floor, FalseFace - .012f, east, floor + Skirting, FalseFace);
        // Between the annex's slab and the false wall's core lies the floor's depth; seen from the stair's landing it opened
        // onto the void under the annex's floor. West of the footing a strip in the false wall's thickness closes it.
        Face(geometry, "slot-sill", Concrete, InnerWest - .01f, SlabBottom, FalseFace + .02f, LandingEast, floor + .01f, SlotSouth);
        Face(geometry, "slot-north", Concrete, InnerWest, floor - .01f, SlotNorth, gapWest, SlotTop, SlotNorth + .03f);
        Face(geometry, "slot-ceiling", Concrete, InnerWest, SlotTop, SlotSouth, gapWest, SlotTop + .05f, SlotNorth);
        Face(geometry, "slot-end", Concrete, InnerWest - .02f, SlabBottom, SlotSouth, InnerWest, SlotTop, SlotNorth);
        // The end wall's block west of the breakthrough, without the slot.
        Block(geometry, "false-wall-block", -74f, floor, FalseFace, gapWest, 3.55f, SlotSouth);
        Block(geometry, "false-wall-east-block", gapEast, floor, FalseFace, -67.79f, 3.55f, MotelAnnex.NorthFace);
        Block(geometry, "slot-north-block", -74f, floor + .05f, SlotNorth, gapWest, 3.55f, MotelAnnex.RoomWall);
        Block(geometry, "slot-roof-block", -74f, SlotTop, SlotSouth, gapWest, 3.55f, SlotNorth);
        Block(geometry, "slot-end-block", -74f, SlabBottom, SlotSouth, InnerWest, SlotTop, SlotNorth);
    }

    // The jamb west of the breakthrough with the slot's opening in it: a wooden casing round the opening, so the wallpaper
    // never meets the dug stair's earth in a bare cut, and wallpaper above it.
    internal static void Jamb(CopyDefinition geometry)
    {
        const float floor = MotelAnnex.Floor + .006f, gapWest = MotelAnnex.GapWest, face = gapWest + .02f, casing = face + .02f;
        const float lap = .03f, head = DoorTop + .08f;
        Face(geometry, "gap-jamb-west-south", Trim, gapWest, floor, FalseFace, casing, head, SlotSouth + lap);
        Face(geometry, "gap-jamb-west-north", Trim, gapWest, floor, SlotNorth - lap, casing, head, MotelAnnex.RoomWall);
        Face(geometry, "gap-jamb-west-casing-head", Trim, gapWest, DoorTop, FalseFace, casing, head, MotelAnnex.RoomWall);
        Face(geometry, "gap-jamb-west-head", Wallpaper, gapWest, head, FalseFace, face, MotelAnnex.GapTop, MotelAnnex.RoomWall);
        // Seen from the stair, the wallpaper over the casing's head showed as a flat olive strip; the slot's side of it is
        // dug earth like the rest of the shaft.
        Face(geometry, "slot-head-lining", Concrete, gapWest - .01f, head - .02f, SlotSouth, gapWest, SlotTop, SlotNorth);
        Face(geometry, "gap-trim-annex-west", Trim, gapWest - .06f, MotelAnnex.Floor, FalseFace - .02f, gapWest, MotelAnnex.GapTop, FalseFace);
    }

    internal const float InnerWestFace = InnerWest;
    internal const float OuterSouth = AnnexDug - WallThickness, OuterWest = InnerWest - WallThickness, OuterEast = InnerEast + WallThickness;
    // The carve's north edge: Unity widens an obstacle by the agent's radius (0.3 m), which brings it to the false wall's
    // face and leaves the stair in the slot behind it alone.
    private const float CarveNorth = SlotSouth - .33f;

    // The world's walking map still runs over the opened lawn at ground level, in the cellar's air. MapExpansions fits a
    // copy's obstacle around its renderers when the copy has no collider, so two 1 cm faces hidden in the cellar's west
    // and east walls span the box over the footprint. Unity carves everything up to one agent height (1.9 m) under an
    // obstacle, so the box sits in the annex's slab: that reaches the lawn below it and stops short of the lower flight's
    // first tread (-1.875) and the cellar's floor.
    internal static CopyDefinition Carve(CopyDefinition carve)
    {
        carve.Obstacle = true;
        Face(carve, "carve-south-west", Concrete, InnerWest - .2f, .17f, OuterSouth + .1f, InnerWest - .19f, .18f, OuterSouth + .11f);
        Face(carve, "carve-north-east", Concrete, InnerEast + .2f, .42f, CarveNorth - .01f, InnerEast + .21f, .43f, CarveNorth);
        return carve;
    }

    // The walking map reaches down into the cellar: the volume goes to the cellar's floor. The lawn strip south of the
    // base then lies inside it too and gets a second walking map over the world's; that strip runs on to the foot of the
    // steps, where MapExpansions joins the state's map to the world's, so nobody on it is cut off. To the north it reaches
    // the cellar's end under the room. Everything at the room's floor north of its south wall, with the walkway east of
    // it and the furniture on it, stays on the world's map as existing floor: a second map over the room's own leaves
    // islands an employee cannot leave. Its south edge meets the breakthrough and the deck, where MapExpansions joins them.
    internal static void Navigation(WorldStateDefinition state, float westOut, float east)
    {
        state.NavigationBounds = BoundsOf(westOut - .02f, CellarFloor - .2f, 74.0f, east, 2.5f, RoomNorth);
        state.NavigationExistingFloor.Add(BoundsOf(westOut - .02f, MotelAnnex.Floor - .2f, MotelAnnex.RoomWall + .04f, east, MotelAnnex.Floor + 1.5f, RoomNorth));
    }

    internal static void Probes(WorldStateDefinition state)
    {
        state.NavigationProbes.Add(new Vector3(-73.45f, LandingY, 81.15f));
        state.NavigationProbes.Add(new Vector3(-73.45f, CellarFloor, 79.4f));
        state.NavigationProbes.Add(new Vector3(-71.0f, CellarFloor, 78.0f));
        state.NavigationProbes.Add(StaffPlace);
        state.NavigationProbes.Add(new Vector3(-69.0f, CellarFloor, 81.2f));
        state.NavigationProbes.Add(new Vector3(-71.0f, CellarFloor, 84.0f));
    }
}
