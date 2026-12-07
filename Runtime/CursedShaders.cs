using MelonLoader;
using S1API.AssetBundles;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Runtime;

/// <summary>The five cursed looks. Each one is a shader in the embedded bundle and has a script-driven fallback.</summary>
public enum CursedLook
{
    /// <summary>Vertices swell and sink along their normals.</summary>
    Breathe,
    /// <summary>Triplanar eyes whose pupils follow the camera.</summary>
    Eyes,
    /// <summary>Picture looked up by screen position, so it stays put however the viewer moves.</summary>
    FalseWindow,
    /// <summary>Dither dissolve by view angle: gone when looked at directly, there at the edge of the view.</summary>
    Corner,
    /// <summary>Animated TV noise over a flesh gradient with an RGB offset.</summary>
    FleshNoise
}

/// <summary>
/// Puts the cursed looks on a renderer. The shaders come prebuilt in the embedded AssetBundle
/// <c>Based.Assets.Bundles.cursedlooks</c> (Unity/CursedShaders, built in a 2022.3 editor), because IL2CPP cannot
/// compile ShaderLab at runtime. The bundle is loaded once, through S1API's AssetLoader like PropHunt's outline
/// shader: the managed AssetBundle wrappers are stripped from the game binary.
///
/// When the bundle or one shader is missing, <see cref="TryApply"/> uses a script-driven stand-in on the vanilla
/// URP Lit shader instead (UV scroll, emission pulse, vertex jitter at 8 frames per second, a view-angle blink),
/// and logs a warning once per missing shader.
/// </summary>
internal static class CursedShaders
{
    private const string BundleResource = "Based.Assets.Bundles.cursedlooks";
    private const string VanillaShader = "Universal Render Pipeline/Lit";
    private const float JitterStep = 1f / 8f;

    private sealed class LookInfo
    {
        public readonly string ShaderName;
        public readonly bool KeepTexture;
        public readonly bool KeepColour;
        public readonly Color FallbackColour;

        public LookInfo(string shaderName, bool keepTexture, bool keepColour, Color fallbackColour)
        {
            ShaderName = shaderName;
            KeepTexture = keepTexture;
            KeepColour = keepColour;
            FallbackColour = fallbackColour;
        }
    }

    // Texture and colour stay on the looks that are a surface with a picture of their own (a coat, an armchair, the
    // screen's picture). Eyes and flesh noise draw the whole surface themselves and keep neither.
    private static readonly LookInfo[] Looks =
    {
        new("Based/Cursed/Breathe", true, true, new Color(0.62f, 0.50f, 0.44f)),
        new("Based/Cursed/Eyes", false, false, new Color(0.30f, 0.20f, 0.17f)),
        new("Based/Cursed/FalseWindow", true, true, new Color(0.10f, 0.12f, 0.17f)),
        new("Based/Cursed/Corner", true, true, new Color(0.22f, 0.17f, 0.12f)),
        new("Based/Cursed/FleshNoise", false, false, new Color(0.72f, 0.40f, 0.35f)),
    };

    private sealed class Applied
    {
        public Renderer Renderer = null!;
        public CursedLook Look;
        public Material[] Originals = Array.Empty<Material>();
        public Material? Own;
        public bool UsesShader;

        // Fallback state.
        public MeshFilter? Filter;
        public Mesh? OriginalMesh;
        public Mesh? OwnMesh;
        public Vector3[]? BaseVertices;
        public Vector3[]? Normals;
        public float NextJitter;
        public bool Broken;
    }

    private static bool _loadTried;
    private static readonly Shader?[] Shaders = new Shader?[Looks.Length];
    private static readonly HashSet<string> Warned = new();
    private static readonly List<Applied> Active = new();
    private static GameObject? _driver;

    /// <summary>
    /// Gives the renderer the look. True when a look is on it: the real shader, or the fallback when the bundle or
    /// the shader is missing or <paramref name="forceFallback"/> is set. False only when nothing could be applied.
    /// </summary>
    internal static bool TryApply(Renderer renderer, CursedLook look, bool forceFallback = false)
    {
        if (renderer == null)
        {
            Mod.Warn("cursed " + look + ": no renderer to apply the look to.");
            return false;
        }
        try
        {
            Release(renderer);
            var info = Looks[(int)look];
            var source = renderer.sharedMaterial;
            Shader? shader = forceFallback ? null : ShaderFor(look);
            if (forceFallback) WarnOnce(info.ShaderName, "cursed " + look + ": fallback forced, the shader '" + info.ShaderName + "' is not used.");

            var applied = new Applied { Renderer = renderer, Look = look, Originals = CopyMaterials(renderer) };
            Material? material = shader != null ? BuildShaderMaterial(shader, source, look) : BuildFallbackMaterial(source, look, applied);
            if (material == null) return false;

            applied.Own = material;
            applied.UsesShader = shader != null;
            var slots = new Material[Math.Max(1, applied.Originals.Length)];
            for (int i = 0; i < slots.Length; i++) slots[i] = material;
            renderer.sharedMaterials = slots;

            Active.Add(applied);
            if (!applied.UsesShader) EnsureDriver();
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("cursed " + look + ": could not apply the look to '" + renderer.name + "': " + error);
            return false;
        }
    }

