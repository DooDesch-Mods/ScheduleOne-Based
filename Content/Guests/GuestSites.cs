using System.Reflection;
using System.Text.RegularExpressions;
using Based.Core;
using Based.Runtime;
using Based.UI;
using DooDesch.Localization;
using MapExpansions;
using UnityEngine;
using Property = Il2CppScheduleOne.Property.Property;

namespace Based.Content.Guests;

// What Based keeps of another mod's plan beside the site made from it. Crew holds the spots per phase id.
internal sealed record GuestPlan(string Owner, PropertyPlan Plan, IReadOnlyDictionary<string, IReadOnlyList<CrewSpot>> Crew, IReadOnlyDictionary<string, byte[]> Photos);

// The properties other mods hand in through BasedApi.Properties. Each becomes a site like Based's own: a permit and builds
// at Ray, with everything behind it. Plans are collected while mods initialize and checked once, when all of them had
// their turn; a bad one costs only itself.
internal static class GuestSites
{
    private const int MaxBuilds = 6, MaxNights = 30, MaxPrice = 100_000_000, MaxStaff = 20, MaxText = 200;
    private const float CheckInterval = .5f;
    // How long a client waits for a property the other mod still has to put into the scene, and when the host calls it gone.
    private const float WaitForProperty = 20f;

    private static readonly Regex PlanId = new("^[a-z0-9][a-z0-9.-]{2,47}$"), BuildId = new("^[a-z0-9][a-z0-9-]{0,31}$");
    private static readonly List<(PropertyPlan Plan, Assembly? From)> Collected = new();
    private static readonly Dictionary<string, Assembly> Texts = new(StringComparer.Ordinal);
    // World state targets of the taken plans, each with its site.
    private static readonly Dictionary<string, SiteDefinition> Targets = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, PropertyBuildState> Told = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Gone = new(StringComparer.Ordinal), Deferred = new(StringComparer.Ordinal);
    // The plans the host has too; null until its first snapshot.
    private static HashSet<string>? _host;
    private static bool _closed;
    private static float _next, _waitingSince = -1;

    internal static IReadOnlyList<SiteDefinition> All { get; private set; } = Array.Empty<SiteDefinition>();
    internal static event Action<PropertyBuildState>? BuildChanged;

    internal static bool Collect(PropertyPlan? plan, Assembly? from)
    {
        string owner = Name(from);
        if (plan == null) { MelonLoader.MelonLogger.Warning("[Based] Property plan from " + owner + " refused: it is null."); return false; }
        if (_closed)
        {
            MelonLoader.MelonLogger.Warning("[Based] Property plan " + plan.Id + " from " + owner + " refused: it came too late. Register plans in OnInitializeMelon.");
            return false;
        }
        Collected.Add((plan, from));
        return true;
    }

    private static string Name(Assembly? assembly) => assembly?.GetName().Name ?? "an unknown mod";

    // Checks the collected plans against each other, Based's own sites and MapExpansions, and returns the sites of the good ones.
    internal static IReadOnlyList<SiteDefinition> Close(IReadOnlyList<SiteDefinition> own)
    {
        _closed = true;
        GuestQuests.Validate();
        var taken = new List<SiteDefinition>();
        foreach (var (plan, from) in Collected)
        {
            try
            {
                var site = Convert(plan, from, own.Concat(taken).ToList());
                taken.Add(site);
                foreach (var target in TargetsOf(site)) Targets[target] = site;
                foreach (string text in TextsOf(plan)) if (from != null) Texts.TryAdd(text, from);
                Mod.Log("Property plan " + plan.Id + " from " + Name(from) + " taken: " + plan.Builds.Count + " build(s) at " + plan.PropertyCode + ".");
            }
            catch (Exception error)
            {
                Mod.Warn("Property plan " + plan.Id + " from " + Name(from) + " refused: " + error.Message
                    + (error is PlanException or DefinitionException ? "" : "\n" + error));
            }
        }
        Text.Foreign = text => Texts.TryGetValue(text, out var assembly) ? L10n.TFor(assembly, text) : null;
        All = taken;
        return All;
    }

