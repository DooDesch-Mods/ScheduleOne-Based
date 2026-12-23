using Based.Content.MotelRoom;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// The rye's black in the kettle's clear water. It comes off the paddle where the hand stirs, is carried round by the turning
// water and thins out, until the whole surface is black. A picture of how much black lies where is kept as a small grid that
// turns with the water, and drawn as a film over it.
internal static class BrewInk
{
    private const int Size = 96;
    private static float[] _ink = new float[Size * Size], _next = new float[Size * Size];
    private static readonly Color32[] Pixels = new Color32[Size * Size];
    private static Texture2D? _picture;
    private static Material? _film;
    private static Mesh? _disc;
    private static Transform? _shown;
    private static bool _odd;

    /// <summary>How much of the water is black, 0 to 1.</summary>
    internal static float Share { get; private set; }

    internal static void Begin(Transform station)
    {
        End();
        Array.Clear(_ink, 0, _ink.Length);
        Share = 0f;
        var go = new GameObject("Based_Ink") { layer = station.gameObject.layer };
        go.transform.SetParent(station, false);
        go.AddComponent<MeshFilter>().sharedMesh = Disc();
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = Film();
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _shown = go.transform;
        Draw();
    }

    internal static void End()
    {
        if (_shown != null) Object.Destroy(_shown.gameObject);
        _shown = null;
    }

    /// <summary>
    /// One frame: the water turns (degrees a second), black comes off the paddle at a place in the disc (-1 to 1), and
    /// nowhere is less of it than the floor. Thick is how much of the film is there at all.
    /// </summary>
    internal static void Stir(Vector3 middle, float wide, float turning, Vector2 paddle, float give, float floor, float thick, float dt)
    {
        if (_shown == null) return;
        _shown.localPosition = middle;
        _film!.SetColor("_BaseColor", new Color(1f, 1f, 1f, thick));
        _shown.localScale = new Vector3(wide, 1f, wide);
        float half = (Size - 1) * .5f, sum = 0f;
        int count = 0;
        float torn = Time.time * .7f;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float u = (x - half) / half, v = (y - half) / half, r = MathF.Sqrt(u * u + v * v);
                int i = y * Size + x;
                if (r > 1.02f) { _next[i] = 0f; continue; }
                // Quickest where the paddle goes, slower at the wall, so the black is drawn out into arms.
                float turn = turning * dt * (MathF.PI / 180f) * (1.15f - .75f * r) + .010f * MathF.Sin(u * 7f + torn) * MathF.Sin(v * 6f - torn);
                float c = MathF.Cos(turn), s = MathF.Sin(turn), out_ = 1f - .05f * dt * MathF.Abs(turning) / 300f;
                float px = (u * c + v * s) * out_ * half + half, py = (v * c - u * s) * out_ * half + half;
                float value = Look(px, py);
                float du = u - paddle.x, dv = v - paddle.y, near = (du * du + dv * dv) * 26f;
                if (near < 6f) value += give * dt * MathF.Exp(-near);
                value = MathF.Min(1f, MathF.Max(value, floor * (.80f + .20f * MathF.Sin(u * 5f + v * 3f + torn * 2f))));
                if (floor >= .99f) value = 1f;
                _next[i] = value;
                sum += value;
                count++;
            }
        (_ink, _next) = (_next, _ink);
        Share = sum / Math.Max(1, count);
        // Every other frame is enough for the eye.
        _odd = !_odd;
        if (_odd || floor >= .99f) Draw();
    }

    private static float Look(float x, float y)
    {
        x = Math.Clamp(x, 0f, Size - 1.001f);
        y = Math.Clamp(y, 0f, Size - 1.001f);
        int x0 = (int)x, y0 = (int)y, i = y0 * Size + x0;
        float fx = x - x0, fy = y - y0;
        return (_ink[i] * (1f - fx) + _ink[i + 1] * fx) * (1f - fy) + (_ink[i + Size] * (1f - fx) + _ink[i + Size + 1] * fx) * fy;
    }

    private static void Draw()
    {
        for (int i = 0; i < Pixels.Length; i++)
        {
            float ink = _ink[i], thick = ink * ink * (3f - 2f * ink);
            // Thin it is the brown of tea, thick it is black.
            Pixels[i] = new Color32((byte)(118f - 74f * thick), (byte)(66f - 42f * thick), (byte)(30f - 14f * thick), (byte)(255f * MathF.Min(1f, ink * 1.12f)));
        }
        _picture!.SetPixels32(new Il2CppStructArray<Color32>(Pixels));
        _picture.Apply(false, false);
    }

    private static Material Film()
    {
        if (_picture == null)
        {
            _picture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "Based_Ink", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            _picture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        }
        if (_film != null) return _film;
        // Lit like the water under it; what is behind shows through by the picture's alpha.
        var film = new Material(VanceTripKit.Haze("ink", Color.black, 0f, _picture)) { name = "Based_Ink" };
        film.SetFloat("_Blend", 0f);
        film.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        film.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        film.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
        film.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        film.SetColor("_BaseColor", Color.white);
        film.SetFloat("_Smoothness", .45f);
        film.SetTexture("_EmissionMap", null);
        film.SetColor("_EmissionColor", Color.black);
        film.DisableKeyword("_EMISSION");
        film.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        _film = film;
        return film;
    }

    // One metre across, its picture seen from above.
    private static Mesh Disc()
    {
        if (_disc != null) return _disc;
        const int round = 64;
        var verts = new Vector3[round + 1];
        var normals = new Vector3[round + 1];
        var uvs = new Vector2[round + 1];
        var tris = new int[round * 3];
        (normals[0], uvs[0]) = (Vector3.up, new Vector2(.5f, .5f));
        for (int i = 0; i < round; i++)
        {
            float a = i / (float)round * MathF.PI * 2f, c = MathF.Cos(a), s = MathF.Sin(a);
            verts[i + 1] = new Vector3(c * .5f, 0f, s * .5f);
            uvs[i + 1] = new Vector2(.5f + c * .5f, .5f + s * .5f);
            normals[i + 1] = Vector3.up;
            (tris[i * 3], tris[i * 3 + 1], tris[i * 3 + 2]) = (0, (i + 1) % round + 1, i + 1);
        }
        _disc = new Mesh { name = "Based_InkDisc" };
        _disc.SetVertices(new Il2CppStructArray<Vector3>(verts));
        _disc.SetNormals(new Il2CppStructArray<Vector3>(normals));
        _disc.SetUVs(0, new Il2CppStructArray<Vector2>(uvs));
        _disc.SetTriangles(new Il2CppStructArray<int>(tris), 0);
        _disc.RecalculateBounds();
        _disc.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return _disc;
    }
}
