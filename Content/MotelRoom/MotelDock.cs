using MapExpansions;
using UnityEngine;

namespace Based.Content.MotelRoom;

// The Motel Room's loading dock on the turning circle north of Donna's office. The room has no vanilla dock, so this
// is its first one and the delivery app lists the property once the dock stands (MotelDeliveryPatch lifts the room's own
// refusal). The dock is a copy of the Bungalow's dock; vanilla sets the van onto the dock root instead of driving it in,
// so the root is placed such that the van stands along the road, nose north, its rear doors towards the office. The
// unloading spot behind the van lies on the pavement in front of the office. Two yellow bollards from the Backstreet
// stand on that pavement at the bay's rear corners; the road itself stays free to drive.
public static class MotelDock
{
    public const string UpgradeId = "donna.motel-dock";
    public const string ExpansionId = "based_motel_dock";
    public const int Price = 1500;
    public const string ExtensionId = "motel-loading-dock";
    // The IDs and the template decide the dock's saved GUIDs; changing them strands deliveries in old saves.
    public const string DockId = "turning-circle-dock";
    private const string TemplateProperty = "bungalow";
    private const int TemplateDock = 0;

    // The bay on the turning circle, in world metres: the van's footprint (x -61.55 to -59.45, z 81.5 to 87.0) with a
    // margin, and the dock's marking. The circle's road ends at z 81.0; the van's nose reaches 1 m into the junction north
    // of it, which is road as well.
    public static readonly Bounds Bay = SiteKit.BoundsOf(-61.9f, 0f, 81.0f, -58.8f, 2f, 87.2f);
    // Vanilla parks the van rear to kerb: the Bungalow's template puts the van's centre 2.07 m along the dock's local +z
    // from the root, its nose towards local +z and its rear 0.68 m behind the root. Unturned, the van's centre lies at
    // z 84.25, its nose north and its rear at z 81.5, 2.7 m from the office wall (z 78.82).
    private static readonly Vector3 Position = new(-60.5f, 0f, 82.18f);
    private const float Yaw = 0f;

    private const string Property = "@Properties/MotelRoom";
    private static readonly Vector3 PropertyPivot = new(-70f, 0f, 84f);
    private const float PropertyYaw = 90f;
    private static readonly SiteKit Kit = new(Property, Property + "/MotelRoom/Step", PropertyPivot, PropertyYaw);

    // The yellow bollard of the Backstreet; the mesh stands 1 m tall around its pivot.
    private const string BollardPath = "Map/Hyland Point/Region_Northtown/Backstreet/Bollard_Yellow/bollard";
    private static readonly Vector3 BollardPivot = new(-65.38f, -3.4f, 148.25f);
    private const float BollardHalfHeight = .5f, BollardSink = .02f;
    // On the pavement south of the circle (ground 0.1), 0.4 m back from its kerb, either side of the unloading spot.
    private static readonly Vector3[] BollardGround =
    {
        new(-62.0f, .1f, 80.6f), new(-59.0f, .1f, 80.6f)
    };

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the Motel Room loading dock; inspect the MapExpansions validation errors.");
        _registered = true;
    }

    public static ExpansionDefinition Create()
    {
        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "motelroom" };
        extension.Docks.Add(new PropertyDockDefinition
        {
            Id = DockId, Index = 0, TemplatePropertyCode = TemplateProperty, TemplateDockIndex = TemplateDock,
            At = new LocalPoint(Position, Yaw)
        });
        var complete = new WorldStateDefinition { Id = "complete" };
        complete.PropertyExtensions.Add(extension);
        for (int i = 0; i < BollardGround.Length; i++)
            complete.Copies.Add(Kit.Copy("dock-bollard-" + i, BollardPath, BollardPivot,
                BollardGround[i] + new Vector3(0f, BollardHalfHeight - BollardSink, 0f), 0f));
        var definition = new ExpansionDefinition
        {
            Id = ExpansionId, DisplayName = "Motel Room loading dock", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(complete);
        return definition;
    }
}
