using Based.Content.Bungalow;
using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.Barn;

// The greenhouse south of the barn: a glass house on a concrete base, 15 m by 6 m inside, joined to the barn by a short
// glass passage through the south wall. The order day marks the pines and puts up the foreman's table. The first night
// clears the pines, digs the floor in, sets the metal frame and saws the opening; the second glazes the frame and hangs
// the lamps.
//
// The ground rises from 0 m at the barn to more than 1 m at the south-east corner, so the floor lies in a pit: the
// terrain inside opens, and the base walls around it reach over the highest ground.
public static class BarnGreenhouse
{
    public const string ExtensionId = "barn-greenhouse";
    public const string WallExtensionId = "barn-south-wall";
    public const string OrderState = "order";
    public const string FrameState = "frame";
    public const string CompleteState = "complete";
    public const string SwitchId = "greenhouse-switch";
    public static readonly Vector3 SwitchSpot = new(PassageEast + .20f, 1.10f, North);

    internal const string Property = "@Properties/Barn";
    // A post of the barn's south wall: it has no children, and its own beam and collider stay behind.
    private const string Anchor = Property + "/BarnBuilding/Interior/VerticalBeam.017";
    private static readonly Vector3 PropertyPivot = new(191.95f, 0f, -11f);
    internal static readonly SiteKit Kit = new(Property, Anchor, PropertyPivot, 0f);

    private const string Concrete = "concrete_grey2", Glass = "window_glass_material", Metal = "metal light black";
    private const string Casing = "barn windowframe mat", Marking = "metal gasmart orange";

    // The floor lies 0.2 m over the barn's, so the volume of the walking map can start above the ground outside.
    public const float Floor = .3f;
    private const float BarnFloor = .1f;
    // The inner faces of the base walls lie on the lines of the barn's own grid.
    public const float West = 182.70f, East = 197.70f, South = -26.50f, North = -20.50f;
    private const float Thick = .3f, BaseTop = 1.3f, BaseBottom = -.4f;
    private const float WestOut = West - Thick, EastOut = East + Thick, SouthOut = South - Thick, NorthOut = North + Thick;
    // The glass stands in the middle of the base walls.
    private const float WestGlass = West - Thick * .5f, EastGlass = East + Thick * .5f, SouthGlass = South - Thick * .5f, NorthGlass = North + Thick * .5f;
    // The floor runs through the doorway in one piece and ends inside the north base wall.
    private const float FloorEnd = NorthOut - .01f;
    private const float Eave = 2.7f, Ridge = 4.5f, RidgeZ = (SouthGlass + NorthGlass) * .5f, HalfSpan = (NorthGlass - SouthGlass) * .5f;
    // The roof ends on the wall's beam: its lower bar and the beam make one solid eave.
    private const float Overhang = .05f;
    private const int Bays = 12, GableBays = 6;
    private const float Bay = (EastGlass - WestGlass) / Bays;

    // The barn's south wall and the opening in it, between a post of the wall and a window's frame.
    private const float WallOuter = -18.60f, WallInner = -18.50f;
    private const float GapWest = 192.12f, GapEast = 193.42f, GapTop = 2.40f, CasingWidth = .05f;
    private const float PassageWest = GapWest + CasingWidth, PassageEast = GapEast - CasingWidth, PassageMiddle = (GapWest + GapEast) * .5f;
    // The plinths stand a little behind the clear width, so they end inside the base walls and the casing.
    private const float Reveal = .012f;
    private const float PlinthWest = 192.07f, PlinthEast = 193.47f, PlinthTop = .45f;
    private const float PassageHead = 2.45f, PassageRoof = 2.54f;
    // The base walls end at the doorway. On their ends stand the door's posts, in the line of the glass wall like every
    // other post, and carry the header under the eave beam. The passage's glass meets them there.
    private const float PostHalf = .027f, PostWest = PlinthWest + .005f, PostEast = PlinthEast - .005f;
    // The casing covers the wall's cut edges: it reaches from the post on the west to the window's frame on the east.
    private const float CasingWest = 192.09f, CasingEast = 193.45f;

    private const float TileSize = .5f;
    private static readonly Vector3 GridOrigin = new(West + TileSize * .5f, Floor + .001f, South + TileSize * .5f);

