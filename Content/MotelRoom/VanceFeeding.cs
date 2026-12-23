using Based.Core;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.ItemFramework;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Product;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// How the Vigil gets into the player. At night Mr. Vance does it himself when he is shown the right mix: he smells it, licks
// it, takes the player by the jaw and pushes it in. A living copy of him plays that for this peer only, his own model is off
// meanwhile. By day he gives it back, and from nightfall on the mix calls: its slot beats like a heart, it whispers, and the
// first marks of the way glimmer until it is swallowed.
internal static class VanceFeeding
{
    internal const string LineGive = "Give it here, landlord.", LineDay = "Keep it warm. It wakes at night. Then you swallow.",
        LineInside = "It is in you already. Follow the marks.";
    internal const string LineSmell = "It smells like three-three-three.", LineOpen = "Not for me. For you. Open.", LineWider = "Wider.",
        LineFollow = "Now follow the marks, landlord.", LineCall = "Swallow me.";

    private const float TalkSeconds = 1.7f, WaitSeconds = 8f, FeedAt = 7.15f, Length = FeedAt + VanceJuiceMoments.SwallowSeconds;
    private const float Distance = 1.2f, GripDistance = .82f, EyeHeight = 1.6f, BeatSeconds = 1.15f, CallEvery = 45f, HeartSeconds = 9f;

    private static float _dueAt = -1f, _start = -1f, _lean, _nextCall, _heartUntil;
    private static bool _fed, _calling;
    private static int _lastBeat;
    private static GameObject? _root, _mix;
    private static Light? _light;
    private static VancePuppet? _vance;
    private static Vector3 _eye, _to;

    /// <summary>True from the moment he takes the mix until the player is let go.</summary>
    internal static bool Active => _start >= 0f;

    /// <summary>True while the mix in the hotbar calls the player: at night, with a story trip open and the mix not taken.</summary>
    internal static bool Calling => _calling;

    /// <summary>One heartbeat, 0 to 1: two thumps, then rest.</summary>
    internal static float Beat
    {
        get
        {
            float t = Time.unscaledTime % BeatSeconds / BeatSeconds;
            float Thump(float at) => Mathf.Clamp01(1f - Mathf.Abs(t - at) / .1f);
            return Mathf.Max(Thump(.12f), .6f * Thump(.36f));
        }
    }

    /// <summary>Whether showing him the right mix now ends with it in the player's mouth.</summary>
    internal static bool Feeds() => Open && VanceStory.Night() && !VanceTrips.Vigil() && VanceTrips.Now == VanceTrips.Phase.Idle;

    private static bool Open => VanceStory.Has(VanceStory.Milestone.Tonight) || VanceHangouts.TonightReady();

    /// <summary>His answer to the right mix, or null while something else is due before the first trip.</summary>
    internal static string? Line() => !Open ? null : VanceTrips.Vigil() ? LineInside : Feeds() ? LineGive : LineDay;

    /// <summary>The right mix was shown at night: he answers, breaks off the talk and takes the mix.</summary>
    internal static void Shown()
    {
        if (!Feeds() || Active || _dueAt > 0f) return;
        _dueAt = Time.unscaledTime + TalkSeconds;
        Mod.Log("Vance feeding: he takes the mix in " + TalkSeconds.ToString("0.0") + " s.");
    }

    internal static void Tick()
    {
        try
        {
            if (_dueAt > 0f && Time.unscaledTime >= _dueAt) Begin();
            if (Active) Pose();
            Call();
        }
        catch (Exception error)
        {
            Mod.Error("Vance feeding: the scene failed and is dropped: " + error);
            if (Active) VanceScene.End("feeding failed");
            Reset();
        }
    }

    // ---- the scene --------------------------------------------------------------------------------------------------

