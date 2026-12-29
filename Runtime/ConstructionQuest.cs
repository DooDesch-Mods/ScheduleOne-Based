using System.Linq;
using System.Reflection;
using Based.Content;
using Based.UI;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using S1API.Quests;
using UnityEngine;

namespace Based.Runtime;

// The journal page of one site. Each client keeps its own and derives it from the host's construction state,
// so the quest holds no state of its own. S1API rebuilds it from the save by its class name.
public abstract class ConstructionQuest : Quest
{
    private const string IconResource = "Based.Assets.quest-icon.png", RoomOneResource = "Based.Assets.quest-icon-room-one.png";
    private static Sprite? _icon;
    private static bool _iconAbsent;

    protected abstract string BaseId { get; }
    // The upgrade this page follows; the site's first upgrade unless a follow-up has a page of its own.
    protected virtual string? UpgradeId => null;

    // Null for the page of another mod's build while that mod is missing.
    private SiteDefinition? Site => Mod.Sites.FirstOrDefault(s => s.Base.Id == BaseId);
    private static SiteQuest Page(SiteDefinition site, string? upgradeId) => site.Quest(upgradeId ?? site.UpgradeId);

    protected override string Title => Site is { } site ? Text.T(Page(site, UpgradeId).Title) : Text.T("Expansion paused");
    protected override string Description => Text.T(Site != null ? "The crew finishes one stage each night you sleep."
        : "The mod this expansion comes from is missing. The work goes on once it is back.");
    protected override bool AutoBegin => true;

    // Unity destroys runtime sprites when a save is left for the menu, so a destroyed one is built again.
    protected override Sprite? QuestIcon => Icon;

    internal static Sprite? Icon => Load(IconResource, ref _icon, ref _iconAbsent);

    // The page "Room One" has its own mark, an eye that does not close.
    private static Sprite? _roomOne;
    private static bool _roomOneAbsent;
    internal static Sprite? RoomOneIcon => Load(RoomOneResource, ref _roomOne, ref _roomOneAbsent);

    private static Sprite? Load(string resource, ref Sprite? icon, ref bool absent)
    {
        if (icon != null || absent) return icon;
        icon = LoadIcon(resource);
        absent = icon == null;
        return icon;
    }

    // The layout stays fixed because the game restores entry states by index: the order, then one entry per phase.
    protected override void OnCreated()
    {
        base.OnCreated();
        if (Site is not { } site)
        {
            Mod.Log("Journal page " + GetType().Name + " belongs to a build whose mod is missing; it waits.");
            return;
        }
        var page = Page(site, UpgradeId);
        AddEntry(Text.T(page.OrderEntry), site.QuestMarker);
        foreach (var phase in site.UpgradeOf(page.UpgradeId).Phases) AddEntry(Text.T(site.PhaseTitles[phase.Id]), site.QuestMarker);
    }

    private static Sprite? LoadIcon(string resource)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (stream == null)
        {
            Mod.Warn("Quest icon resource " + resource + " is missing; the quest uses the default icon.");
            return null;
        }
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
        if (!ImageConversion.LoadImage(texture, (Il2CppStructArray<byte>)bytes, false))
        {
            Mod.Warn("Quest icon could not be decoded; the quest uses the default icon.");
            UnityEngine.Object.Destroy(texture);
            return null;
        }
        return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f);
    }
}
