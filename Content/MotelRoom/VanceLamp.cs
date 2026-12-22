using Based.Runtime;
using Il2CppScheduleOne.AvatarFramework.Equipping;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Tools;
using Il2CppScheduleOne.UI.Phone;
using TightBeam.Api;
using UnityEngine;
using UnityEngine.Rendering;

namespace Based.Content.MotelRoom;

// No flashlight works down at Mr. Vance's. In his cellar and his tunnel a lit one burns for a few seconds, dips, goes out,
// sometimes comes back by itself and dies again; switched back on it fails sooner. Up the stairs or out in the sewer it
// burns as before, and one that died down there comes back on.
//
// The phone's lamp is switched through the game's own ToggleFlashlight, so its click, the player's visibility and the
// other players' view of it follow. The flashlight item has no switch and only loses its light. The brightness is written
// to the lights' intensity, which the game never writes; with TightBeam installed its cone takes the place of the phone's
// lamp and gets the same share through an override of the intensity alone, so the player's focus, range and colour stay.
// TightBeam sends that intensity to its other users. Everyone else sees the other players' lamps dip on a flame of their
// own; going out and on comes from the game.
//
// The light swells and sinks and never flashes: a flame needs at least a quarter second from dark to full, and two dips
// are at least half a second apart.
internal static class VanceLamp
{
    internal enum Mood { Fine, Steady, Failing, Dying, Dark, Waking }

    // The height of the body's middle, not of the feet: under the first one on the stair the lamp starts to fail, over the
    // second one the player is out again.
    private const float Below = -.6f, Above = .4f;
    private static readonly Bounds Cellar = new(new Vector3(-71.0f, -.6f, 81.2f), new Vector3(6.4f, 3.9f, 11.2f));

    /// <summary>One lamp's brightness from 0 to 1 and the course it takes.</summary>
    private sealed class Flame
    {
        private const float Speed = 4f, MinStep = .27f;
        internal Mood Mood = Mood.Fine;
        internal float Level = 1f;
        private float _target = 1f, _until, _next;
        private bool _low;
        private int _spells;

        internal bool Over => Time.time >= _until;

        internal void Turn(Mood mood, float seconds)
        {
            Mood = mood;
            _until = Time.time + seconds;
            _next = 0f;
            _low = false;
            if (mood == Mood.Failing) _spells++;
        }

        internal void Calm() => _spells = 0;

        /// <summary>How long a lamp burns before it fails: the first time longer than after it has failed once.</summary>
        internal float Burn() => _spells == 0 ? UnityEngine.Random.Range(4f, 7f) : UnityEngine.Random.Range(1.5f, 4.5f);

        internal void Step()
        {
            if (Time.time >= _next)
            {
                _next = Time.time + UnityEngine.Random.Range(MinStep, .6f);
                _low = !_low;
                _target = Mood switch
                {
                    Mood.Steady => UnityEngine.Random.Range(.88f, 1f),
                    // The light between the dips gets weaker towards the end.
                    Mood.Failing => _low ? UnityEngine.Random.Range(.06f, .45f) : UnityEngine.Random.Range(.55f, 1f) * Mathf.Lerp(.55f, 1f, (_until - Time.time) / 4f),
                    Mood.Waking => _low ? UnityEngine.Random.Range(.15f, .4f) : UnityEngine.Random.Range(.6f, .9f),
                    Mood.Dying or Mood.Dark => 0f,
                    _ => 1f
                };
            }
            Level = Mathf.MoveTowards(Level, _target, Speed * Time.deltaTime);
        }
    }

    /// <summary>The lights of one source, with the intensity they had when they were first seen.</summary>
    private sealed class Bulbs
    {
        private readonly List<(Light Light, float Full)> _lights = new();
        private readonly List<(LensFlareComponentSRP Flare, float Full)> _flares = new();
        internal int Count => _lights.Count;

        internal Bulbs(GameObject root)
        {
            foreach (var light in root.GetComponentsInChildren<Light>(true))
            {
                if (light == null) continue;
                _lights.Add((light, light.intensity));
                var flare = light.GetComponent<LensFlareComponentSRP>();
                if (flare != null) _flares.Add((flare, flare.intensity));
            }
        }

        internal void Set(float share)
        {
            foreach (var (light, full) in _lights)
                if (light != null) light.intensity = full * share;
            foreach (var (flare, full) in _flares)
                if (flare != null) flare.intensity = full * share;
        }
    }

    private sealed class Other
    {
        internal readonly Flame Flame = new();
        internal string Name = "";
        internal bool Seen;
    }

