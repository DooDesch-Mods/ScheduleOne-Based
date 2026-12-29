using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Based.Content.Ming;

// The game lights rooms in two ways the wing's new surfaces have no part in: its room lamps only reach renderers on the
// indoor rendering layer, and a room's ambient light and reflections reach no further than the boxes laid out for it, with
// the sky's light outside them. The surfaces that face into the wing take the layers of the game's own walls, and the
// Sweatshop's room gets one more box over the wing. Outer walls and roof stay outdoors.
internal static class MingLight
{
    private const string PanelPrefix = "MapExpansions.Panel.";
    // Only a wing under its ceiling is a room; before that it is open to the sky.
    private const string Ceiling = PanelPrefix + "ceiling-";
    // The rendering layers of the Sweatshop's own walls: the sun's (1) and the room lamps' (2).
    private const uint IndoorWall = 3;
    // Looked up by name: the mod also builds against and runs on game versions without these types.
    private const string VolumeTypeName = "Il2CppScheduleOne.Reflections.InteriorVolume";
    private const string SpaceTypeName = "Il2CppScheduleOne.Reflections.InteriorSpace";

    private static readonly Bounds Inside = SiteKit.BoundsOf(-60.2f, -.6f, 135.85f, -53.9f, 2.9f, 145.15f);
    private static readonly Bounds Room = SiteKit.BoundsOf(-60f, -.26f, 135.9f, -53.97f, 2.85f, 145.03f);
    // The middle of the old room's own box, by which the room is found.
    private static readonly Vector3 OldRoomBox = new(-62.5f, 1.3f, 138f);

    private static GameObject? _box;
    private static float _nextSearch;
    private static int _marked;
    private static bool _noBoxes;
    private static bool _missingWarned;
    private static bool _walls = true;
    private static bool _room = true;
#if DEBUG
    private static readonly System.Collections.Generic.Dictionary<int, (MeshRenderer Renderer, uint Mask)> Before = new();
#endif

    internal static void Reset()
    {
        _box = null;
        _nextSearch = 0f;
        _marked = 0;
        _noBoxes = false;
        _missingWarned = false;
        _walls = true;
        _room = true;
#if DEBUG
        Before.Clear();
#endif
    }

    internal static void Tick()
    {
        if (Time.unscaledTime < _nextSearch) return;
        _nextSearch = Time.unscaledTime + 1f;
        var root = GameObject.Find("MapExpansions." + MingDefinition.ExpansionId);
        if (root == null) return;
        var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        bool roofed = false;
        foreach (var renderer in renderers)
            if (renderer.name.StartsWith(Ceiling, StringComparison.Ordinal)) { roofed = true; break; }
        if (!roofed) return;
        if (_walls) MarkIndoor(renderers);
        if (_room && _box == null && !_noBoxes) AddRoom();
    }

    private static void MarkIndoor(IEnumerable<MeshRenderer> renderers)
    {
        int count = 0;
        foreach (var renderer in renderers)
        {
            if (renderer.renderingLayerMask == IndoorWall || !FacesIn(renderer)) continue;
#if DEBUG
            Before[renderer.GetInstanceID()] = (renderer, renderer.renderingLayerMask);
#endif
            renderer.renderingLayerMask = IndoorWall;
            count++;
        }
        if (count == 0) return;
        _marked += count;
        Mod.Log("The Sweatshop wing: the room lamps now reach " + count + " more surface(s), " + _marked + " since the load.");
    }

    private static void AddRoom()
    {
        var volumeType = AccessTools.TypeByName(VolumeTypeName);
        var spaceType = AccessTools.TypeByName(SpaceTypeName);
        if (volumeType == null || spaceType == null)
        {
            _noBoxes = true;
            Mod.Log("The Sweatshop wing: this game version lays out no interior boxes; none to add.");
            return;
        }
        var volume = Il2CppType.From(volumeType);
        Transform? space = null;
        foreach (var found in UnityEngine.Object.FindObjectsOfType(volume))
        {
            var component = found.TryCast<Component>();
            if (component == null || (component.transform.position - OldRoomBox).sqrMagnitude > 1f) continue;
            space = component.transform.parent;
            break;
        }
        if (space == null)
        {
            if (!_missingWarned) Mod.Warn("The Sweatshop wing: the old room's interior box is not there; the wing keeps the sky's ambient light for now.");
            _missingWarned = true;
            return;
        }
        var box = new GameObject("Based_MingRoom");
        box.transform.position = Room.center;
        box.transform.SetParent(space, true);
        var added = box.AddComponent(volume);
        var wrapper = Activator.CreateInstance(volumeType, added.Pointer);
        AccessTools.DeclaredProperty(volumeType, "_size").SetValue(wrapper, Room.size);
        Rebuild(space, spaceType);
        _box = box;
        Mod.Log("The Sweatshop wing: the old room's ambient light and reflections now reach it, box of " + Room.size + " at " + Room.center + ".");
    }

    // The room reads its boxes once; it has to be told to read them again.
    private static void Rebuild(Transform space, Type spaceType)
    {
        var component = space.GetComponent(Il2CppType.From(spaceType));
        var wrapper = Activator.CreateInstance(spaceType, component.Pointer);
        AccessTools.DeclaredMethod(spaceType, "MarkDirty").Invoke(wrapper, null);
    }

    private static bool FacesIn(MeshRenderer renderer)
    {
        if (!renderer.name.StartsWith(PanelPrefix, StringComparison.Ordinal) || !Inside.Contains(renderer.bounds.center)) return false;
        var material = renderer.sharedMaterial;
        if (material == null) return false;
        string name = material.name;
        // A material the game copied at run time carries " (Instance)" behind its name.
        return name.StartsWith(MingWorld.Wall, StringComparison.Ordinal) || name.StartsWith(MingWorld.Wood, StringComparison.Ordinal)
            || name.StartsWith(MingWorld.Trim, StringComparison.Ordinal);
    }

#if DEBUG
    // Before and after from one camera. off = as MapExpansions builds it, mask = lamps only, room = box only, on = both.
    internal static void Debug(string mode)
    {
        foreach (var (renderer, mask) in Before.Values)
            if (renderer != null) renderer.renderingLayerMask = mask;
        Before.Clear();
        _marked = 0;
        _walls = mode is "on" or "mask";
        _room = mode is "on" or "room";
        var spaceType = AccessTools.TypeByName(SpaceTypeName);
        if (_box != null && spaceType != null)
        {
            _box.SetActive(_room);
            Rebuild(_box.transform.parent, spaceType);
        }
        _nextSearch = 0f;
        Mod.Log("baseddiag winglight: " + mode + ".");
    }
#endif
}
