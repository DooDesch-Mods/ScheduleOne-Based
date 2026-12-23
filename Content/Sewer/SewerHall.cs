using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.Sewer;

// The north hall behind the Sewer Office: as wide as the office, 14 m deep, with the office's own brick, floor, ceiling
// and fluorescent bars, so it reads as if the office had always reached this far. The office's 1 m north wall opens in
// the middle, 3 m wide. On the order day the foreman's table stands at the office's west wall. The first night breaks the
// wall open and drives a 3 m adit into the rock behind it, the second digs the hall and walls it, the third finishes it.
// Behind the office's north wall lies nothing of the map: the sewer's black shell encloses the void, so every face of the
// new rooms is drawn here and nothing of the world shows through.
public static class SewerHall
{
    public const string OrderState = "order";
    public const string BreachState = "breach";
    public const string ShellState = "shell";
    public const string CompleteState = "complete";
    public const string ExtensionId = "sewer-hall";

    internal const string Property = "@Properties/Sewer office";
    // An empty transform of the office; the boxes of every state hang on copies of it.
    private const string Anchor = Property + "/InteriorSpawnPoint";
    private static readonly Vector3 PropertyPivot = new(53f, -9f, 66f);
    internal static readonly SiteKit Kit = new(Property, Anchor, PropertyPivot, 0f);

    // The office's own materials. The rock of the cliffs that line the sewer stands for the ground the crew digs through.
    internal const string Brick = "sewer property walls", OfficeFloor = "sewer property floor", OfficeCeiling = "sewer property roof";
    internal const string Rock = "cliff_bottom", Concrete = "concrete_grey2", Steel = "metal_darkgrey_mat";
    // The lintel is older, darker timber than the fresh timber sets.
    internal const string Lintel = "wood_mediumbrown";

    internal const float Floor = -9f, Ceiling = -6.4f;
    // The office's inner faces; its north wall is 1 m thick, the drawn part of it half a metre.
    internal const float OfficeWest = 47.15f, OfficeEast = 55.15f, OfficeSouth = 67.05f, OfficeNorth = 75.05f;
    private const float WallDrawn = 75.55f, WallBack = 76.05f;
    // The opening in the middle of the north wall and its head, half a metre under the ceiling. While the site is open a
    // timber lintel sits in the head of the cut, up to LintelTop, with the brick over it standing.
    internal const float DoorWest = 49.6f, DoorEast = 52.6f;
    internal const float DoorTop = -6.9f, LintelTop = -6.62f;
    // The hall continues the office's width and grid: its columns are the office's columns.
    internal const float HallWest = OfficeWest, HallEast = OfficeEast, HallSouth = WallBack, HallNorth = 90.05f;
    internal const float WallThickness = .3f;
    // The adit of the first night: as wide as the opening, so its rock sides run on from the opening's jambs, 3 m into the
    // rock, its roof at the office ceiling's height. The rock boxes reach a quarter metre past their faces.
    private const float AditWest = DoorWest - .25f, AditEast = DoorEast + .25f, AditEnd = 79.05f, AditRoof = Ceiling;

    // The office's north wall at the breakthrough, as the breakthrough helper sees it: bare brick through and through, the
    // office on its low side, no plaster on either face.
    private static readonly WallSpec NorthWall = new(true, OfficeNorth, WallDrawn, false, Floor,
        Brick, 1f, "", 1f, "", 1f, Brick, Floor, 1f, Lintel, 1f);
    // The rock as the rubble helper sees it, for the heap at the adit's face.
    private static readonly WallSpec RockFace = new(true, AditEnd, AditEnd + .25f, false, Floor,
        Rock, 4f, Rock, 4f, Rock, 4f, Rock, Floor, 4f, Timber, 1f);
    // Narrow stumps: the torn brick stands inside the 3 m opening and leaves about 2.45 m clear between them.
    private static readonly float[] StumpWidths = Breakthrough.StumpWidths.Select(w => w * .32f).ToArray();

    // The foreman's folding table in the office's south-east corner, against the south wall between the storage rack and
    // the floor lamps, out of the way from the door to the opening; its plan lies on top.
    private static readonly Vector3 TableAt = new(53.9f, Floor, 69.65f);
    internal static readonly Vector3 TableFace = new(53.9f, Floor + .7f, 69.65f);