    // Four pines stand on the greenhouse's ground; the crowns of the two behind its south wall reach over the roof.
    private static readonly Vector2[] Pines =
        { new(182.55f, -24.82f), new(186.70f, -23.54f), new(191.91f, -24.28f), new(196.99f, -25.27f), new(184.02f, -28.00f), new(192.15f, -28.15f) };
    private static readonly float[] PineGround = { .19f, .38f, .69f, .45f, .62f, .75f };
    private const int FirstOutside = 4;

    // The barn's inside in front of the opening. Its edges stay 5 cm off the grid's lines, so the tiles beside it are free.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[] { BoundsOf(192.25f, BarnFloor, WallInner, 193.65f, 2.3f, -17.55f) };
    public static readonly Bounds Site = BoundsOf(WestOut, -1f, SouthOut, EastOut, 3f, WallOuter);

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the Barn greenhouse; inspect the MapExpansions validation errors.");
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var definition = new ExpansionDefinition
        {
            Id = BarnDefinition.GreenhouseExpansionId, DisplayName = "Barn greenhouse", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(Order());
        definition.WorldStates.Add(Build(FrameState, false));
        definition.WorldStates.Add(Build(CompleteState, true));
        return definition;
    }

    // The table stands between the barn and the fence, where the greenhouse's north wall will be.
    private static WorldStateDefinition Order()
    {
        var state = new WorldStateDefinition { Id = OrderState };
        Kit.Table(state, "order-kit", new Vector3(188.5f, .01f, -20.3f), 0f);
        Kit.Bucket(state, "order-bucket", new Vector3(189.95f, .03f, -20.45f), 20f);
        Kit.Cone(state, "order-cone-west", new Vector3(183.6f, .07f, -20.4f));
        Kit.Cone(state, "order-cone-east", new Vector3(196.6f, 0f, -20.4f));
        // A painted band around each trunk that comes down.
        var marks = Kit.Boxes("order-marks");
        for (int i = 0; i < Pines.Length; i++)
            Face(marks, "band-" + i, Marking, Pines[i].x - .17f, PineGround[i] + 1.25f, Pines[i].y - .17f, Pines[i].x + .17f, PineGround[i] + 1.37f, Pines[i].y + .17f);
        state.Copies.Add(marks);
        return state;
    }

    private static WorldStateDefinition Build(string id, bool glazed)
    {
        var state = new WorldStateDefinition { Id = id };
        for (int i = 0; i < Pines.Length; i++) MapTrees.Remove(state, "pine-" + i, Pines[i].x, Pines[i].y);
        Ground(state);
        Fence(state);

        var geometry = Kit.Boxes("greenhouse-shell");
        Base(geometry);
        Walls(geometry, glazed);
        Gable(geometry, "west", WestGlass, glazed);
        Gable(geometry, "east", EastGlass, glazed);
        state.Copies.Add(Roof("south", -1, glazed));
        state.Copies.Add(Roof("north", 1, glazed));
        // The cap closes the gap between the two slopes; the beam under it carries the lamps.
        Face(geometry, "ridge-cap", Metal, WestGlass - .05f, Ridge - .015f, RidgeZ - .08f, EastGlass + .05f, Ridge + .10f, RidgeZ + .08f);
        Face(geometry, "ridge-beam", Metal, WestGlass + .01f, Ridge - .10f, RidgeZ - .035f, EastGlass - .01f, Ridge - .012f, RidgeZ + .035f);
        Passage(state, geometry, glazed);
        Opening(state, geometry, glazed);
        if (glazed) Finish(state);
        else FrameKit(state);
        Navigation(state);
        state.Copies.Add(geometry);
        return state;
    }

    // Opened ground cells reach up to one cell past the area; the base walls are thicker than that.
    private static void Ground(WorldStateDefinition state)
    {
        const float reach = .13f;
        state.Rules.Add(new ObjectRule
        {
            Id = "greenhouse-holes", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.CutHoles,
            Area = BoundsOf(West - reach, -1f, South - reach, East + reach, 2f, North + reach)
        });
        state.Rules.Add(new ObjectRule
        {
            Id = "greenhouse-grass", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.ClearDetails,
            Area = BoundsOf(WestOut - .3f, -20f, SouthOut - .3f, EastOut + .3f, 20f, NorthOut + .3f)
        });
        state.Rules.Add(new ObjectRule
        {
            Id = "passage-grass", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.ClearDetails,
            Area = BoundsOf(PlinthWest - .3f, -20f, NorthOut, PlinthEast + .3f, 20f, WallOuter)
        });
    }