    private static readonly Flame Mine = new();
    private static readonly Dictionary<IntPtr, Other> Others = new();
    private static readonly Dictionary<IntPtr, (GameObject Root, Bulbs Bulbs)> Known = new();
    private static readonly HashSet<string> Warned = new();
    // _owed: the lamp died down here and was on by the player's wish, so it has to come back on.
    private static bool _down, _owed, _phoneWasOn;
    private static OverrideHandle _beam;
    private static bool _beamHeld;
    private static float _beamFull;
    private static int _beamLitFrames, _outs, _returns;
#if DEBUG
    private static bool _drop;
#endif

    private static Phone? ThePhone => PlayerSingleton<Phone>.InstanceExists ? PlayerSingleton<Phone>.Instance : null;

    // A scene with its own camera and the worlds of the trips are left alone: a lamp must not click on or off in them.
    private static bool Paused => VanceTrips.Now != VanceTrips.Phase.Idle || VanceTripWake.Running || VanceScene.Active;

    private static bool IsDown(Vector3 at, bool was) =>
        MotelCellarLights.Shown && at.y < (was ? Above : Below) && (Cellar.Contains(at) || MotelTunnel.Contains(at));

    internal static void LateTick()
    {
        try
        {
            TickMine();
            TickOthers();
            Forget();
        }
        catch (Exception error)
        {
            if (Warned.Add(error.GetType().Name)) Mod.Error("Vance lamp: a flashlight could not be driven: " + error);
        }
    }

    // ---- the player's own ---------------------------------------------------------------------------------------------

    private static void TickMine()
    {
        var player = Player.Local;
        var phone = ThePhone;
        if (player == null || phone == null) return;
        bool phoneOn = phone.FlashlightOn;
        var item = HeldItem();
        if (Paused)
        {
            _phoneWasOn = phoneOn;
            Mine.Turn(Mood.Fine, 0f);
            Mine.Level = 1f;
            Show(phone, item);
            return;
        }
        // The player's own hand on the switch: what they switch off stays off.
        bool pressed = phoneOn != _phoneWasOn;
        if (pressed)
        {
            _phoneWasOn = phoneOn;
            _owed = false;
        }
        bool down = IsDown(player.transform.position, _down);
        if (down != _down)
        {
            _down = down;
            if (down) Mod.Log("Vance lamp: the player is down at Mr. Vance's, flashlight " + (phoneOn ? "on" : item != null ? "in hand" : "off") + ".");
            else Leave(phone, phoneOn || item != null);
        }
        if (_down) Fail(phone, phoneOn, item != null, pressed);
        else if (Mine.Mood == Mood.Waking && Mine.Over) Mine.Turn(Mood.Fine, 0f);
        Mine.Step();
        Show(phone, item);
    }

    private static void Leave(Phone phone, bool lit)
    {
        bool back = _owed;
        if (back) Switch(phone, true);
        if (back || lit)
        {
            _returns++;
            Mine.Turn(Mood.Waking, 1.4f);
        }
        else Mine.Turn(Mood.Fine, 0f);
        _owed = false;
        Mine.Calm();
        Mod.Log("Vance lamp: the player left Mr. Vance's, " + (back ? "the flashlight comes back on." : lit ? "the flashlight recovers." : "the flashlight was off."));
    }

    // One step of the course down there. The phone's lamp goes out by its own switch; the item only loses its light.
    private static void Fail(Phone phone, bool phoneOn, bool item, bool pressed)
    {
        bool lit = phoneOn || item;
#if DEBUG
        if (_drop && lit)
        {
            _drop = false;
            Mine.Turn(Mood.Dying, .7f);
        }
#endif
        if (!lit && Mine.Mood != Mood.Dark)
        {
            // Switched off or put away by the player.
            Mine.Turn(Mood.Fine, 0f);
            return;
        }
        if (pressed && phoneOn)
        {
            // It may not catch at all: it glows up and dies.
            bool catches = UnityEngine.Random.value > .35f;
            Mine.Turn(catches ? Mood.Steady : Mood.Failing, catches ? Mine.Burn() : 1.1f);
            Mod.Log("Vance lamp: switched on down there, it " + (catches ? "burns for now." : "does not catch."));
            return;
        }
        switch (Mine.Mood)
        {
            case Mood.Fine:
                Mine.Turn(Mood.Steady, Mine.Burn());
                break;
            case Mood.Steady when Mine.Over:
            case Mood.Waking when Mine.Over:
                Mine.Turn(Mood.Failing, UnityEngine.Random.Range(2.5f, 5f));
                VanceJuice.Sound(null, .15f, "click");
                Mod.Log("Vance lamp: the flashlight starts to flicker.");
                break;
            case Mood.Failing when Mine.Over:
                Mine.Turn(Mood.Dying, .7f);
                break;
            case Mood.Dying when Mine.Over && Mine.Level <= .01f:
                _outs++;
                Mine.Turn(Mood.Dark, UnityEngine.Random.Range(9f, 18f));
                if (phoneOn)
                {
                    Switch(phone, false);
                    _owed = true;
                }
                else VanceJuice.Sound(null, .25f, "click");
                Mod.Log("Vance lamp: the flashlight goes out (" + (phoneOn ? "switched off" : "the one in hand gives no light") + ").");
                break;
            case Mood.Dark when Mine.Over && (_owed || lit):
                if (_owed) Switch(phone, true);
                _owed = false;
                Mine.Turn(Mood.Waking, UnityEngine.Random.Range(1.2f, 3f));
                Mod.Log("Vance lamp: the flashlight comes back by itself for a moment.");
                break;
        }
    }

