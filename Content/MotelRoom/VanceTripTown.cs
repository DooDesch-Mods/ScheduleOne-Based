using Based.Core;
using DooDesch.Transition;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.Money;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Variables;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Trip 2 (chapter 4): Hyland Point as a toy town, the player a giant over it. The miniature is copied from the real map at a
// twentieth of its size (the larger buildings and props, at their lowest level of detail) on a terrain sampled from the
// real one. The town hall's door glows; it opens only for a player who carries the tooth from "Feed him trash". Inside, at
// full size, Mr. Vance sits at a desk and reads the save's own numbers. Then the player wakes at a random spot.
internal static class VanceTripTown
{
    internal const string Knock = "Knock";
    internal const string LineNoTooth = "No tooth, no town hall.";
    internal const string LineSit = "Sit, giant. I keep this town's books.";
    internal const string LineDeals = "{0} deals in my town. I heard every one through the pipes.";
    internal const string LineMoney = "${0} earned. Not one dollar of it ever slept.";
    internal const string LineNights = "{0} days here. {1} nights you slept. I stayed up for all of them.";
    internal const string LineTooth = "Keep the tooth. I have plenty.";

    internal static readonly VanceTripWorld.Look Look = new() { Ambient = new Color(.36f, .39f, .5f), Fog = new Color(.03f, .035f, .06f), KeepSun = true };
    private static readonly VanceTripWorld.Look HallLook = new() { Ambient = new Color(.26f, .22f, .17f), Fog = new Color(.01f, .008f, .006f) };

    private const float Scale = 1f / 20f;
    private const string Map = "Map/Hyland Point";
    // The real town hall's west door (Region_Downtown/TownCenter/TownHall), and where the hall room sits in the world.
    private static readonly Vector3 HallDoor = new(54.1f, .9f, 31f);
    private static readonly Vector3 HallRoom = new(0f, 0f, 160f);

    private static Transform? _root;
    private static bool _inHall;
    private static float _hallAt;
    private static float _lastKnock = -10f;
    private static AudioSource? _music;

    internal static (Vector3 At, float Yaw) Build(Transform root, System.Random rng, bool replay)
    {
        _root = root;
        _inHall = false;
        VanceTripKit.Play("Monotone_Wind_01", root, null, .9f, true);
        _music = VanceTripKit.Play("musicbox", root, null, .4f, true);
        var town = new GameObject("Town").transform;
        town.SetParent(root, false);
        town.localScale = Vector3.one * Scale;
        int parts = 0;
        var source = GameObject.Find(Map);
        if (source != null)
        {
            // The square the player looks down on (town hall, fountain, lawns) keeps its full detail; the rest stays coarse.
            var copy = VanceTripKit.CopyVisual(source, town, "Hyland Point", colliders: false, minSize: 2.5f, lowestDetail: true, detailAt: (HallDoor + new Vector3(-22f, 0f, 0f), 50f));
            parts = copy != null ? copy.transform.childCount : 0;
            // The copy keeps positions relative to the map's root; the map root's own place is added back.
            if (copy != null) copy.transform.localPosition = source.transform.position;
        }
        else Mod.Warn("Vance trips: " + Map + " was not found; the toy town has no buildings.");
        int terrains = BuildTerrain(town);
        VanceTripKit.Box(root, "Under", new Vector3(0f, -1.2f, 0f), new Vector3(60f, .2f, 60f), VanceTripKit.Mat("town-under", new Color(.05f, .05f, .06f), .02f));

        var doorLocal = root.InverseTransformPoint(town.TransformPoint(HallDoor));
        var glow = VanceTripKit.Glow("hall-door", new Color(1f, .78f, .35f), 3f);
        VanceTripKit.Box(root, "HallDoorGlow", doorLocal, new Vector3(.02f, .12f, .09f), glow, false);
        VanceTripKit.Lamp(root, "HallDoorLight", doorLocal + new Vector3(-.4f, .2f, 0f), new Color(1f, .78f, .4f), 2.5f, 1.2f);
        VanceTripKit.Interact(root, "HallDoor", doorLocal + new Vector3(-.1f, 0f, 0f), new Vector3(.5f, .5f, .5f), () => Text.T(Knock), () => OpenHall("interaction"), range: 3.5f);
        BuildHall(root);
        VanceTrips.Animate(Step);

        var motel = root.InverseTransformPoint(town.TransformPoint(new Vector3(-62f, 0f, 84f)));
        float ground = Ground(root, motel);
        var spawn = new Vector3(motel.x, ground, motel.z);
        float yaw = Quaternion.LookRotation(new Vector3(doorLocal.x - spawn.x, 0f, doorLocal.z - spawn.z)).eulerAngles.y;
        Mod.Log("Vance trips: trip 2 built: " + parts + " town parts, " + terrains + " terrain(s), the hall door at " + doorLocal + (replay ? " (replay)" : "") + ".");
        return (spawn, yaw);
    }