    private static void Begin()
    {
        MotelVance.EndTalk();
        // The talk needs a frame or two to close; without the camera there is no scene, and the mix goes in without one.
        if (PlayerSingleton<PlayerCamera>.InstanceExists && PlayerSingleton<PlayerCamera>.Instance.activeUIElements.Count > 0
            && Time.unscaledTime < _dueAt + WaitSeconds) return;
        _dueAt = -1f;
        if (!Feeds())
        {
            Mod.Log("Vance feeding: not now any more (night " + VanceStory.Night() + ", under the Vigil " + VanceTrips.Vigil() + ").");
            return;
        }
        var spot = MotelVance.Spot;
        var player = PlayerSingleton<PlayerMovement>.Instance.transform.position;
        var way = Vector3.ProjectOnPlane(player - spot, Vector3.up);
        if (way.magnitude > 5f)
        {
            Mod.Log("Vance feeding: the player walked away (" + way.magnitude.ToString("0.0") + " m); he keeps his hands to himself.");
            return;
        }
        _to = way.sqrMagnitude > .01f ? way.normalized : MotelVanceModel.Facing ?? Vector3.back;
        _eye = spot + Vector3.up * EyeHeight + _to * Distance;
        _fed = false;
        Build(spot);
        var face = Head() ?? spot + Vector3.up * EyeHeight;
        var beats = new List<VanceScene.Beat>
        {
            new(.3f, () => VanceSounds.Play(VanceSounds.Kind.Breath, .9f)),
            new(.8f, () => VanceScene.Subtitle(Text.T(LineSmell), 2.3f)),
            new(1.5f, () => VanceSounds.Play(VanceSounds.Kind.Breath, .7f)),
            new(2.8f, () => { VanceSounds.Play(VanceSounds.Kind.Lick, .9f); VanceJuiceMoments.Lick(); }),
            new(3.9f, () => { PullIn(face); VanceJuiceMoments.Grab(); }),
            new(4.2f, () => VanceScene.Subtitle(Text.T(LineOpen), 2f)),
            new(6.2f, () => { VanceScene.Subtitle(Text.T(LineWider), 1f); VanceJuiceMoments.Wider(); }),
            new(FeedAt, () => Feed("he pushed it in"))
        };
        if (!VanceScene.Begin("feeding", _eye, face, .45f, beats, Length, Ended))
        {
            Clear();
            Feed("without the scene");
            return;
        }
        _start = Time.unscaledTime;
        VanceJuice.After(Length + .75f, "the turned head", TurnHead);
        VanceJuice.After(Length + 1.2f, "his last word", () => VanceScene.Subtitle(Text.T(LineFollow), 3f));
    }

    // He drags the player's face up to his own.
    private static void PullIn(Vector3 face)
    {
        _eye = MotelVance.Spot + Vector3.up * EyeHeight + _to * GripDistance;
        VanceScene.Aim(_eye, face - Vector3.up * .06f, .3f);
        if (_light != null) _light.transform.position = _eye + Vector3.up * .12f;
    }

