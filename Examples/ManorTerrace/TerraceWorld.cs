using MapExpansions;
using UnityEngine;

namespace ManorTerrace;

// The terrace as MapExpansions world states: posts, boards, the finished terrace, then the pergola's frame and roof. Each
// state holds everything the earlier ones built. All positions are world metres.
internal static class TerraceWorld
{
    internal const string ExpansionId = "doodesch_manor_terrace";
    internal const string Posts = "posts", Boards = "boards", Terrace = "terrace", Frame = "frame", Pergola = "pergola";

    // The boards continue the back porch at its height, west of its stairs. The garden falls away under the north-west corner.
    internal const float Floor = 10.5f;
    internal const float West = 157f, East = 161.5f, South = -48.85f, North = -44.35f;
    private const float Tile = .5f, Thickness = .05f, BeamDepth = .16f;

    private const string Manor = "@Properties/Manor";
    // A column of the porch. The boxes hang on a copy of it that has no mesh and stands exactly where the column does.
    private const string Anchor = Manor + "/Rebuilt House/House/mansion new/BigColumn (1)";
    private static readonly LocalPoint ManorPivot = new(163.5f, 10f, -57f, 270f);

    private const string Planks = "wood planks medium brown mat", Timber = "wood brown";

    internal static ExpansionDefinition Create()
    {
        var expansion = new ExpansionDefinition { Id = ExpansionId, DisplayName = "Manor terrace", Version = "1.0.0", Source = null };
        expansion.WorldStates.Add(State(Posts, 1));
        expansion.WorldStates.Add(State(Boards, 2));
        expansion.WorldStates.Add(State(Terrace, 3));
        expansion.WorldStates.Add(State(Frame, 4));
        expansion.WorldStates.Add(State(Pergola, 5));
        return expansion;
    }

    private static WorldStateDefinition State(string id, int stage)
    {
        var state = new WorldStateDefinition { Id = id };
        // The garden's grass would grow through the boards.
        state.Rules.Add(new ObjectRule
        {
            Id = "grass", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.ClearDetails,
            Area = Box(West - .3f, 0f, South, East + .3f, 20f, North + .3f)
        });

        var wood = new CopyDefinition { Id = "timber", Template = Anchor, Frame = Manor, At = ManorPivot, OwnMesh = false, Obstacle = false };
        Base(wood);
        if (stage < 3) Trestles(wood, stage == 1 ? 10f : Floor);
        if (stage >= 2) Solid(wood, "boards", Planks, West - .18f, Floor - Thickness, South, East + .18f, Floor, North + .18f);
        if (stage >= 3) Railing(wood);
        if (stage >= 4) PergolaFrame(wood);
        if (stage >= 5) PergolaRoof(wood);
        state.Copies.Add(wood);

        if (stage >= 3) Usable(state);
        return state;
    }

    private static void Base(CopyDefinition wood)
    {
        const float top = Floor - Thickness, bottom = top - BeamDepth;
        float middle = (West + East) / 2f;
        int i = 0;
        foreach (float x in new[] { West, middle, East })
        {
            foreach (float z in new[] { South + .15f, (South + North) / 2f, North })
                Solid(wood, "post-" + i++, Timber, x - .07f, x == West && z == North ? 7.6f : 9.3f, z - .07f, x + .07f, bottom, z + .07f);
            Solid(wood, "beam-" + i, Timber, x - .07f, bottom, South, x + .07f, top, North + .07f);
        }
    }

    // Two trestles with a beam on them, at the porch's edge, where the crew saws.
    private static void Trestles(CopyDefinition wood, float ground)
    {
        const float top = Floor + .7f;
        for (int i = 0; i < 2; i++)
        {
            float x = 158.4f + i;
            Solid(wood, "trestle-" + i, Timber, x - .04f, top - .08f, -48.75f, x + .04f, top, -48.25f);
            Solid(wood, "leg-a-" + i, Timber, x - .03f, ground, -48.74f, x + .03f, top - .08f, -48.68f);
            Solid(wood, "leg-b-" + i, Timber, x - .03f, ground, -48.32f, x + .03f, top - .08f, -48.26f);
        }
        Solid(wood, "workpiece", Timber, 158f, top, -48.57f, 159.8f, top + .1f, -48.43f);
    }