    private static float Ground(Transform root, Vector3 local)
    {
        var world = root.TransformPoint(local + Vector3.up * 5f);
        if (Physics.Raycast(world, Vector3.down, out RaycastHit hit, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return root.InverseTransformPoint(hit.point).y;
        Mod.Warn("Vance trips: no toy town ground under " + local + "; the giant stands at 0.");
        return 0f;
    }

    // The real ground sampled into one mesh with a collider to walk on: rays straight down on a 3.5 m grid over the town,
    // the hit on a terrain collider counts (roofs and props are skipped), holes take the neighbour's height.
    private static int BuildTerrain(Transform town)
    {
        const int n = 128;
        const float half = 224f, step = half * 2f / (n - 1);
        var grass = VanceTripKit.Mat("town-grass", Color.white, .02f, VanceTripKit.Cached("town-grass", () => VanceTripKit.Speckle("town-grass", new Color(.24f, .3f, .16f), new Color(.34f, .32f, .2f), .06f, 41)), new Vector2(30f, 30f));
        var heights = new float[n * n];
        int found = 0;
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
        {
            float wx = -half + x * step, wz = -half + z * step;
            float h = float.NaN;
            var hits = Physics.RaycastAll(new Vector3(wx, 150f, wz), Vector3.down, 152f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (var hit in hits)
                if (hit.collider != null && hit.collider.GetIl2CppType().Name == "TerrainCollider" && (float.IsNaN(h) || hit.point.y > h)) h = hit.point.y;
            if (!float.IsNaN(h)) found++;
            heights[z * n + x] = h;
        }
        if (found == 0)
        {
            Mod.Warn("Vance trips: no terrain collider was hit; the toy town stands on the dark floor.");
            return 0;
        }
        float fill = 0f;
        for (int i = 0; i < heights.Length; i++)
            if (!float.IsNaN(heights[i])) { fill = heights[i]; break; }
        var vertices = new Vector3[n * n];
        var uvs = new Vector2[n * n];
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
        {
            int i = z * n + x;
            if (float.IsNaN(heights[i])) heights[i] = x > 0 ? heights[i - 1] : z > 0 ? heights[i - n] : fill;
            vertices[i] = new Vector3(-half + x * step, heights[i], -half + z * step);
            uvs[i] = new Vector2(x / (n - 1f), z / (n - 1f));
        }
        var triangles = new int[(n - 1) * (n - 1) * 6];
        int k = 0;
        for (int z = 0; z < n - 1; z++)
        for (int x = 0; x < n - 1; x++)
        {
            int i = z * n + x;
            triangles[k++] = i; triangles[k++] = i + n; triangles[k++] = i + 1;
            triangles[k++] = i + 1; triangles[k++] = i + n; triangles[k++] = i + n + 1;
        }
        var mesh = new Mesh { name = "Based_TripTerrain" };
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        var go = new GameObject("Ground");
        go.transform.SetParent(town, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = grass;
        go.AddComponent<MeshCollider>().sharedMesh = mesh;
        Mod.Log("Vance trips: the toy town's ground has " + found + " of " + n * n + " samples on the real terrain.");
        return 1;
    }

    // The hall at full size: panelled walls, a desk with candles, Mr. Vance behind it.
    private static void BuildHall(Transform root)
    {
        var hall = new GameObject("Hall").transform;
        hall.SetParent(root, false);
        hall.localPosition = HallRoom;
        var panel = VanceTripKit.GameMat("mansion_brownwood_mat", () => VanceTripKit.Mat("hall-wall", Color.white, .25f, VanceTripKit.Cached("hall-wall", () => VanceTripKit.Wallpaper("hall-wall", new Color(.3f, .2f, .12f), new Color(.24f, .15f, .09f), 29)), new Vector2(3f, 1f)));
        var floor = VanceTripKit.GameMat("wood herringbone brown", () => VanceTripKit.Mat("hall-floor", Color.white, .3f, VanceTripKit.Cached("hall-floor", () => VanceTripKit.Speckle("hall-floor", new Color(.3f, .24f, .18f), new Color(.2f, .15f, .1f), .2f, 53)), new Vector2(4f, 4f)));
        const float w = 8f, d = 10f, h = 4f;
        var paper = VanceTripKit.GameMat("mansion_greenroom_mat", () => panel);
        var ceiling = VanceTripKit.GameMat("mansion_whitewood_mat", () => panel);
        var beam = VanceTripKit.GameMat("mansion_blackwood_mat", () => panel);
        var runner = VanceTripKit.GameMat("carpet crimson mat", () => VanceTripKit.Mat("hall-runner", new Color(.34f, .07f, .08f), .05f));
        VanceTripKit.Box(hall, "Floor", new Vector3(0f, -.1f, d / 2f), new Vector3(w, .2f, d), floor);
        VanceTripKit.Box(hall, "Runner", new Vector3(0f, .006f, 3.2f), new Vector3(1.5f, .012f, 6.4f), runner, false);
        VanceTripKit.Box(hall, "Ceiling", new Vector3(0f, h + .1f, d / 2f), new Vector3(w, .2f, d), ceiling);
        VanceTripKit.Box(hall, "Back", new Vector3(0f, h / 2f, d + .1f), new Vector3(w, h, .2f), paper);
        VanceTripKit.Box(hall, "Front", new Vector3(0f, h / 2f, -.1f), new Vector3(w, h, .2f), paper);
        VanceTripKit.Box(hall, "Left", new Vector3(-w / 2f - .1f, h / 2f, d / 2f), new Vector3(.2f, h, d), paper);
        VanceTripKit.Box(hall, "Right", new Vector3(w / 2f + .1f, h / 2f, d / 2f), new Vector3(.2f, h, d), paper);
        // Wainscot, rail and skirting around the room, beams under the ceiling.
        const float dado = 1.25f;
        void Trim(string name, float y, float height, float depth, Material material)
        {
            VanceTripKit.Box(hall, name, new Vector3(0f, y, d - depth / 2f), new Vector3(w, height, depth), material, false);
            VanceTripKit.Box(hall, name, new Vector3(0f, y, depth / 2f), new Vector3(w, height, depth), material, false);
            VanceTripKit.Box(hall, name, new Vector3(-w / 2f + depth / 2f, y, d / 2f), new Vector3(depth, height, d), material, false);
            VanceTripKit.Box(hall, name, new Vector3(w / 2f - depth / 2f, y, d / 2f), new Vector3(depth, height, d), material, false);
        }
        Trim("Wainscot", dado / 2f, dado, .03f, panel);
        Trim("Rail", dado + .03f, .07f, .06f, beam);
        Trim("Skirting", .08f, .16f, .05f, beam);
        Trim("Cornice", h - .08f, .16f, .08f, beam);
        foreach (float z in new[] { 1.8f, 5f, 8.2f })
            VanceTripKit.Box(hall, "Beam", new Vector3(0f, h - .13f, z), new Vector3(w, .26f, .24f), beam, false);
        // The furniture of the realtor's office: sofas facing the desk, glass cabinets behind it, files along the wall.
        const string office = "Region_Downtown/RE Office/Interior/";
        foreach (int side in new[] { -1, 1 })
        {
            var sofaAt = new Vector3(side * 2.3f, 0f, 4.2f);
            if (VanceTripPieces.Place(hall, office + "Double Sofa", sofaAt, 90f) != null)
                VanceTripKit.Blocker(hall, "SofaBlock", sofaAt + Vector3.up * .45f, new Vector3(2.1f, .9f, .9f));
            var cabinet = new GameObject("Cabinet").transform;
            cabinet.SetParent(hall, false);
            cabinet.localPosition = new Vector3(side * 2.75f, 0f, d - .5f);
            cabinet.localRotation = Quaternion.Euler(0f, 180f, 0f);
            if (VanceTripPieces.Place(cabinet, office + "Display cabinet", Vector3.zero, 0f) == null) continue;
            VanceTripKit.Blocker(cabinet, "CabinetBlock", new Vector3(0f, 1.2f, 0f), new Vector3(1.3f, 2.4f, .8f));
            VanceTripKit.Model("25_ledger", cabinet, new Vector3(-.25f, .96f, 0f), Quaternion.Euler(0f, 12f, 0f));
            VanceTripKit.Model("25_ledger", cabinet, new Vector3(.25f, 1.34f, 0f), Quaternion.Euler(0f, -20f, 0f));
            VanceTripKit.Model("27_tooth_tray", cabinet, new Vector3(-.2f, 1.34f, 0f), Quaternion.identity);
            VanceTripKit.Model("23_candles", cabinet, new Vector3(.2f, 1.74f, 0f), Quaternion.identity);
            VanceTripKit.Model("27_tooth_tray", cabinet, new Vector3(.2f, .56f, 0f), Quaternion.identity);
        }
        for (int i = 0; i < 3; i++)
        {
            var fileAt = new Vector3(-w / 2f + .45f, 0f, 6.2f + i * .64f);
            if (VanceTripPieces.Place(hall, office + "Filing Cabinet", fileAt, 0f) != null)
                VanceTripKit.Blocker(hall, "FilesBlock", fileAt + Vector3.up * .75f, new Vector3(.75f, 1.5f, .6f));
        }
        VanceTripPieces.FloorLamp(hall, new Vector3(w / 2f - .5f, 0f, 7.4f), 6f, 1.4f);
        VanceTripPieces.FloorLamp(hall, new Vector3(-w / 2f + .5f, 0f, .7f), 6f, 1.4f);
        VanceTripPieces.Hang(hall, "Region_Downtown/Casino/Interior/Chandelier", new Vector3(0f, h, 3.4f), 0f, .6f);
        var wood = VanceTripKit.Mat("hall-desk", new Color(.28f, .17f, .1f), .35f);
        // The ornate desk with its front to the player; a plain block when it is missing.
        float deskTop = .92f * 1.1f;
        if (VanceTripPieces.Place(hall, office + "Ornate Desk", new Vector3(0f, 0f, 7.2f), 90f, 1.1f, false, n => n == "Sign" || n == "Base") != null)
            VanceTripKit.Blocker(hall, "DeskBlock", new Vector3(0f, deskTop / 2f, 7.2f), new Vector3(2.2f, deskTop, 1.1f));
        else VanceTripKit.Box(hall, "Desk", new Vector3(0f, deskTop / 2f, 7.2f), new Vector3(2.2f, deskTop, 1.1f), wood);
        // He kneels; the pulpit's step lifts his head and shoulders over the desk.
        var stepAt = new Vector3(0f, 0f, 8.15f);
        if (VanceTripKit.Part("31_trip_props", "pulpit_step", hall, stepAt, Quaternion.identity) == null)
            VanceTripKit.Box(hall, "DeskStep", stepAt + new Vector3(0f, .2f, 0f), new Vector3(1.1f, .4f, .9f), wood);
        var vance = VanceTripFigures.Standing(MotelVance.Native?.Avatar, hall, stepAt + new Vector3(0f, .4f, 0f), 180f, "Vance");
        if (vance == null) Mod.Warn("Vance trips: Mr. Vance is not in this save; the hall's desk stays empty.");
        for (int i = 0; i < 3; i++)
            VanceTripKit.Model("23_candles", hall, new Vector3(-.9f + i * .85f, deskTop + .01f, 7.05f), Quaternion.Euler(0f, i * 40f, 0f), 1.3f);
        VanceTripKit.Model("25_ledger", hall, new Vector3(.35f, deskTop + .01f, 7.05f), Quaternion.Euler(0f, 180f, 0f));
        VanceTripKit.Lamp(hall, "Candlelight", new Vector3(0f, 1.5f, 6.6f), new Color(1f, .8f, .58f), 7f, 1.8f);
        VanceTripKit.Lamp(hall, "Room", new Vector3(0f, 3.3f, 3.4f), new Color(1f, .92f, .8f), 11f, 3f);
        VanceTripKit.Lamp(hall, "Desk", new Vector3(0f, 3.2f, 6.6f), new Color(1f, .92f, .8f), 8f, 2.6f);
    }

    /// <summary>Knocking on the toy town hall: with the tooth the player goes in, without it Mr. Vance answers through the door.</summary>
    internal static void OpenHall(string how)
    {
        if (_root == null || _inHall)
        {
            Mod.Log("Vance trips: knock ignored (" + how + "), " + (_root == null ? "no toy town in this world" : "already in the hall") + ".");
            return;
        }
        VanceTripKit.Play("Single knock on wood", _root, null, .9f, false);
        if (how != "console" && !VanceTrips.CarriesTooth())
        {
            if (Time.unscaledTime - _lastKnock > 4f)
            {
                _lastKnock = Time.unscaledTime;
                VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(LineNoTooth), 2.8f);
                Mod.Log("Vance trips: the hall door stays shut, the player carries no tooth.");
            }
            return;
        }
        var root = _root;
        ScreenTransition.Play(new TransitionRequest
        {
            Mechanism = VeilMode.EyelidsAndBlack,
            CloseSeconds = 1f,
            OpenSeconds = 1.4f,
            HoldSeconds = .4f,
            LockMovement = true,
            LockCamera = true,
            Key = "Based.VanceTripHall",
            DuringBlack = () =>
            {
                VanceTripWorld.Put(root.TransformPoint(HallRoom + new Vector3(0f, 0f, 2.5f)), 0f);
                VanceTripWorld.SetLook(HallLook);
                _inHall = true;
                if (_music != null) Object.Destroy(_music.gameObject);
                VanceTripKit.Play("SFX_FireSmall_L", root, HallRoom + new Vector3(0f, 1.2f, 7f), 1f, true);
                _hallAt = Time.unscaledTime;
                Read();
            },
        });
        Mod.Log("Vance trips: the tooth opens the town hall (" + how + ").");
    }

    // The save's own numbers, as Mr. Vance reads them.
    private static void Read()
    {
        var vance = Text.T(VanceTrips.SpeakerVance);
        int deals = 0, sleeps = 0;
        float money = 0f;
        try
        {
            if (NetworkSingleton<VariableDatabase>.InstanceExists)
            {
                deals = Mathf.RoundToInt(NetworkSingleton<VariableDatabase>.Instance.GetValue<float>("Completed_Contracts_Count"));
                sleeps = Mathf.RoundToInt(NetworkSingleton<VariableDatabase>.Instance.GetValue<float>("Sleep_Count"));
            }
            if (NetworkSingleton<MoneyManager>.InstanceExists) money = NetworkSingleton<MoneyManager>.Instance.LifetimeEarnings;
        }
        catch (Exception error) { Mod.Warn("Vance trips: the save's numbers could not all be read for the hall: " + error.Message); }
        int days = Math.Max(0, VanceStory.Day);
        VanceTripUi.Say(vance, Text.T(LineSit), 3.2f);
        VanceTripUi.Say(vance, Text.T(LineDeals, deals), 4f);
        VanceTripUi.Say(vance, Text.T(LineMoney, Mathf.RoundToInt(money).ToString("N0")), 4f);
        VanceTripUi.Say(vance, Text.T(LineNights, days, sleeps), 4.4f);
        if (VanceTrips.CarriesTooth()) VanceTripUi.Say(vance, Text.T(LineTooth), 3f);
        Mod.Log("Vance trips: the hall reads deals " + deals + ", earnings " + money.ToString("0") + ", days " + days + ", sleeps " + sleeps + ".");
    }

    private static void Step()
    {
        if (!_inHall) return;
        if (Time.unscaledTime - _hallAt > 4f && !VanceTripUi.Talking)
        {
            _inHall = false;
            VanceTrips.Finish("the hall was heard");
        }
    }
}
