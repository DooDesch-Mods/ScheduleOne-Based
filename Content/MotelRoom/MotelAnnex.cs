using Based.Content.Bungalow;
using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;

namespace Based.Content.MotelRoom;

// The annex on the lawn south of the motel room: one more motel unit with its end cap, built like the units of the row.
// Its parts are copies of the room's unit, interior and colliders and of the motel's end cap and step, moved one unit
// south, so walls, roof, deck and floor come from the motel's own meshes. The old end cap stays as the wall between
// annex and room and opens at the foot of the bed. The pine south of Donna's office is gone before the site table goes up
// where it stood. On the order day two woodcutters fell the four pines in the annex's way; the
// first night clears the lawn and moves the skip bin, the second pours the base and stands the studs, the third puts up
// the unit and breaks through the end wall, the fourth fits door, frames, switch and lamp.
public static class MotelAnnex
{
    public const string ExtensionId = "motel-annex";
    public const string FellingState = "felling";
    public const string ClearingState = "clearing";
    public const string FoundationState = "foundation";
    public const string WallsState = "walls";
    public const string CompleteState = "complete";

    private const string Property = "@Properties/MotelRoom";
    private const string Room = Property + "/MotelRoom/";
    private const string Unit = Room + "Motel Unit/Motel unit/";
    private const string Motel = "Map/Hyland Point/Region_Northtown/Motel/";
    // The room's door step. Its two cubes are colliders that would stand where the copy lands, and its two quads are the
    // treads, drawn from the scene's static batch: a second copy of them would hide one of the two.
    private const string Anchor = Room + "Step";
    private static readonly Vector3 PropertyPivot = new(-70f, 0f, 84f);
    private const float PropertyYaw = 90f;
    private static readonly SiteKit Kit = new(Property, Anchor, PropertyPivot, PropertyYaw, "Cube", "Cube (1)", "Quad", "Quad (1)");

    // One unit of the row south: the room's unit spans z 81.30..87.02, its copy 75.58..81.30.
    private static readonly Vector3 UnitShift = new(0f, 0f, -5.72f);

    internal const float Floor = .72f;
    internal const float Ceiling = 3.52f;
    // Inner faces of the copied unit. North is the outer face of the old end cap, which stays as the annex's north wall.
    internal const float West = -73.89f;
    private const float East = -67.893f, South = 75.94f, North = 80.69f;
    internal const float EastFace = East;
    // The annex's north wall as the player sees it: the copied unit's own wallpaper, a quarter metre in front of the old
    // end cap's face.
    internal const float NorthFace = 80.94f;
    // Outer faces: the unit's west wall and front, and the copied end cap's south face.
    private const float WestOut = -74.23f, EastOut = -67.79f, SouthOut = 74.97f;
    // The face of the plinth under the west wall, 2 mm behind the brick band's face at x -74.3058.
    internal const float BandWest = -74.3058f + .002f;
    // The deck in front of the unit runs up to the west wall of Donna's office.
    private const float DeckWest = -68.13f, DeckEast = OfficeWall, DeckTop = .72f;
    // The west face of Donna's office, and the south end of the office in the world's coordinates.
    private const float OfficeWall = -65.53f, OfficeSouth = 74.0f;
    // The annex's door, where the room's own door stands one unit further north.
    private const float DoorSouth = 76.60f, DoorNorth = 77.65f, DoorTop = 2.81f;
    // The breakthrough at the foot of the bed: 1.5 m wide, half a metre clear of the front wall, its head 0.52 m under
    // the ceiling. RoomWall is the room's face of the end wall.
    internal const float GapWest = -69.893f, GapEast = -68.393f, GapTop = 3.0f, RoomWall = 81.66f;

    // Plinth: the textured red brick of the motel's base band. Two loaded materials are named "Brick", this one and a
    // flat one without a texture; MapExpansions picks the textured one of same-named materials.
    private const string Concrete = "concrete_grey2", Plinth = "Brick", Plaster = "Plaster1", Trim = "wood_mediumbrown";
    private const string Wallpaper = "wallpaper light yellow";

    // The end wall as the breakthrough helper sees it: the brick of the old end cap and the copied unit's wall, the
    // annex's wallpaper on its south face and the room's on its north face, the room's skirting on the room's face.
    private static readonly WallSpec EndWall = new(true, NorthFace, RoomWall, true, Floor,
        Plinth, 1f, Wallpaper, 1f, Wallpaper, 1f, Trim, Floor + .1f, 1f, SiteKit.Timber, 1f);
    // The torn brick stands inside the opening, so its columns are narrower than in the Sweatshop's wide walls: each
    // stump is about 0.27 m, and about 0.9 m stays clear between them, wide enough for the navmesh to join both sides.
    internal static readonly float[] StumpWidths = Content.Breakthrough.StumpWidths.Select(w => w * .32f).ToArray();

    // The annex's own grid, turned like the room's grid 0: tile (x, y) has its centre at (-73.643 + 0.5 y, 80.69 - 0.5 x),
    // so its edges lie on the annex's walls. The room's grid would leave a 22 cm strip, since the row's unit length of
    // 5.72 m is no multiple of a tile.
    private const int GridIndex = 0;
    private static readonly Vector3 GridOrigin = new(West + .247f, .721f, NorthFace - .25f);
    private const int TileXMin = 0, TileXMax = 9, TileYMin = 0, TileYMax = 11;

    public static readonly Bounds Annex = BoundsOf(West, .4f, South, East, Ceiling, NorthFace);
    // The inner side of the end wall at the foot of the bed, where the breakthrough goes, up to the front wall.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[] { BoundsOf(-72f, Floor, RoomWall, -67.9f, Ceiling, 82.9f) };

