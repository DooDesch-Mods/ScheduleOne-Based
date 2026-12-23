using Based.Content.Bungalow;
using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.Barn;

// A plank shed of 18 m by 3 m along the barn's north wall, under the eave of its roof. A doorway in that wall leads into
// it. On the order day a pine beside it comes down. The first night pours the floor and sets posts and rafters, the
// second closes the walls, lays the roof and hangs the lamps.
//
// Its floor lies level with the barn's. Boxes whose faces share a plane meet exactly, with a block 4 mm under the joint.
public static class BarnLeanTo
{
    public const string ExtensionId = "barn-lean-to";
    public const string WallExtensionId = "barn-north-wall";
    public const string OrderState = "order";
    public const string FrameState = "frame";
    public const string CompleteState = "complete";
    public const string SwitchId = "lean-to-switch";
    public static readonly Vector3 SwitchSpot = new(193.72f, Floor + 1.30f, WallOuter);

    private const string Property = BarnGreenhouse.Property;
    private static SiteKit Kit => BarnGreenhouse.Kit;

    private const string Concrete = "concrete_grey2", Roofing = "wood planks black mat", Casing = "barn windowframe mat", FenceWood = "wood_mediumbrown";
    private const string Marking = "metal gasmart orange";

    public const float Floor = .1f;
    // The barn's north wall, and the shed's inner faces: 36 by 6 tiles.
    private const float WallInner = -3.50f, WallOuter = -3.40f;
    public const float West = 182.90f, East = 200.90f, South = WallOuter, North = -.40f;
    // The plank walls stand on a kerb of concrete, a little behind its inner edge.
    private const float KerbTop = .24f, KerbBottom = -.4f, Kerb = .28f;
    private const float WestOut = West - Kerb, EastOut = East + Kerb, NorthOut = North + Kerb;
    private const float WallIn = .015f, WallThick = .10f;

    // The roof falls north from under the barn's eave. RoofAt is the underside of its boards.
    private const float RoofZ = WallOuter - .01f, RoofY = 3.24f, Fall = 11.5f, RoofRun = 3.46f;
    private static float RoofAt(float z) => RoofY - (z - RoofZ) * Mathf.Tan(Fall * Mathf.Deg2Rad);
    private const float RafterDepth = .11f, RafterHalf = .035f;
    private const int Bays = 12;
    private static float RafterX(int k) => Mathf.Lerp(West + .05f, East - .05f, k / (float)Bays);

    // The doorway mirrors the one to the greenhouse: between a post of the barn's wall and a window's frame.
    private const float GapWest = 192.12f, GapEast = 193.42f, GapTop = 2.40f, CasingWidth = .05f;
    private const float DoorWest = GapWest + CasingWidth, DoorEast = GapEast - CasingWidth, DoorMiddle = (GapWest + GapEast) * .5f;
    private const float CasingWest = 192.09f, CasingEast = 193.45f;

    // The middles of three of the barn's windows in the north wall; the frame laps over the opening's edges.
    private static readonly float[] Windows = { 186.40f, 191.90f, 197.40f };
    private const float WindowY = 1.62f, WindowHalfX = .70f, WindowHalfY = .55f;

    private const float TileSize = .5f;
    private static readonly Vector3 GridOrigin = new(West + TileSize * .5f, Floor + .001f, South + TileSize * .5f);

    private static readonly Vector2 Pine = new(191.55f, 1.01f);
    private const float PineGround = .12f;

    // The barn's inside in front of the doorway. Its edges stay 5 cm off the grid's lines.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[] { BoundsOf(192.25f, Floor, -4.45f, 193.65f, 2.3f, WallInner) };
    public static readonly Bounds Site = BoundsOf(WestOut, -1f, WallOuter, EastOut, 3f, NorthOut);

    internal static readonly Vector3 OrderTable = new(187.0f, .03f, -2.35f), FrameTable = new(186.5f, Floor, -1.9f);

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the Barn lean-to; inspect the MapExpansions validation errors.");
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var definition = new ExpansionDefinition
        {
            Id = BarnDefinition.LeanToExpansionId, DisplayName = "Barn lean-to", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(Order());
        definition.WorldStates.Add(Build(FrameState, false));
        definition.WorldStates.Add(Build(CompleteState, true));
        return definition;
    }

