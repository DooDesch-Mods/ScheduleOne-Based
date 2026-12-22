using Based.Core;
using Based.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The lair's props as models from the Secret D bundle (group "corner", Art/SecretD/corner). Each part returns false when
// its model is missing, and the primitive builder of that part runs instead. Places and sizes are the primitives' own.
internal static partial class MotelVanceCorner
{
    private const string Group = "corner";
    // The dug walls (MotelCellarLiner) stand up to 7.5 cm in front of the cellar's west and north faces.
    private const float WestWallFront = -73.80f, NorthWallFront = 86.32f + MotelCellar.NorthShift;
    private static int _models;
    private static bool _photoLogged;

    // Fronts are modelled facing Blender -Y, which arrives as the object's +Z; these props face the room, so -Z. The wall
    // spoon's bowl lies on Blender +Y: turned the same way, the bowl goes into the wall along its placed forward.
    private static readonly HashSet<string> FacingRoom = new() { "crt_tv", "shelf", "jar", "polaroid", "spoon" };

    private static GameObject? Model(string name, Transform root, Vector3 pos, Quaternion rot, Vector3? scale = null, bool shadow = true)
    {
        if (FacingRoom.Contains(name)) rot *= Quaternion.Euler(0f, 180f, 0f);
        var go = SecretDAssets.Spawn(Group, name, root, pos, rot, scale);
        if (go == null) return null;
        Prepare(go, shadow);
        return go;
    }

    private static GameObject? ModelPart(GameObject placed, string main, string part, bool shadow = false)
    {
        var go = SecretDAssets.Part(placed, Group, main, part);
        if (go == null) return null;
        Prepare(go, shadow);
        return go;
    }