    // The fence panels the greenhouse stands on go, those at its corners as a whole: the fence ends at the post of its last
    // full panel on both sides.
    private const float FenceZ = -21.10f, FenceWest = 181.5f, FenceEast = 199.5f;
    private static readonly int[] FencePanels = { 21, 16, 22, 17, 23, 18, 24, 19, 25 };

    private static void Fence(WorldStateDefinition state)
    {
        foreach (int panel in FencePanels)
            state.Rules.Add(new ObjectRule
            {
                Id = "fence-" + panel, Name = "WoodFence (" + panel + ")", Parent = "Perimeter fence", Side = WorldSide.Main, Effect = ObjectEffect.Remove,
                Area = BoundsOf(FenceWest - .5f, -1f, FenceZ - .5f, FenceEast + .5f, 3f, FenceZ + .5f)
            });
    }

    private static void Base(CopyDefinition geometry)
    {
        // Two boxes that only touch show the background through their joint. Where one can reach into the other it does.
        // Where both faces share a plane, as at the corners of the base, a block 4 mm under them closes the joint.
        const float under = .004f, reach = .09f;
        Solid(geometry, "floor", Concrete, West - .1f, BaseBottom + .1f, South - .1f, East + .1f, Floor, FloorEnd);
        // Lies just under the edge where the floor and the ramp meet: a step there would show as a dark line.
        Solid(geometry, "door-sill", Concrete, PassageWest - .055f, BaseBottom + .12f, FloorEnd - .1f, PassageEast + .055f, Floor - .004f, FloorEnd + .025f);
        Solid(geometry, "base-west", Concrete, WestOut, BaseBottom, SouthOut, West, BaseTop, NorthOut);
        Solid(geometry, "base-east", Concrete, East, BaseBottom, SouthOut, EastOut, BaseTop, NorthOut);
        Solid(geometry, "base-south", Concrete, West, BaseBottom, SouthOut, East, BaseTop, South);
        Solid(geometry, "base-north-west", Concrete, West, BaseBottom, North, PassageWest, BaseTop, NorthOut);
        Solid(geometry, "base-north-east", Concrete, PassageEast, BaseBottom, North, East, BaseTop, NorthOut);
        foreach (var (id, x) in new[] { ("west", West), ("east", East) })
        {
            Face(geometry, "base-joint-south-" + id, Concrete, x - reach, BaseBottom + under, SouthOut + under, x + reach, BaseTop - under, South - under);
            Face(geometry, "base-joint-north-" + id, Concrete, x - reach, BaseBottom + under, North + under, x + reach, BaseTop - under, NorthOut - under);
        }
        Face(geometry, "door-post-west", Metal, PostWest, BaseTop - .01f, NorthGlass - PostHalf, PassageWest - Reveal, Eave - .055f, NorthGlass + PostHalf);
        Face(geometry, "door-post-east", Metal, PassageEast + Reveal, BaseTop - .01f, NorthGlass - PostHalf, PostEast, Eave - .055f, NorthGlass + PostHalf);
        Face(geometry, "door-header", Metal, PostWest + .01f, PassageHead, NorthGlass - .022f, PostEast - .01f, Eave - .05f, NorthGlass + .022f);
        Block(geometry, "door-header-block", PostWest, PassageHead, NorthGlass - .05f, PostEast, Eave, NorthGlass + .05f);
    }

    private static float BayLine(int k) => WestGlass + k * Bay;