    private static void Switch(Phone phone, bool on)
    {
        if (phone.FlashlightOn != on) phone.ToggleFlashlight();
        _phoneWasOn = phone.FlashlightOn;
        if (phone.FlashlightOn != on) Mod.Warn("Vance lamp: the phone's flashlight did not switch " + (on ? "on" : "off") + ".");
    }

    private static GameObject? HeldItem()
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return null;
        var held = PlayerSingleton<PlayerInventory>.Instance.Equippable;
        return held != null && held.TryCast<Flashlight>() != null ? held.gameObject : null;
    }

    private static void Show(Phone phone, GameObject? item)
    {
        float share = Mine.Level;
        var lamp = phone.PhoneFlashlight;
        if (lamp != null) Write(lamp, share);
        if (item != null) Write(item, share);
        ShowBeam(share);
    }

    // Lights are remembered at their full strength the first time they have to dim, and forgotten once they burn full again.
    private static void Write(GameObject root, float share)
    {
        if (!Known.TryGetValue(root.Pointer, out var known))
        {
            if (share >= 1f) return;
            known = (root, new Bulbs(root));
            Known[root.Pointer] = known;
            if (known.Bulbs.Count == 0 && Warned.Add(root.name)) Mod.Warn("Vance lamp: " + root.name + " holds no light to dim.");
        }
        known.Bulbs.Set(share);
        if (share >= 1f) Known.Remove(root.Pointer);
    }

    private static void ShowBeam(float share)
    {
        if (!Beam.Available) return;
        _beamLitFrames = Beam.IsOn ? _beamLitFrames + 1 : 0;
        if (share >= 1f && !_down)
        {
            if (_beamHeld) _beam.Dispose();
            _beamHeld = false;
            return;
        }
        if (!_beamHeld)
        {
            // The cone's strength is only written while it is lit; before that there is nothing to take a share of.
            if (_beamLitFrames < 3) return;
            _beamFull = Beam.Intensity;
            _beam = Beam.BeginOverride("Based");
            _beamHeld = true;
            Mod.Log("Vance lamp: TightBeam's cone follows (full strength " + _beamFull.ToString("0.##") + ").");
        }
        _beam.SetIntensity(_beamFull * share);
    }

    // ---- the other players --------------------------------------------------------------------------------------------

    private static void TickOthers()
    {
        var players = Player.PlayerList;
        if (players == null) return;
        foreach (var other in Others.Values) other.Seen = false;
        for (int i = 0; i < players.Count; i++)
        {
            var p = players[i];
            if (p == null || p.IsLocalPlayer) continue;
            var lamp = p.ThirdPersonFlashlight != null && p.ThirdPersonFlashlight.gameObject.activeSelf ? p.ThirdPersonFlashlight.gameObject : null;
            var held = p.Avatar != null && p.Avatar.CurrentEquippable != null ? p.Avatar.CurrentEquippable.TryCast<FlashlightAvatarEquippable>() : null;
            var bulb = held != null && held.Light != null ? held.Light.gameObject : null;
            Others.TryGetValue(p.Pointer, out var known);
            bool down = (lamp != null || bulb != null) && IsDown(p.transform.position, known != null);
            if (!down && known == null) continue;
            if (known == null)
            {
                Others[p.Pointer] = known = new Other { Name = p.PlayerName };
                Mod.Log("Vance lamp: the flashlight of " + known.Name + " fails down there.");
            }
            known.Seen = down;
            var flame = known.Flame;
            if (!down) flame.Level = 1f;
            else
            {
                if (flame.Mood == Mood.Fine) flame.Turn(Mood.Steady, flame.Burn());
                else if (flame.Over)
                {
                    // The phone's lamp goes out by its owner's switch, so only the one in hand gets dark spells here.
                    if (flame.Mood is Mood.Steady or Mood.Waking) flame.Turn(Mood.Failing, UnityEngine.Random.Range(2.5f, 5f));
                    else if (flame.Mood == Mood.Failing && lamp == null) flame.Turn(Mood.Dark, UnityEngine.Random.Range(9f, 18f));
                    else flame.Turn(Mood.Waking, UnityEngine.Random.Range(1.2f, 3f));
                }
                flame.Step();
            }
            if (lamp != null) Write(lamp, flame.Level);
            if (bulb != null) Write(bulb, flame.Level);
        }
        if (Others.Count == 0) return;
        foreach (var key in Others.Where(o => !o.Value.Seen).Select(o => o.Key).ToList())
        {
            Mod.Log("Vance lamp: the flashlight of " + Others[key].Name + " is left alone again.");
            Others.Remove(key);
        }
    }

    // A light that is gone, or whose owner left while it was dim, is given its strength back and forgotten.
    private static void Forget()
    {
        if (Known.Count == 0) return;
        foreach (var (key, known) in Known.ToList())
        {
            if (known.Root == null) { Known.Remove(key); continue; }
            if (_down || Mine.Level < 1f || Others.Count > 0) continue;
            known.Bulbs.Set(1f);
            Known.Remove(key);
        }
    }

    internal static void Reset()
    {
        foreach (var known in Known.Values) known.Bulbs.Set(1f);
        Known.Clear();
        Others.Clear();
        if (_beamHeld) _beam.Dispose();
        _beamHeld = _down = _owed = _phoneWasOn = false;
        _beamLitFrames = _outs = _returns = 0;
        Mine.Turn(Mood.Fine, 0f);
        Mine.Level = 1f;
        Mine.Calm();
    }

