using Based.Core;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// What the trips show on this peer's screen: a spoken line at the bottom (who says it, then the line), the white flash of
// the polaroid camera and a black cover for hard cuts.
internal static class VanceTripUi
{
    private static GameObject? _canvas;
    private static TextMeshProUGUI? _line;
    private static Image? _flash, _black;
    private static float _lineUntil, _flashFrom, _flashUntil, _blackTarget, _blackLevel;
    private static readonly Queue<(string Text, float Seconds)> Lines = new();

    internal static void Tick()
    {
        if (_canvas == null) return;
        float now = Time.unscaledTime;
        if (_line != null)
        {
            if (now >= _lineUntil)
            {
                if (Lines.Count > 0)
                {
                    var next = Lines.Dequeue();
                    _line.text = next.Text;
                    _lineUntil = now + next.Seconds;
                    _line.gameObject.SetActive(true);
                }
                else if (_line.gameObject.activeSelf) _line.gameObject.SetActive(false);
            }
        }
        if (_flash != null)
        {
            float t = _flashUntil > _flashFrom ? (now - _flashFrom) / (_flashUntil - _flashFrom) : 1f;
            float a = t >= 1f ? 0f : Mathf.Pow(1f - t, 2f);
            _flash.color = new Color(1f, 1f, .97f, a);
            _flash.gameObject.SetActive(a > 0f);
        }
        if (_black != null)
        {
            _blackLevel = Mathf.MoveTowards(_blackLevel, _blackTarget, Time.unscaledDeltaTime * 2.5f);
            _black.color = new Color(0f, 0f, 0f, _blackLevel);
            _black.gameObject.SetActive(_blackLevel > 0f);
        }
    }

    /// <summary>Queues a spoken line; lines play one after the other, each at least as long as reading it takes in its language.</summary>
    internal static void Say(string speaker, string text, float seconds)
    {
        if (!Ensure()) return;
        string shown = speaker.Length > 0 ? "<color=#c9b98a>" + speaker + ":</color> " + text : text;
        Lines.Enqueue((shown, Mathf.Max(seconds, VanceScene.ReadTime(text))));
        if (Time.unscaledTime >= _lineUntil) _lineUntil = 0f;
        Mod.Log("Vance trips: line queued" + (speaker.Length > 0 ? " (" + speaker + ")" : "") + ": \"" + text + "\".");
    }

    internal static bool Talking => Lines.Count > 0 || Time.unscaledTime < _lineUntil;

    internal static void ClearLines()
    {
        Lines.Clear();
        _lineUntil = 0f;
    }

    /// <summary>The white flash of a camera.</summary>
    internal static void Flash(float seconds)
    {
        if (!Ensure()) return;
        _flashFrom = Time.unscaledTime;
        _flashUntil = _flashFrom + seconds;
    }

    /// <summary>Fades a black cover in (true) or out (false), or puts it there at once.</summary>
    internal static void Black(bool on, bool atOnce = false)
    {
        if (!on && _canvas == null) return;
        if (!Ensure()) return;
        _blackTarget = on ? 1f : 0f;
        if (atOnce) _blackLevel = _blackTarget;
    }

    private static bool Ensure()
    {
        if (_canvas != null) return true;
        try
        {
            _canvas = new GameObject("Based_VanceTripCanvas");
            Object.DontDestroyOnLoad(_canvas);
            var canvas = _canvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 390;
            var scaler = _canvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            _black = Fill("Black", new Color(0f, 0f, 0f, 0f));
            _flash = Fill("Flash", new Color(1f, 1f, 1f, 0f));
            var go = new GameObject("Line");
            go.AddComponent<RectTransform>();
            go.transform.SetParent(_canvas.transform, false);
            _line = go.AddComponent<TextMeshProUGUI>();
            var font = TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : Object.FindObjectOfType<TextMeshProUGUI>()?.font;
            if (font != null) _line.font = font;
            else Mod.Warn("Vance trips: no TextMeshPro font for the spoken lines; they may not draw.");
            _line.fontSize = 38f;
            _line.color = new Color(.95f, .93f, .88f);
            _line.alignment = TextAlignmentOptions.Bottom;
            _line.enableWordWrapping = true;
            _line.raycastTarget = false;
            _line.outlineWidth = .18f;
            _line.outlineColor = new Color32(0, 0, 0, 220);
            var rect = _line.rectTransform;
            // Above the hotbar, which fills the bottom tenth of the screen.
            rect.anchorMin = new Vector2(.15f, .13f);
            rect.anchorMax = new Vector2(.85f, .36f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            go.SetActive(false);
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Vance trips: the screen layer could not be built: " + error);
            if (_canvas != null) Object.Destroy(_canvas);
            _canvas = null;
            return false;
        }
    }

    private static Image Fill(string name, Color colour)
    {
        var go = new GameObject(name);
        go.AddComponent<RectTransform>();
        go.transform.SetParent(_canvas!.transform, false);
        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        var image = go.AddComponent<Image>();
        image.color = colour;
        image.raycastTarget = false;
        go.SetActive(false);
        return image;
    }

    internal static void Reset()
    {
        Lines.Clear();
        if (_canvas != null) Object.Destroy(_canvas);
        _canvas = null;
        _line = null;
        _flash = _black = null;
        _lineUntil = _flashFrom = _flashUntil = _blackTarget = _blackLevel = 0f;
    }
}
