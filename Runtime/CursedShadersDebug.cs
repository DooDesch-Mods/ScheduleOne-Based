#if DEBUG
using System.Globalization;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Runtime;

/// <summary>
/// Dev console side of the cursed looks: <c>baseddiag cursed &lt;look|all&gt; [fallback]</c> puts primitives 2 m in front
/// of the player with the look on them, <c>baseddiag cursed clear</c> removes them.
/// </summary>
internal static class CursedShadersDebug
{
    private const string Usage = "baseddiag cursed <breathe|eyes|falsewindow|corner|fleshnoise|all> [fallback] | baseddiag cursed clear";
    private const float Distance = 2f;
    private const float Spacing = 1.1f;

    private static GameObject? _root;

    internal static string Run(List<string> args)
    {
        if (args.Count < 2) throw new ArgumentException(Usage);
        string what = args[1];
        if (what.Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Count > 2) throw new ArgumentException(Usage);
            return Clear();
        }
        bool fallback = false;
        if (args.Count > 2)
        {
            if (args.Count > 3 || !args[2].Equals("fallback", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(Usage);
            fallback = true;
        }

        var looks = new List<(CursedLook Look, PrimitiveType Shape)>();
        if (what.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            looks.Add((CursedLook.Breathe, PrimitiveType.Sphere));
            looks.Add((CursedLook.Eyes, PrimitiveType.Cube));
            looks.Add((CursedLook.FalseWindow, PrimitiveType.Cube));
            looks.Add((CursedLook.Corner, PrimitiveType.Capsule));
            looks.Add((CursedLook.FleshNoise, PrimitiveType.Cylinder));
        }
        else if (Enum.TryParse(what, true, out CursedLook one) && Enum.IsDefined(typeof(CursedLook), one))
        {
            looks.Add((one, PrimitiveType.Sphere));
            looks.Add((one, PrimitiveType.Cube));
            looks.Add((one, PrimitiveType.Capsule));
        }
        else throw new ArgumentException(Usage);

        var camera = Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance;
        var player = Il2CppScheduleOne.PlayerScripts.Player.Local;
        if (camera == null || player == null) return "cursed: no player camera or local player yet; load a save first.";

        Clear();
        var forward = camera.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = player.transform.forward;
        forward.Normalize();
        var right = Vector3.Cross(Vector3.up, forward);
        var centre = player.transform.position + forward * Distance + Vector3.up * 1f;

        _root = new GameObject("BasedCursedDebug");
        var report = new StringBuilder();
        int applied = 0;
        for (int i = 0; i < looks.Count; i++)
        {
            var (look, shape) = looks[i];
            var item = GameObject.CreatePrimitive(shape);
            item.name = "Cursed_" + look + "_" + shape;
            item.transform.SetParent(_root.transform, false);
            item.transform.position = centre + right * ((i - (looks.Count - 1) / 2f) * Spacing);
            item.transform.localScale = look == CursedLook.FalseWindow && shape == PrimitiveType.Cube
                ? new Vector3(0.9f, 0.7f, 0.12f)
                : Vector3.one * 0.8f;
            // The test objects must not block the player or the placement checks.
            var collider = item.GetComponent<Collider>();
            if (collider != null) Object.Destroy(collider);

            var renderer = item.GetComponent<Renderer>();
            bool ok = CursedShaders.TryApply(renderer, look, fallback);
            if (ok) applied++;
            if (report.Length > 0) report.Append(", ");
            report.Append(look).Append('/').Append(shape).Append('=').Append(ok ? CursedShaders.ModeOf(renderer) : "failed");
        }
        return string.Format(CultureInfo.InvariantCulture, "cursed: {0} of {1} primitives carry a look, 2 m ahead at {2}: {3}.", applied, looks.Count, centre, report);
    }

    private static string Clear()
    {
        if (_root == null) return "cursed: nothing to clear.";
        int cleared = 0;
        foreach (var renderer in _root.GetComponentsInChildren<Renderer>())
        {
            CursedShaders.Release(renderer);
            cleared++;
        }
        Object.Destroy(_root);
        _root = null;
        return "cursed: cleared " + cleared + " primitives.";
    }
}
#endif