#if DEBUG
    private static string Describe()
    {
        var phone = ThePhone;
        var item = HeldItem();
        // The strength of the game's light the player sees: the one in hand, else the phone's.
        var root = item != null ? item : phone != null ? phone.PhoneFlashlight : null;
        var light = root != null ? root.GetComponentInChildren<Light>(true) : null;
        return "lamp down=" + _down + " mood=" + Mine.Mood + " level=" + Mine.Level.ToString("0.00") + " phone=" + (phone != null && phone.FlashlightOn ? "on" : "off")
            + " item=" + (item != null ? "held" : "none") + " light=" + (light != null ? light.intensity : -1f).ToString("0.00") + " owed=" + _owed + " outs=" + _outs + " returns=" + _returns
            + " beam=" + (Beam.Available ? (Beam.IsOn ? "on" : "off") + "/" + Beam.Intensity.ToString("0.00") + (_beamHeld ? "/held" : "/free") : "none") + " others=" + Others.Count + DescribeOthers();
    }

    // What this player sees of the others: the phone's lamp on or off, its light and the course of the flame.
    private static string DescribeOthers()
    {
        string text = "";
        var players = Player.PlayerList;
        for (int i = 0; players != null && i < players.Count; i++)
        {
            var p = players[i];
            if (p == null || p.IsLocalPlayer || p.ThirdPersonFlashlight == null) continue;
            var light = p.ThirdPersonFlashlight.GetComponent<Light>();
            Others.TryGetValue(p.Pointer, out var known);
            text += " other=" + (p.ThirdPersonFlashlight.gameObject.activeSelf ? "on" : "off") + "/" + (light != null ? light.intensity : -1f).ToString("0.00") + "/" + (known != null ? known.Flame.Mood : "free");
        }
        return text;
    }

    // baseddiag site=motelroom trip lamp [status | toggle | out]
    internal static string Debug(string[] args)
    {
        switch (args.Length > 0 ? args[0].ToLowerInvariant() : "status")
        {
            case "status": break;
            // The player's own press of the flashlight key.
            case "toggle": (ThePhone ?? throw new InvalidOperationException("no phone")).ToggleFlashlight(); break;
            // The lit flashlight dies now.
            case "out": _drop = true; break;
            default: throw new ArgumentException("trip lamp <status|toggle|out>");
        }
        return "trip " + Describe();
    }
#endif
}
