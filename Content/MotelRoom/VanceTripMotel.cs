using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Trip 1 (chapter 3): an endless motel corridor of Room One doors, each year since 1994 over its lintel. Eight doors open:
// the congregation asleep in motel beds, a room of polaroids, a room of teeth sorted by year, the four rooms of
// VanceTripRooms (Benji's shop, the bathroom, the customers, the birthday), and the office with the rent till, where a mouth in the wall eats money and Donna's giant head counts it. The rent opens the checkout, a lit door beside
// the till; the player leaves through it when they have seen enough.
// A door that opens carries fresh scratches on its leaf and an arrow on the carpet; once the player was inside, both are
// dried and scraped out.
// Doors, rooms and furniture are copies of the game's own motel; plain boxes stand in for a piece the game no longer has.
//
// The corridor repeats every 32 m, down to its doors, lamps and marks; walking past WrapHigh puts the player back by 32 m
// (and before WrapLow forward by 32 m), with the years on the lintels moving on, so it never ends. It is built past the
// darkness that hangs in it at a fixed distance from the player, so nothing in sight changes at the jump. A replay shuffles
// what lies behind the doors.
internal static class VanceTripMotel
{
    internal const string LineRentDue = "Rent's due. It's always due.";
    internal const string LineCount = "One. Two. Two. Two.";
    internal const string LineShort = "That's short. Close enough. Checkout.";
    internal const string PayRent = "Pay the rent";
    internal const string OpenDoor = "Open", CloseDoor = "Close";
    internal const string RentSign = "RENT", CheckoutSign = "CHECKOUT";

    internal static readonly VanceTripWorld.Look Look = new() { Ambient = new Color(.2f, .185f, .16f), Fog = new Color(.012f, .009f, .006f) };

    private const float Segment = 4f, Half = 1.5f, Height = 2.7f, DoorWidth = 1.07f, DoorHeight = 2.12f;
    private const float WrapLow = 18f, WrapHigh = 50f, WrapBy = 32f;
    private const int Period = 8, First = -6, Last = 22;
    private const float LampReach = 27f, DarkAt = 38f, CheckoutAfter = 7.2f, NicheDepth = 1.1f;

    private enum Content { Congregation, Polaroids, Teeth, Office, Dealer, Bathroom, Circle, Birthday }

    private sealed class Door
    {
        public int Segment;
        public int Side; // +1 north (z +), -1 south
        public GameObject Model = null!;
        public readonly List<Transform> Leaf = new();
        public Vector3 Hinge;
        public GameObject? Shut;
        public float Angle, Target;
        public Il2CppTMPro.TextMeshPro? Year;
        public Door? Of; // the door this one repeats, a corridor's length away
        public string Room = "";
        public bool Exit, Seen;
        public readonly List<(MeshRenderer Face, string Kind)> Marks = new();
    }

    private static readonly List<Light> Lamps = new();
    private static readonly List<GameObject> CheckoutLook = new();
    private static readonly HashSet<string> RoomsSeen = new();
    private static Transform? _dark;
    private static Transform? _office;
    private static Door? _checkout;
    private static VanceRentMouth? _rentMouth;

    private static readonly List<Door> Doors = new();
    private static Transform? _root;
    private static int _shift;
    private static bool _paid, _greeted;
    private static float _paidAt;
    private static GameObject? _till;
    private static GameObject? _mouth;
    private static Transform? _donna;
    private static readonly List<Transform> Bills = new();