    private static WorldStateDefinition Order()
    {
        var state = new WorldStateDefinition { Id = OrderState };
        Kit.Table(state, "lean-to-order", OrderTable, 0f);
        Kit.Cone(state, "lean-to-order-cone-west", new Vector3(183.4f, .05f, -1.6f));
        Kit.Cone(state, "lean-to-order-cone-east", new Vector3(200.4f, .06f, -1.8f));
        var marks = Kit.Boxes("lean-to-order-marks");
        Face(marks, "band", Marking, Pine.x - .17f, PineGround + 1.25f, Pine.y - .17f, Pine.x + .17f, PineGround + 1.37f, Pine.y + .17f);
        state.Copies.Add(marks);
        return state;
    }

    private static WorldStateDefinition Build(string id, bool done)
    {
        var state = new WorldStateDefinition { Id = id };
        MapTrees.Remove(state, "lean-to-pine", Pine.x, Pine.y);
        Ground(state);
        var g = Kit.Boxes("lean-to-shell");
        Fence(state, g);
        Base(g);
        if (done) Walls(state, g);
        else Posts(g);
        Doorway(state, g, done);
        state.Copies.Add(g);
        state.Copies.Add(Roof(done));
        if (done) Finish(state);
        else FrameKit(state);
        Navigation(state);
        return state;
    }

    // Opened ground cells reach up to one cell past the area; the kerb is thicker than that.
    private static void Ground(WorldStateDefinition state)
    {
        const float reach = .13f;
        state.Rules.Add(new ObjectRule
        {
            Id = "lean-to-holes", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.CutHoles,
            Area = BoundsOf(West - reach, -1f, WallOuter + .15f, East + reach, 2f, North + reach)
        });
        state.Rules.Add(new ObjectRule
        {
            Id = "lean-to-grass", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.ClearDetails,
            Area = BoundsOf(WestOut - .3f, -20f, WallInner, EastOut + .3f, 20f, NorthOut + .3f)
        });
    }

    // The fence along the north side stands where the shed goes. Its boards run on from the last full panel to the kerb.
    private const float FenceZ = -.90f, FenceStart = 181.5f, FenceEnd = 201.5f;

    private static void Fence(WorldStateDefinition state, CopyDefinition g)
    {
        // The area starts inside the first panel: a rule's name also fits numbered neighbors, and the panel west of it stays.
        for (int panel = 0; panel < 10; panel++)
            state.Rules.Add(new ObjectRule
            {
                Id = "lean-to-fence-" + panel, Name = panel == 0 ? "WoodFence" : "WoodFence (" + panel + ")", Parent = "Perimeter fence",
                Side = WorldSide.Main, Effect = ObjectEffect.Remove, Area = BoundsOf(FenceStart + .15f, -1f, FenceZ - .5f, FenceEnd + .1f, 3f, FenceZ + .5f)
            });
        const float start = FenceStart - .03f;
        // Up to the plank wall over the kerb, and the lowest board into the kerb.
        float end = West - WallIn - WallThick + .02f;
        Face(g, "fence-low", FenceWood, start, .002f, FenceZ - .011f, WestOut + .03f, .10f, FenceZ + .011f);
        Face(g, "fence-middle", FenceWood, start, .502f, FenceZ - .011f, end, .60f, FenceZ + .011f);
        Face(g, "fence-high", FenceWood, start, 1.002f, FenceZ - .011f, end, 1.105f, FenceZ + .011f);
        Face(g, "fence-top", FenceWood, start, 1.10f, FenceZ - .088f, end, 1.128f, FenceZ + .088f);
        Block(g, "fence-block", start, 0f, FenceZ - .08f, WestOut, 1.13f, FenceZ + .08f);
    }

