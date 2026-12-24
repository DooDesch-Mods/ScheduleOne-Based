using Based.Content.MotelRoom;
using Based.UI;
using DooDesch.Transition;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// Bread and beer in one night. The player sits at the head of a long table in the Barn with twelve hooded guests who all have
// the player's own face. The Barn opens like a blossom, the table rises through it and flies over Hyland Point under the
// church window, round the Barn the rye burns in every colour. Over the clouds Mr. Vance raises his cup; every gulp tips the
// table further until it slides over the edge, and drunk it races past the player's own properties, whose builds go wild
// (SupperHomes), and nose first through the closing roof back into the Barn, where the player wakes on the burnt circle.
//
// It plays in the real town, seen from another place: the player's body waits on the circle and only the camera travels.
// Once per night and player; the host keeps the night (barn.supper.<player>), so a friend who had the supper tonight sits
// at the table with an own face.
internal static class LastSupper
{
    internal const string LineSeat = "Bread and cup in one night. Sit up straight, Landlord.", LineToast = "To the landlord.", LineAll = "To the landlord!";
    internal const string LineYeast = "You drank with us. In your cellar stands my yeast of 1971. Feed it rye. It gives twelve where yours gave eight.";
    private const string Request = "barn-supper", Name = "last supper", Building = "@Properties/Barn/BarnBuilding";
    private const float OpenAt = 11.5f, RiseAt = 14f, ToastAt = 65.4f, AllAt = ToastAt + 2.6f, DrinkAt = 70.4f, HomeAt = SupperRide.HomeAt, FallAt = SupperRide.LandAt - .9f, ThudAt = SupperRide.LandAt, Whole = ThudAt + .8f;
    // The gulps: each tips the table further over the edge of the clouds.
    private const int Gulps = 5;
    private const float GulpFrom = DrinkAt + .9f, GulpEvery = 1.3f;
    private const float TableHigh = .80f, TableLong = 5.2f, TableWide = 1.10f;

    // The middle of the nave, where the table stands and over which it comes back.
    private static Vector3 Nave => SupperRide.Nave;
    private static Vector3 Rest => SupperRide.Rest;

    private sealed class Guest
    {
        internal Transform T = null!;
        internal Transform? Face, Hood, Cup;
        internal Vector3 Seat, CupAt;
        internal float Yaw, Seed;
        // Where the head points now; it comes after the player late, each guest in its own time.
        internal float HeadYaw, HeadPitch = 14f;
        internal readonly List<Lens> Lenses = new();
    }

    // A part of an eye: it turns about the middle of its eyeball.
    private sealed class Lens
    {
        internal Transform T = null!;
        internal Vector3 At, Middle;
        internal Quaternion Turn;
        internal bool Pupil, Top, Left;
    }

    private sealed class Petal
    {
        internal Transform T = null!;
        internal Vector3 Hinge, Axis;
        internal float Far, Late;
        internal bool Falls;
    }

    private static bool _on, _asked;
    private static float _began, _lids = 1f, _lidsTo = 1f, _lidSpeed = 1f, _yaw, _lookYaw, _lookPitch;
    private static Transform? _root, _table, _vance, _vanceCup, _ownCup, _glass;
    private static Light? _moon;
    private static Material? _sign;
    private static AudioSource? _choir, _ride, _heart;
    private static string _piece = "";
    // Loaves, bottles and slices: they leave the table when nothing weighs anything.
    private static readonly List<(Transform T, Vector3 At, Quaternion Turn, float Seed)> Loose = new();
    private static readonly List<Guest> Guests = new();
    private static readonly List<Petal> Petals = new();
    private static readonly List<MeshRenderer> Hidden = new();
    private static readonly List<(Transform T, Vector3 Foot, float Wide, float High, float Seed)> Fires = new();
    private static readonly List<Material> Colours = new(), Own = new();
    private static float _vanceYaw = 180f, _vancePitch;
    private static readonly HashSet<string> Fired = new();
    private static readonly Queue<Action> Sowing = new();

    internal static bool Active => _on;
    private static float Age => Time.unscaledTime - _began;
    private static string Fact(string player) => "barn.supper." + player;

    internal static bool HadTonight(string player) => VanceStory.NightId() > 0 && Mod.Engine.GetFact(Fact(player)).Value == VanceStory.NightId();

    // -------------------------------------------------------------------------------------------------------------------
    // The host's part
    // -------------------------------------------------------------------------------------------------------------------

    private static bool _listening;

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        VanceStory.Handle(Request, (_, player, _) =>
        {
            int night = VanceStory.NightId();
            if (night <= 0) return (false, "not at night");
            if (!VanceStory.HostSet(Fact(player), night, "the last supper of " + player)) return (false, "not-saved");
            // The yeast is for the landlord whom the field has already taken.
            if (!BarnOffering.Held && Runtime.StorySwitch.On || Mod.Engine.GetFact(Beer.YeastFact).Value > 0) return (true, "supper");
            if (!VanceStory.HostSet(Beer.YeastFact, 1, "the yeast of 1971")) return (false, "yeast-not-saved");
            if (Runtime.StorySwitch.On) MotelVance.SendText(LineYeast, "the yeast of 1971");
            return (true, "supper and yeast");
        });
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Begin
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>True when the supper begins now; the trip that was about to start stays away.</summary>
    internal static bool Begin(string why, bool force = false)
    {
        if (_on) return true;
        if (!force)
        {
            if (!VanceStory.Night()) { Mod.Log("Last supper: not now, it is day (" + why + ")."); return false; }
            if (HadTonight(VanceStory.LocalPlayer)) { Mod.Log("Last supper: this player had it tonight (" + why + ")."); return false; }
            if (VanceTrips.Now != VanceTrips.Phase.Idle) { Mod.Log("Last supper: not now, a trip of Mr. Vance runs (" + why + ")."); return false; }
        }
        if (Player.Local == null || !PlayerSingleton<PlayerCamera>.InstanceExists) { Mod.Warn("Last supper: no player to seat (" + why + ")."); return false; }
        if (Player.Local.CurrentVehicle != null) { Mod.Log("Last supper: not now, the player sits in a vehicle (" + why + ")."); return false; }
        if (GameObject.Find(Building) == null) { Mod.Warn("Last supper: the game has no " + Building + "; no supper."); return false; }
        _on = true;
        _asked = false;
        _began = Time.unscaledTime;
        _lidsTo = 0f;
        _lidSpeed = 1f / 1.1f;
        Fired.Clear();
        TripSounds.Warm("ride", "homeride", "heart", "ringing", "bell", "hiccup", "chime");
        SupperFx.Warm();
        BreadTrip.WarmWindow();
        VanceSounds.Play(VanceSounds.Kind.Gasp, .8f);
        Mod.Log("Last supper: the eyes close (" + why + ").");
        return true;
    }

    private static bool Seat()
    {
        // The menus the player may have open belong to the moment before.
        var states = Il2CppScheduleOne.SceneState.Current.InGame;
        if (states != null) states.PopUntilDefault();
        if (!VanceTripWorld.Put(BarnOffering.Stand, BarnOffering.StandYaw)) return false;
        try { Build(); }
        catch (Exception error)
        {
            Mod.Error("Last supper: the table could not be laid: " + error);
            return false;
        }
        var eye = _table!.TransformPoint(EyeAt);
        if (!VanceScene.Begin(Name, eye, eye + _table.forward, 0f, Array.Empty<VanceScene.Beat>(), 3600f, Wake)) return false;
        if (PlayerSingleton<PlayerInventory>.InstanceExists) PlayerSingleton<PlayerInventory>.Instance.SetEquippingEnabled(false);
        Hud(false);
        TripStage.Scene = true;
        _lookYaw = _lookPitch = 0f;
        return true;
    }