    internal static (Vector3 At, float Yaw) Build(Transform root, System.Random rng, bool replay)
    {
        _root = root;
        // One line before each part: a game that stops while building then names the part in its log.
        Mod.Log("Vance trips: trip 1 builds its sound and materials.");
        VanceTripKit.Play("Factory_Ambience_Low_Pulsating_Tone_02", root, null, .3f, true);
        Doors.Clear();
        Bills.Clear();
        Lamps.Clear();
        CheckoutLook.Clear();
        _checkout = null;
        _office = null;
        _rentMouth = null;
        _shift = 0;
        _paid = _greeted = false;
        _mouth = null;
        _donna = null;
        // The real motel rooms' wallpaper and carpet: their world-space UVs keep the pattern even on boxes of any length.
        var wall = VanceTripKit.GameMat("wallpaper light yellow", () => VanceTripKit.Mat("motel-wall", Color.white, .05f, VanceTripKit.Cached("motel-wall", () => VanceTripKit.Wallpaper("motel-wall", new Color(.46f, .44f, .3f), new Color(.38f, .4f, .28f), 3)), new Vector2(2f, 1f)));
        var carpet = VanceTripKit.GameMat("carpet green mat", () => VanceTripKit.Mat("motel-carpet", Color.white, .02f, VanceTripKit.Cached("motel-carpet", () => VanceTripKit.Speckle("motel-carpet", new Color(.28f, .07f, .06f), new Color(.14f, .04f, .04f), .12f, 5)), new Vector2(8f, 1f)));
        var ceiling = VanceTripKit.GameMat("concrete light beige", () => VanceTripKit.Mat("motel-ceiling", Color.white, .02f, VanceTripKit.Cached("motel-ceiling", () => VanceTripKit.Speckle("motel-ceiling", new Color(.62f, .58f, .48f), new Color(.42f, .38f, .3f), .05f, 9)), new Vector2(8f, 1f)));
        var trim = VanceTripKit.GameMat("wood_mediumbrown", () => VanceTripKit.Mat("motel-trim", new Color(.22f, .14f, .09f), .2f));

        Mod.Log("Vance trips: trip 1 builds its corridor.");
        var corridor = new GameObject("Corridor").transform;
        corridor.SetParent(root, false);
        const float from = First * Segment, to = (Last + 1) * Segment, length = to - from, midway = (from + to) / 2f;
        VanceTripKit.Box(corridor, "Floor", new Vector3(midway, -.1f, 0f), new Vector3(length, .2f, Half * 2f + .4f), carpet);
        VanceTripKit.Box(corridor, "Ceiling", new Vector3(midway, Height + .1f, 0f), new Vector3(length, .2f, Half * 2f + .2f), ceiling);
        _dark = Darkness(root);

        // Which doors open, and what lies behind them. The rent till is wider than a motel unit and only fits the last door
        // on the south side or the first on the north side.
        var spots = new List<(int Segment, int Side)> { (5, 1), (7, -1), (9, 1), (11, -1), (5, -1), (7, 1), (9, -1), (11, 1) };
        var contents = new List<Content> { Content.Congregation, Content.Polaroids, Content.Teeth, Content.Office, Content.Circle, Content.Bathroom, Content.Dealer, Content.Birthday };
        if (replay)
        {
            contents = contents.OrderBy(_ => rng.Next()).ToList();
            int till = contents.IndexOf(Content.Office), fits = rng.Next(2) == 0 ? spots.IndexOf((5, 1)) : spots.IndexOf((11, -1));
            (contents[till], contents[fits]) = (contents[fits], contents[till]);
        }
        var office = spots[contents.IndexOf(Content.Office)];
        // The checkout is the next door on the till's side.
        var checkout = (Segment: office.Segment + (office.Side > 0 ? 1 : -1), office.Side);

        for (int s = First; s <= Last; s++)
        {
            float x0 = s * Segment, centre = x0 + Segment / 2f;
            int repeats = ((s % Period) + Period) % Period;
            foreach (int side in new[] { 1, -1 })
            {
                float z = side * Half;
                int spot = spots.FindIndex(p => p.Segment % Period == repeats && p.Side == side);
                bool here = spot >= 0 && spots[spot].Segment == s;
                bool exit = checkout.Segment % Period == repeats && checkout.Side == side;
                if (here || exit)
                {
                    float doorLeft = centre - DoorWidth / 2f, doorRight = centre + DoorWidth / 2f;
                    VanceTripKit.Box(corridor, "Wall", new Vector3((x0 + doorLeft) / 2f, Height / 2f, z + side * .1f), new Vector3(doorLeft - x0, Height, .2f), wall);
                    VanceTripKit.Box(corridor, "Wall", new Vector3((doorRight + x0 + Segment) / 2f, Height / 2f, z + side * .1f), new Vector3(x0 + Segment - doorRight, Height, .2f), wall);
                    VanceTripKit.Box(corridor, "Lintel", new Vector3(centre, (DoorHeight + Height) / 2f, z + side * .1f), new Vector3(DoorWidth, Height - DoorHeight, .2f), wall);
                    if (here) BuildRoom(root, contents[spot], centre, side, rng, wall, carpet, ceiling);
                    else Checkout(corridor, centre, side);
                }
                else VanceTripKit.Box(corridor, "Wall", new Vector3(centre, Height / 2f, z + side * .1f), new Vector3(Segment, Height, .2f), wall);
                VanceTripKit.Box(corridor, "Skirting", new Vector3(centre, .06f, z - side * .01f), new Vector3(Segment, .12f, .03f), trim, false);
                var door = AddDoor(corridor, s, side, centre, here || (exit && s == checkout.Segment), exit);
                if (spot >= 0) MarkDoor(corridor, door, contents[spot].ToString(), centre, side, replay);
                if (exit && s == checkout.Segment) _checkout = door;
            }
            if (((s % 2) + 2) % 2 != 0) continue;
            var lamp = VanceTripPieces.Tube(corridor, new Vector3(centre, Height, 0f), 90f, 1.4f, new Color(1f, .93f, .82f), 8f, 2.1f);
            Lamps.Add(lamp);
            if (repeats != 4) continue;
            VanceTrips.Animate(() => lamp.intensity = Mathf.PerlinNoise(Time.time * 6f, 6.8f) > .35f ? 1.3f : .15f);
        }
        foreach (var d in Doors)
            d.Of = Doors.Find(o => o != d && o.Side == d.Side && o.Room == d.Room && o.Exit == d.Exit && (d.Room != "" || d.Exit) && o.Shut != null);
        Relabel();
        VanceTrips.Animate(Step);
        Mod.Log("Vance trips: trip 1 built: " + Doors.Count + " doors, rooms " + string.Join(",", contents) + (replay ? " (shuffled)" : "") + ".");
        return (new Vector3(18f, 0f, 0f), 90f);
    }

    private const string MotelDoor = "Region_Northtown/Motel/Jessi's Room/Classical Wood Door (Static)/Model/mansion door";
    private const string MotelUnit = "Region_Northtown/Motel/Jessi's Room/Motel Unit/Motel unit/";
    private const string MotelName = "GrandRock_Letters";
    private const string OfficeProps = "Region_Northtown/Motel/Office_Complete/Office Props";

    // The dark that hangs in the corridor on both sides of the player: grains of black that close to a wall of it.
    private static Transform Darkness(Transform root)
    {
        var dark = new GameObject("Darkness").transform;
        dark.SetParent(root, false);
        var black = VanceTripKit.Glow("corridor-dark", Color.black, 0f);
        for (int layer = 0; layer < 4; layer++)
        {
            string name = "corridor-dark-" + layer;
            int share = 60 + layer * 45;
            var grains = VanceTripKit.Glow(name, Color.black, 0f, VanceTripKit.Cached(name, () => Grains(share)));
            foreach (int side in new[] { 1, -1 })
                VanceTripKit.Panel(dark, "Grains", new Vector3(side * (DarkAt - 9f + layer * 2.6f), Height / 2f, 0f), new Vector3(-side, 0f, 0f), new Vector2(Half * 2f, Height), grains);
        }
        foreach (int side in new[] { 1, -1 })
            VanceTripKit.Panel(dark, "Black", new Vector3(side * DarkAt, Height / 2f, 0f), new Vector3(-side, 0f, 0f), new Vector2(Half * 2f, Height), black);
        return dark;
    }

