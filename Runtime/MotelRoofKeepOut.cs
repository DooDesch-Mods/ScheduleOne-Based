using UnityEngine;
using UnityEngine.AI;

namespace Based.Runtime;

/// <summary>
/// Takes the motel's roof off the NavMesh. The game's bake covers both slopes of the long roof as a walkable piece that
/// no stair or door reaches, for employees and townspeople alike. An agent that is warped or turned on near it binds to
/// it, walks to the end of the piece and stands there. A carving obstacle over the roof removes the piece for every
/// agent type, so a warp lands on the floor below. The box starts above the ceilings of the rooms under it, so their
/// floors, the walkway and the parking lot keep their NavMesh. An employee already standing up there is off the NavMesh
/// once the roof is carved, and <see cref="StaffRescue"/> brings it down.
/// </summary>
internal static class MotelRoofKeepOut
{
    // World box over the motel's rooms and the annex: the walkable roof lies between y 3.75 and 6.25.
    private static readonly Vector3 Min = new(-84f, 3.5f, 74f), Max = new(-66f, 8f, 116f);

    internal static void Apply()
    {
        var holder = new GameObject("Based_MotelRoofKeepOut");
        holder.transform.position = (Min + Max) * .5f;
        var obstacle = holder.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.center = Vector3.zero;
        obstacle.size = Max - Min;
        obstacle.carving = true;
        obstacle.carveOnlyStationary = true;
        Mod.Log("Motel roof taken off the NavMesh: nobody can be placed or walk up there.");
    }
}
