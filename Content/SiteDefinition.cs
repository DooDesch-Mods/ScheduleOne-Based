using Based.Core;
using UnityEngine;

namespace Based.Content;

internal enum PlanRoomKind { Existing, New, Opening }

// One rectangle of the plan drawing, in world metres. A label key names the room it sits in.
internal readonly record struct PlanRoom(PlanRoomKind Kind, float MinX, float MinZ, float MaxX, float MaxZ, string? Label = null);

// A build ordered in the project folder once the first upgrade is done. Text fields hold the English key.
// A build with nights of work between its stages has a journal page of its own, so it names its quest class and
// order entry. KeepClear holds what must be free before it is ordered, Staff the employees its finished room adds.
internal sealed record SiteFollowUp(string UpgradeId, string Title, string Done, IReadOnlyList<string> Notes)
{
    // The line in the folder's list of builds; the title when empty.
    public string Name { get; init; } = "";
    public Type? QuestType { get; init; }
    public string OrderEntry { get; init; } = "";
    public IReadOnlyList<Bounds> KeepClear { get; init; } = Array.Empty<Bounds>();
    public int Staff { get; init; }
    // The story step of this build from which its Staff count; 0 counts them as soon as it is finished.
    public int StaffAfterStory { get; init; }
    // Where the Staff of this build wait; a site whose builds can be finished in any order gives each its own.
    public IReadOnlyList<StaffPlace> Places { get; init; } = Array.Empty<StaffPlace>();
    // The plan drawing of this build; the site's plan when empty.
    public IReadOnlyList<PlanRoom> Plan { get; init; } = Array.Empty<PlanRoom>();
    // Height of the new rooms' floor, where the crew's trash lands; NaN takes the site's first staff place.
    public float Floor { get; init; } = float.NaN;
    // What the vendor texts the buyer once the order went through; nothing when empty.
    public string PurchaseLine { get; init; } = "";
    // A hidden build: what the vendor texts the morning after a night the player could have found it and did not, and
    // once the player found it. Nothing when empty.
    public string MissedLine { get; init; } = "";
    // Missed-night texts that grow clearer with every miss, one per stage and then silence. The story fact MissedFact counts
    // how many went out; without stages every miss sends MissedLine.
    public IReadOnlyList<string> MissedStages { get; init; } = Array.Empty<string>();
    public string MissedFact { get; init; } = "";
    public string DiscoveredLine { get; init; } = "";
    // A hidden build's journal page from the first night the player missed it until the find; none when null.
    public SiteFind? Find { get; init; }
    // Ground areas that must hold no vehicle when the build is ordered, and the refusal that names the vehicles in
    // them ({0} is the list).
    public IReadOnlyList<Bounds> VehicleClear { get; init; } = Array.Empty<Bounds>();
    public string VehicleBlocked { get; init; } = "";
    public string ListName => Name.Length > 0 ? Name : Title;
}

// Where one employee waits outside work, in world metres, and the point the employee turns to once there: the fire,
// a colleague, the wall. Without a point to face, the place faces the middle of the site's places. Requires names the
// build whose room the place lies in; a place outdoors needs none.
internal readonly record struct StaffPlace(Vector3 At, Vector3? Faces = null, string? Requires = null)
{
    public static implicit operator StaffPlace(Vector3 at) => new(at);
}

// One journal page: the upgrade it follows, the saved quest class and its two fixed texts.
internal sealed record SiteQuest(string UpgradeId, Type QuestType, string Title, string OrderEntry);

// A story that follows a finished build, counted in the build's story step (UpgradeState.StoryStep). Its journal page
// opens at StartAt with one entry per step: entries below the step are done, the entry at the step is the next one, and
// the page ends once the step passes the last entry. Text fields hold the English key.
internal sealed record SiteStory(string UpgradeId, Type QuestType, string Title, string Description, IReadOnlyList<string> Steps)
{
    public int StartAt { get; init; } = 1;
    public StoryPayment? Payment { get; init; }
    // The story keeps its own journal page; StoryQuests only settles its payment and choice.
    public bool OwnJournal { get; init; }
}

// The journal page that points at a hidden build: the saved quest class, its texts and the one entry, marked at the
// place where the build is found. Text fields hold the English key.
internal sealed record SiteFind(Type QuestType, string Title, string Description, string Entry, Vector3 Marker);

