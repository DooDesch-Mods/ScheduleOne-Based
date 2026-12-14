using MapExpansions;
using UnityEngine;

namespace Based.Content;

// One wall that a breakthrough has cut open. The wall runs along world X (AlongX; its thickness lies in Z, from Low to
// High) or along world Z (thickness in X). RoomOnHigh says which face the room is on: the room's wood panelling stays on
// that face. HighSkin and LowSkin are the materials of the plaster on the face at High and at Low, each with the metres
// one texture repeat covers; an empty skin leaves that face bare, for masonry that was never plastered. Core is the masonry under the plaster. Panel is the wainscot up to PanelTop, Timber the
// beams and posts. Floor is the level the stumps and offcuts stand on. Course is the height of one masonry course.
internal readonly record struct WallSpec(
    bool AlongX, float Low, float High, bool RoomOnHigh, float Floor,
    string Core, float CoreTile,
    string HighSkin, float HighTile, string LowSkin, float LowTile,
    string Panel, float PanelTop, float PanelTile,
    string Timber, float TimberTile,
    float Course = .075f);

// What a breakthrough leaves of a wall and what a site puts around it: toothed masonry stumps at both ends of the
// opening, scraps of the wall's foot between them, timber headers and posts that hold the remains, and heaps of rubble.
// Every part is a box of a copy; solid parts also get a "-collision" block with the same bounds.
internal static class Breakthrough
{
    // Widths of the stump columns, from the standing wall towards the tear.
    internal static readonly float[] StumpWidths = { .09f, .07f, .1f, .06f, .08f, .11f, .07f, .09f, .06f, .1f };

    // Courses higher than this block the player; lower ones are stepped over.
    private const float BlockingRise = .4f;
    // Skins stand this far off the masonry so the faces do not fight over the same plane.
    private const float SkinOffset = .012f;

    // The broken wall between two stumps: a stump at each end, the foot of the wall in scraps between them. The seed
    // comes from the id, so a wall looks the same on every peer and every load.
    internal static void BrokenWall(CopyDefinition geometry, string id, in WallSpec wall, float start, float end, float startHeight, float endHeight)
    {
        int seed = id.Sum(c => c);
        Stump(geometry, id + "-a", wall, start, 1, StumpWidths, startHeight, seed);
        Stump(geometry, id + "-b", wall, end, -1, StumpWidths, endHeight, seed + 3);
        Feet(geometry, id, wall, start, end, StumpWidths.Sum(), seed);
    }

