using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;
using static Based.Content.Sewer.SewerHall;

namespace Based.Content.Sewer;

// The Sewer Office's loading hatch. The delivery van backs into the alley between the restaurant and the Crimson Canary,
// which runs right over the mushroom room; a two-leaf steel hatch in the alley's asphalt opens on a concrete shaft down
// through the room's ceiling, where a hoist hangs over Hank's kind of pallet stand. Employees take the goods at the stand.
// The game moves a dock's first worker access point behind every parked van, so the stand is a second access point of the
// dock (MapExpansions ExtraWorkerAccess) and employees in the sewer walk to it, the shorter way.
//
// The build touches two expansions: the alley (this one: hatch, dock, the cut asphalt and the terrain hole) and the
// mushroom room, whose "hatch" state is the finished room with the shaft through its ceiling. Both carry the same
// order-day state, so the room stays finished while the foreman waits at his table.
public static class SewerDock
{
    public const string UpgradeId = "jen.seweroffice-dock";
    public const string ExpansionId = "based_sewer_dock";
    public const string OrderState = "hatch-order";
    public const string CompleteState = "complete";
    // The mushroom room's state with the shaft.
    public const string RoomState = "hatch";
    public const int Price = 1500;
    public const string ExtensionId = "sewer-loading-dock";
    // The IDs and the template decide the dock's saved GUIDs; changing them strands deliveries in old saves.
    public const string DockId = "alley-dock";
    private const string TemplateProperty = "bungalow";
    private const int TemplateDock = 0;

    // The alley's asphalt lies at y 0.1 between the kerbs at z 72 and 76; under it lies the terrain at y 0.
    internal const float Ground = .1f;
    // The hatch, 1.4 m square, in the middle of the lane, behind the van's rear and over the mushroom room; its collar
    // stays clear of the room's south ceiling light (x 42.84 to 42.96).
    internal const float HatchWest = 43.25f, HatchEast = 44.65f, HatchSouth = 73.3f, HatchNorth = 74.7f;
    internal const float HatchX = (HatchWest + HatchEast) / 2f, HatchZ = (HatchSouth + HatchNorth) / 2f;
    // The hatch's concrete rim and the open shaft inside it.
    private const float Rim = .08f;
    internal const float HoleWest = HatchWest + Rim, HoleEast = HatchEast - Rim, HoleSouth = HatchSouth + Rim, HoleNorth = HatchNorth - Rim;
    private const float ShaftWall = .15f;
    // The leaves lie 2 cm proud of the asphalt and meet over the middle with a 12 mm gap.
    internal const float LeafBottom = Ground - .02f, LeafTop = Ground + .016f, LeafGap = .006f;

    // Vanilla parks the van rear to the dock: the Bungalow's template puts the van's centre 2.07 m along the dock's local
    // +z from the root and its rear 0.68 m behind the root. Turned to face east, the van stands from x 45.2 to about 50.7,
    // nose east, its rear doors 0.55 m from the hatch.
    private static readonly Vector3 Position = new(45.88f, Ground, HatchZ);
    private const float Yaw = 90f;
    // The bay: the van's footprint with a margin, kept clear of other vehicles.
    public static readonly Bounds Bay = BoundsOf(44.8f, Ground - .1f, HatchZ - 1.3f, 51.2f, Ground + 2f, HatchZ + 1.3f);

    // Where employees take the goods: south of the stand, facing it, out of the way of the door.
    private static readonly LocalPoint Pickup = new(new Vector3(HatchX, Floor, HatchZ - StandHalf - .55f), 0f);

    // The stand under the shaft and the place an employee takes the goods at stay free of furniture.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[]
    {
        BoundsOf(HatchX - StandHalf - .1f, Floor, HatchZ - StandHalf - .9f, HatchX + StandHalf + .1f, Ceiling, HatchZ + StandHalf + .1f)
    };