    // In front of the north wall, where the stumps and the rubble lie, and the table's corner.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[]
    {
        BoundsOf(DoorWest, Floor, 73.6f, DoorEast, Ceiling, OfficeNorth),
        BoundsOf(52.7f, Floor, 69.05f, OfficeEast, Ceiling, 70.3f)
    };

    // The office's wall clock hangs in the opening's place; from the breakthrough on it hangs over the bed instead.
    private const string Clock = Property + "/Contents/WallClock";
    private static readonly Vector3 ClockShift = new(-2.2f, 0f, 0f);

    // The site's hanging work lamp, the Northtown bodyshop's: its path is the same on game 0.4.7 and 0.4.8, while 0.4.8
    // renames the Gas Station's bodyshop. The point is where the cable leaves the shade; the scale brings this lamp to
    // the Gas Station lamp's size and the yaw to its heading.
    private const string WorkLamp = "Map/Hyland Point/Region_Northtown/Small warehouse/Bodyshop (1)/Interior/Industrial Hanging Light";
    private static readonly Vector3 WorkLampTop = new(-24f, -1.234f, 172.156f);
    private const float WorkLampScale = .646f / .612f, WorkLampYaw = 60f;
    // The office's own fluorescent bar and its switch beside the door.
    internal const string Bar = Property + "/Contents/Lights/FluroBar";
    internal static readonly Vector3 BarPivot = new(53f, -6.43f, 72f);
    internal const string RoomSwitch = Property + "/Contents/ModularSwitch";

    // The office's wall surface for hanging items still spans the opening; from the breakthrough on nothing may hang
    // there or overhang it.
    private static readonly Bounds OpeningSpace = BoundsOf(DoorWest - .06f, Floor - .1f, OfficeNorth - .35f, DoorEast + .06f, DoorTop + .06f, WallBack + .35f);

    // No state at all is the untouched office.
    internal static bool OpeningOpen() =>
        MapExpansionsApi.GetWorldState(SewerDefinition.HallExpansionId) is { } state && state != OrderState
        && MapExpansionsApi.IsWorldStateApplied(SewerDefinition.HallExpansionId);

    // Where the finished hall's lamps hang, X and Z.
    internal static readonly (string Name, float X, float Z)[] Lamps =
        { ("sw", 49f, 78.4f), ("se", 53f, 78.4f), ("mw", 49f, 83.05f), ("me", 53f, 83.05f), ("nw", 49f, 87.7f), ("ne", 53f, 87.7f) };

    internal static bool InOpening(Vector3 point) => OpeningSpace.Contains(point) && OpeningOpen();

    internal static bool OverlapsOpening(Bounds bounds) => OpeningSpace.Intersects(bounds) && OpeningOpen();

    // The way through the opening, 1.15 m deep on the office's side and as far into the hall.
    private static readonly Bounds Doorway = BoundsOf(DoorWest, Floor + .02f, OfficeNorth - 1.15f, DoorEast, Floor + 2f, WallBack + 1.15f);

    internal static bool BlocksDoorway(Bounds bounds) => Doorway.Intersects(bounds) && OpeningOpen();

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the sewer hall; inspect the MapExpansions validation errors.");
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var definition = new ExpansionDefinition
        {
            Id = SewerDefinition.HallExpansionId, DisplayName = "Sewer Office north hall", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(BuildState(OrderState, 0));
        definition.WorldStates.Add(BuildState(BreachState, 1));
        definition.WorldStates.Add(BuildState(ShellState, 2));
        definition.WorldStates.Add(BuildState(CompleteState, 3));
        return definition;
    }

    // Stage 0 is the order day, 1 the breakthrough with the adit, 2 the walled hall, 3 the finished hall.
    private static WorldStateDefinition BuildState(string id, int stage)
    {
        var state = new WorldStateDefinition { Id = id };
        if (stage < 3) SiteTable(state);
        if (stage == 0) return state;

        var geometry = Kit.Boxes("sewer-hall");
        Opening(state, geometry, stage < 3 ? LintelTop : DoorTop);
        state.Moves.Add(new ObjectMoveDefinition { Id = "wall-clock", Path = Clock, Offset = ClockShift, Optional = true });
        if (stage < 3) RoughOpening(state, geometry);
        // The game's dark shell round the whole sewer runs through the rock behind the office, past the adit's end; the
        // dug hall leaves it.
        if (stage >= 2)
            state.Rules.Add(Rule("sewer-shell", "Cube.001", "Sewer shell", ObjectEffect.Cut,
                BoundsOf(HallWest - WallThickness - .05f, Floor - .25f, WallDrawn, HallEast + WallThickness + .05f, Ceiling + .3f, HallNorth + WallThickness + .05f)));
        if (stage == 1) Adit(state, geometry);
        if (stage == 2) Shell(state, geometry);
        if (stage == 3) Finished(state, geometry);
        Navigation(state, stage);
        state.Copies.Add(geometry);
        return state;
    }

