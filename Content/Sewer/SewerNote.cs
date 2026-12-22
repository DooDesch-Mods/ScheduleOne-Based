using Based.Content.MotelRoom;
using Based.Core;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Sewer;

// Jen's note over the table of the Sewer Office: it hangs from the moment the Sewer King is beaten and says that she has the
// folder for the expansion. With the folder bought it is gone.
internal static class SewerNote
{
    private const string Title = "Note from Jen";
    private const string Body = "So the King's gone. The office is yours now.\n\nThere's room for more down there: a big hall, a mushroom room, a hatch for deliveries.\n\nI've got the folder. Come see me when you want to build.\n\n- Jen";

    private static GameObject? _note;
    private static float _nextLook;

    internal static void Tick()
    {
        if (Time.unscaledTime < _nextLook) return;
        _nextLook = Time.unscaledTime + 1f;
        SewerSite.ShareKing();
        var site = Mod.Sites.First(s => s.Base.Id == SewerDefinition.BaseId);
        bool hangs = SewerSite.KingStanding().Length == 0 && Mod.StageOf(site, SewerDefinition.PermitId) != UpgradeStage.Complete;
        if (hangs == (_note != null)) return;
        if (!hangs)
        {
            Object.Destroy(_note);
            _note = null;
            Mod.Log("Sewer note: Jen's note is gone, the folder is bought.");
            return;
        }
        // Over the foreman's table on the east wall, at eye height.
        _note = new GameObject("Based_JenNote");
        var at = new Vector3(SewerHall.OfficeEast - .006f, -7.45f, 69.65f);
        VancePaperSheet.Build(_note.transform, at, Quaternion.LookRotation(Vector3.left), -3f, VancePaperSheet.Look.Ruled, Text.T(Title), Text.T(Body));
        VanceTripKit.Interact(_note.transform, "Jen's note", at + Vector3.left * .03f, new Vector3(.12f, .42f, .34f), () => Text.T("Read"),
            () => VanceQuestUi.ShowReader(Text.T(Title), Text.T(Body), handwritten: true));
        Mod.Log("Sewer note: Jen's note hangs in the office; the folder is not bought yet.");
    }

    internal static void Reset()
    {
        if (_note != null) Object.Destroy(_note);
        _note = null;
        _nextLook = 0f;
    }

#if DEBUG
    internal static string Describe() => "Jen's note " + (_note != null ? "hangs" : "is not there");
#endif
}
