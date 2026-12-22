using Based.Core;
using Based.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// What the hidden quest shows and plays on this peer only: the reading panel for the flyer and the hymn, the on-screen
// "Not yet.", the eyes on the walls (the cursed Eyes look on thin panels hung where the view meets a wall) and the whisper.
internal static class VanceQuestUi
{
    private const string BlockName = "Based_VanceReader";
    private static GameObject? _canvas, _reader, _flash, _paper;
    private static TextMeshProUGUI? _readerText, _flashText;
    private static Image? _paperImage, _photoImage;
    private static Sprite? _flyerSheet, _hymnSheet;
    private static int _closedFrame = -1;
    private static float _flashUntil, _flashFrom;
    private static bool _readerOpen;
    private static float _readerOpenedAt;

    private sealed class Eye
    {
        public GameObject Panel = null!;
        public Renderer Renderer = null!;
        public float Until;
    }

    private static readonly List<Eye> Eyes = new();
    private static AudioClip? _whisper;
    private static AudioSource? _source;
    private static TMP_FontAsset? _font;

    internal static bool ReaderOpen => _readerOpen;

    /// <summary>True in the frame the reader closed, so the click that closed it does not open it again.</summary>
    internal static bool ClosedThisFrame => _closedFrame == Time.frameCount;

