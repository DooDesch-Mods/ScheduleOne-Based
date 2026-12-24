using Based.Content.MotelRoom;
using Based.Core;
using Based.Persistence;
using S1API.Quests;
using UnityEngine;

namespace Based.Runtime;

// Mr. Vance's story can be switched off (MelonPreferences Based.VanceStory). Every peer reads the host's choice from the
// synced state. Off only pauses: facts, items and finished builds stay, and the journal pages of the story are taken down
// without being ended, so they are written again from the facts once the story is on.
internal static class StorySwitch
{
    // Set once a cellar stood without the story: its employee place stays, so a hired employee keeps it.
    private const string PlaceKeptFact = "story.staffkept";
    private const float Interval = 1f;

    private static bool _applied;
    private static float _next;

    internal static bool Off => Mod.Engine.StoryOff;
    internal static bool On => !Off;
    internal static bool PlaceKept => Mod.Engine.GetFact(PlaceKeptFact).Value > 0;

    internal static void Reset()
    {
        _applied = false;
        _next = 0f;
    }

    // Called every frame once the save is known; only the host writes.
    internal static void Tick(bool setting)
    {
        if (!NativeBus.IsHost || !BasedSave.SaveIdKnown) return;
        if (!_applied)
        {
            _applied = true;
            var result = Mod.Engine.ApplyStorySetting(setting);
            if (result.Applied) Mod.Changed();
            else if (result.Reason != "unchanged") Mod.Warn("Mr. Vance's story: the setting was not stored: " + result.Reason + ".");
            Mod.Log("Mr. Vance's story is " + (On ? "on" : "off") + " in this save (MelonPreferences Based.VanceStory is " + (setting ? "on" : "off") + ").");
        }
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + Interval;
        if (On || Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId).Stage != UpgradeStage.Complete || PlaceKept) return;
        var kept = Mod.Engine.SetFact(PlaceKeptFact, 1);
        if (!kept.Applied)
        {
            Mod.Warn("Mr. Vance's story: the cellar's employee place was not stored: " + kept.Reason + ".");
            return;
        }
        Mod.Changed();
        Mod.Log("The cellar stands without the story; its employee place stays.");
    }

#if DEBUG
    internal static string Describe()
    {
        var motel = Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.Property.PropertyManager>.Instance?.GetProperty("motelroom");
        string Page(string title)
        {
            var quest = QuestManager.GetQuestByName(UI.Text.T(title));
            return quest == null ? "none" : string.Join("", quest.QuestEntries.Select(e => e.State.ToString()[0]));
        }
        return "setting=" + (Mod.DebugStory ? "on" : "off") + " save=" + (On ? "on" : "off") + " kept=" + PlaceKept + " vance=" + MotelVance.Present
            + " limit=" + (motel == null ? -1 : motel.EmployeeCapacity) + " yield=" + Mod.Engine.GetFact(Content.Barn.BlackRye.YieldFact).Value
            + " vent=[" + Page("The glowing vent") + "] roomone=[" + Page("Room One") + "] bread=[" + Page("Daily Bread") + "] rites=[" + Page("Last Rites") + "] yeast=" + Mod.Engine.GetFact(Content.Barn.Beer.YeastFact).Value;
    }
#endif

    // Takes a story page off the journal. The game drops a cancelled quest from its lists, so the save holds none.
    internal static void Withdraw(Quest? page, string title)
    {
        if (page == null) return;
        page.Cancel();
        Mod.Log("The page \"" + title + "\" is taken off the journal while the story is off.");
    }
}