// Money a story asks for at the vendor: a permit of the base (no work, no page, not in the folder) that the vendor's
// choice sells while the story stands at OpenAt. Once the host sees it paid, the story moves to SetsTo and the vendor
// texts PaidLine. Choice is the vendor's dialogue entry, Line the vendor's answer, ContainerId the saved conversation id.
internal sealed record StoryPayment(string PermitId, int OpenAt, int SetsTo, string ContainerId, string Choice, string Line, string PaidLine);

#if DEBUG
// What the room acceptance probe needs: the expansion with its finished state, the extension that adds the floor tiles,
// the new area, and every surface of the finished state as (extension id, surface id).
internal sealed record SiteRoom(string ExpansionId, string CompleteState, string FloorExtensionId, Bounds Area,
    Func<IEnumerable<(string Extension, string Surface)>> Surfaces);
#endif

internal interface ISiteCrew
{
    void Initialize(Action<string> info, Action<string> warn);
    void Update(UpgradeStage stage, string? phase);
    void Tick();
    void Cleanup();
    int ActiveCount { get; }
#if DEBUG
    void Diagnostics();
    float HammerContactNormalizedTime { get; set; }
    void ProbeSwing(float seconds);
#endif
}

// Everything the core needs from one piece of content: who sells it, what must stay free and how the plan draws it.
// Text fields hold the English key; the UI translates them when it shows them.
internal sealed class SiteDefinition
{
    public BaseDefinition Base { get; init; } = null!;
    public string UpgradeId { get; init; } = "";
    public string PropertyName { get; init; } = "";
    public string VendorNpcId { get; init; } = "";
    public string VendorContainerId { get; init; } = "";
    public string RequestChoice { get; init; } = "";
    public string ProgressChoice { get; init; } = "";
    public string VendorLine { get; init; } = "";
    public string Title { get; init; } = "";
    // Saved ids: the project folder item and the Sideload surface of its page. Renaming either loses folders in saves.
    public string FolderItemId { get; init; } = "";
    public string BoardSurfaceId { get; init; } = "";
    public Type QuestType { get; init; } = null!;
    public string OrderEntry { get; init; } = "";
    // The notice while the player does not own the property yet.
    public string BuyFirst { get; init; } = "";
    public Vector3 QuestMarker { get; init; }
    // Nobody sells this site: its folder is found in the world, and the first build is ordered from it like the others.
    // Such a site may share its property with a sold one, and what its builds add to the
    // employee limit comes on top of that one's.
    public bool Found { get; init; }
    // Height of the first upgrade's floor, where the crew's trash lands; NaN takes the first staff place.
    public float Floor { get; init; } = float.NaN;
    public IReadOnlyDictionary<string, string> PhaseTitles { get; init; } = new Dictionary<string, string>();
    // What the morning after a phase sounds like; a phase that is not named here gets hammers and beams.
    public IReadOnlyDictionary<string, Runtime.WorkSound> PhaseSounds { get; init; } = new Dictionary<string, Runtime.WorkSound>();
    public IReadOnlyList<string> Restrictions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<Bounds> KeepClear { get; init; } = Array.Empty<Bounds>();
    public IReadOnlyList<PlanRoom> Plan { get; init; } = Array.Empty<PlanRoom>();
    // Where the additional employees of the finished room wait, in world metres.
    public IReadOnlyList<StaffPlace> StaffPlaces { get; init; } = Array.Empty<StaffPlace>();
    // Employees the finished first upgrade adds on top of the game's limit; null doubles the limit instead. For a
    // property whose game limit is zero, where doubling adds nobody.
    public int? FirstStaff { get; init; }
    public Action RegisterWorld { get; init; } = () => { };
    public ISiteCrew? Crew { get; init; }
#if DEBUG
    public SiteRoom? Room { get; init; }
#endif
    // In order of appearance in the folder. Each needs the first upgrade, directly or through another follow-up.
    public IReadOnlyList<SiteFollowUp> FollowUps { get; init; } = Array.Empty<SiteFollowUp>();
    // The folder lists every follow-up to pick from, instead of showing the next one in line. Needs a permit as the
    // first upgrade; the vendor's single entry then serves all of his menu sites.
    public bool Menu { get; init; }
    // A condition of the vendor's beyond owning the property (Jen sells the Sewer Office builds only once the Sewer King
    // is beaten); null offers the builds as soon as the property is owned. It returns an empty string when met, else the
    // reason for the log.
    public Func<string>? Withheld { get; init; }
    // The vendor's answer to an owner while Withheld holds the builds back; empty keeps the entry away until then.
    public string WithheldLine { get; init; } = "";
    // Stories that follow finished builds of this site.
    public IReadOnlyList<SiteStory> Stories { get; init; } = Array.Empty<SiteStory>();

