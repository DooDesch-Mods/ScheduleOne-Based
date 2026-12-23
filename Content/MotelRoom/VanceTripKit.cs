using System.Reflection;
using Based.Core;
using Based.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppTMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The building blocks of the Vance world and the tally path: lit and glowing materials, boxes and panels with or without
// colliders, world text, lamps, drawn textures (tally marks, polaroids, wallpaper), the Bob models (GLB files embedded in
// Based.dll, read by MapExpansions' glTF reader), copies of scene objects without their scripts, statues baked from a live
// avatar and a few sounds built from noise. Everything here is local to this peer.
internal static class VanceTripKit
{
    private const string LitShader = "Universal Render Pipeline/Lit";
    private const string ModelPrefix = "Based.Assets.vance-trips.models.";

    private static Shader? _lit;
    private static TMP_FontAsset? _font;
    private static readonly Dictionary<string, Material> Materials = new();
    private static readonly Dictionary<string, Texture2D> Textures = new();
    private static readonly Dictionary<string, GameObject?> Models = new();
    private static readonly Dictionary<string, AudioClip?> Clips = new();
    private static readonly HashSet<string> Warned = new();
    private static GameObject? _templates;
    private static MethodInfo? _glbRead;
    private static bool _glbLooked;

    // A sound or a picture that takes this long to make is worth a line: the frame it is made in stands still.
    private const long SlowMs = 30;

