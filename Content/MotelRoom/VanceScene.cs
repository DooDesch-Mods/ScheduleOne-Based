using Based.Core;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// A short scene on this peer's player: movement stops, the camera goes to a fixed low place and looks at a point, timed beats
// run (a line on the screen, a noise, a movement of a prop), then the player stands up. Used by the night talks and the
// favours; only one runs at a time. Escape ends it early after a moment.
internal static class VanceScene
{
    internal sealed record Beat(float At, Action Run);

    private const string BlockName = "Based_VanceScene";
    private const float SkipAfter = 1.5f, StandSeconds = .7f;

    private static bool _active, _blocked, _standing;
    private static string _name = "";
    private static float _start, _length, _standStart;
    private static List<Beat> _beats = new();
    private static int _next;
    private static Action<string>? _onEnd;

    private static GameObject? _canvas, _band;
    private static TextMeshProUGUI? _text;
    private static float _subFrom, _subUntil;

    internal static bool Active => _active;

    /// <summary>
    /// Starts a scene: the camera moves to <paramref name="eye"/> looking at <paramref name="look"/> over <paramref name="settle"/>
    /// seconds, the beats run at their times (seconds after the start) and the scene ends after <paramref name="length"/>.
    /// False, with the reason logged, when another scene runs or the player's camera or movement is not available.
    /// </summary>
    internal static bool Begin(string name, Vector3 eye, Vector3 look, float settle, IEnumerable<Beat> beats, float length, Action<string>? onEnd)
    {
        if (_active)
        {
            Mod.Log("Vance scene: '" + name + "' not started, '" + _name + "' runs.");
            return false;
        }
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || !PlayerSingleton<PlayerMovement>.InstanceExists)
        {
            Mod.Warn("Vance scene: '" + name + "' not started, the player camera or movement is missing.");
            return false;
        }
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        if (camera.activeUIElements.Count > 0)
        {
            Mod.Log("Vance scene: '" + name + "' not started, a menu is open.");
            return false;
        }
        PlayerSingleton<PlayerMovement>.Instance.CanMove = false;
        camera.AddActiveUIElement(BlockName);
        _blocked = true;
        camera.OverrideTransform(eye, Quaternion.LookRotation(look - eye), settle);
        _name = name;
        _beats = beats.OrderBy(b => b.At).ToList();
        _next = 0;
        _length = length;
        _onEnd = onEnd;
        _start = Time.unscaledTime;
        _standing = false;
        _active = true;
        Mod.Log("Vance scene: '" + name + "' starts, " + _beats.Count + " beats" + (length < 3600f ? " over " + length.ToString("0.0") + " s" : ", ends on the player") + ".");
        return true;
    }

    /// <summary>Moves the camera to a new place over the given seconds while a scene runs.</summary>
    internal static void Aim(Vector3 eye, Vector3 look, float seconds)
    {
        if (!_active || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        PlayerSingleton<PlayerCamera>.Instance.OverrideTransform(eye, Quaternion.LookRotation(look - eye), seconds);
    }

    internal static void Tick()
    {
        TickSubtitle();
        if (!_active) return;
        float age = Time.unscaledTime - _start;
        if (_standing)
        {
            if (Time.unscaledTime - _standStart >= StandSeconds) Release();
            return;
        }
        while (_next < _beats.Count && age >= _beats[_next].At)
        {
            var beat = _beats[_next++];
            try { beat.Run(); }
            catch (Exception error) { Mod.Error("Vance scene: a beat of '" + _name + "' at " + beat.At.ToString("0.0") + " s failed: " + error); }
        }
        if (age >= SkipAfter && Input.GetKeyDown(KeyCode.Escape)) Stand("skipped");
        else if (age >= _length) Stand("time");
    }

    /// <summary>Ends the running scene now; the reason goes to its end callback.</summary>
    internal static void End(string why) => Stand(why);

    private static void Stand(string why)
    {
        if (!_active || _standing) return;
        _standing = true;
        _standStart = Time.unscaledTime;
        if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.StopTransformOverride(.6f);
        Mod.Log("Vance scene: '" + _name + "' ends (" + why + "), the player stands up.");
        var done = _onEnd;
        _onEnd = null;
        if (done == null) return;
        try { done(why); }
        catch (Exception error) { Mod.Error("Vance scene: the end of '" + _name + "' failed: " + error); }
    }

    private static void Release()
    {
        _active = false;
        _standing = false;
        if (_blocked)
        {
            _blocked = false;
            if (PlayerSingleton<PlayerMovement>.InstanceExists) PlayerSingleton<PlayerMovement>.Instance.CanMove = true;
            else Mod.Warn("Vance scene: the player's movement could not be given back, it is gone.");
            if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.RemoveActiveUIElement(BlockName);
        }
        Mod.Log("Vance scene: the player is free again.");
    }

    // ---- the line on the screen ------------------------------------------------------------------------------

    /// <summary>A line of his in small type at the bottom of the screen, fading in and out.</summary>
    internal static void Subtitle(string text, float seconds)
    {
        if (!EnsureCanvas()) return;
        seconds = Mathf.Max(seconds, ReadTime(text));
        _text!.text = text;
        _subFrom = Time.unscaledTime;
        _subUntil = _subFrom + seconds;
        _band!.SetActive(true);
        Mod.Log("Vance scene: line '" + text + "' for " + seconds.ToString("0.0") + " s.");
    }

    /// <summary>How long a line stays up: a floor plus the time to read it.</summary>
    internal static float ReadTime(string line)
    {
        // A Japanese or Chinese sign carries about as much as two and a half letters.
        float letters = 0f;
        foreach (char c in line) letters += c >= 0x2E80 ? 2.5f : 1f;
        return Mathf.Max(2.8f, letters * .068f + 1.5f);
    }

    private static void TickSubtitle()
    {
        if (_band == null || _text == null || !_band.activeSelf) return;
        float now = Time.unscaledTime;
        if (now >= _subUntil)
        {
            _band.SetActive(false);
            return;
        }
        float t = (now - _subFrom) / Mathf.Max(.01f, _subUntil - _subFrom);
        float a = Mathf.Clamp01(Mathf.Min(t * 8f, (1f - t) * 5f));
        var c = _text.color;
        _text.color = new Color(c.r, c.g, c.b, a);
        var group = _band.GetComponent<CanvasGroup>();
        if (group != null) group.alpha = a;
    }

    private static bool EnsureCanvas()
    {
        if (_canvas != null && _band != null && _text != null) return true;
        try
        {
            if (_canvas != null) Object.Destroy(_canvas);
            _canvas = new GameObject("Based_VanceSceneCanvas");
            Object.DontDestroyOnLoad(_canvas);
            var canvas = _canvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 390;
            var scaler = _canvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            _band = new GameObject("Band");
            _band.transform.SetParent(_canvas.transform, false);
            var rect = _band.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(.5f, 0f);
            rect.anchorMax = new Vector2(.5f, 0f);
            rect.pivot = new Vector2(.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, 120f);
            rect.sizeDelta = new Vector2(1300f, 150f);
            _band.AddComponent<CanvasGroup>();
            var shade = _band.AddComponent<Image>();
            shade.color = new Color(0f, 0f, 0f, .55f);
            shade.raycastTarget = false;

            var go = new GameObject("Text");
            go.transform.SetParent(_band.transform, false);
            var textRect = go.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(40f, 16f);
            textRect.offsetMax = new Vector2(-40f, -16f);
            _text = go.AddComponent<TextMeshProUGUI>();
            var font = TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : Object.FindObjectOfType<TextMeshProUGUI>()?.font;
            if (font != null) _text.font = font;
            else Mod.Warn("Vance scene: no TextMeshPro font found; the lines may not draw.");
            _text.fontSize = 40f;
            _text.color = new Color(.92f, .88f, .76f, 0f);
            _text.alignment = TextAlignmentOptions.Center;
            _text.enableWordWrapping = true;
            _text.raycastTarget = false;
            _band.SetActive(false);
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Vance scene: the line layer could not be built: " + error);
            if (_canvas != null) Object.Destroy(_canvas);
            _canvas = null;
            _band = null;
            _text = null;
            return false;
        }
    }

    internal static void Reset()
    {
        if (_active)
        {
            Mod.Warn("Vance scene: the scene changed while '" + _name + "' ran; it is dropped.");
            _onEnd = null;
            Release();
        }
        if (_canvas != null) Object.Destroy(_canvas);
        _canvas = null;
        _band = null;
        _text = null;
    }

    internal static string Describe() => "scene: " + (_active ? "'" + _name + "' " + (_standing ? "standing" : "running") : "idle");
}
