using Based.Core;
using Based.UI;
using HarmonyLib;
using Il2CppScheduleOne.Dialogue;

namespace Based.Content.MotelRoom;

// Manny leaves the motel room out of the places he offers when hiring, because it has no room for staff. Once the annex
// stands it has two places, so the choice is added back; picking it goes through the game's own callback, which matches
// any owned property by its code. S1API has no hook for the hiring dialogue's choices yet (ifBars/S1API#394); this
// patch stays until it does.
[HarmonyPatch(typeof(DialogueController_Fixer), nameof(DialogueController_Fixer.ModifyChoiceList))]
internal static class MotelFixerChoice
{
    private const string SelectLocation = "SELECT_LOCATION";
    private static bool _offLogged;

    private static void Postfix(string dialogueLabel, ref Il2CppSystem.Collections.Generic.List<DialogueChoiceData> existingChoices)
    {
        if (dialogueLabel != SelectLocation) return;
        if (!Mod.Initialized)
        {
            if (!_offLogged) Mod.Log("Hiring: Based is not initialized (see its start-up lines); the motel room is not offered.");
            _offLogged = true;
            return;
        }
        try
        {
            var site = Mod.FindSite(MotelDefinition.BaseId);
            if (Mod.StageOf(site, MotelDefinition.AnnexId) != UpgradeStage.Complete)
            {
                Mod.Log("Hiring: the motel room is not offered, its annex is not finished.");
                return;
            }
            if (!Mod.Owns(site))
            {
                Mod.Log("Hiring: the motel room is not offered, it is not owned.");
                return;
            }
            if (existingChoices == null)
            {
                Mod.Warn("Hiring: the motel room cannot be offered, the game passed no choice list.");
                return;
            }
            string code = site.Base.PropertyId;
            for (int i = 0; i < existingChoices.Count; i++)
                if (existingChoices[i]?.ChoiceLabel == code)
                {
                    Mod.Log("Hiring: the motel room is already among the places.");
                    return;
                }
            existingChoices.Add(new DialogueChoiceData { ChoiceText = Text.T(site.PropertyName), ChoiceLabel = code });
            Mod.Log("Hiring: the motel room is offered as a place for staff.");
        }
        catch (Exception error) { Mod.Warn("Hiring: adding the motel room to Manny's places failed: " + error); }
    }
}