    internal static void WarnOnce(string key, string message)
    {
        if (Warned.Add(key)) Mod.Warn(message);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Materials
    // ---------------------------------------------------------------------------------------------------------------

    private static Shader? Lit()
    {
        if (_lit != null) return _lit;
        _lit = Shader.Find(LitShader);
        if (_lit == null) WarnOnce("lit", "Vance trips: the URP Lit shader was not found; the trip world draws without materials.");
        return _lit;
    }

    /// <summary>A URP Lit material, cached by name for the session.</summary>
    /// <summary>
    /// A loaded game material by its exact name (the motel's wallpaper, carpet and wood use world-space UVs, so they tile on
    /// any box size without stretching), or the fallback with a warning when the game has no such material loaded.
    /// </summary>
    internal static Material GameMat(string gameName, Func<Material> fallback)
    {
        string key = "game:" + gameName;
        if (Materials.TryGetValue(key, out var cached) && cached != null) return cached;
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || material.name != gameName) continue;
            Materials[key] = material;
            return material;
        }
        WarnOnce(key, "Vance trips: the game material '" + gameName + "' is not loaded; a drawn stand-in is used.");
        return fallback();
    }

    internal static Material Mat(string name, Color colour, float smoothness = .1f, Texture2D? map = null, Vector2? tiling = null)
    {
        if (Materials.TryGetValue(name, out var cached) && cached != null) return cached;
        var m = new Material(Lit()) { name = "Based_Trip_" + name };
        m.SetColor("_BaseColor", colour);
        if (map != null)
        {
            m.SetTexture("_BaseMap", map);
            if (tiling.HasValue) m.SetTextureScale("_BaseMap", tiling.Value);
        }
        m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_Metallic", 0f);
        m.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Materials[name] = m;
        return m;
    }

    /// <summary>
    /// A material that glows by itself (emission), so it reads in the dark: the tally marks and the letters on the walls.
    /// With a map its alpha cuts the shape out.
    /// </summary>
    // Light standing in the air: adds its picture's brightness to what is behind it and hides nothing.
    internal static Material Haze(string name, Color colour, float strength, Texture2D map)
    {
        string key = "haze " + name;
        if (Materials.TryGetValue(key, out var cached) && cached != null) return cached;
        var m = new Material(Lit()) { name = "Based_TripHaze_" + name };
        m.SetTexture("_BaseMap", map);
        m.SetColor("_BaseColor", new Color(0f, 0f, 0f, 1f));
        m.SetFloat("_Smoothness", 0f);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 2f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Cull", 0f);
        m.SetFloat("_SpecularHighlights", 0f);
        m.SetFloat("_EnvironmentReflections", 0f);
        m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        m.SetOverrideTag("RenderType", "Transparent");
        m.DisableKeyword("_ALPHATEST_ON");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_EMISSION");
        m.SetTexture("_EmissionMap", map);
        m.SetColor("_EmissionColor", colour * strength);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        m.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Materials[key] = m;
        return m;
    }

    internal static Material Glow(string name, Color colour, float strength, Texture2D? map = null)
    {
        if (Materials.TryGetValue(name, out var cached) && cached != null) return cached;
        var m = new Material(Lit()) { name = "Based_TripGlow_" + name };
        m.SetColor("_BaseColor", colour);
        if (map != null)
        {
            m.SetTexture("_BaseMap", map);
            m.SetFloat("_AlphaClip", 1f);
            m.SetFloat("_Cutoff", .5f);
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetTexture("_EmissionMap", map);
        }
        m.SetFloat("_Smoothness", 0f);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", colour * strength);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        m.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Materials[name] = m;
        return m;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Shapes
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>A box in the parent's space; with a collider it stands like a wall.</summary>
    internal static GameObject Box(Transform parent, string name, Vector3 centre, Vector3 size, Material material, bool collider = true, Quaternion? rotation = null)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        if (!collider) Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = centre;
        go.transform.localRotation = rotation ?? Quaternion.identity;
        go.transform.localScale = size;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    /// <summary>A flat panel whose visible face looks along normal (in the parent's space).</summary>
    // Unity's quad shows its face to a viewer looking along +Z; rotation = LookRotation(-normal) turns the face towards normal.
    internal static GameObject Panel(Transform parent, string name, Vector3 centre, Vector3 normal, Vector2 size, Material material, float roll = 0f)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = centre;
        go.transform.localRotation = Quaternion.LookRotation(-normal, Mathf.Abs(normal.y) > .9f ? Vector3.forward : Vector3.up) * Quaternion.Euler(0f, 0f, roll);
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    /// <summary>World text in the parent's space, facing along normal. Distance-field text draws unlit, so it glows in the dark.</summary>
    internal static TextMeshPro Words(Transform parent, string name, Vector3 centre, Vector3 normal, string text, float size, Color colour, float width = 4f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = centre;
        go.transform.localRotation = Quaternion.LookRotation(-normal, Vector3.up);
        var tmp = go.AddComponent<TextMeshPro>();
        _font ??= TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : Object.FindObjectOfType<TextMeshProUGUI>()?.font;
        if (_font != null) tmp.font = _font;
        else WarnOnce("font", "Vance trips: no TextMeshPro font found; world text may not draw.");
        tmp.text = text;
        tmp.fontSize = size;
        tmp.color = colour;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableWordWrapping = false;
        tmp.rectTransform.sizeDelta = new Vector2(width, size * .2f + .2f);
        return tmp;
    }

    internal static Light Lamp(Transform parent, string name, Vector3 centre, Color colour, float range, float intensity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = centre;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = colour;
        light.range = range;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
        return light;
    }

    /// <summary>
    /// Something to press E on: a trigger box on the interaction layer with the game's prompt. <paramref name="allowed"/>
    /// greys the prompt out while it returns false; <paramref name="message"/> may change per hover.
    /// </summary>
    internal static Il2CppScheduleOne.Interaction.InteractableObject Interact(Transform parent, string name, Vector3 centre, Vector3 size, Func<string> message, Action use, Func<bool>? allowed = null, float range = 3f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = centre;
        int layer = LayerMask.NameToLayer("Door");
        go.layer = layer >= 0 ? layer : 0;
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = size;
        var target = go.AddComponent<Il2CppScheduleOne.Interaction.InteractableObject>();
        target.MaxInteractionRange = range;
        target.SetMessage(message());
        target.onHovered.AddListener((UnityEngine.Events.UnityAction)(() =>
        {
            target.SetMessage(message());
            target.SetInteractableState(allowed == null || allowed() ? Il2CppScheduleOne.Interaction.InteractableObject.EInteractableState.Default : Il2CppScheduleOne.Interaction.InteractableObject.EInteractableState.Invalid);
        }));
        target.onInteractStart.AddListener((UnityEngine.Events.UnityAction)(() =>
        {
            if (allowed != null && !allowed())
            {
                Mod.Log("Vance trips: " + name + " pressed while it is not allowed.");
                return;
            }
            try { use(); }
            catch (Exception error) { Mod.Error("Vance trips: using " + name + " failed: " + error); }
        }));
        return target;
    }

    /// <summary>An invisible trigger-less box collider (a floor or a wall nobody sees).</summary>
    internal static GameObject Blocker(Transform parent, string name, Vector3 centre, Vector3 size, float yaw = 0f)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = centre;
        go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        var box = go.AddComponent<BoxCollider>();
        box.size = size;
        return go;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Textures
    // ---------------------------------------------------------------------------------------------------------------

    internal static Texture2D Tex(string name, int w, int h, Color32[] px, bool mips = true, TextureWrapMode wrap = TextureWrapMode.Clamp)
    {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, mips) { name = "Based_Trip_" + name, wrapMode = wrap, filterMode = FilterMode.Bilinear };
        t.SetPixels32(px);
        t.Apply(mips, false);
        t.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return t;
    }

    private static void Stroke(Color32[] px, int w, int h, float x0, float y0, float x1, float y1, float width, Color32 c, int seed)
    {
        var rng = new System.Random(seed);
        int steps = (int)(Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0)) * 2f) + 1;
        float wobble = (float)rng.NextDouble() * 6f;
        for (int s = 0; s <= steps; s++)
        {
            float t = s / (float)steps;
            float x = Mathf.Lerp(x0, x1, t) + Mathf.Sin(t * 9f + wobble) * .8f;
            float y = Mathf.Lerp(y0, y1, t);
            float r = width * (.75f + .25f * Mathf.Sin(t * 3.1f + wobble));
            for (int dy = -(int)r - 1; dy <= (int)r + 1; dy++)
            for (int dx = -(int)r - 1; dx <= (int)r + 1; dx++)
            {
                int px0 = (int)x + dx, py0 = (int)y + dy;
                if (px0 < 0 || py0 < 0 || px0 >= w || py0 >= h) continue;
                if (dx * dx + dy * dy > r * r) continue;
                px[py0 * w + px0] = c;
            }
        }
    }

    /// <summary>
    /// Tally marks scratched in groups of five (four strokes and one across) on a transparent sheet; the last
    /// <paramref name="other"/> strokes in a second colour. Columns run left to right, rows top to bottom.
    /// </summary>
    internal static Texture2D Tally(string name, int strokes, int other, Color32 main, Color32 second, int columns, int rows, int seed)
    {
        const int cell = 64;
        int w = columns * cell, h = rows * cell;
        var px = new Color32[w * h];
        int groups = (strokes + 4) / 5;
        int drawn = 0;
        for (int g = 0; g < groups && g < columns * rows; g++)
        {
            int cx = g % columns, cy = rows - 1 - g / columns;
            float left = cx * cell + 10, bottom = cy * cell + 8, top = cy * cell + cell - 8;
            int inGroup = Math.Min(5, strokes - g * 5);
            for (int s = 0; s < inGroup; s++)
            {
                var colour = drawn >= strokes - other ? second : main;
                if (s < 4)
                {
                    float x = left + s * 10 + (float)new System.Random(seed + g * 7 + s).NextDouble() * 2f;
                    Stroke(px, w, h, x, bottom, x + 2f, top, 2.2f, colour, seed + g * 13 + s);
                }
                else Stroke(px, w, h, left - 4, bottom + 10, left + 38, top - 10, 2.2f, colour, seed + g * 17);
                drawn++;
            }
        }
        return Tex(name, w, h, px);
    }

    /// <summary>A polaroid: white frame, a dark picture drawn by <paramref name="paint"/> (u, v in 0..1) and a caption strip.</summary>
    internal static Texture2D Polaroid(string name, Func<float, float, Color> paint)
    {
        const int w = 256, h = 304;
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            Color c = new(.93f, .92f, .88f);
            bool photo = x >= 16 && x < w - 16 && y >= 68 && y < h - 16;
            if (photo)
            {
                float u = (x - 16f) / (w - 32f), v = (y - 68f) / (h - 84f);
                c = paint(u, v);
            }
            float grime = Mathf.PerlinNoise(x * .035f, y * .035f) * .08f;
            c = new Color(c.r - grime, c.g - grime, c.b - grime * 1.4f, 1f);
            px[y * w + x] = c;
        }
        return Tex(name, w, h, px);
    }

    /// <summary>A barn under a night sky, for the 1971 polaroid.</summary>
    internal static Color Barn(float u, float v)
    {
        var sky = Color.Lerp(new Color(.16f, .18f, .2f), new Color(.42f, .38f, .3f), 1f - v);
        if (v < .28f) return Color.Lerp(new Color(.22f, .2f, .12f), new Color(.3f, .27f, .16f), Mathf.PerlinNoise(u * 20f, v * 20f));
        float body = Mathf.Abs(u - .5f);
        bool wall = body < .24f && v < .58f;
        bool roof = v >= .58f && v < .58f + (.3f - body * 1.2f) && body < .3f;
        if (wall || roof)
        {
            var red = new Color(.42f, .12f, .08f) * (.8f + .2f * Mathf.PerlinNoise(u * 40f, v * 8f));
            bool door = body < .07f && v < .45f;
            bool cross = Mathf.Abs(Mathf.Abs(u - .5f) - (.45f - v) * .45f) < .012f && door;
            if (door) return cross ? new Color(.8f, .75f, .6f) : new Color(.08f, .05f, .04f);
            return roof ? red * .7f : red;
        }
        return sky;
    }

    /// <summary>A player asleep on a mattress seen from above, for the polaroid Mr. Vance takes.</summary>
    internal static Color Sleeper(float u, float v)
    {
        var mattress = Color.Lerp(new Color(.32f, .3f, .18f), new Color(.2f, .19f, .1f), Mathf.PerlinNoise(u * 9f, v * 9f));
        float stain = Mathf.PerlinNoise(u * 4f + 3f, v * 4f);
        if (stain > .62f) mattress *= .7f;
        float dx = (u - .5f) / .16f, dy = (v - .3f) / .32f;
        bool body = dx * dx + dy * dy < 1f;
        float hx = (u - .5f) / .1f, hy = (v - .72f) / .09f;
        bool head = hx * hx + hy * hy < 1f;
        if (head) return new Color(.62f, .48f, .38f);
        if (body) return new Color(.18f, .22f, .3f);
        bool flash = (u - .5f) * (u - .5f) + (v - .5f) * (v - .5f) < .05f;
        return flash ? mattress * 1.6f : mattress;
    }

    /// <summary>Faded wallpaper with vertical stripes and stains.</summary>
    internal static Texture2D Wallpaper(string name, Color a, Color b, int seed)
    {
        const int s = 128;
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            float stripe = (x / 16) % 2 == 0 ? 0f : 1f;
            var c = Color.Lerp(a, b, stripe * .6f);
            float stain = Mathf.PerlinNoise(x * .05f + seed, y * .03f + seed * 2f);
            c *= .8f + .25f * stain;
            c.a = 1f;
            px[y * s + x] = c;
        }
        return Tex(name, s, s, px, true, TextureWrapMode.Repeat);
    }

    /// <summary>Speckled noise for carpets, concrete and wet floors.</summary>
    internal static Texture2D Speckle(string name, Color a, Color b, float scale, int seed)
    {
        const int s = 128;
        var px = new Color32[s * s];
        var rng = new System.Random(seed);
        for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            float n = Mathf.PerlinNoise(x * scale + seed, y * scale) * .7f + (float)rng.NextDouble() * .3f;
            var c = Color.Lerp(a, b, n);
            c.a = 1f;
            px[y * s + x] = c;
        }
        return Tex(name, s, s, px, true, TextureWrapMode.Repeat);
    }

    /// <summary>
    /// A stained-glass window with a pointed arch: panes of trash-bottle glass in dark lead, a round medallion with a sign
    /// (0 a tooth, 1 a crown, 2 a bottle) in the middle. Outside the arch it is transparent.
    /// </summary>
    internal static Texture2D StainedGlass(string name, Color main, Color second, Color sign, int motif, int seed)
    {
        const int w = 320, h = 864;
        const float half = w / 2f, spring = h - w * .95f, medal = h * .55f, ring = 104f;
        var rng = new System.Random(seed);
        // One pane centre per cell of a loose grid keeps the panes about the same size.
        const int columns = 5, rows = 13;
        var at = new Vector2[columns * rows];
        var tint = new Color[columns * rows];
        for (int i = 0; i < at.Length; i++)
        {
            at[i] = new Vector2((i % columns + .15f + .7f * (float)rng.NextDouble()) * w / columns, (i / columns + .15f + .7f * (float)rng.NextDouble()) * h / rows);
            var c = Color.Lerp(main, second, (float)rng.NextDouble() < .35f ? .85f : (float)rng.NextDouble() * .3f);
            tint[i] = c * (.45f + .55f * (float)rng.NextDouble());
        }
        var lead = new Color(.03f, .03f, .028f);
        var px = new Color32[w * h];
        // How far inside the arch a point lies: straight sides, two arcs that meet in the point above the spring line.
        float Inside(float x, float y)
        {
            float side = Mathf.Min(x, w - x), bottom = y;
            if (y <= spring) return Mathf.Min(side, bottom);
            const float radius = w * 1.05f;
            float centre = x < half ? radius : w - radius;
            return radius - new Vector2(x - centre, y - spring).magnitude;
        }
        // Signed distance into the sign, in pixels around the medallion's middle; above zero is inside.
        float Sign(float x, float y)
        {
            switch (motif)
            {
                case 0:
                {
                    // A molar: a broad crown with a dent, two roots.
                    float dent = 10f - Mathf.Abs(x) * .35f;
                    float body = Mathf.Min(46f - Mathf.Abs(x), Mathf.Min(44f - Mathf.Max(0f, dent) - y, y + 8f));
                    float root = Mathf.Min(17f - Mathf.Abs(Mathf.Abs(x) - 26f + (y + 8f) * -.12f) - Mathf.Max(0f, -y - 8f) * .2f, Mathf.Min(y + 62f, 4f - y));
                    return Mathf.Max(body, root);
                }
                case 1:
                {
                    // A crown: a band and three spikes.
                    float band = Mathf.Min(56f - Mathf.Abs(x), Mathf.Min(-y - 18f + 6f, y + 44f));
                    float saw = Mathf.Abs(Mathf.Repeat(x + 18.6f, 37.3f) - 18.65f) * 2.6f;
                    float spikes = Mathf.Min(56f - Mathf.Abs(x), Mathf.Min((44f - saw - y) * .4f, y + 16f));
                    return Mathf.Max(band, spikes);
                }
                default:
                {
                    // A bottle: body, shoulders, neck.
                    float width = y < 8f ? 27f : y < 32f ? Mathf.Lerp(27f, 10f, (y - 8f) / 24f) : 10f;
                    return Mathf.Min(width - Mathf.Abs(x), Mathf.Min(66f - y, y + 64f));
                }
            }
        }
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float inside = Inside(x + .5f, y + .5f);
            if (inside <= 0f) { px[y * w + x] = new Color32(0, 0, 0, 0); continue; }
            Color c;
            float dx = x - half, dy = y - medal, r = Mathf.Sqrt(dx * dx + dy * dy);
            float grain = .82f + .36f * Mathf.PerlinNoise(x * .045f + seed, y * .03f);
            if (inside < 11f || Mathf.Abs(r - ring) < 5f) c = lead;
            else if (r < ring)
            {
                float into = Sign(dx, dy);
                // Rays of lead behind the sign.
                float turn = Mathf.Repeat(Mathf.Atan2(dy, dx) / (Mathf.PI * 2f) * 12f, 1f);
                bool ray = Mathf.Min(turn, 1f - turn) * r * .52f < 1.8f;
                if (into > 3f) c = sign * grain;
                else if (into > -2.5f || ray) c = lead;
                else c = Color.Lerp(second, main, .25f) * (.35f + .25f * grain);
            }
            else
            {
                float near = float.MaxValue, next = float.MaxValue;
                int pane = 0, cell = Mathf.Clamp(y * rows / h, 0, rows - 1);
                for (int row = Mathf.Max(0, cell - 2); row <= Mathf.Min(rows - 1, cell + 2); row++)
                for (int k = row * columns; k < (row + 1) * columns; k++)
                {
                    float d = (at[k] - new Vector2(x, y)).magnitude;
                    if (d < near) { next = near; near = d; pane = k; }
                    else if (d < next) next = d;
                }
                c = next - near < 4.5f ? lead : tint[pane] * grain;
            }
            c.a = 1f;
            px[y * w + x] = c;
        }
        return Tex(name, w, h, px);
    }

    /// <summary>A wet stain with a ragged edge and drops around it, for Panel on floors and walls.</summary>
    internal static Material Stain(string name, Color colour, int seed)
    {
        var map = Cached("stain-" + seed, () =>
        {
            const int s = 256;
            var px = new Color32[s * s];
            var rng = new System.Random(seed);
            var drops = new Vector3[26];
            for (int i = 0; i < drops.Length; i++)
            {
                float turn = (float)rng.NextDouble() * MathF.PI * 2f, far = .28f + .2f * (float)rng.NextDouble();
                drops[i] = new Vector3(.5f + MathF.Cos(turn) * far, .5f + MathF.Sin(turn) * far, .006f + .024f * (float)rng.NextDouble() * (float)rng.NextDouble());
            }
            for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float u = (x + .5f) / s, v = (y + .5f) / s;
                float dx = u - .5f, dy = v - .5f, r = MathF.Sqrt(dx * dx + dy * dy);
                float edge = .13f + .3f * Mathf.PerlinNoise(seed + u * 3.4f, seed * .7f + v * 3.4f) + .07f * Mathf.PerlinNoise(u * 15f, seed + v * 15f);
                float solid = (edge - r) * 60f;
                foreach (var drop in drops) solid = MathF.Max(solid, (drop.z - MathF.Sqrt((u - drop.x) * (u - drop.x) + (v - drop.y) * (v - drop.y))) * 260f);
                // Dried darker towards the rim.
                float shade = Mix(.45f, 1f, Unit((edge - r) * 9f)) * (.8f + .2f * Mathf.PerlinNoise(u * 24f, v * 24f));
                px[y * s + x] = new Color(shade, shade, shade, Unit(.5f + solid));
            }
            return Tex("stain-" + seed, s, s, px);
        });
        var m = Mat(name + "-" + seed, colour, .82f, map);
        m.SetFloat("_AlphaClip", 1f);
        m.SetFloat("_Cutoff", .5f);
        m.EnableKeyword("_ALPHATEST_ON");
        return m;
    }

    internal static Texture2D Cached(string key, Func<Texture2D> build)
    {
        if (Textures.TryGetValue(key, out var t) && t != null) return t;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        t = build();
        if (clock.ElapsedMilliseconds >= SlowMs) Mod.Log("Vance trips: picture " + key + " painted in " + clock.ElapsedMilliseconds + " ms.");
        Textures[key] = t;
        return t;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Bob models (GLB)
    // ---------------------------------------------------------------------------------------------------------------

    // MapExpansions reads glTF for its own expansions and keeps the reader internal. Based depends on MapExpansions anyway
    // (MelonAdditionalDependencies), so the reader is called by reflection: MapExpansions.World.Glb.GlbReader.Read(byte[], string)
    // returns a result whose Root is an inactive GameObject with URP Lit materials. When the reader is missing or changed,
    // every model call returns null and the callers keep their primitive stand-ins.
    private static MethodInfo? GlbRead()
    {
        if (_glbLooked) return _glbRead;
        _glbLooked = true;
        try
        {
            var type = typeof(MapExpansions.MapExpansionsApi).Assembly.GetType("MapExpansions.World.Glb.GlbReader");
            _glbRead = type?.GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(byte[]), typeof(string) }, null);
            if (_glbRead == null) Mod.Warn("Vance trips: MapExpansions has no GlbReader.Read(byte[], string); the Bob models are left out and stand-ins take their place.");
            else Mod.Log("Vance trips: the Bob models are read through MapExpansions' glTF reader.");
        }
        catch (Exception error)
        {
            Mod.Warn("Vance trips: MapExpansions' glTF reader could not be looked up; stand-ins take the models' place: " + error.Message);
            _glbRead = null;
        }
        return _glbRead;
    }

    private static GameObject? Template(string file)
    {
        if (Models.TryGetValue(file, out var cached)) return cached;
        var root = ReadGlb(ModelPrefix + file + ".glb", file);
        if (root != null)
        {
            _templates ??= NewTemplates();
            root.transform.SetParent(_templates.transform, false);
            root.name = "Model " + file;
        }
        Models[file] = root;
        return root;
    }

    /// <summary>Reads an embedded GLB; the root is inactive and has one child per node. Null (logged) when it cannot be read.</summary>
    internal static GameObject? ReadGlb(string resource, string file)
    {
        GameObject? root = null;
        try
        {
            var read = GlbRead();
            if (read != null)
            {
                using var stream = typeof(VanceTripKit).Assembly.GetManifestResourceStream(resource);
                if (stream == null) Mod.Warn("Vance trips: the model " + file + ".glb is not embedded.");
                else
                {
                    using var buffer = new System.IO.MemoryStream();
                    stream.CopyTo(buffer);
                    var result = read.Invoke(null, new object[] { buffer.ToArray(), file });
                    root = result?.GetType().GetField("Root")?.GetValue(result) as GameObject;
                    if (root == null) Mod.Warn("Vance trips: the model " + file + " did not read; see the MapExpansions log above.");
                    else
                    {
                        int triangles = (int)(result!.GetType().GetField("Triangles")?.GetValue(result) ?? 0);
                        Mod.Log("Vance trips: model " + file + " read, " + triangles + " triangles.");
                    }
                }
            }
        }
        catch (Exception error)
        {
            Mod.Warn("Vance trips: the model " + file + " could not be read: " + (error.InnerException ?? error).Message);
            root = null;
        }
        return root;
    }

    private static GameObject NewTemplates()
    {
        var t = new GameObject("Based_TripTemplates");
        t.SetActive(false);
        Object.DontDestroyOnLoad(t);
        return t;
    }

    /// <summary>
    /// A copy of a Bob model (file name without .glb) under parent, or null when it is not available. A named part of the
    /// model alone when <paramref name="only"/> is set (e.g. "pew" of the chapel set).
    /// </summary>
    internal static GameObject? Model(string file, Transform parent, Vector3 position, Quaternion rotation, float scale = 1f, string? only = null)
    {
        var template = Template(file);
        if (template == null) return null;
        var copy = Object.Instantiate(template);
        copy.name = "Based_Trip_" + file + (only != null ? "_" + only : "");
        copy.transform.SetParent(parent, false);
        copy.transform.localPosition = position;
        copy.transform.localRotation = rotation;
        copy.transform.localScale = Vector3.one * scale;
        if (only != null)
        {
            int kept = 0;
            foreach (var t in copy.GetComponentsInChildren<Transform>(true))
            {
                if (t == copy.transform || t.GetComponent<MeshRenderer>() == null) continue;
                if (t.name.StartsWith(only, StringComparison.Ordinal)) kept++;
                else t.gameObject.SetActive(false);
            }
            if (kept == 0) WarnOnce("part " + file + only, "Vance trips: the model " + file + " has no part named " + only + ".");
        }
        copy.SetActive(true);
        return copy;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Copies of scene objects and baked statues
    // ---------------------------------------------------------------------------------------------------------------

    // Renderer.SetStaticBatchInfo is internal in Unity; reached by reflection so a copy can draw the same submesh range of
    // a combined (static batch) mesh as the renderer it copies.
    private static System.Reflection.MethodInfo? _setStaticBatch;
    private static bool _setStaticBatchLooked;

    private static System.Reflection.MethodInfo? SetStaticBatch()
    {
        if (_setStaticBatchLooked) return _setStaticBatch;
        _setStaticBatchLooked = true;
        _setStaticBatch = typeof(Renderer).GetMethod("SetStaticBatchInfo", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        if (_setStaticBatch == null) Mod.Warn("Vance trips: Renderer.SetStaticBatchInfo was not found; statically batched meshes cannot be copied.");
        return _setStaticBatch;
    }

    // The materials made for copies of statically batched pieces, by the copy they belong to.
    private static readonly List<(GameObject Root, List<Material> Materials)> CopyMaterials = new();

    // Unity merges neighbouring draws of one combined mesh and material and gives them one batch root's transform, so a second
    // copy of a piece would lose parts to the first one's place. A copy with materials of its own is never merged with another.
    private static Material[] OwnMaterials(Il2CppReferenceArray<Material> shared, Dictionary<IntPtr, Material> own)
    {
        var result = new Material[shared.Length];
        for (int i = 0; i < result.Length; i++)
        {
            var original = shared[i];
            if (original == null) continue;
            if (!own.TryGetValue(original.Pointer, out var copy))
                own[original.Pointer] = copy = new Material(original) { name = original.name };
            result[i] = copy;
        }
        return result;
    }

    /// <summary>Destroys the materials of copies that are gone.</summary>
    internal static void SweepCopyMaterials()
    {
        for (int i = CopyMaterials.Count - 1; i >= 0; i--)
        {
            if (CopyMaterials[i].Root != null) continue;
            foreach (var material in CopyMaterials[i].Materials)
                if (material != null) Object.Destroy(material);
            CopyMaterials.RemoveAt(i);
        }
    }

    private static Bounds TransformBounds(Matrix4x4 m, Bounds b)
    {
        var result = new Bounds(m.MultiplyPoint3x4(b.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            result.Encapsulate(m.MultiplyPoint3x4(corner));
        }
        return result;
    }

    /// <summary>
    /// Copies the drawn meshes below a scene object (no scripts, no network objects) under parent, keeping their positions
    /// relative to the source's root; with colliders the solid ones are copied too. Lower levels of detail are skipped.
    /// Returns the copy's root, or null when nothing drawable was found.
    /// </summary>
    /// <param name="detailAt">Optional world point (xz) and radius: everything around it is copied at its highest detail and
    /// with all its small parts, even when the rest is copied coarse (the place the player is meant to look at).</param>
    private static bool Near((Vector3 Centre, float Radius)? area, Vector3 point)
    {
        if (area == null) return false;
        float dx = point.x - area.Value.Centre.x, dz = point.z - area.Value.Centre.z;
        return dx * dx + dz * dz <= area.Value.Radius * area.Value.Radius;
    }

    /// <summary>The renderers of a scene object that belong to a level of detail other than the one wanted.</summary>
    internal static HashSet<IntPtr> LowerDetail(GameObject source, bool lowestDetail = false, (Vector3 Centre, float Radius)? detailAt = null)
    {
        var lower = new HashSet<IntPtr>();
        // Some groups list one renderer in several levels; it belongs to the wanted level as long as that one names it.
        var kept = new HashSet<IntPtr>();
        foreach (var group in source.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = group.GetLODs();
            bool detailed = Near(detailAt, group.transform.position);
            int keep = lowestDetail && !detailed ? lods.Length - 1 : 0;
            for (int i = 0; i < lods.Length; i++)
                foreach (var r in lods[i].renderers)
                    if (r != null) (i == keep ? kept : lower).Add(r.Pointer);
        }
        lower.ExceptWith(kept);
        return lower;
    }

    /// <summary>
    /// Whether a copy draws this renderer. With inactive parts allowed, the stand-ins a switched-off interior carries (far
    /// impostors, sample blocks, loose lower levels of detail) have no group that marks them, so they go by their names.
    /// </summary>
    internal static bool Drawn(MeshRenderer? renderer, HashSet<IntPtr> lower, bool inactive, Func<string, bool>? skip)
    {
        if (renderer == null || !renderer.enabled || lower.Contains(renderer.Pointer)) return false;
        string name = renderer.name;
        if (skip != null && skip(name)) return false;
        if (!inactive) return true;
        return name != "Impostor" && name != "Sample" && name != "LOD1" && name != "LOD2" && !name.EndsWith("_LOD1", StringComparison.Ordinal) && !name.EndsWith("_LOD2", StringComparison.Ordinal);
    }

    internal static GameObject? CopyVisual(GameObject source, Transform parent, string name, bool colliders, float minSize = 0f, bool lowestDetail = false, (Vector3 Centre, float Radius)? detailAt = null, bool inactive = false, Func<string, bool>? skip = null)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        var inverse = source.transform.worldToLocalMatrix;
        var lower = LowerDetail(source, lowestDetail, detailAt);
        int copied = 0, batched = 0, unreadable = 0;
        // One transform per batch root (null = world space) that maps the combined mesh's vertices into the copy.
        var batchSpaces = new Dictionary<IntPtr, Transform>();
        var ownMaterials = new Dictionary<IntPtr, Material>();
        foreach (var renderer in source.GetComponentsInChildren<MeshRenderer>(inactive))
        {
            if (!Drawn(renderer, lower, inactive, skip)) continue;
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            if (minSize > 0f && !Near(detailAt, renderer.bounds.center))
            {
                var size = renderer.bounds.size;
                if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < minSize) continue;
            }
            if (renderer.isPartOfStaticBatch)
            {
                // A statically batched renderer points at the scene's combined mesh, its vertices already in world space
                // (or in the batch root's), and draws the submesh range from subMeshStartIndex. The copy draws the same
                // range through its own batch root placed in the copy's space.
                var setBatch = SetStaticBatch();
                if (setBatch == null) { unreadable++; continue; }
                var originalRoot = renderer.staticBatchRootTransform;
                var key = originalRoot != null ? originalRoot.Pointer : IntPtr.Zero;
                if (!batchSpaces.TryGetValue(key, out var space))
                {
                    var holder = new GameObject("Batch space").transform;
                    holder.SetParent(root.transform, false);
                    var sm = inverse * (originalRoot != null ? originalRoot.localToWorldMatrix : Matrix4x4.identity);
                    holder.localPosition = sm.GetColumn(3);
                    holder.localRotation = sm.rotation;
                    holder.localScale = sm.lossyScale;
                    batchSpaces[key] = space = holder;
                }
                var batchedPart = new GameObject(renderer.name);
                batchedPart.transform.SetParent(space, false);
                batchedPart.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var batchedCopy = batchedPart.AddComponent<MeshRenderer>();
                batchedCopy.sharedMaterials = OwnMaterials(renderer.sharedMaterials, ownMaterials);
                batchedCopy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                try
                {
                    setBatch.Invoke(batchedCopy, new object[] { renderer.subMeshStartIndex, renderer.sharedMaterials.Length });
                    batchedCopy.staticBatchRootTransform = space;
                    batchedCopy.bounds = TransformBounds(root.transform.localToWorldMatrix * inverse, renderer.bounds);
                }
                catch (Exception error)
                {
                    Object.Destroy(batchedPart);
                    unreadable++;
                    WarnOnce("static-batch", "Vance trips: a statically batched mesh could not be copied: " + error.Message);
                    continue;
                }
                batched++;
                copied++;
                continue;
            }
            var part = new GameObject(renderer.name);
            part.transform.SetParent(root.transform, false);
            var m = inverse * renderer.transform.localToWorldMatrix;
            part.transform.localPosition = m.GetColumn(3);
            part.transform.localRotation = m.rotation;
            part.transform.localScale = m.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var copy = part.AddComponent<MeshRenderer>();
            copy.sharedMaterials = renderer.sharedMaterials;
            copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            copied++;
        }
        if (ownMaterials.Count > 0) CopyMaterials.Add((root, ownMaterials.Values.ToList()));
        int solid = 0;
        if (colliders)
        {
            foreach (var collider in source.GetComponentsInChildren<Collider>(false))
            {
                if (collider == null || collider.isTrigger || !collider.enabled) continue;
                var part = new GameObject(collider.name + " (solid)");
                part.transform.SetParent(root.transform, false);
                var m = inverse * collider.transform.localToWorldMatrix;
                part.transform.localPosition = m.GetColumn(3);
                part.transform.localRotation = m.rotation;
                part.transform.localScale = m.lossyScale;
                if (collider.TryCast<BoxCollider>() is { } box)
                {
                    var b = part.AddComponent<BoxCollider>();
                    b.center = box.center;
                    b.size = box.size;
                }
                else if (collider.TryCast<MeshCollider>() is { } mesh && mesh.sharedMesh != null)
                    part.AddComponent<MeshCollider>().sharedMesh = mesh.sharedMesh;
                else
                {
                    Object.Destroy(part);
                    continue;
                }
                solid++;
            }
        }
        if (copied == 0)
        {
            Object.Destroy(root);
            Mod.Warn("Vance trips: " + source.name + " has nothing drawable to copy for " + name + ".");
            return null;
        }
        Mod.Log("Vance trips: copied " + copied + " meshes (" + batched + " drawn from static batches)" + (colliders ? " and " + solid + " colliders" : "") + " of " + source.name + " as " + name + ".");
        if (unreadable > 0) Mod.Warn("Vance trips: " + unreadable + " statically batched meshes of " + source.name + " could not be copied and stay out of " + name + ".");
        return root;
    }

    /// <summary>
    /// A copy of one drawn mesh that can be moved on its own, at the same place in the world, under a parent that is not turned
    /// or scaled yet. Null when the mesh cannot be read.
    /// </summary>
    internal static Transform? CopyOne(MeshRenderer renderer, Transform parent)
    {
        var filter = renderer.GetComponent<MeshFilter>();
        if (filter == null || filter.sharedMesh == null) return null;
        var root = new GameObject(renderer.name).transform;
        root.SetParent(parent, false);
        void Stand(Matrix4x4 m)
        {
            root.position = m.GetColumn(3);
            root.rotation = m.rotation;
            root.localScale = m.lossyScale;
        }
        var part = root.gameObject;
        if (!renderer.isPartOfStaticBatch)
        {
            Stand(renderer.transform.localToWorldMatrix);
            part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var plain = part.AddComponent<MeshRenderer>();
            plain.sharedMaterials = renderer.sharedMaterials;
            plain.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return root;
        }
        // The vertices of a static batch lie in its root's space; the copy is its own batch root, so it carries them along.
        var setBatch = SetStaticBatch();
        if (setBatch == null) { Object.Destroy(part); return null; }
        var batchRoot = renderer.staticBatchRootTransform;
        Stand(batchRoot != null ? batchRoot.localToWorldMatrix : Matrix4x4.identity);
        part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
        var copy = part.AddComponent<MeshRenderer>();
        var own = new Dictionary<IntPtr, Material>();
        copy.sharedMaterials = OwnMaterials(renderer.sharedMaterials, own);
        if (own.Count > 0) CopyMaterials.Add((part, own.Values.ToList()));
        copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        try
        {
            setBatch.Invoke(copy, new object[] { renderer.subMeshStartIndex, renderer.sharedMaterials.Length });
            copy.staticBatchRootTransform = root;
            copy.localBounds = TransformBounds(root.worldToLocalMatrix, renderer.bounds);
        }
        catch (Exception error)
        {
            Object.Destroy(part);
            WarnOnce("static-batch-one", "Vance trips: a statically batched mesh could not be copied: " + error.Message);
            return null;
        }
        return root;
    }

    /// <summary>
    /// True when the avatar stands upright: eyes well above the feet and not far ahead of them. A statue keeps its pose, so
    /// a seated or bent avatar would sit up out of a bed.
    /// </summary>
    internal static bool StandsUpright(Il2CppScheduleOne.AvatarFramework.Avatar avatar)
    {
        try
        {
            var eyes = avatar.Eyes;
            if (eyes == null || eyes.LeftEye == null || eyes.RightEye == null) return true;
            var basis = avatar.transform;
            var head = (eyes.LeftEye.transform.position + eyes.RightEye.transform.position) * .5f - basis.position;
            float up = Vector3.Dot(head, basis.up);
            float ahead = Mathf.Abs(Vector3.Dot(head, basis.forward));
            return up > 1.25f && ahead < .3f;
        }
        catch (Exception e)
        {
            WarnOnce("upright-" + e.GetType().Name, "Vance trips: an avatar's pose could not be read (" + e.GetType().Name + "); it counts as upright.");
            return true;
        }
    }

    // The bone of a Mixamo skeleton by its plain name ("mixamorig:Hips" is "Hips"); null when the avatar has none.
    internal static Transform? Bone(Il2CppScheduleOne.AvatarFramework.Avatar avatar, string bone)
    {
        foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
            if (t.name == bone || t.name.EndsWith(":" + bone, StringComparison.Ordinal)) return t;
        return null;
    }

    // The hip bone's own forward axis points out of the belly in every pose of the game's skeleton. The eyes do not tell: their
    // pivots sit in the middle of the head.
    private static bool FaceLooksBack(Il2CppScheduleOne.AvatarFramework.Avatar avatar, Transform basis, string name)
    {
        var hips = Bone(avatar, "Hips");
        if (hips == null)
        {
            WarnOnce("statue-hips", "Vance trips: an avatar has no hip bone to find its front by; statues keep the avatar's own facing.");
            return false;
        }
        float along = Vector3.Dot(hips.forward, basis.forward);
        if (along < 0f) Mod.Log("Vance trips: the body of statue '" + name + "' (" + avatar.name + ") looks against its avatar's forward (" + along.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ") and is turned round.");
        return along < 0f;
    }

    /// <summary>
    /// How a statue holds its body: as the NPC stands right now, straight with the arms at the sides, the same with the eyes
    /// shut, seated, curled up, or straight with the eyes open to the game's default and the pupils wide.
    /// </summary>
    /// Raise, Strike and Cheer are a worker's: the hammer over the shoulder, at the end of the blow, and both arms up.
    internal enum Pose { Live, Straight, Asleep, Seated, Curled, Drunk, Raise, Strike, Cheer }

    // Bends the live skeleton into a pose for the moment of the bake and tells what each bone was. The bones are aimed from
    // joint to joint, parents first, so it works from any animation frame.
    internal static List<(Transform Bone, Quaternion Was)> Bend(Il2CppScheduleOne.AvatarFramework.Avatar avatar, Pose pose)
    {
        var was = new List<(Transform Bone, Quaternion Was)>();
        bool asleep = pose is Pose.Asleep or Pose.Curled;
        // A lid hangs on a pivot that is unturned when the eye is shut. The game first opens the eyes when it shows the NPC,
        // so one that was never near the player still has them shut.
        foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
        {
            bool top = t.name == "LidTop";
            if (!top && t.name != "LidBottom") continue;
            bool shut = Quaternion.Angle(t.localRotation, Quaternion.identity) < 1f;
            // Half a blink would be baked into eyes whose lids are moved later.
            if (shut == asleep && pose != Pose.Drunk) continue;
            was.Add((t, t.localRotation));
            // Open as far as the game's default eye: half for the top lid, .4 for the bottom one, of 90 degrees.
            t.localRotation = asleep ? Quaternion.identity : Quaternion.Euler(top ? -45f : 36f, 0f, 0f);
        }
        if (pose == Pose.Live) return was;
        var bones = new Dictionary<string, Transform>();
        foreach (var t in avatar.GetComponentsInChildren<Transform>(true))
        {
            int colon = t.name.LastIndexOf(':');
            string bone = colon >= 0 ? t.name[(colon + 1)..] : t.name;
            if (!bones.ContainsKey(bone)) bones[bone] = t;
        }
        var up = avatar.transform.up;
        var ahead = avatar.transform.forward;
        var right = avatar.transform.right;
        void Turn(Transform bone, Quaternion by)
        {
            was.Add((bone, bone.localRotation));
            bone.rotation = by * bone.rotation;
        }
        void Aim(string from, string to, Vector3 direction)
        {
            if (!bones.TryGetValue(from, out var a) || !bones.TryGetValue(to, out var b))
            {
                WarnOnce("bend-" + from, "Vance trips: an avatar has no bone " + (bones.ContainsKey(from) ? to : from) + "; its statue keeps that part of the live pose.");
                return;
            }
            var along = b.position - a.position;
            if (along.sqrMagnitude > 1e-8f) Turn(a, Quaternion.FromToRotation(along, direction));
        }
        // Turns a bone about the body's axis until the line between two joints lies square to the way the avatar faces.
        void Square(string bone, string left, string rightJoint)
        {
            if (!bones.TryGetValue(bone, out var turned) || !bones.TryGetValue(left, out var l) || !bones.TryGetValue(rightJoint, out var r)) return;
            var across = Vector3.ProjectOnPlane(r.position - l.position, up);
            if (across.sqrMagnitude > 1e-8f) Turn(turned, Quaternion.AngleAxis(Vector3.SignedAngle(across, right, up), up));
        }
        Square("Hips", "LeftUpLeg", "RightUpLeg");
        // The back bends into the blow and away from it.
        var back = pose == Pose.Strike ? up + ahead * .55f : pose == Pose.Raise ? up - ahead * .15f : up;
        Aim("Hips", "Spine", up);
        Aim("Spine", "Spine1", back);
        Aim("Spine1", "Spine2", back);
        Aim("Spine2", "Neck", back);
        Square("Spine2", "LeftArm", "RightArm");
        Aim("Neck", "Head", up);
        foreach (int side in new[] { -1, 1 })
        {
            string s = side < 0 ? "Left" : "Right";
            var outward = right * side;
            if (pose == Pose.Seated)
            {
                Aim(s + "UpLeg", s + "Leg", ahead + outward * .08f);
                Aim(s + "Leg", s + "Foot", -up);
                Aim(s + "Arm", s + "ForeArm", -up + ahead * .25f);
                Aim(s + "ForeArm", s + "Hand", ahead - outward * .3f - up * .15f);
            }
            else if (pose == Pose.Curled)
            {
                // For someone who lies on the side: knees drawn up, one more than the other, the hands before the face.
                Aim(s + "UpLeg", s + "Leg", ahead * (side < 0 ? .75f : 1f) - up * .7f);
                Aim(s + "Leg", s + "Foot", -ahead * .75f - up * .65f);
                Aim(s + "Arm", s + "ForeArm", ahead * .8f - up * .55f);
                Aim(s + "ForeArm", s + "Hand", up + ahead * (side < 0 ? .1f : .35f) - outward * .25f);
            }
            else if (pose is Pose.Raise or Pose.Strike or Pose.Cheer)
            {
                Aim(s + "UpLeg", s + "Leg", -up + outward * .22f + ahead * .12f * side);
                Aim(s + "Leg", s + "Foot", -up + outward * .05f);
                bool hits = side > 0 && pose != Pose.Cheer;
                if (pose == Pose.Cheer)
                {
                    Aim(s + "Arm", s + "ForeArm", up + outward * .7f);
                    Aim(s + "ForeArm", s + "Hand", up + outward * .15f);
                }
                else if (pose == Pose.Raise)
                {
                    Aim(s + "Arm", s + "ForeArm", hits ? up * .9f + outward * .45f : ahead * .7f - up * .5f + outward * .3f);
                    Aim(s + "ForeArm", s + "Hand", hits ? up * .75f - ahead * .6f : ahead * .8f + up * .3f);
                }
                else
                {
                    Aim(s + "Arm", s + "ForeArm", hits ? ahead - up * .25f : outward * .6f - up * .7f - ahead * .3f);
                    Aim(s + "ForeArm", s + "Hand", hits ? ahead - up * .45f : -up + outward * .2f);
                }
            }
            else
            {
                Aim(s + "UpLeg", s + "Leg", -up + outward * .03f);
                Aim(s + "Leg", s + "Foot", -up);
                Aim(s + "Arm", s + "ForeArm", -up + outward * .12f);
                Aim(s + "ForeArm", s + "Hand", -up + ahead * .08f);
            }
        }
        // The head last: upright, and turned to someone it comes back to the front.
        if (bones.TryGetValue("Head", out var head))
        {
            Turn(head, Quaternion.FromToRotation(head.up, up));
            Turn(head, Quaternion.AngleAxis(Vector3.SignedAngle(Vector3.ProjectOnPlane(head.forward, up), ahead, up), up));
        }
        return was;
    }

    /// <summary>
    /// A statue of a live avatar: skinned parts are baked, plain parts copied, lower levels of detail left out. The statue's
    /// root sits at the avatar's feet with the avatar's facing. Null when nothing could be baked.
    /// </summary>
    /// <param name="faceOnly">Only the head and neck with the eyes, without hair, hats and clothes, for a figure in a robe and
    /// hood; the root then sits at the base of the neck.</param>
    internal static GameObject? Statue(Il2CppScheduleOne.AvatarFramework.Avatar? avatar, Transform parent, string name, Pose pose = Pose.Live, bool faceOnly = false)
    {
        if (avatar == null) return null;
        VanceTripGags.OwnHeadForNow(avatar);
        var bent = Bend(avatar, pose);
        var wide = new List<(SkinnedMeshRenderer Pupil, float Was)>();
        if (pose == Pose.Drunk)
            foreach (var pupil in avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (pupil.name != "Pupil" || pupil.sharedMesh == null || pupil.sharedMesh.blendShapeCount == 0) continue;
                wide.Add((pupil, pupil.GetBlendShapeWeight(0)));
                pupil.SetBlendShapeWeight(0, 100f);
            }
        try { return Bake(avatar, parent, name, faceOnly, pose is Pose.Asleep or Pose.Curled); }
        finally
        {
            for (int i = bent.Count - 1; i >= 0; i--) bent[i].Bone.localRotation = bent[i].Was;
            foreach (var (pupil, was) in wide) pupil.SetBlendShapeWeight(0, was);
        }
    }

    /// <summary>Where the right hand of the last statue is, seen from its root.</summary>
    internal static (Vector3 At, bool Known)? LastHand { get; private set; }

    private static GameObject? Bake(Il2CppScheduleOne.AvatarFramework.Avatar avatar, Transform parent, string name, bool faceOnly, bool asleep)
    {
        var neck = faceOnly ? Bone(avatar, "Neck") : null;
        if (faceOnly && neck == null)
        {
            WarnOnce("statue-neck", "Vance trips: an avatar has no neck bone; its robed figure stays without a face.");
            return null;
        }
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        var basis = avatar.transform;
        // The statue's +z is made the side the face is on.
        bool faceBack = FaceLooksBack(avatar, basis, name);
        var inverse = Matrix4x4.TRS(neck != null ? neck.position : basis.position, basis.rotation * Quaternion.Euler(0f, faceBack ? 180f : 0f, 0f), Vector3.one).inverse;
        var fist = Bone(avatar, "RightHand");
        LastHand = fist != null ? (inverse.MultiplyPoint3x4(fist.position), true) : null;
        var lower = LowerDetail(avatar.gameObject);
        // A far NPC shows only its impostor, a coarse stand-in mesh; baked, it is a blob. It never goes into a statue.
        foreach (var impostor in avatar.GetComponentsInChildren<Il2CppScheduleOne.Avatar.Impostors.AvatarImpostor>(true))
            foreach (var r in impostor.GetComponentsInChildren<Renderer>(true))
                if (r != null) lower.Add(r.Pointer);
        int used = 0;
        var left = new List<string>();
        foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || lower.Contains(renderer.Pointer)) continue;
            // Only what the NPC would show: helper meshes with their renderer switched off (the hip's collider capsule) and
            // clothing slots that are not worn stay out.
            if (!renderer.enabled && !MotelVanceModel.IsOwn(renderer) || !ShownByAvatar(renderer.transform, basis))
            {
                left.Add(renderer.name);
                continue;
            }
            // The pupil stands in front of the shut lids.
            if (asleep && renderer.name == "Pupil") continue;
            // The light cone of an eye that glows.
            if (renderer.name == "Beam Geometry") continue;
            bool cutHead = false;
            if (faceOnly)
            {
                // The body mesh holds head and trunk in one; everything else a face needs hangs below the eyes.
                cutHead = renderer.name.StartsWith("Body_", StringComparison.Ordinal);
                if (!cutHead && renderer.name != "Face" && !Below(renderer.transform, "Eyes", basis)) continue;
            }
            Mesh? mesh;
            if (renderer.TryCast<SkinnedMeshRenderer>() is { } skinned)
            {
                if (skinned.sharedMesh == null) continue;
                mesh = new Mesh { name = "Based_TripBaked_" + skinned.name };
                // With useScale the vertices are relative to the scaled transform, so the copy needs that scale again.
                skinned.BakeMesh(mesh, true);
                if (cutHead) KeepAbove(mesh, inverse * renderer.transform.localToWorldMatrix, .03f);
            }
            else if (renderer.TryCast<MeshRenderer>() != null)
            {
                mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
            }
            else continue;
            // A lid keeps the name of its pivot, so it can be told from the eyeball and turned.
            string pivot = renderer.transform.parent != null ? renderer.transform.parent.name : "";
            var part = new GameObject(pivot is "LidTop" or "LidBottom" ? pivot : renderer.name);
            part.transform.SetParent(root.transform, false);
            var m = inverse * renderer.transform.localToWorldMatrix;
            part.transform.localPosition = m.GetColumn(3);
            part.transform.localRotation = m.rotation;
            part.transform.localScale = m.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var copy = part.AddComponent<MeshRenderer>();
            // Shut lids and the eyeball are equally large, so the white would show through; asleep the ball wears the lid's skin.
            var look = asleep && renderer.name == "Eye" ? LidOf(renderer.transform) ?? renderer : renderer;
            copy.sharedMaterials = look.sharedMaterials;
            var block = new MaterialPropertyBlock();
            look.GetPropertyBlock(block);
            copy.SetPropertyBlock(block);
            copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            used++;
        }
        if (used == 0)
        {
            Object.Destroy(root);
            Mod.Warn("Vance trips: the avatar " + avatar.name + " shows no parts to bake for " + name + " (left out: " + string.Join(", ", left) + ").");
            return null;
        }
        Mod.Log("Vance trips: statue '" + name + "' has " + used + " parts, " + left.Count + " hidden ones left out" + (left.Count > 0 ? " (" + string.Join(", ", left) + ")" : "") + ".");
        return root;
    }

    // The top lid's renderer of the eye an eyeball belongs to.
    private static Renderer? LidOf(Transform eyeball)
    {
        for (var t = eyeball.parent; t != null && t.name != "Eyes"; t = t.parent)
            foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true))
                if (r.transform.parent != null && r.transform.parent.name == "LidTop") return r;
        WarnOnce("statue-lid", "Vance trips: an eyeball has no lid beside it; a sleeper keeps its eyes open.");
        return null;
    }

    private static bool Below(Transform part, string ancestor, Transform top)
    {
        for (var t = part; t != null && t != top; t = t.parent)
            if (t.name == ancestor) return true;
        return false;
    }

    // Drops the triangles of a baked mesh that reach below a height of the statue.
    private static void KeepAbove(Mesh mesh, Matrix4x4 toStatue, float height)
    {
        Vector3[] vertices = mesh.vertices;
        var above = new bool[vertices.Length];
        for (int i = 0; i < above.Length; i++) above[i] = toStatue.MultiplyPoint3x4(vertices[i]).y > height;
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] triangles = mesh.GetTriangles(s);
            var kept = new List<int>(triangles.Length / 4);
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                if (!above[triangles[i]] || !above[triangles[i + 1]] || !above[triangles[i + 2]]) continue;
                kept.Add(triangles[i]);
                kept.Add(triangles[i + 1]);
                kept.Add(triangles[i + 2]);
            }
            mesh.SetTriangles(new Il2CppStructArray<int>(kept.ToArray()), s);
        }
        mesh.RecalculateBounds();
    }

    // True when nothing between the part and its avatar is switched off, the avatar's body container aside: the game turns
    // that whole container off for an NPC far from the camera, and its parts still hold the pose.
    private static bool ShownByAvatar(Transform part, Transform avatar)
    {
        for (var t = part; t != null && t != avatar; t = t.parent)
            if (!t.gameObject.activeSelf && t.parent != avatar) return false;
        return true;
    }

    /// <summary>
    /// One part of a sheet model (like 31_trip_props, whose parts stand side by side): the parts named with the prefix,
    /// shifted so their footprint centre sits on position. Null when the model or the part is missing.
    /// </summary>
    /// <param name="ownDepth">Keeps the depth the part was drawn at instead of centring it, for parts fitted to a body.</param>
    internal static GameObject? Part(string file, string prefix, Transform parent, Vector3 position, Quaternion rotation, float scale = 1f, bool ownDepth = false)
    {
        var model = Model(file, parent, position, rotation, scale, prefix);
        if (model == null) return null;
        var bounds = new Bounds();
        bool any = false;
        foreach (var r in model.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }
        if (!any)
        {
            Object.Destroy(model);
            return null;
        }
        var local = model.transform.InverseTransformPoint(bounds.center);
        model.transform.localPosition -= rotation * new Vector3(local.x * scale, 0f, ownDepth ? 0f : local.z * scale);
        return model;
    }

    /// <summary>Gives every renderer of the model whose name starts with prefix the material (a glow, a game material).</summary>
    internal static void Paint(GameObject? model, string prefix, Material material)
    {
        if (model == null) return;
        foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
            if (r.name.StartsWith(prefix, StringComparison.Ordinal)) r.sharedMaterial = material;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Sounds
    // ---------------------------------------------------------------------------------------------------------------

    internal static AudioClip? Clip(string name)
    {
        if (Clips.TryGetValue(name, out var cached)) return cached;
        AudioClip? clip = null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { clip = name switch { "click" => Click(), "snore" => Snore(), "mumble" => Mumble(), "chew" => Chew(), "stomp" => Stomp(), "musicbox" => MusicBox(), "birthday" => Birthday(), "clap" => Clap(), "choir" => Choir(), _ => GameSound.Find(name) }; }
        catch (Exception error) { Mod.Warn("Vance trips: the sound " + name + " could not be built: " + error.Message); }
        if (clip == null) WarnOnce("clip " + name, "Vance trips: no sound named " + name + ".");
        if (clock.ElapsedMilliseconds >= SlowMs) Mod.Log("Vance trips: sound " + name + " ready in " + clock.ElapsedMilliseconds + " ms.");
        Clips[name] = clip;
        return clip;
    }

    private static AudioClip Make(string name, float[] data, int rate)
    {
        var clip = AudioClip.Create("Based_Trip_" + name, data.Length, 1, rate, false);
        clip.SetData(new Il2CppStructArray<float>(data), 0);
        clip.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return clip;
    }

    // Sounds and stains run millions of steps in one frame. UnityEngine.Mathf is a call into the game from here, so these
    // loops use System math; PerlinNoise has no managed twin and stays.
    private static float Unit(float value) => Math.Clamp(value, 0f, 1f);

    private static float Mix(float from, float to, float t) => from + (to - from) * Unit(t);

    // A camera shutter: a sharp tick, a whine of the flash charging, a second tick.
    private static AudioClip Click()
    {
        const int rate = 22050;
        var data = new float[(int)(rate * .7f)];
        var rng = new System.Random(7);
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)rate;
            float tick = MathF.Exp(-t * 300f) + (t > .09f ? MathF.Exp(-(t - .09f) * 260f) * .7f : 0f);
            float whine = t > .12f ? MathF.Sin(t * MathF.PI * 2f * (2400f + t * 3000f)) * .12f * MathF.Exp(-(t - .12f) * 5f) : 0f;
            data[i] = (float)(rng.NextDouble() * 2 - 1) * tick * .8f + whine;
        }
        return Make("click", data, rate);
    }

    // A slow snore: a rasping inhale and a soft whistle out, about four seconds, looped by the caller.
    private static AudioClip Snore()
    {
        const int rate = 22050;
        var data = new float[rate * 4];
        var rng = new System.Random(11);
        float low = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)rate;
            float inhale = t < 1.6f ? MathF.Sin(t / 1.6f * MathF.PI) : 0f;
            float exhale = t > 2.1f && t < 3.6f ? MathF.Sin((t - 2.1f) / 1.5f * MathF.PI) * .4f : 0f;
            float rasp = (MathF.Sin(t * MathF.PI * 2f * 38f) > 0f ? 1f : -1f) * .5f + (float)(rng.NextDouble() * 2 - 1) * .5f;
            low += (rasp - low) * .08f;
            data[i] = low * inhale * .6f + MathF.Sin(t * MathF.PI * 2f * 520f) * exhale * .08f;
        }
        return Make("snore", data, rate);
    }

    // A low mumble of a sleepwalker: voiced syllables without words.
    private static AudioClip Mumble()
    {
        const int rate = 22050;
        var data = new float[rate * 3];
        var rng = new System.Random(19);
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)rate;
            float syllable = MathF.Max(0f, MathF.Sin(t * MathF.PI * 2.6f)) * (.6f + .4f * MathF.Sin(t * 1.3f));
            float pitch = 110f + 18f * MathF.Sin(t * 4.1f);
            float voice = MathF.Sin(t * MathF.PI * 2f * pitch) + .5f * MathF.Sin(t * MathF.PI * 4f * pitch) + .25f * MathF.Sin(t * MathF.PI * 6f * pitch);
            data[i] = (voice * .25f + (float)(rng.NextDouble() * 2 - 1) * .05f) * syllable * .5f;
        }
        return Make("mumble", data, rate);
    }

    // Wet chewing for the mouth in the wall.
    private static AudioClip Chew()
    {
        const int rate = 22050;
        var data = new float[(int)(rate * 1.6f)];
        var rng = new System.Random(23);
        float low = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)rate;
            float bite = MathF.Pow(MathF.Max(0f, MathF.Sin(t * MathF.PI * 3f)), 6f);
            float noise = (float)(rng.NextDouble() * 2 - 1);
            low += (noise - low) * .2f;
            data[i] = low * bite * .9f;
        }
        return Make("chew", data, rate);
    }

    // Two palms: a dull slap with a short tail.
    private static AudioClip Clap()
    {
        const int rate = 22050;
        var data = new float[(int)(rate * .14f)];
        var rng = new System.Random(53);
        float low = 0f, wide = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)rate;
            float noise = (float)(rng.NextDouble() * 2 - 1);
            low += (noise - low) * .42f;
            wide += (low - wide) * .07f;
            data[i] = (low - wide) * (MathF.Exp(-t * 95f) + .16f * MathF.Exp(-t * 28f)) * 1.5f;
        }
        return Make("clap", data, rate);
    }

    // A giant's footfall: a low thud that drops in pitch, with a slap of wet trash on top.
    private static AudioClip Stomp()
    {
        const int rate = 22050;
        var data = new float[(int)(rate * .45f)];
        var rng = new System.Random(29);
        float low = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)rate;
            float thud = MathF.Sin(t * MathF.PI * 2f * (62f - t * 50f)) * MathF.Exp(-t * 9f);
            low += ((float)(rng.NextDouble() * 2 - 1) - low) * .25f;
            data[i] = thud * .9f + low * MathF.Exp(-t * 30f) * .6f;
        }
        return Make("stomp", data, rate);
    }

    // A worn music box: a slow lullaby in a minor key, each tooth of the comb a little out of tune.
    private static AudioClip MusicBox()
    {
        const int rate = 22050;
        const float beat = .52f;
        int[] tune = { 76, 72, 69, -1, 74, 71, 68, -1, 72, 69, 64, 69, 71, -1, 68, -1, 76, 77, 76, 72, 69, -1, 72, -1, 71, 68, 64, 68, 69, -1, -1, -1 };
        var data = new float[(int)(rate * beat * tune.Length)];
        var rng = new System.Random(1994);
        for (int n = 0; n < tune.Length; n++)
        {
            if (tune[n] < 0) continue;
            float pitch = 440f * MathF.Pow(2f, (tune[n] - 69 + 12 + (float)(rng.NextDouble() - .5) * .35f) / 12f);
            int start = (int)(rate * beat * (n + (float)rng.NextDouble() * .06f));
            for (int i = 0; i < rate * 1.6f; i++)
            {
                float t = i / (float)rate;
                float tone = MathF.Sin(t * pitch * MathF.PI * 2f) * MathF.Exp(-t * 3.2f) + MathF.Sin(t * pitch * 2.76f * MathF.PI * 2f) * MathF.Exp(-t * 11f) * .35f;
                // The tail of the last notes runs into the start, so the loop has no seam.
                data[(start + i) % data.Length] += tone * .22f * MathF.Min(1f, t * 400f);
            }
        }
        for (int i = 0; i < data.Length; i++) data[i] = Math.Clamp(data[i], -.95f, .95f);
        return Make("musicbox", data, rate);
    }

    // "Happy Birthday" at less than half its pace and in a minor key, sung on "ah" by five who do not quite agree on the note.
    private static AudioClip Birthday()
    {
        const int rate = 22050;
        const float beat = .95f;
        (int Note, float Beats)[] tune =
        {
            (55, .75f), (55, .25f), (56, 1f), (55, 1f), (60, 1f), (58, 2f), (55, .75f), (55, .25f), (56, 1f), (55, 1f), (62, 1f), (60, 2f),
            (55, .75f), (55, .25f), (67, 1f), (63, 1f), (60, 1f), (58, 1f), (56, 2f), (65, .75f), (65, .25f), (63, 1f), (60, 1f), (62, 1f), (60, 3f),
        };
        var data = new float[(int)(rate * beat * tune.Sum(n => n.Beats))];
        var rng = new System.Random(94);
        for (int voice = 0; voice < 5; voice++)
        {
            float off = (float)(rng.NextDouble() - .5) * .9f, late = (float)rng.NextDouble() * .16f, octave = voice < 3 ? -12f : 0f;
            float from = tune[^1].Note, at = 0f;
            double phase = 0;
            foreach (var (note, beats) in tune)
            {
                int start = (int)(rate * (at * beat + late)), length = (int)(rate * beats * beat * 1.04f);
                for (int i = 0; i < length; i++)
                {
                    float t = i / (float)rate;
                    // Every note is reached by sliding, and sags at its end.
                    float pitch = Mix(from, note, Unit(t / .22f)) - .8f * Unit((i - length * .7f) / (length * .3f)) + .18f * MathF.Sin(t * 27f + voice);
                    phase += 440.0 * Math.Pow(2.0, (pitch - 69f + octave + off) / 12.0) / rate;
                    float p = (float)(phase % 1.0) * MathF.PI * 2f;
                    float tone = MathF.Sin(p) + .6f * MathF.Sin(p * 2f) + .42f * MathF.Sin(p * 3f) + .22f * MathF.Sin(p * 4f) + .1f * MathF.Sin(p * 5f);
                    float swell = MathF.Min(1f, t / .12f) * MathF.Min(1f, (length - i) / (rate * .1f));
                    data[(start + i) % data.Length] += tone * swell * .075f;
                }
                from = note;
                at += beats;
            }
        }
        for (int i = 0; i < data.Length; i++) data[i] = Math.Clamp(data[i], -.95f, .95f);
        return Make("birthday", data, rate);
    }

    // A chant far away: four low voices on "oh" in open fifths, over a drone that never breathes. The loop has no seam, since
    // every note runs on into the next and the last into the first.
    private static AudioClip Choir()
    {
        const int rate = 11025;
        const float beat = 1.1f;
        (int Note, float Beats)[] tune = { (50, 2f), (53, 1f), (52, 1f), (50, 2f), (48, 1f), (50, 1f), (55, 2f), (53, 1f), (52, 1f), (50, 3f), (45, 1f) };
        int total = (int)(rate * beat * tune.Sum(n => n.Beats));
        var data = new float[total];
        // One period of the voice, looked up instead of computed: the clip is built while the game runs.
        var wave = new float[1024];
        for (int i = 0; i < wave.Length; i++)
        {
            float p = i / 1024f * MathF.PI * 2f;
            wave[i] = MathF.Sin(p) + .5f * MathF.Sin(p * 2f) + .2f * MathF.Sin(p * 3f) + .06f * MathF.Sin(p * 4f);
        }
        int[] over = { 0, 0, 7, -12 };
        for (int voice = 0; voice < over.Length; voice++)
        {
            float off = (voice - 1.5f) * .07f, at = voice * .05f;
            double phase = 0;
            foreach (var (note, beats) in tune)
            {
                int start = (int)(rate * at * beat), length = (int)(rate * (beats * beat + .5f));
                double step = 440.0 * Math.Pow(2.0, (note + over[voice] + off - 69) / 12.0) / rate;
                for (int i = 0; i < length; i++)
                {
                    phase += step;
                    float swell = MathF.Min(1f, i / (rate * .5f)) * MathF.Min(1f, (length - i) / (rate * .5f));
                    data[(start + i) % total] += wave[(int)((phase % 1.0) * 1024) & 1023] * swell * .11f;
                }
                at += beats;
            }
        }
        // Echo of a large room.
        foreach (float delay in new[] { .31f, .53f, .83f })
        {
            int shift = (int)(rate * delay);
            for (int i = 0; i < total; i++) data[(i + shift) % total] += data[i] * .22f;
        }
        for (int i = 0; i < total; i++) data[i] = Mathf.Clamp(data[i], -.95f, .95f);
        return Make("choir", data, rate);
    }

    /// <summary>Plays a clip at a point in the world (3D) or flat at the camera when position is null.</summary>
    internal static AudioSource? Play(string clip, Transform parent, Vector3? local, float volume, bool loop)
    {
        var sound = Clip(clip);
        if (sound == null) return null;
        var go = new GameObject("Based_TripSound_" + clip);
        go.transform.SetParent(parent, false);
        if (local.HasValue) go.transform.localPosition = local.Value;
        var source = go.AddComponent<AudioSource>();
        source.clip = sound;
        source.loop = loop;
        GameSound.Adopt(source, volume);
        source.spatialBlend = local.HasValue ? 1f : 0f;
        source.minDistance = 1.5f;
        source.maxDistance = 18f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.Play();
#if DEBUG
        Mod.Log("Vance trip sound: " + clip + (loop ? " loops" : " plays") + " at volume " + volume.ToString("0.00") + ".");
#endif
        if (!loop) Object.Destroy(go, sound.length + .2f);
        return source;
    }

    internal static void Reset()
    {
        Warned.Clear();
        // Materials, textures, clips and model templates survive scene changes; only scene-bound fonts are looked up again.
        _font = null;
        SweepCopyMaterials();
    }

    internal static string Describe() =>
        "kit: " + Materials.Count + " materials, " + Textures.Count + " textures, models " + string.Join(",", Models.Select(m => m.Key + (m.Value != null ? "" : "(missing)"))) + ", glb reader " + (_glbLooked ? _glbRead != null ? "found" : "missing" : "not looked up");
}