    /// <summary>What drives the renderer now: the shader name, "fallback", or "none".</summary>
    internal static string ModeOf(Renderer renderer)
    {
        var applied = Find(renderer);
        if (applied == null) return "none";
        return applied.UsesShader ? Looks[(int)applied.Look].ShaderName : "fallback";
    }

    /// <summary>Puts the renderer's own materials and mesh back and drops what the look made.</summary>
    internal static void Release(Renderer renderer)
    {
        var applied = Find(renderer);
        if (applied == null) return;
        Active.Remove(applied);
        Dispose(applied, restore: true);
    }

    // ---- bundle -----------------------------------------------------------------------------------------------

    private static Shader? ShaderFor(CursedLook look)
    {
        EnsureLoaded();
        var shader = Shaders[(int)look];
        if (shader == null)
        {
            string name = Looks[(int)look].ShaderName;
            bool unloaded = !ReferenceEquals(shader, null);
            WarnOnce(name, "cursed " + look + ": shader '" + name + "' is not available" + (unloaded ? " (it was loaded and has been unloaded since)" : "")
                           + ", using the script-driven fallback.");
        }
        return shader;
    }

    private static void EnsureLoaded()
    {
        if (_loadTried) return;
        _loadTried = true;
        try
        {
            var assembly = typeof(CursedShaders).Assembly;
            if (assembly.GetManifestResourceInfo(BundleResource) == null)
            {
                Mod.Warn("cursed shaders: the bundle '" + BundleResource + "' is not embedded in this build (Assets/Bundles/cursedlooks missing at build time); all looks use their fallback.");
                return;
            }
            var bundle = AssetLoader.GetAssetBundleFromStream(BundleResource, assembly);
            var all = bundle.LoadAllAssets<Shader>();
            var found = new List<string>();
            if (all != null)
            {
                foreach (var shader in all)
                {
                    if (shader == null) continue;
                    for (int i = 0; i < Looks.Length; i++)
                    {
                        if (shader.name != Looks[i].ShaderName) continue;
                        if (!shader.isSupported)
                        {
                            Mod.Warn("cursed shaders: '" + shader.name + "' loaded but this GPU or pipeline does not support it.");
                            continue;
                        }
                        // A shader no material uses yet would go with the next scene change's unload of unused assets.
                        shader.hideFlags |= HideFlags.DontUnloadUnusedAsset;
                        Shaders[i] = shader;
                        found.Add(shader.name);
                    }
                }
            }
            if (found.Count > 0) Mod.Log("cursed shaders: bundle loaded, shaders " + string.Join(", ", found) + ".");
            else Mod.Warn("cursed shaders: the bundle loaded but holds none of the five shaders; all looks use their fallback.");
        }
        catch (Exception error)
        {
            Mod.Warn("cursed shaders: the bundle '" + BundleResource + "' did not load (" + error.Message + "); all looks use their fallback.");
        }
    }

    private static void WarnOnce(string key, string message)
    {
        if (Warned.Add(key)) Mod.Warn(message);
    }

    // ---- materials --------------------------------------------------------------------------------------------

    private static Material[] CopyMaterials(Renderer renderer)
    {
        var shared = renderer.sharedMaterials;
        var copy = new Material[shared == null ? 0 : shared.Length];
        for (int i = 0; i < copy.Length; i++) copy[i] = shared![i];
        return copy;
    }

    private static Material BuildShaderMaterial(Shader shader, Material? source, CursedLook look)
    {
        var info = Looks[(int)look];
        var material = new Material(shader) { name = "Based_Cursed_" + look };
        CopyLook(source, material, info, "_MainTex", "_Color");
        // FalseWindow shows the renderer's texture as its picture; without one it draws the night street.
        if (look == CursedLook.FalseWindow && info.KeepTexture && source != null && ReadTexture(source) != null)
            material.SetFloat("_UseTexture", 1f);
        return material;
    }

