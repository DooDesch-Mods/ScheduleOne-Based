using Based.Content.SiteCrews;
using Based.Core;
using Personnel.Model;
using UnityEngine;

namespace Based.Content.Barn;

public static class BarnWorkers
{
    public const string ForemanId = "based_barn_foreman";
    public const string CarpenterId = "based_barn_carpenter";
    public const string LumberjackId = "based_barn_lumberjack";
}

// The greenhouse's crew. On the order day a woodcutter fells the pines while the foreman reads the plan at the table
// behind the barn. Once the frame stands the table is inside, and a carpenter works at the frame's south side.
internal sealed class BarnCrew : ConstructionCrew
{
    internal static readonly BarnCrew Instance = new();

    private const int Foreman = 0, Carpenter = 1, Lumberjack = 2;
    private static readonly string[] IdList = { BarnWorkers.ForemanId, BarnWorkers.CarpenterId, BarnWorkers.LumberjackId };
    private static readonly string[] NameList = { "Harv Sutter", "Neil Barrow", "Otis Kemp" };

    protected override string Tag => "barn workers";
    protected override string BaseId => BarnDefinition.BaseId;
    protected override string[] Ids => IdList;
    protected override string[] Names => NameList;
    protected override string Region => "Uptown";
    protected override Vector3 SpawnPosition => new(186.0f, .04f, -19.4f);
    protected override bool Owns(Personnel.PersonnelNpc npc) => npc is BarnWorkerNpc;
    // The order day is the felling day, so the crew is on site from the purchase on.
    protected override bool WorksOn(UpgradeStage stage, string? phase) => stage == UpgradeStage.Constructing;
    protected override bool OnJob(int index, string? phase) => index == Foreman || (phase == null ? index == Lumberjack : index == Carpenter);

    // Each station: where the worker stands and the spot he faces. The woodcutter stands north of the trunk on the measured
    // ground and strikes the bark at chest height; the carpenter stands at the base wall and strikes the glass's sill.
    private static (Vector3 At, Vector3 Face) Station(int index, bool secondary, string? phase) => index switch
    {
        Foreman when phase == null => secondary ? (new Vector3(186.85f, .03f, -20.2f), new Vector3(187.7f, .7f, -20.2f))
            : (new Vector3(188.5f, .0f, -19.3f), new Vector3(188.5f, .7f, -20.0f)),
        Foreman => secondary ? (BarnGreenhouse.TableAt + new Vector3(-1.65f, 0f, 0f), BarnGreenhouse.TableAt + new Vector3(-.9f, .7f, 0f))
            : (BarnGreenhouse.TableAt + new Vector3(0f, 0f, .95f), BarnGreenhouse.TableAt + new Vector3(0f, .7f, .3f)),
        Lumberjack => secondary ? (new Vector3(191.91f, .65f, -23.54f), new Vector3(191.91f, 1.55f, -24.14f))
            : (new Vector3(186.70f, .27f, -22.80f), new Vector3(186.70f, 1.17f, -23.40f)),
        _ => secondary ? (new Vector3(188.92f, BarnGreenhouse.Floor, -25.95f), new Vector3(188.92f, 1.36f, -26.62f))
            : (new Vector3(185.1f, BarnGreenhouse.Floor, -25.95f), new Vector3(185.1f, 1.36f, -26.62f))
    };

    protected override Vector3 WorkPoint(int index, bool secondary, string? phase) => Station(index, secondary, phase).At;
    protected override Vector3 ContactPoint(int index, bool secondary, string? phase) => Station(index, secondary, phase).Face;
    protected override bool WantsHammer(int index, bool secondary, string? phase) => index != Foreman;
    protected override string Tool(int index) => index == Lumberjack ? "weapons/machete/Machete_AvatarEquippable" : base.Tool(index);
    protected override bool GrabsBetweenSwings(int index) => index == Carpenter;

    protected override string Line(int index, string? phase) => index switch
    {
        Foreman => phase == null ? "The pines come down today. The frame goes up tonight." : "Frames are up. The glass goes in tonight.",
        Lumberjack => "These pines have to go before the greenhouse goes up.",
        _ => "Keep the site clear, please."
    };

    protected override NpcAppearance CreateAppearance(int index)
    {
        bool foreman = index == Foreman;
        var skin = index switch
        {
            Foreman => new Color(0.82f, 0.64f, 0.52f, 1f),
            Carpenter => new Color(0.60f, 0.43f, 0.31f, 1f),
            _ => new Color(0.80f, 0.62f, 0.50f, 1f)
        };
        return new NpcAppearance
        {
            Gender = 0,
            Height = foreman ? 0.99f : index == Lumberjack ? 1.07f : 1.01f,
            Weight = foreman ? 0.65f : 0.6f,
            SkinColor = skin,
            LeftEyeLidColor = skin,
            RightEyeLidColor = skin,
            HairPath = foreman ? "Avatar/Hair/Balding/Balding" : "Avatar/Hair/BuzzCut/BuzzCut",
            HairColor = foreman ? new Color(0.50f, 0.47f, 0.43f, 1f) : index == Lumberjack ? new Color(0.52f, 0.27f, 0.12f, 1f) : new Color(0.12f, 0.09f, 0.07f, 1f),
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
                    Foreman => new Color(0.44f, 0.40f, 0.30f, 1f),
                    Carpenter => new Color(0.28f, 0.36f, 0.46f, 1f),
                    _ => new Color(0.50f, 0.20f, 0.10f, 1f)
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

public abstract class BarnWorkerNpc : Personnel.PersonnelNpc { }

public sealed class BarnForeman : BarnWorkerNpc { protected override string DefId => BarnWorkers.ForemanId; }

public sealed class BarnCarpenter : BarnWorkerNpc { protected override string DefId => BarnWorkers.CarpenterId; }

public sealed class BarnLumberjack : BarnWorkerNpc { protected override string DefId => BarnWorkers.LumberjackId; }
