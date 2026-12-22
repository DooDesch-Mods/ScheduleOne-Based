using Based.Content.SiteCrews;
using Personnel.Model;
using UnityEngine;

namespace Based.Content.Sewer;

// Jen's crew at the Sewer Office: a foreman at the table in the south-east corner and two diggers who work the rock on the
// first night and lay brick on the second; the mushroom room needs only one of them. On the order day only the foreman is
// on site.
internal sealed class SewerCrew : ConstructionCrew
{
    internal const string ForemanId = "based_sewer_foreman";
    internal const string DiggerAId = "based_sewer_digger_a";
    internal const string DiggerBId = "based_sewer_digger_b";
    internal static readonly SewerCrew Instance = new();

    private const float Floor = SewerHall.Floor;
    private static readonly HashSet<string> WarnedPhases = new(StringComparer.Ordinal);

    private sealed record Station(Vector3 At, Vector3 Face);

    // The foreman reads the plan at the table and turns to the north wall; the diggers' two stations per phase.
    private static readonly Station[] Foreman =
    {
        St(53.6f, 70.75f, 53.6f, .7f, 69.65f),
        St(52.35f, 71.35f, 51.1f, 1.2f, 75.05f)
    };

    // On the mushroom room the foreman turns to the old west door instead.
    private static readonly Station ForemanToWest = St(52.35f, 71.35f, 47.15f, 1.2f, 72.3f);

    private static readonly Dictionary<string, Station[][]> Phases = new(StringComparer.Ordinal)
    {
        // The adit: both at the rock face, then each at a side wall between the timber sets.
        ["hall-breach"] = new[]
        {
            new[] { St(50.7f, 78.45f, 50.7f, .9f, 79.05f), St(50.1f, 77.1f, 49.6f, 1.1f, 77.1f) },
            new[] { St(51.85f, 78.45f, 51.85f, 1.3f, 79.05f), St(52.1f, 77.75f, 52.6f, .8f, 77.75f) }
        },
        // The walled hall: the masons point the brick of the west and north walls; the scaffold stands at the east wall.
        ["hall-shell"] = new[]
        {
            new[] { St(47.75f, 82.5f, 47.15f, 1.2f, 82.5f), St(48.2f, 89.4f, 48.2f, 1.6f, 90.05f) },
            new[] { St(53.55f, 81.3f, 54.15f, 1.4f, 81.3f), St(51.4f, 89.4f, 51.4f, .9f, 90.05f) }
        },
        // The mushroom room needs one digger, at the rock of its west wall and then at its north wall.
        ["room-breach"] = new[]
        {
            new[] { St(40.75f, 75.6f, 40.15f, 1.1f, 75.6f), St(43.4f, 79.95f, 43.4f, 1.2f, 80.55f) },
            new[] { St(40.75f, 75.6f, 40.15f, 1.1f, 75.6f) }
        }
    };

    private static Station St(float x, float z, float faceX, float faceRise, float faceZ) =>
        new(new Vector3(x, Floor, z), new Vector3(faceX, Floor + faceRise, faceZ));

    protected override string Tag => "sewer workers";
    protected override string BaseId => SewerDefinition.BaseId;
    protected override string[] Ids { get; } = { ForemanId, DiggerAId, DiggerBId };
    protected override string[] Names { get; } = { "Gus Ferreira", "Tomas Kral", "Ade Okafor" };
    protected override string Region => "Downtown";
    // In the office's south-west corner, beside the door.
    protected override Vector3 SpawnPosition => new(48.6f, Floor + .1f, 68.2f);
    protected override bool Owns(Personnel.PersonnelNpc npc) => npc is SewerWorkerNpc;

    // The foreman is at the table from the order day on; the diggers come with the first night.
    protected override bool WorksOn(Core.UpgradeStage stage, string? phase) => stage == Core.UpgradeStage.Constructing;
    protected override bool OnJob(int index, string? phase) => index == 0 || (phase != null && (index == 1 || phase != "room-breach"));
    protected override bool WantsHammer(int index, bool secondary, string? phase) => index != 0;

