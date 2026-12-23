using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The picture on the polaroid: this player asleep on Mr. Vance's mattress, with Mr. Vance leaning into it. It is taken once
// per session with the player's own body and clothes, on a small stage far below the map, and goes onto the reader's card
// and onto the item's icon. Everybody sees themselves; the item is the same for all players.
internal static class VanceNapPhoto
{
    private const int Size = 512;
    private static readonly Vector3 Stage = new(-900f, -3300f, -1500f);
    private static Texture2D? _photo;
    private static Sprite? _sprite;
    private static bool _hangs;
    private static readonly Color Blank = new(.1f, .1f, .11f);
    private static float _tryAt;
    private static int _failed;
    private static string _state = "not taken";

    // The four corners of the photo in the rendered icon (512 px, y down): the sleeper's head points at the first edge.
    private static readonly Vector2[] IconCorners = { new(257f, 62f), new(459f, 186f), new(311f, 381f), new(100f, 230f) };

    /// <summary>The picture, taken now if there is none yet; null when it could not be taken.</summary>
    internal static Sprite? Picture()
    {
        if (_photo == null) Take("the first look");
        if (_photo == null) return null;
        if (_sprite == null)
        {
            _sprite = Sprite.Create(_photo, new Rect(0f, 0f, Size, Size), new Vector2(.5f, .5f), 100f);
            _sprite.name = "Based_VanceNapPhoto";
            _sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        }
        return _sprite;
    }

    /// <summary>
    /// What a polaroid on a wall is drawn with: one material for all of them, dark until the picture is taken. It outlives
    /// a load and the sheets keep it, so every change of the picture is put onto it.
    /// </summary>
    internal static Material Material()
    {
        _hangs = true;
        var material = VanceTripKit.Mat("polaroid-picture", Blank, .3f);
        Show(material);
        return material;
    }

    private static void Show(Material material)
    {
        material.SetTexture("_BaseMap", _photo);
        material.SetColor("_BaseColor", _photo != null ? Color.white : Blank);
    }

    /// <summary>After a load: takes the picture again for a player who has the polaroid or sees one on a wall.</summary>
    internal static void Tick(bool owns)
    {
        if (!owns && !_hangs || _photo != null || _failed >= 3 || Time.unscaledTime < _tryAt) return;
        _tryAt = Time.unscaledTime + 5f;
        if (VanceTripWorld.Inside || Player.Local == null || Player.Local.Avatar == null || Time.timeSinceLevelLoad < 8f) return;
        Take(owns ? "the polaroid is owned" : "a polaroid hangs");
    }

