using Based.Content.SiteCrews;
using Based.Core;
using Personnel.Model;
using UnityEngine;

namespace Based.Content.MotelRoom;

public static class MotelWorkers
{
    public const string ForemanId = "based_motel_foreman";
    public const string CarpenterId = "based_motel_carpenter";
    public const string LumberjackAId = "based_motel_lumberjack_a";
    public const string LumberjackBId = "based_motel_lumberjack_b";
}

// The annex's crew. On the order day two woodcutters fell the pines, each walking between two trunks, while the foreman
// reads the plan at the site table in front of Donna's office. On the build days the woodcutters are gone and a
// carpenter works: he stakes out the lawn, nails the studs of the west wall, then works at the breakthrough.
internal sealed class MotelCrew : ConstructionCrew
{
    internal static readonly MotelCrew Instance = new();

    private const int Foreman = 0, Carpenter = 1, LumberjackA = 2, LumberjackB = 3;
    private static readonly string[] IdList = { MotelWorkers.ForemanId, MotelWorkers.CarpenterId, MotelWorkers.LumberjackAId, MotelWorkers.LumberjackBId };
    private static readonly string[] NameList = { "Hank Doyle", "Gus Pruitt", "Lyle Tanner", "Dale Mott" };

    protected override string Tag => "motel workers";
    protected override string BaseId => MotelDefinition.BaseId;
    protected override string[] Ids => IdList;
    protected override string[] Names => NameList;
    protected override Vector3 SpawnPosition => new(-67.4f, 0f, 73.4f);
    protected override bool Owns(Personnel.PersonnelNpc npc) => npc is MotelWorkerNpc;
    // The order day is the felling day, so the crew is on site from the purchase on.
    protected override bool WorksOn(UpgradeStage stage, string? phase) => stage == UpgradeStage.Constructing;
    // The loading dock is a one-night job the foreman marks out alone.
    // The cellar has no trees to fell: the foreman and the carpenter work it alone.
    protected override bool OnJob(int index, string? phase) =>
        index == Foreman || (Cellar ? index == Carpenter : !Dock && (phase == null ? index != Carpenter : index == Carpenter));

    private bool BackRoom => Upgrade == MotelDefinition.BackRoomId;
    private bool Dock => Upgrade == MotelDock.UpgradeId;
    private bool Cellar => Upgrade == MotelDefinition.CellarId;

    private (Vector3 At, Vector3 Face) Station(int index, bool secondary, string? phase) =>
        Dock ? DockStation(secondary) : Cellar ? CellarStation(index, secondary)
        : BackRoom ? BackRoomStation(index, secondary, phase) : AnnexStation(index, secondary, phase);

    // The foreman watches from the annex in front of the breakthrough; the carpenter works at the boarded west jamb.
    private static (Vector3 At, Vector3 Face) CellarStation(int index, bool secondary) => index == Foreman
        ? secondary ? (new Vector3(-71.2f, MotelAnnex.Floor, 79.4f), new Vector3(-69.9f, 1.6f, 81.0f))
            : (new Vector3(-70.6f, MotelAnnex.Floor, 79.2f), new Vector3(-69.9f, 1.6f, 81.0f))
        : secondary ? (new Vector3(-69.3f, MotelAnnex.Floor, 80.9f), new Vector3(-69.893f, 1.6f, 80.9f))
            : (new Vector3(-69.3f, MotelAnnex.Floor, 81.4f), new Vector3(-69.893f, 1.6f, 81.4f));

    // The foreman paces the pavement between the office and the circle, where the van's rear will stand, facing the circle.
    private static (Vector3 At, Vector3 Face) DockStation(bool secondary) => secondary
        ? (new Vector3(-59.8f, .1f, 80.9f), new Vector3(-59.8f, .7f, 81.9f))
        : (new Vector3(-61.2f, .1f, 80.9f), new Vector3(-61.2f, .7f, 81.9f));