    protected override NpcAppearance CreateAppearance(int index)
    {
        var skin = index == 0 ? new Color(0.62f, 0.45f, 0.33f, 1f) : index == 1
            ? new Color(0.88f, 0.72f, 0.6f, 1f) : new Color(0.32f, 0.21f, 0.15f, 1f);
        return new NpcAppearance
        {
            Gender = 0,
            Height = index == 0 ? 1.0f : index == 1 ? 1.04f : 0.97f,
            Weight = index == 0 ? 0.6f : index == 1 ? 0.5f : 0.62f,
            SkinColor = skin,
            LeftEyeLidColor = skin,
            RightEyeLidColor = skin,
            HairPath = index == 2 ? "Avatar/Hair/BuzzCut/BuzzCut" : "Avatar/Hair/Balding/Balding",
            HairColor = index == 0 ? new Color(0.22f, 0.18f, 0.15f, 1f) : index == 1 ? new Color(0.55f, 0.42f, 0.25f, 1f) : new Color(0.08f, 0.07f, 0.06f, 1f),
            EyebrowScale = 1.0f,
            EyebrowThickness = 0.9f,
            LeftEyeTop = 0.5f,
            RightEyeTop = 0.5f,
            LeftEyeBottom = 0.1f,
            RightEyeBottom = 0.1f,
            PupilDilation = 0.6f,
            FaceLayers = new List<NpcLayer>
            {
                new() { Path = "Avatar/Layers/Face/Face_Neutral", Tint = Color.black },
                new() { Path = "Avatar/Layers/Face/FacialHair_Stubble", Tint = Color.black }
            },
            BodyLayers = new List<NpcLayer>
            {
                new() { Path = index == 0 ? "Avatar/Layers/Top/T-Shirt" : "Avatar/Layers/Top/Overalls",
                    Tint = index == 0 ? new Color(0.85f, 0.55f, 0.12f, 1f) : index == 1 ? new Color(0.3f, 0.32f, 0.35f, 1f) : new Color(0.22f, 0.3f, 0.45f, 1f) },
                new() { Path = "Avatar/Layers/Bottom/Jeans", Tint = new Color(0.2f, 0.2f, 0.22f, 1f) }
            },
            Accessories = new List<NpcLayer>
            {
                new() { Path = "Avatar/Accessories/Feet/CombatBoots/CombatBoots", Tint = new Color(0.12f, 0.1f, 0.08f, 1f) }
            }
        };
    }

    protected override string Line(int index, string? phase) => index == 0
        ? Based.UI.Text.T(phase switch
        {
            "hall-breach" => "We're breaking through the north wall today.",
            "hall-shell" => "We're walling the hall today.",
            "room-breach" => "We're opening the old door today.",
            null => "We start digging tonight.",
            _ => "Talk to Jen about the builds."
        })
        : Based.UI.Text.T("Mind the rock, it comes down without asking.");

    protected override Vector3 WorkPoint(int index, bool secondary, string? phase) => StationOf(index, secondary, phase).At;

    protected override Vector3 ContactPoint(int index, bool secondary, string? phase) => StationOf(index, secondary, phase).Face;

    private static Station StationOf(int index, bool secondary, string? phase)
    {
        if (index == 0) return secondary ? (phase != null && phase.StartsWith("room-", StringComparison.Ordinal) ? ForemanToWest : Foreman[1]) : Foreman[0];
        if (phase == null || !Phases.TryGetValue(phase, out var stations))
        {
            // The first night's stations stand in for a phase this crew has no stations for.
            if (WarnedPhases.Add(phase ?? "none"))
                MelonLoader.MelonLogger.Warning("sewer workers: no stations for phase " + (phase ?? "none") + "; using the hall-breach stations");
            stations = Phases["hall-breach"];
        }
        var worker = stations[index - 1];
        return worker[secondary && worker.Length > 1 ? 1 : 0];
    }
}

public abstract class SewerWorkerNpc : Personnel.PersonnelNpc { }

public sealed class SewerForeman : SewerWorkerNpc { protected override string DefId => SewerCrew.ForemanId; }
public sealed class SewerDiggerA : SewerWorkerNpc { protected override string DefId => SewerCrew.DiggerAId; }
public sealed class SewerDiggerB : SewerWorkerNpc { protected override string DefId => SewerCrew.DiggerBId; }