    internal static void Take(string why)
    {
        var avatar = Player.Local != null ? Player.Local.Avatar : null;
        if (avatar == null)
        {
            Mod.Warn("Vance photo: no picture (" + why + "), the player has no body yet.");
            return;
        }
        GameObject? stage = null;
        RenderTexture? rt = null;
        var before = RenderTexture.active;
        bool fog = RenderSettings.fog;
        var ambient = RenderSettings.ambientLight;
        var ambientMode = RenderSettings.ambientMode;
        var suns = new List<Light>();
        try
        {
            stage = new GameObject("Based_VanceNapStage");
            stage.transform.position = Stage;
            var root = stage.transform;
            float top = Set(root);
            VanceBadTrip.Unbend(avatar);
            var bed = new GameObject("Sleeper").transform;
            bed.SetParent(root, false);
            // On the left side with the head at +z, the knees and the hands to the camera's side.
            bed.localRotation = Quaternion.LookRotation(new Vector3(.97f, .24f, 0f), Vector3.forward);
            bed.localPosition = new Vector3(-.16f, top + .17f, -.8f);
            if (VanceTripKit.Statue(avatar, bed, "Body", VanceTripKit.Pose.Curled) == null) throw new InvalidOperationException("the player's body could not be copied");

            // From over the edge of the mattress, held a little crooked: from up there the drawn up knees can be seen.
            var eye = new Vector3(.95f, top + 1.5f, .12f);
            var turn = Quaternion.LookRotation(new Vector3(.06f, top + .1f, .1f) - eye) * Quaternion.Euler(0f, 0f, -5f);
            Lean(root, eye, turn);

            var camGo = new GameObject("Camera");
            camGo.transform.SetParent(root, false);
            camGo.transform.localPosition = eye;
            camGo.transform.localRotation = turn;
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 62f;
            cam.nearClipPlane = .05f;
            cam.farClipPlane = 12f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowHDR = false;
            VanceTripKit.Lamp(root, "Flash", eye + new Vector3(.12f, .1f, -.05f), new Color(1f, .97f, .9f), 5f, 2.6f);

            // No sun and no haze down here: only the flash lights the picture, at any hour.
            foreach (var light in Object.FindObjectsOfType<Light>())
                if (light != null && light.type == LightType.Directional && light.enabled)
                {
                    light.enabled = false;
                    suns.Add(light);
                }
            RenderSettings.fog = false;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.10f, .09f, .08f);

            rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;
            RenderTexture.active = rt;
            var picture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "Based_VanceNapPhoto", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            picture.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            float mean = Develop(picture);
            if (mean < 4f)
            {
                Object.Destroy(picture);
                throw new InvalidOperationException("the picture is black (mean " + mean.ToString("0.0") + ")");
            }
            picture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            Drop();
            _failed = 0;
            _photo = picture;
            if (_hangs) Material();
            _state = "taken, mean " + mean.ToString("0");
            Icon(picture);
            Mod.Log("Vance photo: the player asleep on his mattress is on the polaroid (" + why + ", brightness " + mean.ToString("0") + ").");
        }
        catch (Exception error)
        {
            _failed++;
            _state = "failed " + _failed + " times";
            Mod.Error("Vance photo: no picture (" + why + "): " + error);
        }
        finally
        {
            RenderTexture.active = before;
            RenderSettings.fog = fog;
            RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientLight = ambient;
            foreach (var light in suns)
                if (light != null) light.enabled = true;
            if (rt != null)
            {
                rt.Release();
                Object.Destroy(rt);
            }
            if (stage != null) Object.DestroyImmediate(stage);
        }
    }

    // The mattress on the cellar's floor; returns how high it is.
    private static float Set(Transform root)
    {
        var floor = SecretDAssets.MaterialFor("cellar_floor") ?? VanceTripKit.Mat("NapFloor", new Color(.2f, .17f, .14f));
        var wall = SecretDAssets.MaterialFor("cellar_concrete_dirty") ?? floor;
        VanceTripKit.Box(root, "Floor", new Vector3(0f, -.05f, 0f), new Vector3(5f, .1f, 5f), floor, collider: false);
        VanceTripKit.Box(root, "Wall", new Vector3(0f, 1.2f, 1.45f), new Vector3(5f, 2.5f, .1f), wall, collider: false);
        VanceTripKit.Box(root, "Side", new Vector3(-1.1f, 1.2f, 0f), new Vector3(.1f, 2.5f, 5f), wall, collider: false);
        var mattress = SecretDAssets.Spawn("corner", "mattress", root, root.position, Quaternion.identity);
        if (mattress == null)
        {
            Mod.Warn("Vance photo: no mattress model, the player lies on the floor.");
            return 0f;
        }
        bool any = false;
        var box = new Bounds();
        foreach (var r in mattress.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { box = r.bounds; any = true; }
            else box.Encapsulate(r.bounds);
        }
        // Long side along z, centred under the sleeper.
        if (box.size.x > box.size.z) mattress.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
        mattress.transform.position += root.position - new Vector3(box.center.x, box.min.y, box.center.z);
        return box.size.y * .8f;
    }

    // Mr. Vance took the picture himself: his face hangs into it from the left, turned into the lens.
    private static void Lean(Transform root, Vector3 eye, Quaternion turn)
    {
        var vance = MotelVance.Native?.Avatar;
        if (vance == null)
        {
            Mod.Log("Vance photo: Mr. Vance is not in this save, the player is alone in the picture.");
            return;
        }
        var statue = VanceTripKit.Statue(vance, root, "Vance", VanceTripKit.Pose.Straight);
        if (statue == null) return;
        var face = eye + turn * new Vector3(-.3f, -.06f, .72f);
        // His body leaves the picture at the lower left corner.
        var spine = turn * new Vector3(.3f, .95f, 0f);
        var rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(eye - face, spine), spine);
        statue.transform.localRotation = rotation;
        statue.transform.localPosition = face - rotation * new Vector3(0f, 1.6f, .06f);
    }

    // An old instant picture: pale shadows, warm lights, dark corners and grain. Returns the mean brightness before it.
    private static float Develop(Texture2D picture)
    {
        var rng = new System.Random(1994);
        Color32[] px = picture.GetPixels32();
        double sum = 0;
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            var p = px[y * Size + x];
            sum += (p.r + p.g + p.b) / 3.0;
            float r = p.r / 255f, g = p.g / 255f, b = p.b / 255f;
            float grey = .3f * r + .59f * g + .11f * b;
            float dx = x / (Size - 1f) * 2f - 1f, dy = y / (Size - 1f) * 2f - 1f;
            float light = Mathf.Clamp01(1.12f - (dx * dx + dy * dy) * .36f);
            float grain = ((float)rng.NextDouble() - .5f) * .06f;
            float Tone(float c, float lift, float gain) => Mathf.Clamp01(lift + (Mathf.Lerp(grey, c, .82f) * light + grain) * gain);
            px[y * Size + x] = new Color(Tone(r, .07f, 1.02f), Tone(g, .055f, .97f), Tone(b, .06f, .82f), 1f);
        }
        picture.SetPixels32(px);
        picture.Apply();
        return (float)(sum / px.Length);
    }

    // Puts the picture into the photo field of the rendered icon.
    private static void Icon(Texture2D picture)
    {
        var icon = VanceQuestItems.Png("icons.polaroid", FilterMode.Bilinear);
        if (icon == null) return;
        int w = icon.width, h = icon.height;
        var px = icon.GetPixels32();
        float scale = w / 512f;
        Vector2 a = IconCorners[0] * scale, b = IconCorners[1] * scale, c = IconCorners[2] * scale, d = IconCorners[3] * scale;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            var at = new Vector2(x + .5f, y + .5f);
            if (!Within(at, a, b, c, d, out float u, out float v)) continue;
            var colour = picture.GetPixelBilinear(u, 1f - v);
            var old = px[(h - 1 - y) * w + x];
            px[(h - 1 - y) * w + x] = new Color32((byte)(colour.r * 255f), (byte)(colour.g * 255f), (byte)(colour.b * 255f), old.a);
        }
        icon.SetPixels32(px);
        icon.Apply();
        VanceQuestItems.UseIcon("polaroid", icon);
        Redraw();
    }

    // Where a point lies in the slanted field: u along the top edge, v down the sides (a few steps of Newton's method).
    private static bool Within(Vector2 p, Vector2 a, Vector2 b, Vector2 c, Vector2 d, out float u, out float v)
    {
        u = v = .5f;
        for (int i = 0; i < 6; i++)
        {
            var at = a * ((1 - u) * (1 - v)) + b * (u * (1 - v)) + c * (u * v) + d * ((1 - u) * v);
            var du = (b - a) * (1 - v) + (c - d) * v;
            var dv = (d - a) * (1 - u) + (c - b) * u;
            float det = du.x * dv.y - du.y * dv.x;
            if (Mathf.Abs(det) < 1e-5f) return false;
            var off = p - at;
            u += (off.x * dv.y - off.y * dv.x) / det;
            v += (du.x * off.y - du.y * off.x) / det;
        }
        return u >= 0f && u <= 1f && v >= 0f && v <= 1f;
    }

    // A slot that already shows the polaroid keeps the old icon until its item says that something changed.
    private static void Redraw()
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return;
        foreach (var slot in PlayerSingleton<PlayerInventory>.Instance.GetAllInventorySlots())
        {
            var item = slot?.ItemInstance;
            if (item != null && item.ID == VanceQuestItems.Polaroid) item.onDataChanged?.Invoke();
        }
    }

    internal static void Reset()
    {
        Drop();
        _failed = 0;
        _hangs = false;
        _state = "not taken";
    }

    // The wall material lets go of the picture first: a destroyed texture leaves it drawing whatever takes its place in
    // the video memory.
    private static void Drop()
    {
        var old = _photo;
        _photo = null;
        if (_hangs) Show(VanceTripKit.Mat("polaroid-picture", Blank, .3f));
        if (_sprite != null) Object.Destroy(_sprite);
        if (old != null) Object.Destroy(old);
        _sprite = null;
    }

#if DEBUG
    internal static bool Is(Texture map) => _photo != null && map.Pointer == _photo.Pointer;

    /// <summary>Takes the picture again and writes it beside the log, for a look at it.</summary>
    internal static string DebugTake()
    {
        Take("console");
        if (_photo == null) return "photo: " + _state;
        string path = System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "vance-nap.png");
        System.IO.File.WriteAllBytes(path, ImageConversion.EncodeToPNG(_photo));
        return "photo: " + _state + ", written to " + path;
    }
#endif
}
