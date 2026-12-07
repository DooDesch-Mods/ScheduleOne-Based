using System.Reflection;
using MelonLoader;
using Newtonsoft.Json.Linq;
using S1API.AssetBundles;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Runtime;

/// <summary>
/// The Secret D models from the embedded AssetBundle <c>Based.Assets.Bundles.secretdlooks</c> (Art/SecretD, built by
/// Unity/CursedShaders/build-secretd.ps1). The bundle comes from an editor without URP, so every material is rebuilt
/// here on the game's URP Lit shader from the bundle's textures (<c>&lt;material&gt;_albedo</c>,
/// <c>&lt;material&gt;_normal</c>) and the merged table <c>secretd_materials</c>. Each group is one FBX; its objects are
/// found by name. The bundle stays loaded for the session; everything taken from it survives scene changes.
/// </summary>
internal static class SecretDAssets
{
    private const string BundleResource = "Based.Assets.Bundles.secretdlooks";
    private const string LitShader = "Universal Render Pipeline/Lit";

    private static bool _loadTried;
    private static WrappedAssetBundle? _bundle;
    private static JObject? _table;
    private static Shader? _lit;
    private static readonly Dictionary<string, GameObject?> Groups = new();
    private static readonly Dictionary<string, Material> Materials = new();
    private static readonly Dictionary<string, Texture2D?> Textures = new();
    private static readonly Dictionary<string, AudioClip?> Sounds = new();
    private static readonly HashSet<string> Warned = new();
    private static int _spawned;

    /// <summary>True when the bundle loaded; callers keep their primitive stand-ins otherwise.</summary>
    internal static bool Available
    {
        get
        {
            EnsureLoaded();
            return _bundle != null && _lit != null;
        }
    }

    /// <summary>
    /// A copy of the object <paramref name="name"/> from group <paramref name="group"/>, with game materials, placed at
    /// <paramref name="position"/> and turned by <paramref name="rotation"/> on top of its import rotation. Null (and one
    /// warning per object) when the group or the object is missing.
    /// </summary>
    internal static GameObject? Spawn(string group, string name, Transform? parent, Vector3 position, Quaternion rotation, Vector3? scale = null)
    {
        var source = Find(group, name);
        if (source == null) return null;
        var copy = Object.Instantiate(source.gameObject);
        copy.name = "Based_SecretD_" + name;
        var importRotation = source.localRotation;
        if (parent != null) copy.transform.SetParent(parent, false);
        copy.transform.position = position;
        copy.transform.rotation = rotation * importRotation;
        if (scale.HasValue) copy.transform.localScale = Vector3.Scale(source.localScale, scale.Value);
        foreach (var renderer in copy.GetComponentsInChildren<Renderer>(true)) Dress(renderer);
        _spawned++;
        return copy;
    }

    /// <summary>
    /// The part <paramref name="part"/> that belongs to a placed object (a jar's lid, the TV's screen): the copy's own child
    /// when the FBX nests it, otherwise a copy placed with the same offset from the object as in the FBX.
    /// </summary>
    internal static GameObject? Part(GameObject placed, string group, string main, string part)
    {
        var inside = FindDeep(placed.transform, part);
        if (inside != null) return inside.gameObject;
        var mainSource = Find(group, main);
        var partSource = Find(group, part);
        if (mainSource == null || partSource == null) return null;
        // Both sit under the FBX root; the offset is taken in the root's space and carried over with the placed rotation.
        var root = mainSource.parent;
        var offset = root != null
            ? root.InverseTransformPoint(partSource.position) - root.InverseTransformPoint(mainSource.position)
            : partSource.position - mainSource.position;
        var turn = placed.transform.rotation * Quaternion.Inverse(mainSource.localRotation);
        var scale = new Vector3(
            placed.transform.lossyScale.x / Mathf.Max(1e-6f, mainSource.lossyScale.x),
            placed.transform.lossyScale.y / Mathf.Max(1e-6f, mainSource.lossyScale.y),
            placed.transform.lossyScale.z / Mathf.Max(1e-6f, mainSource.lossyScale.z));
        return Spawn(group, part, placed.transform.parent, placed.transform.position + turn * Vector3.Scale(scale, offset), turn,
            scale == Vector3.one ? null : scale);
    }

