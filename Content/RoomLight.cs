using Based.Content.Barn;
using Based.Content.Bungalow;
using Based.Content.Ming;
using Based.Content.MotelRoom;
using Based.Content.Sewer;
using Based.Content.StorageUnit;
using Based.Runtime;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Based.Content;

// The game lights rooms in two ways a built room's new surfaces have no part in: its room lamps only reach renderers on the
// indoor rendering layer, and a room's ambient light and reflections reach no further than the boxes laid out for it, with
// the sky's light outside them. The built surfaces of a finished room join that layer, and the property's own room gets one
// more box over each built one. Outer walls and roof stay outdoors. The motel's cellar is left out: it is meant to be dark.
// A dig under rock gets neither: its work lamps are spots that point down, so a soft point light beside each one carries
// their light to the rock walls.
internal static class RoomLight
{
    private const string PanelPrefix = "MapExpansions.Panel.", LiningPrefix = "MapExpansions.Lining ";
    // The rendering layer the game's room lamps light.
    private const uint Indoor = 2;
    // Looked up by name: the mod also builds against and runs on game versions without these types.
    private const string VolumeTypeName = "Il2CppScheduleOne.Reflections.InteriorVolume";
    private const string SpaceTypeName = "Il2CppScheduleOne.Reflections.InteriorSpace";
    // How far a wall's or ceiling's own middle lies outside the room it closes in.
    private const float Shell = .3f;
    private const string FillName = "Based_DigFill";

    // The middle of one of the property's own boxes, by which its room is found.
    private static readonly Vector3 BarnAt = new(191.95f, 2.45f, -11f);
    private static readonly Vector3 BungalowAt = new(-173f, -2.2f, 112.35f);
    private static readonly Vector3 StorageAt = new(-6.5f, 1.6f, 109.25f);
    private static readonly Vector3 SewerOfficeAt = new(51.1f, -7.7f, 72.1f);
    private static readonly Vector3 MotelRoomAt = new(-70.9f, 2.1f, 84.2f);
    private static readonly Vector3 SweatshopAt = new(-62.5f, 1.3f, 138f);

    private sealed class Room
    {
        public readonly string Name, Expansion;
        // The built ceiling without which the room is open to the sky; null where its lamps are the sign, which come with
        // the roof.
        public readonly string? Ceiling;
        public readonly Vector3 Property;
        public readonly Bounds[] Boxes;
        // The game's object a hollowed room hangs under. MapExpansions lines the room there, outside the expansion's root.
        public string? Hollowed { get; init; }
        // Dug out of rock: until its ceiling is in, only its work lamps light it.
        public bool Dig { get; init; }
        public readonly List<UnityEngine.Light> Fills = new();
        public readonly List<GameObject> Added = new();
        public int Marked;
        public bool Warned, HollowedMissing, NoSpot;
        // A room is looked up again only after its expansion's world state changed, or what was lit came apart.
        public readonly WorldStateGate Gate;
        public GameObject? Root;
        // For a room whose property box was not there yet: when to try again, and how long the last wait was.
        public float Again, Wait;

        public Room(string name, string expansion, string? ceiling, Vector3 property, params Bounds[] boxes)
        {
            Name = name;
            Expansion = "MapExpansions." + expansion;
            Ceiling = ceiling == null ? null : PanelPrefix + ceiling;
            Property = property;
            Boxes = boxes;
            Gate = new WorldStateGate("Room light " + name, 3, 3f, expansion);
        }
    }

