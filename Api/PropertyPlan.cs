using System;
using System.Collections.Generic;
using UnityEngine;

namespace Based;

/// <summary>What another mod wants Based to sell and build at one property: a permit and the builds behind it. The other
/// mod brings the world as MapExpansions world states; Based brings Ray, the payment, the nights, the project folder, the
/// journal, the crew, the employee places and the save. Register it with BasedApi.Properties.Register while mods
/// initialize. See docs/property-plans.md. Texts are English; translations come from your own *.l10n.&lt;code&gt;.json
/// resources.</summary>
public sealed class PropertyPlan
{
    /// <param name="id">Saved with every build, so it never changes. Lower case letters, digits, dots and dashes, such as
    /// "yourname.garage".</param>
    /// <param name="propertyCode">The game's PropertyCode of the property. Based must not expand it itself.</param>
    /// <param name="name">The property's name as players know it.</param>
    public PropertyPlan(string id, string propertyCode, string name)
    {
        Id = id;
        PropertyCode = propertyCode;
        Name = name;
    }

    public string Id { get; }
    public string PropertyCode { get; }
    public string Name { get; }

    /// <summary>Dollars for the building permit, sold before any build. At least 1.</summary>
    public int PermitPrice { get; set; }

    /// <summary>The id of your MapExpansions expansion whose world states the builds switch. A build can name its own.</summary>
    public string Expansion { get; set; } = "";

    /// <summary>What Ray says when he hands over the plan; a line of his own when empty.</summary>
    public string VendorLine { get; set; } = "";

    /// <summary>Where the journal marks the site on the map, in world metres: usually the property's door.</summary>
    public Vector3 Marker { get; set; }

    /// <summary>The property as it stands before any build, for the plan drawing.</summary>
    public IList<PlanRect> Existing { get; set; } = new List<PlanRect>();

    /// <summary>The builds in the order the folder lists them, one to six.</summary>
    public IList<PropertyBuild> Builds { get; set; } = new List<PropertyBuild>();
}

/// <summary>One build of a plan, ordered in the project folder.</summary>
public sealed class PropertyBuild
{
    /// <param name="id">Saved, so it never changes. Lower case letters, digits and dashes, unique in its plan.</param>
    /// <param name="name">The build's name in the folder and the journal.</param>
    /// <param name="price">Dollars for the construction.</param>
    /// <param name="nights">Nights of work, 1 to 30.</param>
    public PropertyBuild(string id, string name, int price, int nights)
    {
        Id = id;
        Name = name;
        Price = price;
        Nights = nights;
    }

    public string Id { get; }
    public string Name { get; }
    public int Price { get; }
    public int Nights { get; }

    /// <summary>Ids of builds of this plan that must be finished first. Builds that switch the same expansion must need
    /// each other in a line, and each later state holds everything the earlier ones built.</summary>
    public IList<string> Requires { get; set; } = new List<string>();

    /// <summary>The expansion this build switches; the plan's when empty.</summary>
    public string Expansion { get; set; } = "";

    /// <summary>The world state of the finished build.</summary>
    public string DoneState { get; set; } = "";

    /// <summary>The world state from the order until the first phase; nothing changes that day when empty.</summary>
    public string OrderDayState { get; set; } = "";

    /// <summary>The stages between the order and the finished build. Without any, the build has no journal page.</summary>
    public IList<PropertyPhase> Phases { get; set; } = new List<PropertyPhase>();

    /// <summary>What the build adds to the plan drawing: at least one new room, and openings in existing walls.</summary>
    public IList<PlanRect> Drawing { get; set; } = new List<PlanRect>();

    /// <summary>Height of the new rooms' floor, where the crew leaves its trash. No trash when it stays NaN.</summary>
    public float Floor { get; set; } = float.NaN;

    /// <summary>Boxes that must hold no placed object from the order on, such as the wall that opens. Give each an
    /// opening in Drawing, which the plan paints red.</summary>
    public IList<Bounds> KeepClear { get; set; } = new List<Bounds>();

    /// <summary>Employees the finished build adds to the property's limit.</summary>
    public int Staff { get; set; }

    /// <summary>Where those employees wait. With fewer places than Staff, the others wait outside where employees arrive.</summary>
    public IList<StaffSpot> StaffSpots { get; set; } = new List<StaffSpot>();

    /// <summary>Short remarks on the build's page.</summary>
    public IList<string> Notes { get; set; } = new List<string>();