    // The upright glass on the base walls: posts at the roof's bars, a sill, a rail and the eave beam. Bars that cross
    // differ in depth by at least 5 mm: a smaller step shows as a dark line.
    private static void Walls(CopyDefinition geometry, bool glazed)
    {
        foreach (var (id, z) in new[] { ("south", SouthGlass), ("north", NorthGlass) })
        {
            bool north = id == "north";
            Face(geometry, id + "-eave", Metal, WestGlass + .035f, Eave - .06f, z - .032f, EastGlass - .035f, Eave - .003f, z + .032f);
            for (int k = 1; k < Bays; k++)
            {
                float x = BayLine(k);
                if (north && x > PostWest && x < PostEast) continue;
                Face(geometry, id + "-post-" + k, Metal, x - .02f, BaseTop - .01f, z - .027f, x + .02f, Eave - .055f, z + .027f);
            }
            foreach (var (part, from, to) in north
                         ? new[] { ("-west", WestGlass + .035f, PostWest + .02f), ("-east", PostEast - .02f, EastGlass - .035f) }
                         : new[] { ("", WestGlass + .035f, EastGlass - .035f) })
            {
                Face(geometry, id + part + "-sill", Metal, from, BaseTop - .012f, z - .03f, to, BaseTop + .045f, z + .03f);
                Face(geometry, id + part + "-rail", Metal, from, 2.0f, z - .022f, to, 2.03f, z + .022f);
                if (glazed) Face(geometry, id + part + "-pane", Glass, from - .012f, BaseTop + .01f, z - .008f, to + .012f, Eave - .01f, z + .008f);
                Block(geometry, id + part + "-block", from, BaseTop, z - .05f, to, Eave, z + .05f);
            }
        }
        foreach (var (id, x) in new[] { ("west", WestGlass), ("east", EastGlass) })
        {
            Face(geometry, id + "-eave", Metal, x - .032f, Eave - .058f, SouthGlass + .035f, x + .032f, Eave - .001f, NorthGlass - .035f);
            Face(geometry, id + "-sill", Metal, x - .03f, BaseTop - .013f, SouthGlass + .035f, x + .03f, BaseTop + .046f, NorthGlass - .035f);
            Face(geometry, id + "-rail", Metal, x - .022f, 2.0f, SouthGlass + .035f, x + .022f, 2.03f, NorthGlass - .035f);
            if (glazed) Face(geometry, id + "-pane", Glass, x - .008f, BaseTop + .01f, SouthGlass + .02f, x + .008f, Eave - .01f, NorthGlass - .02f);
            Block(geometry, id + "-block", x - .05f, BaseTop, SouthGlass - .05f, x + .05f, Eave, NorthGlass + .05f);
            foreach (var (corner, z) in new[] { ("south", SouthGlass), ("north", NorthGlass) })
                Face(geometry, "corner-" + corner + "-" + id, Metal, x - .037f, BaseTop - .01f, z - .037f, x + .037f, Eave - .005f, z + .037f);
        }
    }

    private static float Slope => (Ridge - Eave) / HalfSpan;
    private static float SlopeAngle => Mathf.Atan(Slope);
    // The underside of the roof's bars.
    private static float RoofAt(float z) => Ridge - Mathf.Abs(z - RidgeZ) * Slope;

