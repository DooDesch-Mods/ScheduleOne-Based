using Based.Core;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Waking on Mr. Vance's mattress: the player lies on it, the camera looks up, and Mr. Vance leans over from where he stands
// (a statue baked from his live body, the live one hidden meanwhile). After a story trip 1 he takes a polaroid: the camera
// flashes, the polaroid lands in the pocket (the host records the first one) and he says the player was gone six minutes.
// Then the player gets up. Runs on this peer only.
internal static class VanceTripWake
{
    private const string BlockName = "Based_VanceTripWake";

    // The mattress lies along z against the cellar's west wall; the player is put beside it, the camera on it.
    internal static readonly Vector3 MattressStand = new(-72.55f, MotelCellar.CellarFloor, 84.2f);
    private static readonly Vector3 MattressEye = new(-73.4f, MotelCellar.CellarFloor + .32f, 84.45f);

    private enum Step { Off, Lying, Flashed, Given, Spoke, Standing }

    private static Step _step;
    private static float _since;
    private static bool _story, _blocked;
    // What he says over the player instead of the count of minutes; null: nothing, or the count after a story trip.
    private static string? _line;
    private static GameObject? _scene;
    private static Light? _flashLight;
    private static readonly List<(Renderer Renderer, bool Was)> HiddenVance = new();
    private static string _state = "never";
    // Why the polaroid still waits for room in the pockets; null when none waits.
    private static string? _waits;
    private static float _tryAt;

    internal static bool Running => _step != Step.Off;

