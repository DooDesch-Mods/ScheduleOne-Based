using MapExpansions;
using UnityEngine;

namespace Based.Content;

// The props of a building site, from the game's own pieces: the foreman's folding table with the plan, a pallet of
// planks, a bucket, a jerry can, cones, stakes and heaps of offcuts. A kit works in one property's frame: positions are
// given in world coordinates and turned into the frame of the property root, which stands at Pivot turned by Yaw. Boxes
// hang on a copy of the anchor, an object of the property that carries no visible part once its excluded children are
// left out.
internal sealed class SiteKit
{
    private const string Pallet = "Map/Hyland Point/Region_Northtown/North Waterfront/Pallet Prop (2)";
    private static readonly Vector3 PalletPivot = new(-57.9526f, -.348f, 143.1308f);
    private const string Plank = "Map/Hyland Point/Region_Westville/Tattoo Parlour New/Interior/GameObject/SM_Prop_Plank_01";
    private static readonly Vector3 PlankPivot = new(-131.62f, -3f, 69.53f);
    private const float PalletDeck = .2f, PlankThickness = .04f;
    private const string FoldingTable = "Map/SpecialCustomerCamps/BikerCamp/Container/Props/Table_Foldout/Table_Foldout_LOD0";
    private static readonly Vector3 FoldingTablePivot = new(-142.02f, -3.9f, 50.01f);
    internal const float TableScale = .9f;
    private const string Camp = "Map/Hyland Point/Region_Westville/Encampment/";
    // The camp's wooden crate: a 1 m cube standing on its pivot.
    private static readonly Vector3 CratePivot = new(-91.51f, -4.00f, 57.01f);
    private const float CrateScale = .55f;
    private static readonly Vector3 BucketPivot = new(-95.43f, -3.28f, 58.37f);
    private const float BucketUprightDrop = .20f;
    private static readonly Vector3 JerryCanPivot = new(-95.21f, -4.05f, 58.92f);
    private static readonly Vector3 CinderblockPivot = new(-96.74f, -4.08f, 59.92f);
    private const string BuildSite = "Map/Hyland Point/Region_Westville/Construction Site/";
    private static readonly Vector3 ConePivot = new(-132.98f, -3.77f, 99.88f);
    private const float ConeCentre = .23f;

    internal const string Timber = "wood brown", Boards = "wood planks medium brown mat";

    private readonly string _property, _anchor;
    private readonly Vector3 _pivot;
    private readonly float _yaw;
    private readonly string[] _anchorExclude;

    internal SiteKit(string property, string anchor, Vector3 pivot, float yaw, params string[] anchorExclude)
    {
        _property = property;
        _anchor = anchor;
        _pivot = pivot;
        _yaw = yaw;
        _anchorExclude = anchorExclude;
    }

    // Places a copy so that the source point lands on the target, turned by yaw and scaled around it.
    internal CopyDefinition Copy(string id, string template, Vector3 source, Vector3 target, float yaw, float scale = 1f) => new()
    {
        Id = id, Template = template, Frame = _property, Scale = scale,
        At = new LocalPoint(target - Quaternion.Euler(0, yaw, 0) * (scale * (source - _pivot)), yaw + _yaw),
        IndependentMesh = true, VisualOnly = true, Obstacle = false
    };

    // Places a copy so that the source point lands on the target, turned in the world by turn about that point. The turn
    // goes into the copy's yaw and its tilt in the property's axes.
    internal CopyDefinition Copy(string id, string template, Vector3 source, Vector3 target, Quaternion turn)
    {
        var frame = Quaternion.Euler(0, _yaw, 0);
        return new CopyDefinition
        {
            Id = id, Template = template, Frame = _property,
            At = new LocalPoint(target - turn * (source - _pivot), _yaw),
            Tilt = (Quaternion.Inverse(frame) * turn * frame).eulerAngles,
            IndependentMesh = true, VisualOnly = true, Obstacle = false
        };
    }

    // A copy that keeps the template's physics and its network-synced dragging instead of standing as a picture.
    internal static CopyDefinition Loose(CopyDefinition copy)
    {
        copy.VisualOnly = false;
        copy.IndependentMesh = false;
        return copy;
    }