    // Whole courses of masonry fall away from the standing wall, each course a little longer or shorter than the last.
    // The plaster on both faces came off higher up than the masonry behind it, and further the nearer it is to the tear.
    internal static void Stump(CopyDefinition geometry, string id, in WallSpec wall, float from, int direction, float[] widths, float height, int seed)
    {
        float[] profile = { 1f, .9f, .94f, .72f, .78f, .55f, .6f, .36f, .22f, .1f };
        float[] wobble = { .03f, -.04f, .02f, .05f, -.03f, 0f, -.02f };
        float[] tear = { .02f, .08f, .05f, .15f, .11f, .24f, .18f, .3f, .25f, .33f };
        float floor = wall.Floor, course = wall.Course;
        float cursor = from, highEdge = float.MaxValue, lowEdge = float.MaxValue;
        for (int i = 0; i < widths.Length; i++)
        {
            float next = cursor + direction * widths[i], a = Math.Min(cursor, next), b = Math.Max(cursor, next);
            float rise = Math.Max(course, Mathf.Round(height * (profile[i] + wobble[(i + seed) % wobble.Length]) / course) * course);
            float top = floor + rise;
            string part = id + "-" + i;
            Part(geometry, part, wall.Core, wall.CoreTile, wall, wall.Low, wall.High, a, b, floor, top, rise > BlockingRise);

            // The edge only falls towards the tear, so no plaster shows as a slit inside standing plaster.
            float highSkin = highEdge = Math.Min(highEdge, top - height * tear[i]);
            float lowSkin = lowEdge = Math.Min(lowEdge, top - height * tear[Math.Min(i + 1 + seed % 2, tear.Length - 1)]);
            if (highSkin > floor + .03f && wall.HighSkin.Length > 0)
                Part(geometry, part + "-room", wall.HighSkin, wall.HighTile, wall, wall.High, wall.High + SkinOffset, a, b, floor, highSkin, false);
            if (lowSkin > floor + .03f && wall.LowSkin.Length > 0)
                Part(geometry, part + "-outer", wall.LowSkin, wall.LowTile, wall, wall.Low - SkinOffset, wall.Low, a, b, floor, lowSkin, false);
            // The room's wood panelling stays on its plaster.
            float panel = Math.Min(wall.RoomOnHigh ? highSkin : lowSkin, wall.PanelTop);
            if (panel > floor + .03f)
            {
                if (wall.RoomOnHigh)
                    Part(geometry, part + "-panel", wall.Panel, wall.PanelTile, wall, wall.High + SkinOffset, wall.High + 2 * SkinOffset, a, b, floor, panel, false);
                else
                    Part(geometry, part + "-panel", wall.Panel, wall.PanelTile, wall, wall.Low - 2 * SkinOffset, wall.Low - SkinOffset, a, b, floor, panel, false);
            }
            cursor = next;
        }
    }

    // Scraps of the wall's foot between the two stumps. stumpLength is the summed width of one stump, so the scraps stop
    // short of both.
    internal static void Feet(CopyDefinition geometry, string id, in WallSpec wall, float start, float end, float stumpLength, int seed)
    {
        float[] pieces = { .16f, .09f, .2f, .12f, .18f, .07f, .14f, .1f };
        float[] gaps = { .12f, .26f, .08f, .34f, .17f, .4f, .14f };
        float[] heights = { .07f, .03f, .1f, .05f, .08f, .02f, .06f };
        float cursor = start + stumpLength;
        for (int i = 0; cursor + .05f < end - stumpLength; i++)
        {
            float next = Math.Min(cursor + pieces[(i + seed) % pieces.Length], end - stumpLength);
            // Each scrap stands at least 6 mm inside both faces of the wall: a face in a wall's plane would flicker, and a
            // vanilla wall face can sit 3 mm off the spec's line (the motel's inner face at -73.893 against -73.89).
            float top = wall.Floor + heights[(i + seed) % heights.Length], inset = .006f + i % 3 * .012f;
            Part(geometry, id + "-foot-" + i, wall.Core, wall.CoreTile, wall, wall.Low + inset, wall.High - inset, cursor, next, wall.Floor, top, false);
            cursor = next + gaps[(i + seed) % gaps.Length];
        }
    }

    // A solid timber beam over what the cut leaves standing. The box is given in world coordinates; idPrefix keeps its
    // part name apart from the parts a site builds itself.
    internal static void Header(CopyDefinition geometry, string id, in WallSpec wall, float x1, float y1, float z1, float x2, float y2, float z2, string idPrefix = "") =>
        Box(geometry, idPrefix + id, wall.Timber, wall.TimberTile, true, x1, y1, z1, x2, y2, z2);

    // A square timber post, 12 cm across, from lift over the floor up to top. idPrefix keeps its part name apart from the
    // other posts a site builds; a small lift keeps its foot out of the plane of the stumps' feet it stands among.
    internal static void Post(CopyDefinition geometry, string id, in WallSpec wall, float x, float z, float top, string idPrefix = "", float lift = 0f) =>
        Box(geometry, idPrefix + id, wall.Timber, wall.TimberTile, true, x - .06f, wall.Floor + lift, z - .06f, x + .06f, top, z + .06f);

