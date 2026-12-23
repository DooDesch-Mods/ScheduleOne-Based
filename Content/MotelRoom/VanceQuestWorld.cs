using Based.Runtime;
using Based.Core;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The quest's pick-ups in the world, built on every peer from the shared state: the flyer on the tunnel floor at the breach,
// the hymn note deeper in the sewer's west arm and the three jars on Mr. Vance's shelf. Each is a small mesh with a trigger
// on the layer doors use and an interaction; taking it goes through VanceQuest, which asks the host and hands the item over.
internal static class VanceQuestWorld
{
    // The tunnel's floor in front of the breach (gallery landing), and a spot in the west arm 8 m east of the end wall.
    // Heights come from a ray to the floor; these are the fallbacks when no floor answers.
    private static readonly Vector3 FlyerAt = new(-54.45f, -7.5f, 90.2f);
    private static readonly Vector3 HymnAt = new(-46.0f, -7.5f, 92.3f);
    private const float ShelfTop = -1.1f + .015f, ShelfZ = 86.05f;
    private const float Near = 70f;

    private sealed class Pickup
    {
        public GameObject Root = null!;
        public InteractableObject Talk = null!;
        public string Hover = "";
    }

    private static readonly Dictionary<VanceQuest.Piece, Pickup> Built = new();
    private static Shader? _lit;
    private static readonly List<Object> Assets = new();

    internal static bool IsBuilt(VanceQuest.Piece piece) => Built.ContainsKey(piece) && Built[piece].Root != null;

    internal static Vector3 SpotOf(VanceQuest.Piece piece) => piece switch
    {
        VanceQuest.Piece.Flyer => FlyerAt,
        VanceQuest.Piece.Hymn => HymnAt,
        VanceQuest.Piece.JarWall or VanceQuest.Piece.JarSpoon or VanceQuest.Piece.JarCandy =>
            new Vector3(-70.6f + ShelfPlace(piece) * .133f, ShelfTop + .05f, ShelfZ + MotelCellar.NorthShift + .12f),
        _ => FlyerAt
    };

    // The places on the shelf's top board (0 = west end) that the jars take over from the shelf's own jars, in the
    // hymn's order from west to east.
    private const int TopBoard = 2;
    private static int ShelfPlace(VanceQuest.Piece piece) => piece switch
    {
        VanceQuest.Piece.JarWall => 2,
        VanceQuest.Piece.JarSpoon => 4,
        _ => 6
    };

    // True when the local player is close enough that the spot's floor and walls are loaded.
    internal static bool PlayerNear(VanceQuest.Piece piece)
    {
        var player = Player.Local;
        return player != null && Vector3.Distance(player.transform.position, SpotOf(piece)) < Near;
    }

    internal static bool Build(VanceQuest.Piece piece, Action<VanceQuest.Piece> onTake)
    {
        if (IsBuilt(piece)) return true;
        _lit ??= Shader.Find("Universal Render Pipeline/Lit");
        if (_lit == null)
        {
            Mod.Warn("Vance quest: the " + piece + " pick-up is skipped, the URP Lit shader is not loaded.");
            return false;
        }
        var item = VanceQuestItems.Of(VanceQuest.ItemId(piece));
        if (item == null)
        {
            Mod.Error("Vance quest: the " + piece + " pick-up has no item definition.");
            return false;
        }
        var spot = SpotOf(piece);
        string floor = "";
        if (piece is VanceQuest.Piece.Flyer or VanceQuest.Piece.Hymn)
        {
            if (Physics.Raycast(new Vector3(spot.x, spot.y + 1.2f, spot.z), Vector3.down, out RaycastHit hit, 2.8f, ~0, QueryTriggerInteraction.Ignore))
            {
                spot = hit.point;
                floor = "floor found at y " + hit.point.y.ToString("0.00");
            }
            else floor = "no floor under the spot, using y " + spot.y.ToString("0.00");
        }
        var root = new GameObject("Based_VanceQuest_" + piece);
        root.transform.position = spot;
        if (item.Paper) BuildPaper(root, item, piece == VanceQuest.Piece.Flyer);
        else BuildJar(root, item, piece);

        var talk = Interact(root, item, onTake, piece, item.Paper ? new Vector3(.5f, .3f, .5f) : new Vector3(.09f, .16f, .09f),
            item.Paper ? new Vector3(0f, .12f, 0f) : new Vector3(0f, .04f, 0f));
        Built[piece] = new Pickup { Root = root, Talk = talk, Hover = Text.T("Pick up {0}", Text.T(item.Name)) };
        Mod.Log("Vance quest: " + piece + " pick-up built at " + spot + " (" + (floor.Length > 0 ? floor : "on the shelf") + ").");
        return true;
    }

