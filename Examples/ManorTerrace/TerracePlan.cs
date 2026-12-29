using Based;
using UnityEngine;

namespace ManorTerrace;

// What Ray sells at Hyland Manor: a terrace in the garden, then a pergola on it.
internal static class TerracePlan
{
    internal const string Id = "doodesch.manor-terrace";

    // On the back porch, beside the trestles of TerraceWorld.
    private static readonly Vector3 Foreman = new(160.6f, TerraceWorld.Floor, -49.5f);
    private static readonly Vector3 Sawing = new(158.9f, TerraceWorld.Floor, -49.2f);
    private static readonly Vector3 Trestles = new(158.9f, TerraceWorld.Floor + .75f, -48.5f);

    internal static PropertyPlan Create() => new(Id, "manor", "Hyland Manor")
    {
        PermitPrice = 2_000,
        Expansion = TerraceWorld.ExpansionId,
        VendorLine = "Good choice. That back garden is wasted on grass.",
        Marker = new Vector3(163.5f, 10f, -66.5f),
        Existing =
        {
            PlanRect.Existing(153f, -63f, 161f, -51f),
            PlanRect.Existing(161f, -63f, 166f, -51f),
            PlanRect.Existing(166f, -63f, 174f, -51f),
            PlanRect.Existing(157f, -51f, 170f, -48.85f, "Back porch")
        },
        Builds =
        {
            new PropertyBuild("terrace", "Garden terrace", 6_000, 3)
            {
                Phases =
                {
                    new PropertyPhase("Posts and beams", 1, TerraceWorld.Posts) { Crew = AtTheTrestles() },
                    new PropertyPhase("Laying the boards", 2, TerraceWorld.Boards) { Crew = AtTheTrestles() }
                },
                DoneState = TerraceWorld.Terrace,
                Drawing = { PlanRect.New(TerraceWorld.West, TerraceWorld.South, TerraceWorld.East, TerraceWorld.North, "Terrace") },
                Notes = { "Reached from the back porch" },
                Done = "The terrace is ready. Mind the slope.",
                Floor = TerraceWorld.Floor
            },
            new PropertyBuild("pergola", "Pergola", 4_000, 2)
            {
                // Both builds switch the same expansion, so the second needs the first and its states hold the terrace too.
                Requires = { "terrace" },
                Phases =
                {
                    new PropertyPhase("Raising the frame", 1, TerraceWorld.Frame)
                    {
                        Crew =
                        {
                            new CrewSpot(CrewRole.Foreman, new Vector3(160.6f, TerraceWorld.Floor, -45.6f), new Vector3(157f, 12f, -44.4f)),
                            // The carpenter walks between the two posts on the garden side.
                            new CrewSpot(CrewRole.Carpenter, new Vector3(157.5f, TerraceWorld.Floor, -44.85f), new Vector3(156.95f, TerraceWorld.Floor + .9f, -44.35f)),
                            new CrewSpot(CrewRole.Carpenter, new Vector3(161f, TerraceWorld.Floor, -44.85f), new Vector3(161.55f, TerraceWorld.Floor + .9f, -44.35f))
                        }
                    }
                },
                DoneState = TerraceWorld.Pergola,
                Drawing = { PlanRect.New(TerraceWorld.West, TerraceWorld.South, TerraceWorld.East, TerraceWorld.North, "Pergola") },
                Staff = 2,
                StaffSpots =
                {
                    new StaffSpot(new Vector3(158.4f, TerraceWorld.Floor, -45.1f), new Vector3(159.6f, TerraceWorld.Floor, -45.1f)),
                    new StaffSpot(new Vector3(159.8f, TerraceWorld.Floor, -45.1f), new Vector3(158.4f, TerraceWorld.Floor, -45.1f))
                },
                Notes = { "2 more employees" },
                Done = "Shade for two",
                Floor = TerraceWorld.Floor
            }
        }
    };

    private static List<CrewSpot> AtTheTrestles() => new()
    {
        new CrewSpot(CrewRole.Foreman, Foreman, Trestles),
        new CrewSpot(CrewRole.Fitter, Sawing, Trestles)
    };
}