    private static Material? BuildFallbackMaterial(Material? source, CursedLook look, Applied applied)
    {
        var info = Looks[(int)look];
        var vanilla = Shader.Find(VanillaShader);
        Material material;
        if (vanilla != null)
        {
            material = new Material(vanilla) { name = "Based_CursedFallback_" + look };
            CopyLook(source, material, info, "_BaseMap", "_BaseColor");
            material.SetFloat("_Smoothness", 0.1f);
            material.EnableKeyword("_EMISSION");
        }
        else if (source != null)
        {
            WarnOnce(VanillaShader, "cursed " + look + ": the vanilla shader '" + VanillaShader + "' is not loaded; the fallback drives a copy of the renderer's own material.");
            material = new Material(source) { name = "Based_CursedFallback_" + look };
        }
        else
        {
            Mod.Warn("cursed " + look + ": no vanilla shader '" + VanillaShader + "' and no source material; nothing to apply.");
            return null;
        }

        applied.Filter = look is CursedLook.Breathe or CursedLook.FleshNoise ? applied.Renderer.GetComponent<MeshFilter>() : null;
        if (applied.Filter != null) PrepareMesh(applied);
        else if (look is CursedLook.Breathe or CursedLook.FleshNoise)
            Mod.Warn("cursed " + look + ": '" + applied.Renderer.name + "' has no MeshFilter, the fallback skips the vertex jitter.");
        return material;
    }

    // Copies the renderer's main texture and colour where the look keeps them, else sets the look's own colour.
    private static void CopyLook(Material? source, Material target, LookInfo info, string textureProperty, string colourProperty)
    {
        Color colour = info.FallbackColour;
        if (source != null && info.KeepColour)
        {
            if (source.HasProperty("_BaseColor")) colour = source.GetColor("_BaseColor");
            else if (source.HasProperty("_Color")) colour = source.GetColor("_Color");
        }
        target.SetColor(colourProperty, colour);
        if (source != null && info.KeepTexture)
        {
            var texture = ReadTexture(source);
            if (texture != null) target.SetTexture(textureProperty, texture);
        }
    }

    private static Texture? ReadTexture(Material source)
    {
        if (source.HasProperty("_BaseMap")) return source.GetTexture("_BaseMap");
        if (source.HasProperty("_MainTex")) return source.GetTexture("_MainTex");
        return null;
    }

    private static void PrepareMesh(Applied applied)
    {
        var filter = applied.Filter!;
        var mesh = filter.sharedMesh;
        if (mesh == null || !mesh.isReadable)
        {
            Mod.Warn("cursed " + applied.Look + ": the mesh of '" + applied.Renderer.name + "' is missing or not readable, the fallback skips the vertex jitter.");
            applied.Filter = null;
            return;
        }
        applied.OriginalMesh = mesh;
        applied.OwnMesh = Object.Instantiate(mesh);
        applied.OwnMesh.name = mesh.name + "_cursed";
        applied.BaseVertices = applied.OwnMesh.vertices;
        applied.Normals = applied.OwnMesh.normals;
        filter.sharedMesh = applied.OwnMesh;
    }

    // ---- fallback driver --------------------------------------------------------------------------------------

    private static void EnsureDriver()
    {
        if (_driver != null) return;
        try
        {
            _driver = new GameObject("BasedCursedLooks");
            Object.DontDestroyOnLoad(_driver);
            _driver.AddComponent<CursedLookDriver>();
            Mod.Log("cursed shaders: fallback driver started.");
        }
        catch (Exception error)
        {
            Mod.Error("cursed shaders: the fallback driver could not start, fallback looks stay still: " + error);
            if (_driver != null) Object.Destroy(_driver);
            _driver = null;
        }
    }

