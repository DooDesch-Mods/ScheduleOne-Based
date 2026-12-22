using System.IO;
using System.Reflection;
using Based.Content.MotelRoom;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapExpansions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// What the crew leaves in the niche of the cellar's east wall: burnt-down candles on the sill and the year 1971 scratched
// into a slab of plaster. Every peer places its own; nothing of it collides, is used or synced. In the finished cellar the
// sack of rye stands beside them (RyeSack). The same tick wakes trash that hangs in the air of the stair's opening after the barn's
// floor went.
internal static class BarnCellarFinds
{
    private const string Resource = "Based.Assets.barn-niche-1971.png";
    private const float CheckInterval = 1f;
    private static readonly Bounds Shaft = SiteKit.BoundsOf(184.3f, BarnCellar.Floor, -5.4f, 188.2f, .45f, -4.1f);

    // Along the niche (z), depth from the wall's face, radius and height of each candle's rest; wax runs out under it.
    private static readonly (float Z, float Depth, float Radius, float Height, float Puddle)[] Candles =
    {
        (-11.41f, .17f, .030f, .105f, .055f), (-11.30f, .11f, .027f, .045f, .060f), (-11.18f, .19f, .032f, .024f, .070f),
        (-11.05f, .23f, .028f, .150f, .055f), (-10.98f, .11f, .031f, .070f, .058f)
    };

    private static GameObject? _root, _sack;
    private static Texture2D? _texture;
    private static float _next;
    private static bool _failed;

    internal static void Tick()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        string? state = MapExpansionsApi.IsWorldStateApplied(BarnDefinition.CellarExpansionId)
            ? MapExpansionsApi.GetWorldState(BarnDefinition.CellarExpansionId) : null;
        bool open = state is BarnCellar.DigState or BarnCellar.WallsState or BarnCellar.CompleteState;
        if (open) MotelCellarTrash.Wake(Shaft.Contains, "Barn cellar");
        BarnCellarLook.Tick(open);
        TickSack(state == BarnCellar.CompleteState);
        bool wanted = state is BarnCellar.WallsState or BarnCellar.CompleteState;
        if (!wanted)
        {
            if (_root != null) { Mod.Log("Barn cellar niche cleared: no niche stands on this peer."); Object.Destroy(_root); }
            _root = null;
            return;
        }
        if (_root != null || _failed) return;
        _root = Build();
        if (_root == null) _failed = true;
        else
        {
            BarnCellarLook.OwnAll(_root);
            Mod.Log("Barn cellar niche dressed: " + Candles.Length + " candles, the year " + (_texture != null ? "on its slab." : "is missing."));
        }
    }

    private static void TickSack(bool wanted)
    {
        if (wanted == (_sack != null)) return;
        if (!wanted)
        {
            Object.Destroy(_sack);
            _sack = null;
            return;
        }
        _sack = new GameObject("Based_BarnCellarSack");
        RyeSack.Build(_sack.transform);
        BarnCellarLook.OwnAll(_sack);
        Mod.Log("Barn cellar: the sack of rye stands in the niche" + (RyeSack.Empty ? ", empty for today." : "."));
    }

    private static GameObject? Build()
    {
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null)
        {
            Mod.Warn("Barn cellar niche stays empty: the URP Lit shader is not loaded.");
            return null;
        }
        Material Flat(string name, Color color, float smoothness)
        {
            var material = new Material(lit) { name = name };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", smoothness);
            return material;
        }
        var root = new GameObject("Based_BarnCellarNiche");
        var wax = Flat("Based_NicheWax", new Color(.70f, .63f, .48f), .35f);
        var wick = Flat("Based_NicheWick", new Color(.05f, .045f, .04f), .1f);
        // The sill's top, a little over the niche's lower edge.
        const float sill = BarnCellar.NicheBottom + .012f;
        foreach (var (z, depth, radius, height, puddle) in Candles)
        {
            var foot = new Vector3(BarnCellar.East + depth, sill, z);
            Part(root, PrimitiveType.Cylinder, wax, foot + Vector3.up * (height * .5f - .002f), new Vector3(radius * 2f, height * .5f, radius * 2f));
            // The run-out wax is a flat dome, sunk to its middle in the sill.
            Part(root, PrimitiveType.Sphere, wax, foot, new Vector3(puddle * 2f, .022f, puddle * 1.7f));
            Part(root, PrimitiveType.Sphere, wax, foot + new Vector3(-puddle * .5f, 0f, puddle * .45f), new Vector3(puddle * 1.1f, .014f, puddle * 1.2f));
            Part(root, PrimitiveType.Cylinder, wick, foot + Vector3.up * (height + .008f), new Vector3(.005f, .011f, .005f));
        }
        var texture = LoadTexture();
        if (texture == null) return root;
        var plaster = Flat("Based_NichePlaster", Color.white, .05f);
        plaster.mainTexture = texture;
        plaster.SetTexture("_BaseMap", texture);
        // The slab leans on the niche's back wall. A quad's visible side looks down its own -z, here towards the room.
        const float width = .46f, tall = .24f, thick = .02f;
        var slab = new GameObject("Slab");
        slab.transform.SetParent(root.transform, false);
        slab.transform.SetPositionAndRotation(new Vector3(BarnCellar.NicheBack - .045f, BarnCellar.NicheBottom + .012f + .30f, -11.24f), Quaternion.Euler(6f, 90f, 1.5f));
        var face = Part(slab, PrimitiveType.Quad, plaster, Vector3.zero, new Vector3(width, tall, 1f));
        face.transform.localPosition = new Vector3(0f, 0f, -thick * .5f - .0008f);
        var body = Part(slab, PrimitiveType.Cube, Flat("Based_NicheSlab", new Color(.42f, .39f, .34f), .05f), Vector3.zero, new Vector3(width, tall, thick));
        body.transform.localPosition = Vector3.zero;
        return root;
    }

    private static GameObject Part(GameObject parent, PrimitiveType shape, Material material, Vector3 at, Vector3 scale)
    {
        var part = GameObject.CreatePrimitive(shape);
        Object.Destroy(part.GetComponent<Collider>());
        part.transform.SetParent(parent.transform, false);
        part.transform.localPosition = at;
        part.transform.localScale = scale;
        part.GetComponent<MeshRenderer>().sharedMaterial = material;
        return part;
    }

    private static Texture2D? LoadTexture()
    {
        if (_texture != null) return _texture;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource);
        if (stream == null)
        {
            Mod.Warn("Barn cellar niche has no year: the resource " + Resource + " is missing.");
            return null;
        }
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        if (!ImageConversion.LoadImage(texture, (Il2CppStructArray<byte>)buffer.ToArray(), false))
        {
            Mod.Warn("Barn cellar niche has no year: its texture could not be decoded.");
            Object.Destroy(texture);
            return null;
        }
        texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return _texture = texture;
    }

    // A new scene destroys the niche's things; the next tick builds them again.
    internal static void Reset()
    {
        _root = _sack = null;
        RyeSack.Reset();
        _failed = false;
        _next = 0;
        BarnCellarLook.Reset();
    }
}