    // The four pines in the annex's footprint and on the skip bin's new place.
    internal static readonly Vector2[] Pines = { new(-75.36f, 76.11f), new(-76.57f, 79.18f), new(-68.39f, 74.51f), new(-73.64f, 73.36f) };
    // The pine on the lawn south of Donna's office, where the site table stands from the order day on.
    internal static readonly Vector2 TablePine = new(-67.93f, 70.55f);

    // The room's switch beside its door, copied beside the annex's door; it switches the annex's lamp only.
    public const string SwitchId = "annex-switch";

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the motel annex; inspect the MapExpansions validation errors.");
        MotelDoors.Init();
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var definition = new ExpansionDefinition
        {
            Id = MotelDefinition.ExpansionId, DisplayName = "Motel annex", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(BuildState(FellingState, 0));
        definition.WorldStates.Add(BuildState(ClearingState, 1));
        definition.WorldStates.Add(BuildState(FoundationState, 2));
        definition.WorldStates.Add(BuildState(WallsState, 3));
        definition.WorldStates.Add(BuildState(CompleteState, 4));
        definition.WorldStates.Add(BuildState(MotelCellar.DigState, 4, MotelCellar.Dig));
        definition.WorldStates.Add(BuildState(MotelCellar.ShellState, 4, MotelCellar.Walls));
        definition.WorldStates.Add(BuildState(MotelCellar.State, 4, MotelCellar.Done));
        for (int i = 0; i < MotelTunnel.States.Length; i++)
            definition.WorldStates.Add(BuildState(MotelTunnel.States[i], 4, MotelCellar.Done, i + 1));
        return definition;
    }

    // Stage 0 is the order day, 1 the cleared lawn, 2 the base with the studs, 3 the unit with the breakthrough, 4 the
    // finished annex. A cellar stage above 0 builds the hidden cellar into the finished annex (MotelCellar), a tunnel
    // stage above 0 Mr. Vance's tunnel out of the finished cellar (MotelTunnel).
    private static WorldStateDefinition BuildState(string id, int stage, int cellar = 0, int tunnel = 0)
    {
        var state = new WorldStateDefinition { Id = id };
        MapTrees.Remove(state, "pine-table", TablePine.x, TablePine.y);
        if (stage < 4) SiteTable(state);
        if (stage == 0)
        {
            // The pines still stand; the woodcutters work at them.
            return state;
        }

        for (int i = 0; i < Pines.Length; i++) MapTrees.Remove(state, "pine-" + i, Pines[i].x, Pines[i].y);
        // The shrub by the room's end wall stands in the footprint.
        state.Rules.Add(new ObjectRule
        {
            Id = "shrub", Name = "Shrub", Parent = "Bushes", Side = WorldSide.Main, Effect = ObjectEffect.Remove,
            Area = BoundsOf(-74.03f, -2f, 75.07f, -71.55f, 3f, 77.47f)
        });
        // The skip bin and its trash spawner stood where the annex goes; they move onto the level lawn south of it.
        state.Moves.Add(new ObjectMoveDefinition { Id = "skip-bin", Path = Motel + "Skip bin", Offset = new Vector3(.5f, 0f, -7.5f) });
        // Terrain grass would grow through the base and the end cap's gravel; a tuft rooted just outside leans over it.
        state.Rules.Add(new ObjectRule
        {
            Id = "grass", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.ClearDetails,
            Area = BoundsOf(-74.7f, -20f, 73.6f, DeckEast, 20f, North)
        });

        var geometry = Kit.Boxes("annex-shell");
        if (stage == 1) Clearing(state, geometry);
        else if (stage == 2)
        {
            Base(state, geometry);
            Studs(geometry);
        }
        else
        {
            UnitCopies(state, geometry, cellar == MotelCellar.Done);
            Breakthrough(state, geometry, stage, cellar);
        }
        if (stage >= 2)
        {
            Navigation(state, stage, cellar == MotelCellar.Done);
            FrankSpot(state);
        }
        if (cellar > 0) MotelCellar.Add(state, geometry, cellar, tunnel);
        if (tunnel > 0) MotelTunnel.Add(state, geometry, tunnel);
        if (stage == 4)
        {
            Finish(state, cellar == MotelCellar.Done);
            WornPath(state);
            // The roof ladder stood against the room's back wall, where the back room goes; it moves south to the
            // annex's west wall, at its own distance from the wall, so its rails reach past the eave as before. The ground
            // there lies 12 cm higher, so the ladder rises by that much and stands on it. The back room needs the annex,
            // so it finds the ladder moved.
            state.Moves.Add(new ObjectMoveDefinition { Id = "roof-ladder", Path = Motel + "Functional Ladder", Offset = new Vector3(0f, .12f, -2.4f) });
        }
        state.Copies.Add(geometry);
        return state;
    }

    // The foreman's table on the lawn west of Donna's office, with a bucket and a jerry can beside it.
    private static void SiteTable(WorldStateDefinition state)
    {
        Kit.Table(state, "annex-kit", new Vector3(-67.0f, 0f, 71.6f), 90f);
        Kit.Bucket(state, "annex-kit-bucket", new Vector3(-66.45f, 0f, 70.35f), 20f);
        Kit.JerryCan(state, "annex-kit-can", new Vector3(-67.85f, 0f, 70.55f), 75f);
    }