    internal static void Tick()
    {
        if (_readerOpen && Time.unscaledTime - _readerOpenedAt > .3f &&
            (GameInput.GetButtonDown(GameInput.ButtonCode.PrimaryClick) || GameInput.GetButtonDown(GameInput.ButtonCode.Submit) ||
             Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.E)))
            CloseReader("input");
        if (_flash != null && _flashText != null)
        {
            float now = Time.unscaledTime;
            if (now >= _flashUntil) { _flash.SetActive(false); }
            else
            {
                float t = (now - _flashFrom) / Mathf.Max(.01f, _flashUntil - _flashFrom);
                float a = Mathf.Clamp01(Mathf.Min(t * 6f, (1f - t) * 3f));
                var c = _flashText.color;
                _flashText.color = new Color(c.r, c.g, c.b, a);
            }
        }
        for (int i = Eyes.Count - 1; i >= 0; i--)
        {
            var eye = Eyes[i];
            if (eye.Panel != null && Time.time < eye.Until) continue;
            Release(eye);
            Eyes.RemoveAt(i);
        }
    }

    // ---- reading ----------------------------------------------------------------------------------------------

    // The note as a sheet of paper in the middle of a dimmed screen: the flyer printed in black on a yellowed sheet,
    // the hymn in pencil on a torn, ruled page. Left click, E, Enter or Escape put it away.
    internal static void ShowReader(string title, string body, bool handwritten)
    {
        if (!EnsureCanvas()) return;
        if (_reader == null)
        {
            _reader = NewRect("Reader");
            _reader.transform.SetParent(_canvas!.transform, false);
            Stretch(_reader.GetComponent<RectTransform>());
            var shade = _reader.AddComponent<Image>();
            shade.color = new Color(0f, 0f, 0f, .62f);
            shade.raycastTarget = false;

            var shadow = NewRect("Shadow");
            shadow.transform.SetParent(_reader.transform, false);
            var shadowImage = shadow.AddComponent<Image>();
            shadowImage.color = new Color(0f, 0f, 0f, .45f);
            shadowImage.raycastTarget = false;

            _paper = NewRect("Paper");
            _paper.transform.SetParent(_reader.transform, false);
            _paperImage = _paper.AddComponent<Image>();
            _paperImage.raycastTarget = false;
            _readerText = NewText(_paper.transform, "Text", 34f, Color.black);
            var rect = _readerText.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(70f, 80f);
            rect.offsetMax = new Vector2(-70f, -80f);
        }
        var paper = _paper!.GetComponent<RectTransform>();
        var shadowRect = _reader.transform.Find("Shadow").GetComponent<RectTransform>();
        var size = handwritten ? new Vector2(700f, 860f) : new Vector2(660f, 900f);
        float tilt = handwritten ? 2.2f : -1.4f;
        foreach (var r in new[] { paper, shadowRect })
        {
            r.anchorMin = r.anchorMax = new Vector2(.5f, .5f);
            r.sizeDelta = size;
            r.localRotation = Quaternion.Euler(0f, 0f, tilt);
        }
        paper.anchoredPosition = Vector2.zero;
        shadowRect.anchoredPosition = new Vector2(12f, -14f);
        _paperImage!.sprite = SheetSprite(handwritten);
        _paperImage.color = Color.white;
        if (handwritten)
        {
            _readerText!.color = new Color(.24f, .24f, .27f);
            _readerText.fontStyle = FontStyles.Italic;
            _readerText.fontSize = 34f;
            _readerText.lineSpacing = 18f;
            _readerText.text = "<size=105%>" + title + "</size>\n\n" + body;
        }
        else
        {
            _readerText!.color = new Color(.1f, .08f, .07f);
            _readerText.fontStyle = FontStyles.Normal;
            _readerText.fontSize = 36f;
            _readerText.lineSpacing = 6f;
            _readerText.text = "<b><size=125%>" + title.ToUpperInvariant() + "</size></b>\n\n" + body;
        }
        if (_photoImage != null) _photoImage.gameObject.SetActive(false);
        _readerText.alignment = TextAlignmentOptions.TopLeft;
        _readerText.rectTransform.offsetMax = new Vector2(-70f, -80f);
        _readerText.rectTransform.offsetMin = new Vector2(70f, 80f);
        _reader.SetActive(true);
        if (!_readerOpen && PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.AddActiveUIElement(BlockName);
        _readerOpen = true;
        _readerOpenedAt = Time.unscaledTime;
        Mod.Log("Vance quest: reader opened for '" + title + "' (" + (handwritten ? "pencil page" : "printed flyer") + ").");
    }

    /// <summary>A polaroid held up to the eyes: the picture on its white card, what is written under it below.</summary>
    internal static void ShowPhoto(Sprite? picture, string title, string body)
    {
        ShowReader(title, body, handwritten: false);
        if (_reader == null || _paper == null || picture == null)
        {
            if (picture == null) Mod.Warn("Vance quest: the polaroid has no picture to show, only its writing.");
            return;
        }
        if (_photoImage == null)
        {
            var go = NewRect("Photo");
            go.transform.SetParent(_paper.transform, false);
            _photoImage = go.AddComponent<Image>();
            _photoImage.raycastTarget = false;
        }
        var card = new Vector2(760f, 920f);
        foreach (string part in new[] { "Paper", "Shadow" })
            _reader.transform.Find(part).GetComponent<RectTransform>().sizeDelta = card;
        _paperImage!.sprite = null;
        _paperImage.color = new Color(.93f, .92f, .87f);
        var field = _photoImage.rectTransform;
        field.anchorMin = field.anchorMax = new Vector2(.5f, 1f);
        field.pivot = new Vector2(.5f, 1f);
        field.sizeDelta = new Vector2(660f, 660f);
        field.anchoredPosition = new Vector2(0f, -50f);
        _photoImage.sprite = picture;
        _photoImage.gameObject.SetActive(true);
        _readerText!.text = body;
        _readerText.fontStyle = FontStyles.Italic;
        _readerText.fontSize = 40f;
        _readerText.color = new Color(.2f, .2f, .26f);
        _readerText.alignment = TextAlignmentOptions.Center;
        _readerText.rectTransform.offsetMax = new Vector2(-70f, -720f);
        _readerText.rectTransform.offsetMin = new Vector2(70f, 30f);
        Mod.Log("Vance quest: the polaroid shows its picture.");
    }

    // A sheet drawn once: grain, a darker, stained rim, and for the hymn faint ruled lines and a torn top edge.
    /// <summary>The flyer's printed sheet or the hymn's ruled page as a texture, drawn once.</summary>
    internal static Texture2D SheetTexture(bool ruled) => SheetSprite(ruled).texture;

    private static Sprite SheetSprite(bool ruled)
    {
        // A load through the menu unloads unused assets, which destroys the cached sprite or its texture; "??=" only
        // sees the C# null, so the Unity null check decides when to draw it again.
        if (ruled)
        {
            if (_hymnSheet == null || _hymnSheet.texture == null) _hymnSheet = Sheet(true);
            return _hymnSheet;
        }
        if (_flyerSheet == null || _flyerSheet.texture == null) _flyerSheet = Sheet(false);
        return _flyerSheet;
    }

    private static Sprite Sheet(bool ruled)
    {
        const int w = 256, h = 336;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var rng = new System.Random(ruled ? 1994 : 1997);
        var paper = ruled ? new Color(.86f, .84f, .78f) : new Color(.84f, .78f, .62f);
        var pixels = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float edge = Mathf.Min(Mathf.Min(x, w - 1 - x) / 22f, Mathf.Min(y, h - 1 - y) / 22f);
                float rim = Mathf.Lerp(.72f, 1f, Mathf.Clamp01(edge));
                float grain = .94f + (float)rng.NextDouble() * .06f;
                float stain = Mathf.Lerp(.9f, 1f, Mathf.PerlinNoise(x * .03f + (ruled ? 9f : 3f), y * .03f));
                var c = paper * (rim * grain * stain);
                if (ruled && y > 40 && y % 22 == 0) c = Color.Lerp(c, new Color(.45f, .55f, .72f), .28f);
                c.a = 1f;
                if (ruled)
                {
                    int tear = (int)(6f + 9f * Mathf.PerlinNoise(x * .09f, 4.2f));
                    if (h - 1 - y < tear) c.a = 0f;
                }
                pixels[y * w + x] = c;
            }
        }
        tex.SetPixels(pixels);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(.5f, .5f), 100f);
    }

    internal static void CloseReader(string why)
    {
        if (!_readerOpen) return;
        _readerOpen = false;
        _closedFrame = Time.frameCount;
        if (_reader != null) _reader.SetActive(false);
        if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.RemoveActiveUIElement(BlockName);
        Mod.Log("Vance quest: reader closed (" + why + ").");
    }

    // ---- the line on the screen -------------------------------------------------------------------------------

    internal static void Flash(string text, float seconds)
    {
        if (!EnsureCanvas()) return;
        if (_flash == null)
        {
            _flash = NewRect("Flash");
            _flash.transform.SetParent(_canvas!.transform, false);
            Stretch(_flash.GetComponent<RectTransform>());
            _flashText = NewText(_flash.transform, "Text", 96f, new Color(.78f, .12f, .1f));
            Stretch(_flashText.rectTransform);
        }
        _flashText!.text = text;
        _flashFrom = Time.unscaledTime;
        _flashUntil = _flashFrom + seconds;
        _flash.SetActive(true);
        Mod.Log("Vance quest: on-screen line '" + text + "' for " + seconds.ToString("0.0") + " s.");
    }

    // ---- eyes on the walls ------------------------------------------------------------------------------------

    // Hangs the Eyes look on the walls round the view for the given seconds: rays go out from the camera in a ring and a
    // thin panel sits on every wall they meet. Returns how many panels hang.
    internal static int ShowEyes(float seconds)
    {
        if (!PlayerSingleton<PlayerCamera>.InstanceExists)
        {
            Mod.Warn("Vance quest: no eyes on the walls, there is no player camera.");
            return 0;
        }
        var camera = PlayerSingleton<PlayerCamera>.Instance.transform;
        var origin = camera.position;
        int hung = 0, missed = 0, failed = 0;
        for (int i = 0; i < 12; i++)
        {
            float yaw = i * 30f;
            float pitch = i % 3 == 0 ? -12f : i % 3 == 1 ? 8f : 22f;
            var direction = Quaternion.Euler(0f, camera.eulerAngles.y + yaw, 0f) * (Quaternion.Euler(pitch, 0f, 0f) * Vector3.forward);
            if (!Physics.Raycast(origin, direction, out RaycastHit hit, 7f, ~0, QueryTriggerInteraction.Ignore) || hit.distance < .8f)
            {
                missed++;
                continue;
            }
            var panel = GameObject.CreatePrimitive(PrimitiveType.Quad);
            panel.name = "Based_VanceEyes";
            var collider = panel.GetComponent<Collider>();
            if (collider != null) Object.Destroy(collider);
            panel.transform.position = hit.point + hit.normal * .03f;
            panel.transform.rotation = Quaternion.LookRotation(-hit.normal);
            float size = Mathf.Clamp(hit.distance * .55f, .8f, 2.4f);
            panel.transform.localScale = new Vector3(size, size * .6f, 1f);
            var renderer = panel.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (!CursedShaders.TryApply(renderer, CursedLook.Eyes))
            {
                failed++;
                Object.Destroy(panel);
                continue;
            }
            Eyes.Add(new Eye { Panel = panel, Renderer = renderer, Until = Time.time + seconds });
            hung++;
        }
        if (hung == 0) Mod.Warn("Vance quest: no eyes hang (" + missed + " rays met no wall, " + failed + " panels refused the look).");
        else Mod.Log("Vance quest: eyes on the walls: " + hung + " panels for " + seconds.ToString("0.0") + " s (" + missed + " rays met no wall, " + failed + " refused the look).");
        return hung;
    }

    private static void Release(Eye eye)
    {
        try
        {
            if (eye.Renderer != null) CursedShaders.Release(eye.Renderer);
            if (eye.Panel != null) Object.Destroy(eye.Panel);
        }
        catch (Exception error) { Mod.Warn("Vance quest: an eyes panel could not be removed cleanly: " + error.Message); }
    }

    // ---- the whisper ------------------------------------------------------------------------------------------

    // A breath of shaped noise in three short syllables, played flat at the camera. Built once; no sound file ships for it.
    internal static bool Whisper()
    {
        try
        {
            _whisper ??= BuildWhisper();
            if (_whisper == null)
            {
                Mod.Warn("Vance quest: no whisper, the clip could not be built.");
                return false;
            }
            if (_source == null)
            {
                var holder = new GameObject("Based_VanceWhisper");
                Object.DontDestroyOnLoad(holder);
                _source = holder.AddComponent<AudioSource>();
                _source.spatialBlend = 0f;
                _source.playOnAwake = false;
                _source.bypassListenerEffects = true;
                GameSound.Adopt(_source, .8f);
            }
            _source.PlayOneShot(_whisper);
            Mod.Log("Vance quest: whisper played (" + _whisper.length.ToString("0.00") + " s).");
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Vance quest: the whisper could not be played: " + error);
            return false;
        }
    }

    private static AudioClip? BuildWhisper()
    {
        const int rate = 22050;
        const float length = 1.9f;
        int count = (int)(rate * length);
        var data = new float[count];
        var rng = new System.Random(94);
        float low = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)rate;
            // Three syllables, each a soft swell with a hiss on top.
            float envelope = 0f;
            foreach (float start in new[] { .12f, .72f, 1.22f })
            {
                float d = (t - start) / .4f;
                if (d > 0f && d < 1f) envelope = Mathf.Max(envelope, Mathf.Sin(d * Mathf.PI) * (start < 1f ? 1f : .8f));
            }
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            // A one-pole high-pass keeps only the hiss.
            low += (noise - low) * .35f;
            data[i] = (noise - low) * envelope * .55f;
        }
        var clip = AudioClip.Create("Based_VanceWhisper", count, 1, rate, false);
        clip.SetData(new Il2CppStructArray<float>(data), 0);
        clip.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return clip;
    }

    // ---- plumbing ---------------------------------------------------------------------------------------------

    private static bool EnsureCanvas()
    {
        if (_canvas != null) return true;
        try
        {
            _canvas = new GameObject("Based_VanceQuestCanvas");
            Object.DontDestroyOnLoad(_canvas);
            var canvas = _canvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 400;
            var scaler = _canvas.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Vance quest: the screen layer could not be built: " + error);
            if (_canvas != null) Object.Destroy(_canvas);
            _canvas = null;
            return false;
        }
    }

    private static TextMeshProUGUI NewText(Transform parent, string name, float size, Color colour)
    {
        var go = NewRect(name);
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<TextMeshProUGUI>();
        _font ??= TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : Object.FindObjectOfType<TextMeshProUGUI>()?.font;
        if (_font != null) text.font = _font;
        else Mod.Warn("Vance quest: no TextMeshPro font found; the text may not draw.");
        text.fontSize = size;
        text.color = colour;
        text.alignment = TextAlignmentOptions.Center;
        text.enableWordWrapping = true;
        text.raycastTarget = false;
        return text;
    }

    private static GameObject NewRect(string name)
    {
        var go = new GameObject(name);
        go.AddComponent<RectTransform>();
        return go;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    internal static void Reset()
    {
        CloseReader("scene change");
        foreach (var eye in Eyes) Release(eye);
        Eyes.Clear();
        _reader = null;
        _flash = null;
        _readerText = null;
        _flashText = null;
        if (_canvas != null) Object.Destroy(_canvas);
        _canvas = null;
    }

    internal static string Describe() =>
        "vance quest ui: reader " + (_readerOpen ? "open" : "closed") + ", eyes " + Eyes.Count + ", whisper " + (_whisper != null ? _whisper.length.ToString("0.00") + " s" : "not built");
}