    // One slope of the roof, laid out level from the ridge line and turned down about it. side is -1 for the south slope,
    // 1 for the north. The band of glass under each gable edge covers the wedges over the gable's panes; the two slopes'
    // bands cross under the ridge, so they stand 9 mm apart.
    private static CopyDefinition Roof(string id, int side, bool glazed)
    {
        var pivot = new Vector3(PropertyPivot.x, Ridge, RidgeZ);
        var roof = TurnedAbout("greenhouse-roof-" + id, pivot, Quaternion.Euler(side * SlopeAngle * Mathf.Rad2Deg, 0f, 0f));
        float cos = Mathf.Cos(SlopeAngle), length = (HalfSpan + Overhang) / cos;
        void Bar(string part, string material, float x0, float x1, float y0, float y1, float from, float to) =>
            Face(roof, part, material, x0, Ridge + y0, RidgeZ + side * from, x1, Ridge + y1, RidgeZ + side * to);
        for (int k = 0; k <= Bays; k++)
        {
            float x = BayLine(k), half = k == 0 || k == Bays ? .035f : .02f;
            Bar("rafter-" + k, Metal, x - half, x + half, 0f, .06f, 0f, length);
        }
        foreach (var (part, at) in new[] { ("purlin-high", length * .34f), ("purlin-low", length * .68f) })
            Bar(part, Metal, WestGlass, EastGlass, .008f, .052f, at - .015f, at + .015f);
        // Takes in the ends of all rafters.
        Bar("eave", Metal, WestGlass - .045f, EastGlass + .045f, -.008f, .068f, length - .04f, length + .015f);
        if (glazed) Bar("pane", Glass, WestGlass + .01f, EastGlass - .01f, .026f, .034f, .02f, length - .02f);

        // The rails run from the gable's middle post into the beam at its foot.
        float depth = 2f * HalfSpan / GableBays * Mathf.Sin(SlopeAngle);
        float railFrom = (depth + .015f) * Slope, railTo = ((Ridge - Eave) - depth * cos) / Mathf.Sin(SlopeAngle) + .004f;
        foreach (var (gable, x) in new[] { ("west", WestGlass + .013f), ("east", EastGlass - .013f) })
        {
            Bar("gable-rail-" + gable, Metal, x - .011f, x + .011f, -depth - .03f, -depth, railFrom, railTo);
            if (glazed) Bar("gable-pane-" + gable, Glass, x + side * .0045f - .003f, x + side * .0045f + .003f, -depth - .005f, .01f, side < 0 ? 0f : .012f, HalfSpan / cos - .03f);
        }
        Block(roof, "roof-block", WestGlass - .03f, Ridge, Mathf.Min(RidgeZ, RidgeZ + side * length), EastGlass + .03f, Ridge + .06f, Mathf.Max(RidgeZ, RidgeZ + side * length));
        return roof;
    }

    // A gable's uprights end inside the roof's outer rafters; the panes between them end level at the roof's lower end.
    private static void Gable(CopyDefinition geometry, string id, float x, bool glazed)
    {
        float width = 2f * HalfSpan / GableBays;
        for (int k = 0; k <= GableBays; k++)
        {
            float z = SouthGlass + k * width;
            float top = RoofAt(z) + .02f;
            if (k > 0 && k < GableBays)
            {
                Face(geometry, "gable-" + id + "-post-" + k, Metal, x - .027f, Eave - .002f, z - .02f, x + .027f, top, z + .02f);
                Face(geometry, "gable-" + id + "-foot-" + k, Metal, x - .027f, BaseTop - .01f, z - .02f, x + .027f, Eave - .055f, z + .02f);
            }
            if (!glazed || k == GableBays) continue;
            float low = Mathf.Min(RoofAt(z), RoofAt(z + width));
            if (low - Eave < .05f) continue;
            Face(geometry, "gable-" + id + "-pane-" + k, Glass, x - .0085f, Eave, z + .02f, x + .0085f, low - .002f, z + width - .02f);
        }
        Block(geometry, "gable-" + id + "-block", x - .05f, Eave, RidgeZ - HalfSpan * .5f, x + .05f, (Eave + Ridge) * .5f + .1f, RidgeZ + HalfSpan * .5f);
    }