    /// <summary>Starts the scene; story adds the flash, the polaroid and his line, line only something he says.</summary>
    internal static void Mattress(bool story, string? line = null)
    {
        if (Running) Finish("a new mattress scene starts");
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || !PlayerSingleton<PlayerMovement>.InstanceExists)
        {
            Mod.Warn("Vance trips: no mattress scene, the player camera or movement is missing.");
            return;
        }
        _story = story;
        _line = story ? VanceTrips.LineCounted : line;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        PlayerSingleton<PlayerMovement>.Instance.CanMove = false;
        camera.AddActiveUIElement(BlockName);
        _blocked = true;
        var head = Lean();
        var look = head.HasValue ? Quaternion.LookRotation(head.Value - MattressEye, Vector3.right) : Quaternion.LookRotation(Vector3.up, Vector3.right);
        camera.OverrideTransform(MattressEye, look, 0f);
        _step = Step.Lying;
        _since = Time.unscaledTime;
        _state = (story ? "story" : "plain") + ", " + (head.HasValue ? "he leans over" : "he is not there");
        Mod.Log("Vance trips: the player wakes on Mr. Vance's mattress (" + _state + ").");
    }

    // His statue leaning from his spot over the mattress, the face above the player's eyes and turned down at them; the
    // polaroid camera in front of his face. Returns where his face is, or null when he is not in the cellar.
    private static Vector3? Lean()
    {
        var native = MotelVance.Native;
        if (native?.Avatar == null)
        {
            Mod.Log("Vance trips: Mr. Vance is not in this save; the mattress scene runs without him.");
            return null;
        }
        _scene = new GameObject("Based_VanceTripWakeScene");
        var statue = VanceTripKit.Statue(native.Avatar, _scene.transform, "Vance");
        if (statue == null) return null;
        HiddenVance.Clear();
        foreach (var r in native.Avatar.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            HiddenVance.Add((r, r.enabled));
            r.enabled = false;
        }
        var feet = MotelVance.Spot;
        var face = MattressEye + Vector3.up * .62f + (feet - MattressEye).normalized * .12f;
        var axis = (face - feet).normalized;
        var down = Vector3.ProjectOnPlane(Vector3.down, axis).normalized;
        var rotation = Quaternion.LookRotation(down, axis);
        // The head sits about 1.6 m above his feet and a little in front of the spine.
        var headLocal = new Vector3(0f, 1.6f, .06f);
        statue.transform.SetPositionAndRotation(face - rotation * headLocal, rotation);
        var cam = _line != null && !_story ? null : VanceTripKit.Model("20_polaroid_camera", _scene.transform, Vector3.zero, Quaternion.identity, 1.4f);
        if (cam != null)
        {
            cam.transform.position = face + down * .2f - axis * .05f;
            cam.transform.rotation = Quaternion.LookRotation(-down, axis) * Quaternion.Euler(0f, 180f, 0f);
        }
        _flashLight = VanceTripKit.Lamp(_scene.transform, "Flash", Vector3.zero, new Color(1f, 1f, .95f), 4f, 0f);
        _flashLight.transform.position = face + down * .3f;
        // The cellar is too dark to make out his face from the mattress; a faint warm glow between him and the player.
        var glow = VanceTripKit.Lamp(_scene.transform, "FaceGlow", Vector3.zero, new Color(1f, .78f, .5f), 1.6f, .7f);
        glow.transform.position = face + down * .45f;
        return face;
    }

    internal static void Tick()
    {
        if (_waits != null && Time.unscaledTime >= _tryAt) Pocket(_waits);
        if (_step == Step.Off) return;
        float age = Time.unscaledTime - _since;
        if (_flashLight != null) _flashLight.intensity = Mathf.MoveTowards(_flashLight.intensity, 0f, Time.unscaledDeltaTime * 30f);
        switch (_step)
        {
            case Step.Lying when age > 1.6f:
                if (_story)
                {
                    VanceTripUi.Flash(1.1f);
                    if (_flashLight != null) _flashLight.intensity = 12f;
                    if (_scene != null) VanceTripKit.Play("click", _scene.transform, null, .8f, false);
                    Mod.Log("Vance trips: the polaroid camera flashes.");
                }
                _step = Step.Flashed;
                break;
            case Step.Flashed when age > 2.1f:
                if (_story) GivePolaroid("the mattress after story trip 1");
                _step = Step.Given;
                break;
            case Step.Given when age > 2.6f:
                if (_line != null) VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(_line), 3.6f);
                _step = Step.Spoke;
                break;
            case Step.Spoke when age > (_line != null ? 6.6f : 3.2f):
                if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.StopTransformOverride(.9f);
                _step = Step.Standing;
                break;
            case Step.Standing when age > (_line != null ? 7.5f : 4.1f):
                Finish("done");
                break;
        }
    }

    /// <summary>Asks the host for the polaroid; on yes it goes into this player's pocket.</summary>
    internal static void GivePolaroid(string why)
    {
        VanceStory.Request("polaroid", 1, (ok, reason) =>
        {
            if (!ok)
            {
                Mod.Warn("Vance trips: no polaroid (" + why + "): the host said " + reason + ".");
                return;
            }
            _waits = null;
            VanceNapPhoto.Take(why);
            Pocket(reason + ", " + why);
        });
    }

    // There is only one polaroid, so with full pockets it waits and goes in as soon as a slot is free.
    private static void Pocket(string why)
    {
        _tryAt = Time.unscaledTime + 2f;
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        var definition = Il2CppScheduleOne.Registry.GetItem(VanceQuestItems.Polaroid);
        if (inventory == null || definition == null)
        {
            _waits = null;
            Mod.Error("Vance trips: the host gave the polaroid but this player cannot receive it (" + (inventory == null ? "no inventory" : "item missing") + ").");
            return;
        }
        var instance = definition.GetDefaultInstance(1);
        if (!inventory.CanItemFitInInventory(instance, 1))
        {
            if (_waits != null) return;
            _waits = why;
            Mod.Warn("Vance trips: the polaroid does not fit into the full pockets; it waits for a free slot (" + why + ").");
            Notices.Send(definition.Name, Text.T(VanceGoblin.NoRoomLine), null, 5f, false);
            return;
        }
        _waits = null;
        inventory.AddItemToInventory(instance);
        VanceJuiceMoments.Find(VanceQuestItems.Polaroid);
        Mod.Log("Vance trips: the polaroid is in the pocket (" + why + ").");
    }

    private static void Finish(string why)
    {
        if (_step != Step.Off && _step < Step.Standing && PlayerSingleton<PlayerCamera>.InstanceExists)
            PlayerSingleton<PlayerCamera>.Instance.StopTransformOverride(0f);
        _step = Step.Off;
        if (_blocked)
        {
            _blocked = false;
            if (PlayerSingleton<PlayerMovement>.InstanceExists) PlayerSingleton<PlayerMovement>.Instance.CanMove = true;
            else Mod.Warn("Vance trips: the player's movement could not be given back after the mattress, it is gone.");
            if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.RemoveActiveUIElement(BlockName);
        }
        foreach (var (renderer, was) in HiddenVance)
            if (renderer != null) renderer.enabled = was;
        HiddenVance.Clear();
        if (_scene != null) Object.Destroy(_scene);
        _scene = null;
        _flashLight = null;
        Mod.Log("Vance trips: the player gets up from the mattress (" + why + ").");
    }

    internal static void Reset()
    {
        if (_step != Step.Off) Mod.Warn("Vance trips: the scene changed during the mattress scene.");
        _step = Step.Off;
        if (_waits != null) Mod.Warn("Vance trips: the scene changed while the polaroid waited for a free slot; it is lost.");
        _waits = null;
        _blocked = false;
        HiddenVance.Clear();
        _scene = null;
        _flashLight = null;
    }

    internal static string Describe() => "wake: " + (Running ? "step " + _step : "idle") + ", last " + _state;
}
