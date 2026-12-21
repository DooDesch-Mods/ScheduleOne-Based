using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Trip 1 (chapter 3): an endless motel corridor of Room One doors, each year since 1994 over its lintel. Four doors open:
// the congregation asleep in motel beds, a room of polaroids, a room of teeth sorted by year, and the office with the rent
// till, where a mouth in the wall eats money and Donna's giant head counts it. Only the rent lets the player out.
//
// The corridor is 64 m long and repeats every 16 m; walking past 48 m puts the player back by 32 m (and before 16 m forward
// by 32 m), with the years on the lintels moving on, so it never ends. A replay shuffles what lies behind the four doors.
internal static class VanceTripMotel
{
    internal const string LineRentDue = "Rent's due. It's always due.";
    internal const string LineCount = "One. Two. Two. Two.";
    internal const string LineShort = "That's short. Close enough. Checkout.";
    internal const string PayRent = "Pay the rent";
    internal const string OpenDoor = "Open", CloseDoor = "Close";
    internal const string RentSign = "RENT";

    internal static readonly VanceTripWorld.Look Look = new() { Ambient = new Color(.07f, .065f, .055f), Fog = new Color(.012f, .009f, .006f) };

    private const float Segment = 4f, Length = 64f, Half = 1.5f, Height = 2.7f, DoorWidth = .95f, DoorHeight = 2.1f;
    private const float WrapLow = 16f, WrapHigh = 48f, WrapBy = 32f;
    private const int Segments = 16;

    private enum Content { Congregation, Polaroids, Teeth, Office }

    private sealed class Door
    {
        public int Segment;
        public int Side; // +1 north (z +), -1 south
        public GameObject Model = null!;
        public readonly List<Transform> Leaf = new();
        public Vector3 Hinge;
        public float Angle, Target;
        public Il2CppTMPro.TextMeshPro? Year;
    }

    private static readonly List<Door> Doors = new();
    private static Transform? _root;
    private static int _shift;
    private static bool _paid, _greeted;
    private static float _paidAt;
    private static GameObject? _mouth;
    private static Transform? _donna;
    private static readonly List<Transform> Bills = new();