    // Set for the property of another mod, which handed in a plan through BasedApi.Properties.
    public Guests.GuestPlan? Guest { get; init; }

    public UpgradeDefinition Upgrade => Base.Upgrades.First(u => u.Id == UpgradeId);
    public UpgradeDefinition UpgradeOf(string upgradeId) => Base.Upgrades.First(u => u.Id == upgradeId);

    public IEnumerable<string> BuildIds => new[] { UpgradeId }.Concat(FollowUps.Select(f => f.UpgradeId));

    // A permit has no work and no page; every other first upgrade and each follow-up with stages has one.
    public IEnumerable<SiteQuest> Quests
    {
        get
        {
            if (!Upgrade.IsPermit) yield return new SiteQuest(UpgradeId, QuestType, Title, OrderEntry);
            foreach (var followUp in FollowUps)
                if (followUp.QuestType != null) yield return new SiteQuest(followUp.UpgradeId, followUp.QuestType, followUp.Title, followUp.OrderEntry);
        }
    }

    public SiteQuest Quest(string upgradeId) => Quests.First(q => q.UpgradeId == upgradeId);

    public IReadOnlyList<Bounds> KeepClearOf(string upgradeId) =>
        upgradeId == UpgradeId ? KeepClear : FollowUp(upgradeId)?.KeepClear ?? Array.Empty<Bounds>();

    public IReadOnlyList<Bounds> VehicleClearOf(string upgradeId) => FollowUp(upgradeId)?.VehicleClear ?? Array.Empty<Bounds>();

    public IReadOnlyList<PlanRoom> PlanOf(string upgradeId) =>
        FollowUp(upgradeId) is { Plan.Count: > 0 } followUp ? followUp.Plan : Plan;

    // The engine allows one construction per base, so there is at most one.
    public string? ConstructingId(Func<string, UpgradeStage> stageOf) =>
        BuildIds.FirstOrDefault(id => stageOf(id) == UpgradeStage.Constructing);

    // Employees on top of the game's limit: the first upgrade's room doubles it or adds FirstStaff, each finished
    // follow-up adds its own, a follow-up with StaffAfterStory once its story reached that step.
    public int StaffLimit(int vanilla, Func<string, UpgradeStage> stageOf, Func<string, int>? storyOf = null)
    {
        bool firstDone = !Upgrade.IsPermit && stageOf(UpgradeId) == UpgradeStage.Complete;
        int limit = !firstDone ? vanilla : FirstStaff is int first ? vanilla + first : Core.StaffLimit.Expanded(vanilla);
        foreach (var followUp in FollowUps)
            if (stageOf(followUp.UpgradeId) == UpgradeStage.Complete &&
                (followUp.StaffAfterStory == 0 || (storyOf?.Invoke(followUp.UpgradeId) ?? 0) >= followUp.StaffAfterStory))
                limit += followUp.Staff;
        return limit;
    }

    // The places that exist now, in the order employees take them: when the builds bring places of their own, the
    // finished builds' places in the folder's order; otherwise the site's, without those in a room not built yet. A
    // place of an unbuilt room lies in a wall or over open ground, and the game walks the employee to whatever
    // NavMesh is nearest, a floor below or out of sight.
    public IReadOnlyList<StaffPlace> BuiltPlaces(Func<string, UpgradeStage> stageOf)
    {
        if (FollowUps.All(f => f.Places.Count == 0))
            return StaffPlaces.Where(p => p.Requires == null || stageOf(p.Requires) == UpgradeStage.Complete).ToArray();
        return FollowUps.Where(f => stageOf(f.UpgradeId) == UpgradeStage.Complete).SelectMany(f => f.Places).ToArray();
    }

    // The most the site can ever hold, for places a joining client needs before the host's state arrives.
    public int MaxStaffLimit(int vanilla) => StaffLimit(vanilla, _ => UpgradeStage.Complete, _ => int.MaxValue);