    private static void Base(CopyDefinition g)
    {
        const float under = .004f, reach = .09f;
        Solid(g, "floor", Concrete, West - .1f, KerbBottom + .1f, WallOuter, East + .1f, Floor, North + .1f);
        // The shed's floor and the barn's meet in the doorway in one plane.
        Face(g, "joint-floor", Concrete, DoorWest - .04f, -.05f, WallOuter - .1f, DoorEast + .04f, Floor - under, WallOuter + .1f);
        Solid(g, "kerb-west", Concrete, WestOut, KerbBottom, WallOuter + .004f, West, KerbTop, NorthOut);
        Solid(g, "kerb-east", Concrete, East, KerbBottom, WallOuter + .004f, EastOut, KerbTop, NorthOut);
        Solid(g, "kerb-north", Concrete, West, KerbBottom, North, East, KerbTop, NorthOut);
        foreach (var (id, x) in new[] { ("west", West), ("east", East) })
            Face(g, "joint-kerb-" + id, Concrete, x - reach, KerbBottom + under, North + under, x + reach, KerbTop - under, NorthOut - under);
    }

    private const float NorthIn = North + WallIn, NorthWall = NorthIn + WallThick;
    private const float WestIn = West - WallIn, WestWall = WestIn - WallThick, EastIn = East + WallIn, EastWall = EastIn + WallThick;

    // While the frame stands, posts carry a plate under the rafters. The plank walls take their place.
    private static void Posts(CopyDefinition g)
    {
        const float half = .035f, middle = NorthIn + WallThick * .5f;
        for (int k = 0; k <= Bays; k++)
        {
            float x = k == 0 ? WestIn - WallThick * .5f : k == Bays ? EastIn + WallThick * .5f : RafterX(k);
            Face(g, "post-" + k, Timber, x - half, KerbTop - .02f, middle - half, x + half, RoofAt(middle) - .06f, middle + half);
            Block(g, "post-block-" + k, x - half, KerbTop, middle - half, x + half, RoofAt(middle), middle + half);
        }
        Face(g, "plate", Timber, WestWall + .01f, RoofAt(middle) - .10f, middle - .045f, EastWall - .01f, RoofAt(middle) + .012f, middle + .045f);
        foreach (var (id, x) in new[] { ("west", WestIn - WallThick * .5f), ("east", EastIn + WallThick * .5f) })
            foreach (float z in new[] { WallOuter + .06f, -1.90f })
            {
                Face(g, "gable-post-" + id + "-" + z, Timber, x - half, KerbTop - .02f, z - half, x + half, RoofAt(z) + .012f, z + half);
                Block(g, "gable-post-block-" + id + "-" + z, x - half, KerbTop, z - half, x + half, RoofAt(z), z + half);
            }
    }

