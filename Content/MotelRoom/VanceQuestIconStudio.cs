#if DEBUG
using Based.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Renders the inventory icons of Mr. Vance's quest items from the models the world shows: the paper sheets and the shelf's
// jar with the real ware inside. The PNGs are written once from a dev session and shipped in Assets/vance-quest/icons.
internal static class VanceQuestIconStudio
{
    // High above the map: the camera's short far plane keeps the rest of the world out of the picture.
    private static readonly Vector3 Stage = new(0f, 600f, 0f);
    private const int Size = 512;

    internal static string Render(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        var results = new List<string>();
        foreach (var (name, build) in new (string, Func<Transform, GameObject?>)[]
        {
            ("flyer", parent => VanceQuestWorld.PaperSheet(parent, flyer: true)),
            ("hymn", parent => VanceQuestWorld.PaperSheet(parent, flyer: false)),
            ("jar-wallsweat", parent => Jar(parent, "1994", MotelVanceWares.WallSweat)),
            ("jar-spoondust", parent => Jar(parent, "1997", MotelVanceWares.SpoonDust)),
            ("jar-cavecandy", parent => Jar(parent, "2003", MotelVanceWares.CaveCandy)),
        })
        {
            try { results.Add(name + " " + Shoot(name, build, folder)); }
            catch (Exception error)
            {
                Mod.Error("Vance quest icon " + name + " could not be rendered: " + error);
                results.Add(name + " failed");
            }
        }
        string line = "quest icons: " + string.Join(", ", results) + " -> " + folder;
        Mod.Log(line);
        return line;
    }

    private static GameObject? Jar(Transform parent, string year, string ware)
    {
        var label = VanceQuestItems.Png("labels.jar-" + year, FilterMode.Bilinear);
        var jar = MotelVanceCorner.QuestJar(parent, parent.position, label, ware, Color.gray);
        // Over the empty background the dirty glass turns dark; the icon's glass is clearer so the ware reads.
        var glass = jar != null ? jar.GetComponentInChildren<MeshRenderer>() : null;
        if (glass != null && glass.sharedMaterial != null)
        {
            var clear = new Material(glass.sharedMaterial) { name = "Based_VanceIconGlass" };
            var tint = clear.GetColor("_BaseColor");
            clear.SetColor("_BaseColor", new Color(Mathf.Min(1f, tint.r * 1.6f), Mathf.Min(1f, tint.g * 1.6f), Mathf.Min(1f, tint.b * 1.6f), .16f));
            glass.sharedMaterial = clear;
        }
        return jar;
    }

    private static string Shoot(string name, Func<Transform, GameObject?> build, string folder)
    {
        var stage = new GameObject("Based_VanceIconStage");
        stage.transform.position = Stage;
        RenderTexture? rt = null;
        var previous = RenderTexture.active;
        try
        {
            if (build(stage.transform) == null) return "nothing built";
            bool paper = name is "flyer" or "hymn";
            var bounds = new Bounds(Stage, Vector3.zero);
            bool any = false;
            foreach (var renderer in stage.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { bounds = renderer.bounds; any = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            if (!any) return "no renderer";

            var camGo = new GameObject("Camera");
            camGo.transform.SetParent(stage.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = 18f;
            // Paper: straight on with a slight tilt; jars: a little from above and to the side, label towards the camera.
            var direction = paper ? new Vector3(.12f, .1f, -1f).normalized : new Vector3(1f, .42f, -.42f).normalized;
            float radius = bounds.extents.magnitude;
            float distance = radius / Mathf.Sin(cam.fieldOfView * .5f * Mathf.Deg2Rad) * (paper ? .9f : 1.02f);
            camGo.transform.position = bounds.center + direction * distance;
            camGo.transform.rotation = Quaternion.LookRotation(bounds.center - camGo.transform.position);
            cam.nearClipPlane = .01f;
            cam.farClipPlane = distance + radius * 2f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.allowHDR = false;

            var key = Light(stage.transform, LightType.Directional, Quaternion.Euler(38f, -28f, 0f) * Vector3.forward, 1.6f, new Color(1f, .96f, .9f));
            var fill = Light(stage.transform, LightType.Directional, Quaternion.Euler(18f, 150f, 0f) * Vector3.forward, .45f, new Color(.85f, .9f, 1f));

            rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            // The renderer's alpha is not reliable for see-through glass, so the picture is taken on black and on white:
            // what the background changes is the transparency, what stays is the colour.
            var onBlack = Capture(cam, rt, texture, Color.black);
            var onWhite = Capture(cam, rt, texture, Color.white);
            Object.DestroyImmediate(key);
            Object.DestroyImmediate(fill);
            var px = new Color32[onBlack.Length];
            for (int i = 0; i < px.Length; i++)
            {
                Color32 b = onBlack[i], w = onWhite[i];
                float a = 1f - ((w.r - b.r) + (w.g - b.g) + (w.b - b.b)) / (3f * 255f);
                a = Mathf.Clamp01(a);
                if (a < .004f) { px[i] = new Color32(0, 0, 0, 0); continue; }
                px[i] = new Color32((byte)Mathf.Min(255f, b.r / a), (byte)Mathf.Min(255f, b.g / a), (byte)Mathf.Min(255f, b.b / a), (byte)(a * 255f));
            }
            texture.SetPixels32(px);
            texture.Apply();
            var bytes = ImageConversion.EncodeToPNG(texture);
            string path = System.IO.Path.Combine(folder, name + ".png");
            System.IO.File.WriteAllBytes(path, bytes);
            bool used = VanceQuestItems.UseIcon(name, texture);
            if (!used) Object.Destroy(texture);
            return bytes.Length + " bytes" + (used ? ", on the item" : "");
        }
        finally
        {
            RenderTexture.active = previous;
            if (rt != null) { rt.Release(); Object.Destroy(rt); }
            // Gone before the next icon renders on the same stage.
            Object.DestroyImmediate(stage);
        }
    }

    private static Color32[] Capture(Camera cam, RenderTexture rt, Texture2D into, Color background)
    {
        cam.backgroundColor = new Color(background.r, background.g, background.b, 1f);
        cam.targetTexture = rt;
        cam.Render();
        cam.targetTexture = null;
        RenderTexture.active = rt;
        into.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
        into.Apply();
        return into.GetPixels32();
    }

    private static GameObject Light(Transform parent, LightType type, Vector3 forward, float intensity, Color colour)
    {
        var go = new GameObject("Light");
        go.transform.SetParent(parent, false);
        go.transform.rotation = Quaternion.LookRotation(forward);
        var light = go.AddComponent<Light>();
        light.type = type;
        light.intensity = intensity;
        light.color = colour;
        light.shadows = LightShadows.None;
        return go;
    }
}
#endif