    // Night 1: the lawn is clear and staked out at the unit's corners; the stock waits on a pallet.
    private static void Clearing(WorldStateDefinition state, CopyDefinition geometry)
    {
        Stake(geometry, "stake-sw", new Vector3(WestOut, -.3f, SouthOut));
        Stake(geometry, "stake-w", new Vector3(WestOut, -.32f, 76.6f));
        Stake(geometry, "stake-nw", new Vector3(WestOut, 0f, North - .02f));
        Stake(geometry, "stake-s", new Vector3(-71.0f, 0f, SouthOut));
        Stake(geometry, "stake-se", new Vector3(EastOut, 0f, SouthOut));
        Stake(geometry, "stake-ne", new Vector3(EastOut, 0f, North - .02f));
        // The string between the stakes, a hand above the lawn along the east and south edges.
        Face(geometry, "string-s", "metal light black", WestOut + .02f, .25f, SouthOut - .002f, EastOut - .02f, .254f, SouthOut + .002f);
        Face(geometry, "string-e", "metal light black", EastOut - .002f, .25f, SouthOut + .02f, EastOut + .002f, .254f, North - .04f);
        Kit.Stock(state, "annex-stock", new Vector3(-71.9f, -.02f, 74.15f), 0f, 8);
        // On the lawn east of the stakes, clear of the room's step and of the annex's steps to come.
        Kit.Cone(state, "annex-cone-0", new Vector3(-65.9f, 0f, 73.4f));
        Kit.Cone(state, "annex-cone-1", new Vector3(-66.5f, 0f, 78.7f));
    }

    // Night 2: the base under the unit and its end cap, one block up to the room's floor height, and steps up to the door
    // opening. The lower step is a landing 0.8 m deep: the walking map loses an agent's radius at its open edge, so a
    // single tread keeps no walkable strip.
    private static void Base(WorldStateDefinition state, CopyDefinition geometry)
    {
        Solid(geometry, "base", Concrete, WestOut, -.8f, SouthOut, EastOut, Floor, North - .02f);
        Solid(geometry, "step-upper", Concrete, EastOut, -.1f, DoorSouth - .15f, -67.30f, .48f, DoorNorth + .15f);
        Solid(geometry, "step-lower", Concrete, -67.30f, -.1f, DoorSouth - .15f, -66.50f, .24f, DoorNorth + .15f);
        Kit.Offcuts(state, "annex-offcuts", -73.0f, Floor, 79.6f, .4f, 144);
    }

    // Night 2: the studs of the west and east walls and of the end cap on a sill and under a head plate, on the centre
    // lines of the walls the unit brings. The studs are 4 mm thinner than the plates across the wall, so no stud face lies
    // in a plate's plane.
    private static void Studs(CopyDefinition geometry)
    {
        const float half = .06f, studHalf = .055f, width = .045f, sill = Floor + .08f, head = Ceiling - .08f;
        const float wx = (WestOut + West) * .5f, ex = (EastOut + East) * .5f - .01f, sz = 75.75f, nz = North - .1f;
        Face(geometry, "sill-w", Timber, wx - half, Floor, sz - half, wx + half, sill, nz);
        Face(geometry, "head-w", Timber, wx - half, head, sz - half, wx + half, Ceiling, nz);
        Face(geometry, "sill-s", Timber, wx + half, Floor, sz - half, ex - half, sill, sz + half);
        Face(geometry, "head-s", Timber, wx + half, head, sz - half, ex - half, Ceiling, sz + half);
        // The door studs stand on the floor beside the opening; the sills end 4 mm inside them, so no end face of a
        // sill lies in a stud's face. The two sills start 5 mm down in the floor slab, so their bottom faces stay more
        // than the 2 mm of the flicker check away from the stud bottoms where the two overlap. Their outer face ends 3 mm
        // inside the slab's east edge and 3.5 mm outside the stud faces, so the strip in the slab shares no plane.
        const float sillDip = Floor - .005f, sillEast = EastOut - .003f;
        Face(geometry, "sill-e-south", Timber, ex - half, sillDip, sz - half, sillEast, sill, DoorSouth - .004f);
        Face(geometry, "sill-e-north", Timber, ex - half, sillDip, DoorNorth + .004f, sillEast, sill, nz);
        Face(geometry, "head-e", Timber, ex - half, head, sz - half, ex + half, Ceiling, nz);
        Face(geometry, "header-e", Timber, ex - studHalf, DoorTop, DoorSouth, ex + studHalf, head, DoorNorth);
        int n = 0;
        foreach (float z in new[] { 75.75f, 76.9f, 78.0f, 79.1f, 80.3f })
            Face(geometry, "stud-w-" + n++, Timber, wx - studHalf, sill, z - width * .5f, wx + studHalf, head, z + width * .5f);
        n = 0;
        foreach (float x in new[] { -72.8f, -71.6f, -70.4f, -69.2f })
            Face(geometry, "stud-s-" + n++, Timber, x - width * .5f, sill, sz - studHalf, x + width * .5f, head, sz + studHalf);
        n = 0;
        foreach (float z in new[] { DoorSouth - width * .5f, DoorNorth + width * .5f, 78.9f, 80.3f })
            Face(geometry, "stud-e-" + n++, Timber, ex - studHalf, z == DoorSouth - width * .5f || z == DoorNorth + width * .5f ? Floor : sill,
                z - width * .5f, ex + studHalf, head, z + width * .5f);
    }