    // The hoist: a beam across the top of the shaft, a cable and the hook. At rest the hook hangs up in the shaft; with a
    // van in the bay it comes down to just over the crates.
    internal const float BeamBottom = Ground - .45f, BeamTop = Ground - .3f;
    internal const float HookRestTop = Ceiling + 1.6f;
    internal const float HookHeight = 1.11f;
    internal const float HookDrop = HookRestTop - (Floor + CratesTop + .15f + HookHeight);

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the sewer loading hatch; inspect the MapExpansions validation errors.");
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var definition = new ExpansionDefinition
        {
            Id = ExpansionId, DisplayName = "Sewer Office loading hatch", Version = "1.0.0", Source = null
        };
        var order = new WorldStateDefinition { Id = OrderState };
        SiteTable(order);
        definition.WorldStates.Add(order);
        definition.WorldStates.Add(Complete());
        return definition;
    }

    // The alley: the dock, the hatch, and the hole through the asphalt and the ground under it.
    private static WorldStateDefinition Complete()
    {
        var state = new WorldStateDefinition { Id = CompleteState };
        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "seweroffice" };
        var dock = new PropertyDockDefinition
        {
            Id = DockId, Index = 0, TemplatePropertyCode = TemplateProperty, TemplateDockIndex = TemplateDock,
            At = new LocalPoint(Position, Yaw)
        };
        dock.ExtraWorkerAccess.Add(Pickup);
        extension.Docks.Add(dock);
        state.PropertyExtensions.Add(extension);

        // The drawn asphalt is the plaza's base mesh; its box collider stays, so nobody falls through an open hatch.
        state.Rules.Add(Rule("alley-asphalt", "Base", "plaza", ObjectEffect.Cut, BoundsOf(HoleWest, -.3f, HoleSouth, HoleEast, .5f, HoleNorth)));
        state.Rules.Add(new ObjectRule
        {
            Id = "alley-ground", Name = "", Side = WorldSide.Main, Effect = ObjectEffect.CutHoles,
            Area = BoundsOf(HoleWest - ShaftWall, -1f, HoleSouth - ShaftWall, HoleEast + ShaftWall, 1f, HoleNorth + ShaftWall)
        });

        var geometry = Kit.Boxes("sewer-dock");
        Hatch(geometry);
        state.Copies.Add(geometry);
        return state;
    }

    // Two steel leaves in a concrete rim. SewerHatch swings them open about their outer edges.
    private static void Hatch(CopyDefinition geometry)
    {
        float top = Ground + .02f;
        Face(geometry, "hatch-rim-west", Concrete, HatchWest, Ground - .02f, HatchSouth, HoleWest, top, HatchNorth);
        Face(geometry, "hatch-rim-east", Concrete, HoleEast, Ground - .02f, HatchSouth, HatchEast, top, HatchNorth);
        Face(geometry, "hatch-rim-south", Concrete, HoleWest, Ground - .02f, HatchSouth, HoleEast, top, HoleSouth);
        Face(geometry, "hatch-rim-north", Concrete, HoleWest, Ground - .02f, HoleNorth, HoleEast, top, HatchNorth);
        Face(geometry, LeafSouth, Steel, HoleWest + .004f, LeafBottom, HoleSouth + .004f, HoleEast - .004f, LeafTop, HatchZ - LeafGap);
        Face(geometry, LeafNorth, Steel, HoleWest + .004f, LeafBottom, HatchZ + LeafGap, HoleEast - .004f, LeafTop, HoleNorth - .004f);
    }

    internal const string LeafSouth = "hatch-leaf-south", LeafNorth = "hatch-leaf-north", Cable = "hoist-cable", Hook = "hoist-hook";

    // The room's part, added by SewerChamber to its hatch state: the concrete shaft from the room's ceiling up to the
    // asphalt, a steel collar round its mouth, the hoist, and the stand with the goods.
    internal static void Below(WorldStateDefinition state, CopyDefinition geometry, float slabTop)
    {
        float wallTop = Ground - .025f;
        Face(geometry, "shaft-wall-west", Concrete, HoleWest - ShaftWall, slabTop, HoleSouth - ShaftWall, HoleWest, wallTop, HoleNorth + ShaftWall);
        Face(geometry, "shaft-wall-east", Concrete, HoleEast, slabTop, HoleSouth - ShaftWall, HoleEast + ShaftWall, wallTop, HoleNorth + ShaftWall);
        Face(geometry, "shaft-wall-south", Concrete, HoleWest, slabTop, HoleSouth - ShaftWall, HoleEast, wallTop, HoleSouth);
        Face(geometry, "shaft-wall-north", Concrete, HoleWest, slabTop, HoleNorth, HoleEast, wallTop, HoleNorth + ShaftWall);

        // The collar under the ceiling and a steel lip over the ceiling's cut edge inside the mouth.
        const float collar = .1f, lip = .012f;
        float under = Ceiling - .03f;
        Face(geometry, "shaft-collar-west", Steel, HoleWest - collar, under, HoleSouth - collar, HoleWest, Ceiling - .002f, HoleNorth + collar);
        Face(geometry, "shaft-collar-east", Steel, HoleEast, under, HoleSouth - collar, HoleEast + collar, Ceiling - .002f, HoleNorth + collar);
        Face(geometry, "shaft-collar-south", Steel, HoleWest, under, HoleSouth - collar, HoleEast, Ceiling - .002f, HoleSouth);
        Face(geometry, "shaft-collar-north", Steel, HoleWest, under, HoleNorth, HoleEast, Ceiling - .002f, HoleNorth + collar);
        Face(geometry, "shaft-lip-west", Steel, HoleWest, under, HoleSouth, HoleWest + lip, slabTop + .05f, HoleNorth);
        Face(geometry, "shaft-lip-east", Steel, HoleEast - lip, under, HoleSouth, HoleEast, slabTop + .05f, HoleNorth);
        Face(geometry, "shaft-lip-south", Steel, HoleWest + lip, under, HoleSouth, HoleEast - lip, slabTop + .05f, HoleSouth + lip);
        Face(geometry, "shaft-lip-north", Steel, HoleWest + lip, under, HoleNorth - lip, HoleEast - lip, slabTop + .05f, HoleNorth);

        // The beam spans the shaft's top along x, its ends in the walls; the cable runs from it to the hook at rest.
        Face(geometry, "hoist-beam", Steel, HoleWest - ShaftWall, BeamBottom, HatchZ - .06f, HoleEast + ShaftWall, BeamTop, HatchZ + .06f);
        Face(geometry, Cable, Steel, HatchX - .01f, HookRestTop - .02f, HatchZ - .01f, HatchX + .01f, BeamBottom, HatchZ + .01f);
        var hook = Kit.Copy(Hook, HookTemplate, HookPivot, new Vector3(HatchX, HookRestTop + HookTopBelowPivot, HatchZ), 0f);
        hook.Exclude.Add("SM_Bld_Crane_Hook_Wire_01");
        state.Copies.Add(hook);

        Kit.StandWithCrates(state, "dock", new Vector3(HatchX, Floor, HatchZ), 0f);
    }

    // The hook of the crane at the Manor's building site; its mesh hangs 1.33 m below its pivot.
    internal const string HookTemplate = "@Properties/Manor/Construction/SM_Veh_Crane_01/SM_Veh_Crane_01_Top/SM_Veh_Crane_01_Arm_01/SM_Veh_Crane_01_Arm_02/SM_Veh_Crane_01_Arm_03/SM_Veh_Crane_01_Arm_04/SM_Bld_Crane_Hook_01";
    internal const string HookName = "SM_Bld_Crane_Hook_01";
    private static readonly Vector3 HookPivot = new(157.09465f, 28.350586f, -60.08896f);
    private const float HookTopBelowPivot = 1.33f;
}