    // Takes everything back when the plans could not join Based's sites.
    internal static void Drop()
    {
        All = Array.Empty<SiteDefinition>();
        Targets.Clear();
    }

    private sealed class PlanException : Exception
    {
        internal PlanException(string message) : base(message) { }
    }

    private static void Require(bool holds, string otherwise)
    {
        if (!holds) throw new PlanException(otherwise);
    }

    private static IEnumerable<string> TargetsOf(SiteDefinition site) => site.Base.Upgrades.SelectMany(u => u.Effects).Select(e => e.TargetId).Distinct();

    private static IEnumerable<string> TextsOf(PropertyPlan plan) => new[] { plan.Name, plan.VendorLine }
        .Concat(plan.Existing.Select(r => r.Room.Label ?? ""))
        .Concat(plan.Builds.SelectMany(b => new[] { b.Name, b.Done, b.PurchaseLine }.Concat(b.Notes).Concat(b.Phases.Select(p => p.Name)).Concat(b.Drawing.Select(r => r.Room.Label ?? ""))))
        .Where(t => !string.IsNullOrEmpty(t));

    private static SiteDefinition Convert(PropertyPlan plan, Assembly? from, IReadOnlyList<SiteDefinition> others)
    {
        Require(plan.Id != null && PlanId.IsMatch(plan.Id), "the plan id needs 3 to 48 lower case letters, digits, dots or dashes.");
        Require(!string.IsNullOrWhiteSpace(plan.PropertyCode), "the property code is empty.");
        Require(!string.IsNullOrWhiteSpace(plan.Name), "the property has no name.");
        Require(plan.PermitPrice is >= 1 and <= MaxPrice, "the permit needs a price of at least $1.");
        Require(plan.Builds is { Count: >= 1 and <= MaxBuilds }, "a plan has one to " + MaxBuilds + " builds.");
        Require(plan.Existing != null && plan.Builds.All(b => b != null), "a list or build is null.");
        foreach (var b in plan.Builds)
            Require(b.Requires != null && b.Phases != null && b.Drawing != null && b.KeepClear != null && b.StaffSpots != null && b.Notes != null &&
                b.Phases.All(p => p?.Crew != null), "build " + b.Id + " has a list that is null.");
        foreach (string text in TextsOf(plan))
            Require(text.Length <= MaxText && !text.Any(c => c is '{' or '}' || char.IsControl(c)), "the text '" + text + "' is longer than " + MaxText + " characters or has braces or line breaks.");
        Require(Finite(plan.Marker), "Marker is no valid position.");

        var twice = others.FirstOrDefault(s => string.Equals(s.Base.Id, plan.Id, StringComparison.OrdinalIgnoreCase));
        Require(twice == null, "the plan id is taken by " + OwnerOf(twice) + ".");
        var expanded = others.FirstOrDefault(s => string.Equals(s.Base.PropertyId, plan.PropertyCode, StringComparison.OrdinalIgnoreCase));
        Require(expanded == null, "the property " + plan.PropertyCode + " is already expanded by " + OwnerOf(expanded) + ".");

        string Full(string build) => plan.Id + "." + build;
        string permit = Full("permit");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in plan.Builds)
        {
            Require(b.Id != null && BuildId.IsMatch(b.Id) && b.Id != "permit", "the build id '" + b.Id + "' needs 1 to 32 lower case letters, digits or dashes and is not 'permit'.");
            Require(ids.Add(b.Id!), "the build id " + b.Id + " is used twice.");
            Require(!string.IsNullOrWhiteSpace(b.Name), "build " + b.Id + " has no name.");
            Require(b.Price is >= 1 and <= MaxPrice, "build " + b.Id + " needs a price of at least $1.");
            Require(b.Nights is >= 1 and <= MaxNights, "build " + b.Id + " takes 1 to " + MaxNights + " nights.");
            Require(b.Staff is >= 0 and <= MaxStaff, "build " + b.Id + " adds 0 to " + MaxStaff + " employees.");
            Require(b.Drawing.Any(r => r.Room.Kind == PlanRoomKind.New), "build " + b.Id + " draws no new room (PlanRect.New).");
            Require(b.Drawing.Concat(plan.Existing!).All(Drawable), "build " + b.Id + " draws an area without a size.");
            Require(b.KeepClear.All(k => Finite(k.center) && Finite(k.size)) && b.StaffSpots.All(s => Finite(s.At) && Finite(s.Faces)), "build " + b.Id + " has an invalid position.");
            foreach (var p in b.Phases)
            {
                Require(!string.IsNullOrWhiteSpace(p.Name), "a phase of " + b.Id + " has no name.");
                Require(p.Crew.All(c => Enum.IsDefined(typeof(CrewRole), c.Role) && Finite(c.At) && Finite(c.Work)), "phase " + p.Name + " of " + b.Id + " has an invalid crew spot.");
                Require(p.Crew.GroupBy(c => c.Role).All(g => g.Count() <= 2), "phase " + p.Name + " of " + b.Id + " gives a worker more than two spots.");
            }
        }
        Require(plan.Builds.Select(b => b.Name).Distinct().Count() == plan.Builds.Count, "two builds share a name.");
        foreach (var b in plan.Builds)
            foreach (string need in b.Requires) Require(ids.Contains(need), "build " + b.Id + " requires the unknown build " + need + ".");
        var known = others.SelectMany(s => s.Base.Upgrades.Select(u => u.Id)).ToHashSet(StringComparer.Ordinal);
        foreach (string id in ids.Append("permit")) Require(!known.Contains(Full(id)), "the id " + Full(id) + " is taken.");

