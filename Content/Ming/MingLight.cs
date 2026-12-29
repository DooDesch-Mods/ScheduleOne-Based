using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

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
    // Ambient light added on top of the old room's probe; zero takes the probe as it is.
    private static float _lift = 0f;

    private static GameObject? _probe;
    private static float _nextSearch;
    private static int _anchored;
    private static bool _liftFailed;
#if DEBUG
    private static bool _off;
    private static readonly System.Collections.Generic.Dictionary<int, (MeshRenderer Renderer, Transform? Own, LightProbeUsage Usage)> Before = new();
#endif

    internal static void Reset()
    {
        _probe = null;
        _nextSearch = 0f;
        _anchored = 0;
        _liftFailed = false;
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
            Before[renderer.GetInstanceID()] = (renderer, renderer.probeAnchor, renderer.lightProbeUsage);
#endif
            renderer.probeAnchor = _probe.transform;
            if (_lift != 0f && !_liftFailed) Lift(renderer);
            count++;
        }
        if (count == 0) return;
        _anchored += count;
        Mod.Log("The Sweatshop wing: " + count + " surface(s) take their probe light from the old room at " + _probe.transform.position
            + ", lift " + _lift.ToString("0.000") + " (" + _anchored + " since the load).");
    }

    private static void Lift(MeshRenderer renderer)
    {
        try
        {
            LightProbes.GetInterpolatedProbe(_probe!.transform.position, renderer, out var sh);
            sh.AddAmbientLight(new Color(_lift, _lift, _lift));
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            block.CopySHCoefficientArraysFrom(new Il2CppStructArray<SphericalHarmonicsL2>(new[] { sh }));
            renderer.SetPropertyBlock(block);
            renderer.lightProbeUsage = LightProbeUsage.CustomProvided;
        }
        catch (Exception error)
        {
            _liftFailed = true;
            Mod.Warn("The Sweatshop wing: the light could not be lifted; it takes the old room's probe as it is: " + error.Message);
        }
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
    // Before and after from one camera: off gives every surface its own light back; on applies it again, from another
    // point or with another lift.
    internal static void Debug(bool on, Vector3? at, float? lift)
    {
        foreach (var (renderer, own, usage) in Before.Values)
            if (renderer != null)
            {
                renderer.probeAnchor = own;
                renderer.lightProbeUsage = usage;
            }
        Before.Clear();
        _anchored = 0;
        _off = !on;
        if (lift.HasValue) _lift = lift.Value;
        if (at.HasValue && _probe != null) _probe.transform.position = at.Value;
        _nextSearch = 0f;
        Mod.Log("baseddiag winglight: " + (on ? "on at " + (_probe != null ? _probe.transform.position : OldRoom) + ", lift " + _lift.ToString("0.000") : "off") + ".");
    }
#endif
}