    private static InteractableObject Interact(GameObject root, VanceQuestItems.Item item, Action<VanceQuest.Piece> onTake, VanceQuest.Piece piece,
        Vector3 size, Vector3 centre)
    {
        var trigger = new GameObject("Take");
        trigger.transform.SetParent(root.transform, false);
        int doorLayer = LayerMask.NameToLayer("Door");
        trigger.layer = doorLayer >= 0 ? doorLayer : 0;
        trigger.transform.localPosition = centre;
        var box = trigger.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = size;
        var talk = trigger.AddInteraction();
        talk.MaxInteractionRange = 2.2f;
        talk.SetMessage(Text.T("Pick up {0}", Text.T(item.Name)));
        talk.onHovered.AddListener((UnityAction)(() =>
        {
            talk.SetMessage(Text.T("Pick up {0}", Text.T(item.Name)));
            talk.SetInteractableState(InteractableObject.EInteractableState.Default);
        }));
        talk.onInteractStart.AddListener((UnityAction)(() =>
        {
            try { onTake(piece); }
            catch (Exception error) { Mod.Error("Vance quest: taking " + piece + " failed: " + error); }
        }));
        return talk;
    }

    // ---- looks ------------------------------------------------------------------------------------------------

    private static Material Lit(string name, Color colour, float smoothness, Texture2D? map = null)
    {
        var material = new Material(_lit!) { name = name };
        material.SetColor("_BaseColor", colour);
        if (map != null) material.SetTexture("_BaseMap", map);
        material.SetFloat("_Smoothness", smoothness);
        Assets.Add(material);
        return material;
    }

    // A sheet lying flat on the floor: the note itself, turned face up.
    private static void BuildPaper(GameObject root, VanceQuestItems.Item item, bool flyer)
    {
        var sheet = PaperSheet(root.transform, flyer);
        sheet.transform.localPosition = new Vector3(0f, .004f, 0f);
        sheet.transform.localRotation = Quaternion.Euler(90f, flyer ? 20f : -35f, 0f);
    }

    /// <summary>
    /// The note as an object, standing upright and facing -Z: the reader's own sheet (yellowed print or ruled pencil
    /// page) with the note's title and text on it.
    /// </summary>
    internal static GameObject PaperSheet(Transform parent, bool flyer)
    {
        _lit ??= Shader.Find("Universal Render Pipeline/Lit");
        var holder = new GameObject(flyer ? "FlyerSheet" : "HymnSheet");
        holder.transform.SetParent(parent, false);
        var size = flyer ? new Vector2(.21f, .29f) : new Vector2(.15f, .19f);
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "Paper";
        var collider = quad.GetComponent<Collider>();
        if (collider != null) Object.Destroy(collider);
        quad.transform.SetParent(holder.transform, false);
        quad.transform.localScale = new Vector3(size.x, size.y, 1f);
        var material = Lit("Based_VanceQuestPaper" + (flyer ? "Flyer" : "Hymn"), Color.white, .05f, VanceQuestUi.SheetTexture(!flyer));
        material.SetFloat("_AlphaClip", 1f);
        material.SetFloat("_Cutoff", .5f);
        material.EnableKeyword("_ALPHATEST_ON");
        material.SetFloat("_Cull", 0f);
        var renderer = quad.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        try
        {
            var text = new GameObject("Text");
            text.transform.SetParent(holder.transform, false);
            text.transform.localPosition = new Vector3(0f, 0f, -.0008f);
            var tmp = text.AddComponent<TextMeshPro>();
            var font = TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : Object.FindObjectOfType<TextMeshProUGUI>()?.font;
            if (font != null) tmp.font = font;
            string title = Text.T(flyer ? VanceQuestItems.FlyerTitle : VanceQuestItems.HymnTitle);
            string body = Text.T(flyer ? VanceQuestItems.FlyerBody : VanceQuestItems.HymnBody);
            tmp.text = flyer ? "<b><size=125%>" + title.ToUpperInvariant() + "</size></b>\n\n" + body : "<size=105%>" + title + "</size>\n\n" + body;
            tmp.fontStyle = flyer ? FontStyles.Normal : FontStyles.Italic;
            tmp.color = flyer ? new Color(.1f, .08f, .07f) : new Color(.24f, .24f, .27f);
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = true;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = .01f;
            tmp.fontSizeMax = 1f;
            tmp.rectTransform.sizeDelta = new Vector2(size.x * .78f, size.y * .78f);
        }
        catch (Exception error) { Mod.Warn("Vance quest: the " + (flyer ? "flyer" : "hymn") + " sheet has no printed text: " + error.Message); }
        return holder;
    }

