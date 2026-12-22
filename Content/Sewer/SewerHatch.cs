using Il2CppScheduleOne.Delivery;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Property;
using MapExpansions;
using UnityEngine;

namespace Based.Content.Sewer;

// Opens the loading hatch while a delivery van stands in the alley's bay: the two leaves swing up about their outer
// edges, then the hook comes down the shaft to just over the crates. When the van has gone, the hook goes up again and the
// leaves close. Every peer reads the dock's occupant and moves its own copies; nothing is synced and nothing has a collider.
internal static class SewerHatch
{
    private const float LeafSeconds = 2f, HookSeconds = 3f, OpenAngle = 95f, LookupInterval = 2f;

    private sealed class Part
    {
        internal Transform T = null!;
        internal Vector3 Position;
        internal Quaternion Rotation;
        internal Vector3 Scale;
    }

    private static Part? _south, _north, _hook, _cable;
    // Each leaf's plate and the frame, ribs and handle that turn with it.
    private static readonly List<Part> SouthParts = new(), NorthParts = new();
    private static LoadingDock? _dock;
    private static float _leaves, _drop, _nextLookup;
    private static bool _wasOpen, _missingLogged;
    private static bool? _forced;

    internal static void Tick()
    {
        bool built = MapExpansionsApi.IsWorldStateApplied(SewerDock.ExpansionId)
            && MapExpansionsApi.GetWorldState(SewerDock.ExpansionId) == SewerDock.CompleteState;
        if (!built)
        {
            if (_south != null || _dock != null) Mod.Log("Sewer hatch: the loading hatch is not built on this peer; the animation stops.");
            Reset();
            return;
        }
        if (!Ready() && !Lookup()) return;

        bool open = _forced ?? VanInBay();
        if (open != _wasOpen)
        {
            Mod.Log(open ? "Sewer hatch opens: " + (_forced == true ? "opened from the console." : "a delivery van stands in the bay.")
                : "Sewer hatch closes: " + (_forced == false ? "closed from the console." : "the bay is empty."));
            _wasOpen = open;
        }
        float dt = Time.deltaTime;
        if (open)
        {
            _leaves = Mathf.MoveTowards(_leaves, 1f, dt / LeafSeconds);
            if (_leaves >= 1f) _drop = Mathf.MoveTowards(_drop, 1f, dt / HookSeconds);
        }
        else
        {
            _drop = Mathf.MoveTowards(_drop, 0f, dt / HookSeconds);
            if (_drop <= 0f) _leaves = Mathf.MoveTowards(_leaves, 0f, dt / LeafSeconds);
        }
        Pose();
    }

    private static bool Ready() =>
        _south?.T != null && _north?.T != null && _hook?.T != null && _cable?.T != null && _dock != null;

    private static bool VanInBay() => Van() != null;

    /// <summary>The delivery van parked in the alley's bay, or null.</summary>
    internal static Il2CppScheduleOne.Vehicles.LandVehicle? Van()
    {
        var van = _dock?.DynamicOccupant;
        return van != null && van.GetComponent<DeliveryVehicle>() != null ? van : null;
    }

    private static void Pose()
    {
        float leaf = Smooth(_leaves) * OpenAngle, drop = Smooth(_drop) * SewerDock.HookDrop;
        // Each leaf turns about its outer top edge: the south leaf's north edge rises, the north leaf's south edge.
        foreach (var part in SouthParts) Swing(part, new Vector3(0f, SewerDock.LeafTop, SewerDock.HoleSouth), Quaternion.AngleAxis(-leaf, Vector3.right));
        foreach (var part in NorthParts) Swing(part, new Vector3(0f, SewerDock.LeafTop, SewerDock.HoleNorth), Quaternion.AngleAxis(leaf, Vector3.right));

        _hook!.T.position = _hook.Position + Vector3.down * drop;
        // The cable hangs from the trolley to the hook's top: its length grows by the drop about its upper end.
        float restLength = SewerDock.CableTop - (SewerDock.HookRestTop - .02f);
        float length = restLength + drop;
        var scale = _cable!.Scale;
        scale.y *= length / restLength;
        _cable.T.localScale = scale;
        _cable.T.position = new Vector3(_cable.Position.x, SewerDock.CableTop - length / 2f, _cable.Position.z);
    }