    // From night 3: the room's unit with its interior, the motel's end cap and its step, one unit further south. The
    // copies stand as pictures; their colliders come from the room's own collider sets, without the parts that would
    // stand in Donna's office or close the breakthrough. A concrete plinth fills the drop of the lawn under the copies'
    // west side, which the motel's level ground never shows.
    private static void UnitCopies(WorldStateDefinition state, CopyDefinition geometry, bool cellar)
    {
        // Donna's office stands where the copied deck and eaves would reach, in the room's coordinates. In front of the
        // office the copied railing and its posts go, so the deck and the eaves run up to the office wall. The cut ends at
        // the office's north face (z 78.82 in the world): further north no office roof stands over the gap.
        const float officeSouth = OfficeSouth + 5.72f, officeNorth = 84.54f;
        var office = BoundsOf(OfficeWall, -1f, officeSouth, -63f, 7f, officeNorth);
        // The railing's cut reaches from just below the deck's top to just under the eave and north to the post at the
        // railing's end, so it takes whole posts and rails: a box edge inside a post or a rail leaves its stub standing.
        var railing = BoundsOf(OfficeWall - .5f, .716f, officeSouth, OfficeWall, 3.5745f, 83.77f);
        // The room's end wall at the foot of the bed, in the room's coordinates: the unit's and the interior's north walls.
        var gap = BoundsOf(GapWest, Floor + .005f, 86.3f, GapEast, GapTop, 87.1f);

        var unit = Shifted("annex-unit", Unit + "Motel_Unit1", UnitShift);
        unit.Cuts.Add(office);
        unit.Cuts.Add(railing);
        unit.Cuts.Add(gap);
        // The unit draws nothing as deep as the cellar's arch; only the slot reaches its walls.
        if (cellar)
        {
            unit.Cuts.Add(InTemplate(MotelCellar.SlotCutLining));
            unit.Cuts.Add(InTemplate(MotelCellar.AnnexAirCut));
        }
        state.Copies.Add(unit);

        var end = Shifted("annex-end", Motel + "Motel_Side_Left", UnitShift);
        end.Exclude.Add("Graffiti (1)");
        end.Exclude.Add("Rockbed_Corner");
        end.Cuts.Add(office);
        end.Cuts.Add(railing);
        // The end cap's railing foot below the deck's top and its metal shoe, which the railing's cut leaves as an open
        // stub and a notch at the deck's end; the porch fill closes the boards there.
        end.Cuts.Add(BoundsOf(-65.75f, -.5f, 80.57f, -65.53f, .76f, 80.92f));
        // The end cap's roof and step reach 1 cm past the seam into the copied unit, in the unit's planes. Cuts are given
        // in the template's coordinates, one unit north of the copy: the seam at 75.58 in the world is 81.30 there.
        end.Cuts.Add(BoundsOf(-76f, -2f, 75.58f - UnitShift.z, -64f, 7f, 75.6f - UnitShift.z));
        // The deck's east end face at x -65.664 is modelled twice in the vanilla mesh. The seam cut moves one of the two
        // into the patch, and two renderers in one plane flicker. The face looks at the office wall 13 cm away, so it goes.
        end.Cuts.Add(BoundsOf(-65.667f, -.5f, 74.5f - UnitShift.z, -65.661f, 1f, 75.6f - UnitShift.z));
        state.Copies.Add(end);
        // The end cap's gravel strip, in front of the step only: its west part would lie as a grey slab on the lawn that
        // drops away beside the annex.
        var rock = Shifted("annex-rockbed", Motel + "Motel_Side_Left/Rockbed_Corner", UnitShift);
        rock.Cuts.Add(BoundsOf(-75f, -.5f, 79.5f, -72.3f, .5f, 81.4f));
        // Its edge at the seam lies under the copied unit's gravel, in the template's coordinates like the end cap's cut.
        rock.Cuts.Add(BoundsOf(-65.85f, -.5f, 75.578f - UnitShift.z, -64.7f, .5f, 76f - UnitShift.z));
        state.Copies.Add(rock);

        // The dead drop hangs on the office wall above the lawn; the deck now runs past it, so it moves up by the deck's
        // height.
        state.Moves.Add(new ObjectMoveDefinition
        {
            Id = "dead-drop", Path = "Map/Deaddrops/Behind motel office/Dead drop hopper", Offset = new Vector3(0f, DeckTop, 0f)
        });

        var interior = Shifted("annex-interior", Unit + "Interior", UnitShift);
        interior.Cuts.Add(gap);
        // The room's wallpaper lining leaves only z 84.624..86.086 of its window open, while the wall's opening runs to
        // 86.299, so a strip of paper hangs in front of the window's north end. The copy's lining is cut to the opening.
        interior.Cuts.Add(BoundsOf(-67.96f, 1.63f, 84.639f, -67.85f, 2.718f, 86.299f));
        if (cellar) interior.Cuts.Add(InTemplate(MotelCellar.SlotCutLining));
        state.Copies.Add(interior);
        // The sashes come with the unit's copy (Window.L and Window.R). The curtains hang outside the Interior object and
        // keep their scripts, so they open and close like the room's.
        var curtains = Shifted("annex-curtains", Room + "Curtains", UnitShift);
        curtains.VisualOnly = false;
        state.Copies.Add(curtains);

        state.Copies.Add(Shifted("annex-step", Motel + "Step", UnitShift));
        // The motel's own step now stands under the copied deck.
        state.Rules.Add(new ObjectRule
        {
            Id = "old-step", Name = "Step", Parent = "Motel", Side = WorldSide.Main, Effect = ObjectEffect.Remove,
            Area = BoundsOf(-67.6f, -.2f, 79.8f, -66.2f, .6f, 81.45f)
        });

        // The deck's collider, its railing and the posts in front of the office reach into the office; the deck stands in.
        var colliders = ColliderSet("annex-colliders", Room + "Colliders", UnitShift);
        foreach (string part in new[] { "Cube (1)", "Cube (3)", "Cube (4)", "Cube (10)" })
            colliders.Exclude.Add(part);
        state.Copies.Add(colliders);
        // The north wall's collider would close the breakthrough; the old end cap's blocks stand there instead.
        var inner = ColliderSet("annex-inner-colliders", Room + "InteriorColliders", UnitShift);
        inner.Exclude.Add("Cube (4)");
        // The floor's collider reaches into the cellar's slot; MotelCellar's blocks stand in for it.
        if (cellar) inner.Exclude.Add("Cube");
        state.Copies.Add(inner);

        Block(geometry, "deck", DeckWest, .02f, 75.58f, DeckEast, DeckTop, 81.30f);
        Block(geometry, "porch", -67.70f, .02f, 74.76f, DeckEast, .64f, 75.58f);
        // Boards over the cut railing foot at the deck's south end. They start 1 cm behind the motel's side face at z
        // 74.76, so the two faces do not share a plane.
        Face(geometry, "porch-fill", "Wood1", -66.035f, .60f, 74.77f, -65.70f, .638f, 74.90f);
        // The railing's cut stops 4 mm under the deck's top and leaves the posts' feet as pale squares in the boards; a
        // board strip lies over them along the deck's edge in front of the office.
        Face(geometry, "deck-edge", "Wood1", -65.88f, .69f, 74.88f, -65.705f, .722f, 78.06f);
        // The end cap's wall, which the copy shows without its mesh collider.
        Block(geometry, "end-cap", WestOut, 0f, SouthOut, EastOut, 4.05f, 75.74f);

        // The walls' brick bands stand outside WestOut, SouthOut and EastOut: their outer faces are at x -74.3058 (west),
        // z 74.9033 (south) and x -67.7035 (the end cap's east end), and their foot is at y 0. The plinth stands 2 mm
        // behind those faces and reaches up into the wall, so where the lawn drops below the wall's foot it continues the
        // band downwards in the wall's brick, without a step and without sharing the band's plane.
        const float bandWest = BandWest, bandSouth = 74.9033f + .002f, bandEast = -67.7035f - .002f;
        MotelSecret.Grate(geometry, cellar);
        Face(geometry, "plinth-end", Plinth, bandWest, -1f, bandSouth, bandEast, .02f, 75.58f);
        if (!cellar)
        {
            Face(geometry, "plinth-unit", Plinth, bandWest, -1f, 75.58f, EastOut - .01f, .02f, North - .03f);
            return;
        }
        // Over the cellar the plinth is a skin in front of the cellar's walls; as one box it would fill the cellar's air.
        float wallWest = MotelCellar.OuterWest - .005f, wallEast = MotelCellar.OuterEast + .005f;
        Face(geometry, "plinth-unit-west", Plinth, bandWest, -1f, 75.58f, wallWest, .02f, North - .03f);
        Face(geometry, "plinth-unit-east", Plinth, wallEast, -1f, 75.58f, EastOut - .01f, .02f, North - .03f);
        Face(geometry, "plinth-unit-south", Plinth, wallWest, -1f, 75.58f, wallEast, .02f, MotelCellar.OuterSouth - .005f);
    }

