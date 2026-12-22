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
// church window, round the Barn the rye burns in every colour, Mr. Vance raises his cup, everybody drinks, and the player
// falls through the table back into the Barn and wakes on the burnt circle.
//
// It plays in the real town, seen from another place: the player's body waits on the circle and only the camera travels.
// Once per night and player; the host keeps the night (barn.supper.<player>), so a friend who had the supper tonight sits
// at the table with an own face.
internal static class LastSupper
{
    internal const string LineSeat = "Bread and cup in one night. Sit up straight, Landlord.", LineToast = "To the landlord.", LineAll = "To the landlord!";
    internal const string LineYeast = "You drank with us. In your cellar stands my yeast of 1971. Feed it rye. It gives twelve where yours gave eight.";
    private const string Request = "barn-supper", Name = "last supper", Building = "@Properties/Barn/BarnBuilding";
    private const float OpenAt = 11.5f, RiseAt = 14f, ToastAt = 65f, DrinkAt = 69.5f, FallAt = 75f, ThudAt = 78.6f, Whole = 79.2f;
    private const float TableHigh = .80f, TableLong = 5.2f, TableWide = 1.10f;

    // The middle of the nave, where the table stands and over which it comes back.
    private static readonly Vector3 Nave = new(191.95f, .1f, -11f);

    // Where the table is at a second. Between two of them it goes in a smooth bow.
    private static readonly (float At, Vector3 Place)[] Way =
    {
        (0f, Nave), (RiseAt, Nave), (18f, new(191.95f, 7f, -11f)), (22f, new(191.95f, 21f, -11f)), (27f, new(172f, 30f, 6f)), (32f, new(128f, 38f, 34f)), (37f, new(74f, 40f, 58f)),
        (42f, new(14f, 40f, 48f)), (46f, new(-26f, 42f, 8f)), (50f, new(6f, 42f, -40f)), (54f, new(62f, 40f, -56f)), (59f, new(128f, 36f, -40f)), (64f, new(182f, 31f, -14f)), (68f, new(191.95f, 30f, -11f)), (200f, new(191.95f, 30f, -11f))
    };

    private sealed class Guest
    {
        internal Transform T = null!;
        internal Transform? Face, Hood, Cup;
        internal Vector3 Seat, CupAt;
        internal float Yaw, Seed;
    }

    private sealed class Petal
    {
        internal Transform T = null!;
        internal Vector3 Hinge, Axis;
        internal float Far, Late;
        internal bool Falls;
    }