    // The passage climbs from the barn's floor to the greenhouse's between two low concrete edges that carry its glass.
    private static void Passage(WorldStateDefinition state, CopyDefinition geometry, bool glazed)
    {
        // The ramp leaves the barn's floor 3 cm inside its edge and runs on under it, and its upper edge is the floor's.
        const float start = WallOuter + .03f, under = .12f;
        float run = start - FloorEnd, rise = Floor - BarnFloor;
        var foot = new Vector3(PassageMiddle, BarnFloor, start);
        var ramp = TurnedAbout("passage-ramp", foot, Quaternion.Euler(Mathf.Atan2(rise, run) * Mathf.Rad2Deg, 0f, 0f));
        float length = Mathf.Sqrt(run * run + rise * rise);
        Solid(ramp, "ramp", Concrete, PassageWest - .05f, foot.y - .3f, foot.z - length, PassageEast + .05f, foot.y, foot.z + under);
        state.Copies.Add(ramp);

        // Every part along the passage reaches into the barn's wall at one end. At the other it ends in the base wall up to
        // that wall's top, and over it in the door's post, which stands farther in.
        const float into = .03f;
        float south = NorthOut, north = WallOuter - .008f, post = NorthGlass + .02f;
        foreach (var (id, x0, x1) in new[] { ("west", PlinthWest, PassageWest - Reveal), ("east", PassageEast + Reveal, PlinthEast) })
        {
            float x = (x0 + x1) * .5f;
            Solid(geometry, "passage-plinth-" + id, Concrete, x0, -.27f, south - into, x1, PlinthTop, north + into);
            for (int k = 0; k < 3; k++)
            {
                float z = Mathf.Lerp(south + .015f, north - .015f, k * .5f);
                Face(geometry, "passage-post-" + id + "-" + k, Metal, x - .02f, PlinthTop - .01f, z - .025f, x + .02f, PassageHead + .002f, z + .025f);
            }
            Face(geometry, "passage-sill-" + id, Metal, x - .016f, PlinthTop - .012f, south - into + .005f, x + .016f, PlinthTop + .04f, north + into - .005f);
            // Over the base wall's top steel closes the hand's breadth between the door's post and the passage's first.
            Face(geometry, "passage-jamb-" + id, Metal, x - .014f, BaseTop - .013f, post, x + .014f, PassageHead + .004f, south + .01f);
            Face(geometry, "passage-rail-" + id, Metal, x - .008f, 1.45f, post, x + .008f, 1.48f, north + into);
            Face(geometry, "passage-head-" + id, Metal, x - .030f, PassageHead, post, x + .030f, PassageRoof - .004f, north + into + .01f);
            if (glazed)
            {
                // The pane ends inside the first post.
                Face(geometry, "passage-pane-" + id, Glass, x - .004f, PlinthTop + .01f, south + .018f, x + .004f, PassageHead + .01f, north + into - .01f);
            }
            Block(geometry, "passage-block-" + id, x0, PlinthTop, NorthGlass, x1, PassageRoof, north);
        }
        for (int k = 0; k < 3; k++)
        {
            float z = Mathf.Lerp(south + .015f, north - .015f, k * .5f);
            // The first one closes the roof up to the door's header.
            Face(geometry, "passage-roof-bar-" + k, Metal, PassageWest - .05f, PassageHead + .012f, k == 0 ? NorthGlass + .01f : z - .022f, PassageEast + .05f, PassageRoof - .01f, z + .022f);
        }
        if (glazed) Face(geometry, "passage-roof-pane", Glass, PassageWest - .04f, PassageRoof - .04f, post, PassageEast + .04f, PassageRoof - .03f, north + into);
        Block(geometry, "passage-roof-block", PlinthWest, PassageHead, NorthGlass, PlinthEast, PassageRoof, north);
    }

    // The opening in the barn's south wall. While the frame stands its edges are raw timber, then the casing of the barn's
    // own windows. The wall's cut colliders no longer take wall items, so the stretches between posts, windows and opening
    // get surfaces.
    private static void Opening(WorldStateDefinition state, CopyDefinition geometry, bool done)
    {
        state.Rules.Add(new ObjectRule
        {
            Id = "south-wall-opening", Name = "LowerWalls (1)", Parent = "BarnBuilding", Side = WorldSide.Main, Effect = ObjectEffect.Cut,
            Area = BoundsOf(GapWest, BarnFloor - .05f, WallOuter - .05f, GapEast, GapTop, WallInner + .05f)
        });
        string wood = done ? Casing : Timber;
        float outer = WallOuter - .008f, inner = WallInner + (done ? .02f : .035f);
        // The head sits on both jambs in one plane with them; a block 4 mm under their faces closes each joint.
        const float under = .004f;
        float joint = GapTop - CasingWidth;
        Solid(geometry, "opening-jamb-west", wood, CasingWest, BarnFloor - .05f, outer, PassageWest, joint, inner);
        Solid(geometry, "opening-jamb-east", wood, PassageEast, BarnFloor - .05f, outer, CasingEast, joint, inner);
        Solid(geometry, "opening-head", wood, CasingWest, joint, outer, CasingEast, GapTop + .035f, inner);
        Face(geometry, "opening-joint-west", wood, CasingWest + under, joint - .08f, outer + under, PassageWest - under, joint + .08f, inner - under);
        Face(geometry, "opening-joint-east", wood, PassageEast + under, joint - .08f, outer + under, CasingEast - under, joint + .08f, inner - under);

        var extension = new PropertyExtensionDefinition { Id = WallExtensionId, PropertyCode = "barn", GridIndex = 0 };
        const float low = .15f, high = 3.25f, sill = 1.65f;
        foreach (var (name, from, to, top) in new[]
                 {
                     ("a", 183.02f, 184.33f, high), ("a-window", 184.35f, 185.85f, sill), ("b", 185.87f, 187.28f, high),
                     ("c", 187.62f, 188.93f, high), ("c-window", 188.95f, 190.45f, sill), ("d", 190.47f, 191.78f, high),
                     ("e-window", GapEast + .03f, 194.95f, sill), ("f", 194.97f, 196.28f, high),
                     ("g", 196.62f, 198.03f, high), ("g-window", 198.05f, 199.55f, sill), ("h", 199.57f, 200.88f, high)
                 })
            WallSurfaces.Add(extension, "south-wall-" + name, PropertySurfaceFace.Front, WallInner, from, to, low, top);
        state.PropertyExtensions.Add(extension);
    }