    // The back room's foreman reads the plan at the site table south of the annex (turned along the path, block
    // x -68.90..-67.80, z 68.97..71.23): at its south end on the pavement, or at its west side on the lawn; the
    // woodcutters fell the two pines on the slope; the carpenter stakes the slope, works at the posts under the
    // platform, then inside at the breakthrough.
    private static (Vector3 At, Vector3 Face) BackRoomStation(int index, bool secondary, string? phase) => index switch
    {
        Foreman => secondary ? (new Vector3(-69.35f, .06f, 70.0f), new Vector3(-68.65f, .6f, 70.0f))
            : (new Vector3(-68.35f, .1f, 68.55f), new Vector3(-68.35f, .6f, 69.3f)),
        LumberjackA => secondary ? (new Vector3(-79.27f, -2.84f, 82.80f), new Vector3(-79.27f, -1.94f, 83.40f))
            : (new Vector3(-78.67f, -2.63f, 83.40f), new Vector3(-79.27f, -1.73f, 83.40f)),
        LumberjackB => secondary ? (new Vector3(-77.46f, -2.31f, 87.22f), new Vector3(-77.46f, -1.41f, 87.82f))
            : (new Vector3(-77.2f, -2.2f, 88.56f), new Vector3(-77.46f, -1.3f, 87.82f)),
        _ => phase switch
        {
            "backroom-clearing" => secondary ? (new Vector3(-80.4f, -3.48f, 86.4f), new Vector3(-80.95f, -3.2f, 86.87f))
                : (new Vector3(-78.4f, -2.33f, 80.95f), new Vector3(-78.4f, -2.0f, 81.45f)),
            "backroom-posts" => secondary ? (new Vector3(-78.0f, -2.54f, 86.3f), new Vector3(-78.4f, -1.0f, 86.87f))
                : (new Vector3(-78.0f, -2.2f, 82.0f), new Vector3(-78.4f, -1.0f, 81.45f)),
            _ => secondary ? (new Vector3(-75.0f, MotelBackRoom.Floor, 82.6f), new Vector3(-74.23f, 1.6f, 82.7f))
                : (new Vector3(-75.0f, MotelBackRoom.Floor, 83.2f), new Vector3(-74.23f, 1.6f, 83.2f))
        }
    };

    // Each station: where the worker stands and the spot he faces. The woodcutters stand on the measured slope beside the
    // trunk and strike the bark at chest height.
    private static (Vector3 At, Vector3 Face) AnnexStation(int index, bool secondary, string? phase) => index switch
    {
        Foreman => secondary ? (new Vector3(-68.0f, 0f, 71.4f), new Vector3(-67.3f, .7f, 71.4f))
            : (new Vector3(-67.0f, 0f, 73.1f), new Vector3(-67.0f, .7f, 72.4f)),
        LumberjackA => secondary ? (new Vector3(-75.90f, -.95f, 79.18f), new Vector3(-76.50f, -.05f, 79.18f))
            : (new Vector3(-74.69f, -.45f, 76.11f), new Vector3(-75.29f, .45f, 76.11f)),
        LumberjackB => secondary ? (new Vector3(-73.64f, -.1f, 74.03f), new Vector3(-73.64f, .8f, 73.43f))
            : (new Vector3(-69.06f, 0f, 74.51f), new Vector3(-68.46f, .9f, 74.51f)),
        _ => phase switch
        {
            // At the stakes of the south-west corner and the south edge.
            "annex-clearing" => secondary ? (new Vector3(-71.0f, 0f, 75.6f), new Vector3(-71.0f, .4f, 74.97f))
                : (new Vector3(-74.8f, -.45f, 75.5f), new Vector3(-74.23f, .1f, 74.97f)),
            // At the studs of the west wall, on the new floor.
            "annex-foundation" => secondary ? (new Vector3(-73.4f, MotelAnnex.Floor, 79.1f), new Vector3(-74.06f, 1.6f, 79.1f))
                : (new Vector3(-73.4f, MotelAnnex.Floor, 76.9f), new Vector3(-74.06f, 1.6f, 76.9f)),
            // Inside the annex at the breakthrough's two jambs.
            _ => secondary ? (new Vector3(-68.4f, MotelAnnex.Floor, 79.9f), new Vector3(-68.95f, 1.6f, 80.69f))
                : (new Vector3(-69.4f, MotelAnnex.Floor, 79.9f), new Vector3(-69.4f, 1.6f, 80.69f))
        }
    };

    protected override Vector3 WorkPoint(int index, bool secondary, string? phase) => Station(index, secondary, phase).At;
    protected override Vector3 ContactPoint(int index, bool secondary, string? phase) => Station(index, secondary, phase).Face;
    protected override bool WantsHammer(int index, bool secondary, string? phase) => index != Foreman;
    protected override string Tool(int index) => index is LumberjackA or LumberjackB ? "weapons/machete/Machete_AvatarEquippable" : base.Tool(index);
    protected override bool GrabsBetweenSwings(int index) => index == Carpenter;

