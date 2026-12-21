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
    internal static void Blocker(Transform parent, string name, Vector3 centre, Vector3 size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = centre;
        var box = go.AddComponent<BoxCollider>();
        box.size = size;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Textures
    // ---------------------------------------------------------------------------------------------------------------

    private static Texture2D Tex(string name, int w, int h, Color32[] px, bool mips = true, TextureWrapMode wrap = TextureWrapMode.Clamp)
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
        const int w = 128, h = 152;
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            Color c = new(.93f, .92f, .88f);
            bool photo = x >= 8 && x < w - 8 && y >= 34 && y < h - 8;
            if (photo)
            {
                float u = (x - 8f) / (w - 16f), v = (y - 34f) / (h - 42f);
                c = paint(u, v);
            }
            float grime = Mathf.PerlinNoise(x * .07f, y * .07f) * .08f;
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

    internal static Texture2D Cached(string key, Func<Texture2D> build)
    {
        if (Textures.TryGetValue(key, out var t) && t != null) return t;
        t = build();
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
        GameObject? root = null;
        try
        {
            var read = GlbRead();
            if (read != null)
            {
                using var stream = typeof(VanceTripKit).Assembly.GetManifestResourceStream(ModelPrefix + file + ".glb");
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
                        _templates ??= NewTemplates();
                        root.transform.SetParent(_templates.transform, false);
                        root.name = "Model " + file;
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
        Models[file] = root;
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

    internal static GameObject? CopyVisual(GameObject source, Transform parent, string name, bool colliders, float minSize = 0f, bool lowestDetail = false, (Vector3 Centre, float Radius)? detailAt = null)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        var inverse = source.transform.worldToLocalMatrix;
        var skip = new HashSet<IntPtr>();
        foreach (var group in source.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = group.GetLODs();
            bool detailed = Near(detailAt, group.transform.position);
            int keep = lowestDetail && !detailed ? lods.Length - 1 : 0;
            for (int i = 0; i < lods.Length; i++)
                if (i != keep)
                    foreach (var r in lods[i].renderers)
                        if (r != null) skip.Add(r.Pointer);
        }
        int copied = 0, batched = 0, unreadable = 0;
        // One transform per batch root (null = world space) that maps the combined mesh's vertices into the copy.
        var batchSpaces = new Dictionary<IntPtr, Transform>();
        foreach (var renderer in source.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (renderer == null || !renderer.enabled || skip.Contains(renderer.Pointer)) continue;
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
                batchedCopy.sharedMaterials = renderer.sharedMaterials;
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
    /// A statue of a live avatar in its current pose: skinned parts are baked, plain parts copied, lower levels of detail
    /// left out. The statue's root sits at the avatar's feet with the avatar's facing. Null when nothing could be baked.
    /// </summary>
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

    private static bool FaceLooksBack(Il2CppScheduleOne.AvatarFramework.Avatar avatar, Transform basis, string name)
    {
        try
        {
            var eyes = avatar.Eyes;
            if (eyes == null || eyes.LeftEye == null || eyes.RightEye == null)
            {
                WarnOnce("statue-eyes", "Vance trips: an avatar has no eyes to find its face by; statues keep the avatar's own facing.");
                return false;
            }
            var mid = (eyes.LeftEye.transform.position + eyes.RightEye.transform.position) * .5f;
            var head = mid - basis.position;
            float along = Vector3.Dot(head - Vector3.Project(head, basis.up), basis.forward);
            Mod.Log("Vance trips: statue '" + name + "' eyes sit " + along.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m along the avatar's forward.");
            return along < 0f;
        }
        catch (Exception e)
        {
            Mod.Warn("Vance trips: the eyes of statue '" + name + "' could not be read (" + e.GetType().Name + "); it keeps the avatar's facing.");
            return false;
        }
    }

    internal static GameObject? Statue(Il2CppScheduleOne.AvatarFramework.Avatar? avatar, Transform parent, string name, bool includeOff = false)
    {
        if (avatar == null) return null;
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        var basis = avatar.transform;
        // The face is found from the eyes: the statue's +z is made the side the eyes sit on.
        bool faceBack = FaceLooksBack(avatar, basis, name);
        var inverse = Matrix4x4.TRS(basis.position, basis.rotation * Quaternion.Euler(0f, faceBack ? 180f : 0f, 0f), Vector3.one).inverse;
        var lower = new HashSet<IntPtr>();
        foreach (var group in avatar.GetComponentsInChildren<LODGroup>(true))
        {
            var lods = group.GetLODs();
            for (int i = 1; i < lods.Length; i++)
                foreach (var r in lods[i].renderers)
                    if (r != null) lower.Add(r.Pointer);
        }
        // A far NPC shows only its impostor, a coarse stand-in mesh; baked, it is a blob. It never goes into a statue: with
        // the body switched off, the second pass below bakes the hidden body parts instead.
        foreach (var impostor in avatar.GetComponentsInChildren<Il2CppScheduleOne.Avatar.Impostors.AvatarImpostor>(true))
            foreach (var r in impostor.GetComponentsInChildren<Renderer>(true))
                if (r != null) lower.Add(r.Pointer);
        int used = 0;
        foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || lower.Contains(renderer.Pointer)) continue;
            if (!includeOff && (!renderer.gameObject.activeInHierarchy || !renderer.enabled)) continue;
            if (renderer.gameObject.layer == LayerMask.NameToLayer("Invisible") && !includeOff) continue;
            Mesh? mesh;
            bool baked = false;
            if (renderer.TryCast<SkinnedMeshRenderer>() is { } skinned)
            {
                if (skinned.sharedMesh == null) continue;
                mesh = new Mesh { name = "Based_TripBaked_" + skinned.name };
                skinned.BakeMesh(mesh, true);
                baked = true;
            }
            else if (renderer.TryCast<MeshRenderer>() != null)
            {
                mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null) continue;
            }
            else continue;
            var part = new GameObject(renderer.name);
            part.transform.SetParent(root.transform, false);
            var m = inverse * renderer.transform.localToWorldMatrix;
            part.transform.localPosition = m.GetColumn(3);
            part.transform.localRotation = m.rotation;
            // A baked mesh already carries the part's scale; a copied one takes it from the transform.
            part.transform.localScale = baked ? Vector3.one : m.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var copy = part.AddComponent<MeshRenderer>();
            copy.sharedMaterials = renderer.sharedMaterials;
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            copy.SetPropertyBlock(block);
            copy.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            used++;
        }
        if (used == 0 && !includeOff)
        {
            // An NPC far from the camera has its body switched off; its hidden parts still hold the pose.
            Object.Destroy(root);
            return Statue(avatar, parent, name, includeOff: true);
        }
        if (used == 0)
        {
            Object.Destroy(root);
            Mod.Warn("Vance trips: the avatar " + avatar.name + " has no parts at all to bake for " + name + ".");
            return null;
        }
        return root;
    }

    /// <summary>
    /// One part of a sheet model (like 31_trip_props, whose parts stand side by side): the parts named with the prefix,
    /// shifted so their footprint centre sits on position. Null when the model or the part is missing.
    /// </summary>
    internal static GameObject? Part(string file, string prefix, Transform parent, Vector3 position, Quaternion rotation, float scale = 1f)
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
        model.transform.localPosition -= rotation * new Vector3(local.x * scale, 0f, local.z * scale);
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
        try { clip = name switch { "click" => Click(), "snore" => Snore(), "mumble" => Mumble(), "chew" => Chew(), "stomp" => Stomp(), _ => null }; }
        catch (Exception error) { Mod.Warn("Vance trips: the sound " + name + " could not be built: " + error.Message); }
        if (clip == null) WarnOnce("clip " + name, "Vance trips: no sound named " + name + ".");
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

    // A camera shutter: a sharp tick, a whine of the flash charging, a second tick.
    private static AudioClip Click()
    {
        const int rate = 22050;
        var data = new float[(int)(rate * .7f)];
        var rng = new System.Random(7);
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)rate;
            float tick = Mathf.Exp(-t * 300f) + (t > .09f ? Mathf.Exp(-(t - .09f) * 260f) * .7f : 0f);
            float whine = t > .12f ? Mathf.Sin(t * Mathf.PI * 2f * (2400f + t * 3000f)) * .12f * Mathf.Exp(-(t - .12f) * 5f) : 0f;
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
            float inhale = t < 1.6f ? Mathf.Sin(t / 1.6f * Mathf.PI) : 0f;
            float exhale = t > 2.1f && t < 3.6f ? Mathf.Sin((t - 2.1f) / 1.5f * Mathf.PI) * .4f : 0f;
            float rasp = (Mathf.Sin(t * Mathf.PI * 2f * 38f) > 0f ? 1f : -1f) * .5f + (float)(rng.NextDouble() * 2 - 1) * .5f;
            low += (rasp - low) * .08f;
            data[i] = low * inhale * .6f + Mathf.Sin(t * Mathf.PI * 2f * 520f) * exhale * .08f;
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
            float syllable = Mathf.Max(0f, Mathf.Sin(t * Mathf.PI * 2.6f)) * (.6f + .4f * Mathf.Sin(t * 1.3f));
            float pitch = 110f + 18f * Mathf.Sin(t * 4.1f);
            float voice = Mathf.Sin(t * Mathf.PI * 2f * pitch) + .5f * Mathf.Sin(t * Mathf.PI * 4f * pitch) + .25f * Mathf.Sin(t * Mathf.PI * 6f * pitch);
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
            float bite = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(t * Mathf.PI * 3f)), 6f);
            float noise = (float)(rng.NextDouble() * 2 - 1);
            low += (noise - low) * .2f;
            data[i] = low * bite * .9f;
        }
        return Make("chew", data, rate);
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
            float thud = Mathf.Sin(t * Mathf.PI * 2f * (62f - t * 50f)) * Mathf.Exp(-t * 9f);
            low += ((float)(rng.NextDouble() * 2 - 1) - low) * .25f;
            data[i] = thud * .9f + low * Mathf.Exp(-t * 30f) * .6f;
        }
        return Make("stomp", data, rate);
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
        source.volume = volume;
        source.spatialBlend = local.HasValue ? 1f : 0f;
        source.minDistance = 1.5f;
        source.maxDistance = 18f;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.Play();
        if (!loop) Object.Destroy(go, sound.length + .2f);
        return source;
    }

    internal static void Reset()
    {
        Warned.Clear();
        // Materials, textures, clips and model templates survive scene changes; only scene-bound fonts are looked up again.
        _font = null;
    }

    internal static string Describe() =>
        "kit: " + Materials.Count + " materials, " + Textures.Count + " textures, models " + string.Join(",", Models.Select(m => m.Key + (m.Value != null ? "" : "(missing)"))) + ", glb reader " + (_glbLooked ? _glbRead != null ? "found" : "missing" : "not looked up");
}