    internal static (Vector3 At, float Yaw) Build(Transform root, System.Random rng, bool replay)
    {
        _root = root;
        Doors.Clear();
        Bills.Clear();
        _shift = 0;
        _paid = _greeted = false;
        _mouth = null;
        _donna = null;
        // The real motel rooms' wallpaper and carpet: their world-space UVs keep the pattern even on boxes of any length.
        var wall = VanceTripKit.GameMat("wallpaper light yellow", () => VanceTripKit.Mat("motel-wall", Color.white, .05f, VanceTripKit.Cached("motel-wall", () => VanceTripKit.Wallpaper("motel-wall", new Color(.46f, .44f, .3f), new Color(.38f, .4f, .28f), 3)), new Vector2(2f, 1f)));
        var carpet = VanceTripKit.GameMat("carpet green mat", () => VanceTripKit.Mat("motel-carpet", Color.white, .02f, VanceTripKit.Cached("motel-carpet", () => VanceTripKit.Speckle("motel-carpet", new Color(.28f, .07f, .06f), new Color(.14f, .04f, .04f), .12f, 5)), new Vector2(8f, 1f)));
        var ceiling = VanceTripKit.GameMat("concrete light beige", () => VanceTripKit.Mat("motel-ceiling", Color.white, .02f, VanceTripKit.Cached("motel-ceiling", () => VanceTripKit.Speckle("motel-ceiling", new Color(.62f, .58f, .48f), new Color(.42f, .38f, .3f), .05f, 9)), new Vector2(8f, 1f)));
        var trim = VanceTripKit.GameMat("wood_mediumbrown", () => VanceTripKit.Mat("motel-trim", new Color(.22f, .14f, .09f), .2f));

        var corridor = new GameObject("Corridor").transform;
        corridor.SetParent(root, false);
        VanceTripKit.Box(corridor, "Floor", new Vector3(Length / 2f, -.1f, 0f), new Vector3(Length + 2f, .2f, Half * 2f + 10f), carpet);
        VanceTripKit.Box(corridor, "Ceiling", new Vector3(Length / 2f, Height + .1f, 0f), new Vector3(Length + 2f, .2f, Half * 2f + .2f), ceiling);
        VanceTripKit.Box(corridor, "EndWest", new Vector3(-.1f, Height / 2f, 0f), new Vector3(.2f, Height, Half * 2f), wall);
        VanceTripKit.Box(corridor, "EndEast", new Vector3(Length + .1f, Height / 2f, 0f), new Vector3(.2f, Height, Half * 2f), wall);

        // Which segments open, and what lies behind: the four doors the player can reach between the wraps.
        int[] open = { 5, 7, 9, 11 };
        var contents = new List<Content> { Content.Congregation, Content.Polaroids, Content.Teeth, Content.Office };
        if (replay) contents = contents.OrderBy(_ => rng.Next()).ToList();

        for (int s = 0; s < Segments; s++)
        {
            float x0 = s * Segment, centre = x0 + Segment / 2f;
            foreach (int side in new[] { 1, -1 })
            {
                int index = Array.IndexOf(open, s);
                bool opens = index >= 0 && (s % 4 == 1 ? side == 1 : side == -1);
                float z = side * Half;
                if (opens)
                {
                    float doorLeft = centre - DoorWidth / 2f, doorRight = centre + DoorWidth / 2f;
                    VanceTripKit.Box(corridor, "Wall", new Vector3((x0 + doorLeft) / 2f, Height / 2f, z + side * .1f), new Vector3(doorLeft - x0, Height, .2f), wall);
                    VanceTripKit.Box(corridor, "Wall", new Vector3((doorRight + x0 + Segment) / 2f, Height / 2f, z + side * .1f), new Vector3(x0 + Segment - doorRight, Height, .2f), wall);
                    VanceTripKit.Box(corridor, "Lintel", new Vector3(centre, (DoorHeight + Height) / 2f, z + side * .1f), new Vector3(DoorWidth, Height - DoorHeight, .2f), wall);
                    BuildRoom(root, contents[index], centre, side, rng, wall, carpet, ceiling);
                }
                else VanceTripKit.Box(corridor, "Wall", new Vector3(centre, Height / 2f, z + side * .1f), new Vector3(Segment, Height, .2f), wall);
                VanceTripKit.Box(corridor, "Skirting", new Vector3(centre, .06f, z - side * .01f), new Vector3(Segment, .12f, .03f), trim, false);
                AddDoor(corridor, s, side, centre, opens);
            }
            if (s % 2 == 0)
            {
                var lamp = VanceTripKit.Lamp(corridor, "Lamp", new Vector3(centre, Height - .25f, 0f), new Color(1f, .82f, .55f), 7f, 1.3f);
                var glow = VanceTripKit.Glow("motel-fixture", new Color(1f, .85f, .6f), 1.6f);
                var fixture = VanceTripKit.Part("31_trip_props", "fixture_", corridor, new Vector3(centre, Height, 0f), Quaternion.identity);
                if (fixture != null) VanceTripKit.Paint(fixture, "fixture_glass", glow);
                else VanceTripKit.Box(corridor, "Fixture", new Vector3(centre, Height - .03f, 0f), new Vector3(.5f, .05f, .25f), glow, false);
                if (s % 6 == 4)
                {
                    float seed = s * 1.7f;
                    VanceTrips.Animate(() => lamp.intensity = Mathf.PerlinNoise(Time.time * 6f, seed) > .35f ? 1.3f : .15f);
                }
            }
        }
        Relabel();
        VanceTrips.Animate(Step);
        Mod.Log("Vance trips: trip 1 built: " + Doors.Count + " doors, rooms " + string.Join(",", contents) + (replay ? " (shuffled)" : "") + ".");
        return (new Vector3(18f, 0f, 0f), 90f);
    }

