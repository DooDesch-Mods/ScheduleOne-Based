using Based.Core;
using Il2CppScheduleOne.ItemFramework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Pieces of the game itself for the Vance world: rooms, doors, furniture and sewer tunnels copied out of the loaded map or
// out of an item's prefab. A piece is named by its path below "Map/Hyland Point", or by "item:<id>" for furniture the player
// can buy. Interiors the game keeps switched off are found and copied as well.
internal static class VanceTripPieces
{
    private const string MapRoot = "Map/Hyland Point";

    /// <summary>The scene object or item prefab a piece name stands for; null with a warning when the game has none.</summary>
    internal static GameObject? Source(string piece)
    {
        GameObject? found;
        if (piece.StartsWith("item:", StringComparison.Ordinal))
        {
            var item = Il2CppScheduleOne.Registry.GetItem(piece[5..])?.TryCast<BuildableItemDefinition>();
            found = item?.BuiltItem != null ? item.BuiltItem.gameObject : null;
        }
        else
        {
            var map = GameObject.Find(MapRoot);
            // Transform.Find walks into switched-off children, GameObject.Find does not.
            var t = map != null ? map.transform.Find(piece) : null;
            found = t != null ? t.gameObject : null;
        }
        if (found == null) VanceTripKit.WarnOnce("piece-" + piece, "Vance trips: the game has no piece '" + piece + "'; the trip world uses its own stand-in.");
        return found;
    }

    /// <summary>What the piece draws at its highest detail, as world bounds; null when it draws nothing.</summary>
    internal static Bounds? Extent(GameObject source, Func<string, bool>? skip = null)
    {
        Bounds? all = null;
        var lower = VanceTripKit.LowerDetail(source);
        foreach (var r in source.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!VanceTripKit.Drawn(r, lower, true, skip)) continue;
            var b = r.bounds;
            if (all is { } sum)
            {
                sum.Encapsulate(b);
                all = sum;
            }
            else all = b;
        }
        return all;
    }

    /// <summary>
    /// A node whose children live in the game's own world coordinates: the world point anchor lands on at, turned by yaw.
    /// Several pieces of one place taken into the same frame keep their places to each other.
    /// </summary>
    internal static Transform Frame(Transform parent, string name, Vector3 anchor, Vector3 at, float yaw, float scale = 1f) =>
        Frame(parent, name, anchor, at, yaw, Vector3.one * scale);

    /// <summary>The same with a stretch along the game's own axes, for tunnel pieces whose texture tiles in world space.</summary>
    internal static Transform Frame(Transform parent, string name, Vector3 anchor, Vector3 at, float yaw, Vector3 scale)
    {
        var turn = new GameObject(name).transform;
        turn.SetParent(parent, false);
        turn.localPosition = at;
        turn.localRotation = Quaternion.Euler(0f, yaw, 0f);
        turn.localScale = scale;
        var world = new GameObject("World").transform;
        world.SetParent(turn, false);
        world.localPosition = -anchor;
        return world;
    }

    /// <summary>Copies a piece into a frame at the place it has in the game. Null (and a warning) when it is missing.</summary>
    internal static GameObject? Take(Transform frame, string piece, bool solid = false, Func<string, bool>? skip = null)
    {
        var source = Source(piece);
        return source == null ? null : Take(frame, source, solid, Without(piece, skip));
    }

    private static GameObject? Take(Transform frame, GameObject source, bool solid, Func<string, bool>? skip)
    {
        var from = source.transform;
        var holder = new GameObject("Piece").transform;
        holder.SetParent(frame, false);
        holder.localPosition = from.position;
        holder.localRotation = from.rotation;
        holder.localScale = from.lossyScale;
        if (VanceTripKit.CopyVisual(source, holder, source.name, colliders: false, inactive: true, skip: skip) == null)
        {
            Object.Destroy(holder.gameObject);
            return null;
        }
        if (solid && Extent(source, skip) is { } extent) VanceTripKit.Blocker(frame, source.name + " (solid)", extent.center, extent.size);
        return holder.gameObject;
    }

    /// <summary>
    /// One piece standing on at (the middle of its footprint), turned by yaw against the way it stands in the game. Null (and
    /// a warning) when the game does not have it.
    /// </summary>
    internal static Transform? Place(Transform parent, string piece, Vector3 at, float yaw, float scale = 1f, bool solid = false, Func<string, bool>? skip = null)
    {
        var source = Source(piece);
        if (source == null) return null;
        skip = Without(piece, skip);
        if (Extent(source, skip) is not { } extent)
        {
            VanceTripKit.WarnOnce("piece-empty-" + piece, "Vance trips: the piece '" + piece + "' draws nothing.");
            return null;
        }
        var frame = Frame(parent, source.name, new Vector3(extent.center.x, extent.min.y, extent.center.z), at, yaw, scale);
        if (Take(frame, source, solid, skip) == null)
        {
            Object.Destroy(frame.parent.gameObject);
            return null;
        }
        return frame.parent;
    }

    /// <summary>Hangs a piece from a ceiling point: its highest point touches it.</summary>
    internal static Transform? Hang(Transform parent, string piece, Vector3 ceiling, float yaw, float scale = 1f, Func<string, bool>? skip = null)
    {
        var source = Source(piece);
        if (source == null) return null;
        return Extent(source, Without(piece, skip)) is { } size ? Place(parent, piece, ceiling + Vector3.down * size.size.y * scale, yaw, scale, false, skip) : null;
    }

    // Furniture prefabs draw the grid cells and outlines of the build mode beside the furniture itself.
    private static Func<string, bool>? Without(string piece, Func<string, bool>? skip)
    {
        if (!piece.StartsWith("item:", StringComparison.Ordinal)) return skip;
        return name => name.StartsWith("gridunit", StringComparison.Ordinal) || name.StartsWith("Arrow", StringComparison.Ordinal)
            || name.StartsWith("Outline", StringComparison.Ordinal) || name.StartsWith("Bounds", StringComparison.Ordinal)
            || name.StartsWith("Preview Mesh", StringComparison.Ordinal) || (skip != null && skip(name));
    }

    /// <summary>Puts another material on every part whose material has this name (or starts with it).</summary>
    internal static void Repaint(GameObject? model, string materialName, Material material)
    {
        if (model == null) return;
        foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && mats[i].name.StartsWith(materialName, StringComparison.Ordinal))
                {
                    mats[i] = material;
                    changed = true;
                }
            if (changed) r.sharedMaterials = mats;
        }
    }

    /// <summary>The motel office's fluorescent tube under a ceiling, burning, with its light. Its long side runs along z at yaw 0.</summary>
    internal static Light Tube(Transform parent, Vector3 ceiling, float yaw, float scale, Color colour, float range, float intensity)
    {
        var glow = VanceTripKit.Glow("tube " + ColorUtility.ToHtmlStringRGB(colour), Color.Lerp(colour, Color.white, .4f), 1.6f);
        var tube = Place(parent, "Region_Northtown/Motel/Office_Complete/FluroBar (3)/flurobar", ceiling + Vector3.down * .075f * scale, yaw, scale);
        if (tube != null) VanceTripKit.Paint(tube.gameObject, "Light", glow);
        else VanceTripKit.Box(parent, "Tube", ceiling + Vector3.down * .03f, new Vector3(.1f, .05f, .86f) * scale, glow, false, Quaternion.Euler(0f, yaw, 0f));
        return VanceTripKit.Lamp(parent, "TubeLight", ceiling + Vector3.down * (.25f + .1f * scale), colour, range, intensity);
    }

    /// <summary>The player's floor lamp, switched on.</summary>
    internal static void FloorLamp(Transform parent, Vector3 at, float range, float intensity)
    {
        var lamp = Place(parent, "item:floorlamp", at, 0f);
        if (lamp == null) return;
        var glow = VanceTripKit.Glow("floorlamp", new Color(1f, .82f, .55f), 1.3f);
        VanceTripKit.Paint(lamp.gameObject, "Head", glow);
        VanceTripKit.Paint(lamp.gameObject, "Bulb", glow);
        VanceTripKit.Lamp(parent, "FloorLampLight", at + Vector3.up * 1.95f, new Color(1f, .82f, .58f), range, intensity);
    }

