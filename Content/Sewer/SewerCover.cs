using Il2CppScheduleOne.Core.Weather;
using UnityEngine;

namespace Based.Content.Sewer;

// The game gives a place its indoor sky and light only inside the boxes of a WorldEnclosure; the north hall behind the
// Sewer Office lies outside all of them, so walking through the opening blended the outdoor look in. The hall gets a box
// of its own in the enclosure that holds the office. The game rebuilds the enclosures with every load of the Main scene,
// so the box is added again whenever it is gone.
// A box without baked light takes its ambient light from the light probes; MapExpansions anchors each box at its own
// centre. The far wall's centre lies in the rock behind the probes, where they read black, so every box of the hall
// takes its probe light from the middle of the hall instead.
internal static class SewerCover
{
    private const string Root = "MapExpansions." + SewerDefinition.HallExpansionId;
    private const string PanelPrefix = "MapExpansions.Panel.";
    private static readonly Vector3 ProbePoint = new(51.15f, SewerHall.Floor + 1.3f, 83f);
    private static GameObject? _probe;
    private static int _anchored;
    private static readonly Bounds Hall = SiteKit.BoundsOf(SewerHall.HallWest - .5f, SewerHall.Floor - .6f, SewerHall.OfficeNorth - .05f,
        SewerHall.HallEast + .5f, SewerHall.Ceiling + .4f, SewerHall.HallNorth + .5f);
    // A point in the middle of the office, which an enclosure of the game already covers.
    private static readonly Vector3 Office = new(51.1f, SewerHall.Floor + 1f, 72f);

    private static GameObject? _box;
    private static int _misses;
    // The search walks every enclosure of the scene, so it runs at most once a second.
    private static float _nextSearch;

    internal static void Reset()
    {
        _box = null;
        _misses = 0;
        _nextSearch = 0f;
        _probe = null;
        _anchored = 0;
    }

    internal static void Tick()
    {
        if (Time.unscaledTime < _nextSearch) return;
        _nextSearch = Time.unscaledTime + 1f;
        AnchorProbes();
        if (_box != null) return;
        foreach (var world in UnityEngine.Object.FindObjectsOfType<WorldEnclosure>())
        {
            var boxes = world._enclosures;
            if (boxes == null) continue;
            for (int i = 0; i < boxes.Count; i++)
            {
                var box = boxes[i];
                if (box == null || box.IsBlendZone || !box.WithinEnclosure(Office)) continue;
                var holder = new GameObject("Based_SewerHallEnclosure");
                holder.transform.SetParent(world.transform, false);
                holder.transform.SetPositionAndRotation(Hall.center, Quaternion.identity);
                var added = holder.AddComponent<BasicEnclosure>();
                added._center = Vector3.zero;
                added._size = Hall.size;
                added._isBlendZone = false;
                boxes.Add(added);
                _box = holder;
                Mod.Log("The Sewer Office north hall joined the sky enclosure '" + world.name + "' (" + Hall.min + " to " + Hall.max + ").");
                return;
            }
        }
        // The enclosures come up with the scene; only a search that keeps failing half a minute after the load counts.
        if (++_misses != 30) return;
        Mod.Warn("No sky enclosure of the game covers the Sewer Office; the north hall keeps the outdoor sky look.");
    }

    // A state change builds new boxes; each one gets the hall's probe point.
    private static void AnchorProbes()
    {
        var root = GameObject.Find(Root);
        if (root == null) return;
        if (_probe == null)
        {
            _probe = new GameObject("Based_SewerHallProbe");
            _probe.transform.position = ProbePoint;
        }
        int count = 0;
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!renderer.name.StartsWith(PanelPrefix, StringComparison.Ordinal) || renderer.probeAnchor == _probe.transform) continue;
            renderer.probeAnchor = _probe.transform;
            count++;
        }
        if (count == 0) return;
        _anchored += count;
        Mod.Log("The Sewer Office north hall: " + count + " box(es) take their probe light from " + ProbePoint + " (" + _anchored + " since the load).");
    }
}