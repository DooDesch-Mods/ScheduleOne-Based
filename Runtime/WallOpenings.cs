using UnityEngine;

namespace Based.Runtime;

// Breakthroughs in walls that the game still treats as one surface for hanging items: nothing may hang in them, and the
// crew keeps the way through them free.
internal static class WallOpenings
{
    internal static bool Open(Vector3 point) =>
        Content.Sewer.SewerHall.InOpening(point) || Content.Sewer.SewerChamber.InOpening(point);

    internal static bool Overlaps(Bounds bounds) =>
        Content.Sewer.SewerHall.OverlapsOpening(bounds) || Content.Sewer.SewerChamber.OverlapsOpening(bounds);

    // The way through a breakthrough, where the crew puts nothing back.
    internal static bool Blocks(Bounds bounds) =>
        Content.Sewer.SewerHall.BlocksDoorway(bounds) || Content.Sewer.SewerChamber.BlocksDoorway(bounds);
}