    // A low mound of broken masonry with some flat shards of plaster. A box cannot turn on its own, so each handful is
    // a copy of the anchor with its own yaw around the middle of the heap. The shards take the wall's high or low skin;
    // the footing level is the wall's floor.
    internal static void Rubble(ICollection<CopyDefinition> copies, string id, in WallSpec wall, string anchor, Vector3 anchorPoint, float x, float z, float radius, int seed)
    {
        var random = new System.Random(seed);
        float Between(float from, float to) => from + (float)random.NextDouble() * (to - from);
        var centre = new Vector3(x, wall.Floor, z);
        // The heights of all bottoms and tops in the heap: two pieces that overlap with a face in one plane would flicker.
        // The floor counts as a top: a shard sunk until its top meets the floor's top would flicker with it.
        var bottoms = new List<float>();
        var tops = new List<float> { wall.Floor };
        for (int turn = 0; turn < 3; turn++)
        {
            float yaw = Between(0f, 180f);
            var handful = new CopyDefinition
            {
                Id = id + "-" + turn, Template = anchor, Frame = anchor, OwnMesh = false, Obstacle = false,
                At = new LocalPoint(centre - Quaternion.Euler(0, yaw, 0) * (centre - anchorPoint), yaw)
            };
            int pieces = Math.Max(2, (int)(radius * 18f));
            for (int i = 0; i < pieces; i++)
            {
                float angle = Between(0f, Mathf.PI * 2f), distance = radius * Mathf.Sqrt(Between(0f, 1f));
                float px = x + Mathf.Cos(angle) * distance, pz = z + Mathf.Sin(angle) * distance;
                float bottom = wall.Floor + Between(0f, (1f - distance / radius) * radius * .5f);
                bool shard = random.Next(4) == 0 && wall.HighSkin.Length > 0 && wall.LowSkin.Length > 0;
                bool high = shard && random.Next(2) == 0;
                string material = !shard ? wall.Core : high ? wall.HighSkin : wall.LowSkin;
                float tile = !shard ? wall.CoreTile : high ? wall.HighTile : wall.LowTile;
                float halfLength = Between(.05f, .12f), halfWidth = Between(.03f, .06f), tall = shard ? .012f : Between(.05f, .085f);
                // A piece whose bottom or top comes within 3 mm of another's sinks in 3 mm steps until it is clear.
                while (bottoms.Exists(b => Math.Abs(b - bottom) < .003f) || tops.Exists(t => Math.Abs(t - (bottom + tall)) < .003f))
                    bottom -= .003f;
                bottoms.Add(bottom);
                tops.Add(bottom + tall);
                Box(handful, "piece-" + i, material, tile, false, px - halfLength, bottom, pz - halfWidth, px + halfLength, bottom + tall, pz + halfWidth);
            }
            copies.Add(handful);
        }
    }

    // A box laid in the wall's own axes: low and high are its thickness, start and end its length along the wall. On a
    // wall along Z the world axes x and z swap.
    private static void Part(CopyDefinition geometry, string id, string material, float tile, in WallSpec wall, float low, float high, float start, float end, float bottom, float top, bool solid)
    {
        if (wall.AlongX) Box(geometry, id, material, tile, solid, start, bottom, low, end, top, high);
        else Box(geometry, id, material, tile, solid, low, bottom, start, high, top, end);
    }

    // The visible box, and for a solid part a collider with the same bounds.
    private static void Box(CopyDefinition geometry, string id, string material, float tile, bool solid, float x1, float y1, float z1, float x2, float y2, float z2)
    {
        var bounds = new Bounds();
        bounds.SetMinMax(new Vector3(x1, y1, z1), new Vector3(x2, y2, z2));
        geometry.Boxes.Add(new BoxDefinition { Id = id, Kind = BoxKind.Panel, Material = material, TileMetres = tile, Box = bounds });
        if (solid) geometry.Boxes.Add(new BoxDefinition { Id = id + "-collision", Kind = BoxKind.Block, Box = bounds });
    }
}