    private static void Finish(WorldStateDefinition state)
    {
        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "barn", GridIndex = 0, GridOrigin = GridOrigin };
        int columns = Mathf.RoundToInt((East - West) / TileSize), rows = Mathf.RoundToInt((North - South) / TileSize);
        for (int x = 0; x < columns; x++)
            for (int y = 0; y < rows; y++)
                extension.Tiles.Add(new GridCoordinate(x, y));
        extension.Bounds.Add(BoundsOf(West, Floor - .3f, South, East, Ridge, WallInner));
        state.PropertyExtensions.Add(extension);

        // The barn's own lamps under the ridge beam, on a copy of the barn's switch on the base wall beside the door.
        var plate = Kit.Copy(SwitchId, Property + "/BarnBuilding/Interior/LightZone/LowerLights (1)/ModularSwitch",
            new Vector3(187.30f, 1.35f, -13.75f), SwitchSpot, -90f);
        plate.VisualOnly = false;
        state.Copies.Add(plate);
        for (int i = 0; i < 3; i++)
        {
            var lamp = Kit.Copy("greenhouse-lamp-" + i, Property + "/BarnBuilding/Interior/LightZone/LowerLights (1)/Rustic Hanging Light (2)",
                new Vector3(194.2f, 3.98f, -16.05f), new Vector3(BayLine(2 + 4 * i), Ridge - .102f, RidgeZ), 0f);
            lamp.LightsOn = true;
            lamp.LightSwitch = "copy:" + SwitchId;
            state.Copies.Add(lamp);
        }
    }

    internal static readonly Vector3 TableAt = new(190.0f, Floor, -23.3f);

    // What the crew leaves out while the frame stands: the table and the stock inside, stumps and boards outside.
    private static void FrameKit(WorldStateDefinition state)
    {
        Kit.Table(state, "frame-kit", TableAt, 0f);
        Kit.Stock(state, "frame-stock", new Vector3(195.5f, Floor, -24.4f), 78f, 8);
        // No bucket here: its model bakes a hole of 2.5 m by 1.5 m into the walking map.
        Kit.JerryCan(state, "frame-can", new Vector3(191.5f, Floor, -23.8f), 35f);
        Kit.Offcuts(state, "frame-offcuts", 187.0f, Floor, -25.3f, .4f, 311);
        Kit.Offcuts(state, "frame-sawdust", 194.4f, .01f, -19.3f, .35f, 312);
        Kit.Cone(state, "frame-cone-west", new Vector3(190.9f, .02f, -19.3f));
        Kit.Cone(state, "frame-cone-east", new Vector3(195.6f, 0f, -19.4f));
        for (int i = FirstOutside; i < Pines.Length; i++) Stump(state, "stump-" + i, new Vector3(Pines[i].x, PineGround[i], Pines[i].y));
        Kit.Offcuts(state, "chips-0", Pines[4].x + .7f, PineGround[4] + .04f, Pines[4].y - .2f, .3f, 313);
        Kit.Offcuts(state, "chips-1", Pines[5].x - .7f, PineGround[5] - .02f, Pines[5].y + .1f, .3f, 314);
    }

    // A low stump: three square blocks turned against each other make its outline round.
    internal static void Stump(WorldStateDefinition state, string id, Vector3 ground)
    {
        for (int turn = 0; turn < 3; turn++)
        {
            var block = Kit.Turned(id + "-" + turn, ground, 11f + turn * 30f);
            const float half = .16f;
            float top = ground.y + .24f + turn * .003f;
            Face(block, "bark", "Fir Common Bark", ground.x - half, ground.y - .2f - turn * .012f, ground.z - half, ground.x + half, top, ground.z + half);
            Face(block, "wood", Timber, ground.x - half + .02f, top - .01f, ground.z - half + .02f, ground.x + half - .02f, top + .010f, ground.z + half - .02f);
            if (turn == 0) Block(block, "stump-block", ground.x - half, ground.y - .2f, ground.z - half, ground.x + half, top, ground.z + half);
            state.Copies.Add(block);
        }
    }

    // The game's walking map runs over the old ground, partly under and partly over the new floor. An obstacle under the
    // floor takes the part below it away. One over people's heads takes the part above it: an obstacle carves every
    // surface that has less than an agent's height of room under it, and the new floor has more. The new map lies up to
    // 1 cm over the floor, so both obstacles end 2 cm from it. Where the old ground crosses the floor's height a strip of
    // the old map some 10 cm wide stays; a path to it ends beside it, which the game counts as reached.
    // An obstacle clears an agent's radius around itself, so the one under the floor ends before the doorway: the upper
    // end of the ramp lies lower than its top.
    // The volume of the new map starts over the ground outside and over the barn's floor, so both keep only the game's
    // map; the first two probes straddle the foot of the ramp, where MapExpansions joins the two maps.
    private const float AgentHeight = 1.9f;

    private static void Navigation(WorldStateDefinition state)
    {
        Carve(state, "carve-under", WestOut, -.6f, SouthOut, EastOut, Floor - .015f, North - .05f);
        Carve(state, "carve-over", WestOut, Floor + AgentHeight + .02f, SouthOut, EastOut, Floor + AgentHeight + 1.5f, NorthOut);
        Carve(state, "carve-passage", PlinthWest, -.6f, North - .1f, PlinthEast, .06f, WallOuter - .05f);
        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        state.NavigationBounds = BoundsOf(WestOut, .16f, SouthOut, EastOut, Floor + 2.4f, WallOuter);
        state.NavigationProbes.Add(new Vector3(PassageMiddle, BarnFloor, -18.0f));
        state.NavigationProbes.Add(new Vector3(PassageMiddle, .23f, -19.7f));
        state.NavigationProbes.Add(new Vector3(PassageMiddle, Floor, -21.2f));
        state.NavigationProbes.Add(new Vector3(West + .6f, Floor, South + .6f));
        state.NavigationProbes.Add(new Vector3(East - .6f, Floor, South + .6f));
        state.NavigationProbes.Add(new Vector3(West + .6f, Floor, North - .6f));
        state.NavigationProbes.Add(new Vector3(East - .6f, Floor, North - .6f));
    }

    // MapExpansions fits an obstacle around a copy's visible parts when it has no collider, so two specks in opposite
    // corners give it its size without a block anyone could walk into. The specks lie inside the concrete or in the glass
    // line's corners.
    internal static void Carve(WorldStateDefinition state, string id, float x0, float y0, float z0, float x1, float y1, float z1)
    {
        var carve = Kit.Boxes(id);
        carve.Obstacle = true;
        Face(carve, "low", Metal, x0, y0, z0, x0 + .01f, y0 + .01f, z0 + .01f);
        Face(carve, "high", Metal, x1 - .01f, y1 - .01f, z1 - .01f, x1, y1, z1);
        state.Copies.Add(carve);
    }

    // A copy of the anchor whose boxes are given level in world coordinates and turned about pivot.
    internal static CopyDefinition TurnedAbout(string id, Vector3 pivot, Quaternion turn) => new()
    {
        Id = id, Template = Anchor, Frame = Property, OwnMesh = false, Obstacle = false,
        At = new LocalPoint(pivot - turn * (pivot - PropertyPivot), 0f), Tilt = turn.eulerAngles
    };
}