#if DEBUG
    private static readonly Vector3 ShowAt = new(0f, -2950f, -2200f);
    private static Transform? _show;
    private static int _shown;

    /// <summary>Stands a piece alone in the empty dark with two lamps, for looking at it with the free camera.</summary>
    internal static string Show(string piece)
    {
        if (piece.Length == 0 || piece == "clear")
        {
            if (_show != null) Object.Destroy(_show.gameObject);
            _show = null;
            _shown = 0;
            return "pieces cleared";
        }
        if (_show == null)
        {
            _show = new GameObject("Based_VancePieces").transform;
            _show.position = ShowAt;
            _shown = 0;
        }
        var source = Source(piece) ?? throw new InvalidOperationException("The game has no piece '" + piece + "'.");
        var extent = Extent(source) ?? throw new InvalidOperationException("'" + piece + "' draws nothing.");
        var spot = new Vector3(_shown * 40f, 0f, 0f);
        if (Place(_show, piece, spot, 0f) == null) throw new InvalidOperationException("'" + piece + "' could not be copied.");
        float reach = extent.extents.magnitude;
        VanceTripKit.Lamp(_show, "Lamp", spot + new Vector3(reach * .8f, extent.size.y + reach * .5f, reach * .8f), Color.white, reach * 6f + 4f, 2f + reach);
        VanceTripKit.Lamp(_show, "Lamp", spot + new Vector3(-reach * .8f, extent.size.y * .5f, -reach * .8f), Color.white, reach * 6f + 4f, 2f + reach);
        _shown++;
        var parts = string.Join(", ", source.GetComponentsInChildren<MeshRenderer>(true).Take(24).Select(r => r.name + (r.enabled ? "" : " (off)")));
        return "piece '" + piece + "' foot " + _show.TransformPoint(spot).ToString("F2") + " size " + extent.size.ToString("F2") + " parts: " + parts;
    }
#endif
}