    private static void Railing(CopyDefinition wood)
    {
        const float line = .07f, half = .03f, top = Floor + .95f;
        void Run(string id, float x1, float z1, float x2, float z2)
        {
            Solid(wood, id + "-top", Timber, x1 - half, top - .06f, z1 - half, x2 + half, top, z2 + half);
            Face(wood, id + "-middle", Timber, x1 - half + .01f, Floor + .45f, z1 - half + .01f, x2 + half - .01f, Floor + .5f, z2 + half - .01f);
            for (int i = 0; i < 4; i++)
            {
                float x = Mathf.Lerp(x1, x2, i / 3f), z = Mathf.Lerp(z1, z2, i / 3f);
                Face(wood, id + "-post-" + i, Timber, x - half + .005f, Floor, z - half + .005f, x + half - .005f, top - .06f, z + half - .005f);
            }
            // An unseen wall between the posts keeps people and dropped things on the terrace.
            wood.Boxes.Add(new BoxDefinition { Id = id + "-guard", Kind = BoxKind.Block, Box = Box(x1 - half, Floor, z1 - half, x2 + half, Floor + 1.14f, z2 + half) });
        }
        Run("rail-west", West - line, South + .25f, West - line, North + line - half * 2f);
        Run("rail-north", West - line, North + line, East + line, North + line);
        Run("rail-east", East + line, South + .25f, East + line, North + line - half * 2f);
    }

    private const float RoofBeam = 12.9f;

    private static void PergolaFrame(CopyDefinition wood)
    {
        foreach (string side in new[] { "west", "east" })
        {
            float x = side == "west" ? West - .07f : East + .07f;
            Column("porch", South + .13f);
            Column("garden", North + .04f);
            void Column(string end, float z) =>
                Solid(wood, "column-" + side + "-" + end, Timber, x - .07f, Floor, z - .07f, x + .07f, RoofBeam, z + .07f);
            Solid(wood, "purlin-" + side, Timber, x - .07f, RoofBeam, South + .06f, x + .07f, RoofBeam + .16f, North + .3f);
        }
    }

    private static void PergolaRoof(CopyDefinition wood)
    {
        for (int i = 0; i < 10; i++)
        {
            float z = Mathf.Lerp(South + .15f, North + .2f, i / 9f);
            Solid(wood, "slat-" + i, Planks, West - .35f, RoofBeam + .16f, z - .04f, East + .35f, RoofBeam + .28f, z + .04f);
        }
    }

    // What makes the finished terrace part of the property: tiles to build on, bounds, and floor the employees walk on.
    // It stays the same through the pergola's states, so placed objects stay where they are while those go up.
    private static void Usable(WorldStateDefinition state)
    {
        var floor = new PropertyExtensionDefinition
        {
            Id = "terrace", PropertyCode = "manor", GridIndex = 0,
            // A grid of its own; its first tile lies in the south-west corner.
            GridOrigin = new Vector3(West + Tile / 2f, Floor, South + Tile / 2f)
        };
        for (int x = 0; x < (int)((East - West) / Tile + .5f); x++)
            for (int y = 0; y < (int)((North - South) / Tile + .5f); y++) floor.Tiles.Add(new GridCoordinate(x, y));
        floor.Bounds.Add(Box(West, Floor - .2f, South, East, Floor + 3f, North));
        state.PropertyExtensions.Add(floor);

        // The volume reaches onto the porch, whose floor the game knows already; the two are joined along that edge.
        state.NavigationBounds = Box(West - .2f, Floor - .15f, South - 1.2f, East + .2f, Floor + 2.2f, North + .2f);
        state.NavigationAgents.AddRange(new[] { "Humanoid", "Ignore Costs", "Employee" });
        state.NavigationExistingFloor.Add(Box(West - .2f, Floor, South - 1.2f, East + .2f, Floor + .5f, South));
        state.NavigationProbes.Add(new Vector3(159.5f, Floor, South - .7f));
        state.NavigationProbes.Add(new Vector3(159.5f, Floor, South + .7f));
        state.NavigationProbes.Add(new Vector3(West + .6f, Floor, North - .6f));
        state.NavigationProbes.Add(new Vector3(East - .6f, Floor, North - .6f));
    }

    private static void Solid(CopyDefinition copy, string id, string material, float x1, float y1, float z1, float x2, float y2, float z2)
    {
        Face(copy, id, material, x1, y1, z1, x2, y2, z2);
        copy.Boxes.Add(new BoxDefinition { Id = id + "-solid", Kind = BoxKind.Block, Box = Box(x1, y1, z1, x2, y2, z2) });
    }

    private static void Face(CopyDefinition copy, string id, string material, float x1, float y1, float z1, float x2, float y2, float z2) =>
        copy.Boxes.Add(new BoxDefinition
        {
            Id = id, Kind = BoxKind.Panel, Material = material, TileMetres = material == Planks ? 2f : 1f, Box = Box(x1, y1, z1, x2, y2, z2)
        });

    private static Bounds Box(float x1, float y1, float z1, float x2, float y2, float z2)
    {
        var box = new Bounds();
        box.SetMinMax(new Vector3(x1, y1, z1), new Vector3(x2, y2, z2));
        return box;
    }
}
