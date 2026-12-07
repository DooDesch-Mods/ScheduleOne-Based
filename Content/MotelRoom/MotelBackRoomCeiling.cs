using UnityEngine;

namespace Based.Content.MotelRoom;

// The back room's ceiling uses the game's "ceiling" tiles, whose material is fully smooth with a strong normal map: under the
// lamp every tile's grain glints as a column of white dots. The back room's face gets a matte copy; the game's own rooms
// keep theirs.
internal static class MotelBackRoomCeiling
{
    private const string FaceName = "MapExpansions.Panel.paper-ceiling", Tiles = "ceiling";
    private const float ScanInterval = 2f;
    private static Renderer? _face;
    private static Material? _matte;
    private static float _next;

    internal static void Reset()
    {
        _face = null;
        _next = 0f;
    }

    internal static void Tick()
    {
        if (_face != null && _face.sharedMaterial == _matte) return;
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + ScanInterval;
        _face = null;
        // Before the fourth night the back room has no papered ceiling; that is no fault.
        var r = GameObject.Find(FaceName)?.GetComponent<MeshRenderer>();
        if (r == null) return;
        var m = r.sharedMaterial;
        if (m == null || (m != _matte && m.name != Tiles))
        {
            Mod.Warn("Motel back room: the ceiling face wears '" + (m == null ? "nothing" : m.name) + "', not the game's '" + Tiles + "' tiles; left as it is.");
            _next = Time.unscaledTime + 60f;
            return;
        }
        _matte ??= Matte(m);
        r.sharedMaterial = _matte;
        _face = r;
        Mod.Log("Motel back room: ceiling tiles made matte (smoothness " + _matte.GetFloat("_Smoothness").ToString("0.00") + ", bump "
            + _matte.GetFloat("_BumpScale").ToString("0.00") + ").");
    }

    private static Material Matte(Material tiles)
    {
        var m = new Material(tiles) { name = tiles.name + "_matte" };
        m.SetFloat("_Smoothness", .15f);
        m.SetFloat("_Glossiness", .15f);
        m.SetFloat("_BumpScale", .6f);
        m.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return m;
    }
}