    internal static void SiteTable(WorldStateDefinition state)
    {
        Kit.Table(state, "hall-kit", TableAt, 0f);
        Kit.Bucket(state, "hall-kit-bucket", new Vector3(54.6f, Floor, 69.45f), 25f);
        Kit.JerryCan(state, "hall-kit-can", new Vector3(53.2f, Floor, 69.4f), 80f);
    }

    // The cut through the north wall: the office's room mesh with the wall's collider under it, and the stain painted
    // over the place. The floor stays: the cut starts a centimetre above it. The office's room mesh is drawn from the
    // room's side only and has no faces inside the wall, so the cut's sides get brick of their own: the jambs and, where
    // the cut stops under brick, the soffit. Each stands 3 mm inside the wall, clear of the planes of the stumps and of the
    // hall's walls.
    private static void Opening(WorldStateDefinition state, CopyDefinition geometry, float top)
    {
        var cut = BoundsOf(DoorWest, Floor + .01f, OfficeNorth - .1f, DoorEast, top, WallBack + .05f);
        state.Rules.Add(Rule("north-wall", "Roon", "Sewer property", ObjectEffect.Cut, cut));
        state.Rules.Add(Rule("north-wall-stain", "Quad", "Decals 0004", ObjectEffect.Cut,
            BoundsOf(DoorWest, Floor - .1f, OfficeNorth - .1f, DoorEast, top, OfficeNorth + .1f)));
        const float inset = .003f, skin = .015f;
        Face(geometry, "reveal-west", Brick, DoorWest - skin, Floor, OfficeNorth + inset, DoorWest - inset, top, WallDrawn);
        Face(geometry, "reveal-east", Brick, DoorEast + inset, Floor, OfficeNorth + inset, DoorEast + skin, top, WallDrawn);
        Face(geometry, "reveal-head", Brick, DoorWest, top + inset, OfficeNorth + inset, DoorEast, top + skin, WallDrawn);
    }

    // Until the frame goes in, the brick stands torn at both sides and a timber lintel in the head of the cut carries
    // the brick over it; the brick lies in a heap in the office.
    private static void RoughOpening(WorldStateDefinition state, CopyDefinition geometry)
    {
        const int seed = 2207;
        Breakthrough.Stump(geometry, "bt-west", NorthWall, DoorWest, 1, StumpWidths, 2.0f, seed);
        Breakthrough.Stump(geometry, "bt-east", NorthWall, DoorEast, -1, StumpWidths, 1.1f, seed + 3);
        Breakthrough.Feet(geometry, "bt", NorthWall, DoorWest, DoorEast, StumpWidths.Sum(), seed);
        // The lintel fills the head of the cut through the wall's whole depth and sits a centimetre back from the
        // office's face; behind the wall's drawn half its brick runs on to the hall's side.
        Breakthrough.Header(geometry, "header", NorthWall, DoorWest + .004f, DoorTop, OfficeNorth + .01f, DoorEast - .004f, LintelTop - .004f, WallBack - .01f, "bt-");
        Face(geometry, "head-back", Brick, DoorWest, LintelTop, WallDrawn, DoorEast, Ceiling, WallBack);
        Kit.Rubble(state, "bt-rubble", NorthWall, 51.6f, 74.45f, .4f, seed);
    }

