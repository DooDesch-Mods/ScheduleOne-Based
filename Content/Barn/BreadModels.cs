using Based.Content.MotelRoom;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// The models and icons of the black rye and the Daily Bread (Assets/barn, built by make_models.py and Art/Brewery), and copies of vanilla
// prefabs that wear them. A copy lives under an inactive holder, so its scripts never wake, and keeps every collider and
// script of the original; only what is drawn is swapped.
internal static class BreadModels
{
    private const string Prefix = "Based.Assets.barn.";
    private static GameObject? _holder;
    private static bool _looked;
    private static readonly List<GameObject> Roots = new();
    private static readonly Dictionary<string, Texture2D?> Textures = new();

    internal static Transform Holder
    {
        get
        {
            if (_holder == null)
            {
                _holder = new GameObject("Based_BarnTemplates");
                _holder.SetActive(false);
                Object.DontDestroyOnLoad(_holder);
            }
            return _holder.transform;
        }
    }

    /// <summary>One model of the file by its node's name; null (logged once) when the file or the node is missing.</summary>
    internal static Transform? Node(string name)
    {
        if (!_looked)
        {
            _looked = true;
            foreach (string file in new[] { "bread", "brewery" })
            {
                var root = VanceTripKit.ReadGlb(Prefix + file + ".glb", "barn " + file);
                if (root == null)
                {
                    Mod.Error("Barn bread: the models of " + file + ".glb could not be read; what they belong to keeps the look of the vanilla items it is made from.");
                    continue;
                }
                root.transform.SetParent(Holder, false);
                foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                    if (renderer.sharedMaterial != null) renderer.sharedMaterial.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                    if (filter.sharedMesh != null) filter.sharedMesh.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                if (file == "brewery") Squeeze(root);
                Roots.Add(root);
            }
        }
        if (Roots.Count == 0) return null;
        var node = Roots.Select(r => r.transform.Find(name)).FirstOrDefault(n => n != null);
        if (node == null) VanceTripKit.WarnOnce("barn-bread-" + name, "Barn bread: the model file has no part '" + name + "'.");
        return node;
    }

    // The brewery's surfaces are baked pictures of 2048 pixels; packed they take a quarter of the graphics memory. At low
    // quality settings the game draws pictures at a fraction of their size, which would wash out all the detail; only a
    // picture that was created with the exception is spared, so each is copied into such a one.
    private static void Squeeze(GameObject root)
    {
        var done = new Dictionary<IntPtr, Texture2D>();
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            foreach (var material in renderer.sharedMaterials)
                foreach (var map in new[] { "_BaseMap", "_BumpMap" })
                {
                    var texture = material != null && material.HasProperty(map) ? material.GetTexture(map)?.TryCast<Texture2D>() : null;
                    if (texture == null || texture.width < 1024 || done.Values.Any(t => t.Pointer == texture.Pointer)) continue;
                    if (!done.TryGetValue(texture.Pointer, out var sharp))
                    {
                        try
                        {
                            texture.Compress(false);
                            sharp = new Texture2D(texture.width, texture.height, texture.format, texture.mipmapCount, map == "_BumpMap", IntPtr.Zero, false, true, null)
                            {
                                name = texture.name, filterMode = FilterMode.Trilinear, anisoLevel = 8, wrapMode = texture.wrapMode
                            };
                            sharp.LoadRawTextureData(texture.GetRawTextureData());
                            sharp.Apply(false, true);
                            sharp.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                        }
                        catch (Exception error)
                        {
                            Mod.Warn("Barn bread: the brewery's pictures stay as they were read: " + error.Message);
                            return;
                        }
                        done[texture.Pointer] = sharp;
                    }
                    material!.SetTexture(map, sharp);
                }
        Mod.Log("Barn bread: " + done.Count + " pictures of the brewery packed, drawn from level " + (done.Count > 0 ? done.Values.Max(t => t.activeMipmapLimit) : 0) + ".");
        // The read ones are no longer drawn by anything.
        foreach (var pointer in done.Keys) Object.Destroy(new Texture2D(pointer));
    }