    private static bool _on, _asked;
    private static float _began, _lids = 1f, _lidsTo = 1f, _lidSpeed = 1f, _yaw, _bank, _lookYaw, _lookPitch;
    private static Transform? _root, _table, _vance, _vanceCup, _ownCup, _glass;
    private static Light? _moon;
    private static Material? _sign;
    private static AudioSource? _song, _choir;
    private static readonly List<Guest> Guests = new();
    private static readonly List<Petal> Petals = new();
    private static readonly List<MeshRenderer> Hidden = new();
    private static readonly List<(Transform T, Vector3 Foot, float Wide, float High, float Seed)> Fires = new();
    private static readonly List<Material> Colours = new();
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
            if (!BarnOffering.Held || Mod.Engine.GetFact(Beer.YeastFact).Value > 0) return (true, "supper");
            if (!VanceStory.HostSet(Beer.YeastFact, 1, "the yeast of 1971")) return (false, "yeast-not-saved");
            MotelVance.SendText(LineYeast, "the yeast of 1971");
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
        TripSounds.Warm("song", "ringing", "bell");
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
        EyeAt + new Vector3(0f, .82f, -.30f) * (Mathf.SmoothStep(0f, 1f, (age - 17f) / 4f) * (1f - Mathf.SmoothStep(0f, 1f, (age - ToastAt + 5f) / 4f)));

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
        _song = TripSounds.Play("song", _root, null, 0f, true);
        _choir = VanceTripKit.Play("choir", _root, null, .25f, true);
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
        for (int i = 0; i < 5; i++) BreadModels.Put("loaf", table, new Vector3(i % 2 == 0 ? -.16f : .18f, TableHigh, -2.05f + i * 1.02f), Quaternion.Euler(0f, i * 57f, 0f), 1f);
        for (int i = 0; i < 6; i++) BreadModels.Put(i % 2 == 0 ? "beer" : "beer-open", table, new Vector3(i % 2 == 0 ? .22f : -.24f, TableHigh, -1.86f + i * .80f), Quaternion.Euler(0f, i * 80f, 0f), 1f);
        // A dark red runner with a dull gold hem down the middle, and a plate before every guest.
        VanceTripKit.Box(table, "Runner hem", new Vector3(0f, TableHigh + .002f, 0f), new Vector3(.44f, .006f, TableLong - .10f), VanceTripKit.Mat("supper-gold", new Color(.42f, .29f, .10f), .5f), false);
        VanceTripKit.Box(table, "Runner", new Vector3(0f, TableHigh + .004f, 0f), new Vector3(.40f, .008f, TableLong - .06f), VanceTripKit.Mat("supper-runner", new Color(.20f, .022f, .03f), .08f), false);
        for (int i = 0; i < 12; i++)
        {
            var plate = BrewModels.Round(table, "Plate", new Vector3((i % 2 == 0 ? -1f : 1f) * .40f, TableHigh + .010f, -2.02f + i / 2 * .83f), .23f, .014f, VanceTripKit.Mat("supper-plate", new Color(.16f, .15f, .15f), .55f));
            plate.gameObject.SetActive(true);
            var slice = BreadModels.Put("chunk", table, plate.localPosition + Vector3.up * .012f, Quaternion.Euler(0f, i * 71f, 0f), 1f);
            if (slice == null) break;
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
            guest.Cup = Cup(table, guest.CupAt);
            Guests.Add(guest);
        }
        MotelVanceModel.WithStandingPose(() => _vance = VanceTripFigures.Standing(MotelVance.Native?.Avatar, table, new Vector3(0f, 0f, TableLong / 2f + .62f), 180f, "Vance", 1.12f)?.transform);
        if (_vance == null) Mod.Warn("Last supper: Mr. Vance has no body to copy; the far end of the table stays empty.");
        else VanceTripKit.Lamp(table, "VanceLight", new Vector3(0f, 2.1f, TableLong / 2f - .1f), new Color(1f, .74f, .46f), 3f, 1.8f);
        _vanceCup = Cup(table, new Vector3(.16f, TableHigh, TableLong / 2f - .26f));
        _ownCup = Cup(table, new Vector3(.20f, TableHigh, -TableLong / 2f + .24f));
    }

    private static Transform Hooded(Transform table, Il2CppScheduleOne.AvatarFramework.Avatar avatar, string name)
    {
        var robed = VanceTripFigures.Robed(null, table, Vector3.zero, 0f, name, true).transform;
        var face = VanceTripKit.Statue(avatar, robed, "Face", VanceTripKit.Pose.Straight, faceOnly: true);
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
            if (petal.Falls)
            {
                petal.T.position = was.At - Vector3.up * 9f * t * t;
                if (t >= 1f && petal.T.gameObject.activeSelf) petal.T.gameObject.SetActive(false);
                continue;
            }
            // It swings a little past its place, and later the whole blossom breathes.
            float open = t >= 1f ? 1f + .03f * Mathf.Sin((age - OpenAt) * .9f + petal.Late * 6f) : t * t * (3f - 2f * t) * (1f + .12f * Mathf.Sin(t * Mathf.PI));
            var turn = Quaternion.AngleAxis(petal.Far * open, petal.Axis);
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
        // And in the town below the way of the table.
        for (int n = 0; n < 230; n++)
        {
            var under = Place(Mathf.Lerp(28f, 62f, n / 230f)) + Quaternion.Euler(0f, R(0f, 360f), 0f) * Vector3.forward * (46f * Mathf.Sqrt(R(.02f, 1f)));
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
        Moments();
        Fly(age);
        Bloom(age);
        Company(age);
        Burn();
        float song = Mathf.Clamp01((age - RiseAt) / 6f) * Mathf.Clamp01((ThudAt - age) / 3f);
        if (_song != null) Runtime.GameSound.Drive(_song, .42f * song);
        if (_choir != null) Runtime.GameSound.Drive(_choir, Mathf.Lerp(.22f, .60f, Mathf.Clamp01((age - OpenAt) / 8f)));
        if (_moon != null) (_moon.intensity, _moon.color) = (Mathf.Lerp(.2f, .75f, Mathf.Clamp01((age - OpenAt) / 5f)), Color.HSVToRGB(Mathf.Repeat(age * .03f, 1f), .35f, 1f));
        BreadTrip.TurnDome(PlayerSingleton<PlayerCamera>.Instance.transform.position, age, Mathf.Clamp01((age - OpenAt) / 5f) * .85f);
        if (_sign != null) _sign.SetColor("_EmissionColor", new Color(1f, .30f, .08f) * Mathf.Lerp(0f, 3.2f, Mathf.Clamp01((age - RiseAt) / 4f)) * (.8f + .3f * Mathf.Sin(age * 2.2f)));
        float beat = Beat(), up = Mathf.Clamp01((age - RiseAt) / 6f), falls = Mathf.Clamp01((age - FallAt) / (ThudAt - FallAt)), drunk = Mathf.Clamp01((age - DrinkAt) / 5f);
        TripStage.Show(new TripStage.Picture
        {
            Tint = Color.Lerp(new Color(1.05f, .90f, .70f), Color.HSVToRGB(Mathf.Repeat(age * .02f + .1f, 1f), .22f, 1f) * 1.22f, up),
            Saturation = Mathf.Lerp(0f, 45f, up),
            Split = .2f + .3f * up + .4f * drunk,
            Swim = .35f + .5f * up + 1.6f * drunk,
            Ripple = 1f + .4f * drunk,
            Fov = 4f * Mathf.Sin(age * .7f) * up - 5f * beat * up + 22f * falls,
            Stretch = 1f + .03f * beat * up,
            Roll = 1.5f * Mathf.Sin(age * .5f) * up + 60f * falls * falls
        });
    }

    private static float Beat()
    {
        if (_song == null || !_song.isPlaying) return 0f;
        float beats = _song.time / TripSounds.Beat;
        return Mathf.Exp(-(beats - Mathf.Floor(beats)) * 4f) * ((int)beats % 3 == 0 ? 1f : .35f);
    }

    private static void Moments()
    {
        string vance = Text.T(VanceTrips.SpeakerVance);
        if (At(6.8f, "look"))
        {
            VanceJuice.Sound(null, .8f, "horror tremolo");
            VanceJuice.Shake(.25f);
        }
        if (At(8f, "seat")) VanceTripUi.Say(vance, Text.T(LineSeat), 4f);
        if (At(OpenAt, "open"))
        {
            VanceJuice.Sound(null, 1f, VanceSounds.Kind.Boom, .5f);
            VanceJuice.Shake(.8f);
        }
        if (At(RiseAt, "rise")) VanceJuice.Sound(null, .8f, VanceSounds.Kind.Rise, .5f);
        for (int i = 0; i < 6; i++) if (At(24f + i * 6.5f, "bell " + i)) TripSounds.Play("bell", _root!, null, .22f, false, i % 2 == 0 ? .5f : .75f);
        if (At(ToastAt, "toast")) VanceTripUi.Say(vance, Text.T(LineToast), 3.4f);
        if (At(ToastAt + 2.6f, "all"))
        {
            VanceTripUi.Say("", Text.T(LineAll), 2.2f);
            for (int i = 0; i < 5; i++) VanceTripKit.Play("mumble", Guests.Count > 0 ? Guests[i * 2].T : _table!, Vector3.up * 1.2f, .8f, false);
        }
        for (int i = 0; i < 4; i++) if (At(DrinkAt + .9f + i * .8f, "gulp " + i)) VanceSounds.Play(VanceSounds.Kind.Gulp, .9f);
        if (At(FallAt - .7f, "gone")) VanceJuice.Sound(null, .9f, VanceSounds.Kind.Gasp, .8f);
        if (At(FallAt, "fall")) VanceJuice.Sound(null, 1f, VanceSounds.Kind.Rise, 1.4f);
        if (!At(ThudAt, "thud")) return;
        _lids = 0f;
        _lidsTo = 0f;
        VanceJuice.Sound(null, 1f, VanceSounds.Kind.Thud, .6f);
        TripSounds.Play("ringing", null, null, .16f, false);
    }

    private static Vector3 Place(float age)
    {
        int i = 0;
        while (i < Way.Length - 2 && age >= Way[i + 1].At) i++;
        var (p0, p1, p2, p3) = (Way[Math.Max(0, i - 1)], Way[i], Way[i + 1], Way[Math.Min(Way.Length - 1, i + 2)]);
        float span = p2.At - p1.At, t = Mathf.Clamp01((age - p1.At) / span);
        // The pace at a point is that between its neighbours; the ends stand still.
        var m1 = i == 0 || p1.Place == p0.Place ? Vector3.zero : (p2.Place - p0.Place) / (p2.At - p0.At) * span;
        var m2 = p3.Place == p2.Place ? Vector3.zero : (p3.Place - p1.Place) / (p3.At - p1.At) * span;
        float t2 = t * t, t3 = t2 * t;
        return (2f * t3 - 3f * t2 + 1f) * p1.Place + (t3 - 2f * t2 + t) * m1 + (-2f * t3 + 3f * t2) * p2.Place + (t3 - t2) * m2;
    }

    private static void Fly(float age)
    {
        var at = Place(age);
        var way = Vector3.ProjectOnPlane(Place(age + .4f) - at, Vector3.up);
        float bob = Mathf.Clamp01((age - RiseAt) / 3f);
        float want = way.magnitude > .6f ? Mathf.DeltaAngle(0f, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg) : _yaw;
        float step = Mathf.Clamp(Mathf.DeltaAngle(_yaw, want), -1f, 1f) * 30f * Mathf.Clamp01(Mathf.Abs(Mathf.DeltaAngle(_yaw, want)) / 30f) * Time.deltaTime;
        _yaw += step;
        _bank = Mathf.Lerp(_bank, Time.deltaTime > 0f ? -step / Time.deltaTime * .55f : 0f, Time.deltaTime * 2f);
        _table!.position = at + Vector3.up * .18f * Mathf.Sin(age * 1.1f) * bob;
        _table.rotation = Quaternion.Euler(1.5f * Mathf.Sin(age * .8f) * bob, _yaw, _bank + 1.2f * Mathf.Sin(age * .63f) * bob);
    }

    private static void Company(float age)
    {
        float beat = Beat(), turned = Mathf.SmoothStep(0f, 1f, (age - 6.4f) / .45f), sway = Mathf.Clamp01((age - RiseAt - 4f) / 6f);
        float lift = Mathf.SmoothStep(0f, 1f, (age - ToastAt - 2.2f) / 1.4f), sip = Mathf.SmoothStep(0f, 1f, (age - DrinkAt) / .9f) * (1f - Mathf.SmoothStep(0f, 1f, (age - FallAt + .6f) / .5f));
        float swing = _song != null ? Mathf.Sin(_song.time / TripSounds.Beat / 6f * Mathf.PI * 2f) : 0f;
        foreach (var guest in Guests)
        {
            if (guest.T == null) continue;
            guest.T.localRotation = Quaternion.Euler(Mathf.Lerp(13f, 1.5f * Mathf.Sin(age * .8f + guest.Seed), turned) - 9f * sip, guest.Yaw, 7f * swing * sway * (guest.Yaw > 0f ? 1f : -1f));
            // They look at the player; from the toast on at their cups.
            float yaw = Mathf.DeltaAngle(guest.Yaw, Mathf.Atan2(-guest.Seat.x, EyeAt.z - guest.Seat.z) * Mathf.Rad2Deg);
            var look = Quaternion.Euler(0f, Mathf.Clamp(yaw, -105f, 105f) * turned * (1f - sip), 0f);
            if (guest.Face != null) guest.Face.localRotation = look;
            if (guest.Hood != null) guest.Hood.localRotation = look;
            if (guest.Cup == null) continue;
            var mouth = guest.Seat + Quaternion.Euler(0f, guest.Yaw, 0f) * new Vector3(0f, 1.06f, .27f);
            var high = guest.CupAt + new Vector3(0f, .42f + .02f * Mathf.Sin(age * 3f + guest.Seed), 0f);
            guest.Cup.localPosition = Vector3.Lerp(Vector3.Lerp(guest.CupAt, high, lift), mouth, sip);
            guest.Cup.localRotation = Quaternion.Euler(0f, guest.Yaw, 0f) * Quaternion.Euler(-62f * sip, 0f, 0f);
        }
        if (_vance != null) _vance.localRotation = Quaternion.Euler(3f * lift - 8f * sip, 180f, 1.4f * Mathf.Sin(age * .9f) + 1.5f * beat * sway);
        if (_vanceCup != null)
        {
            var on = new Vector3(.16f, TableHigh, TableLong / 2f - .26f);
            float first = Mathf.SmoothStep(0f, 1f, (age - ToastAt + .8f) / 1.2f);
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

    private static void Burn()
    {
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform.position;
        for (int i = 0; i < Colours.Count; i++) Colours[i].color = Color.HSVToRGB(Mathf.Repeat(i / 12f - Time.unscaledTime * .11f, 1f), .62f, 1f) with { a = .95f };
        foreach (var (fire, foot, wide, high, seed) in Fires)
        {
            if (fire == null) continue;
            float tall = high * (.70f + .6f * Mathf.PerlinNoise(Time.unscaledTime * 2.6f, seed));
            var away = foot - eye;
            fire.rotation = Quaternion.LookRotation(away.sqrMagnitude > .01f ? new Vector3(away.x, Mathf.Clamp(away.y, -away.magnitude * .82f, 0f), away.z) : Vector3.forward);
            // The picture's middle is the quad's: half of it up, so the flame stands on the ground.
            fire.position = foot + fire.up * tall * .48f;
            fire.localScale = new Vector3(1.5f * wide * (.8f + .4f * Mathf.PerlinNoise(Time.unscaledTime * 2.1f, seed + 9f)), tall, 1f);
        }
    }

    // The camera sits at the head of the table; the mouse turns the head. In the fall it dives through the table.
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
            // Forward and down through the cloth, then straight into the open Barn.
            var end = Nave + Vector3.up * 1.2f;
            var over = Vector3.Lerp(seat, new Vector3(end.x, seat.y, end.z), dive);
            seat = new Vector3(over.x, Mathf.Lerp(seat.y, end.y, fall * fall), over.z);
            turn = Quaternion.Slerp(turn, Quaternion.Euler(84f, _yaw, 0f), dive);
        }
        camera.SetPositionAndRotation(seat, turn);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Waking
    // -------------------------------------------------------------------------------------------------------------------

    private static float _glassUntil;

    private static void Wake(string why)
    {
        if (!_on) return;
        _on = false;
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
        Sowing.Clear();
        Stood.Clear();
        if (_root != null) Object.Destroy(_root.gameObject);
        _root = _table = _vance = _vanceCup = _ownCup = null;
        _moon = null;
        _sign = null;
        _song = _choir = null;
        _bank = 0f;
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
        foreach (var (at, key) in new[] { (2.6f, "eyes"), (4.2f, "blink"), (4.6f, "awake"), (6.8f, "look"), (8f, "seat"), (OpenAt, "open"), (RiseAt, "rise"), (ToastAt, "toast"), (ToastAt + 2.6f, "all") }) if (second > at) Fired.Add(key);
        if (second > 5f) (_lids, _lidsTo) = (1f, 1f);
        var way = Place(second + .4f) - Place(second);
        if (new Vector2(way.x, way.z).magnitude > .6f) _yaw = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
        Mod.Log("Last supper: at second " + second.ToString("0") + ".");
    }

    internal static string Describe() => "last supper: " + (_on ? "second " + Age.ToString("0") : "off") + ", table " + (_table != null ? _table.position.ToString("F1") : "none") + ", guests " + Guests.Count + ", petals " + Petals.Count
        + ", fires " + Fires.Count + ", hidden " + Hidden.Count + ", tonight " + HadTonight(VanceStory.LocalPlayer) + ", yeast " + Mod.Engine.GetFact(Beer.YeastFact).Value;
}