    // Props get no colliders of their own (the boxes below stand in where the player could walk into one).
    private static void Prepare(GameObject go, bool shadow)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            r.shadowCastingMode = shadow ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
        _props++;
        _models++;
    }

    private static void BoxCollider(Transform root, string name, Vector3 centre, Vector3 size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.position = centre;
        go.AddComponent<BoxCollider>().size = size;
    }

    private static bool ModelMattress(Transform root)
    {
        if (Model("mattress", root, new Vector3(-73.4f, Floor, 84.825f), Quaternion.identity) == null) return false;
        BoxCollider(root, "MattressCollider", new Vector3(-73.4f, Floor + .09f, 84.825f), new Vector3(.9f, .18f, 1.85f));
        return true;
    }

    private static bool ModelBuckets(Transform root)
    {
        var open = Model("bucket_open", root, new Vector3(-73.6f, Floor, 86.15f + MotelCellar.NorthShift), Quaternion.Euler(0f, 20f, 0f));
        var lid = Model("bucket_lid", root, new Vector3(-73.25f, Floor, 86.15f + MotelCellar.NorthShift), Quaternion.Euler(0f, -35f, 0f));
        if (open == null || lid == null)
        {
            if (open != null) Object.Destroy(open);
            if (lid != null) Object.Destroy(lid);
            return false;
        }
        if (ModelPart(open, "bucket_open", "bucket_sludge") == null) Mod.Warn("Motel Vance corner: the open bucket has no sludge model.");
        float[] xs = { -73.6f, -73.25f };
        int[] flyCount = { 6, 5 };
        for (int i = 0; i < xs.Length; i++)
            for (int f = 0; f < flyCount[i]; f++)
            {
                var centre = new Vector3(xs[i], Floor + .47f + Rf(-.03f, .05f), 86.15f + MotelCellar.NorthShift);
                var fly = Model("fly", root, centre, Quaternion.Euler(0f, Rf(0f, 360f), 0f), shadow: false);
                if (fly == null)
                {
                    Mod.Warn("Motel Vance corner: no fly model; the buckets have no flies.");
                    return true;
                }
                Flies.Add(new Fly { Body = fly.transform, Centre = centre, Phase = Rf(0f, 6.28f), Speed = Rf(3f, 7f), Radius = Rf(.05f, .14f) });
            }
        return true;
    }

    private static bool ModelShelf(Transform root)
    {
        if (Model("shelf", root, new Vector3(-70f, Floor, 86.25f + MotelCellar.NorthShift), Quaternion.identity) == null) return false;
        BoxCollider(root, "ShelfCollider", new Vector3(-70f, -1.675f, 86.25f + MotelCellar.NorthShift), new Vector3(1.4f, 1.45f, .3f));

        float[] tops = { -1.985f, -1.535f, -1.085f };
        int year = 1995;
        Material? labelBase = null, glassLook = null;
        for (int b = 0; b < tops.Length; b++)
            for (int j = 0; j < 10; j++, year++)
            {
                var at = new Vector3(-70.6f + j * .133f + Rf(-.004f, .004f), tops[b], 86.17f + MotelCellar.NorthShift + Rf(-.012f, .012f));
                var jar = Model("jar", root, at, Quaternion.Euler(0f, Rf(-8f, 8f), 0f), shadow: false);
                if (jar == null) return true;
                var slot = new List<GameObject> { jar };
                ShelfJars[(b, j)] = slot;
                var lid = ModelPart(jar, "jar", "jar_lid");
                if (lid != null) slot.Add(lid);
                var label = ModelPart(jar, "jar", "jar_label");
                if (label != null) slot.Add(label);
                var labelRenderer = label != null ? label.GetComponentInChildren<Renderer>() : null;
                if (labelRenderer != null)
                {
                    labelBase ??= labelRenderer.sharedMaterial;
                    labelRenderer.sharedMaterial = LabelCell(labelBase, year);
                }
                for (int k = 0; k < 3; k++)
                {
                    var tooth = Model(k % 2 == 0 ? "tooth_molar" : "tooth_incisor", root,
                        at + new Vector3(Rf(-.014f, .014f), .009f + k * .004f, Rf(-.014f, .014f)),
                        Quaternion.Euler(Rf(0f, 90f), Rf(0f, 180f), Rf(0f, 90f)), Vector3.one * .8f, shadow: false);
                    if (tooth == null) break;
                    slot.Add(tooth);
                }
                glassLook ??= _jarGlass ??= JarGlass(jar.GetComponentInChildren<MeshRenderer>());
                _jarLabel ??= labelBase;
                var glass = jar.GetComponentInChildren<MeshRenderer>();
                if (glass != null && glassLook != null)
                {
                    glass.sharedMaterial = glassLook;
                    glass.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        return true;
    }

    private static Material? _jarGlass, _jarLabel;
    // The shelf's jars and their teeth by board (0 bottom) and place from the west; a quest jar takes one of these places.
    private static readonly Dictionary<(int Board, int Place), List<GameObject>> ShelfJars = new();

    /// <summary>Hides or shows the shelf's jar at a place, while one of the hidden quest's jars stands there.</summary>
    /// <summary>True once the shelf's jars are built, so a jar can take a place on it.</summary>
    internal static bool ShelfReady => ShelfJars.Count > 0;

    internal static void ShelfJar(int board, int place, bool shown)
    {
        if (!ShelfJars.TryGetValue((board, place), out var slot))
        {
            Mod.Warn("Motel Vance corner: no shelf jar at board " + board + ", place " + place + " to " + (shown ? "show" : "hide") + ".");
            return;
        }
        foreach (var go in slot)
            if (go != null) go.SetActive(shown);
    }

    /// <summary>
    /// One of the shelf's jars for Mr. Vance's hidden quest, standing at <paramref name="at"/> (its foot) under
    /// <paramref name="parent"/>: the same model, lid and dirty glass, teeth like the shelf's jars, the ware itself inside
    /// (<paramref name="wareId"/>: Cave Candy's donuts, Spoon Dust's pills, Wall Sweat as a thick dark mass) and the label
    /// <paramref name="label"/>. Null when the jar model is missing.
    /// </summary>
    internal static GameObject? QuestJar(Transform parent, Vector3 at, Texture2D? label, string wareId, Color tint)
    {
        _lit ??= Shader.Find("Universal Render Pipeline/Lit");
        var jar = Model("jar", parent, at, Quaternion.Euler(0f, Rf(-6f, 6f), 0f), shadow: false);
        if (jar == null) return null;
        ModelPart(jar, "jar", "jar_lid");
        var glass = jar.GetComponentInChildren<MeshRenderer>();
        _jarGlass ??= JarGlass(glass);
        if (glass != null && _jarGlass != null) glass.sharedMaterial = _jarGlass;
        var labelPart = ModelPart(jar, "jar", "jar_label");
        var labelRenderer = labelPart != null ? labelPart.GetComponentInChildren<Renderer>() : null;
        if (labelRenderer != null && label != null)
        {
            var m = new Material(_jarLabel ?? labelRenderer.sharedMaterial) { name = "Based_VanceQuestJarLabel_" + label.name };
            m.SetTexture("_BaseMap", label);
            m.SetTextureScale("_BaseMap", Vector2.one);
            m.SetTextureOffset("_BaseMap", Vector2.zero);
            Assets.Add(m);
            labelRenderer.sharedMaterial = m;
        }
        else Mod.Warn("Motel Vance corner: quest jar label " + (labelRenderer == null ? "part missing" : "texture missing") + "; the jar shows the model's own label.");

        var bounds = glass != null ? glass.bounds : new Bounds(at + new Vector3(0f, .045f, 0f), new Vector3(.06f, .09f, .06f));
        float radius = Mathf.Min(bounds.size.x, bounds.size.z) * .39f, floor = bounds.min.y + bounds.size.y * .05f;
        var rng = new System.Random(wareId.Sum(c => c));
        float R(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
        for (int k = 0; k < 3; k++)
        {
            var tooth = Model(k % 2 == 0 ? "tooth_molar" : "tooth_incisor", parent,
                new Vector3(bounds.center.x + R(-.012f, .012f), floor + .002f + k * .003f, bounds.center.z + R(-.012f, .012f)),
                Quaternion.Euler(R(0f, 90f), R(0f, 180f), R(0f, 90f)), Vector3.one * .8f, shadow: false);
            if (tooth == null) break;
        }

        string what;
        // Wall Sweat and the nail clippings have no piece model: they fill the jar as a mass.
        var piece = wareId == MotelVanceWares.WallSweat || wareId == "nails" ? null : MotelVanceWares.Piece(wareId);
        if (piece.HasValue)
        {
            var mesh = piece.Value.Mesh;
            var material = piece.Value.Material;
            bool donut = wareId == MotelVanceWares.CaveCandy;
            float size = donut ? .019f : .0095f;
            int count = donut ? 12 : 34, perLayer = donut ? 4 : 9;
            float scale = size / Mathf.Max(.0001f, Mathf.Max(mesh.bounds.size.x, Mathf.Max(mesh.bounds.size.y, mesh.bounds.size.z)));
            for (int i = 0; i < count; i++)
            {
                float angle = R(0f, Mathf.PI * 2f), reach = Mathf.Sqrt(R(0f, 1f)) * (radius - size * .5f);
                var go = new GameObject("Ware");
                go.transform.SetParent(parent, false);
                go.transform.position = new Vector3(bounds.center.x + Mathf.Cos(angle) * reach,
                    floor + size * .45f + (i / perLayer) * size * .62f + R(0f, size * .2f), bounds.center.z + Mathf.Sin(angle) * reach);
                go.transform.rotation = Quaternion.Euler(R(0f, 360f), R(0f, 360f), R(0f, 360f));
                go.transform.localScale = Vector3.one * scale;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            what = count + " pieces of " + mesh.name;
        }
        else
        {
            // Wall Sweat (its ware is a canister) and any ware whose model is missing: a thick, glossy liquid.
            bool sweat = wareId == MotelVanceWares.WallSweat;
            float height = bounds.size.y * (sweat ? .42f : .5f);
            var mass = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            mass.name = "Based_VanceQuestJarLiquid";
            Object.Destroy(mass.GetComponent<Collider>());
            mass.transform.SetParent(parent, false);
            mass.transform.position = new Vector3(bounds.center.x, floor + height / 2f, bounds.center.z);
            mass.transform.rotation = Quaternion.identity;
            mass.transform.localScale = new Vector3(radius * 2f, height / 2f, radius * 2f);
            var renderer = mass.GetComponent<MeshRenderer>();
            var colour = sweat ? new Color(.42f, .27f, .05f, .88f) : new Color(tint.r, tint.g, tint.b, .88f);
            renderer.sharedMaterial = Liquid(colour) ?? Lit("Based_VanceQuestJarMass", colour, .9f);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            what = sweat ? "a thick amber liquid" : "a liquid in the ware's colour (no ware model)";
        }
        Mod.Log("Motel Vance corner: quest jar of " + wareId + " filled with " + what + " and three teeth.");
        return jar;
    }

    // A see-through, glossy liquid made like the jar glass, drawn before the glass so it shows through it.
    private static Material? Liquid(Color colour)
    {
        if (_jarGlass == null)
        {
            Mod.Warn("Motel Vance corner: no jar glass to make the liquid from; the liquid is opaque.");
            return null;
        }
        var m = new Material(_jarGlass) { name = "Based_VanceQuestJarLiquid" };
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
        m.SetColor("_BaseColor", colour);
        m.SetFloat("_Smoothness", .92f);
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 1;
        Assets.Add(m);
        return m;
    }

    // Dirty see-through glass on the game's Lit shader, so the teeth inside and the year label read from the room.
    internal static Material? JarGlass(Renderer? renderer)
    {
        if (renderer == null || renderer.sharedMaterial == null)
        {
            Mod.Warn("Motel Vance corner: the jar model has no glass renderer; the jars stay opaque.");
            return null;
        }
        var m = new Material(renderer.sharedMaterial) { name = "Based_VanceJarGlass" };
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_Smoothness", .7f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.DisableKeyword("_ALPHATEST_ON");
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        var tint = m.GetColor("_BaseColor");
        m.SetColor("_BaseColor", new Color(tint.r * .8f, tint.g * .85f, tint.b * .7f, .38f));
        Assets.Add(m);
        Mod.Log("Motel Vance corner: jars are see-through glass.");
        return m;
    }

    // One cell of the label atlas: 6 columns by 5 rows, 1995 top left, row by row (the bundle's table says so).
    private static Material LabelCell(Material atlas, int year)
    {
        var table = SecretDAssets.Entry(atlas.name.Replace("Based_SecretD_", ""), "atlas");
        int cols = table?["cols"] != null ? (int)table["cols"]! : 6, rows = table?["rows"] != null ? (int)table["rows"]! : 5;
        int first = table?["first"] != null ? (int)table["first"]! : 1995;
        int cell = Mathf.Clamp(year - first, 0, cols * rows - 1);
        var m = new Material(atlas) { name = "Based_VanceJarLabel" + year };
        if (m.GetTexture("_BaseMap") == null)
        {
            var sheet = SecretDAssets.Texture("jar_labels");
            if (sheet != null) m.SetTexture("_BaseMap", sheet);
            else Mod.Warn("Motel Vance corner: the jar label atlas is missing; labels show their base colour.");
        }
        m.SetTextureScale("_BaseMap", new Vector2(1f / cols, 1f / rows));
        m.SetTextureOffset("_BaseMap", new Vector2((cell % cols) / (float)cols, 1f - (cell / cols + 1) / (float)rows));
        Assets.Add(m);
        return m;
    }

    private static bool ModelRats(Transform root)
    {
        // Dropped where he finished them along the north wall: a loose heap of two near his bed, the rest strewn and turned
        // every way, none in line with the next.
        (float X, float Z, float Yaw, float Size)[] rats =
        {
            (-71.86f, 85.62f + MotelCellar.NorthShift, 35f, .62f), (-71.72f, 85.71f + MotelCellar.NorthShift, 160f, .7f), (-71.41f, 85.48f + MotelCellar.NorthShift, 250f, .84f), (-71.18f, 85.69f + MotelCellar.NorthShift, 95f, .66f),
            (-70.97f, 85.36f + MotelCellar.NorthShift, 300f, .92f), (-70.71f, 85.58f + MotelCellar.NorthShift, 20f, .76f), (-71.55f, 85.25f + MotelCellar.NorthShift, 205f, .58f)
        };
        for (int i = 0; i < rats.Length; i++)
        {
            var (x, z, yaw, s) = rats[i];
            if (Model("rat_skeleton", root, new Vector3(x, Floor, z), Quaternion.Euler(0f, yaw + Rf(-8f, 8f), 0f), Vector3.one * s, shadow: false) == null)
                return i > 0;
        }
        return true;
    }

    private static bool ModelSpoons(Transform root)
    {
        // Stuck into the north wall up to the handle, right of the tally: the bowl is in the clay, the handle stands out
        // and a little up.
        var stuck = MotelCellarLiner.Surface(new Vector3(-71.25f, -.85f, 85.6f), Vector3.forward, out var onWall)
            ? onWall + Vector3.back * .11f
            : new Vector3(-71.25f, -.85f, NorthWallFront - .11f);
        var wall = Model("spoon", root, stuck, Quaternion.LookRotation(new Vector3(0f, -.18f, 1f)));
        if (wall == null) return false;
        var baseAt = new Vector3(-72.7f, Floor + .004f, 83.6f);
        Vector2[] offsets = { new(-.2f, 0f), new(.15f, .1f), new(-.05f, -.15f), new(.25f, -.05f) };
        foreach (var o in offsets)
            Model("spoon_bent", root, baseAt + new Vector3(o.x, 0f, o.y), Quaternion.Euler(0f, Rf(0f, 360f), 0f), shadow: false);
        Vector3[] foilAt = { new(-72.75f, Floor + .002f, 83.5f), new(-72.5f, Floor + .002f, 83.72f), new(-72.95f, Floor + .002f, 83.68f) };
        foreach (var at in foilAt) Model("foil", root, at, Quaternion.Euler(0f, Rf(0f, 360f), 0f), shadow: false);
        return true;
    }

    // The frame model replaces the primitive frame; the photo is put on the model's photo window.
    private static bool ModelPolaroid(Transform pol, Texture2D photo, float scale)
    {
        var frame = Model("polaroid", pol, pol.position, pol.rotation, Vector3.one * scale, shadow: false);
        if (frame == null) return false;
        var window = ModelPart(frame, "polaroid", "polaroid_photo");
        var renderer = window != null ? window.GetComponentInChildren<Renderer>() : null;
        if (renderer == null)
        {
            Mod.Warn("Motel Vance corner: the polaroid model has no photo window; the photo goes on a quad.");
            return false;
        }
        var m = new Material(renderer.sharedMaterial) { name = "Based_VancePhoto_" + photo.name };
        m.SetTexture("_BaseMap", photo);
        m.SetColor("_BaseColor", Color.white);
        // The photos give no light of their own: outside the lamp's pool they sink into the dark like the wall.
        m.DisableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.black);
        Assets.Add(m);
        renderer.sharedMaterial = m;
        if (!_photoLogged)
        {
            // Which way the window's lit side points, against the room side of the frame: a window lit from behind reads black.
            _photoLogged = true;
            var mesh = window!.GetComponentInChildren<MeshFilter>()?.sharedMesh;
            var normal = mesh != null && mesh.normals.Length > 0 ? renderer.transform.TransformDirection(mesh.normals[0]).normalized : Vector3.zero;
            var room = -pol.forward;
            Mod.Log("Motel Vance corner: polaroid photo window normal " + normal.ToString("F2") + ", room side " + room.ToString("F2")
                + ", dot " + Vector3.Dot(normal, room).ToString("F2") + ", window " + (renderer.bounds.center - pol.position).ToString("F3")
                + " from the frame, photo " + photo.width + "x" + photo.height + ", base map " + (m.GetTexture("_BaseMap")?.name ?? "none") + ".");
        }
        return true;
    }

    // The TV body and its screen; the static covers the model's whole screen.
    private static bool ModelTv(Transform tv, Material screenMat, out Vector3 screenCentre)
    {
        screenCentre = Vector3.zero;
        var body = Model("crt_tv", tv, TvAt, Quaternion.identity);
        if (body == null) return false;
        var screen = ModelPart(body, "crt_tv", "crt_screen");
        var renderer = screen != null ? screen.GetComponentInChildren<Renderer>() : null;
        if (renderer == null)
        {
            Mod.Warn("Motel Vance corner: the TV model has no screen; it stays dark.");
            return true;
        }
        renderer.sharedMaterial = screenMat;
        var bounds = renderer.bounds;
        screenCentre = new Vector3(bounds.center.x, bounds.center.y, bounds.min.z);
        BoxCollider(tv, "TvCollider", TvAt + new Vector3(0f, .225f, 0f), new Vector3(.5f, .45f, .45f));
        return true;
    }
}