    private static readonly Room[] Rooms =
    {
        new("sweatshop wing", MingDefinition.ExpansionId, "ceiling-", SweatshopAt, Box(-60f, -.26f, 135.9f, -53.97f, 2.85f, 145.03f)),
        new("barn cellar", BarnDefinition.CellarExpansionId, null, BarnAt, Box(183.2f, -3f, -18.1f, 200.7f, -.2f, -4.1f)),
        new("barn lean-to", BarnDefinition.LeanToExpansionId, null, BarnAt, Box(182.9f, .1f, -3.4f, 200.9f, 3.24f, -.4f)),
        // The upper floor is L shaped: the terrace east of the south rooms stays outdoors.
        new("bungalow upper floor", BungalowDefinition.StoreyExpansionId, null, BungalowAt,
            Box(-176.17f, -.65f, 109.23f, -169.85f, 2.35f, 121.63f), Box(-169.85f, -.65f, 115.35f, -163.75f, 2.35f, 121.63f)),
        new("bungalow sunroom", BungalowDefinition.SunroomExpansionId, null, BungalowAt, Box(-183.05f, -3.7f, 109.3f, -176.17f, -.85f, 121.4f)),
        new("storage loft", StorageDefinition.ExpansionId, "loft-ceiling", StorageAt, Box(-8.75f, 3.25f, 103.8f, -2.05f, 6f, 113.8f))
            { Hollowed = "Unit6" },
        // One room with the loft: the walkway and the unit east of it. The ceiling panel is the loft's own, run on to the
        // east wall, so the lamps are the sign.
        new("storage east room", StorageDefinition.ExpansionId, null, StorageAt, Box(-2.05f, 3.25f, 103.8f, 3.25f, 6f, 113.8f))
            { Hollowed = "Unit5" },
        // With the walkway in front of the room, up to its kerb.
        new("storage south room", StorageDefinition.ExpansionId, "south-ceiling", StorageAt, Box(-2.05f, 3.25f, 94.3f, 3.25f, 6f, 103.8f))
            { Hollowed = "Unit4" },
        new("sewer hall", SewerDefinition.HallExpansionId, "hall-ceiling", SewerOfficeAt, Box(47.15f, -9f, 75.05f, 55.15f, -6.4f, 90.05f))
            { Dig = true },
        new("sewer room", SewerDefinition.RoomExpansionId, "room-ceiling", SewerOfficeAt, Box(40.15f, -9f, 71.55f, 46.15f, -6.4f, 80.55f))
            { Dig = true },
        new("motel annex", MotelDefinition.ExpansionId, null, MotelRoomAt, Box(-73.89f, .72f, 75.94f, -67.89f, 3.52f, 80.94f)),
        new("motel back room", MotelDefinition.BackRoomExpansionId, "ceiling", MotelRoomAt, Box(-80.74f, .72f, 81.66f, -74.24f, 3.3f, 86.66f)),
    };

    private static int _next;
    private static bool _noBoxes;
    private static bool _walls = true;
    private static bool _room = true;
    private static bool _fill = true;
    private static float _fillIntensity = 3.5f, _fillRange = 3.2f;
#if DEBUG
    private static readonly Dictionary<int, (MeshRenderer Renderer, uint Mask)> Before = new();
#endif

    private static Bounds Box(float x1, float y1, float z1, float x2, float y2, float z2) => SiteKit.BoundsOf(x1, y1, z1, x2, y2, z2);

    internal static void Reset()
    {
        foreach (var room in Rooms)
        {
            room.Added.Clear();
            room.Marked = 0;
            room.Warned = false;
            room.HollowedMissing = false;
            room.NoSpot = false;
            room.Fills.Clear();
            room.Root = null;
            room.Again = room.Wait = 0f;
            room.Gate.Reset();
        }
        _next = 0;
        _noBoxes = false;
        _walls = true;
        _room = true;
        _fill = true;
#if DEBUG
        Before.Clear();
#endif
    }

    // Called once a second; at most one room is looked up per call. The lookup walks the whole scene, so a room that
    // has had its tries stays alone until something about it changes.
    internal static void Tick()
    {
        for (int i = 0; i < Rooms.Length; i++)
        {
            var room = Rooms[_next];
            _next = (_next + 1) % Rooms.Length;
            // A rebuild destroys the root that was lit.
            if (room.Root is not null && room.Root == null)
            {
                room.Root = null;
                room.Gate.Retry();
            }
            bool again = room.Again > 0f && Time.unscaledTime >= room.Again;
            if (!again && !room.Gate.Due()) continue;
            room.Again = 0f;
            Apply(room);
            return;
        }
    }

