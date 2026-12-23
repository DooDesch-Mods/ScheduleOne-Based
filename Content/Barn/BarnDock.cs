using MapExpansions;
using UnityEngine;

namespace Based.Content.Barn;

// The Barn's third loading bay, between bay 1 and the barn's west front. The game's ten waiting places for employees
// stand on that ground; they move south to both sides of the barn doors.
public static class BarnDock
{
    public const string ExtensionId = "barn-third-bay";
    // The IDs and the template decide the dock's saved GUIDs; changing them strands deliveries in old saves.
    public const string DockId = "yard-bay-3";
    private const int TemplateDock = 0;
    // Bay 1 stands at (177.62, -0.09, -1.53) with yaw 180, its marking from x 176.12 to 179.12. This one lies 28 cm east
    // of it and as far from the barn's wall.
    private static readonly Vector3 Position = new(180.90f, -.09f, -1.53f);
    private const float Yaw = 180f;
    public static readonly Bounds Bay = SiteKit.BoundsOf(179.4f, -1f, -6.4f, 182.4f, 3f, -.95f);

    // Each waiting place of the game and where it goes: six north of the doors behind the bay's end, four south of them.
    // The doorway (z -12.4 to -9.6) and the skip (z -18.4 to -14.7) stay free.
    private static readonly (Vector2 From, Vector2 To)[] IdlePoints =
    {
        (new(180.82f, -5.08f), new(180.95f, -7.35f)), (new(179.93f, -3.55f), new(179.75f, -7.45f)),
        (new(181.591f, -3.536f), new(182.10f, -7.40f)), (new(182.12f, -5.44f), new(182.05f, -8.85f)),
        (new(181.31f, -1.778f), new(180.90f, -8.80f)), (new(179.978f, -1.773f), new(179.70f, -8.90f)),
        (new(181.95f, -6.66f), new(181.60f, -13.05f)), (new(182.416f, -2.205f), new(180.40f, -13.00f)),
        (new(179.73f, -6.05f), new(179.75f, -14.20f)), (new(179.49f, -4.68f), new(181.05f, -14.15f))
    };

    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        if (!MapExpansionsApi.Register(Create()))
            throw new InvalidOperationException("Based could not register the Barn loading bay; inspect the MapExpansions validation errors.");
        _registered = true;
        MapExpansionsApi.WorldStateApplied += (expansion, state) =>
        {
            if (expansion == BarnDefinition.DockExpansionId && state == "complete")
                DockMarking.Number("barn", expansion, ExtensionId, DockId, 2, "Barn loading bay");
        };
    }

    public static ExpansionDefinition Create()
    {
        var complete = new WorldStateDefinition { Id = "complete" };
        for (int i = 0; i < IdlePoints.Length; i++)
        {
            var shift = IdlePoints[i].To - IdlePoints[i].From;
            // Optional: another mod may have removed or renamed a place; the bay stands without it.
            complete.Moves.Add(new ObjectMoveDefinition
            {
                Id = "idle-point-" + i, Path = "@Properties/Barn/EmployeeIdlePoints/GameObject" + (i == 0 ? "" : " (" + i + ")"),
                Offset = new Vector3(shift.x, 0f, shift.y), Optional = true
            });
        }
        var extension = new PropertyExtensionDefinition { Id = ExtensionId, PropertyCode = "barn" };
        extension.Docks.Add(new PropertyDockDefinition
        {
            Id = DockId, Index = 2, TemplatePropertyCode = "barn", TemplateDockIndex = TemplateDock,
            At = new LocalPoint(Position, Yaw)
        });
        complete.PropertyExtensions.Add(extension);
        var definition = new ExpansionDefinition
        {
            Id = BarnDefinition.DockExpansionId, DisplayName = "Barn third loading bay", Version = "1.0.0", Source = null
        };
        definition.WorldStates.Add(complete);
        return definition;
    }
}