    private static void AddDoor(Transform parent, int segment, int side, float centre, bool opens)
    {
        var door = new Door { Segment = segment, Side = side };
        // The door faces into the corridor: the Bob door's front looks along -z after the reader's axis flip.
        var facing = side == 1 ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
        var spot = new Vector3(centre, 0f, side * (Half + .02f));
        var model = VanceTripKit.Model("11_motel_door", parent, spot, facing);
        if (model != null)
        {
            // The frame is 1.43 m wide around a slab from x -0.46 to 0.84; the slab's middle goes to the doorway's middle.
            model.transform.localPosition = spot + facing * new Vector3(-.19f, 0f, 0f);
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("door_", StringComparison.Ordinal) && t.name != "door_frame") door.Leaf.Add(t);
            door.Hinge = model.transform.TransformPoint(new Vector3(-.46f, 0f, 0f));
        }
        else
        {
            model = VanceTripKit.Box(parent, "Door", spot, new Vector3(DoorWidth, DoorHeight, .05f), VanceTripKit.Mat("door-standin", new Color(.42f, .3f, .2f), .2f), false);
            model.transform.localPosition = spot + new Vector3(0f, DoorHeight / 2f, 0f);
            door.Leaf.Add(model.transform);
            door.Hinge = parent.TransformPoint(spot + facing * new Vector3(-DoorWidth / 2f, 0f, 0f));
        }
        door.Model = model;
        door.Year = YearOnPlate(parent, model.transform, side) ?? VanceTripKit.Words(parent, "Year", new Vector3(centre, DoorHeight + .3f, side * (Half - .005f)), new Vector3(0f, 0f, -side), "", .9f, new Color(.85f, .78f, .55f), 1.6f);
        if (opens)
        {
            var d = door;
            VanceTripKit.Interact(parent, "DoorKnob", new Vector3(centre, 1.1f, side * (Half - .25f)), new Vector3(DoorWidth, 2f, .5f),
                () => Text.T(d.Target > 1f ? CloseDoor : OpenDoor), () => Toggle(d));
        }
        Doors.Add(door);
    }

    // The Bob door carries a baked "1994" on its brass plate. A fresh brass plate with the door's own year goes over it, held by
    // the plate so it swings with the leaf. Null without the model's plate; the year then hangs over the lintel.
    private static Il2CppTMPro.TextMeshPro? YearOnPlate(Transform parent, Transform model, int side)
    {
        Transform? plate = null;
        foreach (var t in model.GetComponentsInChildren<Transform>(true))
            if (t.name == "door_plate") { plate = t; break; }
        var renderer = plate != null ? plate.GetComponent<Renderer>() : null;
        if (plate == null || renderer == null)
        {
            VanceTripKit.WarnOnce("door-plate", "Vance trips: the door model has no door_plate; the years hang over the lintels.");
            return null;
        }
        var outward = new Vector3(0f, 0f, -side);
        var centre = parent.InverseTransformPoint(renderer.bounds.center);
        var cover = VanceTripKit.Panel(parent, "YearPlate", centre + outward * .004f, outward, new Vector2(.19f, .095f), VanceTripKit.Mat("door-plate", new Color(.72f, .56f, .26f), .55f));
        cover.transform.SetParent(plate, true);
        var year = VanceTripKit.Words(parent, "Year", centre + outward * .007f, outward, "", .62f, new Color(.16f, .11f, .05f), .3f);
        year.transform.SetParent(plate, true);
        return year;
    }

    private static void Toggle(Door d)
    {
        d.Target = d.Target > 1f ? 0f : 100f;
        Mod.Log("Vance trips: door " + d.Segment + (d.Side > 0 ? "N" : "S") + (d.Target > 1f ? " opens" : " closes") + ".");
    }

    // Per frame: doors swing towards their target, a door left behind closes, and the corridor wraps.
    private static void Step()
    {
        if (_root == null || !PlayerSingleton<PlayerMovement>.InstanceExists) return;
        var feet = _root.InverseTransformPoint(PlayerSingleton<PlayerMovement>.Instance.transform.position);
        foreach (var d in Doors)
        {
            if (d.Target > 1f && Mathf.Abs(feet.x - (d.Segment * Segment + Segment / 2f)) > 7f) d.Target = 0f;
            if (Mathf.Approximately(d.Angle, d.Target)) continue;
            float next = Mathf.MoveTowards(d.Angle, d.Target, Time.deltaTime * 160f);
            float delta = (next - d.Angle) * -d.Side;
            foreach (var leaf in d.Leaf) leaf.RotateAround(d.Hinge, Vector3.up, delta);
            d.Angle = next;
        }
        if (Mathf.Abs(feet.z) < Half && (feet.x > WrapHigh || feet.x < WrapLow))
        {
            float by = feet.x > WrapHigh ? -WrapBy : WrapBy;
            var player = PlayerSingleton<PlayerMovement>.Instance.transform;
            VanceTripWorld.Put(_root.TransformPoint(new Vector3(feet.x + by, feet.y - 1f, feet.z)), player.eulerAngles.y);
            _shift += by < 0 ? 8 : -8;
            Relabel();
            Mod.Log("Vance trips: the corridor wraps by " + by + " m; the years move on by " + (by < 0 ? "+16" : "-16") + ".");
        }
        TickOffice(feet);
    }

    private static void Relabel()
    {
        foreach (var d in Doors)
            if (d.Year != null) d.Year.text = (1994 + Math.Max(0, (d.Segment + _shift) * 2 + (d.Side > 0 ? 0 : 1))).ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The rooms behind the doors
    // ---------------------------------------------------------------------------------------------------------------

    private static void BuildRoom(Transform root, Content content, float centre, int side, System.Random rng, Material wall, Material carpet, Material ceiling)
    {
        var room = new GameObject("Room " + content).transform;
        room.SetParent(root, false);
        // The room's own space: x along the corridor, z away from it (into the room), origin at the doorway's floor.
        room.localPosition = new Vector3(centre, 0f, side * (Half + .2f));
        room.localRotation = side == 1 ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
        const float w = 4f, d = 4.2f;
        VanceTripKit.Box(room, "Floor", new Vector3(0f, -.1f, d / 2f), new Vector3(w, .2f, d), carpet);
        VanceTripKit.Box(room, "Ceiling", new Vector3(0f, Height + .1f, d / 2f), new Vector3(w, .2f, d), ceiling);
        VanceTripKit.Box(room, "Back", new Vector3(0f, Height / 2f, d + .1f), new Vector3(w, Height, .2f), wall);
        VanceTripKit.Box(room, "Left", new Vector3(-w / 2f - .1f, Height / 2f, d / 2f), new Vector3(.2f, Height, d), wall);
        VanceTripKit.Box(room, "Right", new Vector3(w / 2f + .1f, Height / 2f, d / 2f), new Vector3(.2f, Height, d), wall);
        VanceTripKit.Lamp(room, "Lamp", new Vector3(0f, Height - .4f, d / 2f), new Color(1f, .8f, .55f), 6f, content == Content.Office ? 1.6f : 1.1f);
        switch (content)
        {
            case Content.Congregation: Congregation(room, rng); break;
            case Content.Polaroids: Polaroids(room, rng); break;
            case Content.Teeth: Teeth(room, rng); break;
            case Content.Office: Office(room); break;
        }
    }

    // Three motel beds, a sleeper of the congregation in each, the blanket up to the chest; one snores.
    private static void Congregation(Transform room, System.Random rng)
    {
        var frame = VanceTripKit.Mat("bed-frame", new Color(.3f, .2f, .13f), .2f);
        var sheet = VanceTripKit.Mat("bed-sheet", new Color(.72f, .7f, .62f), .05f);
        var blanket = VanceTripKit.Mat("bed-blanket", Color.white, .05f, VanceTripKit.Cached("blanket", () => VanceTripKit.Wallpaper("blanket", new Color(.42f, .18f, .14f), new Color(.5f, .36f, .22f), 17)));
        var sleepers = VanceTripFigures.Pick(rng, 3);
        for (int i = 0; i < 3; i++)
        {
            float x = -1.3f + i * 1.3f;
            var bed = new GameObject("Bed " + i).transform;
            bed.SetParent(room, false);
            bed.localPosition = new Vector3(x, 0f, 2.6f);
            // The motel bed (Bob model, headboard towards +z); the plain boxes stay as its colliders and as the stand-in.
            var bedModel = VanceTripKit.Model("30_motel_bed", bed, Vector3.zero, Quaternion.identity);
            bool modelled = bedModel != null;
            // Mr. Vance's own mouldy mattress lies in every bed, in place of the clean one; the clean one stays without it.
            if (modelled && Based.Runtime.SecretDAssets.Spawn("corner", "mattress", bed, bed.TransformPoint(new Vector3(0f, .3f, 0f)), bed.rotation, Vector3.one * .95f) != null)
                foreach (var r in bedModel!.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.name.StartsWith("bed_mattress", StringComparison.Ordinal)) r.gameObject.SetActive(false);
            VanceTripKit.Box(bed, "Frame", new Vector3(0f, .2f, 0f), new Vector3(.95f, .4f, 2.05f), frame).GetComponent<MeshRenderer>().enabled = !modelled;
            VanceTripKit.Box(bed, "Headboard", new Vector3(0f, .65f, 1.04f), new Vector3(.95f, .9f, .06f), frame).GetComponent<MeshRenderer>().enabled = !modelled;
            if (!modelled)
            {
                VanceTripKit.Box(bed, "Mattress", new Vector3(0f, .48f, 0f), new Vector3(.9f, .16f, 1.95f), sheet, false);
                VanceTripKit.Box(bed, "Pillow", new Vector3(0f, .6f, .78f), new Vector3(.6f, .1f, .3f), sheet, false);
                VanceTripKit.Box(bed, "Blanket", new Vector3(0f, .66f, -.25f), new Vector3(.94f, .14f, 1.4f), blanket, false);
            }
            if (i < sleepers.Count) VanceTripFigures.Lying(sleepers[i], bed, new Vector3(0f, .6f, -.85f), "Sleeper " + i);
        }
        VanceTripKit.Play("snore", room, new Vector3(0f, .8f, 2.6f), .35f, true);
    }

    // The walls covered in polaroids, a year under each.
    private static void Polaroids(Transform room, System.Random rng)
    {
        var sleeper = VanceTripKit.Mat("polaroid-sleeper", Color.white, .25f, VanceTripKit.Cached("polaroid-sleeper", () => VanceTripKit.Polaroid("polaroid-sleeper", VanceTripKit.Sleeper)));
        var eye = VanceTripKit.Mat("polaroid-eye", Color.white, .25f, VanceTripKit.Cached("polaroid-eye", () => VanceTripKit.Polaroid("polaroid-eye", VanceTripFigures.EyePhoto)));
        int year = 1994;
        for (int wall = 0; wall < 3; wall++)
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 5; col++)
        {
            Vector3 at, normal;
            float u = -1.5f + col * .75f + ((float)rng.NextDouble() - .5f) * .12f, v = .95f + row * .55f + ((float)rng.NextDouble() - .5f) * .08f;
            if (wall == 0) { at = new Vector3(u, v, 4.19f); normal = Vector3.back; }
            else if (wall == 1) { at = new Vector3(-1.99f, v, .6f + col * .75f); normal = Vector3.right; }
            else { at = new Vector3(1.99f, v, .6f + col * .75f); normal = Vector3.left; }
            VanceTripKit.Panel(room, "Polaroid " + year, at, normal, new Vector2(.26f, .31f), rng.Next(3) == 0 ? eye : sleeper, ((float)rng.NextDouble() - .5f) * 16f);
            VanceTripKit.Words(room, "Year", at + Vector3.down * .11f + normal * .004f, normal, year.ToString(), .32f, new Color(.16f, .12f, .1f), .3f);
            year++;
        }
    }

    // Shelves of tooth trays, a year on each tray's label, the floor strewn with the ones that did not fit.
    private static void Teeth(Transform room, System.Random rng)
    {
        var wood = VanceTripKit.Mat("shelf-wood", new Color(.34f, .24f, .15f), .2f);
        var enamel = VanceTripKit.Mat("tooth-standin", new Color(.86f, .82f, .7f), .5f);
        int year = 1994;
        // The shelf unit (Bob model, boards at .45 + k * .52 m); plain boards when it is missing.
        bool unit = VanceTripKit.Part("31_trip_props", "shelf_unit", room, new Vector3(0f, 0f, 3.9f), Quaternion.identity) != null;
        for (int shelf = 0; shelf < 4; shelf++)
        {
            float y = .45f + shelf * .52f;
            if (!unit) VanceTripKit.Box(room, "Shelf", new Vector3(0f, y, 3.9f), new Vector3(3.6f, .04f, .55f), wood);
            for (int t = 0; t < 6; t++)
            {
                var at = new Vector3(-1.5f + t * .6f, y + .02f, 3.9f);
                var tray = VanceTripKit.Model("27_tooth_tray", room, at, Quaternion.Euler(0f, 180f, 0f), 1.1f);
                if (tray == null) VanceTripKit.Box(room, "Tray", at + new Vector3(0f, .02f, 0f), new Vector3(.5f, .04f, .34f), wood, false);
                for (int k = 0; k < 4; k++)
                {
                    var tooth = new Vector3(at.x - .16f + k * .1f, at.y + .05f, at.z + ((float)rng.NextDouble() - .5f) * .14f);
                    if (VanceTripKit.Model("08_tooth", room, tooth, Quaternion.Euler((float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 360f, 0f), 2.6f) == null)
                        VanceTripKit.Box(room, "Tooth", tooth, new Vector3(.025f, .035f, .025f), enamel, false);
                }
                VanceTripKit.Words(room, "Year", at + new Vector3(0f, .1f, -.25f), Vector3.back, year.ToString(), .5f, new Color(.9f, .86f, .72f), .5f);
                year++;
            }
        }
        for (int i = 0; i < 24; i++)
        {
            var floor = new Vector3(((float)rng.NextDouble() - .5f) * 3.4f, .02f, .6f + (float)rng.NextDouble() * 2.6f);
            if (VanceTripKit.Model("08_tooth", room, floor, Quaternion.Euler(90f, (float)rng.NextDouble() * 360f, 0f), 2.6f) == null)
                VanceTripKit.Box(room, "Tooth", floor, new Vector3(.025f, .035f, .025f), enamel, false);
        }
    }

    // The rent till: a counter, Donna's head behind it, as big as the room, and a mouth in the back wall that eats money.
    private static void Office(Transform room)
    {
        var counter = VanceTripKit.GameMat("wood_mediumbrown", () => VanceTripKit.Mat("office-counter", new Color(.38f, .26f, .16f), .3f));
        // The old reception counter (Bob model, origin on the floor, front towards the door); a plain box when it is missing.
        var desk = VanceTripKit.Model("29_reception_counter", room, new Vector3(-.6f, 0f, 1.7f), Quaternion.identity);
        if (desk != null) VanceTripKit.Box(room, "CounterBlock", new Vector3(-.6f, .5f, 1.7f), new Vector3(2.6f, 1f, .5f), counter).GetComponent<MeshRenderer>().enabled = false;
        else VanceTripKit.Box(room, "Counter", new Vector3(-.6f, .5f, 1.7f), new Vector3(2.6f, 1f, .5f), counter);
        var donna = VanceTripFigures.Donna(room, new Vector3(-.8f, 0f, 2.7f), 4.2f);
        _donna = donna;
        if (donna != null)
        {
            var baseRotation = donna.localRotation;
            VanceTrips.Animate(() =>
            {
                if (donna == null) return;
                float t = Time.time;
                donna.localRotation = baseRotation * Quaternion.Euler(Mathf.Sin(t * 5.5f) * (_paid ? 1.4f : .35f), Mathf.Sin(t * .7f) * 1.2f, 0f);
            });
        }
        // The mouth: a flesh panel in the back wall, a dark maw with teeth along its lips that opens and shuts.
        var mouth = new GameObject("Mouth").transform;
        mouth.SetParent(room, false);
        mouth.localPosition = new Vector3(1.2f, 1.2f, 4.17f);
        // Wet, mottled gum around the maw: a drawn speckle in raw-meat tones, glossy so the lamp catches it.
        var gum = VanceTripKit.Mat("mouth-flesh", Color.white, .65f, VanceTripKit.Cached("mouth-flesh", () => VanceTripKit.Speckle("mouth-flesh", new Color(.55f, .2f, .2f), new Color(.32f, .08f, .1f), .09f, 23)), new Vector2(1f, 1f));
        VanceTripKit.Panel(mouth, "Flesh", Vector3.zero, Vector3.back, new Vector2(1.4f, 1.1f), gum);
        var maw = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(maw.GetComponent<Collider>());
        maw.name = "Maw";
        maw.transform.SetParent(mouth, false);
        maw.transform.localPosition = new Vector3(0f, -.05f, -.02f);
        maw.transform.localScale = new Vector3(.8f, .3f, .05f);
        maw.GetComponent<MeshRenderer>().sharedMaterial = VanceTripKit.Mat("maw", new Color(.05f, .01f, .01f), .6f);
        _mouth = maw;
        for (int i = 0; i < 7; i++)
        {
            float x = -.3f + i * .1f;
            foreach (int lip in new[] { 1, -1 })
            {
                var at = new Vector3(x, -.05f + lip * .11f, -.04f);
                if (VanceTripKit.Model("08_tooth", mouth, at, Quaternion.Euler(lip > 0 ? 180f : 0f, 0f, 0f), 4.2f) == null)
                    VanceTripKit.Box(mouth, "Tooth", at, new Vector3(.06f, .08f, .04f), VanceTripKit.Mat("tooth-standin", new Color(.86f, .82f, .7f), .5f), false);
            }
        }
        var sign = VanceTripKit.Words(mouth, "Sign", new Vector3(0f, .75f, -.02f), Vector3.back, Text.T(RentSign), 2.2f, new Color(.95f, .25f, .2f), 1.4f);
        sign.fontStyle = Il2CppTMPro.FontStyles.Bold;
        VanceTripKit.Model("25_ledger", room, new Vector3(-.4f, 1.01f, 1.7f), Quaternion.Euler(0f, 170f, 0f));
        VanceTripKit.Interact(mouth, "RentMouth", new Vector3(0f, 0f, -.4f), new Vector3(1.4f, 1.1f, .8f), () => Text.T(PayRent), () => Pay("interaction"), () => !_paid);
        VanceTripKit.Play("chew", mouth, Vector3.zero, .25f, true);
        VanceTrips.Animate(() =>
        {
            if (maw == null) return;
            float open = _paid ? .3f + Mathf.Abs(Mathf.Sin(Time.time * 9f)) * .5f : .25f + Mathf.Abs(Mathf.Sin(Time.time * 1.3f)) * .12f;
            maw.transform.localScale = new Vector3(.8f, open, .05f);
        });
    }

    private static void TickOffice(Vector3 feet)
    {
        if (_mouth == null) return;
        var mouthLocal = _root!.InverseTransformPoint(_mouth.transform.position);
        if (!_greeted && Vector3.Distance(new Vector3(feet.x, 0f, feet.z), new Vector3(mouthLocal.x, 0f, mouthLocal.z)) < 4.5f)
        {
            _greeted = true;
            VanceTripUi.Say(Text.T(VanceTrips.SpeakerDonna), Text.T(LineRentDue), 3.2f);
        }
        if (!_paid) return;
        float age = Time.time - _paidAt;
        for (int i = 0; i < Bills.Count; i++)
        {
            var bill = Bills[i];
            if (bill == null) continue;
            float t = Mathf.Clamp01((age - i * .18f) / .9f);
            bill.position = Vector3.Lerp(bill.parent.position, _mouth.transform.position, t) + Vector3.up * Mathf.Sin(t * Mathf.PI) * .3f;
            bill.localScale = Vector3.one * (1f - t * .6f);
            if (t >= 1f) bill.gameObject.SetActive(false);
        }
        if (age > 7.5f && VanceTrips.Now == VanceTrips.Phase.Inside)
        {
            _mouth = null;
            VanceTrips.Finish("the rent is paid");
        }
    }

    /// <summary>The rent goes into the mouth: bills fly in from the player, Donna counts, the trip lets go.</summary>
    internal static void Pay(string how)
    {
        if (_paid || _mouth == null)
        {
            Mod.Log("Vance trips: pay ignored (" + how + "), " + (_paid ? "paid already" : "no rent till in this world") + ".");
            return;
        }
        _paid = true;
        _paidAt = Time.time;
        // The money is the trip's own: what the mouth eats is a dream of bills, not the player's cash.
        if (PlayerSingleton<PlayerCamera>.InstanceExists)
        {
            var from = PlayerSingleton<PlayerCamera>.Instance.transform;
            var stack = new GameObject("Bills").transform;
            stack.position = from.position + from.forward * .5f + Vector3.down * .25f;
            stack.SetParent(_root, true);
            var money = VanceTripKit.Mat("bill", Color.white, .1f, VanceTripKit.Cached("bill", () => VanceTripKit.Speckle("bill", new Color(.5f, .62f, .42f), new Color(.32f, .44f, .3f), .3f, 33)));
            for (int i = 0; i < 9; i++)
            {
                var bill = VanceTripKit.Panel(stack, "Bill", Vector3.zero, Vector3.up, new Vector2(.16f, .07f), money, i * 23f).transform;
                Bills.Add(bill);
            }
        }
        VanceTripKit.Play("chew", _mouth.transform, Vector3.zero, .9f, false);
        VanceTripUi.Say(Text.T(VanceTrips.SpeakerDonna), Text.T(LineCount), 2.6f);
        VanceTripUi.Say(Text.T(VanceTrips.SpeakerDonna), Text.T(LineShort), 3f);
        Mod.Log("Vance trips: the rent is paid into the mouth (" + how + ").");
    }
}