    private static void Apply(Room room)
    {
        var root = GameObject.Find(room.Expansion);
        if (root == null) return;
        room.Root = root;
        var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        if (!Finished(room, root, renderers))
        {
            if (room.Dig && _fill) Fill(room, root);
            return;
        }
        if (_walls)
        {
            MarkIndoor(room, renderers.Where(renderer => renderer.name.StartsWith(PanelPrefix, StringComparison.Ordinal)
                && Within(room, renderer.bounds.center)));
            if (room.Hollowed != null) MarkIndoor(room, Lining(room));
        }
        // A reloaded scene took the added boxes with it.
        room.Added.RemoveAll(box => box == null);
        if (_room && room.Added.Count == 0 && !_noBoxes) AddBoxes(room);
    }

    private static bool Finished(Room room, GameObject root, IEnumerable<MeshRenderer> renderers)
    {
        if (room.Ceiling != null)
        {
            foreach (var renderer in renderers)
                if (renderer.name.StartsWith(room.Ceiling, StringComparison.Ordinal) && Within(room, renderer.bounds.center)) return true;
            return false;
        }
        foreach (var light in root.GetComponentsInChildren<UnityEngine.Light>(true))
            if (Within(room, light.transform.position)) return true;
        return false;
    }

    // The fill hangs under its lamp, so it goes when the next state takes the lamp away. No shadows, and a short reach:
    // the office's walls stop no light.
    private static void Fill(Room room, GameObject root)
    {
        int lamps = 0, added = 0;
        foreach (var lamp in root.GetComponentsInChildren<UnityEngine.Light>(true))
        {
            if (lamp.type != LightType.Spot || !Within(room, lamp.transform.position)) continue;
            lamps++;
            if (lamp.transform.Find(FillName) != null) continue;
            room.Fills.Add(VanceTripKit.Lamp(lamp.transform, FillName, Vector3.zero, lamp.color, _fillRange, _fillIntensity));
            added++;
        }
        room.Fills.RemoveAll(light => light == null);
        if (added > 0)
            Mod.Log("The " + room.Name + " dig: " + added + " fill light(s) beside its work lamps, intensity " + _fillIntensity + ", range " + _fillRange + " m.");
        if (lamps > 0 || room.NoSpot) return;
        room.NoSpot = true;
        Mod.Warn("The " + room.Name + " dig has no spot lamp; its walls get no fill light.");
    }

    private static bool Within(Room room, Vector3 point)
    {
        foreach (var box in room.Boxes)
        {
            var shell = box;
            shell.Expand(Shell * 2f);
            if (shell.Contains(point)) return true;
        }
        return false;
    }

    // A hollowed room's walls and floor: MapExpansions draws them as one lining under the game's own object.
    private static IEnumerable<MeshRenderer> Lining(Room room)
    {
        var hollowed = GameObject.Find(room.Hollowed);
        if (hollowed == null)
        {
            if (!room.HollowedMissing) Mod.Warn("The " + room.Name + ": the game's " + room.Hollowed + " is not there; its walls and floor stay unlit by the lamps.");
            room.HollowedMissing = true;
            return Array.Empty<MeshRenderer>();
        }
        return hollowed.GetComponentsInChildren<MeshRenderer>(true)
            .Where(renderer => renderer.name.StartsWith(LiningPrefix, StringComparison.Ordinal));
    }

    // Only the built surfaces: what MapExpansions copies from the game keeps the layers it has there.
    private static void MarkIndoor(Room room, IEnumerable<MeshRenderer> renderers)
    {
        int count = 0;
        foreach (var renderer in renderers)
        {
            if ((renderer.renderingLayerMask & Indoor) != 0) continue;
#if DEBUG
            Before[renderer.GetInstanceID()] = (renderer, renderer.renderingLayerMask);
#endif
            renderer.renderingLayerMask |= Indoor;
            count++;
        }
        if (count == 0) return;
        room.Marked += count;
        Mod.Log("The " + room.Name + ": the room lamps now reach " + count + " more surface(s), " + room.Marked + " since the load.");
    }