    // Black dots, this many of every 256 covered.
    private static Texture2D Grains(int share)
    {
        const int size = 128;
        var map = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Based_CorridorGrains", filterMode = FilterMode.Point };
        var random = new System.Random(share);
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(0, 0, 0, (byte)(random.Next(256) < share ? 255 : 0));
        map.SetPixels32(pixels);
        map.Apply(false);
        return map;
    }

    // The way out: a shallow niche behind the door, filled with morning light. Shut and dark until the rent is paid.
    private static void Checkout(Transform corridor, float centre, int side)
    {
        float z = side * (Half + .2f);
        var glow = VanceTripKit.Glow("checkout-light", new Color(.93f, .97f, 1f), 3.2f);
        VanceTripKit.Box(corridor, "CheckoutBack", new Vector3(centre, DoorHeight / 2f, z + side * NicheDepth), new Vector3(DoorWidth + .3f, DoorHeight, .1f), glow);
        foreach (int edge in new[] { 1, -1 })
            VanceTripKit.Box(corridor, "CheckoutSide", new Vector3(centre + edge * (DoorWidth / 2f + .05f), DoorHeight / 2f, z + side * NicheDepth / 2f), new Vector3(.1f, DoorHeight, NicheDepth), glow);
        VanceTripKit.Box(corridor, "CheckoutTop", new Vector3(centre, DoorHeight + .05f, z + side * NicheDepth / 2f), new Vector3(DoorWidth + .3f, .1f, NicheDepth), glow);
        VanceTripKit.Box(corridor, "CheckoutFloor", new Vector3(centre, -.05f, z + side * NicheDepth / 2f), new Vector3(DoorWidth + .3f, .1f, NicheDepth), glow);
        var look = new GameObject("CheckoutLook").transform;
        look.SetParent(corridor, false);
        VanceTripKit.Lamp(look, "CheckoutLamp", new Vector3(centre, 1.3f, side * (Half - .2f)), new Color(.88f, .95f, 1f), 7f, 3f);
        var sign = VanceTripKit.Words(look, "CheckoutSign", new Vector3(centre, DoorHeight + .32f, side * (Half - .02f)), new Vector3(0f, 0f, -side), Text.T(CheckoutSign), 1.9f, VanceMarks.Fresh, 2.4f);
        sign.fontStyle = Il2CppTMPro.FontStyles.Bold;
        VanceMarks.Put(look, VanceMarks.Arrows[0], false, new Vector3(centre, .012f, side * (Half - .62f)), Vector3.up, new Vector3(0f, 0f, side), .75f);
        look.gameObject.SetActive(false);
        CheckoutLook.Add(look.gameObject);
    }

    // Vance's scratches on a door that opens and an arrow to it on the carpet.
    private static void MarkDoor(Transform corridor, Door door, string room, float centre, int side, bool replay)
    {
        door.Room = room;
        door.Seen = replay && RoomsSeen.Contains(room);
        var outward = new Vector3(0f, 0f, -side);
        string tally = VanceMarks.Tallies[^1], arrow = VanceMarks.Arrows[door.Segment % 2 == 0 ? 0 : 1];
        var scratch = VanceMarks.Put(corridor, tally, door.Seen, new Vector3(centre + side * .02f, 1.22f, side * Half) + outward * .04f, outward, Vector3.up, .5f, side * 4f);
        scratch.transform.SetParent(door.Leaf[0], true);
        door.Marks.Add((scratch, tally));
        door.Marks.Add((VanceMarks.Put(corridor, arrow, door.Seen, new Vector3(centre, .012f, side * (Half - .62f)), Vector3.up, new Vector3(0f, 0f, side), .75f, side * 5f), arrow));
    }

    private static void Enter(Door door)
    {
        door.Seen = true;
        RoomsSeen.Add(door.Room);
        foreach (var d in Doors)
        {
            if (d.Room != door.Room || d.Side != door.Side) continue;
            foreach (var (face, kind) in d.Marks)
                if (face != null) face.sharedMaterial = VanceMarks.Of(kind, true);
        }
        Mod.Log("Vance trips: the player is in room " + door.Room + "; its marks dry (" + Doors.Count(d => d.Shut != null && d.Room != "" && !d.Seen) + " rooms not seen yet).");
    }

    private static Door AddDoor(Transform parent, int segment, int side, float centre, bool opens, bool exit)
    {
        var door = new Door { Segment = segment, Side = side, Exit = exit };
        // The motel's own door and casing; in the game they face +x, here they face into the corridor.
        float yaw = side == 1 ? 90f : 270f;
        var facing = side == 1 ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
        var spot = new Vector3(centre, 0f, side * Half);
        var anchor = new Vector3(-67.82f, .71f, 105.73f);
        var frame = VanceTripPieces.Frame(parent, "Door", anchor, spot, yaw);
        var leaf = frame.parent;
        if (VanceTripPieces.Take(frame, MotelDoor, false, n => n.StartsWith("Knocker", StringComparison.Ordinal) || n == "Hinge" || n == "IntObj") == null)
            VanceTripKit.Box(leaf, "DoorBoard", new Vector3(0f, DoorHeight / 2f, 0f), new Vector3(.05f, DoorHeight - .02f, 1.05f), VanceTripKit.Mat("door-standin", new Color(.42f, .3f, .2f), .2f), false);
        VanceTripPieces.Take(VanceTripPieces.Frame(parent, "Casing", anchor, spot, yaw), MotelUnit + "DoorTrim");
        door.Model = leaf.gameObject;
        door.Leaf.Add(leaf);
        door.Hinge = parent.TransformPoint(spot + facing * new Vector3(-.525f, 0f, 0f));

        // The year on a small brass plate at eye height, held by the leaf so it swings with it.
        var outward = new Vector3(0f, 0f, -side);
        var plateAt = spot + new Vector3(0f, 1.66f, 0f) + outward * .034f;
        VanceTripKit.Panel(parent, "YearPlate", plateAt, outward, new Vector2(.24f, .12f), VanceTripKit.Mat("door-plate", new Color(.72f, .56f, .26f), .55f)).transform.SetParent(leaf, true);
        door.Year = VanceTripKit.Words(parent, "Year", plateAt + outward * .004f, outward, "", .8f, new Color(.16f, .11f, .05f), .4f);
        door.Year.transform.SetParent(leaf, true);
        if (opens)
        {
            var d = door;
            door.Shut = VanceTripKit.Blocker(parent, "DoorShut", spot + new Vector3(0f, DoorHeight / 2f, 0f), new Vector3(DoorWidth, DoorHeight, .06f));
            if (!exit) VanceTripKit.Interact(parent, "DoorKnob", new Vector3(centre, 1.1f, side * (Half - .25f)), new Vector3(DoorWidth, 2f, .5f),
                () => Text.T(d.Target > 1f ? CloseDoor : OpenDoor), () => Toggle(d));
        }
        Doors.Add(door);
        return door;
    }