    // A jar on the shelf: contents in the ware's colour, a dark lid and a label with the ware and the year.
    private static void BuildJar(GameObject root, VanceQuestItems.Item item, VanceQuest.Piece piece)
    {
        string labelYear = piece == VanceQuest.Piece.JarWall ? "1994" : piece == VanceQuest.Piece.JarSpoon ? "1997" : "2003";
        var labelTexture = VanceQuestItems.Png("labels.jar-" + labelYear, FilterMode.Bilinear);
        if (labelTexture != null) Assets.Add(labelTexture);
        string ware = piece == VanceQuest.Piece.JarWall ? MotelVanceWares.WallSweat : piece == VanceQuest.Piece.JarSpoon ? MotelVanceWares.SpoonDust : MotelVanceWares.CaveCandy;
        var model = MotelVanceCorner.QuestJar(root.transform, root.transform.position + new Vector3(0f, -.05f, 0f), labelTexture, ware, item.Tint);
        if (model != null)
        {
            MotelVanceCorner.ShelfJar(TopBoard, ShelfPlace(piece), false);
            Mod.Log("Vance quest: the " + piece + " jar is the shelf's jar model, label " + labelYear + (labelTexture != null ? "" : " (label missing)") + ".");
            return;
        }
        Mod.Warn("Vance quest: the jar model is missing; the " + piece + " jar is drawn from primitives.");
        var body = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        body.name = "Jar";
        Object.Destroy(body.GetComponent<Collider>());
        body.transform.SetParent(root.transform, false);
        body.transform.localScale = new Vector3(.055f, .05f, .055f);
        var renderer = body.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = Lit("Based_VanceQuestJar" + piece, item.Tint, .75f);
        var lid = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        lid.name = "Lid";
        Object.Destroy(lid.GetComponent<Collider>());
        lid.transform.SetParent(root.transform, false);
        lid.transform.localPosition = new Vector3(0f, .0525f, 0f);
        lid.transform.localScale = new Vector3(.057f, .003f, .057f);
        lid.GetComponent<MeshRenderer>().sharedMaterial = Lit("Based_VanceQuestLid", new Color(.55f, .1f, .08f), .5f);
        var label = GameObject.CreatePrimitive(PrimitiveType.Quad);
        label.name = "LabelPaper";
        Object.Destroy(label.GetComponent<Collider>());
        label.transform.SetParent(root.transform, false);
        label.transform.localPosition = new Vector3(0f, 0f, -.0282f);
        label.transform.localScale = new Vector3(.046f, .036f, 1f);
        label.GetComponent<MeshRenderer>().sharedMaterial = Lit("Based_VanceQuestLabel", new Color(.88f, .84f, .74f), .05f);
        string wareName = piece == VanceQuest.Piece.JarWall ? "Wall Sweat" : piece == VanceQuest.Piece.JarSpoon ? "Spoon Dust" : "Cave Candy";
        string year = piece == VanceQuest.Piece.JarWall ? "1994" : piece == VanceQuest.Piece.JarSpoon ? "1997" : "2003";
        try
        {
            var text = new GameObject("LabelText");
            text.transform.SetParent(root.transform, false);
            text.transform.localPosition = new Vector3(0f, 0f, -.0287f);
            var tmp = text.AddComponent<TextMeshPro>();
            var font = TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : Object.FindObjectOfType<TextMeshProUGUI>()?.font;
            if (font != null) tmp.font = font;
            tmp.text = Text.T(wareName) + "\n" + year;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(.15f, .1f, .07f);
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = .01f;
            tmp.fontSizeMax = .1f;
            tmp.rectTransform.sizeDelta = new Vector2(.044f, .034f);
            tmp.rectTransform.localScale = Vector3.one;
        }
        catch (Exception error) { Mod.Warn("Vance quest: the label of the " + piece + " jar could not be written, the hover text still names it: " + error.Message); }
    }

    // ---- removal ----------------------------------------------------------------------------------------------

    internal static void Remove(VanceQuest.Piece piece, string why)
    {
        if (!Built.TryGetValue(piece, out var pickup)) return;
        Built.Remove(piece);
        if (pickup.Root != null) Object.Destroy(pickup.Root);
        // A jar that was taken leaves its place empty; one removed before the morning after (a reset) gives it back.
        if (piece is VanceQuest.Piece.JarWall or VanceQuest.Piece.JarSpoon or VanceQuest.Piece.JarCandy && (VanceQuest.Flags & VanceQuest.Revealed) == 0)
            MotelVanceCorner.ShelfJar(TopBoard, ShelfPlace(piece), true);
        Mod.Log("Vance quest: " + piece + " pick-up removed (" + why + ").");
    }

    internal static void RemoveAll(string why)
    {
        foreach (var piece in Built.Keys.ToArray()) Remove(piece, why);
    }

    internal static void Reset()
    {
        foreach (var pickup in Built.Values) if (pickup.Root != null) Object.Destroy(pickup.Root);
        Built.Clear();
        foreach (var asset in Assets) if (asset != null) Object.Destroy(asset);
        Assets.Clear();
        _lit = null;
    }

    internal static string Describe() =>
        "pick-ups built: " + (Built.Count == 0 ? "none" : string.Join(", ", Built.Select(b => b.Key + "@" + b.Value.Root.transform.position)));
}