    // The new floors start at the office's inner face: the office's own floor ends there, and the cut wall leaves its
    // footprint open.
    // Night 1: a 3 m adit into the rock behind the opening, its roof on three timber sets, two work lamps between them
    // close to the sides, where their shades clear a head.
    private static void Adit(WorldStateDefinition state, CopyDefinition geometry)
    {
        Solid(geometry, "adit-floor", Rock, AditWest, Floor - .2f, OfficeNorth, AditEast, Floor, AditEnd + .25f);
        Solid(geometry, "adit-west", Rock, AditWest, Floor, WallDrawn, DoorWest, AditRoof + .2f, AditEnd);
        Solid(geometry, "adit-east", Rock, DoorEast, Floor, WallDrawn, AditEast, AditRoof + .2f, AditEnd);
        Solid(geometry, "adit-roof", Rock, AditWest, AditRoof, WallDrawn, AditEast, AditRoof + .2f, AditEnd + .25f);
        Solid(geometry, "adit-face", Rock, AditWest, Floor, AditEnd, AditEast, AditRoof, AditEnd + .25f);
        foreach (var (name, z) in new[] { ("a", 76.5f), ("b", 77.65f), ("c", 78.8f) })
            TimberSet(geometry, "adit-set-" + name, DoorWest, DoorEast, z, AditRoof);
        // The diggers' stations stay out from under the shades: the crew finds its spot by looking down onto the floor.
        WorkLight(state, "adit-lamp-a", DoorWest + .45f, 78.22f, AditRoof);
        WorkLight(state, "adit-lamp-b", DoorEast - .45f, 77.07f, AditRoof);
        Kit.Rubble(state, "adit-rubble", RockFace, 51.4f, 78.55f, .35f, 2213);
    }

    // Night 2: the hall is dug and walled in the office's brick up to the ceiling's height; the rock overhead still
    // rests on timber sets, the floor is bare concrete, and a scaffold stands along the east wall.
    private static void Shell(WorldStateDefinition state, CopyDefinition geometry)
    {
        Walls(geometry, finished: false);
        Solid(geometry, "hall-floor", Concrete, HallWest - WallThickness, Floor - .2f, OfficeNorth, HallEast + WallThickness, Floor, HallNorth + WallThickness);
        Solid(geometry, "hall-rock", Rock, HallWest - WallThickness, Ceiling, WallDrawn, HallEast + WallThickness, Ceiling + .25f, HallNorth + WallThickness);
        foreach (var (name, z) in new[] { ("a", 79.6f), ("b", 83.6f), ("c", 87.6f) })
            TimberSet(geometry, "hall-set-" + name, 49.4f, 52.8f, z, Ceiling, HallWest + .02f, HallEast - .02f);
        Scaffold(geometry);
        // The lamps throw their light downward, so they hang in two lines along the sides, between the timber sets, and
        // near both end walls, clear of the masons' stations; the scaffold leaves room under the east line.
        foreach (var (name, x, z) in new[] { ("a", 49.4f, 77.8f), ("b", 52.9f, 77.8f), ("c", 49.4f, 81.6f), ("d", 52.6f, 81.6f), ("e", 49.4f, 85.6f), ("f", 52.9f, 85.6f), ("g", 49.8f, 88.6f), ("h", 52.9f, 88.6f) })
            WorkLight(state, "hall-lamp-" + name, x, z, Ceiling, 4.5f);
    }

    // Night 3: the office's floor and ceiling run on, a narrow steel trim frames the opening and six of the office's bars hang
    // on the office's switch. The hall joins the office as floor space for furniture and four employees.
    private static void Finished(WorldStateDefinition state, CopyDefinition geometry)
    {
        Walls(geometry, finished: true);
        Solid(geometry, "hall-floor", OfficeFloor, HallWest - WallThickness, Floor - .2f, OfficeNorth, HallEast + WallThickness, Floor, HallNorth + WallThickness);
        Solid(geometry, "hall-ceiling", OfficeCeiling, HallWest - WallThickness, Ceiling, WallDrawn, HallEast + WallThickness, Ceiling + .2f, HallNorth + WallThickness);
        Frame(geometry);
        // The bars throw their light downward; three rows 4.65 m apart leave no end wall more than 2.35 m from a bar.
        foreach (var (name, x, z) in Lamps)
        {
            var bar = Kit.Copy("hall-bar-" + name, Bar, BarPivot, new Vector3(x, BarPivot.y, z), 0f);
            bar.LightsOn = true;
            // The office's walls take their light from the game's baked lighting; the hall's take it from the bars only,
            // so the bars reach further, to the hall's far wall.
            bar.LightRange = 6.5f;
            bar.LightSwitch = RoomSwitch;
            state.Copies.Add(bar);
        }
        state.PropertyExtensions.Add(Extension());
    }