    private static void Walls(WorldStateDefinition state, CopyDefinition g)
    {
        const float under = .004f, bottom = KerbTop - .03f, reach = .1f;
        float low = WindowY - WindowHalfY, high = WindowY + WindowHalfY, top = RoofAt(NorthIn) + .012f;
        // The north wall: a strip under the windows, one over them and the stretches between them, all in one plane.
        Solid(g, "wall-north-low", Boards, WestWall, bottom, NorthIn, EastWall, low, NorthWall);
        Solid(g, "wall-north-high", Boards, WestWall, high, NorthIn, EastWall, top, NorthWall);
        float from = WestWall;
        for (int i = 0; i <= Windows.Length; i++)
        {
            float to = i == Windows.Length ? EastWall : Windows[i] - WindowHalfX;
            Solid(g, "wall-north-" + i, Boards, from, low, NorthIn, to, high, NorthWall);
            foreach (var (id, y) in new[] { ("low", low), ("high", high) })
                Face(g, "joint-north-" + id + "-" + i, Boards, from + under, y - reach, NorthIn + under, to - under, y + reach, NorthWall - under);
            if (i == Windows.Length) break;
            from = Windows[i] + WindowHalfX;
            state.Copies.Add(Kit.Copy("lean-to-window-" + i, Property + "/BarnBuilding/LowerWalls/WindowFrame", new Vector3(189.70f, 2.30f, -3.45f),
                new Vector3(Windows[i], WindowY, NorthIn + WallThick * .5f), 0f));
            Block(g, "window-block-" + i, Windows[i] - WindowHalfX, low, NorthIn, Windows[i] + WindowHalfX, high, NorthWall);
        }
        // The gables rise with the roof in planks 20 cm wide; each ends inside the roof. A second row 4 mm behind both
        // faces, shifted by half a plank, closes their joints.
        foreach (var (id, x0, x1) in new[] { ("west", WestWall, WestIn), ("east", EastIn, EastWall) })
        {
            const float plank = .2f, start = WallOuter - .01f;
            int count = Mathf.CeilToInt((NorthIn + .02f - start) / plank);
            for (int k = 0; k < count; k++)
            {
                float a = start + k * plank, b = Mathf.Min(a + plank, NorthIn + .02f);
                Face(g, "gable-" + id + "-" + k, Boards, x0, bottom, a, x1, RoofAt(a) + .02f, b);
                float c = a + plank * .5f, d = Mathf.Min(c + plank, NorthIn + .02f);
                if (c < NorthIn) Face(g, "gable-back-" + id + "-" + k, Boards, x0 + under, bottom + under, c, x1 - under, RoofAt(c) + .02f, d);
            }
            Block(g, "gable-block-" + id, x0, KerbTop, WallOuter, x1, RoofAt(NorthIn), NorthIn);
            Block(g, "gable-block-high-" + id, x0, RoofAt(NorthIn), WallOuter, x1, RoofAt(-1.9f), -1.9f);
        }
        // Boards over the outer corners.
        foreach (var (id, x, side) in new[] { ("west", WestWall, -1f), ("east", EastWall, 1f) })
        {
            float near = x - side * .09f, far = x + side * .018f, back = x + side * .014f;
            Face(g, "corner-north-" + id, Casing, Mathf.Min(near, back), bottom, NorthWall - .02f, Mathf.Max(near, back), RoofAt(NorthWall) + .006f, NorthWall + .018f);
            Face(g, "corner-side-" + id, Casing, Mathf.Min(x - side * .02f, far), bottom, NorthWall - .10f, Mathf.Max(x - side * .02f, far), RoofAt(NorthWall) + .012f, NorthWall + .010f);
        }
    }

    // The roof is laid out level from its upper edge in the barn's wall and turned down about it.
    private static CopyDefinition Roof(bool done)
    {
        var pivot = new Vector3((West + East) * .5f, RoofY, RoofZ);
        var roof = BarnGreenhouse.TurnedAbout("lean-to-roof", pivot, Quaternion.Euler(Fall, 0f, 0f));
        float cos = Mathf.Cos(Fall * Mathf.Deg2Rad), wall = (NorthIn + WallThick * .5f - RoofZ) / cos;
        void Bar(string id, string material, float x0, float x1, float y0, float y1, float from, float to) =>
            Face(roof, id, material, x0, RoofY + y0, RoofZ + from, x1, RoofY + y1, RoofZ + to);
        // The rafters end in the north wall; until that stands they reach over its plate.
        for (int k = 0; k <= Bays; k++)
            Bar("rafter-" + k, Timber, RafterX(k) - RafterHalf, RafterX(k) + RafterHalf, -RafterDepth, .01f, 0f, done ? wall : wall + .14f);
        Bar("ledger", Timber, West + .01f, East - .01f, -.17f, .012f, 0f, .065f);
        if (!done) return roof;
        const float side = .16f;
        float x0 = WestWall - side, x1 = EastWall + side;
        Bar("boards", Boards, x0, x1, 0f, .045f, 0f, RoofRun);
        // Thick: the sun's shadow map leaves the last 20 cm behind a caster lit, which drew a bright strip along the
        // wall's top under a thin roof.
        Bar("roofing", Roofing, x0 - .02f, x1 + .02f, .04f, .20f, 0f, RoofRun + .03f);
        Bar("fascia-north", Casing, x0 - .012f, x1 + .012f, -.085f, .165f, RoofRun - .012f, RoofRun + .014f);
        foreach (var (id, a, b) in new[] { ("west", x0 - .014f, x0 + .012f), ("east", x1 - .012f, x1 + .014f) })
            Bar("fascia-" + id, Casing, a, b, -.080f, .170f, .02f, RoofRun + .008f);
        Block(roof, "roof-block", x0, RoofY, RoofZ + .05f, x1, RoofY + .19f, RoofZ + RoofRun);
        return roof;
    }