    /// <summary>The line of the finished build; "Ready to move in" when empty.</summary>
    public string Done { get; set; } = "";

    /// <summary>What Ray texts the buyer after the order; nothing when empty.</summary>
    public string PurchaseLine { get; set; } = "";

    /// <summary>A PNG picture of the finished build for the folder, 512 x 320. Based draws one from Drawing without it.</summary>
    public byte[]? Photo { get; set; }
}

/// <summary>One stage of a build: from a night on, the world shows a state.</summary>
public sealed class PropertyPhase
{
    /// <param name="name">The stage's name in the journal.</param>
    /// <param name="afterNight">The night of work after which it stands: at least 1, before the build's last.</param>
    /// <param name="state">The world state of the stage.</param>
    public PropertyPhase(string name, int afterNight, string state)
    {
        Name = name;
        AfterNight = afterNight;
        State = state;
    }

    public string Name { get; }
    public int AfterNight { get; }
    public string State { get; }

    /// <summary>The build has no roof in this stage, so rain at night can cost it one night, once per build.</summary>
    public bool OpenToRain { get; set; }

    /// <summary>What the morning of this stage sounds like.</summary>
    public PhaseSound Sound { get; set; } = PhaseSound.Frame;

    /// <summary>Where the crew stands from eight to six in this stage. Nobody works when it is empty.</summary>
    public IList<CrewSpot> Crew { get; set; } = new List<CrewSpot>();
}

public enum PhaseSound
{
    /// <summary>The lighter trades: paint, hinges, light.</summary>
    Interior,
    /// <summary>Nails and beams.</summary>
    Frame,
    /// <summary>A wall gives way or ground is dug out.</summary>
    Breach
}

/// <summary>Who of the crew stands at a spot. Only one of each is there; the foreman takes tips.</summary>
public enum CrewRole { Foreman, Carpenter, Fitter }

/// <summary>A place where one of the crew works, in world metres. A worker with two spots walks between them.</summary>
public readonly struct CrewSpot
{
    /// <param name="at">Where the worker stands, on the walkable floor.</param>
    /// <param name="work">What the worker faces. Carpenter and fitter hammer on it when it lies within 0.8 m and between
    /// 0.6 and 1.2 m above the floor.</param>
    public CrewSpot(CrewRole role, Vector3 at, Vector3 work)
    {
        Role = role;
        At = at;
        Work = work;
    }

    public CrewRole Role { get; }
    public Vector3 At { get; }
    public Vector3 Work { get; }
}

/// <summary>Where an employee waits outside work, and the point the employee turns to: a table, a colleague, the door.</summary>
public readonly struct StaffSpot
{
    public StaffSpot(Vector3 at, Vector3 faces)
    {
        At = at;
        Faces = faces;
    }

    public Vector3 At { get; }
    public Vector3 Faces { get; }
}

/// <summary>A rectangle of the plan drawing in world metres, along the world's X and Z axes.</summary>
public readonly struct PlanRect
{
    internal Content.PlanRoom Room { get; }

    private PlanRect(Content.PlanRoomKind kind, float x1, float z1, float x2, float z2, string? label) =>
        Room = new Content.PlanRoom(kind, Math.Min(x1, x2), Math.Min(z1, z2), Math.Max(x1, x2), Math.Max(z1, z2), string.IsNullOrWhiteSpace(label) ? null : label);

    /// <summary>A room that stands already. Any two opposite corners do.</summary>
    public static PlanRect Existing(float x1, float z1, float x2, float z2, string? label = null) => new(Content.PlanRoomKind.Existing, x1, z1, x2, z2, label);

    /// <summary>A room the build adds.</summary>
    public static PlanRect New(float x1, float z1, float x2, float z2, string? label = null) => new(Content.PlanRoomKind.New, x1, z1, x2, z2, label);

    /// <summary>A piece of wall the build opens, painted red until the build is finished.</summary>
    public static PlanRect Opening(float x1, float z1, float x2, float z2) => new(Content.PlanRoomKind.Opening, x1, z1, x2, z2, null);
}

public enum BuildStage { NotOrdered, UnderConstruction, Finished }

/// <summary>How far one build of a plan is.</summary>
/// <param name="Phase">Which of the build's phases stands, from 1; 0 before the first and once the build is finished.</param>
public sealed record PropertyBuildState(string PlanId, string BuildId, BuildStage Stage, int Phase, int NightsDone, int Nights);