    /// <summary>A drawn copy of a model below parent, on the parent's layer; null when the model is missing.</summary>
    internal static GameObject? Put(string name, Transform parent, Vector3 at, Quaternion turn, float scale)
    {
        var node = Node(name);
        if (node != null && node.GetComponent<MeshFilter>() == null && node.GetComponentInChildren<MeshFilter>(true) != null) return Several(node, name, parent, at, turn, scale);
        var filter = node != null ? node.GetComponent<MeshFilter>() : null;
        var drawn = node != null ? node.GetComponent<MeshRenderer>() : null;
        if (filter == null || drawn == null) return null;
        var part = new GameObject("Based_" + name) { layer = parent.gameObject.layer };
        part.transform.SetParent(parent, false);
        part.transform.localPosition = at;
        part.transform.localRotation = turn;
        part.transform.localScale = Vector3.one * scale;
        part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
        part.AddComponent<MeshRenderer>().sharedMaterial = drawn.sharedMaterial;
        return part;
    }

    // A model of several materials comes as one child for each.
    private static GameObject Several(Transform node, string name, Transform parent, Vector3 at, Quaternion turn, float scale)
    {
        var part = Object.Instantiate(node.gameObject, parent, false);
        part.name = "Based_" + name;
        foreach (var t in part.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = parent.gameObject.layer;
        part.transform.localPosition = at;
        part.transform.localRotation = turn;
        part.transform.localScale = Vector3.one * scale;
        part.SetActive(true);
        return part;
    }

    /// <summary>
    /// A source object for S1API's product visuals: one model below a plain root. S1API copies it, so it may stay inactive
    /// only through its parent.
    /// </summary>
    internal static GameObject? Source(string name, string model, float scale)
    {
        var root = new GameObject(name);
        root.transform.SetParent(Holder, false);
        if (Put(model, root.transform, Vector3.zero, Quaternion.identity, scale) != null) return root;
        Object.DestroyImmediate(root);
        return null;
    }

    /// <summary>A copy of a vanilla prefab under the inactive holder.</summary>
    internal static GameObject Copy(GameObject prefab, string name)
    {
        var copy = Object.Instantiate(prefab, Holder);
        copy.name = name;
        copy.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return copy;
    }

    /// <summary>Takes everything drawn off a copy; colliders, scripts and empty objects stay.</summary>
    internal static int Strip(GameObject root)
    {
        int gone = 0;
        foreach (var lod in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var filter = renderer.GetComponent<MeshFilter>();
            Object.DestroyImmediate(renderer);
            if (filter != null) Object.DestroyImmediate(filter);
            gone++;
        }
        // The body of a filled baggie is a skinned mesh.
        foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            Object.DestroyImmediate(skinned);
            gone++;
        }
        return gone;
    }

    internal static Texture2D? Texture(string name)
    {
        if (Textures.TryGetValue(name, out var known)) return known;
        Texture2D? texture = null;
        using (var stream = typeof(BreadModels).Assembly.GetManifestResourceStream(Prefix + name + ".png"))
        {
            if (stream == null) Mod.Warn("Barn bread: the picture " + Prefix + name + ".png is missing.");
            else
            {
                using var buffer = new System.IO.MemoryStream();
                stream.CopyTo(buffer);
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Based_barn_" + name, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
                if (ImageConversion.LoadImage(texture, (Il2CppStructArray<byte>)buffer.ToArray(), false)) texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                else
                {
                    Mod.Warn("Barn bread: the picture " + name + " did not decode.");
                    Object.Destroy(texture);
                    texture = null;
                }
            }
        }
        return Textures[name] = texture;
    }

    internal static Sprite? Icon(string name)
    {
        var texture = Texture("icon-" + name);
        if (texture == null) return null;
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
        sprite.name = "Based_barn_" + name;
        sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}
