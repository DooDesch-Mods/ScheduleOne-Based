using Based.Core;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The people of the Vance world: statues baked from live NPCs of this save (the congregation are the town's own faces),
// Donna's giant head, robed figures for the church and Mr. Vance himself. All local, all still; a caller animates a figure
// by moving its root.
internal static class VanceTripFigures
{
    /// <summary>Up to count townspeople with a drawn body, picked by the seed; Mr. Vance, Donna and the sewer's two are left out.</summary>
    internal static List<NativeNpc> Pick(System.Random rng, int count)
    {
        var all = Object.FindObjectsOfType<NativeNpc>();
        var vance = MotelVance.Native;
        var candidates = new List<NativeNpc>();
        foreach (var npc in all)
        {
            if (npc == null || npc.Avatar == null) continue;
            if (vance != null && npc.Pointer == vance.Pointer) continue;
            string id = IdOf(npc);
            if (id.Length == 0 || id == MotelSite.VendorNpcId || npc.TryCast<Il2CppScheduleOne.NPCs.CharacterClasses.SewerKing>() != null
                || npc.TryCast<Il2CppScheduleOne.NPCs.CharacterClasses.SewerGoblin>() != null) continue;
            if (npc.Avatar.GetComponentInChildren<SkinnedMeshRenderer>(false) == null) continue;
            // A statue keeps the pose it is baked in: someone seated or driving would lie with the knees up.
            if (npc.IsInVehicle || npc.Avatar.Animation?.IsSeated == true || !VanceTripKit.StandsUpright(npc.Avatar)) continue;
            // A product's effect can swell the head, stretch the neck or make the skin glow, and that would not fit a hood.
            if (npc.Behaviour?.ConsumeProductBehaviour?.IsAnyProductActive == true) continue;
            candidates.Add(npc);
        }
        candidates = candidates.OrderBy(IdOf).ToList();
        var picked = new List<NativeNpc>();
        while (picked.Count < count && candidates.Count > 0)
        {
            int i = rng.Next(candidates.Count);
            picked.Add(candidates[i]);
            candidates.RemoveAt(i);
        }
        if (picked.Count < count) Mod.Warn("Vance trips: only " + picked.Count + " of " + count + " townspeople with a drawn body were found for the congregation.");
        return picked;
    }

    /// <summary>A statue of the NPC lying on its back, head towards +z of the parent, feet at foot.</summary>
    internal static GameObject? Lying(NativeNpc npc, Transform parent, Vector3 foot, string name)
    {
        var holder = new GameObject(name).transform;
        holder.SetParent(parent, false);
        holder.localPosition = foot;
        // A standing statue points +y with the face +z. Turned -90 degrees about x it lies face up with the head at -z; the
        // half turn about y then puts the head at +z.
        holder.localRotation = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(-90f, 0f, 0f);
        var statue = VanceTripKit.Statue(npc.Avatar, holder, "Body", VanceTripKit.Pose.Asleep);
        if (statue == null)
        {
            Object.Destroy(holder.gameObject);
            return null;
        }
        return holder.gameObject;
    }

    /// <summary>A standing statue of the NPC at the parent's local point, facing along yaw.</summary>
    internal static GameObject? Standing(Il2CppScheduleOne.AvatarFramework.Avatar? avatar, Transform parent, Vector3 at, float yaw, string name, float scale = 1f)
    {
        if (avatar == null) return null;
        var holder = new GameObject(name).transform;
        holder.SetParent(parent, false);
        holder.localPosition = at;
        holder.localRotation = Quaternion.Euler(0f, yaw, 0f);
        holder.localScale = Vector3.one * scale;
        if (VanceTripKit.Statue(avatar, holder, "Body") == null)
        {
            Object.Destroy(holder.gameObject);
            return null;
        }
        return holder.gameObject;
    }

    /// <summary>
    /// Donna as a head the size of the room: her statue scaled up and sunk into the floor so only the head and shoulders
    /// rise behind the counter. Returns the holder to bob, or null when she is not in this save.
    /// </summary>
    // Some scene NPCs (templates without data) throw from their ID getter; they are left out.
    private static string IdOf(NativeNpc npc)
    {
        try { return npc.ID ?? ""; }
        catch (Exception error)
        {
            VanceTripKit.WarnOnce("npc-id-" + npc.name, "Vance trips: the NPC object '" + npc.name + "' has no readable ID and is left out (" + error.GetType().Name + ").");
            return "";
        }
    }

    /// <summary>The first registered NPC of the given class, active or not (FindObjectOfType skips inactive ones).</summary>
    internal static T? Find<T>() where T : NativeNpc
    {
        var registry = Il2CppScheduleOne.NPCs.NPCManager.NPCRegistry;
        if (registry == null) return null;
        for (int i = 0; i < registry.Count; i++)
        {
            var cast = registry[i]?.TryCast<T>();
            if (cast != null) return cast;
        }
        return null;
    }

    internal static Transform? Donna(Transform parent, Vector3 at, float scale)
    {
        var donna = Il2CppScheduleOne.NPCs.NPCManager.GetNPC(MotelSite.VendorNpcId);
        if (donna?.Avatar == null)
        {
            Mod.Warn("Vance trips: Donna (" + MotelSite.VendorNpcId + ") was not found; the rent till has no head.");
            return null;
        }
        var holder = new GameObject("Donna").transform;
        holder.SetParent(parent, false);
        holder.localRotation = Quaternion.Euler(0f, 180f, 0f);
        holder.localScale = Vector3.one * scale;
        if (VanceTripKit.Statue(donna.Avatar, holder, "Body", VanceTripKit.Pose.Straight) == null)
        {
            Object.Destroy(holder.gameObject);
            return null;
        }
        // Her head's top sits about 1.72 m over her feet; it should touch the 2.7 m ceiling's shadow at 2.5 m.
        holder.localPosition = new Vector3(at.x, 2.5f - 1.72f * scale, at.z);
        Mod.Log("Vance trips: Donna's head rises behind the counter at " + scale + "x.");
        return holder;
    }

    /// <summary>
    /// A member of the congregation in a robe and hood with the townsperson's face in it; without one the hood is black
    /// inside. Sitting, the robe is folded onto a pew and everything above it is lower; asleep, the eyes are shut.
    /// </summary>
    internal static GameObject Robed(NativeNpc? npc, Transform parent, Vector3 at, float yaw, string name, bool sitting, float scale = 1f, bool asleep = false)
    {
        var holder = new GameObject(name).transform;
        holder.SetParent(parent, false);
        holder.localPosition = at;
        holder.localRotation = Quaternion.Euler(0f, yaw, 0f);
        holder.localScale = Vector3.one * scale;
        float drop = sitting ? .45f : 0f;
        // The robe closes at 1.52 m. The neck stands a little inside it, so the cut below the shirt collar stays hidden; the
        // middle of the head is .22 m over the neck.
        const float neck = 1.465f, headOverNeck = .22f, hoodMiddle = 1f;
        var face = npc?.Avatar != null ? VanceTripKit.Statue(npc.Avatar, holder, "Face", asleep ? VanceTripKit.Pose.Asleep : VanceTripKit.Pose.Straight, faceOnly: true) : null;
        if (face != null) face.transform.localPosition = new Vector3(0f, neck - drop, 0f);
        else
        {
            var dark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(dark.GetComponent<Collider>());
            dark.name = "Dark";
            dark.transform.SetParent(holder, false);
            dark.transform.localPosition = new Vector3(0f, neck + headOverNeck - drop, -.02f);
            dark.transform.localScale = new Vector3(.28f, .34f, .28f);
            dark.GetComponent<MeshRenderer>().sharedMaterial = VanceTripKit.Mat("hood-dark", new Color(.008f, .008f, .008f), 0f);
        }
        // The robe with its sleeves folded into each other, and the hood with its cape; primitives when they are missing.
        var robeModel = VanceTripKit.Part("34_cowls", sitting ? "robe_sit" : "robe_stand", holder, Vector3.zero, Quaternion.identity, ownDepth: true);
        var hoodModel = VanceTripKit.Part("34_cowls", "robe_hood", holder, new Vector3(0f, neck + headOverNeck - hoodMiddle - drop, 0f), Quaternion.identity, ownDepth: true);
        if (robeModel != null && hoodModel != null)
        {
            // The hood lies metres off the zero point of its file. It hangs on the neck, so a turned hood stays on its head.
            var onNeck = new GameObject("Hood").transform;
            onNeck.SetParent(holder, false);
            onNeck.localPosition = new Vector3(0f, neck - drop, 0f);
            hoodModel.transform.SetParent(onNeck, true);
            return holder.gameObject;
        }
        if (robeModel != null) Object.Destroy(robeModel);
        if (hoodModel != null) Object.Destroy(hoodModel);
        var cloth = VanceTripKit.Mat("robe-cloth", Color.white, .05f, VanceTripKit.Cached("robe", () => VanceTripKit.Speckle("robe", new Color(.32f, .07f, .06f), new Color(.18f, .04f, .04f), .09f, 71)));
        var robe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Object.Destroy(robe.GetComponent<Collider>());
        robe.name = "Robe";
        robe.transform.SetParent(holder, false);
        float robeTop = 1.45f - drop, robeBottom = sitting ? .45f : .05f;
        robe.transform.localPosition = new Vector3(0f, (robeTop + robeBottom) / 2f, -.01f);
        robe.transform.localScale = new Vector3(.52f, (robeTop - robeBottom) / 2f, .36f);
        robe.GetComponent<MeshRenderer>().sharedMaterial = cloth;
        var hood = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(hood.GetComponent<Collider>());
        hood.name = "Hood";
        hood.transform.SetParent(holder, false);
        hood.transform.localPosition = new Vector3(0f, 1.62f - drop, -.07f);
        hood.transform.localScale = new Vector3(.3f, .34f, .3f);
        hood.GetComponent<MeshRenderer>().sharedMaterial = cloth;
        if (sitting)
        {
            var lap = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(lap.GetComponent<Collider>());
            lap.name = "Lap";
            lap.transform.SetParent(holder, false);
            lap.transform.localPosition = new Vector3(0f, .5f, .22f);
            lap.transform.localScale = new Vector3(.46f, .16f, .5f);
            lap.GetComponent<MeshRenderer>().sharedMaterial = cloth;
        }
        return holder.gameObject;
    }

    /// <summary>A bloodshot eye filling the photo, for the polaroid wall.</summary>
    internal static Color EyePhoto(float u, float v)
    {
        float dx = (u - .5f) / .45f, dy = (v - .5f) / .26f;
        float r = dx * dx + dy * dy;
        if (r > 1f) return new Color(.28f, .2f, .17f) * (.8f + .2f * Mathf.PerlinNoise(u * 12f, v * 12f));
        float iris = Mathf.Sqrt((u - .5f) * (u - .5f) + (v - .5f) * (v - .5f));
        if (iris < .05f) return new Color(.02f, .02f, .02f);
        if (iris < .13f) return new Color(.35f, .42f, .3f) * (.7f + .3f * Mathf.PerlinNoise(u * 60f, v * 60f));
        float vein = Mathf.PerlinNoise(u * 30f, v * 30f);
        return Color.Lerp(new Color(.86f, .82f, .76f), new Color(.65f, .15f, .12f), vein > .7f ? .8f : r * .35f);
    }
}
