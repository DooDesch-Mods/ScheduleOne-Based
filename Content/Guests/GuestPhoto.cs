using Based.UI;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Based.Content.Guests;

// The folder's pictures of other mods' builds: the picture the plan brings, or a blueprint drawn from its rectangles,
// each also in grey for a build that is still locked. Made once, when a page first shows them.
internal static class GuestPhoto
{
    private const int Width = 512, Height = 320;
    private const float Margin = 34f, Wall = 3f;
    private static readonly Color Paper = new(.13f, .27f, .45f), Fine = new(.19f, .34f, .53f), Bold = new(.24f, .40f, .60f);
    private static readonly Color Standing = new(.20f, .36f, .55f), Added = new(.42f, .60f, .78f), Line = new(.93f, .96f, 1f);
    private static readonly Dictionary<string, (byte[] Colour, byte[] Grey)> Pictures = new(StringComparer.Ordinal);

    // The page's name of the picture; the page adds "-grey" for the other one.
    internal static string NameOf(string upgradeId) => "s1://guest/" + upgradeId;

    // Hands the pictures of the site's builds to a page.
    internal static void Publish(SiteDefinition site, Action<string, byte[]> image)
    {
        if (site.Guest == null) return;
        foreach (var build in site.Guest.Plan.Builds)
        {
            string id = site.Base.Id + "." + build.Id;
            try
            {
                if (!Pictures.TryGetValue(id, out var pair)) Pictures[id] = pair = Make(site, build, id);
                image("guest/" + id, pair.Colour);
                image("guest/" + id + "-grey", pair.Grey);
            }
            catch (Exception error) { Mod.Warn("No picture for the build " + id + ": " + error); }
        }
    }

    private static (byte[], byte[]) Make(SiteDefinition site, PropertyBuild build, string id)
    {
        Texture2D? texture = null;
        try
        {
            if (build.Photo is { Length: > 0 } photo)
            {
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(texture, (Il2CppStructArray<byte>)photo, false))
                {
                    Mod.Warn("The photo of " + id + " from " + site.Guest!.Owner + " is no picture; the folder shows a drawing.");
                    UnityEngine.Object.Destroy(texture);
                    texture = null;
                }
            }
            Color32[] pixels;
            if (texture == null)
            {
                texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
                pixels = Blueprint(site.PlanOf(id));
                texture.SetPixels32(pixels);
            }
            else pixels = texture.GetPixels32();
            byte[] colour = ImageConversion.EncodeToPNG(texture);
            for (int i = 0; i < pixels.Length; i++)
            {
                byte grey = (byte)(pixels[i].r * .3f + pixels[i].g * .59f + pixels[i].b * .11f);
                pixels[i] = new Color32(grey, grey, grey, pixels[i].a);
            }
            texture.SetPixels32(pixels);
            return (colour, ImageConversion.EncodeToPNG(texture));
        }
        finally { if (texture != null) UnityEngine.Object.Destroy(texture); }
    }

    // North is up, as on the plan drawing. The rooms fill first, so their walls run over the fills.
    private static Color32[] Blueprint(IReadOnlyList<PlanRoom> plan)
    {
        var canvas = new Color32[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                canvas[y * Width + x] = x % 80 == 0 || y % 80 == 0 ? Bold : x % 16 == 0 || y % 16 == 0 ? Fine : Paper;
        var rooms = plan.Where(r => r.Kind != PlanRoomKind.Opening).ToArray();
        float minX = rooms.Min(r => r.MinX), maxX = rooms.Max(r => r.MaxX), minZ = rooms.Min(r => r.MinZ), maxZ = rooms.Max(r => r.MaxZ);
        float scale = Mathf.Min((Width - Margin * 2f) / (maxX - minX), (Height - Margin * 2f) / (maxZ - minZ));
        float left = (Width - (maxX - minX) * scale) / 2f, bottom = (Height - (maxZ - minZ) * scale) / 2f;
        void Fill(float x0, float y0, float x1, float y1, Color32 colour)
        {
            for (int y = Mathf.Max(0, Mathf.RoundToInt(y0)); y < Mathf.Min(Height, Mathf.RoundToInt(y1)); y++)
                for (int x = Mathf.Max(0, Mathf.RoundToInt(x0)); x < Mathf.Min(Width, Mathf.RoundToInt(x1)); x++) canvas[y * Width + x] = colour;
        }
        (float X0, float Y0, float X1, float Y1) Box(PlanRoom r) =>
            (left + (r.MinX - minX) * scale, bottom + (r.MinZ - minZ) * scale, left + (r.MaxX - minX) * scale, bottom + (r.MaxZ - minZ) * scale);
        foreach (var room in rooms.OrderBy(r => r.Kind == PlanRoomKind.New))
        {
            var (x0, y0, x1, y1) = Box(room);
            float line = room.Kind == PlanRoomKind.New ? Wall * 1.6f : Wall;
            Fill(x0, y0, x1, y1, Line);
            Fill(x0 + line, y0 + line, x1 - line, y1 - line, room.Kind == PlanRoomKind.New ? Added : Standing);
        }
        return canvas;
    }
}