    private static void AddBoxes(Room room)
    {
        var volumeType = AccessTools.TypeByName(VolumeTypeName);
        var spaceType = AccessTools.TypeByName(SpaceTypeName);
        if (volumeType == null || spaceType == null)
        {
            _noBoxes = true;
            Mod.Log("Built rooms: this game version lays out no interior boxes; none to add.");
            return;
        }
        var volume = Il2CppType.From(volumeType);
        Transform? space = null;
        foreach (var found in UnityEngine.Object.FindObjectsOfType(volume))
        {
            var component = found.TryCast<Component>();
            if (component == null || (component.transform.position - room.Property).sqrMagnitude > 1f) continue;
            space = component.transform.parent;
            break;
        }
        if (space == null)
        {
            if (!room.Warned) Mod.Warn("The " + room.Name + ": the property's own interior box is not there; the room keeps the sky's ambient light for now.");
            room.Warned = true;
            room.Wait = room.Wait > 0f ? Math.Min(room.Wait * 2f, 120f) : 10f;
            room.Again = Time.unscaledTime + room.Wait;
            return;
        }
        foreach (var bounds in room.Boxes)
        {
            var box = new GameObject("Based_RoomLight " + room.Name);
            box.transform.position = bounds.center;
            box.transform.SetParent(space, true);
            var added = box.AddComponent(volume);
            var wrapper = Activator.CreateInstance(volumeType, added.Pointer);
            AccessTools.DeclaredProperty(volumeType, "_size").SetValue(wrapper, bounds.size);
            room.Added.Add(box);
            Mod.Log("The " + room.Name + ": the property's ambient light and reflections now reach it, box of " + bounds.size + " at " + bounds.center + ".");
        }
        Rebuild(space, spaceType);
    }

    // The room reads its boxes once; it has to be told to read them again.
    private static void Rebuild(Transform space, Type spaceType)
    {
        var component = space.GetComponent(Il2CppType.From(spaceType));
        var wrapper = Activator.CreateInstance(spaceType, component.Pointer);
        AccessTools.DeclaredMethod(spaceType, "MarkDirty").Invoke(wrapper, null);
    }

#if DEBUG
    // Before and after from one camera. off = as MapExpansions builds it, mask = lamps only, room = boxes only, on = all,
    // with the digs' fill lights. A fill intensity or range above zero replaces the built-in one until the next load.
    internal static void Debug(string mode, float fillIntensity = 0f, float fillRange = 0f)
    {
        foreach (var (renderer, mask) in Before.Values)
            if (renderer != null) renderer.renderingLayerMask = mask;
        Before.Clear();
        _walls = mode is "on" or "mask";
        _room = mode is "on" or "room";
        _fill = mode == "on";
        if (fillIntensity > 0f) _fillIntensity = fillIntensity;
        if (fillRange > 0f) _fillRange = fillRange;
        var spaceType = AccessTools.TypeByName(SpaceTypeName);
        foreach (var room in Rooms)
        {
            room.Marked = 0;
            // Destroyed at once: the next Apply looks for them by name.
            foreach (var fill in room.Fills)
                if (fill != null) UnityEngine.Object.DestroyImmediate(fill.gameObject);
            room.Fills.Clear();
            foreach (var box in room.Added)
            {
                if (box == null) continue;
                box.SetActive(_room);
                if (spaceType != null) Rebuild(box.transform.parent, spaceType);
            }
            Apply(room);
        }
        Mod.Log("baseddiag roomlight: " + mode + ".");
    }

    // One line per room: whether it is built, how many surfaces joined the lamps' layer, how many boxes it got.
    internal static void Report()
    {
        foreach (var room in Rooms)
            Mod.Log("baseddiag roomlight: " + room.Name + " built=" + (GameObject.Find(room.Expansion) != null)
                + " surfaces=" + room.Marked + " boxes=" + room.Added.Count + " fills=" + room.Fills.Count(light => light != null) + ".");
    }
#endif
}
