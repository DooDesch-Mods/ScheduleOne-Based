using UnityEngine;

namespace Based.Content.Ming;

// The wing stands where the game baked no indoor light probes: its surfaces took the open air's light and ended in a hard,
// dark edge against the old room. MapExpansions anchors each box at its own centre; the surfaces that face into the room
// take their probe light and reflections from a point inside the old room instead. Outer walls and roof keep the sky's.
internal static class MingLight
{
    private const string PanelPrefix = "MapExpansions.Panel.";
    // Only a wing under its ceiling is a room; before that it is open to the sky.
    private const string Ceiling = PanelPrefix + "ceiling-";

    private static readonly Vector3 OldRoom = new(-61.5f, MingWorld.FloorY + 1.4f, 139f);
    private static readonly Bounds Inside = SiteKit.BoundsOf(-60.2f, -.6f, 135.85f, -53.9f, 2.9f, 145.15f);

    private static GameObject? _probe;
    private static float _nextSearch;
    private static int _anchored;
#if DEBUG
    private static bool _off;
    private static readonly System.Collections.Generic.Dictionary<int, (MeshRenderer Renderer, Transform? Own)> Before = new();
#endif

    internal static void Reset()
    {
        _probe = null;
        _nextSearch = 0f;
        _anchored = 0;
#if DEBUG
        _off = false;
        Before.Clear();
#endif
    }

    internal static void Tick()
    {
        if (Time.unscaledTime < _nextSearch) return;
        _nextSearch = Time.unscaledTime + 1f;
#if DEBUG
        if (_off) return;
#endif
        var root = GameObject.Find("MapExpansions." + MingDefinition.ExpansionId);
        if (root == null) return;
        var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
        bool roofed = false;
        foreach (var renderer in renderers)
            if (renderer.name.StartsWith(Ceiling, StringComparison.Ordinal)) { roofed = true; break; }
        if (!roofed) return;
        if (_probe == null)
        {
            _probe = new GameObject("Based_MingProbe");
            _probe.transform.position = OldRoom;
        }
        int count = 0;
        foreach (var renderer in renderers)
        {
            if (renderer.probeAnchor == _probe.transform || !FacesIn(renderer)) continue;
#if DEBUG
            Before[renderer.GetInstanceID()] = (renderer, renderer.probeAnchor);
#endif
            renderer.probeAnchor = _probe.transform;
            count++;
        }
        if (count == 0) return;
        _anchored += count;
        Mod.Log("The Sweatshop wing: " + count + " surface(s) take their probe light from the old room at " + _probe.transform.position + " (" + _anchored + " since the load).");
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
    // Before and after from one camera: off gives every surface its own anchor back, a point moves the probe.
    internal static void Debug(bool on, Vector3? at)
    {
        _off = !on;
        if (!on)
        {
            foreach (var (renderer, own) in Before.Values)
                if (renderer != null) renderer.probeAnchor = own;
            Before.Clear();
            _anchored = 0;
        }
        else if (at.HasValue && _probe != null) _probe.transform.position = at.Value;
        _nextSearch = 0f;
        Mod.Log("baseddiag winglight: " + (on ? "on" + (at.HasValue ? " at " + at.Value : "") : "off") + ".");
    }
#endif
}