    internal static void Tick()
    {
        float time = Time.time;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var applied = Active[i];
            if (applied.Renderer == null)
            {
                Active.RemoveAt(i);
                Dispose(applied, restore: false);
                continue;
            }
            if (applied.UsesShader || applied.Broken) continue;
            try { Drive(applied, time); }
            catch (Exception error)
            {
                applied.Broken = true;
                Mod.Error("cursed " + applied.Look + ": the fallback on '" + applied.Renderer.name + "' stopped: " + error);
            }
        }
    }

    private static void Drive(Applied applied, float time)
    {
        var material = applied.Own!;
        bool step = time >= applied.NextJitter;
        if (step) applied.NextJitter = time + JitterStep;
        // Stepped noise, new every jitter frame.
        float stepNoise = Mathf.Abs(Mathf.Sin(Mathf.Floor(time / JitterStep) * 12.9898f));

        switch (applied.Look)
        {
            case CursedLook.Breathe:
                SetEmission(material, new Color(0.35f, 0.08f, 0.06f) * (0.5f + 0.5f * Mathf.Sin(time * 0.9f)));
                if (step) JitterMesh(applied, time, 0.03f, breathe: true);
                break;
            case CursedLook.Eyes:
                material.SetTextureOffset("_BaseMap", new Vector2(time * 0.05f, time * 0.02f));
                SetEmission(material, new Color(0.45f, 0.40f, 0.06f) * (0.5f + 0.5f * Mathf.Sin(time * 1.7f)));
                break;
            case CursedLook.FalseWindow:
                material.SetTextureOffset("_BaseMap", new Vector2(time * 0.03f, time * 0.012f));
                SetEmission(material, new Color(0.18f, 0.24f, 0.34f) * (0.6f + 0.4f * stepNoise));
                break;
            case CursedLook.Corner:
                applied.Renderer.enabled = SeenAtEdge(applied.Renderer, stepNoise);
                break;
            case CursedLook.FleshNoise:
                if (step)
                {
                    material.SetTextureOffset("_BaseMap", new Vector2(stepNoise, Mathf.Abs(Mathf.Sin(time * 91.7f))));
                    SetEmission(material, new Color(0.5f, 0.2f, 0.18f) * stepNoise);
                    JitterMesh(applied, time, 0.008f, breathe: false);
                }
                break;
        }
    }

    private static void SetEmission(Material material, Color colour) => material.SetColor("_EmissionColor", colour);

    // Breathe moves the vertices along their normals with a slow sine; the jitter variant moves them by noise.
    private static void JitterMesh(Applied applied, float time, float amplitude, bool breathe)
    {
        var mesh = applied.OwnMesh;
        var baseVertices = applied.BaseVertices;
        var normals = applied.Normals;
        if (mesh == null || baseVertices == null || normals == null) return;
        var moved = new Vector3[baseVertices.Length];
        for (int i = 0; i < moved.Length; i++)
        {
            float swell = breathe
                ? Mathf.Sin(time * 0.9f + Vector3.Dot(baseVertices[i], new Vector3(0.9f, 1.3f, 0.7f)) * 1.5f)
                : Mathf.Sin(Mathf.Floor(time / JitterStep) * 12.9898f + i * 78.233f);
            moved[i] = baseVertices[i] + normals[i] * (swell * amplitude);
        }
        mesh.vertices = moved;
        mesh.RecalculateBounds();
    }

    // Visible past 25 degrees off the view axis, flickering between 14 and 25, hidden inside 14.
    private static bool SeenAtEdge(Renderer renderer, float stepNoise)
    {
        var camera = Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.PlayerScripts.PlayerCamera>.Instance;
        if (camera == null) return true;
        var toRenderer = renderer.bounds.center - camera.transform.position;
        float angle = Vector3.Angle(camera.transform.forward, toRenderer);
        if (angle >= 25f) return true;
        if (angle <= 14f) return false;
        return stepNoise < (angle - 14f) / 11f;
    }

    // ---- cleanup ----------------------------------------------------------------------------------------------

    private static Applied? Find(Renderer renderer)
    {
        if (renderer == null) return null;
        foreach (var applied in Active)
            if (applied.Renderer != null && applied.Renderer.Pointer == renderer.Pointer) return applied;
        return null;
    }

    private static void Dispose(Applied applied, bool restore)
    {
        if (restore && applied.Renderer != null)
        {
            applied.Renderer.sharedMaterials = applied.Originals;
            applied.Renderer.enabled = true;
            if (applied.Filter != null && applied.OriginalMesh != null) applied.Filter.sharedMesh = applied.OriginalMesh;
        }
        if (applied.Own != null) Object.Destroy(applied.Own);
        if (applied.OwnMesh != null) Object.Destroy(applied.OwnMesh);
        applied.Own = null;
        applied.OwnMesh = null;
    }
}

/// <summary>Calls the fallback tick once per frame. Carries no state, so it has nothing to inject but Update.</summary>
[RegisterTypeInIl2Cpp]
public sealed class CursedLookDriver : MonoBehaviour
{
    public CursedLookDriver(IntPtr pointer) : base(pointer) { }

    public void Update() => CursedShaders.Tick();
}