    // The hall's walls. The south wall fills the undrawn back half of the office's north wall beside the opening and over
    // its head, so the hall's face of that wall lies at the wall's back.
    private static void Walls(CopyDefinition geometry, bool finished)
    {
        float west = HallWest - WallThickness, east = HallEast + WallThickness, north = HallNorth + WallThickness;
        Solid(geometry, "hall-wall-west", Brick, west, Floor, WallDrawn, HallWest, Ceiling, north);
        Solid(geometry, "hall-wall-east", Brick, HallEast, Floor, WallDrawn, east, Ceiling, north);
        Solid(geometry, "hall-wall-north", Brick, HallWest, Floor, HallNorth, HallEast, Ceiling, north);
        Solid(geometry, "hall-wall-south-west", Brick, HallWest, Floor, WallDrawn, DoorWest, Ceiling, WallBack);
        Solid(geometry, "hall-wall-south-east", Brick, DoorEast, Floor, WallDrawn, HallEast, Ceiling, WallBack);
        // Until the frame goes in, the timber lintel takes the head's place.
        if (finished) Solid(geometry, "hall-wall-south-head", Brick, DoorWest, DoorTop, WallDrawn, DoorEast, Ceiling, WallBack);
    }

    // A narrow steel trim round the opening on each face of the wall, 7 cm wide, lapping 5 cm onto the brick and 2 cm
    // over the brick reveal. The jambs stop under the head, so no two strips overlap.
    private static void Frame(CopyDefinition geometry)
    {
        const float onto = .05f, over = .02f, proud = .022f, gap = .003f;
        foreach (var (face, from, to) in new[] { ("office", OfficeNorth - proud, OfficeNorth - gap), ("hall", WallBack + gap, WallBack + proud) })
        {
            Face(geometry, "frame-" + face + "-west", Steel, DoorWest - onto, Floor, from, DoorWest + over, DoorTop - over, to);
            Face(geometry, "frame-" + face + "-east", Steel, DoorEast - over, Floor, from, DoorEast + onto, DoorTop - over, to);
            Face(geometry, "frame-" + face + "-head", Steel, DoorWest - onto, DoorTop - over, from, DoorEast + onto, DoorTop + onto, to);
        }
        // The threshold: the office's floor ends under the wall, the hall's starts behind it. It stands over the lowest
        // centimetre of wall that the cut leaves in the opening.
        Face(geometry, "frame-sill", Steel, DoorWest, Floor - .02f, OfficeNorth - .01f, DoorEast, Floor + .016f, WallBack + .01f);
    }

    // A timber set: two posts against the sides and a cap across under the roof. With a span given, the cap reaches
    // from wall to wall and the posts stand at the given lines.
    internal static void TimberSet(CopyDefinition geometry, string id, float west, float east, float z, float roof, float capWest = float.NaN, float capEast = float.NaN)
    {
        // The posts are a centimetre thinner than the cap, so the faces where they meet do not share a plane.
        const float half = .06f, post = .055f, cap = .15f;
        float from = float.IsNaN(capWest) ? west : capWest, to = float.IsNaN(capEast) ? east : capEast;
        Solid(geometry, id + "-cap", Timber, from, roof - cap, z - half, to, roof, z + half);
        Solid(geometry, id + "-post-west", Timber, west + .005f, Floor, z - post, west + .005f + 2 * post, roof - cap, z + post);
        Solid(geometry, id + "-post-east", Timber, east - .005f - 2 * post, Floor, z - post, east - .005f, roof - cap, z + post);
    }

    // A timber scaffold along the east wall: posts every two metres, a plank deck at 1.3 m and a rail.
    private static void Scaffold(CopyDefinition geometry)
    {
        const float inner = 54.15f, outer = HallEast - .08f, deck = Floor + 1.3f, rail = Floor + 2.3f;
        for (float z = 77.2f; z <= 88.8f; z += 2.32f)
        {
            string id = "scaffold-" + Mathf.RoundToInt(z * 10);
            Solid(geometry, id + "-inner", Timber, inner - .05f, Floor, z - .05f, inner + .05f, rail, z + .05f);
            Face(geometry, id + "-outer", Timber, outer - .05f, Floor, z - .05f, outer + .05f, deck, z + .05f);
        }
        // The deck stops half a centimetre inside the posts' outer faces, so no face of it lies in a post's plane.
        Solid(geometry, "scaffold-deck", Boards, inner - .045f, deck, 77.1f, outer + .045f, deck + .05f, 88.9f);
        Face(geometry, "scaffold-rail", Timber, inner - .04f, rail - .1f, 77.15f, inner + .04f, rail, 88.85f);
    }