    // The opening in the barn's north wall, raw timber while the frame stands, then the casing of the barn's windows. The
    // wall's cut colliders no longer take wall items, so its free stretches get surfaces.
    private static void Doorway(WorldStateDefinition state, CopyDefinition g, bool done)
    {
        // The game keeps a second, switched-off north wall under Interior. The cut would draw a copy of that one too.
        state.Rules.Add(new ObjectRule
        {
            Id = "north-wall-unused", Name = "LowerWalls", Parent = "Interior", Side = WorldSide.Main, Effect = ObjectEffect.Hide,
            Area = BoundsOf(GapWest, Floor - .05f, WallInner - .05f, GapEast, GapTop, WallOuter + .05f)
        });
        state.Rules.Add(new ObjectRule
        {
            Id = "north-wall-opening", Name = "LowerWalls", Parent = "BarnBuilding", Side = WorldSide.Main, Effect = ObjectEffect.Cut,
            Area = BoundsOf(GapWest, Floor - .05f, WallInner - .05f, GapEast, GapTop, WallOuter + .05f)
        });
        string wood = done ? Casing : Timber;
        const float under = .004f, joint = GapTop - CasingWidth;
        float inner = WallInner - (done ? .02f : .035f), outer = WallOuter + (done ? .02f : .035f);
        Solid(g, "door-jamb-west", wood, CasingWest, Floor - .05f, inner, DoorWest, joint, outer);
        Solid(g, "door-jamb-east", wood, DoorEast, Floor - .05f, inner, CasingEast, joint, outer);
        Solid(g, "door-head", wood, CasingWest, joint, inner, CasingEast, GapTop + .035f, outer);
        Face(g, "door-joint-west", wood, CasingWest + under, joint - .08f, inner + under, DoorWest - under, joint + .08f, outer - under);
        Face(g, "door-joint-east", wood, DoorEast + under, joint - .08f, inner + under, CasingEast - under, joint + .08f, outer - under);

        var extension = new PropertyExtensionDefinition { Id = WallExtensionId, PropertyCode = "barn", GridIndex = 0 };
        const float low = .15f, high = 3.25f, sill = 1.65f;
        foreach (var (name, from, to, top) in new[]
                 {
                     ("a", 183.02f, 184.33f, high), ("a-window", 184.35f, 185.85f, sill), ("b", 185.87f, 187.28f, high),
                     ("c", 187.62f, 188.93f, high), ("c-window", 188.95f, 190.45f, sill), ("d", 190.47f, 191.78f, high),
                     ("e-window", GapEast + .03f, 194.95f, sill), ("f", 194.97f, 196.28f, high),
                     ("g", 196.62f, 198.03f, high), ("g-window", 198.05f, 199.55f, sill), ("h", 199.57f, 200.88f, high)
                 })
            WallSurfaces.Add(extension, "north-wall-" + name, PropertySurfaceFace.Back, WallInner, from, to, low, top);
        state.PropertyExtensions.Add(extension);
    }

    private static void Finish(WorldStateDefinition state)
    {
        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "barn", GridIndex = 0, GridOrigin = GridOrigin };
        int columns = Mathf.RoundToInt((East - West) / TileSize), rows = Mathf.RoundToInt((North - South) / TileSize);
        for (int x = 0; x < columns; x++)
            for (int y = 0; y < rows; y++)
                extension.Tiles.Add(new GridCoordinate(x, y));
        // Into the kerb: an employee's spot at the last row of tiles lies exactly on the room's edge.
        extension.Bounds.Add(BoundsOf(West, Floor - .3f, WallInner, East, RoofY, North + .05f));
        const float low = Floor + .18f, high = 2.45f, sill = WindowY - WindowHalfY - .12f;
        WallSurfaces.Add(extension, "lean-to-west", PropertySurfaceFace.Right, WestIn, South + .05f, North - .05f, low, high);
        WallSurfaces.Add(extension, "lean-to-east", PropertySurfaceFace.Left, EastIn, South + .05f, North - .05f, low, high);
        WallSurfaces.Add(extension, "lean-to-north-sill", PropertySurfaceFace.Back, NorthIn, West + .05f, East - .05f, low, sill);
        float from = West + .05f;
        for (int i = 0; i <= Windows.Length; i++)
        {
            float to = i == Windows.Length ? East - .05f : Windows[i] - WindowHalfX - .10f;
            WallSurfaces.Add(extension, "lean-to-north-" + i, PropertySurfaceFace.Back, NorthIn, from, to, sill + .02f, high);
            if (i < Windows.Length) from = Windows[i] + WindowHalfX + .10f;
        }
        state.PropertyExtensions.Add(extension);

