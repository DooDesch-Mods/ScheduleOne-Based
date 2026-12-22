using System;
using Based.Content.MotelRoom;
using Based.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// How the cellar under the barn looks on this peer. Its bare earth takes the dug earth and the trodden floor of the Motel
// Room's cellar. Everything below the barn's floor takes one fixed ambient light: the world's light probes hang over the
// ground, and what looks down or away from the lamps took the sky's blue from them.
internal static class BarnCellarLook
{
    private const string Panel = "MapExpansions.Panel.";
    // Below the barn's floor. A thing belongs to the cellar when its middle lies in here and it does not reach up past it.
    private static readonly Bounds Below = SiteKit.BoundsOf(BarnCellar.West - .9f, BarnCellar.Floor - .5f, BarnCellar.South - .7f, BarnCellar.East + .7f, .2f, BarnCellar.North + .7f);
    private const float Deepest = -.15f, Highest = .5f;
    private const int ItemsPerTick = 12;

    private static Color _walls = new(.150f, .134f, .112f), _ceilings = new(.270f, .238f, .196f);
    private static readonly WorldStateGate Gate = new("Barn cellar look", 4, 1f, BarnDefinition.CellarExpansionId);
    private static Material? _earth, _floor;
    private static SphericalHarmonicsL2? _light;
    private static bool _failed, _found, _open, _earthMissing;
    private static int _nextItem;
    private static string? _seen;

    internal static void Tick(bool open)
    {
        if (!open)
        {
            if (_open) Mod.Log("Barn cellar look: no cellar stands on this peer.");
            _open = _found = false;
            _seen = null;
            return;
        }
        _open = true;
        string? state = MapExpansions.MapExpansionsApi.GetWorldState(BarnDefinition.CellarExpansionId);
        if (state != _seen)
        {
            _seen = state;
            _found = false;
        }
        if (!_found && Gate.Due()) Dress();
        OwnPlaced();
    }

    private static void Dress()
    {
        _earth ??= MotelCellarLiner.WorldTiled("cellar_earth");
        _floor ??= MotelCellarLiner.WorldTiled("cellar_floor");
        if ((_earth == null || _floor == null) && !_earthMissing)
        {
            _earthMissing = true;
            Mod.Warn("Barn cellar look: no dug earth or floor material; the earth keeps the game's own.");
        }
        int earth = 0, lit = 0;
        foreach (var r in Object.FindObjectsOfType<MeshRenderer>())
        {
            if (r == null || !Inside(r.bounds)) continue;
            if (_earth != null && _floor != null && r.name.StartsWith(Panel, StringComparison.Ordinal)
                && r.sharedMaterial != null && r.sharedMaterial.name.StartsWith(BarnCellar.Earth, StringComparison.Ordinal))
            {
                r.sharedMaterial = r.name == Panel + "floor" ? _floor : _earth;
                earth++;
            }
            if (Own(r)) lit++;
        }
        _found = lit > 0;
        if (_found) Mod.Log("Barn cellar look: " + earth + " faces of earth dressed, " + lit + " renderers on the cellar's own light.");
        else Mod.Warn("Barn cellar look: no part of the cellar found yet; searching again.");
    }

    private static bool Inside(Bounds b) => b.min.y < Deepest && b.max.y < Highest && Below.Contains(b.center);

    // Things the player places below, a few per tick; a plant that grew or a jar that was filled since is caught in turn.
    private static void OwnPlaced()
    {
        Il2CppScheduleOne.Property.Property? barn = null;
        foreach (var candidate in Il2CppScheduleOne.Property.Property.Properties)
            if (candidate != null && candidate.PropertyCode == "barn") { barn = candidate; break; }
        var items = barn?.BuildableItems;
        if (items == null || items.Count == 0) return;
        for (int i = 0; i < Math.Min(ItemsPerTick, items.Count); i++)
        {
            _nextItem = (_nextItem + 1) % items.Count;
            var item = items[_nextItem];
            if (item == null || !Below.Contains(item.transform.position + Vector3.up * .05f)) continue;
            OwnAll(item.gameObject);
        }
    }

    internal static void OwnAll(GameObject thing)
    {
        foreach (var r in thing.GetComponentsInChildren<MeshRenderer>(true)) Own(r);
    }

    /// <summary>Gives a renderer the cellar's own ambient light. Returns true when it changed.</summary>
    private static bool Own(Renderer? r)
    {
        if (r == null || _failed || r.lightProbeUsage == LightProbeUsage.CustomProvided) return false;
        if (_light == null && !Build()) { _failed = true; return false; }
        try
        {
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.CopySHCoefficientArraysFrom(new Il2CppStructArray<SphericalHarmonicsL2>(new[] { _light!.Value }));
            r.SetPropertyBlock(block);
            r.lightProbeUsage = LightProbeUsage.CustomProvided;
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Barn cellar look: the cellar's light could not be set on " + r.name + "; the rest keeps the world's: " + error.Message);
            _failed = true;
            return false;
        }
    }

    // Even light from all sides and some more from below, for what looks down. Which way a direction points is read back
    // from the harmonics.
    private static bool Build()
    {
        try
        {
            var dirs = new Il2CppStructArray<Vector3>(new[] { Vector3.down, Vector3.up });
            var seen = new Il2CppStructArray<Color>(2);
            var test = new SphericalHarmonicsL2();
            test.AddDirectionalLight(Vector3.up, Color.white, 1f);
            test.Evaluate(dirs, seen);
            var from = seen[0].r > seen[1].r ? Vector3.up : Vector3.down;
            float gain = Mathf.Max(seen[0].r, seen[1].r);
            if (gain < 1e-4f)
            {
                Mod.Warn("Barn cellar look: the harmonics gave no light for a test light; the cellar keeps the world's light.");
                return false;
            }
            var light = new SphericalHarmonicsL2();
            light.AddAmbientLight(_walls);
            light.AddDirectionalLight(from, (_ceilings - _walls) * (1f / gain), 1f);
            _light = light;
            Mod.Log("Barn cellar look: own light built, walls " + _walls + ", ceilings " + _ceilings + ".");
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Barn cellar look: the cellar's light could not be built; it keeps the world's: " + error);
            return false;
        }
    }

#if DEBUG
    /// <summary>Scales the cellar's light on the spot: walls and ceilings as a share of white.</summary>
    internal static void DebugLight(float walls, float ceilings)
    {
        _walls = new Color(1f, .9f, .77f) * walls;
        _ceilings = new Color(1f, .9f, .75f) * ceilings;
        _light = null;
        _failed = false;
        int reset = 0;
        foreach (var r in Object.FindObjectsOfType<MeshRenderer>())
            if (r != null && r.lightProbeUsage == LightProbeUsage.CustomProvided && Below.Contains(r.bounds.center))
            {
                r.lightProbeUsage = LightProbeUsage.BlendProbes;
                if (Own(r)) reset++;
            }
        Mod.Log("Barn cellar look: " + reset + " renderers relit.");
    }
#endif

    internal static void Reset()
    {
        _open = _found = _failed = _earthMissing = false;
        _seen = null;
        _nextItem = 0;
        Gate.Reset();
    }
}