    // A copy of the anchor turned by yaw about centre. Its boxes are given level, in world coordinates as if unturned.
    internal CopyDefinition Turned(string id, Vector3 centre, float yaw)
    {
        var copy = new CopyDefinition
        {
            Id = id, Template = _anchor, Frame = _property, OwnMesh = false, Obstacle = false,
            At = new LocalPoint(centre - Quaternion.Euler(0, yaw, 0) * (centre - _pivot), yaw + _yaw)
        };
        foreach (string child in _anchorExclude) copy.Exclude.Add(child);
        return copy;
    }

    // An unturned copy of the anchor whose boxes are given in world coordinates.
    internal CopyDefinition Boxes(string id) => Turned(id, _pivot, 0f);

    // At yaw 0 the long side runs along x; the block and the plan turn with the table.
    internal void Table(WorldStateDefinition state, string prefix, Vector3 at, float yaw)
    {
        state.Copies.Add(Copy(prefix + "-table", FoldingTable, FoldingTablePivot, at, yaw, TableScale));
        float halfZ = .61f * TableScale, halfX = 1.26f * TableScale, top = at.y + .75f * TableScale;
        var table = Turned(prefix + "-table-boxes", at, yaw);
        Block(table, prefix + "-table-block", at.x - halfX, at.y, at.z - halfZ, at.x + halfX, top, at.z + halfZ);
        Face(table, prefix + "-table-plan", "clipboard_paper_mat", at.x - .25f, top + .002f, at.z - .16f, at.x + .25f, top + .004f, at.z + .16f);
        state.Copies.Add(table);
    }

    // A pallet with planks stacked side by side across their length, four to a layer; the planks turn with the pallet.
    internal void Stock(WorldStateDefinition state, string prefix, Vector3 at, float yaw, int planks)
    {
        state.Copies.Add(Copy(prefix + "-pallet", Pallet, PalletPivot, at, yaw));
        var pallet = Turned(prefix + "-pallet-boxes", at, yaw);
        Block(pallet, prefix + "-pallet-block", at.x - .78f, at.y, at.z - .78f, at.x + .78f, at.y + .55f, at.z + .78f);
        state.Copies.Add(pallet);
        var turn = Quaternion.Euler(0, yaw, 0);
        float[] shift = { .015f, -.025f, .005f, -.01f, .03f, -.015f, .01f, -.03f, .02f, 0f, -.02f, .025f };
        // Each plank of a layer lies 5 mm above the one before and each layer 2 mm above the one below, so no two tops
        // and no plank's underside share a plane with the face next to it.
        for (int i = 0; i < Math.Min(planks, shift.Length); i++)
            state.Copies.Add(Copy(prefix + "-plank-" + i, Plank, PlankPivot,
                at + turn * new Vector3(shift[i], 0f, ((i % 4) - 1.5f) * .125f)
                   + new Vector3(0f, PalletDeck + .002f + PlankThickness * (.5f + i / 4) + (i / 4) * .002f + (i % 4) * .005f, 0f),
                90 + yaw));
    }

    // The steel pallet stand in front of Hank's hardware store with its pallet, and three wooden crates on the pallet as
    // goods waiting to be taken. The stand's pickup interaction for the store's deliveries stays behind; the crates are
    // the camp's crate at a reduced size. A block keeps people out of the stack.
    internal void StandWithCrates(WorldStateDefinition state, string prefix, Vector3 floor, float yaw, float crateYaw = 0f)
    {
        var stand = Copy(prefix + "-stand", Stand, StandPivot, floor, yaw);
        stand.Exclude.Add("Interaction");
        state.Copies.Add(stand);
        var turn = Quaternion.Euler(0, yaw, 0);
        var deck = new Vector3(0f, StandDeck + .002f, 0f);
        state.Copies.Add(Copy(prefix + "-crate-a", Camp + "Wood Crate Prop (1)", CratePivot, floor + deck + turn * new Vector3(-.36f, 0f, -.22f), crateYaw, CrateScale));
        state.Copies.Add(Copy(prefix + "-crate-b", Camp + "Wood Crate Prop (1)", CratePivot, floor + deck + turn * new Vector3(.37f, .003f, -.19f), crateYaw + 4f, CrateScale));
        state.Copies.Add(Copy(prefix + "-crate-c", Camp + "Wood Crate Prop (1)", CratePivot, floor + deck + turn * new Vector3(-.02f, .006f, .45f), crateYaw - 7f, CrateScale * .8f));
        var stack = Turned(prefix + "-crates-boxes", floor, yaw);
        Block(stack, prefix + "-crates-block", floor.x - StandHalf, floor.y, floor.z - StandHalf, floor.x + StandHalf, floor.y + CratesTop, floor.z + StandHalf);
        state.Copies.Add(stack);
    }

