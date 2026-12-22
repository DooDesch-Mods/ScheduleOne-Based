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
// The cellar takes the same three: the foreman plans it in the aisle, then the other two dig the pit's bare faces and lay
// the last wall below. At the lean-to the woodcutter fells the pine beside it, then the carpenter sets its posts.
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
    protected override bool OnJob(int index, string? phase) => index == Foreman || (Cellar ? phase != null : phase == null ? index == Lumberjack : index == Carpenter);
    private bool Cellar => Upgrade == BarnDefinition.CellarId;
    private bool LeanTo => Upgrade == BarnDefinition.LeanToId;

    // Each station: where the worker stands and the spot he faces. The woodcutter stands north of the trunk on the measured
    // ground and strikes the bark at chest height; the carpenter stands at the base wall and strikes the glass's sill.
    private (Vector3 At, Vector3 Face) Station(int index, bool secondary, string? phase) =>
        Cellar ? CellarStation(index, secondary, phase) : LeanTo ? LeanToStation(index, secondary, phase) : GreenhouseStation(index, secondary, phase);

    private static (Vector3 At, Vector3 Face) LeanToStation(int index, bool secondary, string? phase) => index switch
    {
        Foreman => phase == null
            ? secondary ? (BarnLeanTo.OrderTable + new Vector3(-1.65f, 0f, 0f), BarnLeanTo.OrderTable + new Vector3(-.9f, .7f, 0f))
                : (BarnLeanTo.OrderTable + new Vector3(0f, 0f, .90f), BarnLeanTo.OrderTable + new Vector3(0f, .7f, .3f))
            : secondary ? (BarnLeanTo.FrameTable + new Vector3(1.65f, 0f, 0f), BarnLeanTo.FrameTable + new Vector3(.9f, .7f, 0f))
                : (BarnLeanTo.FrameTable + new Vector3(0f, 0f, -.92f), BarnLeanTo.FrameTable + new Vector3(0f, .7f, -.3f)),
        // North of the shed's ground, at the pine.
        Lumberjack => secondary ? (new Vector3(190.81f, .10f, 1.01f), new Vector3(191.41f, 1.02f, 1.01f))
            : (new Vector3(191.55f, .06f, .27f), new Vector3(191.55f, .98f, .87f)),
        _ => secondary ? (new Vector3(196.38f, BarnLeanTo.Floor, -.98f), new Vector3(196.38f, 1.02f, -.40f))
            : (new Vector3(190.42f, BarnLeanTo.Floor, -.98f), new Vector3(190.42f, 1.02f, -.40f))
    };

    // In the pit both strike the earth between the posts, one at the west and one at the north face. In the room they lay
    // the south wall's lower ends. The foreman keeps to the day's table.
    private static (Vector3 At, Vector3 Face) CellarStation(int index, bool secondary, string? phase)
    {
        const float low = BarnCellar.Floor;
        if (index == Foreman)
        {
            if (phase == null)
                return secondary ? (BarnCellar.OrderTable + new Vector3(-.95f, 0f, -.35f), BarnCellar.OrderTable + new Vector3(0f, .7f, -.35f))
                    : (BarnCellar.OrderTable + new Vector3(-.95f, 0f, .45f), BarnCellar.OrderTable + new Vector3(0f, .7f, .45f));
            if (phase == "cellar-dig")
                return secondary ? (BarnCellar.PitTable + new Vector3(.7f, 0f, 1.0f), BarnCellar.PitTable + new Vector3(.7f, .7f, .3f))
                    : (BarnCellar.PitTable + new Vector3(-.4f, 0f, 1.0f), BarnCellar.PitTable + new Vector3(-.4f, .7f, .3f));
            return secondary ? (BarnCellar.RoomTable + new Vector3(-1.65f, 0f, 0f), BarnCellar.RoomTable + new Vector3(-.9f, .7f, 0f))
                : (BarnCellar.RoomTable + new Vector3(0f, 0f, .95f), BarnCellar.RoomTable + new Vector3(0f, .7f, .3f));
        }
        if (phase == "cellar-walls")
        {
            float x = index == Carpenter ? secondary ? 192.0f : 190.9f : secondary ? 198.6f : 197.2f;
            float height = index == Carpenter ? 1.1f : .75f;
            return (new Vector3(x, low, BarnCellar.South + .62f), new Vector3(x, low + height, BarnCellar.South));
        }
        if (index == Carpenter)
        {
            float z = secondary ? -10.8f : -11.9f;
            return (new Vector3(195.32f, low, z), new Vector3(194.70f, low + .95f, z));
        }
        float face = secondary ? 196.6f : 197.8f;
        return (new Vector3(face, low, -8.22f), new Vector3(face, low + .95f, -7.60f));
    }

    private static (Vector3 At, Vector3 Face) GreenhouseStation(int index, bool secondary, string? phase) => index switch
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
    protected override string Tool(int index) => index == Lumberjack && !Cellar ? "weapons/machete/Machete_AvatarEquippable" : base.Tool(index);
    protected override bool GrabsBetweenSwings(int index) => index == Carpenter;

    protected override string Line(int index, string? phase) => Cellar ? CellarLine(index, phase) : LeanTo ? LeanToLine(index, phase) : index switch
    {
        Foreman => phase == null ? "The pines come down today. The frame goes up tonight." : "Frames are up. The glass goes in tonight.",
        Lumberjack => "These pines have to go before the greenhouse goes up.",
        _ => "Keep the site clear, please."
    };

    private static string LeanToLine(int index, string? phase) => index switch
    {
        Foreman => phase == null ? "One pine comes down today. The posts go up tonight." : "Posts are up. The roof goes on tonight.",
        Lumberjack => "This one stands in the way of the roof.",
        _ => "Keep the site clear, please."
    };

    private static string CellarLine(int index, string? phase) => (index, phase) switch
    {
        (Foreman, null) => "We open the floor tonight. Keep the aisle clear.",
        (Foreman, "cellar-dig") => "That's a church pew in the dirt. Nobody told me this was a church.",
        (Foreman, _) => "The walls are nearly up. The floor gets poured tonight.",
        (_, "cellar-dig") => "Everything down here is burnt. Who digs a barn over that?",
        _ => "There were candles in that hole in the wall. We left it alone."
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