    // A hanging work lamp whose shade hangs from the rock at the given height. Its light stays short and soft: the
    // office's walls cast no shadow, so a long reach would paint the office through its north wall.
    internal static void WorkLight(WorldStateDefinition state, string id, float x, float z, float roof, float range = 3.2f)
    {
        var lamp = Kit.Copy(id, WorkLamp, WorkLampTop, new Vector3(x, roof - .02f, z), WorkLampYaw, WorkLampScale);
        lamp.Exclude.Add("Cable");
        lamp.LightsOn = true;
        lamp.LightRange = range;
        lamp.LightIntensity = 1.8f;
        state.Copies.Add(lamp);
    }

    // The office's grid runs on through the opening and over the hall: column x has its centre at 47.4 + 0.5 x, row y at
    // 67.3 + 0.5 y. In the opening only the cells clear of the frame count.
    private static PropertyExtensionDefinition Extension()
    {
        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "seweroffice", GridIndex = 0 };
        for (int y = 16; y <= 17; y++)
            for (int x = 6; x <= 9; x++) extension.Tiles.Add(new GridCoordinate(x, y));
        for (int y = 18; y <= 45; y++)
            for (int x = 0; x <= 15; x++) extension.Tiles.Add(new GridCoordinate(x, y));
        Surface(extension, "hall-west", "hall-wall-west-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Right);
        Surface(extension, "hall-east", "hall-wall-east-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Left);
        Surface(extension, "hall-north", "hall-wall-north-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Back);
        Surface(extension, "hall-south-west", "hall-wall-south-west-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Front);
        Surface(extension, "hall-south-east", "hall-wall-south-east-collision", PropertySurfaceKind.Wall, PropertySurfaceFace.Front);
        Surface(extension, "hall-ceiling", "hall-ceiling-collision", PropertySurfaceKind.Roof, PropertySurfaceFace.Bottom);
        extension.Bounds.Add(BoundsOf(HallWest, Floor - .3f, OfficeNorth, HallEast, Ceiling, HallNorth));
        return extension;
    }

    internal static void Surface(PropertyExtensionDefinition extension, string id, string box, PropertySurfaceKind kind, PropertySurfaceFace face)
    {
        var surface = new PropertySurfaceDefinition { Id = id, CopyId = "sewer-hall", BoxId = box, SurfaceType = kind };
        surface.ValidFaces.Clear();
        surface.ValidFaces.Add(face);
        extension.Surfaces.Add(surface);
    }

    // The office keeps the game's walking map. The state's map starts in the opening, where MapExpansions joins the two,
    // and stays under the ceiling, so its top bakes no island.
    private static void Navigation(WorldStateDefinition state, int stage)
    {
        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        state.NavigationBounds = stage == 1
            ? BoundsOf(AditWest - .05f, Floor - .5f, OfficeNorth + .15f, AditEast + .05f, AditRoof - .2f, AditEnd + .05f)
            : BoundsOf(HallWest - WallThickness - .05f, Floor - .5f, OfficeNorth + .15f, HallEast + WallThickness + .05f, Ceiling - .3f, HallNorth + WallThickness + .05f);
        // The first two straddle the opening within MapExpansions' seam reach of 2.5 m.
        state.NavigationProbes.Add(new Vector3(51.1f, Floor, 73.9f));
        state.NavigationProbes.Add(new Vector3(51.1f, Floor, 76.2f));
        if (stage == 1) state.NavigationProbes.Add(new Vector3(51.1f, Floor, 78.2f));
        else
        {
            state.NavigationProbes.Add(new Vector3(48.4f, Floor, 88.6f));
            state.NavigationProbes.Add(new Vector3(53.8f, Floor, 88.6f));
        }
    }

    internal static ObjectRule Rule(string id, string name, string parent, ObjectEffect effect, Bounds area) =>
        new() { Id = id, Name = name, Parent = parent, Side = WorldSide.Main, Effect = effect, Area = area };
}