    // The stage the folder shows: the first expansion until it is done, then the first follow-up not yet done,
    // and the last one when everything is built. A hidden build the player has not found does not exist for the
    // folder: it is skipped, and the last shown build stands for "everything built".
    public string ActiveUpgradeId(Func<string, UpgradeStage> stageOf, Func<string, bool>? shown = null)
    {
        if (stageOf(UpgradeId) != UpgradeStage.Complete || FollowUps.Count == 0) return UpgradeId;
        var visible = FollowUps.Where(f => shown?.Invoke(f.UpgradeId) ?? true).ToArray();
        foreach (var followUp in visible)
            if (stageOf(followUp.UpgradeId) != UpgradeStage.Complete) return followUp.UpgradeId;
        return visible.Length > 0 ? visible[^1].UpgradeId : UpgradeId;
    }

    // False for a hidden build the player has not found yet.
    public bool Shown(string upgradeId, Func<string, bool> discovered) => !UpgradeOf(upgradeId).Hidden || discovered(upgradeId);

    public SiteFollowUp? FollowUp(string upgradeId) => FollowUps.FirstOrDefault(f => f.UpgradeId == upgradeId);

    // The ids every site needs for itself: S1API rebuilds quests by class name and the game finds items by id.
    public static void ValidateAll(IReadOnlyList<SiteDefinition> sites)
    {
        foreach (var site in sites) site.Validate();
        void Distinct(string what, Func<SiteDefinition, object> key, bool sold = false)
        {
            var twice = sites.Where(s => !sold || !s.Found).GroupBy(key).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) throw new InvalidOperationException(string.Join(", ", twice.Select(s => s.Base.Id)) + " share the " + what + " " + twice.Key + ".");
        }
        Distinct("base id", s => s.Base.Id);
        Distinct("property", s => s.Base.PropertyId, sold: true);
        Distinct("folder item", s => s.FolderItemId);
        Distinct("board surface", s => s.BoardSurfaceId);
        Distinct("vendor conversation", s => s.VendorContainerId, sold: true);
        var quests = sites.SelectMany(s => s.Quests.Select(q => (Site: s, Quest: q))).ToArray();
        // The builds of other mods share a pool of classes, one page per running build.
        var sharedClass = quests.Where(q => q.Quest.QuestType != typeof(Guests.GuestQuest)).GroupBy(q => q.Quest.QuestType).FirstOrDefault(g => g.Count() > 1);
        if (sharedClass != null)
            throw new InvalidOperationException(string.Join(", ", sharedClass.Select(q => q.Site.Base.Id + "/" + q.Quest.UpgradeId)) + " share the quest class " + sharedClass.Key + ".");
        // The page has one entry per phase after the order, and the running one is marked.
        var noPhases = quests.FirstOrDefault(q => q.Site.UpgradeOf(q.Quest.UpgradeId).Phases.Count == 0);
        if (noPhases.Quest != null)
            throw new InvalidOperationException(noPhases.Site.Base.Id + "/" + noPhases.Quest.UpgradeId + " has a journal page but no phases to show on it.");
        // The journal finds a quest by its title.
        var sharedTitle = quests.GroupBy(q => q.Quest.Title).FirstOrDefault(g => g.Count() > 1);
        if (sharedTitle != null)
            throw new InvalidOperationException(string.Join(", ", sharedTitle.Select(q => q.Site.Base.Id + "/" + q.Quest.UpgradeId)) + " share the quest title " + sharedTitle.Key + ".");
    }

    public void Validate()
    {
        if (!Base.Upgrades.Any(u => u.Id == UpgradeId)) throw new InvalidOperationException(Base.Id + " has no upgrade " + UpgradeId);
        if (string.IsNullOrWhiteSpace(FolderItemId) || string.IsNullOrWhiteSpace(BoardSurfaceId))
            throw new InvalidOperationException(Base.Id + " needs a folder item and a board surface.");
        if (string.IsNullOrWhiteSpace(BuyFirst)) throw new InvalidOperationException(Base.Id + " needs the text BuyFirst.");
        if (!Upgrade.IsPermit && (QuestType == null || string.IsNullOrWhiteSpace(OrderEntry)))
            throw new InvalidOperationException(Base.Id + " needs a quest class and the text OrderEntry for " + UpgradeId + ".");
        if (FirstStaff is < 0) throw new InvalidOperationException(Base.Id + ": FirstStaff must not be negative.");
        if (FirstStaff != null && Upgrade.IsPermit) throw new InvalidOperationException(Base.Id + ": a permit adds no room, so FirstStaff needs a built first upgrade.");
        if (Found && (Menu || VendorNpcId.Length > 0 || Upgrade.RightsPrice > 0))
            throw new InvalidOperationException(Base.Id + ": a found site has no vendor, no menu and no rights to sell.");
        if (Found && FirstStaff == null)
            throw new InvalidOperationException(Base.Id + ": the game's employee limit belongs to the site that sells the property, so a found site names FirstStaff.");
        if (Menu && !Upgrade.IsPermit) throw new InvalidOperationException(Base.Id + ": a menu site starts with a permit.");
        if (FollowUps.Select(f => f.UpgradeId).Distinct().Count() != FollowUps.Count) throw new InvalidOperationException(Base.Id + " lists a follow-up twice.");
        foreach (var followUp in FollowUps)
        {
            var upgrade = Base.Upgrades.FirstOrDefault(u => u.Id == followUp.UpgradeId)
                ?? throw new InvalidOperationException(Base.Id + " has no follow-up upgrade " + followUp.UpgradeId);
            if (upgrade.IsPermit) throw new InvalidOperationException(followUp.UpgradeId + ": a follow-up is built, not a permit.");
            if (upgrade.Phases.Count > 0 && (followUp.QuestType == null || string.IsNullOrWhiteSpace(followUp.OrderEntry)))
                throw new InvalidOperationException(followUp.UpgradeId + " has stages, so it needs a quest class and the text OrderEntry.");
            if (followUp.Staff < 0) throw new InvalidOperationException(followUp.UpgradeId + ": staff must not be negative.");
            if (followUp.StaffAfterStory < 0) throw new InvalidOperationException(followUp.UpgradeId + ": the story step for staff must not be negative.");
            if (upgrade.Hidden && Menu) throw new InvalidOperationException(followUp.UpgradeId + ": a menu lists every build, so it cannot hide one.");
            if (followUp.VehicleClear.Count > 0 && string.IsNullOrWhiteSpace(followUp.VehicleBlocked))
                throw new InvalidOperationException(followUp.UpgradeId + " keeps vehicles off an area, so it needs the text VehicleBlocked.");
            if (!Needs(upgrade, UpgradeId)) throw new InvalidOperationException(followUp.UpgradeId + " must need " + UpgradeId + ".");
        }
        foreach (var story in Stories)
        {
            if (!Base.Upgrades.Any(u => u.Id == story.UpgradeId)) throw new InvalidOperationException(Base.Id + " has a story for the unknown build " + story.UpgradeId + ".");
            if (story.Steps.Count == 0 || story.StartAt < 0 || story.StartAt >= story.Steps.Count)
                throw new InvalidOperationException(story.UpgradeId + ": a story needs steps, and its page must open before the last one.");
            if (story.Payment is { } payment)
            {
                var permit = Base.Upgrades.FirstOrDefault(u => u.Id == payment.PermitId)
                    ?? throw new InvalidOperationException(story.UpgradeId + ": the story's payment names the unknown permit " + payment.PermitId + ".");
                if (!permit.IsPermit) throw new InvalidOperationException(payment.PermitId + ": a story's payment is a permit.");
                if (!permit.Prerequisites.Contains(story.UpgradeId)) throw new InvalidOperationException(payment.PermitId + " must need " + story.UpgradeId + ".");
                if (BuildIds.Contains(payment.PermitId)) throw new InvalidOperationException(payment.PermitId + ": a story's payment is not in the folder.");
                if (payment.SetsTo <= payment.OpenAt) throw new InvalidOperationException(payment.PermitId + ": a payment moves the story forward.");
            }
        }
        foreach (var upgrade in Base.Upgrades)
        {
            foreach (var effect in upgrade.Effects)
                if (effect.Kind != UpgradeEffectKinds.WorldState)
                    throw new InvalidOperationException(upgrade.Id + " uses the unknown effect kind " + effect.Kind);
            foreach (var phase in upgrade.Phases)
                if (!PhaseTitles.ContainsKey(phase.Id))
                    throw new InvalidOperationException(upgrade.Id + " has no title for phase " + phase.Id);
        }
    }

    // The engine has already refused cycles, so the walk ends.
    private bool Needs(UpgradeDefinition upgrade, string id) =>
        upgrade.Prerequisites.Any(p => p == id || Needs(UpgradeOf(p), id));
}

internal static class UpgradeEffectKinds
{
    public const string WorldState = "world-state";
}
