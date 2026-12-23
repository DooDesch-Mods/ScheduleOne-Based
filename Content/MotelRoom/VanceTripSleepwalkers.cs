using Based.Core;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// What a sober player sees of a tripping friend: the friend's body in the pocket band is far under the map, so on this peer a
// sleepwalker stands where the friend left the surface, swaying and mumbling. It is a statue baked from the friend's own
// avatar, so it wears their clothes. Each peer works it out alone from the positions the game already syncs: a remote player
// whose position drops into the pocket band gets a sleepwalker at their last surface position until they come back up. Who is
// at the offering lies on the floor on the back with the eyes shut and murmurs.
internal static class VanceTripSleepwalkers
{
    private sealed class Walker
    {
        public GameObject Root = null!;
        public Vector3 At;
        public float Phase;
        public bool Lying;
    }

    private static readonly Dictionary<IntPtr, Vector3> LastSurface = new();
    private static readonly Dictionary<IntPtr, Walker> Walkers = new();
    private static float _next;
    private static GameObject? _preview;

    /// <summary>Debug: shows a sleepwalker of the local player two metres ahead, to check the look alone.</summary>
    internal static bool Preview, PreviewLying;

    internal static void Tick()
    {
        foreach (var w in Walkers.Values) Sway(w);
        TickPreview();
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + .5f;
        var players = Player.PlayerList;
        if (players == null) return;
        var seen = new HashSet<IntPtr>();
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (p == null || p.IsLocalPlayer) continue;
            seen.Add(p.Pointer);
            var at = p.transform.position;
            bool tripping = VanceTripWorld.InBand(at);
            if (!tripping)
            {
                LastSurface[p.Pointer] = at;
                if (Walkers.TryGetValue(p.Pointer, out var gone)) Remove(p.Pointer, gone, p.PlayerName + " came back up");
                continue;
            }
            if (Walkers.ContainsKey(p.Pointer)) continue;
            if (!LastSurface.TryGetValue(p.Pointer, out var surface))
            {
                VanceTripKit.WarnOnce("walker " + p.PlayerName, "Vance trips: " + p.PlayerName + " is in the Vance world but was never seen on the surface; no sleepwalker.");
                continue;
            }
            var walker = Build(p, surface, VanceTripWorld.SlotOf(at) == Barn.BarnOfferingTrip.Slot);
            if (walker != null) Walkers[p.Pointer] = walker;
        }
        foreach (var key in Walkers.Keys.Where(k => k != IntPtr.Zero && !seen.Contains(k)).ToList()) Remove(key, Walkers[key], "the player left the game");
    }

    private static Walker? Build(Player p, Vector3 surface, bool lying)
    {
        var root = new GameObject("Based_VanceSleepwalker_" + p.PlayerName);
        var feet = surface + Vector3.down * 1f;
        if (Physics.Raycast(surface + Vector3.up * .5f, Vector3.down, out RaycastHit ground, 4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) feet = ground.point;
        root.transform.position = feet;
        root.transform.rotation = Quaternion.Euler(0f, p.transform.eulerAngles.y, 0f);
        var statue = VanceTripKit.Statue(p.Avatar, root.transform, "Body", lying ? VanceTripKit.Pose.Asleep : VanceTripKit.Pose.Live);
        if (statue == null)
        {
            Object.Destroy(root);
            Mod.Warn("Vance trips: no sleepwalker for " + p.PlayerName + ", the avatar could not be baked.");
            return null;
        }
        // The baked body stands where the avatar stood; it is moved to the feet and the head drops forward a little.
        // Lying, its back is about .12 m behind the line between feet and head.
        statue.transform.localPosition = lying ? new Vector3(0f, .12f, .85f) : Vector3.zero;
        statue.transform.localRotation = lying ? Quaternion.Euler(-90f, 0f, 0f) : Quaternion.Euler(8f, 0f, 0f);
        VanceTripKit.Play("mumble", root.transform, new Vector3(0f, lying ? .2f : 1.6f, 0f), .55f, true);
        Mod.Log("Vance trips: " + p.PlayerName + " is in the Vance world; " + (lying ? "the body lies and murmurs at " : "a sleepwalker sways at ") + feet + " for the sober.");
        return new Walker { Root = root, At = feet, Phase = UnityEngine.Random.value * 6f, Lying = lying };
    }

    private static void Sway(Walker w)
    {
        if (w.Root == null || w.Lying) return;
        float t = Time.time + w.Phase;
        w.Root.transform.position = w.At + new Vector3(Mathf.Sin(t * .37f) * .25f, 0f, Mathf.Sin(t * .23f) * .2f);
        var body = w.Root.transform.childCount > 0 ? w.Root.transform.GetChild(0) : null;
        if (body != null) body.localRotation = Quaternion.Euler(8f + Mathf.Sin(t * 1.1f) * 3f, Mathf.Sin(t * .3f) * 25f, Mathf.Sin(t * .9f) * 6f);
    }

    private static void TickPreview()
    {
        if (Preview && _preview == null && Player.Local != null)
        {
            var p = Player.Local;
            var at = p.transform.position + p.transform.forward * 2.2f;
            var walker = Build(p, at, PreviewLying);
            if (walker != null)
            {
                _preview = walker.Root;
                Walkers[IntPtr.Zero] = walker;
            }
        }
        else if (!Preview && _preview != null)
        {
            if (Walkers.TryGetValue(IntPtr.Zero, out var w)) Remove(IntPtr.Zero, w, "the preview ended");
            _preview = null;
        }
    }

    private static void Remove(IntPtr key, Walker walker, string why)
    {
        if (walker.Root != null) Object.Destroy(walker.Root);
        Walkers.Remove(key);
        Mod.Log("Vance trips: a sleepwalker is gone (" + why + ").");
    }

    internal static void Reset()
    {
        Walkers.Clear();
        LastSurface.Clear();
        _preview = null;
        Preview = PreviewLying = false;
    }

    internal static string Describe() => "sleepwalkers: " + Walkers.Count + (Preview ? " (preview on)" : "");
}