    private static void Toggle(Door d)
    {
        d.Target = d.Target > 1f ? 0f : 88f;
        VanceTripKit.Play(d.Target > 1f ? "Door_Wood_Closet_Heavy_Open_01" : "household_door_close_13", d.Leaf[0], Vector3.zero, .8f, false);
        Mod.Log("Vance trips: door " + d.Segment + (d.Side > 0 ? "N" : "S") + (d.Target > 1f ? " opens" : " closes") + ".");
    }

    // Per frame: doors swing towards their target, a door left behind closes, and the corridor wraps.
    private static void Step()
    {
        if (_root == null || !PlayerSingleton<PlayerMovement>.InstanceExists) return;
        var feet = _root.InverseTransformPoint(PlayerSingleton<PlayerMovement>.Instance.transform.position);
        bool inCorridor = Mathf.Abs(feet.z) < Half;
        if (_dark != null) _dark.localPosition = new Vector3(feet.x, 0f, 0f);
        foreach (var lamp in Lamps)
            if (lamp != null) lamp.enabled = Mathf.Abs(_root.InverseTransformPoint(lamp.transform.position).x - feet.x) < LampReach;
        foreach (var d in Doors)
        {
            float centre = d.Segment * Segment + Segment / 2f;
            if (d.Of != null) d.Target = d.Of.Target;
            else if (!d.Exit && d.Target > 1f && Mathf.Abs(feet.x - centre) > (inCorridor ? 3.4f : 7f)) d.Target = 0f;
            if (d.Room != "" && d.Shut != null && !d.Seen && feet.z * d.Side > Half + .7f && feet.z * d.Side < 9f && Mathf.Abs(feet.x - centre) < (d.Side == Math.Sign(feet.z) ? 3.9f : 0f)) Enter(d);
            if (Mathf.Approximately(d.Angle, d.Target)) continue;
            float next = Mathf.MoveTowards(d.Angle, d.Target, Time.deltaTime * 160f);
            // Both sides turn the same way: the south doors are the north ones turned round, so each swings into its room.
            foreach (var leaf in d.Leaf) leaf.RotateAround(d.Hinge, Vector3.up, d.Angle - next);
            d.Angle = next;
            if (d.Shut != null) d.Shut.SetActive(next < 40f);
        }
        if (inCorridor && (feet.x > WrapHigh || feet.x < WrapLow))
        {
            float by = feet.x > WrapHigh ? -WrapBy : WrapBy;
            var player = PlayerSingleton<PlayerMovement>.Instance.transform;
            VanceTripWorld.Put(_root.TransformPoint(new Vector3(feet.x + by, feet.y - 1f, feet.z)), player.eulerAngles.y);
            _shift += by < 0 ? Period : -Period;
            Relabel();
            Mod.Log("Vance trips: the corridor wraps by " + by + " m; the years move on by " + (by < 0 ? "+16" : "-16") + ".");
        }
        TickOffice(feet);
        if (_checkout is { Target: > 1f } && VanceTrips.Now == VanceTrips.Phase.Inside && feet.z * _checkout.Side > Half + .55f
            && Mathf.Abs(feet.x - (_checkout.Segment * Segment + Segment / 2f)) < DoorWidth / 2f + .1f)
            VanceTrips.Finish("the player went out through the checkout");
    }