    // The same stand without crates, for goods shown at run time; the block covers the height the crates would take.
    internal void StandForGoods(WorldStateDefinition state, string prefix, Vector3 floor, float yaw)
    {
        var stand = Copy(prefix + "-stand", Stand, StandPivot, floor, yaw);
        stand.Exclude.Add("Interaction");
        state.Copies.Add(stand);
        var stack = Turned(prefix + "-crates-boxes", floor, yaw);
        Block(stack, prefix + "-crates-block", floor.x - StandHalf, floor.y, floor.z - StandHalf, floor.x + StandHalf, floor.y + CratesTop, floor.z + StandHalf);
        state.Copies.Add(stack);
    }

    internal const string StandRoot = "Map/Hyland Point/Region_Downtown/HardwardStore/PalletStand";
    private const string Stand = StandRoot + "/Container";
    // The stand's centre on the store's floor (y 0.1); its legs stand 1.76 m apart, its pallet's top lies 0.95 m up.
    internal static readonly Vector3 StandPivot = new(106.5f, .1f, 32.845f);
    internal const float StandDeck = .95f, StandHalf = .88f;
    // Height of the crates' tops above the floor the stand stands on.
    internal const float CratesTop = StandDeck + .002f + CrateScale + .003f;
    // floor: the ground the bucket stands on.
    internal void Bucket(WorldStateDefinition state, string id, Vector3 floor, float yaw) =>
        state.Copies.Add(Copy(id, Camp + "SM_Prop_Bucket_01", BucketPivot, floor - new Vector3(0f, BucketUprightDrop, 0f), yaw));

    internal void JerryCan(WorldStateDefinition state, string id, Vector3 floor, float yaw) =>
        state.Copies.Add(Copy(id, Camp + "Jerry Can", JerryCanPivot, floor, yaw));

    internal void Cinderblock(WorldStateDefinition state, string id, Vector3 floor, float yaw) =>
        state.Copies.Add(Copy(id, Camp + "Cinderblock (1)", CinderblockPivot, floor, yaw));

    // floor: the ground under the cone; it sinks 3 cm into it.
    internal void Cone(WorldStateDefinition state, string id, Vector3 floor) =>
        state.Copies.Add(Copy(id, BuildSite + "TrafficCone/trafficcone", ConePivot, floor + new Vector3(0f, ConeCentre - .03f, 0f), 0f));

    // A surveyor's stake: a square post driven 10 cm into the ground, its top `height` above it.
    internal static void Stake(CopyDefinition boxes, string id, Vector3 ground, float height = .6f) =>
        Face(boxes, id, Timber, ground.x - .022f, ground.y - .1f, ground.z - .022f, ground.x + .022f, ground.y + height, ground.z + .022f);

    // The rubble of a breakthrough (Breakthrough.Rubble), its handfuls laid in this site's property frame like the
    // other turned copies of the anchor.
    internal void Rubble(WorldStateDefinition state, string id, in WallSpec wall, float x, float z, float radius, int seed)
    {
        var heap = new List<CopyDefinition>();
        Breakthrough.Rubble(heap, id, wall, _anchor, _pivot, x, z, radius, seed);
        foreach (var handful in heap)
        {
            handful.Frame = _property;
            handful.At = new LocalPoint(handful.At.Position, handful.At.Yaw + _yaw);
            foreach (string child in _anchorExclude) handful.Exclude.Add(child);
            state.Copies.Add(handful);
        }
    }

