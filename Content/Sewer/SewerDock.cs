using MapExpansions;
using UnityEngine;
using static Based.Content.SiteKit;
using static Based.Content.Sewer.SewerHall;

namespace Based.Content.Sewer;

// The Sewer Office's loading hatch. The delivery van backs into the alley between the restaurant and the Crimson Canary,
// which runs right over the mushroom room; a steel hatch in the alley's asphalt opens on a shaft down to the room's
// ceiling, where a hoist lowers the goods onto a pallet. Employees take them at the pallet. The game moves a dock's first
// worker access point behind every parked van, so the pallet is a second access point of the dock (MapExpansions
// ExtraWorkerAccess) and employees in the sewer walk to it, the shorter way.
public static class SewerDock
{
    public const string UpgradeId = "jen.seweroffice-dock";
    public const string ExpansionId = "based_sewer_dock";
    public const string OrderState = "order";
    public const string CompleteState = "complete";
    public const int Price = 1500;
    public const string ExtensionId = "sewer-loading-dock";
    // The IDs and the template decide the dock's saved GUIDs; changing them strands deliveries in old saves.
    public const string DockId = "alley-dock";
    private const string TemplateProperty = "bungalow";
    private const int TemplateDock = 0;

    // The alley's asphalt lies at y 0.1 between z 72 and 76; the restaurant's wall stands at z 77.8, the bar's at z 71.1.
    private const float Ground = .1f;
    // The hatch, 1.4 m square, behind the van's rear and over the mushroom room, its collar clear of the room's south
    // ceiling light (x 42.84 to 42.96).
    internal const float HatchWest = 43.25f, HatchEast = 44.65f, HatchSouth = 73.8f, HatchNorth = 75.2f;
    private const float HatchX = (HatchWest + HatchEast) / 2f, HatchZ = (HatchSouth + HatchNorth) / 2f;

    // Vanilla parks the van rear to the dock: the Bungalow's template puts the van's centre 2.07 m along the dock's local
    // +z from the root and its rear 0.68 m behind the root. Turned to face east, the van stands from x 45.2 to about 50.7,
    // nose east, its rear doors 0.55 m from the hatch.
    private static readonly Vector3 Position = new(45.88f, Ground, HatchZ);
    private const float Yaw = 90f;
    // The bay: the van's footprint with a margin, kept clear of other vehicles.
    public static readonly Bounds Bay = BoundsOf(44.8f, Ground - .1f, 73.2f, 51.2f, Ground + 2f, 75.8f);

    // Where employees take the goods: beside the pallet, on its east side, facing it.
    private static readonly LocalPoint Pickup = new(new Vector3(45.15f, Floor, HatchZ), 270f);

    // The pallet under the hatch, the hook and the space an employee needs at the pallet stay free of furniture.
    public static readonly IReadOnlyList<Bounds> KeepClear = new[]
    {
        BoundsOf(HatchWest - .1f, Floor, HatchSouth - .2f, SewerChamber.RoomEast, Ceiling, HatchNorth + .2f)
    };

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

        var geometry = Kit.Boxes("sewer-dock");
        Hatch(geometry);
        Hoist(state, geometry);
        state.Copies.Add(geometry);
        Kit.Crates(state, "dock", new Vector3(HatchX, Floor, HatchZ), 0f);
        return state;
    }

    // Two steel leaves in a concrete rim, 2 cm proud of the asphalt, split along the alley.
    private static void Hatch(CopyDefinition geometry)
    {
        const float rim = .08f, top = Ground + .02f, seam = .006f;
        Face(geometry, "hatch-rim-west", Concrete, HatchWest, Ground - .02f, HatchSouth, HatchWest + rim, top, HatchNorth);
        Face(geometry, "hatch-rim-east", Concrete, HatchEast - rim, Ground - .02f, HatchSouth, HatchEast, top, HatchNorth);
        Face(geometry, "hatch-rim-south", Concrete, HatchWest + rim, Ground - .02f, HatchSouth, HatchEast - rim, top, HatchSouth + rim);
        Face(geometry, "hatch-rim-north", Concrete, HatchWest + rim, Ground - .02f, HatchNorth - rim, HatchEast - rim, top, HatchNorth);
        Face(geometry, "hatch-leaf-south", Steel, HatchWest + rim, Ground - .02f, HatchSouth + rim, HatchEast - rim, top - .004f, HatchZ - seam);
        Face(geometry, "hatch-leaf-north", Steel, HatchWest + rim, Ground - .02f, HatchZ + seam, HatchEast - rim, top - .004f, HatchNorth - rim);
        Face(geometry, "hatch-seam", Shaft, HatchWest + rim, Ground - .02f, HatchZ - seam, HatchEast - rim, top - .012f, HatchZ + seam);
    }

    // In the room: the shaft's mouth in the ceiling with a steel collar, a beam across it and the hook on its cable.
    private static void Hoist(WorldStateDefinition state, CopyDefinition geometry)
    {
        const float collar = .1f, drop = .03f;
        float under = Ceiling - drop;
        Face(geometry, "shaft-collar-west", Steel, HatchWest - collar, under, HatchSouth - collar, HatchWest, Ceiling - .002f, HatchNorth + collar);
        Face(geometry, "shaft-collar-east", Steel, HatchEast, under, HatchSouth - collar, HatchEast + collar, Ceiling - .002f, HatchNorth + collar);
        Face(geometry, "shaft-collar-south", Steel, HatchWest, under, HatchSouth - collar, HatchEast, Ceiling - .002f, HatchSouth);
        Face(geometry, "shaft-collar-north", Steel, HatchWest, under, HatchNorth, HatchEast, Ceiling - .002f, HatchNorth + collar);
        // The shaft above is dark: an unlit black lid just under the ceiling reads as its depth.
        Face(geometry, "shaft-dark", Shaft, HatchWest, Ceiling - .012f, HatchSouth, HatchEast, Ceiling - .006f, HatchNorth);
        // The beam spans the mouth along x, its ends on the collar.
        Face(geometry, "hoist-beam", Steel, HatchWest - collar, Ceiling - .2f, HatchZ - .06f, HatchEast + collar, under - .002f, HatchZ + .06f);
        // The hook hangs 0.2 m over the crates.
        float hookTop = Floor + CratesTop + .2f + HookHeight;
        Face(geometry, "hoist-cable", Steel, HatchX - .01f, hookTop - .02f, HatchZ - .01f, HatchX + .01f, Ceiling - .2f, HatchZ + .01f);
        var hook = Kit.Copy("hoist-hook", Hook, HookPivot, new Vector3(HatchX, hookTop + HookTopBelowPivot, HatchZ), 0f);
        hook.Exclude.Add("SM_Bld_Crane_Hook_Wire_01");
        state.Copies.Add(hook);
    }

    private const string Shaft = "black";
    // The hook of the crane at the Manor's building site; its mesh hangs 1.33 m below its pivot.
    private const string Hook = "@Properties/Manor/Construction/SM_Veh_Crane_01/SM_Veh_Crane_01_Top/SM_Veh_Crane_01_Arm_01/SM_Veh_Crane_01_Arm_02/SM_Veh_Crane_01_Arm_03/SM_Veh_Crane_01_Arm_04/SM_Bld_Crane_Hook_01";
    private static readonly Vector3 HookPivot = new(157.09465f, 28.350586f, -60.08896f);
    private const float HookTopBelowPivot = 1.33f, HookHeight = 1.11f;
}