    // Paid: the door beside the till opens on morning light, and fresh arrows lead there from the mouth.
    private static void OpenCheckout()
    {
        if (_checkout == null || _checkout.Target > 1f) return;
        _checkout.Target = 88f;
        foreach (var look in CheckoutLook)
            if (look != null) look.SetActive(true);
        VanceTripKit.Play("Door_Wood_Closet_Heavy_Open_01", _checkout.Leaf[0], Vector3.zero, 1f, false);
        if (_office != null)
            foreach (var at in new[] { new Vector3(.75f, .012f, 4.7f), new Vector3(.5f, .012f, 3.2f), new Vector3(.2f, .012f, 1.7f), new Vector3(0f, .012f, .5f) })
                VanceMarks.Put(_office, VanceMarks.Arrows[1], false, at, Vector3.up, new Vector3(-.17f, 0f, -1f), .62f);
        Mod.Log("Vance trips: the checkout is open at door " + _checkout.Segment + (_checkout.Side > 0 ? "N" : "S") + "; the trip goes on until the player walks through it.");
    }

#if DEBUG
    /// <summary>Console: puts the player in front of a room's door (by name), inside it, or at the checkout.</summary>
    internal static string DebugGo(string where, bool inside)
    {
        if (_root == null) return "trip motel: not built";
        var door = where == "checkout" ? _checkout : Doors.Find(d => d.Shut != null && string.Equals(d.Room, where, StringComparison.OrdinalIgnoreCase));
        if (door == null) return "trip motel: no door '" + where + "', there are " + string.Join(",", Doors.Where(d => d.Shut != null).Select(d => d.Exit ? "checkout" : d.Room));
        var at = new Vector3(door.Segment * Segment + Segment / 2f, 0f, door.Side * (inside ? Half + (door.Exit ? .8f : 1.4f) : .2f));
        VanceTripWorld.Put(_root.TransformPoint(at), door.Side > 0 ? 0f : 180f);
        return "trip motel: " + (inside ? "in " : "before ") + where + " (" + (door.Seen ? "seen" : "new") + ", " + (door.Target > 1f ? "open" : "shut") + ")";
    }
#endif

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
        Mod.Log("Vance trips: trip 1 builds room " + content + ".");
        var room = new GameObject("Room " + content).transform;
        room.SetParent(root, false);
        // The room's own space: x along the corridor, z away from it (into the room), origin at the doorway's floor.
        room.localPosition = new Vector3(centre, 0f, side * (Half + .2f));
        room.localRotation = side == 1 ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
        if (content == Content.Office)
        {
            Office(room, wall);
            return;
        }
        if (content == Content.Bathroom)
        {
            VanceTripRooms.Bathroom(room);
            return;
        }
        bool kitchen = content is Content.Polaroids or Content.Teeth or Content.Dealer;
        var (lamp, power) = content switch
        {
            Content.Dealer => (new Color(.8f, 1f, .62f), .7f),
            Content.Circle => (new Color(1f, .5f, .34f), .55f),
            Content.Birthday => (new Color(1f, .8f, .55f), 1.2f),
            _ => (new Color(1f, .93f, .82f), 2.2f),
        };
        var light = Unit(room, kitchen, wall, carpet, ceiling, lamp, power);
        switch (content)
        {
            case Content.Dealer: VanceTripRooms.Dealer(room, light, rng); break;
            case Content.Circle: VanceTripRooms.Circle(room, light, rng); break;
            case Content.Birthday: VanceTripRooms.Birthday(room, light, rng); break;
            case Content.Congregation: Congregation(room, rng); break;
            case Content.Polaroids: Polaroids(room, rng); break;
            case Content.Teeth: Teeth(room, rng); break;
        }
    }

    // The inside of a rented motel unit: x -1.19 to 3.81, z 0 to 6.1, 2.8 m high, the door near its left end. The kitchenette
    // is a block in the far right corner, x from 1.81 and z from 3.6.
    internal const float UnitLeft = -1.19f, UnitRight = 3.81f, UnitDepth = 6.1f, UnitHeight = 2.79f;

    private static Light Unit(Transform room, bool kitchen, Material wall, Material carpet, Material ceiling, Color lamp, float power)
    {
        const float middle = (UnitLeft + UnitRight) / 2f, width = UnitRight - UnitLeft;
        var frame = VanceTripPieces.Frame(room, "Unit", new Vector3(-67.79f, .72f, 105.73f), Vector3.zero, 90f);
        var shell = VanceTripPieces.Take(frame, MotelUnit + "Interior");
        VanceTripPieces.Repaint(shell, "Walls", wall);
        if (kitchen) VanceTripPieces.Repaint(VanceTripPieces.Take(frame, MotelUnit + "InteriorWall"), "Walls", wall);
        VanceTripKit.Box(room, "Floor", new Vector3(middle, -.095f, UnitDepth / 2f), new Vector3(width, .2f, UnitDepth), carpet);
        VanceTripKit.Box(room, "Ceiling", new Vector3(middle, UnitHeight + .1f, UnitDepth / 2f), new Vector3(width, .2f, UnitDepth), ceiling);
        void Side(string name, Vector3 at, Vector3 size)
        {
            if (shell != null) VanceTripKit.Blocker(room, name, at, size);
            else VanceTripKit.Box(room, name, at, size, wall);
        }
        Side("Back", new Vector3(middle, UnitHeight / 2f, UnitDepth + .1f), new Vector3(width, UnitHeight, .2f));
        Side("Left", new Vector3(UnitLeft - .1f, UnitHeight / 2f, UnitDepth / 2f), new Vector3(.2f, UnitHeight, UnitDepth));
        Side("Right", new Vector3(UnitRight + .1f, UnitHeight / 2f, UnitDepth / 2f), new Vector3(.2f, UnitHeight, UnitDepth));
        if (kitchen) VanceTripKit.Blocker(room, "Kitchenette", new Vector3(2.81f, UnitHeight / 2f, 4.85f), new Vector3(2f, UnitHeight, 2.5f));
        // The unit's window looks at the corridor's wall: its curtain is drawn.
        VanceTripPieces.Place(room, OfficeProps + "/Curtains_Closed1", new Vector3(2.62f, .45f, .2f), 0f);
        return VanceTripPieces.Tube(room, new Vector3(.4f, UnitHeight, 3f), 0f, 1.4f, lamp, 9f, power);
    }

    // Three motel beds with Mr. Vance's mouldy mattress in each, a sleeper of the congregation on it; one snores.
    private static void Congregation(Transform room, System.Random rng)
    {
        var frame = VanceTripKit.Mat("bed-frame", new Color(.3f, .2f, .13f), .2f);
        var sheet = VanceTripKit.Mat("bed-sheet", new Color(.72f, .7f, .62f), .05f);
        var sleepers = VanceTripFigures.Pick(rng, 3);
        for (int i = 0; i < 3; i++)
        {
            var bed = new GameObject("Bed " + i).transform;
            bed.SetParent(room, false);
            bed.localPosition = new Vector3(-.36f + i * 1.67f, 0f, UnitDepth - 1.3f);
            // The player's bed without its bedding, headboard towards the back wall.
            bool real = VanceTripPieces.Place(bed, "item:bed", Vector3.zero, 180f, 1f, false, n => n != "Base" && !n.StartsWith("Post", StringComparison.Ordinal)) != null;
            VanceTripKit.Blocker(bed, "BedBlock", new Vector3(0f, .3f, 0f), new Vector3(1.15f, .6f, 2.2f));
            if (!real) VanceTripKit.Box(bed, "Frame", new Vector3(0f, .22f, 0f), new Vector3(1.1f, .44f, 2.15f), frame, false);
            if (Based.Runtime.SecretDAssets.Spawn("corner", "mattress", bed, bed.TransformPoint(new Vector3(0f, MattressFoot, 0f)), bed.rotation, Vector3.one * .95f) == null)
                VanceTripKit.Box(bed, "Mattress", new Vector3(0f, MattressFoot + .1f, 0f), new Vector3(1f, .2f, 2f), sheet, false);
            if (i < sleepers.Count) VanceTripFigures.Lying(sleepers[i], bed, new Vector3(0f, MattressFoot + .3f, -.85f), "Sleeper " + i);
        }
        VanceTripKit.Play("snore", room, new Vector3(1.3f, .8f, 4.6f), .35f, true);
    }

    // Where the mattress lies on the bed's slats.
    private const float MattressFoot = .4f;

    // A flash photo of a sleeper in the motel bed; the painted one when the picture is missing.
    private static Texture2D SleeperPolaroid()
    {
        var photo = VanceQuestItems.Png("labels.sleeper-photo", FilterMode.Bilinear);
        if (photo == null) return VanceTripKit.Polaroid("polaroid-sleeper", VanceTripKit.Sleeper);
        var card = VanceTripKit.Polaroid("polaroid-sleeper", (u, v) => photo.GetPixelBilinear(u, v));
        Object.Destroy(photo);
        return card;
    }

    // The walls covered in polaroids, a year under each, more of them loose on the table in front of an armchair.
    private static void Polaroids(Transform room, System.Random rng)
    {
        var sleeper = VanceTripKit.Mat("polaroid-sleeper", Color.white, .25f, VanceTripKit.Cached("polaroid-sleeper", SleeperPolaroid));
        var eye = VanceTripKit.Mat("polaroid-eye", Color.white, .25f, VanceTripKit.Cached("polaroid-eye", () => VanceTripKit.Polaroid("polaroid-eye", VanceTripFigures.EyePhoto)));
        int year = 1994;
        float Jitter(float by) => ((float)rng.NextDouble() - .5f) * by;
        for (int wall = 0; wall < 3; wall++)
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 5; col++)
        {
            float v = .95f + row * .55f + Jitter(.08f);
            var (at, normal) = wall switch
            {
                0 => (new Vector3(-.95f + col * .63f + Jitter(.1f), v, UnitDepth - .02f), Vector3.back),
                1 => (new Vector3(UnitLeft + .02f, v, 1.1f + col * .95f + Jitter(.12f)), Vector3.right),
                _ => (new Vector3(UnitRight - .02f, v, .55f + col * .66f + Jitter(.1f)), Vector3.left),
            };
            VanceTripKit.Panel(room, "Polaroid " + year, at, normal, new Vector2(.26f, .31f), rng.Next(3) == 0 ? eye : sleeper, Jitter(16f));
            VanceTripKit.Words(room, "Year", at + Vector3.down * .11f + normal * .004f, normal, year.ToString(), .32f, new Color(.16f, .12f, .1f), .3f);
            year++;
        }
        var tableAt = new Vector3(1.1f, 0f, 3.1f);
        var table = VanceTripPieces.Place(room, "item:coffeetable", tableAt, 90f);
        if (table != null)
        {
            VanceTripKit.Blocker(room, "TableBlock", tableAt + Vector3.up * .26f, new Vector3(.8f, .52f, 1.6f));
            for (int k = 0; k < 9; k++)
                VanceTripKit.Panel(room, "Loose polaroid", tableAt + new Vector3(Jitter(.5f), .525f + k * .001f, Jitter(1.2f)), Vector3.up, new Vector2(.2f, .24f), rng.Next(3) == 0 ? eye : sleeper, (float)rng.NextDouble() * 360f);
        }
        var chairAt = new Vector3(2.55f, 0f, 2.6f);
        if (VanceTripPieces.Place(room, OfficeProps + "/Armchair (1)", chairAt, 0f) != null)
            VanceTripKit.Blocker(room, "ChairBlock", chairAt + Vector3.up * .4f, new Vector3(1f, .8f, 1f));
        VanceTripPieces.FloorLamp(room, new Vector3(3.4f, 0f, 1.6f), 5f, 1.3f);
    }

    // Glass cabinets of tooth trays, a year on each tray's label, the floor strewn with the ones that did not fit.
    private static void Teeth(Transform room, System.Random rng)
    {
        var wood = VanceTripKit.Mat("shelf-wood", new Color(.34f, .24f, .15f), .2f);
        var paper = VanceTripKit.Mat("tray-paper", Color.white, .05f, VanceTripKit.Cached("tray-paper", () => VanceTripKit.Speckle("tray-paper", new Color(.84f, .79f, .66f), new Color(.7f, .62f, .47f), .06f, 83)));
        var enamel = VanceTripKit.Mat("tooth-standin", new Color(.86f, .82f, .7f), .5f);
        void Tooth(Transform parent, Vector3 at, Quaternion turn)
        {
            if (VanceTripKit.Model("08_tooth", parent, at, turn, 2.6f) == null) VanceTripKit.Box(parent, "Tooth", at, new Vector3(.025f, .035f, .025f), enamel, false);
        }
        Quaternion Any() => Quaternion.Euler((float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 360f, 0f);
        int year = 1994;
        float[] shelves = { .55f, .95f, 1.33f, 1.73f };
        // A cabinet's own space: the open side towards +z.
        foreach (var (at, yaw) in new[] { (new Vector3(-.5f, 0f, UnitDepth - .45f), 180f), (new Vector3(.92f, 0f, UnitDepth - .45f), 180f), (new Vector3(UnitLeft + .45f, 0f, 3.6f), 90f) })
        {
            var cabinet = new GameObject("Cabinet").transform;
            cabinet.SetParent(room, false);
            cabinet.localPosition = at;
            cabinet.localRotation = Quaternion.Euler(0f, yaw, 0f);
            bool real = VanceTripPieces.Place(cabinet, "Region_Downtown/RE Office/Interior/Display cabinet", Vector3.zero, 0f) != null;
            VanceTripKit.Blocker(cabinet, "CabinetBlock", new Vector3(0f, 1.2f, 0f), new Vector3(1.3f, 2.4f, .8f));
            foreach (float y in shelves)
            {
                if (!real) VanceTripKit.Box(cabinet, "Shelf", new Vector3(0f, y - .02f, 0f), new Vector3(1.2f, .04f, .6f), wood, false);
                foreach (float x in new[] { -.26f, .26f })
                {
                    var trayAt = new Vector3(x, y + .005f, .05f);
                    if (VanceTripKit.Model("27_tooth_tray", cabinet, trayAt, Quaternion.identity) == null) VanceTripKit.Box(cabinet, "Tray", trayAt + new Vector3(0f, .02f, 0f), new Vector3(.46f, .04f, .31f), wood, false);
                    for (int k = 0; k < 4; k++) Tooth(cabinet, trayAt + new Vector3(-.15f + k * .1f, .045f, ((float)rng.NextDouble() - .5f) * .13f), Any());
                    // The year on a paper card leaning at the tray's front.
                    var card = trayAt + new Vector3(0f, .045f, .2f);
                    VanceTripKit.Panel(cabinet, "YearCard", card, Vector3.forward, new Vector2(.17f, .075f), paper, ((float)rng.NextDouble() - .5f) * 5f);
                    VanceTripKit.Words(cabinet, "Year", card + Vector3.forward * .004f, Vector3.forward, year.ToString(), .45f, new Color(.16f, .12f, .1f), 0f);
                    year++;
                }
            }
            VanceTripKit.Lamp(cabinet, "CabinetLight", new Vector3(0f, 1.9f, .9f), new Color(1f, .9f, .72f), 2.6f, .8f);
        }
        // One more tray is being sorted on the kitchenette's bench, the rest lies on the carpet.
        var bench = new Vector3(2.1f, .975f, 4.25f);
        VanceTripKit.Model("27_tooth_tray", room, bench, Quaternion.Euler(0f, 90f, 0f));
        for (int k = 0; k < 8; k++) Tooth(room, bench + new Vector3(((float)rng.NextDouble() - .5f) * .3f, .03f, .35f + (float)rng.NextDouble() * .3f), Any());
        for (int i = 0; i < 24; i++) Tooth(room, new Vector3(-.2f + (float)rng.NextDouble() * 1.9f, .025f, .8f + (float)rng.NextDouble() * 4f), Quaternion.Euler(90f, (float)rng.NextDouble() * 360f, 0f));
    }

    // The rent till: the motel's own office with its front desk, armchairs and television. Donna's head fills the space behind
    // the desk, and beside it a mouth in the back wall eats money. The room runs from x -6 to 2 and z 0 to 6.35.
    private static void Office(Transform room, Material wall)
    {
        const float left = -6f, right = 2f, depth = 6.35f, height = 3.1f, middle = (left + right) / 2f, width = right - left;
        var floor = VanceTripKit.GameMat("wood herringbone brown", () => VanceTripKit.Mat("office-floor", new Color(.38f, .26f, .16f), .3f));
        var ceiling = VanceTripKit.GameMat("concrete light beige", () => VanceTripKit.Mat("office-ceiling", new Color(.62f, .58f, .48f), .05f));
        var panel = VanceTripKit.GameMat("mansion_brownwood_mat", () => VanceTripKit.Mat("office-panel", new Color(.3f, .2f, .12f), .25f));
        VanceTripKit.Box(room, "Floor", new Vector3(middle, -.095f, depth / 2f), new Vector3(width, .2f, depth), floor);
        VanceTripKit.Box(room, "Ceiling", new Vector3(middle, height + .1f, depth / 2f), new Vector3(width, .2f, depth), ceiling);
        _office = room;
        const float mouthX = .8f, mouthY = 1.5f, hole = VanceRentMouth.HoleHalf;
        bool model = VanceRentMouth.Available;
        if (model)
        {
            // The back wall in four pieces round the mouth's hole, and something invisible in it to lean against.
            VanceTripKit.Box(room, "Back", new Vector3((left + mouthX - hole) / 2f, height / 2f, depth + .1f), new Vector3(mouthX - hole - left, height, .2f), wall);
            VanceTripKit.Box(room, "Back", new Vector3((right + mouthX + hole) / 2f, height / 2f, depth + .1f), new Vector3(right - mouthX - hole, height, .2f), wall);
            VanceTripKit.Box(room, "Back", new Vector3(mouthX, (mouthY - hole) / 2f, depth + .1f), new Vector3(hole * 2f, mouthY - hole, .2f), wall);
            VanceTripKit.Box(room, "Back", new Vector3(mouthX, (mouthY + hole + height) / 2f, depth + .1f), new Vector3(hole * 2f, height - mouthY - hole, .2f), wall);
            VanceTripKit.Blocker(room, "MouthBlock", new Vector3(mouthX, mouthY, depth + .05f), new Vector3(hole * 2f, hole * 2f, .3f));
        }
        else VanceTripKit.Box(room, "Back", new Vector3(middle, height / 2f, depth + .1f), new Vector3(width, height, .2f), wall);
        VanceTripKit.Box(room, "Left", new Vector3(left - .1f, height / 2f, depth / 2f), new Vector3(.2f, height, depth), wall);
        VanceTripKit.Box(room, "Right", new Vector3(right + .1f, height / 2f, depth / 2f), new Vector3(.2f, height, depth), wall);
        // The office is higher than the corridor: a strip closes the front above the corridor's wall.
        VanceTripKit.Box(room, "FrontTop", new Vector3(middle, (Height + height) / 2f, -.05f), new Vector3(width, height - Height, .1f), wall);
        const float dado = 1.05f;
        VanceTripKit.Box(room, "Wainscot", new Vector3(middle, dado / 2f, depth - .015f), new Vector3(width, dado, .03f), panel, false);
        VanceTripKit.Box(room, "Wainscot", new Vector3(left + .015f, dado / 2f, depth / 2f), new Vector3(.03f, dado, depth), panel, false);
        VanceTripKit.Box(room, "Wainscot", new Vector3(right - .015f, dado / 2f, depth / 2f), new Vector3(.03f, dado, depth), panel, false);
        VanceTripKit.Box(room, "Wainscot", new Vector3((left - .7f) / 2f, dado / 2f, .015f), new Vector3(-.7f - left, dado, .03f), panel, false);
        VanceTripKit.Box(room, "Wainscot", new Vector3((right + .7f) / 2f, dado / 2f, .015f), new Vector3(right - .7f, dado, .03f), panel, false);

        // Everything that stands in the office, at its real places; the signs and bulbs outside its window stay away.
        var frame = VanceTripPieces.Frame(room, "Till", new Vector3(-59.06f, .77f, 76.32f), Vector3.zero, 90f);
        string[] outside = { "Sign1", "Sign_Vacancy", "Office_Sign", "Office_Bulbs", "Vent", "Decor3", "Decor1", MotelName };
        bool real = VanceTripPieces.Take(frame, OfficeProps, false, n => outside.Any(o => n.StartsWith(o, StringComparison.Ordinal))) != null;
        // The motel's name in lights hangs on the free wall between Donna's head and the rent slot, a quarter smaller to fit.
        VanceTripPieces.Take(VanceTripPieces.Frame(room, "Name", new Vector3(-59.06f, .77f, 76.32f), new Vector3(.95f, .48f, 1.57f), 90f, .75f), OfficeProps + "/" + MotelName);
        VanceTripPieces.Repaint(VanceTripPieces.Take(frame, "Region_Northtown/Motel/Office_Complete/Office_Wall"), "Wall", wall);
        var deskAt = new Vector3(-2.25f, .53f, 4.6f);
        var deskSize = new Vector3(3.75f, 1.06f, .76f);
        if (real)
        {
            VanceTripKit.Blocker(room, "DeskBlock", deskAt, deskSize);
            VanceTripKit.Blocker(room, "TableBlock", new Vector3(1.53f, .3f, 1.06f), new Vector3(.8f, .6f, .8f));
            VanceTripKit.Blocker(room, "ChairBlock", new Vector3(-2.74f, .4f, .8f), new Vector3(1.1f, .8f, 1.1f));
        }
        else VanceTripKit.Box(room, "Counter", deskAt, deskSize, panel);
        VanceTripPieces.Tube(room, new Vector3(-2.2f, height, 2.4f), 90f, 1.6f, new Color(1f, .9f, .74f), 8f, 2f);
        VanceTripPieces.Tube(room, new Vector3(.7f, height, 4.2f), 90f, 1.6f, new Color(1f, .9f, .74f), 6f, 1.6f);
        var donna = VanceTripFigures.Donna(room, new Vector3(-2.2f, 0f, 5.6f), 2.8f);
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
        var mouth = new GameObject("Mouth").transform;
        mouth.SetParent(room, false);
        mouth.localPosition = new Vector3(mouthX, mouthY, depth);
        if (model) _rentMouth = VanceRentMouth.Build(mouth, wall);
        if (_rentMouth != null)
        {
            var maw = new GameObject("Maw");
            maw.transform.SetParent(mouth, false);
            maw.transform.position = _rentMouth.Maw;
            _mouth = maw;
            VanceTrips.Animate(_rentMouth.Step);
        }
        else DrawnMouth(mouth);
        var sign = VanceTripKit.Words(mouth, "Sign", new Vector3(0f, .86f, -.02f), Vector3.back, Text.T(RentSign), 2.2f, new Color(.95f, .25f, .2f), 1.4f);
        sign.fontStyle = Il2CppTMPro.FontStyles.Bold;
        VanceTripKit.Model("25_ledger", room, new Vector3(-1.2f, 1.065f, 4.5f), Quaternion.Euler(0f, 170f, 0f));
        // The prompt goes with the payment: a mouth that eats has nothing left to ask for.
        _till = VanceTripKit.Interact(mouth, "RentMouth", new Vector3(0f, 0f, -.4f), new Vector3(1.4f, 1.1f, .8f), () => Text.T(PayRent), () => Pay("interaction"), () => !_paid).gameObject;
        VanceTripKit.Play("chew", mouth, Vector3.zero, .25f, true);
    }

    // The stand-in when the model is missing: a flesh panel, a dark maw with teeth along its lips that opens and shuts.
    private static void DrawnMouth(Transform wall)
    {
        var mouth = new GameObject("Drawn mouth").transform;
        mouth.SetParent(wall, false);
        mouth.localPosition = new Vector3(0f, 0f, -.035f);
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
        if (age > CheckoutAfter) OpenCheckout();
    }

    /// <summary>The rent goes into the mouth: bills fly in from the player, Donna counts, the checkout opens.</summary>
    internal static void Pay(string how)
    {
        if (_paid || _mouth == null)
        {
            Mod.Log("Vance trips: pay ignored (" + how + "), " + (_paid ? "paid already" : "no rent till in this world") + ".");
            return;
        }
        _paid = true;
        _paidAt = Time.time;
        if (_till != null) _till.SetActive(false);
        _rentMouth?.Pay();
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
        VanceJuiceMoments.Rent(_mouth.transform.position);
        VanceTripUi.Say(Text.T(VanceTrips.SpeakerDonna), Text.T(LineCount), 2.6f);
        VanceTripUi.Say(Text.T(VanceTrips.SpeakerDonna), Text.T(LineShort), 3f);
        Mod.Log("Vance trips: the rent is paid into the mouth (" + how + ").");
    }
}
