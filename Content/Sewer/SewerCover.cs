using Based.Runtime;
using Il2CppScheduleOne.Core.Weather;
using UnityEngine;

namespace Based.Content.Sewer;

// The game gives a place its indoor sky and light only inside the boxes of a WorldEnclosure; the rooms dug behind the
// Sewer Office lie outside all of them, so walking through an opening blended the outdoor look in. Each room gets a box
// of its own in the enclosure that holds the office. The game rebuilds the enclosures with every load of the Main scene,
// so a box is added again whenever it is gone.
// A box without baked light takes its ambient light from the light probes; MapExpansions anchors each box at its own
// centre. A far wall's centre lies in the rock behind the probes, where they read black, so every box of a room takes its
// probe light from the middle of the room instead.
internal static class SewerCover
{
    private const string PanelPrefix = "MapExpansions.Panel.";
    // A point in the middle of the office, which an enclosure of the game already covers.
    private static readonly Vector3 Office = new(51.1f, SewerHall.Floor + 1f, 72f);

    private sealed class Room
    {
        internal Room(string name, string expansionId, Bounds inside, Vector3 probePoint)
        {
            Name = name;
            Root = "MapExpansions." + expansionId;
            Inside = inside;
            ProbePoint = probePoint;
        }

        internal readonly string Name, Root;
        internal readonly Bounds Inside;
        internal readonly Vector3 ProbePoint;
        internal GameObject? Box, Probe;
        // One of the panels that was anchored: gone once the room is built anew.
        internal MeshRenderer? Witness;
        internal int Anchored;
    }

    private static readonly Room[] Rooms =
    {
        new("north hall", SewerDefinition.HallExpansionId,
            SiteKit.BoundsOf(SewerHall.HallWest - .5f, SewerHall.Floor - .6f, SewerHall.OfficeNorth - .05f,
                SewerHall.HallEast + .5f, SewerHall.Ceiling + .4f, SewerHall.HallNorth + .5f),
            new Vector3(51.15f, SewerHall.Floor + 1.3f, 83f)),
        new("mushroom room", SewerDefinition.RoomExpansionId, SewerChamber.Room, SewerChamber.ProbeAt)
    };

    // Both lookups walk the whole scene. The panels change only with a room's world state; the enclosures come up with
    // the scene, so that search stops after its tries.
    private static readonly WorldStateGate Gate = new("Sewer sky cover", 3, 2f, SewerDefinition.HallExpansionId, SewerDefinition.RoomExpansionId);
    private const int Searches = 30;
    private static int _misses;

    internal static void Reset()
    {
        _misses = 0;
        Gate.Reset();
        foreach (var room in Rooms)
        {
            room.Box = null;
            room.Probe = null;
            room.Witness = null;
            room.Anchored = 0;
        }
    }

    // Called once a second.
    internal static void Tick()
    {
        foreach (var room in Rooms)
            if (room.Witness is not null && room.Witness == null)
            {
                room.Witness = null;
                Gate.Retry();
            }
        if (Gate.Due())
            foreach (var room in Rooms) AnchorProbes(room);
        if (_misses >= Searches || Rooms.All(r => r.Box != null)) return;
        foreach (var world in UnityEngine.Object.FindObjectsOfType<WorldEnclosure>())
        {
            var boxes = world._enclosures;
            if (boxes == null) continue;
            for (int i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                if (box == null || box.IsBlendZone || !box.WithinEnclosure(Office)) continue;
                foreach (var room in Rooms)
                    if (room.Box == null) Join(world, boxes, room);
                return;
            }
        }
        // The enclosures come up with the scene; only a search that keeps failing half a minute after the load counts.
        if (++_misses != Searches) return;
        Mod.Warn("No sky enclosure of the game covers the Sewer Office; its new rooms keep the outdoor sky look.");
    }

    private static void Join(WorldEnclosure world, Il2CppSystem.Collections.Generic.List<BasicEnclosure> boxes, Room room)
    {
        var holder = new GameObject("Based_SewerEnclosure " + room.Name);
        holder.transform.SetParent(world.transform, false);
        holder.transform.SetPositionAndRotation(room.Inside.center, Quaternion.identity);
        var added = holder.AddComponent<BasicEnclosure>();
        added._center = Vector3.zero;
        added._size = room.Inside.size;
        added._isBlendZone = false;
        boxes.Add(added);
        room.Box = holder;
        Mod.Log("The Sewer Office " + room.Name + " joined the sky enclosure '" + world.name + "' (" + room.Inside.min + " to " + room.Inside.max + ").");
    }

    // A state change builds new boxes; each one gets its room's probe point.
    private static void AnchorProbes(Room room)
    {
        var root = GameObject.Find(room.Root);
        if (root == null) return;
        if (room.Probe == null)
        {
            room.Probe = new GameObject("Based_SewerProbe " + room.Name);
            room.Probe.transform.position = room.ProbePoint;
        }
        int count = 0;
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!renderer.name.StartsWith(PanelPrefix, StringComparison.Ordinal)) continue;
            room.Witness = renderer;
            if (renderer.probeAnchor == room.Probe.transform) continue;
            renderer.probeAnchor = room.Probe.transform;
            count++;
        }
        if (count == 0) return;
        room.Anchored += count;
        Mod.Log("The Sewer Office " + room.Name + ": " + count + " box(es) take their probe light from " + room.ProbePoint + " (" + room.Anchored + " since the load).");
    }
}