    private static void Swing(Part part, Vector3 hinge, Quaternion turn)
    {
        hinge.x = part.Position.x;
        part.T.SetPositionAndRotation(hinge + turn * (part.Position - hinge), turn * part.Rotation);
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    private static bool Lookup()
    {
        if (Time.unscaledTime < _nextLookup) return false;
        _nextLookup = Time.unscaledTime + LookupInterval;
        var alley = GameObject.Find("MapExpansions." + SewerDock.ExpansionId);
        var room = GameObject.Find("MapExpansions." + SewerDefinition.RoomExpansionId);
        _south = Find(alley, "MapExpansions.Panel." + SewerDock.LeafSouth);
        _north = Find(alley, "MapExpansions.Panel." + SewerDock.LeafNorth);
        Collect(alley, "MapExpansions.Panel." + SewerDock.LeafSouth, SouthParts);
        Collect(alley, "MapExpansions.Panel." + SewerDock.LeafNorth, NorthParts);
        _cable = Find(room, "MapExpansions.Panel." + SewerDock.Cable);
        _hook = Find(room, SewerDock.HookName);
        _dock = FindDock();
        if (Ready())
        {
            Mod.Log($"Sewer hatch: leaves ({SouthParts.Count}+{NorthParts.Count} parts), hook, cable and the dock '{_dock!.name}' found; the hatch follows the bay.");
            _missingLogged = false;
            Pose();
            return true;
        }
        if (!_missingLogged)
            Mod.Warn("Sewer hatch: the loading hatch is built but its parts are missing (south leaf " + (_south != null) + ", north leaf "
                + (_north != null) + ", hook " + (_hook != null) + ", cable " + (_cable != null) + ", dock " + (_dock != null) + "); it stays shut.");
        _missingLogged = true;
        return false;
    }

    private static Part? Find(GameObject? root, string name)
    {
        if (root == null) return null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name)
                return new Part { T = t, Position = t.position, Rotation = t.rotation, Scale = t.localScale };
        return null;
    }

    // The plate and every part named after it ("<leaf>-frame-w", "<leaf>-rib-1", ...), each at its closed pose.
    private static void Collect(GameObject? root, string name, List<Part> parts)
    {
        parts.Clear();
        if (root == null) return;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name || t.name.StartsWith(name + "-", StringComparison.Ordinal))
                parts.Add(new Part { T = t, Position = t.position, Rotation = t.rotation, Scale = t.localScale });
    }

    private static LoadingDock? FindDock()
    {
        var property = Singleton<PropertyManager>.Instance?.GetProperty("seweroffice");
        var docks = property?.LoadingDocks;
        if (docks == null) return null;
        foreach (var dock in docks)
            if (dock != null && (dock.name == SewerDock.DockId || (dock.transform.parent != null && dock.transform.parent.name.EndsWith(SewerDock.DockId, StringComparison.Ordinal))))
                return dock;
        return null;
    }

    // From the console: open or close it regardless of the bay, or hand it back to the bay with null.
    internal static void Force(bool? open)
    {
        _forced = open;
        Mod.Log("Sewer hatch: " + (open == null ? "follows the bay again." : open.Value ? "held open from the console." : "held shut from the console."));
    }

    internal static string Describe() =>
        $"sewer hatch: leaves {_leaves:0.00}, hook {_drop:0.00}, open {_wasOpen}, forced {(_forced == null ? "no" : _forced.ToString())}, dock {(_dock != null ? _dock.name : "none")}, "
        + $"van {(_dock != null && _dock.DynamicOccupant != null ? _dock.DynamicOccupant.name : "none")}, hook at {(_hook?.T != null ? _hook.T.position.ToString() : "none")}";

    // A new scene or a rebuilt state drops the parts; the next tick finds them again at rest.
    internal static void Reset()
    {
        _south = _north = _hook = _cable = null;
        SouthParts.Clear();
        NorthParts.Clear();
        _dock = null;
        _leaves = _drop = 0f;
        _wasOpen = false;
        _nextLookup = 0f;
    }
}