    protected override string Line(int index, string? phase) => Dock ? "Keep the turning circle clear. The loading bay and the bollards go in tonight."
        : Cellar ? CellarLine(index, phase) : BackRoom ? BackRoomLine(index, phase) : AnnexLine(index, phase);

    private static string CellarLine(int index, string? phase) => index != Foreman ? "Keep the site clear, please." : phase switch
    {
        null => "We open that wall tonight. Don't ask what's behind it.",
        "cellar-dig" => "The hole is dug. Walls and stairs go in tonight.",
        _ => "Walls and stairs stand. We finish tonight."
    };

    private static string BackRoomLine(int index, string? phase) => index switch
    {
        Foreman => phase switch
        {
            null => "The pines on the slope come down today. The stumps go tonight.",
            "backroom-clearing" => "The slope is staked. The posts and the floor go in tonight.",
            "backroom-posts" => "The floor stands. Walls and roof go up tonight.",
            _ => "Walls and roof stand. The door frame and the lights go in tonight."
        },
        Carpenter => "Keep the site clear, please.",
        _ => "These pines have to go before the back room goes up."
    };

    private static string AnnexLine(int index, string? phase) => index switch
    {
        Foreman => phase switch
        {
            null => "The pines come down today. The stumps go tonight.",
            "annex-clearing" => "The lawn is clear. The foundation goes in tonight.",
            "annex-foundation" => "The foundation is set. Walls and roof go up tonight.",
            _ => "Walls and roof stand. The door and the lights go in tonight."
        },
        Carpenter => "Keep the site clear, please.",
        _ => "These pines have to go before the annex goes up."
    };

    protected override NpcAppearance CreateAppearance(int index)
    {
        bool foreman = index == Foreman;
        var skin = index switch
        {
            Foreman => new Color(0.86f, 0.68f, 0.56f, 1f),
            Carpenter => new Color(0.55f, 0.38f, 0.27f, 1f),
            LumberjackA => new Color(0.78f, 0.60f, 0.47f, 1f),
            _ => new Color(0.70f, 0.52f, 0.40f, 1f)
        };
        return new NpcAppearance
        {
            Gender = 0,
            Height = foreman ? 0.97f : index == LumberjackA ? 1.08f : 1.02f,
            Weight = foreman ? 0.6f : 0.7f,
            SkinColor = skin,
            LeftEyeLidColor = skin,
            RightEyeLidColor = skin,
            HairPath = foreman ? "Avatar/Hair/Balding/Balding" : "Avatar/Hair/BuzzCut/BuzzCut",
            HairColor = foreman ? new Color(0.58f, 0.56f, 0.52f, 1f) : index == LumberjackB ? new Color(0.45f, 0.30f, 0.16f, 1f) : new Color(0.15f, 0.11f, 0.08f, 1f),
            EyebrowScale = 1.1f,
            EyebrowThickness = 1.2f,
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
                new() { Path = "Avatar/Layers/Top/T-Shirt", Tint = index switch
                {
                    Foreman => new Color(0.32f, 0.42f, 0.58f, 1f),
                    Carpenter => new Color(0.62f, 0.48f, 0.22f, 1f),
                    LumberjackA => new Color(0.48f, 0.14f, 0.12f, 1f),
                    _ => new Color(0.24f, 0.32f, 0.18f, 1f)
                } },
                new() { Path = "Avatar/Layers/Bottom/Jeans", Tint = new Color(0.22f, 0.27f, 0.33f, 1f) }
            },
            Accessories = new List<NpcLayer>
            {
                new() { Path = "Avatar/Accessories/Feet/CombatBoots/CombatBoots", Tint = new Color(0.22f, 0.16f, 0.11f, 1f) }
            }
        };
    }
}

public abstract class MotelWorkerNpc : Personnel.PersonnelNpc { }

public sealed class MotelForeman : MotelWorkerNpc { protected override string DefId => MotelWorkers.ForemanId; }

public sealed class MotelCarpenter : MotelWorkerNpc { protected override string DefId => MotelWorkers.CarpenterId; }

public sealed class MotelLumberjackA : MotelWorkerNpc { protected override string DefId => MotelWorkers.LumberjackAId; }

public sealed class MotelLumberjackB : MotelWorkerNpc { protected override string DefId => MotelWorkers.LumberjackBId; }
