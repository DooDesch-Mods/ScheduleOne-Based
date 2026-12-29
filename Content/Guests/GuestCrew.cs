using Based.Content.SiteCrews;
using Based.Core;
using Based.UI;
using Personnel.Model;
using UnityEngine;

namespace Based.Content.Guests;

// The crew that builds for other mods. There is one, so of several running builds it works at the one ordered first that
// has work for it today. Its stations come from the plan.
internal sealed class GuestCrew : ConstructionCrew
{
    internal const string ForemanId = "based_guest_foreman";
    internal const string CarpenterId = "based_guest_carpenter";
    internal const string FitterId = "based_guest_fitter";
    internal static readonly GuestCrew Instance = new();

    private SiteDefinition? _site;

    // Every peer picks the same site, because the order number comes with the host's state.
    internal void TickSites()
    {
        var running = GuestSites.All
            .Where(site => !GuestSites.Waiting(site))
            .Select(site => (Site: site, Id: Mod.Constructing(site)))
            .Where(s => s.Id != null)
            .Select(s => (s.Site, State: Mod.Engine.GetUpgrade(s.Site.Base.Id, s.Id!), Phase: Mod.Engine.CurrentPhase(s.Site.Base.Id, s.Id!)))
            .Where(s => s.Phase != null && Spots(s.Site, s.Phase).Count > 0)
            .OrderBy(s => s.State.OrderedAt).ThenBy(s => s.Site.Base.Id, StringComparer.Ordinal).ToArray();
        if (running.Length == 0)
        {
            Follow("");
            RainedOut(false);
            Update(UpgradeStage.RightsMissing, null);
        }
        else
        {
            var (site, state, phase) = running[0];
            if (_site != site) Mod.Log("The crew for other mods' builds works at " + site.Base.Id + (running.Length > 1 ? "; " + (running.Length - 1) + " more site(s) wait for it." : "."));
            _site = site;
            Follow(state.UpgradeId);
            RainedOut(state.WasRainedOut());
            Update(state.Stage, phase);
        }
        Tick();
    }

    private static IReadOnlyList<CrewSpot> Spots(SiteDefinition? site, string? phase) =>
        site?.Guest != null && phase != null && site.Guest.Crew.TryGetValue(phase, out var spots) ? spots : Array.Empty<CrewSpot>();

    private CrewSpot[] SpotsOf(int index, string? phase) => Spots(_site, phase).Where(s => (int)s.Role == index).ToArray();

    protected override string Tag => "workers for other mods";
    protected override string BaseId => _site?.Base.Id ?? "";
    protected override string[] Ids { get; } = { ForemanId, CarpenterId, FitterId };
    protected override string[] Names { get; } = { "Hank Dorsey", "Pete Lindqvist", "Ruben Salas" };
    // Hidden until a build runs, next to the crew of the Storage Unit in its back.
    protected override Vector3 SpawnPosition => new(-5.6f, .1f, 112f);
    protected override bool Owns(Personnel.PersonnelNpc npc) => npc is GuestWorkerNpc;

    protected override bool OnJob(int index, string? phase) => SpotsOf(index, phase).Length > 0;

    protected override Vector3 WorkPoint(int index, bool secondary, string? phase) => Spot(index, secondary, phase).At;

    protected override Vector3 ContactPoint(int index, bool secondary, string? phase) => Spot(index, secondary, phase).Work;

    private CrewSpot Spot(int index, bool secondary, string? phase)
    {
        var spots = SpotsOf(index, phase);
        // Only a worker without a part in the day has no spot, and that one is hidden.
        if (spots.Length == 0) return new CrewSpot((CrewRole)index, SpawnPosition, SpawnPosition);
        return spots[secondary && spots.Length > 1 ? 1 : 0];
    }

    protected override bool WantsHammer(int index, bool secondary, string? phase) => index != 0;

    protected override string Line(int index, string? phase) =>
        index == 0 && _site != null && phase != null && _site.PhaseTitles.TryGetValue(phase, out string? title)
            ? Text.T(title) + ". " + Text.T("Keep the site clear, please.") : Text.T("Keep the site clear, please.");

    protected override NpcAppearance CreateAppearance(int index)
    {
        var skin = index == 0 ? new Color(0.80f, 0.60f, 0.47f, 1f) : index == 1
            ? new Color(0.90f, 0.74f, 0.62f, 1f) : new Color(0.55f, 0.38f, 0.28f, 1f);
        return new NpcAppearance
        {
            Gender = 0,
            Height = index == 0 ? 1.02f : index == 1 ? 0.98f : 1.04f,
            Weight = index == 0 ? 0.62f : index == 1 ? 0.40f : 0.52f,
            SkinColor = skin,
            LeftEyeLidColor = skin,
            RightEyeLidColor = skin,
            HairPath = index == 0 ? "Avatar/Hair/Balding/Balding" : "Avatar/Hair/BuzzCut/BuzzCut",
            HairColor = index == 0 ? new Color(0.42f, 0.40f, 0.38f, 1f) : index == 1 ? new Color(0.62f, 0.46f, 0.24f, 1f) : new Color(0.09f, 0.07f, 0.06f, 1f),
            EyebrowScale = 1.0f,
            EyebrowThickness = 0.9f,
            LeftEyeTop = 0.5f,
            RightEyeTop = 0.5f,
            LeftEyeBottom = 0.1f,
            RightEyeBottom = 0.1f,
            PupilDilation = 0.55f,
            FaceLayers = new List<NpcLayer>
            {
                new() { Path = "Avatar/Layers/Face/Face_Neutral", Tint = Color.black },
                new() { Path = "Avatar/Layers/Face/FacialHair_Stubble", Tint = Color.black }
            },
            BodyLayers = new List<NpcLayer>
            {
                new() { Path = index == 1 ? "Avatar/Layers/Top/Overalls" : "Avatar/Layers/Top/T-Shirt",
                    Tint = index == 0 ? new Color(0.24f, 0.30f, 0.38f, 1f) : index == 1 ? new Color(0.72f, 0.52f, 0.18f, 1f) : new Color(0.36f, 0.38f, 0.34f, 1f) },
                new() { Path = "Avatar/Layers/Bottom/Jeans", Tint = index == 2 ? new Color(0.30f, 0.26f, 0.20f, 1f) : new Color(0.20f, 0.24f, 0.32f, 1f) }
            },
            Accessories = new List<NpcLayer>
            {
                new() { Path = "Avatar/Accessories/Feet/CombatBoots/CombatBoots", Tint = new Color(0.20f, 0.15f, 0.10f, 1f) }
            }
        };
    }
}

public abstract class GuestWorkerNpc : Personnel.PersonnelNpc { }

public sealed class GuestForeman : GuestWorkerNpc { protected override string DefId => GuestCrew.ForemanId; }
public sealed class GuestCarpenter : GuestWorkerNpc { protected override string DefId => GuestCrew.CarpenterId; }
public sealed class GuestFitter : GuestWorkerNpc { protected override string DefId => GuestCrew.FitterId; }