    private static void Hud(bool on)
    {
        if (Singleton<Il2CppScheduleOne.UI.HUD>.InstanceExists) Singleton<Il2CppScheduleOne.UI.HUD>.Instance.canvas.enabled = on;
        else Mod.Warn("Last supper: the game's HUD is missing; it is not switched " + (on ? "on" : "off") + ".");
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Building
    // -------------------------------------------------------------------------------------------------------------------

    private static readonly Vector3 EyeAt = new(0f, 1.24f, -3.05f);

    // In the flight the chair at the head of the table floats up, so the town lies open over the hoods.
    private static Vector3 Eye(float age) =>
        EyeAt + new Vector3(0f, .82f, -.30f) * (Mathf.SmoothStep(0f, 1f, (age - 17f) / 4f) * Mathf.Max(1f - Mathf.SmoothStep(0f, 1f, (age - ToastAt + 5f) / 4f), Mathf.SmoothStep(0f, 1f, (age - HomeAt) / 3f)));

    private static void Build()
    {
        Clear();
        _root = new GameObject("Based_LastSupper").transform;
        _table = new GameObject("Table").transform;
        _table.SetParent(_root, false);
        _yaw = 90f;
        _table.SetPositionAndRotation(Nave, Quaternion.Euler(0f, _yaw, 0f));
        Lay(_table);
        Seats(_table);
        Blossom(_root);
        SupperHomes.Prepare(_root, Sowing);
        Field(_root);
        var moon = new GameObject("Moon");
        moon.transform.SetParent(_root, false);
        moon.transform.rotation = Quaternion.Euler(48f, 30f, 0f);
        _moon = moon.AddComponent<Light>();
        _moon.type = LightType.Directional;
        _moon.shadows = LightShadows.None;
        _moon.intensity = .35f;
        BreadTrip.Dome(_root);
        _sign = new Material(VanceTripKit.Glow("offering-sign", new Color(1f, .30f, .08f), 2.2f, VanceTripKit.Cached("offering-sign", () => BarnOfferingTrip.Pentagram("offering-sign", 512, burnt: false))));
        VanceTripKit.Panel(_root, "Sign", Nave + Vector3.up * .03f, Vector3.up, new Vector2(11f, 11f), _sign);
        _choir = VanceTripKit.Play("choir", _root, null, .25f, true);
        SupperRide.Build(_root, _yaw);
        Mod.Log("Last supper: " + Guests.Count + " guests, " + Petals.Count + " petals, " + Sowing.Count + " steps of rye to sow, Mr. Vance " + (_vance != null) + ".");
    }

    // The table under a white cloth that hangs over its edges in folds, with bread, bottles, cups and candles on it.
    private static void Lay(Transform table)
    {
        var linen = VanceTripKit.Mat("supper-cloth", new Color(.46f, .43f, .38f), .06f);
        var cloth = new GameObject("Cloth");
        cloth.transform.SetParent(table, false);
        cloth.AddComponent<MeshFilter>().sharedMesh = Cloth();
        cloth.AddComponent<MeshRenderer>().sharedMaterial = linen;
        var wood = VanceTripKit.Mat("supper-wood", new Color(.17f, .09f, .05f), .25f);
        VanceTripKit.Box(table, "Top", new Vector3(0f, TableHigh - .045f, 0f), new Vector3(TableWide - .04f, .07f, TableLong - .04f), wood, false);
        foreach (float x in new[] { -.42f, .42f })
            foreach (float z in new[] { -2.4f, 0f, 2.4f }) VanceTripKit.Box(table, "Leg", new Vector3(x, .37f, z), new Vector3(.10f, .74f, .10f), wood, false);
        for (int i = 0; i < 3; i++)
        {
            var at = new Vector3(i == 1 ? .10f : 0f, TableHigh, -1.55f + i * 1.55f);
            VanceTripKit.Model("23_candles", table, at, Quaternion.Euler(0f, i * 100f, 0f), 1f);
            VanceTripKit.Lamp(table, "Candlelight", at + Vector3.up * .62f, new Color(1f, .66f, .34f), 4.6f, 1.5f);
        }
        void Free(GameObject? thing)
        {
            if (thing != null) Loose.Add((thing.transform, thing.transform.localPosition, thing.transform.localRotation, Loose.Count * 1.31f));
        }
        for (int i = 0; i < 5; i++) Free(BreadModels.Put("loaf", table, new Vector3(i % 2 == 0 ? -.16f : .18f, TableHigh, -2.05f + i * 1.02f), Quaternion.Euler(0f, i * 57f, 0f), 1f));
        for (int i = 0; i < 6; i++) Free(BreadModels.Put(i % 2 == 0 ? "beer" : "beer-open", table, new Vector3(i % 2 == 0 ? .22f : -.24f, TableHigh, -1.86f + i * .80f), Quaternion.Euler(0f, i * 80f, 0f), 1f));
        // A dark red runner with a dull gold hem down the middle, and a plate before every guest.
        VanceTripKit.Box(table, "Runner hem", new Vector3(0f, TableHigh + .002f, 0f), new Vector3(.44f, .006f, TableLong - .10f), VanceTripKit.Mat("supper-gold", new Color(.42f, .29f, .10f), .5f), false);
        VanceTripKit.Box(table, "Runner", new Vector3(0f, TableHigh + .004f, 0f), new Vector3(.40f, .008f, TableLong - .06f), VanceTripKit.Mat("supper-runner", new Color(.20f, .022f, .03f), .08f), false);
        for (int i = 0; i < 12; i++)
        {
            var plate = BrewModels.Round(table, "Plate", new Vector3((i % 2 == 0 ? -1f : 1f) * .40f, TableHigh + .010f, -2.02f + i / 2 * .83f), .23f, .014f, VanceTripKit.Mat("supper-plate", new Color(.16f, .15f, .15f), .55f));
            plate.gameObject.SetActive(true);
            var slice = BreadModels.Put("chunk", table, plate.localPosition + Vector3.up * .012f, Quaternion.Euler(0f, i * 71f, 0f), 1f);
            if (slice == null) break;
            Free(slice);
        }
        // The flood of the feast lies between them.
        var foam = VanceTripKit.Mat("beer-head", new Color(.93f, .84f, .66f), .3f);
        for (int i = 0; i < 8; i++)
        {
            var puddle = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(puddle.GetComponent<Collider>());
            puddle.name = "Spilt";
            puddle.transform.SetParent(table, false);
            puddle.transform.localPosition = new Vector3(.30f * Mathf.Sin(i * 2.3f), TableHigh + .009f, -2.2f + i * .62f);
            puddle.transform.localScale = new Vector3(.14f + .05f * (i % 3), .010f, .11f + .04f * (i % 2));
            puddle.GetComponent<MeshRenderer>().sharedMaterial = foam;
        }
    }

    private static Mesh? _cloth;

    private static Mesh Cloth()
    {
        if (_cloth != null) return _cloth;
        // Rings round the table: the middle, the edge, and three steps down the hanging part, whose folds grow downwards.
        const int round = 220;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        float w = TableWide / 2f + .012f, l = TableLong / 2f + .012f, whole = 4f * (w + l);
        (float Down, float Out)[] rings = { (0f, 0f), (.012f, .012f), (.13f, .020f), (.27f, .030f), (.40f, .040f) };
        verts.Add(new Vector3(0f, TableHigh, 0f));
        foreach (var (down, far) in rings)
            for (int i = 0; i <= round; i++)
            {
                float s = i / (float)round * whole, x, z;
                Vector3 side;
                if (s < 2f * l) (x, z, side) = (w, -l + s, Vector3.right);
                else if ((s -= 2f * l) < 2f * w) (x, z, side) = (w - s, l, Vector3.forward);
                else if ((s -= 2f * w) < 2f * l) (x, z, side) = (-w, l - s, Vector3.left);
                else (x, z, side) = (-w + (s - 2f * l), -l, Vector3.back);
                float fold = far * (1f + 1.1f * Mathf.Sin(i / (float)round * Mathf.PI * 2f * 46f) * Mathf.Clamp01(down * 5f));
                verts.Add(new Vector3(x, TableHigh + .002f - down, z) + side * fold);
            }
        int row = round + 1;
        for (int i = 0; i < round; i++)
        {
            tris.AddRange(new[] { 0, 1 + i, 2 + i });
            for (int r = 0; r < rings.Length - 1; r++)
            {
                int a = 1 + r * row + i, b = a + row;
                tris.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                // The cloth has an inner side as well.
                if (r > 0) tris.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b });
            }
        }
        // The winding goes round the table against the clock seen from above; both sides are drawn, the top must look up.
        for (int i = 0; i < tris.Count; i += 3)
        {
            if (tris[i] != 0) continue;
            var normal = Vector3.Cross(verts[tris[i + 1]] - verts[0], verts[tris[i + 2]] - verts[0]);
            if (normal.y < 0f) (tris[i + 1], tris[i + 2]) = (tris[i + 2], tris[i + 1]);
        }
        _cloth = new Mesh { name = "Based_SupperCloth" };
        _cloth.SetVertices(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(verts.ToArray()));
        _cloth.SetTriangles(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(tris.ToArray()), 0);
        _cloth.RecalculateNormals();
        _cloth.RecalculateBounds();
        _cloth.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return _cloth;
    }

    private static void Seats(Transform table)
    {
        // Friends who already had the supper tonight sit nearest to the player and keep their faces.
        var friends = new List<Player>();
        var players = Player.PlayerList;
        for (int i = 0; players != null && i < players.Count; i++)
        {
            var player = players[i];
            if (player == null || player.IsLocalPlayer || player.Avatar == null) continue;
            if (HadTonight(player.PlayerCode ?? "")) friends.Add(player);
        }
        // One guest is made and copied; twelve bakes of a body would hold the picture for a moment.
        var first = Hooded(table, Player.Local!.Avatar, "Guest 0");
        Chair(first);
        for (int i = 0; i < 12; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            Transform t;
            if (i < friends.Count)
            {
                t = Hooded(table, friends[i].Avatar, "Friend " + friends[i].PlayerName);
                Chair(t);
                Mod.Log("Last supper: " + friends[i].PlayerName + " sits at the table.");
            }
            else t = i == 11 || friends.Count >= 12 ? first : Object.Instantiate(first.gameObject, table).transform;
            var guest = new Guest { T = t, Seat = new Vector3(side * .98f, 0f, -2.12f + i / 2 * .83f), Yaw = -side * 90f, Seed = i * 1.7f };
            guest.CupAt = new Vector3(side * .33f, TableHigh + .006f, guest.Seat.z - .16f);
            t.localPosition = guest.Seat;
            t.localRotation = Quaternion.Euler(0f, guest.Yaw, 0f);
            guest.Face = t.Find("Face");
            guest.Hood = t.Find("Hood");
            Eyes(guest);
            guest.Cup = Cup(table, guest.CupAt);
            Guests.Add(guest);
        }
        MotelVanceModel.WithStandingPose(() => _vance = VanceTripFigures.Standing(MotelVance.Native?.Avatar, table, new Vector3(0f, 0f, TableLong / 2f + .62f), 180f, "Vance", 1.12f)?.transform);
        if (_vance == null) Mod.Warn("Last supper: Mr. Vance has no body to copy; the far end of the table stays empty.");
        else VanceTripKit.Lamp(table, "VanceLight", new Vector3(0f, 2.1f, TableLong / 2f - .1f), new Color(1f, .74f, .46f), 3f, 1.8f);
        _vanceCup = Cup(table, new Vector3(.16f, TableHigh, TableLong / 2f - .26f));
        _ownCup = Cup(table, new Vector3(.20f, TableHigh, -TableLong / 2f + .24f));
    }

    // Finds the lids and pupils of a baked face and makes its eyeballs wet and red.
    private static void Eyes(Guest guest)
    {
        if (guest.Face == null) return;
        var balls = new List<Transform>();
        for (int i = 0; i < guest.Face.childCount; i++) if (guest.Face.GetChild(i).name == "Eye") balls.Add(guest.Face.GetChild(i));
        if (balls.Count == 0)
        {
            VanceTripKit.WarnOnce("supper-eyes", "Last supper: a guest's face has no eyeballs; its eyes stay as they were baked.");
            return;
        }
        for (int i = 0; i < guest.Face.childCount; i++)
        {
            var part = guest.Face.GetChild(i);
            if (part.name is not ("Pupil" or "LidTop" or "LidBottom")) continue;
            var ball = balls.OrderBy(b => (b.localPosition - part.localPosition).sqrMagnitude).First();
            guest.Lenses.Add(new Lens { T = part, At = part.localPosition, Turn = part.localRotation, Middle = ball.localPosition, Pupil = part.name == "Pupil", Top = part.name == "LidTop", Left = ball.localPosition.x < 0f });
        }
        foreach (var ball in balls)
        {
            var renderer = ball.GetComponent<MeshRenderer>();
            if (renderer == null || renderer.sharedMaterial == null) continue;
            var wet = new Material(renderer.sharedMaterial) { name = "Based_WetEye" };
            wet.color *= new Color(1f, .78f, .74f);
            wet.SetFloat("_Smoothness", .96f);
            renderer.sharedMaterial = wet;
            Own.Add(wet);
        }
    }

    private static Transform Hooded(Transform table, Il2CppScheduleOne.AvatarFramework.Avatar avatar, string name)
    {
        var robed = VanceTripFigures.Robed(null, table, Vector3.zero, 0f, name, true).transform;
        var face = VanceTripKit.Statue(avatar, robed, "Face", VanceTripKit.Pose.Drunk, faceOnly: true);
        if (face == null)
        {
            VanceTripKit.WarnOnce("supper-face", "Last supper: the player's face could not be copied; the hoods are empty.");
            return robed;
        }
        face.transform.localPosition = new Vector3(0f, 1.465f - .45f, 0f);
        var dark = robed.Find("Dark");
        if (dark != null) dark.gameObject.SetActive(false);
        return robed;
    }

    private static void Chair(Transform guest)
    {
        var wood = VanceTripKit.Mat("supper-wood", new Color(.17f, .09f, .05f), .25f);
        VanceTripKit.Box(guest, "Seat", new Vector3(0f, .41f, .02f), new Vector3(.52f, .07f, .50f), wood, false);
        foreach (float x in new[] { -.23f, .23f })
        {
            VanceTripKit.Box(guest, "Post", new Vector3(x, .74f, -.26f), new Vector3(.06f, 1.48f, .06f), wood, false);
            VanceTripKit.Box(guest, "Leg", new Vector3(x, .19f, .23f), new Vector3(.055f, .38f, .055f), wood, false);
        }
        VanceTripKit.Box(guest, "Back", new Vector3(0f, .92f, -.265f), new Vector3(.42f, .96f, .032f), wood, false);
        VanceTripKit.Box(guest, "Rail", new Vector3(0f, 1.44f, -.26f), new Vector3(.56f, .09f, .075f), wood, false);
    }

    private static Transform Cup(Transform table, Vector3 at)
    {
        var cup = VanceTripKit.Model("24_chalice", table, at, Quaternion.identity, 1f);
        if (cup != null) return cup.transform;
        var stand = new GameObject("Cup").transform;
        stand.SetParent(table, false);
        stand.localPosition = at;
        return stand;
    }

    // A copy of the Barn whose walls and roof turn outwards about their feet, while the real one is not drawn.
    private static void Blossom(Transform root)
    {
        var frame = new GameObject("Blossom").transform;
        frame.SetParent(root, false);
        BarnOfferingTrip.CopyBuilding(frame, null);
        var whole = new Bounds(Nave, Vector3.zero);
        for (int i = 0; i < frame.childCount; i++)
            foreach (var renderer in frame.GetChild(i).GetComponentsInChildren<MeshRenderer>()) whole.Encapsulate(renderer.bounds);
        for (int i = 0; i < frame.childCount; i++)
        {
            var part = frame.GetChild(i);
            var renderers = part.GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length == 0 || part.name == "LowerFloor") continue;
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
            float x = (bounds.center.x - whole.center.x) / whole.extents.x, z = (bounds.center.z - whole.center.z) / whole.extents.z;
            var petal = new Petal { T = part, Late = Mathf.Repeat(i * .37f, 1f) };
            if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) < .30f && !part.name.Contains("Roof")) petal.Falls = true;
            else
            {
                bool along = Mathf.Abs(x) > Mathf.Abs(z);
                var side = along ? new Vector3(Mathf.Sign(x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(z));
                petal.Hinge = new Vector3(whole.center.x, Nave.y, whole.center.z) + Vector3.Scale(side, whole.extents);
                petal.Axis = Vector3.Cross(Vector3.up, side);
                petal.Far = 96f + 34f * Mathf.InverseLerp(Nave.y, whole.max.y, bounds.center.y) + 8f * petal.Late;
            }
            Petals.Add(petal);
        }
        var source = GameObject.Find(Building);
        foreach (var renderer in source.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (!renderer.enabled || renderer.name == "LowerFloor") continue;
            renderer.enabled = false;
            Hidden.Add(renderer);
        }
    }

    private static readonly Dictionary<Transform, (Vector3 At, Quaternion Turn)> Stood = new();

    private static void Bloom(float age)
    {
        foreach (var petal in Petals)
        {
            if (petal.T == null) continue;
            if (!Stood.TryGetValue(petal.T, out var was)) Stood[petal.T] = was = (petal.T.position, petal.T.rotation);
            float t = Mathf.Clamp01((age - OpenAt - petal.Late * .9f) / 4.2f);
            // Behind the table the blossom snaps shut again.
            float shut = petal.Falls ? 0f : Mathf.Clamp01((age - ThudAt + 2.3f) / (2.0f - .5f * petal.Late));
            if (petal.Falls)
            {
                petal.T.position = was.At - Vector3.up * 9f * t * t;
                if (t >= 1f && petal.T.gameObject.activeSelf) petal.T.gameObject.SetActive(false);
                continue;
            }
            // It swings a little past its place, and later the whole blossom breathes.
            float open = t >= 1f ? 1f + .03f * Mathf.Sin((age - OpenAt) * .9f + petal.Late * 6f) : t * t * (3f - 2f * t) * (1f + .12f * Mathf.Sin(t * Mathf.PI));
            var turn = Quaternion.AngleAxis(petal.Far * open * (1f - shut * shut * shut), petal.Axis);
            petal.T.SetPositionAndRotation(petal.Hinge + turn * (was.At - petal.Hinge), turn * was.Turn);
        }
    }

    // Rye all round the Barn, each clump with a flame. It is sown over many frames while the eyes are still shut.
    private static void Field(Transform root)
    {
        var field = new GameObject("Field").transform;
        field.SetParent(root, false);
        var flame = VanceTripKit.Cached("offering-flame", BarnOfferingTrip.FlamePicture);
        for (int i = 0; i < 12; i++)
        {
            var colour = TripStage.Air("rye-fire-" + i, flame, Color.HSVToRGB(i / 12f, .75f, 1f));
            colour.renderQueue = 3020;
            Colours.Add(colour);
        }
        var rng = new System.Random(1971);
        float R(float a, float b) => a + (b - a) * (float)rng.NextDouble();
        void Sow(Vector3 over, float above, float below, float hue, float wide, float high, bool rye)
        {
            float size = R(2.0f, 3.4f), turn = R(0f, 360f), seed = R(0f, 40f);
            Sowing.Enqueue(() =>
            {
                if (!TripStage.Ground(over, above, below, out var at)) return;
                if (rye)
                {
                    var plant = BreadModels.Put("rye-12", field, at, Quaternion.Euler(0f, turn, 0f), size);
                    if (plant != null) BreadTrip.Blacken(plant);
                }
                var fire = TripStage.Quad(field, "Fire", Colours[(int)(Mathf.Repeat(hue, 1f) * 11.99f)]);
                fire.position = at;
                Fires.Add((fire, at, wide, high, seed));
            });
        }
        // Along the foot of the walls, where the Barn stood: the frame the table rises out of.
        const float halfX = 9.6f, halfZ = 7.6f;
        for (int n = 0; n < 64; n++)
        {
            float along = n / 64f * (halfX + halfZ) * 4f;
            var at = along < halfX * 2f ? new Vector3(along - halfX, 0f, -halfZ) : along < halfX * 2f + halfZ * 2f ? new Vector3(halfX, 0f, along - halfX * 2f - halfZ)
                : along < halfX * 4f + halfZ * 2f ? new Vector3(halfX * 3f + halfZ * 2f - along, 0f, halfZ) : new Vector3(-halfX, 0f, halfX * 4f + halfZ * 3f - along);
            Sow(Nave + at, 2f, 5f, n / 16f, R(1.1f, 1.7f), R(1.8f, 3.4f), n % 2 == 0);
        }
        // In the wood round it, tall enough to burn over the firs.
        for (int n = 0; n < 130; n++)
        {
            float angle = n * 2.39996f, far = Mathf.Lerp(16f, 72f, Mathf.Sqrt(n / 130f));
            Sow(Nave + Quaternion.Euler(0f, angle * Mathf.Rad2Deg, 0f) * Vector3.forward * far, 24f, 40f, angle / Mathf.PI + far * .035f, R(4.5f, 7f), R(11f, 19f), false);
        }
        // And in the town below the way of the table, on both rides.
        for (int n = 0; n < 420; n++)
        {
            var under = SupperRide.Place(n < 200 ? Mathf.Lerp(24f, 56f, n / 200f) : Mathf.Lerp(HomeAt + 4f, SupperRide.LandAt - 6f, (n - 200) / 220f)) + Quaternion.Euler(0f, R(0f, 360f), 0f) * Vector3.forward * (46f * Mathf.Sqrt(R(.02f, 1f)));
            // Close to the way home a flame would only be a blur before a property.
            if (SupperRide.Beside(under, 13f) || SupperHomes.Near(under, 22f)) continue;
            Sow(new Vector3(under.x, 24f, under.z), 0f, 40f, n / 23f, R(2.6f, 5f), R(5f, 10f), n % 6 == 0);
        }
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Playing
    // -------------------------------------------------------------------------------------------------------------------

    private static bool At(float second, string key) => Age >= second && Fired.Add(key);

    internal static void Tick()
    {
        TickLids();
        if (_glass != null && Time.unscaledTime > _glassUntil) { Object.Destroy(_glass.gameObject); _glass = null; }
        if (!_on) return;
        float age = Age;
        if (_table == null)
        {
            if (age < 1.25f) return;
            if (Seat()) return;
            Mod.Warn("Last supper: called off.");
            Wake("not begun");
            return;
        }
        for (int i = 0; i < 6 && Sowing.Count > 0; i++)
        {
            try { Sowing.Dequeue()(); }
            catch (Exception error) { VanceTripKit.WarnOnce("supper-sow", "Last supper: a clump of rye was not sown: " + error.Message); }
        }
        if (At(2.6f, "eyes")) (_lidsTo, _lidSpeed) = (.55f, .5f);
        if (At(4.2f, "blink")) (_lidsTo, _lidSpeed) = (0f, 5f);
        if (At(4.6f, "awake")) (_lidsTo, _lidSpeed) = (1f, .9f);
        if (age >= Whole) { VanceScene.End("the fall"); return; }
        Moments(age);
        float falling = Mathf.Clamp01((age - FallAt) / (ThudAt - FallAt));
        SupperRide.Tilt = Tilt(age);
        SupperRide.Move(_table, age, Time.deltaTime);
        SupperRide.Tick(age, Time.deltaTime, falling);
        SupperRide.Sparks(_table, TableHigh);
        SupperHomes.Tick(age, Beats(), Beat(), _table);
        Music(age);
        Float(age);
        Bloom(age);
        Company(age);
        Burn();
        if (_moon != null) (_moon.intensity, _moon.color) = (Mathf.Lerp(.2f, .75f, Mathf.Clamp01((age - OpenAt) / 5f)), Color.HSVToRGB(Mathf.Repeat(age * .03f, 1f), .35f, 1f));
        BreadTrip.TurnDome(PlayerSingleton<PlayerCamera>.Instance.transform.position, age, Mathf.Clamp01((age - OpenAt) / 5f) * .85f);
        if (_sign != null) _sign.SetColor("_EmissionColor", new Color(1f, .30f, .08f) * Mathf.Lerp(0f, 3.2f, Mathf.Clamp01((age - RiseAt) / 4f)) * (.8f + .3f * Mathf.Sin(age * 2.2f)));
        float beat = Beat(), up = Mathf.Clamp01((age - RiseAt) / 6f), falls = Mathf.Clamp01((age - FallAt) / (ThudAt - FallAt)), drunk = Mathf.Clamp01((age - DrinkAt) / 6f) * Mathf.Lerp(1f, .42f, Mathf.Clamp01((age - HomeAt) / 4f));
        TripStage.Show(new TripStage.Picture
        {
            Tint = Color.Lerp(new Color(1.05f, .90f, .70f), Color.HSVToRGB(Mathf.Repeat(age * .02f + .1f, 1f), .22f, 1f) * 1.22f, up),
            Saturation = Mathf.Lerp(0f, 45f, up),
            Split = .2f + .25f * up + .35f * SupperRide.Speed * beat + .4f * drunk,
            Swim = .35f + .5f * up + 1.6f * drunk,
            Ripple = 1f + .4f * drunk,
            Fov = 3f * Mathf.Sin(age * .7f) * up - 5f * beat * up + 17f * SupperRide.Speed + 22f * falls,
            Stretch = 1f + .03f * beat * up,
            Roll = 1.5f * Mathf.Sin(age * .5f) * up + 60f * falls * falls
        });
    }

    // Beats of the music since it began; none while nothing plays.
    private static float Beats() => _ride != null && _ride.isPlaying ? _ride.time / TripSounds.Beat : 0f;

    // How far the table hangs over the edge: a jolt with every gulp, then it slips.
    private static float Tilt(float age)
    {
        if (age < GulpFrom || age > HomeAt + 3f) return 0f;
        float tilt = 0f;
        for (int i = 0; i < Gulps; i++)
        {
            float since = age - GulpFrom - i * GulpEvery;
            if (since > 0f) tilt += 4.6f * (1f - Mathf.Exp(-since * 9f) * Mathf.Cos(since * 14f));
        }
        float slip = Mathf.Clamp01((age - GulpFrom - Gulps * GulpEvery) / (HomeAt - GulpFrom - Gulps * GulpEvery));
        return (tilt + 12f * slip * slip) * (1f - Mathf.SmoothStep(0f, 1f, (age - HomeAt - .4f) / 2f));
    }

    private static float Beat()
    {
        float beats = Beats();
        if (beats <= 0f) return 0f;
        return Mathf.Exp(-(beats - Mathf.Floor(beats)) * 4f) * ((int)beats % 2 == 0 ? 1f : .7f);
    }

    // A voice at the table comes from the one it belongs to.
    private static void Voice(int guest, string clip, float volume, float pitch)
    {
        if (guest >= Guests.Count || Guests[guest].T == null) return;
        var source = VanceTripKit.Play(clip, Guests[guest].T, Vector3.up * 1.2f, volume, false);
        if (source == null) return;
        source.pitch = pitch;
        source.dopplerLevel = 0f;
    }

    private static readonly string[] Screams =
    {
        "Crackhead Scared 2", "Crackhead Surprised 2", "Crackhead Scared 3", "Crackhead VeryHurt 1", "Crackhead Scared 2", "Crackhead Surprised 1",
        "Crackhead Scared 4", "Crackhead VeryHurt 3", "Crackhead Surprised 4", "Crackhead VeryHurt 2", "Crackhead Surprised 3", "Crackhead Alert 2"
    };

    // Everybody shouts, each a moment later than the one before and each in another pitch.
    private static void Scream(float volume, float over)
    {
        for (int i = 0; i < Guests.Count; i++)
        {
            int who = i;
            VanceJuice.After(over * Mathf.Repeat(i * .37f, 1f), "a scream at the table", () => { if (_on) Voice(who, Screams[who % Screams.Length], volume, .82f + .035f * (who * 5 % 12)); });
        }
    }

    // What stands on the table jumps and rings.
    private static void Rattle(float volume)
    {
        for (int i = 0; i < 4; i++)
            VanceJuice.After(i * .06f, "the cups rattle", () => VanceJuice.Sound(null, volume, "Glass_Bottle_Impact_Hit_And_Bounce_02", "Glass_Bottle_Impact_Hit_And_Bounce_03", "Glass_Bottle_Impact_Hit_And_Bounce_04"));
    }

    private static void Moments(float age)
    {
        string vance = Text.T(VanceTrips.SpeakerVance);
        float move = TripStage.Motion;
        if (At(6.8f, "look"))
        {
            VanceJuice.Sound(null, .8f, "horror tremolo");
            VanceJuice.Shake(.25f);
        }
        if (At(8f, "seat")) VanceTripUi.Say(vance, Text.T(LineSeat), 4f);
        if (At(OpenAt, "open"))
        {
            // The Barn bursts: the blow, then beam after beam, each from where it breaks.
            SupperFx.Play("blow", null, .9f, 1.1f);
            VanceJuice.Shake(.9f);
            VanceJuice.Punch(9f * move);
            for (int i = 0; i < Petals.Count; i += 2)
            {
                var petal = Petals[i];
                float when = petal.Late * .9f + .1f;
                int n = i;
                VanceJuice.After(when, "a beam breaks", () =>
                {
                    if (!_on) return;
                    var from = petal.Falls ? Nave + Vector3.up * 5f : petal.Hinge + Vector3.up * 2.5f;
                    SupperFx.Play("snap", from, .85f, .72f + .06f * (n % 7), 40f);
                    VanceJuice.Burst(VanceJuice.Dirt.Dust, from, 2.2f, 3f);
                    VanceJuice.Kick(.8f * move, 0f, (n % 4 == 0 ? 1f : -1f) * move);
                });
            }
            // The wave of the blow carries dust and splinters past the player.
            VanceJuice.After(.25f, "splinters fly past", () => VanceJuice.Spray(_table!.TransformPoint(new Vector3(0f, 1.5f, 2.5f)), -_table.forward * 9f, 4.5f, 46, .05f, VanceTripKit.Mat("supper-wood", new Color(.17f, .09f, .05f), .25f), Nave.y, 2.5f));
        }
        if (At(SupperRide.Start - 2.45f, "tension")) SupperFx.Play("tension", null, .8f, 1f);
        if (At(RiseAt, "rise"))
        {
            SupperFx.Play("blow", null, 1f, .9f);
            VanceJuice.Shake(1f);
            VanceJuice.Punch(14f * move);
            VanceJuice.Kick(-5f * move);
            VanceJuice.Edge(new Color(1f, .74f, .26f), .5f, .8f);
            VanceJuice.Burst(VanceJuice.Dirt.Dust, Nave + Vector3.up * .4f, 5f, 4f);
            Rattle(.55f);
            Scream(.55f, .5f);
        }
        if (At(SupperRide.DiveAt - .15f, "dive"))
        {
            Scream(.8f, .9f);
            Rattle(.4f);
            VanceJuice.Punch(8f * move);
        }
        if (At(SupperRide.DiveAt + 3.3f, "pull out"))
        {
            // At the foot of the dive everything is heavy at once.
            SupperFx.Play("land", null, .7f, 1.2f);
            VanceJuice.Shake(.7f);
            VanceJuice.Kick(4f * move);
            Rattle(.6f);
        }
        if (At(SupperRide.BridgeAt - .5f, "bridge"))
        {
            Scream(.6f, .3f);
            VanceJuice.After(.45f, "the bridge rushes over the heads", () =>
            {
                if (!_on) return;
                SupperFx.Play("whoosh", null, 1f, .7f);
                VanceJuice.Shake(.35f);
                VanceJuice.Kick(3f * TripStage.Motion);
            });
        }
        if (At(SupperRide.LoopFrom - .2f, "loop")) Scream(.7f, 1.4f);
        if (At(SupperRide.LoopTo, "loop done"))
        {
            SupperFx.Play("land", null, .8f, 1f);
            VanceJuice.Shake(.6f);
            VanceJuice.Punch(-7f * move);
            VanceJuice.Edge(new Color(1f, .4f, .8f), .45f, .7f);
            Rattle(.6f);
        }
        if (At(SupperRide.GloryAt, "over the clouds"))
        {
            VanceJuice.Punch(12f * move);
            VanceJuice.Edge(new Color(1f, .92f, .7f), .8f, 1.6f);
            TripSounds.Play("bell", _root!, null, .5f, false, .5f);
        }
        // Everything stops. Only the player's own heart is left.
        if (At(SupperRide.StopAt, "stop"))
        {
            VanceJuice.Shake(.5f);
            VanceJuice.Kick(5f * move);
            VanceJuice.Punch(-9f * move);
            SupperFx.Play("land", null, .8f, .6f);
            Rattle(.35f);
            _heart = TripSounds.Play("heart", _root, null, .95f, true, .62f);
        }
        if (At(ToastAt, "toast")) VanceTripUi.Say(vance, Text.T(LineToast), 3.4f);
        if (At(AllAt, "all"))
        {
            if (_heart != null) Object.Destroy(_heart.gameObject);
            VanceTripUi.Say("", Text.T(LineAll), 2.2f);
            for (int i = 0; i < Guests.Count; i++) Voice(i, i % 2 == 0 ? "mumble" : "Crackhead Greeting " + (1 + i / 2 % 4), .85f, .8f + .04f * (i * 5 % 12));
            SupperFx.Play("clank", null, 1f, 1f);
            VanceJuice.Shake(.45f);
            VanceJuice.Punch(-8f * move);
            VanceJuice.Edge(new Color(1f, .74f, .26f), .7f, 1f);
            for (int i = 0; i < Guests.Count; i++)
                if (Guests[i].Cup != null) VanceJuice.Splash(Guests[i].Cup!.position + Vector3.up * .16f, Vector3.up * 2.2f, .7f, 5, .022f, BrewModels.Foam, Rest.y - 1f, 1.6f);
        }
        for (int i = 0; i < Gulps; i++)
            if (At(GulpFrom + i * GulpEvery, "gulp " + i))
            {
                VanceJuice.Sound(null, .95f, VanceSounds.Kind.Gulp, 1f - i * .08f);
                SupperFx.Play("creak", null, .5f + .1f * i, 1f - .06f * i);
                Rattle(.18f + .07f * i);
                VanceJuice.Shake(.12f + .06f * i);
                VanceJuice.Kick(1.5f * move, 0f, (i % 2 == 0 ? 1.4f : -1.4f) * move);
                VanceJuice.Punch(-3f * move);
                VanceJuice.Edge(Color.HSVToRGB(Mathf.Repeat(i * .23f, 1f), .8f, 1f), .4f, .9f);
            }
        if (At(HomeAt - 1.1f, "hiccup")) for (int i = 0; i < 4; i++) { int who = i * 3; VanceJuice.After(i * .17f, "a hiccup goes round", () => { if (_on && who < Guests.Count) TripSounds.Play("hiccup", Guests[who].T, Vector3.up * 1.2f, .8f, false, .8f + who * .05f); }); }
        if (At(HomeAt - .75f, "slips"))
        {
            SupperFx.Play("creak", null, 1f, .62f);
            VanceJuice.Sound(null, .9f, VanceSounds.Kind.Gasp, .8f);
        }
        if (At(HomeAt, "over the edge"))
        {
            SupperFx.Play("land", null, .8f, .8f);
            Scream(.9f, .8f);
            Rattle(.6f);
            VanceJuice.Shake(.8f);
            VanceJuice.Punch(15f * move);
            VanceJuice.Edge(new Color(1f, .45f, .8f), .6f, 1f);
        }
        if (At(SupperRide.RollFrom, "roll")) Scream(.7f, .9f);
        if (At(SupperRide.LastDiveAt, "last dive"))
        {
            SupperFx.Play("fall", null, .7f, 1f);
            Scream(.9f, 1.2f);
            VanceJuice.Punch(12f * move);
        }
        if (At(ThudAt - .32f, "the roof shuts"))
        {
            SupperFx.Play("land", null, 1f, .75f);
            VanceJuice.Shake(.6f);
        }
        if (!At(ThudAt, "thud")) return;
        _lids = 0f;
        _lidsTo = 0f;
        SupperFx.Play("blow", null, 1f, .8f);
        TripSounds.Play("ringing", null, null, .16f, false);
    }

    // One piece at a time: the choir until the start, the ride until the stop, nothing over the clouds, and from the edge of the
    // clouds to the Barn the ride home. Each piece runs on its own clock, which is the flight's.
    private static void Music(float age)
    {
        var (piece, from, to) = age < SupperRide.StopAt ? ("ride", RiseAt, SupperRide.StopAt) : ("homeride", HomeAt, ThudAt);
        if (_ride != null && _piece != piece) { Object.Destroy(_ride.gameObject); _ride = null; }
        if (_ride == null && age >= from && age < to - .1f)
        {
            _piece = piece;
            _ride = TripSounds.Play(piece, _root, null, .95f, false);
            if (_ride != null) _ride.time = Mathf.Min(age - from, _ride.clip.length - .2f);
        }
        // A long frame or a jump would pull the picture off the beat.
        if (_ride != null && _ride.isPlaying && Mathf.Abs(_ride.time - (age - from)) > .12f && age - from >= 0f && age - from < _ride.clip.length - .2f) _ride.time = age - from;
        if (_choir != null) Runtime.GameSound.Drive(_choir, Mathf.Lerp(.22f, .5f, Mathf.Clamp01((age - OpenAt) / 2f)) * (1f - Mathf.Clamp01((age - RiseAt + .3f) / .3f)));
        HushGame();
    }

    // The game's own music would play into the ride: its tracks rest until the player wakes.
    private static readonly List<Il2CppScheduleOne.Audio.MusicTrack> Resting = new();
    private static float _nextHush;

    private static void HushGame()
    {
        if (Time.unscaledTime < _nextHush || !Singleton<Il2CppScheduleOne.Audio.MusicManager>.InstanceExists) return;
        _nextHush = Time.unscaledTime + .5f;
        foreach (var track in Singleton<Il2CppScheduleOne.Audio.MusicManager>.Instance.GetComponentsInChildren<Il2CppScheduleOne.Audio.MusicTrack>(true))
        {
            if (!track.Enabled && !track.IsPlaying) continue;
            if (track.Enabled) Resting.Add(track);
            track.Disable();
            track.Stop();
            Mod.Log("Last supper: the game's music '" + track.TrackName + "' rests.");
        }
    }

    private static void LetGamePlay()
    {
        foreach (var track in Resting) if (track != null) track.Enable();
        Resting.Clear();
        _nextHush = 0f;
    }

    private static void Float(float age)
    {
        float light = SupperRide.Light;
        foreach (var (t, at, turn, seed) in Loose)
        {
            if (t == null) continue;
            var drift = new Vector3(.10f * Mathf.Sin(age * .9f + seed * 3f), .28f + .16f * Mathf.Sin(age * 1.3f + seed * 2f), .12f * Mathf.Cos(age * .8f + seed));
            t.localPosition = at + drift * light;
            t.localRotation = Quaternion.Slerp(turn, turn * Quaternion.Euler(age * 40f + seed * 90f, age * 55f, seed * 70f), light);
        }
    }

    private static void Company(float age)
    {
        float beat = Beat(), turned = Mathf.SmoothStep(0f, 1f, (age - 6.4f) / .45f), sway = Mathf.Clamp01((age - RiseAt - 4f) / 6f);
        float over = 1f - Mathf.SmoothStep(0f, 1f, (age - HomeAt + .5f) / .6f), lift = Mathf.SmoothStep(0f, 1f, (age - AllAt + .4f) / 1.4f) * over, sip = Mathf.SmoothStep(0f, 1f, (age - DrinkAt) / .9f) * over;
        // They rock from side to side over eight beats.
        float swing = Mathf.Sin(Beats() / 8f * Mathf.PI * 2f), jump = Beat() * SupperRide.Speed;
        // In the turns and dives their bodies want to go straight on.
        float thrown = Mathf.Clamp(SupperRide.Bank * .45f, -20f, 20f), pressed = Mathf.Clamp(-SupperRide.Pitch * .4f, -16f, 14f);
        // Where the player's eyes are, seen from the table: the chair rises in the flight.
        var eye = _table!.InverseTransformPoint(PlayerSingleton<PlayerCamera>.Instance.transform.position);
        foreach (var guest in Guests)
        {
            if (guest.T == null) continue;
            // Nobody sits still: each body goes round slowly on its own, and all of them sway to the song.
            float round = age * (.55f + .13f * Mathf.Sin(guest.Seed * 3f)) + guest.Seed;
            guest.T.localRotation = Quaternion.Euler(Mathf.Lerp(13f, 4.5f * Mathf.Sin(round), turned) - 9f * sip, guest.Yaw, 4f * Mathf.Cos(round) * turned + 7f * swing * sway * (guest.Yaw > 0f ? 1f : -1f))
                * Quaternion.Inverse(Quaternion.Euler(0f, guest.Yaw, 0f)) * Quaternion.Euler(pressed, 0f, thrown) * Quaternion.Euler(0f, guest.Yaw, 0f);
            guest.T.localPosition = guest.Seat + Vector3.up * (.05f * jump + .16f * SupperRide.Light * (.6f + .4f * Mathf.Sin(age * 1.7f + guest.Seed)));
            var look = Gaze(guest, eye, age, turned, sip);
            if (guest.Face != null) guest.Face.localRotation = look;
            if (guest.Hood != null) guest.Hood.localRotation = look;
            if (guest.Cup == null) continue;
            var mouth = guest.Seat + Quaternion.Euler(0f, guest.Yaw, 0f) * new Vector3(0f, 1.06f, .27f);
            var high = guest.CupAt + new Vector3(0f, .42f + .02f * Mathf.Sin(age * 3f + guest.Seed), 0f);
            float light = SupperRide.Light * (1f - lift);
            guest.Cup.localPosition = Vector3.Lerp(Vector3.Lerp(guest.CupAt, high, lift), mouth, sip) + Vector3.up * light * (.32f + .12f * Mathf.Sin(age * 1.4f + guest.Seed));
            guest.Cup.localRotation = Quaternion.Euler(0f, guest.Yaw, 0f) * Quaternion.Euler(-62f * sip + 24f * light * Mathf.Sin(age * 1.1f + guest.Seed), 0f, 22f * light * Mathf.Cos(age * .9f + guest.Seed));
        }
        if (_vance != null)
        {
            // He is one piece, so his whole body leans until his eyes meet the player's.
            var to = eye - (_vance.localPosition + Vector3.up * 1.95f);
            float late = Mathf.Clamp01(Time.deltaTime * 1.8f);
            _vance.localPosition = new Vector3(0f, .20f * SupperRide.Light + .05f * jump, TableLong / 2f + .62f);
            _vanceYaw = Mathf.LerpAngle(_vanceYaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, late);
            _vancePitch = Mathf.Lerp(_vancePitch, Mathf.Clamp(-Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg, -10f, 12f), late);
            _vance.localRotation = Quaternion.Euler(_vancePitch + 1.6f * Mathf.Sin(age * .57f) - 8f * sip, _vanceYaw, 3.4f * Mathf.Sin(age * .74f) + 1.5f * beat * sway);
        }
        if (_vanceCup != null)
        {
            var on = new Vector3(.16f, TableHigh, TableLong / 2f - .26f);
            float first = Mathf.SmoothStep(0f, 1f, (age - ToastAt + .8f) / 1.2f) * over;
            _vanceCup.localPosition = Vector3.Lerp(Vector3.Lerp(on, new Vector3(.22f, 1.62f, TableLong / 2f + .12f), first), new Vector3(0f, 1.80f, TableLong / 2f + .36f), sip);
            _vanceCup.localRotation = Quaternion.Euler(62f * sip, 0f, 0f);
        }
        if (_ownCup != null)
        {
            var on = new Vector3(.20f, TableHigh, -TableLong / 2f + .24f);
            _ownCup.localPosition = Vector3.Lerp(Vector3.Lerp(on, new Vector3(.13f, 1.02f, EyeAt.z + .52f), lift), new Vector3(0f, 1.10f, EyeAt.z + .20f), sip);
            _ownCup.localRotation = Quaternion.Euler(-58f * sip, 0f, 0f);
        }
    }

    // The head turns to the player's eyes, up and down as well. It comes late and lolls; the pupils make up for both, so the
    // eyes hold the player all the time. The lids hang, each pair at its own height, and fall shut slowly.
    private static Quaternion Gaze(Guest guest, Vector3 eye, float age, float turned, float sip)
    {
        const float headHigh = 1.24f;
        var body = guest.T.localRotation;
        var to = Quaternion.Inverse(body) * (eye - (guest.Seat + body * new Vector3(0f, headHigh, 0f)));
        float own = Mathf.Repeat(guest.Seed * .37f, 1f), awake = turned * (1f - sip);
        float yaw = Mathf.Clamp(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, -105f, 105f) * awake;
        float pitch = Mathf.Lerp(Mathf.Lerp(14f, -8f, sip), Mathf.Clamp(-Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg, -52f, 40f), awake);
        // At first all heads turn at once; from then on everyone is slow.
        float late = Mathf.Clamp01(Time.deltaTime * (age < 7.2f || sip > 0f ? 22f : Mathf.Lerp(1.1f, 3.2f, own)));
        guest.HeadYaw = Mathf.Lerp(guest.HeadYaw, yaw, late);
        guest.HeadPitch = Mathf.Lerp(guest.HeadPitch, pitch, late);
        float t = age * (.42f + .2f * own) + guest.Seed * 5f;
        var look = Quaternion.Euler(guest.HeadPitch + 5f * Mathf.Sin(t * 1.3f) * awake, guest.HeadYaw + 5f * Mathf.Sin(t * .8f) * awake, (9f * Mathf.Sin(t) + 5f * (own - .5f)) * awake);
        var straight = Quaternion.Inverse(look) * to;
        float side = Mathf.Clamp(Mathf.Atan2(straight.x, straight.z) * Mathf.Rad2Deg, -28f, 28f) * awake;
        float high = Mathf.Clamp(-Mathf.Atan2(straight.y, new Vector2(straight.x, straight.z).magnitude) * Mathf.Rad2Deg, -20f, 20f) * awake;
        // A blink of the drugged: down in a third of a second, a rest, and up again.
        float every = 3.4f + 3f * own, blink = Mathf.Repeat(age + guest.Seed * 2.3f, every);
        float shut = Mathf.SmoothStep(0f, 1f, blink / .32f) * (1f - Mathf.SmoothStep(0f, 1f, (blink - .50f) / .45f));
        foreach (var lens in guest.Lenses)
        {
            if (lens.T == null) continue;
            float hangs = Mathf.Clamp01(.34f + .20f * own + (lens.Left ? .10f : -.04f) * Mathf.Sin(guest.Seed * 4f) + .06f * Mathf.Sin(t * 1.7f));
            var by = lens.Pupil ? Quaternion.Euler(high, side, 0f)
                : lens.Top ? Quaternion.Euler(45f * Mathf.Lerp(hangs, 1f, shut), 0f, 0f) : Quaternion.Euler(-36f * Mathf.Lerp(.22f, 1f, shut), 0f, 0f);
            lens.T.localPosition = lens.Middle + by * (lens.At - lens.Middle);
            lens.T.localRotation = by * lens.Turn;
        }
        return look;
    }

    private static void Burn()
    {
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform.position;
        for (int i = 0; i < Colours.Count; i++) Colours[i].color = Color.HSVToRGB(Mathf.Repeat(i / 12f - Time.unscaledTime * .11f, 1f), .62f, 1f) with { a = .95f };
        foreach (var (fire, foot, wide, high, seed) in Fires)
        {
            if (fire == null) continue;
            // Far ones are not worth their frame.
            bool near = (foot - eye).sqrMagnitude < 130f * 130f;
            if (fire.gameObject.activeSelf != near) fire.gameObject.SetActive(near);
            if (!near) continue;
            float tall = high * (.70f + .6f * Mathf.PerlinNoise(Time.unscaledTime * 2.6f, seed));
            var away = foot - eye;
            fire.rotation = Quaternion.LookRotation(away.sqrMagnitude > .01f ? new Vector3(away.x, Mathf.Clamp(away.y, -away.magnitude * .82f, 0f), away.z) : Vector3.forward);
            // The picture's middle is the quad's: half of it up, so the flame stands on the ground.
            fire.position = foot + fire.up * tall * .48f;
            fire.localScale = new Vector3(1.5f * wide * (.8f + .4f * Mathf.PerlinNoise(Time.unscaledTime * 2.1f, seed + 9f)), tall, 1f);
        }
    }

    // The camera sits at the head of the table; the mouse turns the head. When the table strikes the Barn's floor, it is thrown out of the chair onto the circle.
    internal static void LateTick()
    {
        if (!_on || _table == null || !VanceScene.Active || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        var settings = Singleton<Settings>.InstanceExists ? Singleton<Settings>.Instance : null;
        float speed = settings != null ? settings.LookSensitivity : 1f, flip = settings != null && settings.InvertMouse ? -1f : 1f;
        _lookYaw = Mathf.Clamp(_lookYaw + GameInput.MouseDelta.x * speed, -125f, 125f);
        _lookPitch = Mathf.Clamp(_lookPitch - GameInput.MouseDelta.y * speed * flip, -65f, 62f);
        var camera = PlayerSingleton<PlayerCamera>.Instance.transform;
        float age = Age, fall = Mathf.Clamp01((age - FallAt) / (ThudAt - FallAt)), dive = Mathf.SmoothStep(0f, 1f, fall * 3f);
        var seat = _table.TransformPoint(Eye(age));
        var turn = _table.rotation * Quaternion.Euler(6f + _lookPitch, _lookYaw, 0f);
        if (fall > 0f)
        {
            // Over the table and down onto the circle.
            var end = Nave + Vector3.up * .7f;
            var over = Vector3.Lerp(seat, new Vector3(end.x, seat.y, end.z), dive);
            seat = new Vector3(over.x, Mathf.Lerp(seat.y, end.y, fall * fall) + 2.2f * Mathf.Sin(fall * Mathf.PI), over.z);
            turn = Quaternion.Slerp(turn, Quaternion.Euler(84f, _table.eulerAngles.y, 0f), dive);
        }
        camera.SetPositionAndRotation(seat, turn);
        SupperRide.Follow(camera);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Waking
    // -------------------------------------------------------------------------------------------------------------------

    private static float _glassUntil;

    private static void Wake(string why)
    {
        if (!_on) return;
        _on = false;
        LetGamePlay();
        Mod.Log("Last supper: over (" + why + ") at " + Age.ToString("0.0") + " s.");
        bool played = _table != null;
        Clear();
        Hud(true);
        if (PlayerSingleton<PlayerInventory>.InstanceExists) PlayerSingleton<PlayerInventory>.Instance.SetEquippingEnabled(true);
        _lids = 0f;
        (_lidsTo, _lidSpeed) = (1f, .45f);
        // What was in the blood has been drunk up.
        if (Player.Local != null && Player.Local.ConsumedProduct != null) Player.Local.ClearProduct();
        if (!played) return;
        var ahead = Quaternion.Euler(0f, BarnOffering.StandYaw, 0f) * Vector3.forward;
        var glass = VanceTripKit.Model("24_chalice", null!, BarnOffering.Stand + ahead * .75f + Vector3.up * .05f, Quaternion.Euler(0f, 40f, 90f), 1f);
        if (glass != null)
        {
            _glass = glass.transform;
            _glassUntil = Time.unscaledTime + 90f;
        }
        if (_asked) return;
        _asked = true;
        VanceStory.Request(Request, 0, (ok, reason) =>
        {
            if (ok) Mod.Log("Last supper: recorded (" + reason + ").");
            else Mod.Error("Last supper: the host did not record the night: " + reason + ".");
        });
    }

    private static void TickLids()
    {
        if (!_on && _lids >= 1f) return;
        _lids = Mathf.MoveTowards(_lids, _lidsTo, Time.unscaledDeltaTime * _lidSpeed);
        Veil.SetEyelids(Mathf.SmoothStep(0f, 1f, _lids));
        if (!_on && _lids >= 1f) Veil.ReleaseEyelids();
    }

    private static void Clear()
    {
        foreach (var renderer in Hidden) if (renderer != null) renderer.enabled = true;
        Hidden.Clear();
        Guests.Clear();
        Petals.Clear();
        Fires.Clear();
        Colours.Clear();
        foreach (var own in Own) if (own != null) Object.Destroy(own);
        Own.Clear();
        (_vanceYaw, _vancePitch) = (180f, 0f);
        Sowing.Clear();
        Stood.Clear();
        if (_root != null) Object.Destroy(_root.gameObject);
        _root = _table = _vance = _vanceCup = _ownCup = null;
        _moon = null;
        _sign = null;
        _choir = _ride = _heart = null;
        _piece = "";
        SupperHomes.Clear();
        Loose.Clear();
        SupperRide.Clear();
        TripStage.Scene = false;
        BreadTrip.CloseDome();
    }

    internal static void Reset()
    {
        if (_on)
        {
            Mod.Warn("Last supper: the scene changed while it ran; it is dropped.");
            Hud(true);
            Veil.ReleaseEyelids();
        }
        _on = false;
        Resting.Clear();
        _lids = _lidsTo = 1f;
        if (_glass != null) Object.Destroy(_glass.gameObject);
        _glass = null;
        Clear();
    }

    /// <summary>Debug: puts the supper at a second; the moments before it are skipped.</summary>
    internal static void Jump(float second, float yaw = 0f, float pitch = 0f)
    {
        if (!_on) Begin("debug", force: true);
        (_lookYaw, _lookPitch) = (yaw, pitch);
        _began = Time.unscaledTime - second;
        if (_table == null) return;
        foreach (var (at, key) in new[] { (2.6f, "eyes"), (4.2f, "blink"), (4.6f, "awake"), (6.8f, "look"), (8f, "seat"), (OpenAt, "open"), (SupperRide.Start - 2.45f, "tension"), (RiseAt, "rise"), (SupperRide.DiveAt - .15f, "dive"), (SupperRide.DiveAt + 3.3f, "pull out"), (SupperRide.BridgeAt - .5f, "bridge"), (SupperRide.LoopFrom - .2f, "loop"),
            (SupperRide.LoopTo, "loop done"), (SupperRide.GloryAt, "over the clouds"), (SupperRide.StopAt, "stop"), (ToastAt, "toast"), (AllAt, "all"), (HomeAt - 1.1f, "hiccup"), (HomeAt - .75f, "slips"), (HomeAt, "over the edge"), (SupperRide.RollFrom, "roll"), (SupperRide.LastDiveAt, "last dive") }) if (second > at) Fired.Add(key);
        for (int i = 0; i < Gulps; i++) if (second > GulpFrom + i * GulpEvery) Fired.Add("gulp " + i);
        if (second > 5f) (_lids, _lidsTo) = (1f, 1f);
        SupperRide.Settle(second);
        Mod.Log("Last supper: at second " + second.ToString("0") + ".");
    }

    internal static string Describe() => "last supper: " + (_on ? "second " + Age.ToString("0") : "off") + ", table " + (_table != null ? _table.position.ToString("F1") : "none") + ", guests " + Guests.Count + ", petals " + Petals.Count
        + ", " + SupperHomes.Describe() + ", fires " + Fires.Count + ", hidden " + Hidden.Count + ", tonight " + HadTonight(VanceStory.LocalPlayer) + ", yeast " + Mod.Engine.GetFact(Beer.YeastFact).Value;
}