    // The end wall opens at the foot of the bed. The old end cap's mesh (Motel_Side_Left) is cut there together with its
    // mesh collider, then the room's wallpaper and the rust decal on it. The same cut takes out everything of the end cap
    // the copied unit replaces: its outside south of the wall's face, its roof, and its ends past the unit's walls. The
    // room's wall collider spans the whole wall and goes, invisible blocks stand in on both sides and over the opening.
    // During the work the opening looks like the Sweatshop's: torn brick at both sides, scraps of the wall's foot, a
    // timber header on two props and rubble. The finished opening has the room's wallpaper in its reveal, a wooden
    // threshold and a trim on both faces.
    private static void Breakthrough(WorldStateDefinition state, CopyDefinition geometry, int stage, int cellar)
    {
        bool slot = cellar == MotelCellar.Done;
        var gap = BoundsOf(GapWest, Floor + .005f, 80.2f, GapEast, GapTop, 81.8f);
        var wall = new ObjectRule { Id = "gap-wall", Name = "Motel_Side_Left", Parent = "Motel", Side = WorldSide.Main, Effect = ObjectEffect.Cut, Area = gap };
        wall.Openings.Add(BoundsOf(-76f, -2f, 79.9f, -64f, 7f, 80.66f));
        wall.Openings.Add(BoundsOf(-76f, 3.53f, 79.9f, -64f, 7f, 81.4f));
        wall.Openings.Add(BoundsOf(-76f, -2f, 79.9f, -74.92f, 7f, 81.4f));
        wall.Openings.Add(BoundsOf(-67.86f, -2f, 79.9f, -64f, 7f, 81.4f));
        // Inside the annex the end cap's plaster face goes too, so the copied unit's own wallpaper is the annex's north wall.
        // The box reaches to that wallpaper's plane: whatever of the end cap stands in front of it would show as a line.
        // Its west end meets the outside box below; starting at the west wall's face it left a 3 cm strip of plaster in
        // that face's plane, a dark line beside the north-west corner.
        wall.Openings.Add(BoundsOf(-74.0f, Floor - .05f, 79.9f, East, Ceiling + .05f, NorthFace + .01f));
        // Outside, the end cap's west face runs on in the copied unit's west face up to the room's own unit at z 81.30;
        // that strip lies in one plane with the copy's brick and would flicker.
        wall.Openings.Add(BoundsOf(-74.45f, -2f, 79.9f, -74.0f, 7f, 81.4f));
        // The end cap's gravel strip runs on under the copied unit's own gravel at the deck, in the same plane.
        wall.Openings.Add(BoundsOf(-65.85f, -.5f, 79.5f, -64.7f, .05f, 79.95f));
        if (slot)
        {
            wall.Openings.Add(MotelCellar.SlotCut);
            wall.Openings.Add(MotelCellar.ArchCut);
            // The rock bed at the motel's old corner is a child of the end cap. Cut at the breakthrough, its big triangles
            // are drawn again outside the opening and reach down through the dug ground: a dark band across the annex's
            // cellar, seen from the stair. The cellar's air goes in the same pass.
            wall.Openings.Add(MotelCellar.AnnexAirCut);
        }
        state.Rules.Add(wall);
        // The motel's merged building mesh reaches into the slot as well: its underside at ground level hung over the stair
        // like a floating slab at head height. It is cut out of the slot like the end cap.
        if (slot)
            state.Rules.Add(new ObjectRule { Id = "slot-block", Name = "Motel block", Parent = "Motel", Side = WorldSide.Main, Effect = ObjectEffect.Cut, Area = MotelCellar.SlotCut });
        // The crack in the room's wallpaper at the foot of the bed lies in the opening; it moves onto the wall west of it.
        state.Moves.Add(new ObjectMoveDefinition
        {
            Id = "gap-crack", Path = Room + "Damage/Decals 0003", Offset = new Vector3(-1.85f, 0f, 0f)
        });
        // The graffiti sat on the end cap's plaster face, which the opening above takes out; the same graffiti goes onto
        // the annex's wallpaper, 3 mm in front of it so it does not flicker.
        // With the cellar it goes onto the false wall in front of that wallpaper.
        state.Copies.Add(Shifted("annex-graffiti", Motel + "Motel_Side_Left/Graffiti (1)", new Vector3(0f, 0f, .2519f - MotelCellar.GraffitiShift(cellar))));
        // The room's wallpaper in the opening goes in every state, with the cellar too: the same cut in the shell state and
        // the finished cellar carries over between them, and a save loaded with the cellar finished needs it as well.
        Cut(state, "gap-interior", "Interior", "Motel unit", gap);
        Cut(state, "gap-rust", "Quad", "Rust 1", gap);
        state.Rules.Add(new ObjectRule
        {
            Id = "gap-room-collider", Name = "Cube (3)", Parent = "InteriorColliders", Side = WorldSide.Main, Effect = ObjectEffect.Remove,
            Area = BoundsOf(-71f, .5f, 81.4f, -70f, 3.5f, 81.7f)
        });
        // The blocks fill the whole wall from the annex's face to the room's, so nothing walks into the wall's core.
        // With the cellar, the slot runs through the wall west of the opening; MotelCellar puts blocks around it.
        // With the cellar the annex's face of the wall is the false wall's, over the whole width (see MotelCellar.Slot).
        float annexFace = slot ? MotelCellar.FalseFace : NorthFace;
        if (!slot) Block(geometry, "end-wall-west", -74f, Floor + .05f, NorthFace, GapWest, 3.55f, RoomWall);
        Block(geometry, "end-wall-east", GapEast, Floor + .05f, annexFace, -67.79f, 3.55f, RoomWall);
        Block(geometry, "end-wall-lintel", GapWest, GapTop, annexFace, GapEast, 3.55f, RoomWall);

        // The threshold spans the full opening and the jambs stand on it, so their feet meet it without a seam.
        const float sill = Floor + .006f;
        if (stage == 4)
        {
            if (slot) MotelCellar.Jamb(geometry);
            else Face(geometry, "gap-jamb-west", Wallpaper, GapWest, sill, NorthFace, GapWest + .02f, GapTop, RoomWall);
            Face(geometry, "gap-jamb-east", Wallpaper, GapEast - .02f, sill, annexFace, GapEast, GapTop, RoomWall);
            Face(geometry, "gap-head", Wallpaper, GapWest + .02f, GapTop - .02f, annexFace, GapEast - .02f, GapTop, RoomWall);
            Face(geometry, "gap-threshold", Trim, GapWest, Floor - .005f, annexFace - .01f, GapEast, sill, RoomWall + .01f);
            // The trim stands 2 cm off each face; its head runs over the two sides, so no two strips overlap.
            foreach ((string face, float from, float to) in new[] { ("annex", annexFace - .02f, annexFace), ("room", RoomWall, RoomWall + .02f) })
            {
                // The cellar's jamb brings its own west trim on the false wall's face.
                if (!slot || face != "annex")
                    Face(geometry, "gap-trim-" + face + "-west", Trim, GapWest - .06f, Floor, from, GapWest, GapTop, to);
                Face(geometry, "gap-trim-" + face + "-east", Trim, GapEast, Floor, from, GapEast + .06f, GapTop, to);
                Face(geometry, "gap-trim-" + face + "-head", Trim, GapWest - .06f, GapTop, from, GapEast + .06f, GapTop + .06f, to);
            }
            return;
        }
        // The cut shows the wall's core at its sides; the header covers it overhead. The stumps start at the jambs' faces.
        Face(geometry, "gap-jamb-west", Concrete, GapWest, sill, NorthFace, GapWest + .02f, GapTop, RoomWall);
        Face(geometry, "gap-jamb-east", Concrete, GapEast - .02f, sill, NorthFace, GapEast, GapTop, RoomWall);
        Solid(geometry, "gap-threshold", Concrete, GapWest, Floor - .005f, NorthFace - .01f, GapEast, sill, RoomWall + .01f);
        const int seed = 1427;
        float west = GapWest + .02f, east = GapEast - .02f, middle = (NorthFace + RoomWall) * .5f;
        Content.Breakthrough.Stump(geometry, "bt-west", EndWall, west, 1, StumpWidths, 2.2f, seed);
        Content.Breakthrough.Stump(geometry, "bt-east", EndWall, east, -1, StumpWidths, 1.0f, seed + 3);
        Content.Breakthrough.Feet(geometry, "bt", EndWall, west, east, StumpWidths.Sum(), seed);
        Content.Breakthrough.Header(geometry, "header", EndWall, GapWest - .1f, GapTop, NorthFace - .02f, GapEast + .1f, Ceiling, RoomWall + .02f, "bt-");
        // The props stand 5 mm off the jambs' faces and 3 mm over the floor, out of the stumps' planes.
        Content.Breakthrough.Post(geometry, "post-west", EndWall, west + .065f, middle, GapTop, "bt-", .003f);
        Content.Breakthrough.Post(geometry, "post-east", EndWall, east - .065f, middle, GapTop, "bt-", .003f);
        Kit.Rubble(state, "bt-rubble", EndWall, -69.4f, 80.5f, .35f, seed);
    }