    // A low heap of sawn-off ends. A box cannot turn on its own, so each handful is a copy with its own yaw around the
    // middle of the heap. Each piece sinks a little into the floor; its top and its sides come from the seed, so no two
    // pieces share a face. thick and flat are the materials of the beams and the boards among the pieces.
    internal void Offcuts(WorldStateDefinition state, string id, float x, float floor, float z, float radius, int seed,
        string thick = Timber, string flat = Boards)
    {
        var random = new System.Random(seed);
        float Between(float from, float to) => from + (float)random.NextDouble() * (to - from);
        var centre = new Vector3(x, floor, z);
        int pieces = Math.Max(2, (int)(radius * 14f));
        var bottoms = new List<(float Y, float X, float Z, float R)>();
        var tops = new List<float>();
        float start = Between(0f, 180f);
        for (int turn = 0; turn < 3; turn++)
        {
            // The handfuls turn 60 degrees apart, give or take 10, so the sides of their pieces never meet in one plane.
            float yaw = start + turn * 60f + Between(-10f, 10f);
            var handful = Turned(id + "-" + turn, centre, yaw);
            var sidesX = new List<float>();
            var sidesZ = new List<float>();
            for (int i = 0; i < pieces; i++)
            {
                float angle = Between(0f, Mathf.PI * 2f), distance = radius * Mathf.Sqrt(Between(0f, 1f));
                float px = x + Mathf.Cos(angle) * distance, pz = z + Mathf.Sin(angle) * distance;
                bool board = random.Next(3) == 0;
                float halfLength = Between(.07f, .22f), halfWidth = board ? Between(.05f, .09f) : Between(.022f, .035f);
                float lift = Between(0f, (1f - distance / radius) * .06f);
                float tall = board ? Between(.016f, .022f) : Between(.04f, .055f);
                // The flicker check counts faces within 2 mm as one plane: bottoms are compared within reach of the
                // piece, tops and sides across the handful.
                var middle = Quaternion.Euler(0, yaw, 0) * new Vector3(px - x, 0f, pz - z);
                float low = SinkApart(bottoms, floor - .008f + lift, floor, middle.x, middle.z,
                    Mathf.Sqrt(halfLength * halfLength + halfWidth * halfWidth));
                float high = Apart(tops, floor + lift + tall, .003f);
                float west = Apart(sidesX, px - halfLength, -.003f), east = Apart(sidesX, px + halfLength, .003f);
                float south = Apart(sidesZ, pz - halfWidth, -.003f), north = Apart(sidesZ, pz + halfWidth, .003f);
                Face(handful, "piece-" + i, board ? flat : thick, west, low, south, east, high, north);
            }
            state.Copies.Add(handful);
        }
    }

    // A piece's bottom moves in 3 mm steps either way until no piece within reach has one that close, but stays no
    // lower than 3.5 cm under the floor's top, and a piece lying flat stays at least 2 mm in the floor.
    private static float SinkApart(List<(float Y, float X, float Z, float R)> used, float value, float floor, float x, float z, float reach)
    {
        float lowest = floor - .035f, highest = Math.Max(value, floor - .002f);
        bool Free(float y) => !used.Any(u => Math.Abs(u.Y - y) < .0025f && (u.X - x) * (u.X - x) + (u.Z - z) * (u.Z - z) < (u.R + reach) * (u.R + reach));
        float chosen = Mathf.Clamp(value, lowest, highest);
        for (int k = 0; k < 24; k++)
        {
            float down = value - k * .003f, up = value + k * .003f;
            if (down >= lowest && down <= highest && Free(down)) { chosen = down; break; }
            if (up >= lowest && up <= highest && Free(up)) { chosen = up; break; }
        }
        used.Add((chosen, x, z, reach));
        return chosen;
    }

    private static float Apart(List<float> used, float value, float step)
    {
        while (used.Any(u => Math.Abs(u - value) < .0025f)) value += step;
        used.Add(value);
        return value;
    }

    internal static void Solid(CopyDefinition copy, string id, string material, float x1, float y1, float z1, float x2, float y2, float z2)
    {
        Face(copy, id, material, x1, y1, z1, x2, y2, z2);
        Block(copy, id + "-collision", x1, y1, z1, x2, y2, z2);
    }

    internal static void Block(CopyDefinition copy, string id, float x1, float y1, float z1, float x2, float y2, float z2) =>
        copy.Boxes.Add(new BoxDefinition { Id = id, Kind = BoxKind.Block, Box = BoundsOf(x1, y1, z1, x2, y2, z2) });

    internal static void Face(CopyDefinition copy, string id, string material, float x1, float y1, float z1, float x2, float y2, float z2) =>
        copy.Boxes.Add(new BoxDefinition { Id = id, Kind = BoxKind.Panel, Material = material, TileMetres = 1f, Box = BoundsOf(x1, y1, z1, x2, y2, z2) });

    internal static Bounds BoundsOf(float x1, float y1, float z1, float x2, float y2, float z2)
    {
        var bounds = new Bounds();
        bounds.SetMinMax(new Vector3(Math.Min(x1, x2), Math.Min(y1, y2), Math.Min(z1, z2)), new Vector3(Math.Max(x1, x2), Math.Max(y1, y2), Math.Max(z1, z2)));
        return bounds;
    }
}