        // The barn's own switch on its wall beside the doorway, and six of its lamps under every other rafter.
        var plate = Kit.Copy(SwitchId, Property + "/BarnBuilding/Interior/LightZone/LowerLights (1)/ModularSwitch",
            new Vector3(187.30f, 1.35f, -13.75f), SwitchSpot, 90f);
        plate.VisualOnly = false;
        state.Copies.Add(plate);
        for (int i = 0; i < 6; i++)
        {
            float x = RafterX(1 + 2 * i), z = -1.85f;
            var lamp = Kit.Copy("lean-to-lamp-" + i, Property + "/BarnBuilding/Interior/LightZone/LowerLights (1)/Rustic Hanging Light (2)",
                new Vector3(194.2f, 3.98f, -16.05f), new Vector3(x, RoofAt(z) - RafterDepth + .004f, z), 0f, .6f);
            lamp.LightsOn = true;
            lamp.LightSwitch = "copy:" + SwitchId;
            state.Copies.Add(lamp);
        }
    }

    private static void FrameKit(WorldStateDefinition state)
    {
        Kit.Table(state, "lean-to-kit", FrameTable, 0f);
        Kit.Stock(state, "lean-to-stock", new Vector3(197.6f, Floor, -1.25f), 4f, 8);
        Kit.JerryCan(state, "lean-to-can", new Vector3(188.9f, Floor, -.85f), 40f);
        Kit.Offcuts(state, "lean-to-offcuts", 194.6f, Floor, -2.6f, .4f, 511);
        BarnGreenhouse.Stump(state, "lean-to-stump", new Vector3(Pine.x, PineGround, Pine.y));
        Kit.Offcuts(state, "lean-to-chips", Pine.x + .7f, PineGround - .01f, Pine.y - .1f, .3f, 512);
    }

    // Like the greenhouse's: an obstacle under the floor takes the game's map of the old ground below it away, one over
    // head height the part above it. The barn's floor keeps the game's map up to its wall; the first two probes straddle
    // the doorway, where MapExpansions joins the two.
    private static void Navigation(WorldStateDefinition state)
    {
        const float height = 1.9f;
        BarnGreenhouse.Carve(state, "lean-to-carve-under", WestOut + .02f, -.35f, WallOuter + .32f, EastOut - .02f, Floor - .015f, NorthOut - .02f);
        // Its specks stand inside the gables. While there are no walls the new map climbs onto the kerb, 14 cm over the
        // floor, and the obstacle takes every polygon with a corner less than an agent's height below it, so it hangs 20 cm
        // over head height.
        BarnGreenhouse.Carve(state, "lean-to-carve-over", WestWall + .03f, Floor + height + .20f, WallOuter + .32f, EastWall - .03f, 2.5f, NorthIn);
        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        // The bake counts heights in steps of 5 cm from the bottom of its bounds. The floor lies between two steps, not on
        // one, where rounding would lift some corners into the obstacle overhead.
        state.NavigationBounds = BoundsOf(WestOut, Floor - .19f, -4.0f, EastOut, Floor + 2.3f, NorthOut);
        state.NavigationExistingFloor.Add(BoundsOf(182.5f, Floor, -4.2f, 201.3f, .9f, WallInner + .02f));
        state.NavigationProbes.Add(new Vector3(DoorMiddle, Floor, -4.3f));
        state.NavigationProbes.Add(new Vector3(DoorMiddle, Floor, -2.7f));
        foreach (float x in new[] { West + .6f, East - .6f })
            foreach (float z in new[] { South + .6f, North - .6f })
                state.NavigationProbes.Add(new Vector3(x, Floor, z));
    }
}