    // Night 4: the door with its frame, the switch, the lamps and the walkway light, and the annex joins the room as floor
    // space.
    private static void Finish(WorldStateDefinition state, bool cellar)
    {
        state.Copies.Add(Shifted("door-trim", Unit + "DoorTrim", UnitShift));
        state.Copies.Add(Shifted("door", Room + "Classical Wooden door", UnitShift));
        state.Copies.Add(new CopyDefinition
        {
            Id = SwitchId, Template = Room + "ModularSwitch", Frame = Property,
            At = new LocalPoint(PropertyPivot + UnitShift, PropertyYaw),
            IndependentMesh = true, VisualOnly = false, Obstacle = false
        });
        var lamp = Shifted("annex-lamp", Room + "Round Ceiling Light", UnitShift);
        lamp.LightsOn = true;
        lamp.LightSwitch = "copy:" + SwitchId;
        state.Copies.Add(lamp);
        // The room's second lamp, 1.25 m further north, so the two hang diagonally across the annex on the same switch.
        var second = Shifted("annex-lamp-2", Room + "Round Ceiling Light (1)", UnitShift + new Vector3(0f, 0f, 1.25f));
        second.LightsOn = true;
        second.LightSwitch = "copy:" + SwitchId;
        state.Copies.Add(second);
        // The walkway's ceiling bar, one per unit like the row's own bars, under the eave one unit south. It follows the
        // room's bar, which the game's light timer turns on in the evening. Its second light would shine into Donna's
        // office.
        var walkway = Shifted("annex-walkway-light", Motel + "FluroBar (3)", UnitShift);
        walkway.Exclude.Add("Light (1)");
        walkway.LightsOn = true;
        walkway.LightSwitch = Motel + "FluroBar (3)";
        state.Copies.Add(walkway);

        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "motelroom", GridIndex = GridIndex, GridOrigin = GridOrigin };
        // Grid x runs south from the north wall, grid y east from the west wall, half a metre a tile. With the cellar the
        // row along the north wall lies in the false wall on both sides of the breakthrough.
        for (int x = TileXMin; x <= TileXMax; x++)
            for (int y = TileYMin; y <= TileYMax; y++)
                if (!cellar || x > 0 || (y > CellarRowEnd && y < CellarRowEast))
                    extension.Tiles.Add(new GridCoordinate(x, y));
        extension.Bounds.Add(BoundsOf(West, Floor - .3f, South, East, Ceiling, NorthFace));
        const float bottom = Floor + .05f, top = Ceiling - .05f;
        WallSurfaces.Add(extension, "annex-wall-west", PropertySurfaceFace.Right, West, South + .05f, (cellar ? MotelCellar.FalseFace : NorthFace) - .05f, bottom, top);
        WallSurfaces.Add(extension, "annex-wall-south", PropertySurfaceFace.Front, South, West + .05f, East - .05f, bottom, top);
        WallSurfaces.Add(extension, "annex-wall-east-south", PropertySurfaceFace.Left, East, South + .05f, DoorSouth - .25f, bottom, top);
        state.PropertyExtensions.Add(extension);
    }

    // The way from the pavement to the annex's step: trodden dirt with the grass gone, like the motel's own way from the
    // pavement to the skip bin. It starts under the gravel in front of the step, bends a little east past the office's
    // corner and ends under the pavement's kerb. The site table stands on its line until the annex is finished. Full
    // strength and 1.8 m wide: the splat texels are a quarter metre wide, but at the Low quality level the terrain draws
    // a mip with one-metre texels, which averages a narrower or weaker stroke into the grass beside it. The grass tufts
    // go from the whole stroke and half a metre beyond it.
    private static readonly Vector2[] PathLine = { new(-66.88f, 74.0f), new(-66.95f, 72.6f), new(-66.85f, 71.0f), new(-66.6f, 69.6f), new(-66.3f, 67.8f) };
    private const float PathWidth = 1.8f;

    private static void WornPath(WorldStateDefinition state)
    {
        state.Rules.Add(new ObjectRule
        {
            Id = "annex-path", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.ClearDetails,
            Area = BoundsOf(-68.4f, -20f, 67.1f, -64.9f, 20f, 74.5f)
        });
        var dirt = new ObjectRule
        {
            Id = "annex-path-dirt", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.Paint,
            PaintLayer = "Terrain_Dirt", PaintStrength = 1f, PaintWidth = PathWidth
        };
        dirt.PaintPath.AddRange(PathLine);
#if DEBUG
        // A test start can paint the path with another layer to compare looks: BASED_MOTEL_PATH_LAYER=<layer>. MapExpansions
        // copies the rule when the state resolves, so the layer is read here, before registration.
        var layer = System.Environment.GetEnvironmentVariable("BASED_MOTEL_PATH_LAYER");
        if (!string.IsNullOrWhiteSpace(layer))
        {
            dirt.PaintLayer = layer.Trim();
            Mod.Warn($"motel annex path: painted with '{dirt.PaintLayer}' from BASED_MOTEL_PATH_LAYER instead of Terrain_Dirt (debug override).");
        }
#endif
        state.Rules.Add(dirt);
    }

    // From night 2 the crew walks on the floor; from night 3 the deck in front of the unit joins the room's deck, and the
    // floor joins the room's through the breakthrough. The volume starts above the lawn, so the lawn keeps only the world's
    // walking map; the first two probes straddle the foot of the steps, where MapExpansions joins the two. Carving blocks
    // under the base and the deck take the world's walking map out of their footprint, which otherwise runs through them.
    // Through the breakthrough the volume ends 0.14 m past the room's wall face: a deeper volume lays a second walking map
    // over the room's own, and the strip between rack and wall it leaves behind is an island a hired employee cannot leave.
    private static void Navigation(WorldStateDefinition state, int stage, bool cellar)
    {
        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        var carve = Kit.Boxes("annex-carve");
        carve.Obstacle = true;
        if (cellar)
        {
            // Over the cellar a block would hang in the cellar's air and stop everyone in it. The base keeps its block only
            // south of the cellar, and MotelCellar carves the rest without a collider. Each goes into a copy of its own:
            // MapExpansions fits one obstacle box around all of a copy's colliders, and with the deck's block in the same
            // copy that box reaches over the stair.
            var south = Kit.Boxes("annex-carve-south");
            south.Obstacle = true;
            Block(south, "base-carve-south", WestOut, -1.3f, SouthOut, EastOut, .35f, MotelCellar.OuterSouth);
            state.Copies.Add(south);
            state.Copies.Add(MotelCellar.Carve(Kit.Boxes("cellar-carve")));
        }
        else Block(carve, "base-carve", WestOut, -1.3f, SouthOut, EastOut, .35f, North);
        if (stage == 2)
        {
            state.NavigationBounds = BoundsOf(WestOut - .2f, .1f, SouthOut - .2f, -66.3f, 2.5f, North);
            state.NavigationProbes.Add(new Vector3(-65.9f, 0f, 77.1f));
            state.NavigationProbes.Add(new Vector3(-66.9f, .24f, 77.1f));
        }
        else
        {
            if (cellar) MotelCellar.Navigation(state, WestOut, DeckEast + .07f);
            else state.NavigationBounds = BoundsOf(WestOut - .2f, .1f, 74.0f, DeckEast + .07f, 2.5f, RoomWall + .14f);
            Block(carve, "deck-carve", DeckWest, -1.3f, 74.76f, DeckEast, .35f, 81.30f);
            state.NavigationProbes.Add(new Vector3(-66.9f, 0f, 73.7f));
            state.NavigationProbes.Add(new Vector3(-67.0f, DeckTop, 76.0f));
            state.NavigationProbes.Add(new Vector3(-67.0f, DeckTop, 80.5f));
            state.NavigationProbes.Add(new Vector3(-67.0f, DeckTop, 82.2f));
        }
        state.NavigationProbes.Add(new Vector3(-73.4f, Floor, 76.4f));
        state.NavigationProbes.Add(new Vector3(-71.4f, Floor, 78.2f));
        // In line with the clear middle of the opening, between the two stumps of the raw breakthrough.
        state.NavigationProbes.Add(new Vector3(-69.1f, Floor, 80.2f));
        state.Copies.Add(carve);
        if (stage < 3) return;
        // The room's floor behind the breakthrough; the seam check samples on both sides of its south edge.
        state.NavigationExistingFloor.Add(BoundsOf(GapWest - .3f, Floor - .2f, 81.7f, GapEast + .3f, Floor + .1f, 82.6f));
        state.NavigationProbes.Add(new Vector3(-69.1f, Floor, 82.2f));
        if (cellar) MotelCellar.Probes(state);
    }

    // Frank's night spot, the destination of his location-based action "Bush spot" (22:05 to 00:30), stands at ground level
    // inside the base, where the carve takes the walking map away. He cannot reach it, and after five failed routes the game
    // warps him into the base. The spot moves to the level lawn south of the base, clear of the carve and of the moved skip
    // bin. The action reads the spot's position every time it routes, so moving the object moves his target.
    private const string FrankSpotPath = "@Managers/@NPCs/NPC Containers/Frank/Bush spot";
    private static readonly Vector3 FrankSpotShift = new(1.0f, 0f, -4.2f);

    private static void FrankSpot(WorldStateDefinition state) =>
        // Optional: another mod may have removed or renamed the spot; the annex stands without it, and MapExpansions logs
        // the skipped move.
        state.Moves.Add(new ObjectMoveDefinition { Id = "frank-bush-spot", Path = FrankSpotPath, Offset = FrankSpotShift, Optional = true });

    private static void Cut(WorldStateDefinition state, string id, string name, string? parent, Bounds area) =>
        state.Rules.Add(new ObjectRule { Id = id, Name = name, Parent = parent, Side = WorldSide.Main, Effect = ObjectEffect.Cut, Area = area });

    // The last grid column (west to east) that lies west of the breakthrough: half a metre a tile from the west wall.
    private const int CellarRowEnd = 7, CellarRowEast = 11;

    // A world box in the coordinates of the room's templates that the annex's copies are moved from.
    private static Bounds InTemplate(Bounds world) => new(world.center - UnitShift, world.size);

    // A visual copy of a part of the room or the motel, moved by shift in the world.
    private static CopyDefinition Shifted(string id, string template, Vector3 shift) => Placed(id, template, PropertyPivot + shift, PropertyYaw);

    // A visual copy whose property pivot lands on at, turned to yaw in the world.
    private static CopyDefinition Placed(string id, string template, Vector3 at, float yaw) => new()
    {
        Id = id, Template = template, Frame = Property,
        At = new LocalPoint(at, yaw),
        IndependentMesh = true, VisualOnly = true, Obstacle = false
    };

    // A copy of one of the room's collider sets, moved by shift; it keeps the template's colliders.
    private static CopyDefinition ColliderSet(string id, string template, Vector3 shift)
    {
        var copy = Shifted(id, template, shift);
        copy.VisualOnly = false;
        copy.IndependentMesh = false;
        return copy;
    }
}
