using UnityEngine;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// A sheet of paper as it hangs on a wall or lies on a floor: the paper with its writing and the pin that holds it.
internal static class VancePaperSheet
{
    internal enum Look { Printed, Ruled, Greasy, Letters, Polaroid }

    internal static readonly Vector2 Size = new(.26f, .36f), PhotoSize = new(.2f, .24f);

    internal static Look LookOf(string item) => item switch
    {
        VanceQuestItems.Flyer => Look.Printed,
        VanceQuestItems.Letters => Look.Letters,
        VanceQuestItems.Polaroid => Look.Polaroid,
        VanceQuestItems.KingNote => Look.Greasy,
        _ => Look.Ruled
    };

    internal static Vector2 SizeOf(Look look) => look == Look.Polaroid ? PhotoSize : Size;

    /// <summary>The sheet of one of the story's papers, with the paper's own writing.</summary>
    internal static Transform BuildItem(Transform parent, string item, Vector3 at, Quaternion facing, float roll, bool pinned)
    {
        var (title, body) = item switch
        {
            VanceQuestItems.Flyer => (VanceQuestItems.FlyerTitle, VanceQuestItems.FlyerBody),
            VanceQuestItems.Hymn => (VanceQuestItems.HymnTitle, VanceQuestItems.HymnBody),
            VanceQuestItems.KingNote => (VanceThroneTrip.NoteTitle, VanceThroneTrip.NoteBody),
            _ => ("", "")
        };
        return Build(parent, at, facing, roll, LookOf(item), title.Length > 0 ? Text.T(title) : "", body.Length > 0 ? Text.T(body) : "", pinned);
    }

    /// <summary>A sheet whose face looks along the rotation's forward; the writing is already in the player's language.</summary>
    internal static Transform Build(Transform parent, Vector3 at, Quaternion facing, float roll, Look look, string title, string body, bool pinned = true)
    {
        var sheet = new GameObject("Sheet").transform;
        sheet.SetParent(parent, false);
        sheet.localPosition = at;
        sheet.localRotation = facing * Quaternion.Euler(0f, 0f, roll);
        var size = SizeOf(look);
        if (look == Look.Letters) Envelopes(sheet);
        else if (look == Look.Polaroid) Photo(sheet);
        else
        {
            var paper = look switch
            {
                Look.Printed => VanceTripKit.Mat("paper-printed", Color.white, .05f, VanceQuestUi.SheetTexture(false)),
                Look.Greasy => VanceTripKit.Mat("paper-greasy", new Color(.86f, .76f, .55f), .35f, VanceQuestUi.SheetTexture(false)),
                _ => VanceTripKit.Mat("paper-ruled", Color.white, .05f, VanceQuestUi.SheetTexture(true))
            };
            VanceTripKit.Panel(sheet, "Paper", Vector3.zero, Vector3.forward, size, paper);
            var ink = look == Look.Printed ? new Color(.12f, .09f, .08f) : look == Look.Greasy ? new Color(.35f, .05f, .03f) : new Color(.15f, .17f, .3f);
            Write(sheet, "Title", title, .13f, .05f, ink, .32f);
            Write(sheet, "Body", body, -.03f, .24f, ink, .2f);
        }
        if (pinned)
        {
            var red = VanceTripKit.Mat("paper-pin", new Color(.68f, .06f, .05f), .6f);
            VanceTripKit.Box(sheet, "Pin", new Vector3(0f, size.y / 2f - .018f, .008f), new Vector3(.014f, .014f, .014f), red, false, Quaternion.Euler(0f, 0f, 45f));
        }
        return sheet;
    }

    private static void Write(Transform sheet, string name, string text, float y, float height, Color ink, float largest)
    {
        if (text.Length == 0) return;
        var words = VanceTripKit.Words(sheet, name, new Vector3(0f, y, .002f), Vector3.forward, text, largest, ink, Size.x - .04f);
        words.rectTransform.sizeDelta = new Vector2(Size.x - .04f, height);
        words.enableWordWrapping = true;
        words.enableAutoSizing = true;
        words.fontSizeMin = .05f;
        words.fontSizeMax = largest;
    }

    // Five envelopes fanned out under one pin, each with its address lines and a stamp.
    private static void Envelopes(Transform sheet)
    {
        var ink = VanceTripKit.Mat("envelope-ink", new Color(.2f, .18f, .24f), .05f);
        var stamp = VanceTripKit.Mat("envelope-stamp", new Color(.5f, .16f, .14f), .1f);
        for (int i = 0; i < 5; i++)
        {
            float shade = .74f + i * .045f;
            var paper = VanceTripKit.Mat("envelope-" + i, new Color(shade, shade * .92f, shade * .74f), .05f);
            var turn = Quaternion.Euler(0f, 0f, (i - 2) * 9f);
            var pivot = new Vector3(0f, .15f, 0f);
            var envelope = new GameObject("Envelope").transform;
            envelope.SetParent(sheet, false);
            envelope.localPosition = pivot + turn * new Vector3(0f, -.13f - i * .012f, 0f) + Vector3.forward * (i * .0015f);
            envelope.localRotation = turn;
            VanceTripKit.Panel(envelope, "Paper", Vector3.zero, Vector3.forward, new Vector2(.2f, .125f), paper);
            VanceTripKit.Panel(envelope, "Stamp", new Vector3(-.078f, .04f, .0006f), Vector3.forward, new Vector2(.022f, .028f), stamp);
            for (int line = 0; line < 3; line++)
                VanceTripKit.Panel(envelope, "Address", new Vector3(.01f - line * .008f, -.005f - line * .016f, .0006f), Vector3.forward, new Vector2(.09f - line * .016f, .0035f), ink);
        }
    }

    // Everybody sees themselves asleep on it, as on the item in the hand.
    private static void Photo(Transform sheet)
    {
        VanceTripKit.Panel(sheet, "Card", Vector3.zero, Vector3.forward, PhotoSize, VanceTripKit.Mat("polaroid-card", new Color(.92f, .91f, .87f), .25f));
        var picture = VanceNapPhoto.Picture();
        var material = picture != null
            ? VanceTripKit.Mat("polaroid-picture", Color.white, .3f, picture.texture)
            : VanceTripKit.Mat("polaroid-blank", new Color(.1f, .1f, .11f), .3f);
        VanceTripKit.Panel(sheet, "Picture", new Vector3(0f, .018f, .001f), Vector3.forward, new Vector2(.172f, .172f), material);
    }

    /// <summary>Opens one of the story's papers on the screen. The day is the one written on the polaroid.</summary>
    internal static void Read(string item, int day)
    {
        switch (item)
        {
            case VanceQuestItems.Flyer: VanceQuest.Read(true); break;
            case VanceQuestItems.Hymn: VanceQuest.Read(false); break;
            case VanceQuestItems.KingNote: VanceThroneTrip.ReadNote(); break;
            case VanceQuestItems.Polaroid:
                VanceQuestUi.ShowPhoto(VanceNapPhoto.Picture(), Text.T(VanceTrips.PolaroidTitle), Text.T(VanceTrips.PolaroidBody, Math.Max(1, day)));
                break;
            default: Mod.Log("Vance papers: " + item + " has nothing to read."); break;
        }
    }

    internal static bool Readable(string item) => item != VanceQuestItems.Letters;
}
