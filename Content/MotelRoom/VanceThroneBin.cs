using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The skip bin behind Hyland Medical while somebody is in it. Its walls are higher than a jump, so whoever wakes in it, or
// loads a save made in it, gets a rim to climb over. While they are inside, bags lie round them and flies come up.
//
// The bin (x 99.4 to 103.1, z 71.1 to 72.8) stands with its back to the building; the pavement is in front of it (+z).
internal static class VanceThroneBin
{
    private static readonly Vector3 Floor = new(101.25f, .14f, 71.91f), Rim = new(101.25f, 1.3f, 72.42f);
    private const float HalfX = 1.35f, HalfZ = .85f, Top = 1.5f, ClimbSeconds = .75f;
    private const string Block = "Based_VanceThroneBinClimb";

    private static GameObject? _inside;
    private static float _nextLook, _nextFlies, _climbAt = -1f;
    private static Vector3 _eye, _stand;
    private static Quaternion _look = Quaternion.identity;
    private static bool _over;
    private static int _climbs;

    private static bool Within(Vector3 feet) =>
        Mathf.Abs(feet.x - Floor.x) < HalfX && Mathf.Abs(feet.z - Floor.z) < HalfZ && feet.y > Floor.y - .5f && feet.y < Top;

    /// <summary>Bags, a dim lamp and the rim to climb over; does nothing while they are there.</summary>
    internal static void Fill()
    {
        if (_inside != null) return;
        _inside = new GameObject("Based_ThroneBinInside");
        var at = _inside.transform;
        VanceTripKit.Interact(at, "BinRim", Rim, new Vector3(2.4f, 1.7f, .22f), () => Text.T(VanceThroneTrip.ClimbOut), Climb, () => _climbAt < 0f, 3f);
        VanceTripKit.Lamp(at, "BinLamp", Floor + new Vector3(-.5f, 2.6f, .5f), new Color(1f, .78f, .5f), 6f, 3f);
        var manager = NetworkSingleton<Il2CppScheduleOne.Trash.TrashManager>.InstanceExists ? NetworkSingleton<Il2CppScheduleOne.Trash.TrashManager>.Instance : null;
        var bag = manager != null && manager.TrashBagPrefab != null ? manager.TrashBagPrefab.gameObject : null;
        if (bag == null) Mod.Warn("Vance throne: no bag to copy, the skip bin stays empty.");
        else
            foreach (var (x, z, yaw) in new[] { (-1.2f, -.3f, 20f), (-1.1f, .3f, 140f), (1.2f, -.25f, 80f), (1.05f, .35f, 250f), (.55f, -.45f, 310f) })
            {
                var copy = VanceTripKit.CopyVisual(bag, at, "BinBag", colliders: false);
                if (copy == null) break;
                copy.transform.position = Floor + new Vector3(x, .02f, z);
                copy.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                copy.transform.localScale = bag.transform.localScale;
                copy.SetActive(true);
            }
        Mod.Log("Vance throne: the skip bin is filled and its rim can be climbed.");
    }

    internal static void Tick()
    {
        if (_climbAt >= 0f) Over();
        if (Time.unscaledTime < _nextLook) return;
        _nextLook = Time.unscaledTime + .5f;
        if (!PlayerSingleton<PlayerMovement>.InstanceExists || VanceTripWorld.Inside) return;
        var feet = PlayerSingleton<PlayerMovement>.Instance.transform.position + Vector3.down;
        if (Within(feet))
        {
            Fill();
            if (Time.unscaledTime >= _nextFlies)
            {
                _nextFlies = Time.unscaledTime + 4f;
                VanceJuice.Burst(VanceJuice.Dirt.Flies, Floor + new Vector3(UnityEngine.Random.Range(-.9f, .9f), .7f, 0f), .8f, 4f);
            }
        }
        else if (_inside != null && _climbAt < 0f && (feet - Floor).magnitude > 12f) Empty("the player is gone");
    }

    private static void Climb()
    {
        if (_climbAt >= 0f || !PlayerSingleton<PlayerCamera>.InstanceExists || !PlayerSingleton<PlayerMovement>.InstanceExists)
        {
            Mod.Log("Vance throne: no climbing out of the bin now.");
            return;
        }
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        _climbAt = Time.unscaledTime;
        _over = false;
        _climbs++;
        _eye = camera.transform.position;
        _look = camera.transform.rotation;
        _stand = VanceThroneTrip.Bin().Stand;
        PlayerSingleton<PlayerMovement>.Instance.CanMove = false;
        camera.AddActiveUIElement(Block);
        VanceJuice.Sound(null, .7f, VanceSounds.Kind.Scrape, 1.2f);
    }

    // Up to the rim, a look down at the pavement, and over.
    private static void Over()
    {
        float share = (Time.unscaledTime - _climbAt) / ClimbSeconds;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists)
        {
            Mod.Warn("Vance throne: the camera is gone in the middle of the climb out of the bin.");
            _climbAt = -1f;
            return;
        }
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        if (share < 1f)
        {
            float up = Mathf.SmoothStep(0f, 1f, share);
            var rim = new Vector3(_eye.x, 2.35f, Rim.z + .35f);
            camera.OverrideTransform(Vector3.Lerp(_eye, rim, up), Quaternion.Slerp(_look, Quaternion.Euler(48f, 0f, 5f), up), 0f);
            return;
        }
        if (!_over)
        {
            _over = true;
            var stand = new Vector3(Mathf.Clamp(_eye.x, Floor.x - 1f, Floor.x + 1f), _stand.y, _stand.z);
            VanceTripWorld.Put(stand, 0f);
            camera.StopTransformOverride(.4f);
            VanceJuice.Sound(null, .8f, VanceSounds.Kind.Thud);
            VanceJuice.Kick(5f, 0f, -2f);
            return;
        }
        if (share < 1f + .5f / ClimbSeconds) return;
        _climbAt = -1f;
        camera.RemoveActiveUIElement(Block);
        PlayerSingleton<PlayerMovement>.Instance.CanMove = true;
        Mod.Log("Vance throne: the player climbed out of the skip bin.");
    }

    private static void Empty(string why)
    {
        if (_inside != null) Object.Destroy(_inside);
        _inside = null;
        Mod.Log("Vance throne: the skip bin is as before (" + why + ").");
    }

    internal static void Reset()
    {
        _inside = null;
        _climbAt = -1f;
        _nextLook = _nextFlies = 0f;
    }

    internal static string Describe() => "bin " + (_inside != null ? "filled" : "plain") + ", climbed " + _climbs + " times";
}