    // Let go, the player looks where the way ends when that is in this room, so they see the marks catch.
    private static void TurnHead()
    {
        int entrance = VanceTrips.PlannedEntrance();
        if (entrance == 0 || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        var mark = VanceTripPath.Of(entrance).Mark + Vector3.up * .2f;
        if (Vector3.Distance(camera.transform.position, mark) < 9f) camera.LookAt(mark, .45f);
    }

    private static void Build(Vector3 spot)
    {
        Clear();
        _root = new GameObject("Based_VanceFeeding");
        _root.transform.position = spot;
        _vance = VancePuppet.Of(MotelVance.Native?.Avatar, _root.transform, Vector3.zero, Quaternion.LookRotation(_to).eulerAngles.y, "Feeder");
        if (_vance != null)
        {
            _vance.Ill = .55f;
            _vance.Eyes = .6f;
            _vance.SnapEvery = .4f;
            _vance.Bends = true;
        }
        _lean = 2f;
        VanceTripKit.Lamp(_root.transform, "Fill", Vector3.up * 1.15f + _to * .75f, new Color(1f, .72f, .4f), 2.6f, .9f);
        // From the player's side, so his face and the hands in front of it are not black against the lamp.
        _light = VanceTripKit.Lamp(_root.transform, "FaceLight", Vector3.up * (EyeHeight + .12f) + _to * Distance, new Color(1f, .8f, .52f), 2.4f, .8f);
        var item = Il2CppScheduleOne.Registry.GetItem("shroom")?.TryCast<StorableItemDefinition>();
        if (item != null && item.StoredItem != null) _mix = VanceTripKit.CopyVisual(item.StoredItem.gameObject, _root.transform, "Vigil", false);
        if (_mix == null) Mod.Warn("Vance feeding: there is no model of a shroom; his hand stays empty.");
        else if (Mix(out _, out var definition) && definition!.TryCast<ShroomDefinition>() is { } shroom && shroom.ShroomMaterial != null)
            foreach (var part in _mix.GetComponentsInChildren<MeshRenderer>(true)) part.sharedMaterial = shroom.ShroomMaterial;
    }

    private static Vector3? Head() => _vance?.Head != null ? _vance.Head.position : null;

    private static void Pose()
    {
        if (_vance == null || _vance.Body == null || _root == null) return;
        float t = Time.unscaledTime - _start;
        var side = Vector3.Cross(Vector3.up, _to);
        // The mouth of the player lies under the camera, a little towards him.
        var mouth = _eye - Vector3.up * .16f - _to * .16f;
        float lean = 3f + 1.2f * Mathf.Sin(Time.time * 1.7f), speed = 45f;
        // Under his nose and off to the side, so the player sees the mix and his face.
        var nose = (Head() ?? _eye) + _to * .24f - side * .13f - Vector3.up * .17f;
        Vector3 right = nose, look = _eye;
        Vector3? left = null;
        if (t < 2.6f) look = t < .7f ? _eye : nose;
        else if (t < 3.7f) right = nose + Vector3.up * (.05f * Mathf.Sin((t - 2.6f) / 1.1f * Mathf.PI));
        else if (t < FeedAt + .5f)
        {
            // The left hand holds the jaw; the right one waits beside it and goes in.
            (lean, speed) = (t < 6.2f ? 8f : 12f, 90f);
            left = mouth + side * .1f - Vector3.up * .06f;
            float push = Mathf.SmoothStep(0f, 1f, (t - (FeedAt - .28f)) / .28f);
            right = Vector3.Lerp(mouth - side * .2f - _to * .24f - Vector3.up * .05f, mouth, push);
        }
        else right = mouth - side * .3f - _to * .45f - Vector3.up * .4f;
        float seconds = Mathf.Min(Time.deltaTime, .1f);
        _lean = Mathf.MoveTowards(_lean, lean, speed * seconds);
        _vance.Body.transform.rotation = Quaternion.LookRotation(_to) * Quaternion.Euler(_lean, 0f, 0f);
        _vance.LookAt = look;
        _vance.RightTo = right;
        _vance.LeftTo = left;
        _vance.RightPoint = t < 3.7f ? Vector3.up + _to * .4f : _to;
        _vance.LeftPoint = left.HasValue ? _to + Vector3.up * .5f : null;
        _vance.Draw();
        if (_mix == null) return;
        _mix.SetActive(!_fed);
        if (_vance.RightHand != null) _mix.transform.position = _vance.RightHand.position + _vance.RightFingers * .1f + _to * .05f;
        _mix.transform.rotation = Quaternion.LookRotation(_to, Vector3.up) * Quaternion.Euler(0f, 0f, 12f * Mathf.Sin(t * 5f));
    }

    // One Vigil out of the hotbar and down the player's throat, the way the product in the hand is taken.
    private static void Feed(string how)
    {
        if (_fed) return;
        _fed = true;
        if (!Mix(out var slot, out var definition) || Player.Local == null)
        {
            Mod.Warn("Vance feeding: the mix is no longer in the hotbar; nothing was swallowed.");
            return;
        }
        VanceJuiceMoments.PushedIn();
        Player.Local.ConsumeProduct(slot!.ItemInstance.Cast<ProductItemInstance>());
        slot.ChangeQuantity(-1);
        Mod.Log("Vance feeding: the player swallowed one " + definition!.ID + " (" + how + ").");
    }

    private static void Ended(string why)
    {
        // Looking away does not help: a scene the player ends early still ends with the mix inside them.
        Feed("the scene ended early, " + why);
        Clear();
        Mod.Log("Vance feeding: over (" + why + ").");
    }

    private static void Clear()
    {
        _start = -1f;
        if (_vance != null && _vance.Body != null) Object.Destroy(_vance.Body);
        if (_root != null) Object.Destroy(_root);
        _vance = null;
        _root = _mix = null;
        _light = null;
    }

    private static bool Mix(out ItemSlot? slot, out ProductDefinition? definition)
    {
        slot = null;
        definition = null;
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return false;
        var slots = PlayerSingleton<PlayerInventory>.Instance.hotbarSlots;
        for (int i = 0; i < slots.Count; i++)
        {
            var found = slots[i]?.ItemInstance?.TryCast<ProductItemInstance>()?.Definition?.TryCast<ProductDefinition>();
            if (found == null || VanceQuest.Classify(found) != VanceQuest.Mix.Right) continue;
            slot = slots[i];
            definition = found;
            return true;
        }
        return false;
    }

    // ---- the call ---------------------------------------------------------------------------------------------------

    private static Image? _glow;
    private static RectTransform? _icon;
    private static float _nextSlot;

    private static void Call()
    {
        bool calls = VanceStory.Night() && VanceStory.StoryTrip() > 0 && VanceTrips.Now == VanceTrips.Phase.Idle && !VanceScene.Active && _dueAt < 0f
            && !VanceQuest.Swallowing && Player.Local != null && !Player.Local.IsSleeping && !VanceTrips.Vigil() && VanceQuest.MixOffer() == VanceQuest.Mix.Right;
        if (calls != _calling)
        {
            _calling = calls;
            Mod.Log("Vance feeding: the Vigil in the hotbar " + (calls ? "starts to call." : "is quiet."));
            _nextSlot = 0f;
            if (!calls) DropGlow();
        }
        if (!calls) return;
        if (Time.unscaledTime >= _nextSlot)
        {
            _nextSlot = Time.unscaledTime + .5f;
            FindSlot();
        }
        float beat = Beat;
        if (_icon != null) _icon.localScale = Vector3.one * (1f + .16f * beat);
        if (_glow != null) _glow.color = new Color(VanceMarks.Fresh.r, VanceMarks.Fresh.g, VanceMarks.Fresh.b, .1f + .4f * beat);
        if (Time.unscaledTime >= _nextCall)
        {
            _nextCall = Time.unscaledTime + CallEvery;
            _heartUntil = Time.unscaledTime + HeartSeconds;
            VanceQuestUi.Whisper();
            VanceScene.Subtitle(Text.T(LineCall), 2.4f);
        }
        int count = (int)(Time.unscaledTime / BeatSeconds);
        if (count == _lastBeat || Time.unscaledTime > _heartUntil) return;
        _lastBeat = count;
        VanceJuice.Sound(null, .4f, VanceSounds.Kind.Thud, .6f);
    }

    // The slot of the bar that holds the mix; it moves when the player moves the item.
    private static void FindSlot()
    {
        if (!Mix(out var slot, out _)) { DropGlow(); return; }
        foreach (var ui in PlayerSingleton<PlayerInventory>.Instance.SlotUIs)
        {
            if (ui == null || ui.assignedSlot == null || ui.assignedSlot.Pointer != slot!.Pointer) continue;
            if (_icon != null && _glow != null && _icon.Pointer == ui.ItemContainer.Pointer) return;
            DropGlow();
            _icon = ui.ItemContainer;
            var go = new GameObject("Based_VigilGlow");
            go.transform.SetParent(ui.Rect, false);
            go.transform.SetAsFirstSibling();
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _glow = go.AddComponent<Image>();
            _glow.raycastTarget = false;
            _glow.color = Color.clear;
            return;
        }
        VanceTripKit.WarnOnce("vigil slot", "Vance feeding: the hotbar shows no slot for the mix; it calls without a glow.");
    }

    private static void DropGlow()
    {
        if (_icon != null) _icon.localScale = Vector3.one;
        if (_glow != null) Object.Destroy(_glow.gameObject);
        _icon = null;
        _glow = null;
    }

    internal static void Reset()
    {
        Clear();
        DropGlow();
        _dueAt = -1f;
        _nextCall = _heartUntil = 0f;
        _calling = false;
    }

    internal static string Describe() => "feeding: " + (Active ? "running" : _dueAt > 0f ? "about to start" : "idle") + ", would feed " + Feeds() + ", calls " + _calling
        + ", slot glow " + (_glow != null ? "on" : "off");
}