        string PhaseId(PropertyBuild b, int index) => Full(b.Id) + "-" + (index + 1);
        var definition = new BaseDefinition(plan.Id!, plan.PropertyCode, new[]
        {
            new UpgradeDefinition(permit, plan.PermitPrice, 0, 0, Array.Empty<string>(), Array.Empty<ConstructionPhase>(), Array.Empty<UpgradeEffect>())
        }.Concat(plan.Builds.Select(b => new UpgradeDefinition(Full(b.Id), 0, b.Price, b.Nights,
            b.Requires.Select(Full).Prepend(permit).ToArray(),
            b.Phases.Select((p, i) => new ConstructionPhase(PhaseId(b, i), p.AfterNight, p.State, p.OpenToRain)).ToArray(),
            new[] { new UpgradeEffect(UpgradeEffectKinds.WorldState, ExpansionOf(plan, b), b.DoneState) },
            OrderDayWorldState: string.IsNullOrEmpty(b.OrderDayState) ? null : b.OrderDayState,
            PooledPage: b.Phases.Count > 0))).ToArray());
        // The engine's own rules: phases in order, no circles, every state named.
        DefinitionRegistry.Create(new[] { definition });
        CheckWorld(plan, others);

        string name = plan.Name.Trim();
        string slug = plan.Id!.Replace('.', '-');
        Require(others.All(s => s.BoardSurfaceId != BoardId(slug)), "the plan id is too close to that of another plan.");
        var site = new SiteDefinition
        {
            Base = definition,
            UpgradeId = permit,
            Menu = true,
            Guest = new GuestPlan(Name(from), plan,
                plan.Builds.SelectMany(b => b.Phases.Select((p, i) => (Id: PhaseId(b, i), p.Crew))).ToDictionary(p => p.Id, p => (IReadOnlyList<CrewSpot>)p.Crew.ToArray()),
                new Dictionary<string, byte[]>()),
            PropertyName = name,
            VendorNpcId = PlanCopies.RayId,
            VendorContainerId = "based_guest_" + slug.Replace('-', '_') + "_plan",
            VendorLine = string.IsNullOrWhiteSpace(plan.VendorLine) ? "Sure. I know a crew that can handle that place." : plan.VendorLine,
            Title = Text.With("Expansion: {0}", name),
            FolderItemId = "based_guest_" + slug.Replace('-', '_') + "_folder",
            BoardSurfaceId = BoardId(slug),
            BuyFirst = Text.With("Buy this property first: {0}", name),
            QuestMarker = plan.Marker,
            PhaseTitles = plan.Builds.SelectMany(b => b.Phases.Select((p, i) => (Id: PhaseId(b, i), p.Name))).ToDictionary(p => p.Id, p => p.Name),
            PhaseSounds = plan.Builds.SelectMany(b => b.Phases.Select((p, i) => (Id: PhaseId(b, i), p.Sound))).ToDictionary(p => p.Id, p => SoundOf(p.Sound)),
            Plan = plan.Existing!.Select(r => r.Room).ToArray(),
            FollowUps = plan.Builds.Select(b => new SiteFollowUp(Full(b.Id), Text.With("{0}: {1}", b.Name, name),
                string.IsNullOrWhiteSpace(b.Done) ? "Ready to move in" : b.Done, b.Notes.ToArray())
            {
                Name = b.Name,
                QuestType = b.Phases.Count > 0 ? typeof(GuestQuest) : null,
                OrderEntry = b.Phases.Count > 0 ? "Order the construction from Ray" : "",
                KeepClear = b.KeepClear.ToArray(),
                Staff = b.Staff,
                Places = b.StaffSpots.Select(s => new StaffPlace(s.At, s.Faces)).ToArray(),
                Floor = b.Floor,
                PurchaseLine = b.PurchaseLine,
                Plan = DrawingOf(plan, b)
            }).ToArray()
        };
        site.Validate();
        return site;
    }

    private static string BoardId(string slug) => "based-guest-" + slug + "-board";

    private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    private static bool Drawable(PlanRect rect)
    {
        var r = rect.Room;
        return float.IsFinite(r.MinX) && float.IsFinite(r.MinZ) && float.IsFinite(r.MaxX) && float.IsFinite(r.MaxZ) && r.MaxX - r.MinX > .01f && r.MaxZ - r.MinZ > .01f;
    }

    private static WorkSound SoundOf(PhaseSound sound) => sound switch
    {
        PhaseSound.Interior => WorkSound.Interior,
        PhaseSound.Breach => WorkSound.Breach,
        _ => WorkSound.Frame
    };

    private static string OwnerOf(SiteDefinition? site) => site == null ? "" : site.Guest != null ? site.Guest.Owner : "Based itself";

    private static string ExpansionOf(PropertyPlan plan, PropertyBuild build) => string.IsNullOrEmpty(build.Expansion) ? plan.Expansion ?? "" : build.Expansion;

    // The site as it stands when this build is ordered: the property, the rooms of the builds it needs, then its own.
    private static PlanRoom[] DrawingOf(PropertyPlan plan, PropertyBuild build)
    {
        var before = plan.Builds.Where(b => b != build && Needs(plan, build, b.Id));
        return plan.Existing.Select(r => r.Room)
            .Concat(before.SelectMany(b => b.Drawing).Where(r => r.Room.Kind != PlanRoomKind.Opening).Select(r => r.Room with { Kind = PlanRoomKind.Existing }))
            .Concat(build.Drawing.Select(r => r.Room)).ToArray();
    }

    // The definition check has refused circles before this runs.
    private static bool Needs(PropertyPlan plan, PropertyBuild build, string id) =>
        build.Requires.Any(r => r == id || Needs(plan, plan.Builds.First(b => b.Id == r), id));

    private static void CheckWorld(PropertyPlan plan, IReadOnlyList<SiteDefinition> others)
    {
        foreach (var group in plan.Builds.GroupBy(b => ExpansionOf(plan, b)))
        {
            string expansion = group.Key;
            Require(expansion.Length > 0, "build " + group.First().Id + " names no expansion.");
            Require(MapExpansionsApi.Expansions.Contains(expansion), "MapExpansions knows no expansion " + expansion + ". Register it before the plan.");
            var user = others.FirstOrDefault(s => TargetsOf(s).Contains(expansion));
            Require(user == null, "the expansion " + expansion + " belongs to " + OwnerOf(user) + ".");
            var builds = group.ToArray();
            for (int i = 0; i < builds.Length; i++)
                for (int k = i + 1; k < builds.Length; k++)
                    Require(Needs(plan, builds[i], builds[k].Id) || Needs(plan, builds[k], builds[i].Id),
                        "the builds " + builds[i].Id + " and " + builds[k].Id + " switch the same expansion, so one has to require the other.");
            // No world stands yet, so MapExpansions only looks the state up and remembers it; the last call takes that back.
            try
            {
                foreach (var b in builds)
                    foreach (string state in b.Phases.Select(p => p.State).Append(b.DoneState).Append(b.OrderDayState).Where(s => !string.IsNullOrEmpty(s)))
                        Require(MapExpansionsApi.TrySetWorldState(expansion, state, out string error), "build " + b.Id + ": " + error + ".");
            }
            finally { MapExpansionsApi.TrySetWorldState(expansion, "", out _); }
        }
    }

    // ------------------------------------------------------------------------------------------- the world --

    // True while the property of this plan is not in the scene: the other mod adds it later, or no longer has it.
    internal static bool Waiting(SiteDefinition site)
    {
        if (site.Guest == null) return false;
        foreach (var property in Property.Properties)
            if (property != null && property.PropertyCode == site.Base.PropertyId) return false;
        return true;
    }

    // Whether this world state has to wait for its property. A target without a state needs none.
    internal static bool Defer(string target, string state)
    {
        bool waits = state.Length > 0 && Targets.TryGetValue(target, out var site) && Waiting(site);
        if (!waits) { Deferred.Remove(target); return false; }
        if (Deferred.Add(target)) Mod.Log("World state " + target + "/" + state + " waits for the property " + Targets[target].Base.PropertyId + ".");
        return true;
    }

    // On a client: whether a wait for a property is still worth it. The host drops a join that never acknowledges.
    internal static bool KeepsJoinWaiting()
    {
        if (Deferred.Count == 0) { _waitingSince = -1; return false; }
        if (_waitingSince < 0) _waitingSince = Time.unscaledTime;
        return Time.unscaledTime - _waitingSince < WaitForProperty;
    }

    // " (from ModName)" for a target of another mod's plan.
    internal static string Origin(string target) => Targets.TryGetValue(target, out var site) ? " (from " + site.Guest!.Owner + ")" : "";

    // The other mod behind a world state failure, or nothing.
    internal static string? OwnerInFailure(string failure) =>
        Targets.Where(t => failure.Contains(" " + t.Key + "/", StringComparison.Ordinal)).Select(t => t.Value.Guest!.Owner).FirstOrDefault();

    // The game loads what stands on a property in PropertiesLoader.Load, and other mods add theirs right before it. So the
    // extended floor and the employee limit have to be there now.
    internal static void BeforePropertiesLoad()
    {
        if (Deferred.Count == 0 && !All.Any(s => Mod.Constructing(s) != null || s.BuildIds.Any(id => Mod.StageOf(s, id) == UpgradeStage.Complete))) return;
        Mod.ReapplyWorld("before the game loads the properties");
    }

    // ------------------------------------------------------------------------------------------- co-op --

    internal static string[] Ids => All.Select(s => s.Base.Id).ToArray();

    internal static void HostHas(IEnumerable<string>? ids)
    {
        var now = new HashSet<string>(ids ?? Array.Empty<string>(), StringComparer.Ordinal);
        if (_host == null)
            foreach (var site in All.Where(s => !now.Contains(s.Base.Id)))
                Mod.Warn("The host has no plan " + site.Base.Id + "; the builds from " + site.Guest!.Owner + " are not for sale in this game.");
        _host = now;
    }

    // Whether Ray sells this site's builds here: the property is in the scene, and in co-op the host knows the plan.
    internal static bool Sold(SiteDefinition site) => site.Guest == null || !Waiting(site) && (NativeBus.IsHost || _host?.Contains(site.Base.Id) == true);

    // ------------------------------------------------------------------------------------------- news --

    internal static PropertyBuildState? StateOf(string planId, string buildId)
    {
        var site = Mod.Initialized ? All.FirstOrDefault(s => s.Base.Id == planId) : null;
        var build = site?.Guest!.Plan.Builds.FirstOrDefault(b => b.Id == buildId);
        return build == null ? null : Read(site!, build);
    }

    private static PropertyBuildState Read(SiteDefinition site, PropertyBuild build)
    {
        string id = site.Base.Id + "." + build.Id;
        var state = Mod.Engine.GetUpgrade(site.Base.Id, id);
        var stage = state.Stage switch
        {
            UpgradeStage.Constructing => BuildStage.UnderConstruction,
            UpgradeStage.Complete => BuildStage.Finished,
            _ => BuildStage.NotOrdered
        };
        string? phase = Mod.Engine.CurrentPhase(site.Base.Id, id);
        int number = phase == null ? 0 : 1 + site.UpgradeOf(id).Phases.ToList().FindIndex(p => p.Id == phase);
        return new PropertyBuildState(site.Base.Id, build.Id, stage, number, Math.Min(state.CompletedCycles, build.Nights), build.Nights);
    }

    internal static void Reset()
    {
        Told.Clear();
        Gone.Clear();
        Deferred.Clear();
        _host = null;
        _next = 0;
        _waitingSince = -1;
    }

    // Every peer, while a save is loaded and in sync.
    internal static void Tick(float sinceLoad)
    {
        if (All.Count == 0 || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        if (Deferred.Any(t => !Waiting(Targets[t])))
        {
            Mod.Warn("A property of another mod came into the scene after the save was loaded; its builds go up now. Things placed in them may be missing.");
            Mod.ReapplyWorld("a property came late");
        }
        foreach (var site in All)
        {
            if (Waiting(site))
            {
                if (sinceLoad > WaitForProperty && Gone.Add(site.Base.Id))
                    Mod.Warn("The property " + site.Base.PropertyId + " of " + site.Guest!.Owner + " is not in this game. Its builds are paused and stay in the save.");
                continue;
            }
            foreach (var build in site.Guest!.Plan.Builds)
            {
                var now = Read(site, build);
                string key = site.Base.Id + "." + build.Id;
                Told.TryGetValue(key, out var before);
                if (now.Stage == (before?.Stage ?? BuildStage.NotOrdered) && now.Phase == (before?.Phase ?? 0)) continue;
                // The other mod reacts to a world that stands.
                if (!Mod.WorldSettled || !MapExpansionsApi.IsWorldStateApplied(ExpansionOf(site.Guest.Plan, build))) continue;
                Told[key] = now;
                Mod.Log("Build " + key + " is now " + now.Stage + (now.Phase > 0 ? ", phase " + now.Phase : "") + "; telling " + site.Guest.Owner + ".");
                foreach (var handler in BuildChanged?.GetInvocationList() ?? Array.Empty<Delegate>())
                {
                    try { ((Action<PropertyBuildState>)handler)(now); }
                    catch (Exception error) { Mod.Error("A mod failed on the news about build " + key + ": " + error); }
                }
            }
        }
    }
}

// Last of all prefixes: other mods create their properties in theirs.
[HarmonyLib.HarmonyPatch(typeof(Il2CppScheduleOne.Persistence.Loaders.PropertiesLoader), nameof(Il2CppScheduleOne.Persistence.Loaders.PropertiesLoader.Load), typeof(string))]
internal static class GuestWorldBeforeProperties
{
    [HarmonyLib.HarmonyPriority(HarmonyLib.Priority.Last)]
    private static void Prefix()
    {
        if (!Mod.Initialized || GuestSites.All.Count == 0) return;
        try { GuestSites.BeforePropertiesLoad(); }
        catch (Exception error) { Mod.Fail("building other mods' expansions", error); }
    }
}