    /// <summary>The source object of a group, for reading its mesh or size without placing a copy.</summary>
    internal static Transform? Find(string group, string name)
    {
        if (!Available) return null;
        var root = Group(group);
        if (root == null) return null;
        var found = FindDeep(root.transform, name);
        if (found == null) WarnOnce(group + "/" + name, "secret D assets: no object '" + name + "' in group '" + group + "'.");
        return found;
    }

    /// <summary>True when the group has the object; for parts an older or newer model may leave out, without a warning.</summary>
    internal static bool Has(string group, string name)
    {
        if (!Available) return false;
        var root = Group(group);
        return root != null && FindDeep(root.transform, name) != null;
    }

    /// <summary>A game material built from the bundle's textures and table entry for <paramref name="name"/>.</summary>
    internal static Material? MaterialFor(string name)
    {
        if (!Available) return null;
        name = CleanName(name);
        if (Materials.TryGetValue(name, out var cached) && cached != null) return cached;
        var material = new Material(_lit!) { name = "Based_SecretD_" + name };
        var entry = _table?[name] as JObject;
        var albedo = Texture(name + "_albedo");
        if (albedo != null) material.SetTexture("_BaseMap", albedo);
        else WarnOnce("albedo/" + name, "secret D assets: no albedo texture for material '" + name + "'; it renders in its base colour.", info: true);
        material.SetColor("_BaseColor", entry?["tint"] is JArray tint && tint.Count >= 3
            ? new Color((float)tint[0], (float)tint[1], (float)tint[2])
            : Color.white);
        var normal = Texture(name + "_normal");
        if (normal != null)
        {
            material.SetTexture("_BumpMap", normal);
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
        }
        material.SetFloat("_Smoothness", Number(entry, "smoothness", .2f));
        material.SetFloat("_Metallic", Number(entry, "metallic", 0f));
        if (entry?["emission"] is JArray glow && glow.Count >= 3)
        {
            var colour = new Color((float)glow[0], (float)glow[1], (float)glow[2]);
            if (colour.maxColorComponent > 0f)
            {
                material.SetColor("_EmissionColor", colour);
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
        }
        if (entry?["cutout"] != null)
        {
            material.SetFloat("_AlphaClip", 1f);
            material.SetFloat("_Cutoff", Number(entry, "cutout", .5f));
            material.EnableKeyword("_ALPHATEST_ON");
            material.renderQueue = 2450;
        }
        material.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Materials[name] = material;
        return material;
    }

    /// <summary>A texture from the bundle by asset name, or null.</summary>
    internal static Texture2D? Texture(string name)
    {
        if (!Available) return null;
        if (Textures.TryGetValue(name, out var cached)) return cached;
        Texture2D? texture = null;
        try
        {
            texture = _bundle!.LoadAsset<Texture2D>(name);
            if (texture != null) texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        }
        catch (Exception error)
        {
            Mod.Warn("secret D assets: texture '" + name + "' did not load: " + error.Message);
        }
        Textures[name] = texture;
        return texture;
    }

    /// <summary>A sound from the bundle by file name (without extension), or null when the bundle has none of that name.</summary>
    internal static AudioClip? Audio(string name)
    {
        if (!Available) return null;
        if (Sounds.TryGetValue(name, out var cached)) return cached;
        AudioClip? clip = null;
        try
        {
            clip = _bundle!.LoadAsset<AudioClip>(name);
            if (clip != null)
            {
                clip.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                Mod.Log("secret D assets: sound '" + name + "' loaded (" + clip.length.ToString("0.00") + " s, " + clip.channels + " channel(s), " + clip.frequency + " Hz).");
            }
            else WarnOnce("audio/" + name, "secret D assets: no sound '" + name + "' in the bundle.", info: true);
        }
        catch (Exception error)
        {
            Mod.Warn("secret D assets: sound '" + name + "' did not load: " + error.Message);
        }
        Sounds[name] = clip;
        return clip;
    }

    /// <summary>Raw bytes of a TextAsset in the bundle (the baked poses), or null.</summary>
    internal static byte[]? Bytes(string name)
    {
        if (!Available) return null;
        try
        {
            var asset = _bundle!.LoadAsset<TextAsset>(name);
            if (asset == null)
            {
                WarnOnce("bytes/" + name, "secret D assets: no data asset '" + name + "' in the bundle.");
                return null;
            }
            return asset.bytes;
        }
        catch (Exception error)
        {
            Mod.Warn("secret D assets: data asset '" + name + "' did not load: " + error.Message);
            return null;
        }
    }

    /// <summary>A table number of a material, for callers that build their own variant.</summary>
    internal static JToken? Entry(string material, string key) => Available ? (_table?[CleanName(material)] as JObject)?[key] : null;

    internal static string Describe() =>
        "secret D assets: " + (_bundle == null ? (_loadTried ? "not loaded" : "not tried") : "loaded")
        + ", groups " + string.Join(", ", Groups.Select(g => g.Key + (g.Value != null ? "" : " (missing)")))
        + ", materials " + Materials.Count + ", objects placed " + _spawned + ".";

    // Every material of the renderer becomes the game material of the same name.
    private static void Dress(Renderer renderer)
    {
        var current = renderer.sharedMaterials;
        if (current == null || current.Length == 0) return;
        var dressed = new Material[current.Length];
        for (int i = 0; i < current.Length; i++)
        {
            var name = current[i] != null ? current[i].name : "";
            var game = name.Length > 0 ? MaterialFor(name) : null;
            if (game == null) WarnOnce("dress/" + renderer.name + "/" + i, "secret D assets: '" + renderer.name + "' slot " + i + " ('" + name + "') kept its import material.");
            dressed[i] = game ?? current[i]!;
        }
        renderer.sharedMaterials = dressed;
    }

    private static GameObject? Group(string group)
    {
        if (Groups.TryGetValue(group, out var cached)) return cached;
        GameObject? root = null;
        try
        {
            root = _bundle!.LoadAsset<GameObject>(group);
            if (root == null) Mod.Warn("secret D assets: the bundle has no group '" + group + "'.");
            else root.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        }
        catch (Exception error)
        {
            Mod.Warn("secret D assets: group '" + group + "' did not load: " + error.Message);
        }
        Groups[group] = root;
        return root;
    }

    private static Transform? FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var hit = FindDeep(root.GetChild(i), name);
            if (hit != null) return hit;
        }
        return null;
    }

    private static void EnsureLoaded()
    {
        if (_loadTried) return;
        _loadTried = true;
        try
        {
            _lit = Shader.Find(LitShader);
            if (_lit == null)
            {
                Mod.Warn("secret D assets: the URP Lit shader is not loaded; the cellar keeps its stand-ins.");
                return;
            }
            var assembly = typeof(SecretDAssets).Assembly;
            if (assembly.GetManifestResourceInfo(BundleResource) == null)
            {
                Mod.Warn("secret D assets: the bundle '" + BundleResource + "' is not embedded in this build; the cellar keeps its stand-ins.");
                return;
            }
            _bundle = AssetLoader.GetAssetBundleFromStream(BundleResource, assembly);
            try
            {
                var table = _bundle.LoadAsset<TextAsset>("secretd_materials");
                _table = table != null ? JObject.Parse(table.text) : null;
                if (_table == null) Mod.Warn("secret D assets: no material table in the bundle; materials use defaults.");
            }
            catch (Exception error)
            {
                Mod.Warn("secret D assets: the material table did not parse (" + error.Message + "); materials use defaults.");
            }
            Mod.Log("secret D assets: bundle loaded, " + _bundle.GetAllAssetNames().Length + " assets, " + (_table?.Count ?? 0) + " material entries.");
        }
        catch (Exception error)
        {
            _bundle = null;
            Mod.Warn("secret D assets: the bundle '" + BundleResource + "' did not load (" + error.Message + "); the cellar keeps its stand-ins.");
        }
    }

    // Imported materials can carry " (Instance)" after a copy.
    private static string CleanName(string name)
    {
        int cut = name.IndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? name.Substring(0, cut) : name;
    }

    private static float Number(JObject? entry, string key, float fallback)
    {
        var token = entry?[key];
        return token != null && (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) ? (float)token : fallback;
    }

    private static void WarnOnce(string key, string message, bool info = false)
    {
        if (!Warned.Add(key)) return;
        if (info) Mod.Log(message);
        else Mod.Warn(message);
    }
}
