#if DEBUG
using Il2CppTMPro;
using MapExpansions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Debug builds only, so a Release build never shows it: a "LOADING DOCK" test sign on the office's north wall, behind the bay's unloading spot, once the dock is complete. It is the
// game's own metal sign (the placeable decoration), built twice its size from the prefab's plate and text: the prefab's
// root is a networked build item, so only those two children are copied. Every peer places its own: it has no
// collider, no interaction and nothing to sync.
internal static class MotelDockSign
{
    private const string Prefab = "decoration/metalsign/MetalSign_Built";
    private const string Name = "Based_MotelDockSign";
    private const string Text = "LOADING DOCK";
    private const float CheckInterval = 1f;
    private const float Size = 2f;

    // The office wall's face lies at z 78.82; the sign's back sits on it, its face looks north over the bay. It hangs on
    // the plaster between the window (x -61.57 westwards) and the wall's east edge (x -59.67), in line with the van.
    private static readonly Vector3 At = new(-60.65f, 2.0f, 78.83f);

    private static GameObject? _sign;
    private static float _next;
    private static bool _missingLogged;

    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        bool wanted = MapExpansionsApi.IsWorldStateApplied(MotelDock.ExpansionId)
            && MapExpansionsApi.GetWorldState(MotelDock.ExpansionId) == "complete";
        if (!wanted)
        {
            if (_sign != null) { Mod.Log("Motel dock sign removed: the loading dock is not complete on this peer."); Object.Destroy(_sign); }
            _sign = null;
            return;
        }
        if (_sign != null) return;
        _sign = Build();
        if (_sign != null) Mod.Log($"Motel dock sign placed at {At}.");
    }

    private static GameObject? Build()
    {
        var prefab = Resources.Load<GameObject>(Prefab);
        var plate = prefab != null ? prefab.transform.Find("Model") : null;
        var label = prefab != null ? prefab.transform.Find("Name") : null;
        if (plate == null || label == null)
        {
            if (!_missingLogged) Mod.Warn($"Motel dock sign skipped: the prefab '{Prefab}' or its children Model and Name are missing.");
            _missingLogged = true;
            return null;
        }

        var root = new GameObject(Name);
        root.transform.SetPositionAndRotation(At, Quaternion.identity);
        root.transform.localScale = Vector3.one * Size;
        var face = Copy(plate, root.transform);
        foreach (var collider in face.GetComponentsInChildren<Collider>(true)) Object.Destroy(collider);
        var text = Copy(label, root.transform).GetComponent<TMP_Text>();
        if (text == null)
        {
            Mod.Warn("Motel dock sign has no text: the prefab's Name child carries no TextMeshPro.");
            return root;
        }
        text.text = Text;
        text.ForceMeshUpdate(false, false);
        return root;
    }

    private static GameObject Copy(Transform source, Transform parent)
    {
        var copy = Object.Instantiate(source.gameObject, parent, false);
        copy.name = source.name;
        copy.transform.localPosition = source.localPosition;
        copy.transform.localRotation = source.localRotation;
        copy.transform.localScale = source.localScale;
        copy.SetActive(true);
        return copy;
    }

    // A new scene destroys the sign; the next tick builds it again.
    internal static void Reset()
    {
        _sign = null;
        _next = 0;
    }

    internal static string Describe() =>
        _sign == null ? "dock sign absent" : "dock sign at " + _sign.transform.position + " text '" + (_sign.GetComponentInChildren<TMP_Text>(true)?.text ?? "none") + "'";
}
#endif
