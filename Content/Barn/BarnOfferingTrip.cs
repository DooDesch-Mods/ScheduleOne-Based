using Based.Content.MotelRoom;
using DooDesch.Transition;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// The offering: the Barn as the congregation's church of 1971, an empty copy of the building in a pocket world far under the
// map (VanceTripWorld, slot 7). The player is half awake and never moves: two robed figures drag them down the nave, the
// crosses on the posts turn over, Mr. Vance waits behind the podium with the pentagram, and one of the congregation sees
// that the eyes are open. A blow ends it. VanceTrips runs it as trip 5 and wakes the player.
//
// Local space: the nave runs along +z from the doors in the west (z -9.35) to the east wall (z 9.25); x 0 is its middle, the
// posts stand at x 2.6 to 2.9 on both sides, the floor is y 0.
internal static class BarnOfferingTrip
{
    internal const int Slot = 7;
    internal const string LineHead = "Mind the head. He is the landlord.";
    internal const string LineYear = "Nineteen seventy-one. Same floor. Same bread.";
    internal const string LineField = "The field takes a landlord. It always gives him back.";
    internal const string LineAwake = "His eyes are open.";
    internal const string HintSkip = "Jump: skip";
    // The congregation's own words; they are never translated.
    private const string Prayer1 = "Panem nigrum. Panem noctis.", Prayer2 = "Vigilia longa. Terra esurit.", Prayer3 = "Terra esurit. Terra esurit.";

    internal static readonly VanceTripWorld.Look Look = new() { Ambient = new Color(.115f, .085f, .070f), Fog = new Color(.020f, .008f, .005f) };

    private const string Building = "@Properties/Barn/BarnBuilding", Block = "Based_BarnOffering";
    // The world point of the Barn that becomes the origin: the middle of the nave's floor.
    private static readonly Vector3 Anchor = new(191.95f, .1f, -11f);
    private static readonly Vector3 PodiumAt = new(0f, 0f, 3.2f);
    private const float PodiumTop = .36f;

    // How far the eyes are open over the scene's seconds. What moves while they are shut has simply happened.
    private static readonly (float At, float Open)[] Lids =
    {
        (0f, 0f), (1.4f, 0f), (2.4f, .46f), (4.6f, .52f), (5.2f, 0f), (6.2f, 0f), (7.0f, .58f), (10.4f, .54f), (11.0f, 0f), (11.7f, 0f), (12.4f, .64f), (15.4f, .56f),
        (16.1f, 0f), (18.2f, 0f), (19.0f, .62f), (23.4f, .60f), (24.0f, 0f), (24.8f, 0f), (25.5f, .74f), (28.9f, .74f), (29.1f, 0f), (29.4f, 0f), (29.6f, .88f),
        (31.2f, .92f), (31.3f, 0f), (31.55f, 0f), (31.65f, 1f), (40f, 1f)
    };

    private const float LiftAt = 17f, LaidAt = 24.4f, TurnAt = 12.6f, NearAt = 29.2f, OverAt = 31.4f, BlowAt = 32.5f, EndAt = 33.9f;

    private sealed class Fire
    {
        internal Transform Quad = null!;
        internal Vector3 Foot;
        internal float Width, Height, Seed;
    }

    private static Transform? _root, _vance, _leftDrag, _rightDrag, _striker;
    private static readonly List<Transform> Crosses = new(), Rows = new(), Ring = new();
    private static readonly List<Fire> Fires = new();
    private static readonly List<(Light Light, float Full, float Seed)> Lamps = new();
    private static readonly List<(Transform Quad, Vector3 From, float Seed)> Embers = new();
    private static readonly HashSet<string> Fired = new();
    private static AudioSource? _choir;
    private static Material? _sign;
    private static float _began;
    private static int _step;
    private static bool _held, _asleep, _skippable, _struck;
    private static string _outcome = "never played";

    /// <summary>Debug: holds the scene at this second, for looking at one moment.</summary>
    internal static float HoldAt { get; private set; } = -1f;

    /// <summary>Debug: a second to stand still at; below zero the scene goes on from there.</summary>
    internal static void Hold(float second)
    {
        if (second < 0f && HoldAt >= 0f) _began = Time.unscaledTime - HoldAt;
        HoldAt = second;
    }

    private static float Age => HoldAt >= 0f ? HoldAt : Time.unscaledTime - _began;

    // -------------------------------------------------------------------------------------------------------------------
    // Building
    // -------------------------------------------------------------------------------------------------------------------

    internal static (Vector3 At, float Yaw) Build(Transform root, System.Random rng, bool skippable)
    {
        Clear();
        _root = root;
        _skippable = skippable;
        _asleep = VanceStory.Chosen == VanceStory.Choice.LetThemSleep;
        Church(root);
        VanceTripKit.Blocker(root, "Floor", new Vector3(0f, -.1f, 0f), new Vector3(16f, .2f, 20f));

        // A cross on the west side of six posts and a great one before the east wall. Each turns about its own middle.
        foreach (float z in new[] { -4.65f, -.15f, 4.35f })
            foreach (float x in new[] { -2.75f, 2.75f })
                Cross(root, new Vector3(x, 2.0f, z), 1f);
        Cross(root, new Vector3(0f, 4.7f, 8.9f), 2.1f);

        if (BreadModels.Put("podium", root, PodiumAt, Quaternion.identity, 1f) == null)
            VanceTripKit.Box(root, "Podium", PodiumAt + Vector3.up * PodiumTop / 2f, new Vector3(3.4f, PodiumTop, 3.4f), VanceTripKit.Mat("podium-standin", new Color(.24f, .15f, .09f), .2f), false);
        _sign = VanceTripKit.Glow("offering-sign", new Color(1f, .30f, .08f), 2.2f, VanceTripKit.Cached("offering-sign", () => Pentagram("offering-sign", 512, burnt: false)));
        VanceTripKit.Panel(root, "Sign", PodiumAt + Vector3.up * (PodiumTop + .008f), Vector3.up, new Vector2(3.2f, 3.2f), _sign);
        Lamp("SignLight", PodiumAt + Vector3.up * .95f, new Color(1f, .34f, .12f), 5.5f, 2.4f);

        foreach (var at in new[] { new Vector3(-2.15f, 0f, -2.4f), new Vector3(2.15f, 0f, -2.4f), new Vector3(-2.35f, 0f, 5.4f), new Vector3(2.35f, 0f, 5.4f) })
        {
            BreadModels.Put("brazier", root, at, Quaternion.Euler(0f, at.x * 40f, 0f), 1f);
            for (int i = 0; i < 4; i++)
                Flame(root, at + new Vector3((i - 1.5f) * .11f, .80f, (i % 2 - .5f) * .16f), .34f + .05f * (i % 3), .78f - .12f * (i % 2), at.x + at.z + i * 3.1f);
            Lamp("FireLight", at + new Vector3(-Mathf.Sign(at.x) * .15f, 1.55f, 0f), new Color(1f, .55f, .22f), 8.5f, 4.2f);
            for (int i = 0; i < 7; i++) Ember(root, at + Vector3.up * .9f, at.x * 13f + at.z * 5f + i * 1.7f);
            VanceTripKit.Play("SFX_FireSmall_L", root, at + Vector3.up, .8f, true);
        }
        foreach (float x in new[] { -1.15f, 1.15f })
        {
            var at = new Vector3(x, 0f, 6.1f);
            BreadModels.Put("candlestand", root, at, Quaternion.Euler(0f, x * 30f, 0f), 1f);
            foreach (var tip in BarnDecor.Tips) Flame(root, at + Quaternion.Euler(0f, x * 30f, 0f) * tip, .045f, .10f, tip.x * 9f + x);
        }

        // The town's own faces under the hoods, as in the sewer's church. After "Let them sleep" they walk in their sleep.
        var faces = VanceTripFigures.Pick(rng, 13);
        int next = 0;
        NativeNpc? Face() => faces.Count > 0 ? faces[next++ % faces.Count] : null;
        Transform Robed(Vector3 at, float yaw, string name) => VanceTripFigures.Robed(Face(), root, at, yaw, name, false, 1f, _asleep).transform;
        foreach (float z in new[] { -6.7f, -3.6f, -1.1f })
            foreach (float x in new[] { -2.05f, 2.05f })
                Rows.Add(Robed(new Vector3(x, 0f, z + (x > 0f ? .35f : 0f)), 0f, "Row " + Rows.Count));
        foreach (float angle in new[] { -112f, -78f, -44f, 44f, 78f, 112f })
        {
            var way = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            Ring.Add(Robed(PodiumAt + way * 2.42f, angle + 180f, "Ring " + Ring.Count));
        }
        _striker = Ring[3];
        _leftDrag = Robed(new Vector3(-.62f, 0f, -7.6f), 4f, "Drag left");
        _rightDrag = Robed(new Vector3(.62f, 0f, -7.6f), -4f, "Drag right");
        Sleeve(_leftDrag, 1f);
        Sleeve(_rightDrag, -1f);
        MotelVanceModel.WithStandingPose(() => _vance = VanceTripFigures.Standing(MotelVance.Native?.Avatar, root, new Vector3(0f, .18f, 5.15f), 180f, "Vance")?.transform);
        if (_vance == null) Mod.Warn("Barn offering: Mr. Vance has no body to copy; nobody stands behind the podium.");
        Lamp("VanceLight", new Vector3(0f, 1.9f, 4.35f), new Color(1f, .72f, .42f), 2.6f, 1.5f);

        VanceTripKit.Play("Late_Night_Ambience_Quiet_Distant_Rumble_01", root, null, .6f, true);
        _choir = VanceTripKit.Play("choir", root, null, .12f, true);
        VanceTripKit.Play("mumble", root, new Vector3(-1.8f, 1.5f, -3f), .5f, true);
        VanceTripKit.Play("mumble", root, PodiumAt + new Vector3(1.6f, 1.5f, 0f), .6f, true);
        _began = Time.unscaledTime;
        VanceTrips.Animate(Step);
        Mod.Log("Barn offering: the church of 1971 stands: " + Crosses.Count + " crosses, " + (Rows.Count + Ring.Count + 2) + " robed figures" + (_asleep ? " asleep" : "") + ", Mr. Vance " + (_vance != null) + ".");
        return (new Vector3(0f, 0f, -8.4f), 0f);
    }

    // The building without the loft, the stairs, lamps and taps. Walls and floor that an extension cut are switched off in
    // the real Barn and replaced by cut copies; for the copy they are switched on for a moment, so the church is whole.
    private static void Church(Transform root)
    {
        CopyBuilding(VanceTripPieces.Frame(root, "Barn 1971", Anchor, Vector3.zero, -90f), Later);
    }

    /// <summary>Copies the Barn, part by part, into a frame of the game's own world coordinates.</summary>
    internal static void CopyBuilding(Transform frame, Func<string, bool>? skip)
    {
        var source = GameObject.Find(Building) ?? throw new InvalidOperationException("the game has no " + Building);
        var woken = new List<MeshRenderer>();
        int pieces = 0;
        try
        {
            foreach (var renderer in source.GetComponentsInChildren<MeshRenderer>(false))
                if (!renderer.enabled && (renderer.name is "LowerFloor" or "RearWall" || renderer.name.StartsWith("LowerWalls", StringComparison.Ordinal)
                    || renderer.name.StartsWith("UpperWalls", StringComparison.Ordinal) || renderer.name.StartsWith("FrontLowerWall", StringComparison.Ordinal)
                    || renderer.name.StartsWith("SideRoof", StringComparison.Ordinal) || renderer.name.StartsWith("TopRoof", StringComparison.Ordinal)))
                {
                    renderer.enabled = true;
                    woken.Add(renderer);
                }
            for (int i = 0; i < source.transform.childCount; i++)
            {
                var child = source.transform.GetChild(i);
                if (!child.gameObject.activeInHierarchy || child.GetComponentInChildren<MeshRenderer>(false) == null) continue;
                if (child.name.StartsWith("Tap", StringComparison.Ordinal) || child.name.StartsWith("Safe", StringComparison.Ordinal) || child.name.Contains("Light")) continue;
                var holder = new GameObject(child.name).transform;
                holder.SetParent(frame, false);
                holder.localPosition = child.position;
                holder.localRotation = child.rotation;
                holder.localScale = child.lossyScale;
                if (VanceTripKit.CopyVisual(child.gameObject, holder, child.name, colliders: false, skip: skip) != null) pieces++;
            }
        }
        finally
        {
            foreach (var renderer in woken) if (renderer != null) renderer.enabled = false;
        }
        if (pieces == 0) throw new InvalidOperationException("nothing of " + Building + " could be copied");
        Mod.Log("Barn offering: " + pieces + " parts of the building copied, " + woken.Count + " cut ones taken whole.");
    }

    // What came into the Barn after its church years.
    private static bool Later(string name) =>
        name is "UpperFloor" or "Railing" or "mansion light" or "Bulb" or "Light" || name.StartsWith("StairEdge", StringComparison.Ordinal) || name.StartsWith("FloorSupports", StringComparison.Ordinal);

    private static void Cross(Transform root, Vector3 at, float scale)
    {
        var cross = BreadModels.Put("cross", root, at, Quaternion.identity, scale);
        if (cross != null) Crosses.Add(cross.transform);
    }

    private static void Lamp(string name, Vector3 at, Color colour, float range, float intensity)
    {
        if (_root == null) return;
        Lamps.Add((VanceTripKit.Lamp(_root, name, at, colour, range, intensity), intensity, at.x * 7f + at.z * 3f));
    }

    private static void Flame(Transform root, Vector3 foot, float width, float height, float seed)
    {
        var fire = VanceTripKit.Glow("offering-flame-glow", new Color(1f, .66f, .30f), 2.4f, VanceTripKit.Cached("offering-flame", FlamePicture));
        Fires.Add(new Fire { Quad = VanceTripKit.Panel(root, "Flame", foot, Vector3.back, new Vector2(width, height), fire).transform, Foot = foot, Width = width, Height = height, Seed = seed });
    }

    private static void Ember(Transform root, Vector3 from, float seed)
    {
        var glow = VanceTripKit.Glow("offering-ember-glow", new Color(1f, .48f, .14f), 2.4f, VanceTripKit.Cached("offering-ember", EmberPicture));
        Embers.Add((VanceTripKit.Panel(root, "Ember", from, Vector3.back, new Vector2(.022f, .022f), glow).transform, from, seed));
    }

    // One sleeve reaches from the figure's shoulder down to the player's arm; the robe's own sleeves are folded.
    private static void Sleeve(Transform figure, float side)
    {
        var cloth = VanceTripKit.Mat("robe-cloth", Color.white, .05f, VanceTripKit.Cached("robe", () => VanceTripKit.Speckle("robe", new Color(.32f, .07f, .06f), new Color(.18f, .04f, .04f), .09f, 71)));
        Vector3 from = new(side * .17f, 1.30f, -.02f), to = new(side * .36f, .74f, -.42f);
        var arm = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        Object.Destroy(arm.GetComponent<Collider>());
        arm.name = "Sleeve";
        arm.transform.SetParent(figure, false);
        arm.transform.localPosition = (from + to) / 2f;
        arm.transform.localRotation = Quaternion.FromToRotation(Vector3.up, to - from);
        arm.transform.localScale = new Vector3(.15f, (to - from).magnitude / 2f + .04f, .15f);
        arm.GetComponent<MeshRenderer>().sharedMaterial = cloth;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Playing
    // -------------------------------------------------------------------------------------------------------------------

    private static void Step()
    {
        if (_root == null || !PlayerSingleton<PlayerCamera>.InstanceExists || !PlayerSingleton<PlayerMovement>.InstanceExists) return;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        Hold(camera);
        float age = Age;
        Flicker(camera.transform.position);
        Turn(age);
        var (at, turn) = Eye(age);
        camera.OverrideTransform(_root.TransformPoint(at), turn, 0f);
        Figures(age, at);
        if (_choir != null) _choir.volume = Mathf.Lerp(.12f, .62f, age / BlowAt);
        if (_struck)
        {
            if (Time.unscaledTime - _began > EndAt - BlowAt)
            {
                _outcome = "played";
                VanceTrips.Finish("the blow");
            }
            return;
        }
        // The transition left its black cover on for this scene.
        if (Time.unscaledTime - _began > 1.1f && Fired.Add("unveil")) Veil.BlackClose(.3f);
        Veil.SetEyelids(Lid(age));
        Moments(age);
        if (_skippable && HoldAt < 0f && age > 2.5f && GameInput.GetButtonDown(GameInput.ButtonCode.Jump))
        {
            Mod.Log("Barn offering: skipped at " + age.ToString("0.0") + " s.");
            Blow();
        }
    }

    // The player cannot move, look or hold anything while it plays, and nothing of the game's own screen shows.
    private static void Hold(PlayerCamera camera)
    {
        PlayerSingleton<PlayerMovement>.Instance.CanMove = false;
        if (_held) return;
        _held = true;
        _began = Time.unscaledTime;
        camera.AddActiveUIElement(Block);
        if (PlayerSingleton<PlayerInventory>.InstanceExists) PlayerSingleton<PlayerInventory>.Instance.SetEquippingEnabled(false);
        if (Singleton<Il2CppScheduleOne.UI.HUD>.InstanceExists) Singleton<Il2CppScheduleOne.UI.HUD>.Instance.canvas.enabled = false;
        if (_skippable) VanceTripUi.Say("", Text.T(HintSkip), 2.4f);
    }

    private static void Moments(float age)
    {
        void At(float when, string key, Action what)
        {
            if (age < when || !Fired.Add(key)) return;
            what();
        }
        string vance = Text.T(VanceTrips.SpeakerVance);
        // A held scene shows its second without the words and noises of all the seconds before.
        if (HoldAt >= 0f) return;
        At(2.6f, "prayer1", () => VanceTripUi.Say("", Prayer1, 3.2f));
        At(7.4f, "prayer2", () => VanceTripUi.Say("", Prayer2, 3.2f));
        At(TurnAt, "turn", () =>
        {
            VanceTripKit.Play("horror tremolo", _root!, null, .55f, false);
            VanceJuice.Sound(null, .7f, VanceSounds.Kind.Scrape, .7f);
        });
        At(13.2f, "head", () => VanceTripUi.Say(vance, Text.T(LineHead), 2.8f));
        At(LiftAt, "lift", () =>
        {
            VanceJuice.Sound(null, .8f, VanceSounds.Kind.Thud);
            VanceJuice.Shake(.35f);
        });
        At(19.4f, "year", () => VanceTripUi.Say(vance, Text.T(LineYear), 3.6f));
        At(LaidAt - .3f, "laid", () => VanceJuice.Sound(null, 1f, VanceSounds.Kind.Thud, .8f));
        At(25.2f, "field", () => VanceTripUi.Say(vance, Text.T(LineField), 3.4f));
        At(28.95f, "prayer3", () => VanceTripUi.Say("", Prayer3, 1.6f));
        At(29.7f, "awake", () =>
        {
            VanceTripUi.ClearLines();
            VanceTripUi.Say("", Text.T(LineAwake), 2.4f);
            VanceJuiceMoments.Seen();
        });
        At(BlowAt, "blow", Blow);
        int step = Mathf.FloorToInt((age - 1.8f) / .92f);
        if (age < 15.8f && step > _step)
        {
            _step = step;
            VanceJuice.Sound(null, .30f, VanceSounds.Kind.Scrape, 1.25f);
        }
    }

    private static void Blow()
    {
        if (_struck) return;
        _struck = true;
        _began = Time.unscaledTime;
        VanceTripUi.ClearLines();
        VanceJuiceMoments.Caught();
        Mod.Log("Barn offering: one of them saw the open eyes.");
    }

    private static float Lid(float age)
    {
        for (int i = 1; i < Lids.Length; i++)
            if (age < Lids[i].At)
                return Mathf.SmoothStep(Lids[i - 1].Open, Lids[i].Open, (age - Lids[i - 1].At) / (Lids[i].At - Lids[i - 1].At));
        return 1f;
    }

    // How far down the nave the player has been dragged: a pull and a rest with every step.
    private static float Dragged(float age)
    {
        float steps = Mathf.Clamp(age, 0f, 16f) / .92f, whole = Mathf.Floor(steps);
        return -8.4f + (whole + Mathf.SmoothStep(0f, 1f, (steps - whole) * 1.35f)) * .40f;
    }

    // Three views: hanging between the two, held up before the podium, and lying on it.
    private static (Vector3 At, Quaternion Turn) Eye(float age)
    {
        if (_struck) age = BlowAt;
        float slow = Mathf.Sin(age * .8f), quick = Mathf.Sin(age / .92f * Mathf.PI * 2f);
        if (age < LiftAt)
            return (new Vector3(slow * .05f, .80f + quick * .025f, Dragged(age)), Quaternion.Euler(-3f + slow * 4f + quick * 1.2f, Mathf.Sin(age * .43f) * 9f, 7f * Mathf.Sin(age * .61f) + quick * 1.5f));
        if (age < LaidAt)
        {
            float near = Mathf.SmoothStep(0f, 1f, (age - LiftAt) / (LaidAt - LiftAt));
            return (new Vector3(slow * .03f, Mathf.Lerp(1.62f, 1.50f, near), Mathf.Lerp(-.55f, .25f, near)), Quaternion.Euler(Mathf.Lerp(15f, 20f, near) + slow * 1.5f, slow * 3f, -6f + slow * 4f));
        }
        float lean = Mathf.SmoothStep(0f, 1f, (age - NearAt) / .5f);
        return (new Vector3(slow * .02f, PodiumTop + .30f, 2.35f), Quaternion.Euler(-27f + slow * 2f, Mathf.Lerp(slow * 7f, 16f, lean), Mathf.Lerp(5f + slow * 3f, -4f, lean)));
    }

    private static void Figures(float age, Vector3 eye)
    {
        // The two walk a step ahead at the player's sides; before the podium they let go and stand back.
        foreach (var (figure, side) in new[] { (_leftDrag, -1f), (_rightDrag, 1f) })
        {
            if (figure == null) continue;
            if (age < LiftAt)
            {
                float sway = Mathf.Sin(age / .92f * Mathf.PI + (side > 0f ? 1.6f : 0f));
                figure.localPosition = new Vector3(side * .64f + sway * .03f, Mathf.Abs(sway) * .025f, eye.z + .62f);
                figure.localRotation = Quaternion.Euler(7f + sway * 2f, side * -5f, sway * 3f);
            }
            else
            {
                figure.localPosition = new Vector3(side * 1.75f, 0f, .2f);
                figure.localRotation = Quaternion.Euler(0f, side * -28f, 0f);
                var sleeve = figure.Find("Sleeve");
                if (sleeve != null && sleeve.gameObject.activeSelf) sleeve.gameObject.SetActive(false);
            }
        }
        // From the first time the eyes close every hood is turned to the player. Sleepers only sway.
        for (int i = 0; i < Rows.Count + Ring.Count; i++)
        {
            var one = i < Rows.Count ? Rows[i] : Ring[i - Rows.Count];
            if (one == null || one == _striker && age >= NearAt) continue;
            float sway = Mathf.Sin(Time.unscaledTime * .9f + i * 1.7f);
            one.localRotation = Quaternion.Euler(_asleep ? 5f + sway * 3f : 0f, one.localEulerAngles.y, _asleep ? sway * 4f : sway * .8f);
            if (_asleep || age < 5.5f) continue;
            float yaw = Mathf.DeltaAngle(one.localEulerAngles.y, Mathf.Atan2(eye.x - one.localPosition.x, eye.z - one.localPosition.z) * Mathf.Rad2Deg);
            foreach (string part in new[] { "Face", "Hood" })
            {
                var head = one.Find(part);
                if (head != null) head.localRotation = Quaternion.Euler(0f, Mathf.Clamp(yaw, -115f, 115f), 0f);
            }
        }
        if (_vance != null)
        {
            float breath = Mathf.Sin(Time.unscaledTime * 1.3f);
            _vance.localRotation = Quaternion.Euler(age > LaidAt ? 9f + breath : breath * .6f, 180f, breath * .8f);
        }
        if (_striker == null || age < NearAt) return;
        // One of the ring leaves its place while the eyes are shut: first beside the podium, then over the player.
        var stand = age < OverAt ? new Vector3(1.55f, PodiumTop / 2f, 4.15f) : new Vector3(.52f, PodiumTop, 3.25f);
        float bend = age < OverAt ? 6f : Mathf.Lerp(20f, 34f, (age - OverAt) / (BlowAt - OverAt));
        _striker.localPosition = stand;
        _striker.localRotation = Quaternion.Euler(0f, Mathf.Atan2(eye.x - stand.x, eye.z - stand.z) * Mathf.Rad2Deg, 0f) * Quaternion.Euler(bend, 0f, 0f);
        foreach (string part in new[] { "Face", "Hood" })
        {
            var head = _striker.Find(part);
            if (head != null) head.localRotation = Quaternion.identity;
        }
    }

    // The crosses turn over one after the other, the great one last.
    private static void Turn(float age)
    {
        for (int i = 0; i < Crosses.Count; i++)
        {
            if (Crosses[i] == null) continue;
            float from = i == Crosses.Count - 1 ? 19.6f : TurnAt + .2f + i * .28f, over = i == Crosses.Count - 1 ? 2.2f : 1.1f;
            float share = Mathf.SmoothStep(0f, 1f, (age - from) / over);
            Crosses[i].localRotation = Quaternion.Euler(0f, 0f, (i % 2 == 0 ? 180f : -180f) * share);
        }
    }

    private static void Flicker(Vector3 eye)
    {
        float now = Time.unscaledTime;
        var local = _root!.InverseTransformPoint(eye);
        foreach (var (light, full, seed) in Lamps)
            if (light != null) light.intensity = full * (.78f + .30f * Mathf.PerlinNoise(now * 2.1f, seed) + .14f * (Mathf.PerlinNoise(now * 9f, seed + 5f) - .5f));
        foreach (var fire in Fires)
        {
            if (fire.Quad == null) continue;
            float tall = fire.Height * (.72f + .56f * Mathf.PerlinNoise(now * 3.4f, fire.Seed)), wide = fire.Width * (.85f + .3f * Mathf.PerlinNoise(now * 2.6f, fire.Seed + 9f));
            fire.Quad.localScale = new Vector3(wide, tall, 1f);
            fire.Quad.localPosition = fire.Foot + new Vector3(0f, tall * .42f, 0f);
            var away = Vector3.ProjectOnPlane(fire.Foot - local, Vector3.up);
            if (away.sqrMagnitude > .001f) fire.Quad.localRotation = Quaternion.LookRotation(away, Vector3.up) * Quaternion.Euler(0f, 0f, 7f * (Mathf.PerlinNoise(now * 1.8f, fire.Seed + 3f) - .5f));
        }
        foreach (var (quad, from, seed) in Embers)
        {
            if (quad == null) continue;
            float life = Mathf.Repeat(now * .22f + seed * .37f, 1f);
            var at = from + new Vector3(Mathf.Sin(now * 1.1f + seed) * .28f * life + Mathf.Sin(seed * 5f) * .18f, life * 3.1f, Mathf.Cos(now * .9f + seed * 2f) * .28f * life);
            quad.localPosition = at;
            quad.localRotation = Quaternion.LookRotation(at - local, Vector3.up);
            quad.localScale = Vector3.one * (.026f * (1f - life * life));
        }
        if (_sign != null) _sign.SetColor("_EmissionColor", new Color(1f, .30f, .08f) * (1.7f + 1.3f * Mathf.PerlinNoise(now * 1.4f, 2f)));
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Pictures
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A ring with an upside-down star in it. Glowing, it is drawn in clean hand-painted strokes; burnt into boards, the
    /// strokes fray, break off in places and the wood round them is singed.
    /// </summary>
    // A million points, so every step is plain arithmetic: one call into the game per point would hold the frame for seconds.
    internal static Texture2D Pentagram(string name, int size, bool burnt)
    {
        var px = new Color32[size * size];
        // One tip points to the lower edge of the picture.
        var tipX = new float[5];
        var tipY = new float[5];
        for (int i = 0; i < 5; i++)
        {
            tipX[i] = MathF.Sin((36f + i * 72f) * MathF.PI / 180f) * .425f;
            tipY[i] = MathF.Cos((36f + i * 72f) * MathF.PI / 180f) * .425f;
        }
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x + .5f) / size - .5f, v = (y + .5f) / size - .5f;
            float out_ = MathF.Sqrt(u * u + v * v);
            if (out_ > .5f) continue;
            float wobble = (Noise(u * 9f + 20f, v * 9f + 20f) - .5f) * .014f;
            float far = MathF.Min(MathF.Abs(out_ - .445f + wobble), MathF.Abs(out_ - .475f + wobble) + .003f);
            for (int i = 0; i < 5; i++)
            {
                int to = (i + 2) % 5;
                far = MathF.Min(far, ToSegment(u, v, tipX[i], tipY[i], tipX[to], tipY[to]) + wobble * .5f);
            }
            if (far > .09f) continue;
            float width = .0085f + .005f * Noise(u * 31f + 7f, v * 31f);
            if (!burnt)
            {
                Put(ref px[y * size + x], 1f, 1f, 1f, .5f + (width - far) * size * .5f);
                continue;
            }
            float worn = Noise(u * 14f + 3f, v * 14f + 60f), grain = Noise(u * 160f, v * 9f);
            // Solid char on the stroke, broken brown specks round it: alpha is cut, so the fading edge is made of grain.
            float edge = width * (1.5f + 1.2f * grain) - far;
            bool stroke = edge > 0f && worn > .20f;
            bool singed = !stroke && far < width * 5f && grain * (1f - far / (width * 5f)) > .47f && worn > .3f;
            float dark = stroke ? .30f + .35f * grain * worn : .62f + .25f * grain;
            Put(ref px[y * size + x], dark, dark * .92f, dark * .86f, stroke || singed ? 1f : 0f);
        }
        return VanceTripKit.Tex(name, size, size, px);
    }

    private static void Put(ref Color32 to, float r, float g, float b, float a)
    {
        to.r = (byte)(Math.Clamp(r, 0f, 1f) * 255f);
        to.g = (byte)(Math.Clamp(g, 0f, 1f) * 255f);
        to.b = (byte)(Math.Clamp(b, 0f, 1f) * 255f);
        to.a = (byte)(Math.Clamp(a, 0f, 1f) * 255f);
    }

    private static float ToSegment(float x, float y, float ax, float ay, float bx, float by)
    {
        float dx = bx - ax, dy = by - ay;
        float t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy), 0f, 1f);
        float ox = x - ax - dx * t, oy = y - ay - dy * t;
        return MathF.Sqrt(ox * ox + oy * oy);
    }

    private static int[]? _shuffle;

    // Gradient noise from 0 to 1 around .5, like the engine's.
    private static float Noise(float x, float y)
    {
        if (_shuffle == null)
        {
            var rng = new System.Random(1971);
            var order = Enumerable.Range(0, 256).OrderBy(_ => rng.Next()).ToArray();
            _shuffle = order.Concat(order).ToArray();
        }
        var p = _shuffle;
        float fx = MathF.Floor(x), fy = MathF.Floor(y);
        int ix = (int)fx & 255, iy = (int)fy & 255;
        x -= fx;
        y -= fy;
        float u = x * x * x * (x * (x * 6f - 15f) + 10f), v = y * y * y * (y * (y * 6f - 15f) + 10f);
        int a = p[ix] + iy, b = p[ix + 1] + iy;
        float low = Mix(Slope(p[a], x, y), Slope(p[b], x - 1f, y), u);
        float high = Mix(Slope(p[a + 1], x, y - 1f), Slope(p[b + 1], x - 1f, y - 1f), u);
        return Math.Clamp((Mix(low, high, v) + .69f) / 1.483f, 0f, 1f);
    }

    private static float Mix(float a, float b, float t) => a + (b - a) * t;

    private static float Slope(int hash, float x, float y) => (hash & 7) switch
    {
        0 => x + y,
        1 => -x + y,
        2 => x - y,
        3 => -x - y,
        4 => x,
        5 => -x,
        6 => y,
        _ => -y,
    };

    // A tongue of fire: wide and bright low down, thin and red at the tip. Its alpha is cut at one half.
    internal static Texture2D FlamePicture()
    {
        const int w = 64, h = 128;
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            float u = (x + .5f) / w * 2f - 1f, v = (y + .5f) / h;
            float wide = Mathf.Sqrt(Mathf.Clamp01(v * 5f)) * Mathf.Pow(1f - v, .75f) * .92f;
            float heat = wide <= 0f ? 0f : Mathf.Clamp01(1f - Mathf.Abs(u) / wide);
            heat = heat * heat * (3f - 2f * heat);
            float white = heat * Mathf.Clamp01(1.25f - v * 1.3f), body = .55f + .45f * heat;
            px[y * w + x] = new Color(body, body * Mathf.Lerp(.42f, 1f, white), body * Mathf.Lerp(.10f, .85f, white * white), Mathf.Clamp01(heat * 4f));
        }
        return VanceTripKit.Tex("offering-flame", w, h, px);
    }

    private static Texture2D EmberPicture()
    {
        const int s = 16;
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            float r = new Vector2((x + .5f) / s * 2f - 1f, (y + .5f) / s * 2f - 1f).magnitude, lit = Mathf.Clamp01(1.2f - r * 1.2f);
            px[y * s + x] = new Color(1f, .6f + .4f * lit, .4f + .6f * lit, lit > .2f ? 1f : 0f);
        }
        return VanceTripKit.Tex("offering-ember", s, s, px);
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Ending
    // -------------------------------------------------------------------------------------------------------------------

    /// <summary>The world is gone: the player gets the camera, the feet, the hands and the screen back.</summary>
    internal static void Closed(bool dropped = false)
    {
        if (_held)
        {
            _held = false;
            if (PlayerSingleton<PlayerCamera>.InstanceExists)
            {
                PlayerSingleton<PlayerCamera>.Instance.StopTransformOverride(0f);
                PlayerSingleton<PlayerCamera>.Instance.RemoveActiveUIElement(Block);
            }
            else Mod.Warn("Barn offering: the camera could not be given back, it is gone.");
            if (PlayerSingleton<PlayerMovement>.InstanceExists) PlayerSingleton<PlayerMovement>.Instance.CanMove = true;
            else Mod.Warn("Barn offering: the movement could not be given back, it is gone.");
            if (PlayerSingleton<PlayerInventory>.InstanceExists) PlayerSingleton<PlayerInventory>.Instance.SetEquippingEnabled(true);
            if (Singleton<Il2CppScheduleOne.UI.HUD>.InstanceExists) Singleton<Il2CppScheduleOne.UI.HUD>.Instance.canvas.enabled = true;
            VanceTripUi.Black(false, atOnce: true);
            // After a blow the waking transition drives the eyelids.
            if (dropped) Veil.ReleaseEyelids();
        }
        if (dropped && _root != null) _outcome = "dropped";
        Clear();
    }

    private static void Clear()
    {
        _root = _vance = _leftDrag = _rightDrag = _striker = null;
        Crosses.Clear();
        Rows.Clear();
        Ring.Clear();
        Fires.Clear();
        Lamps.Clear();
        Embers.Clear();
        Fired.Clear();
        _choir = null;
        _step = -1;
        _struck = false;
    }

    internal static void Reset()
    {
        if (_held) Mod.Warn("Barn offering: the scene changed in the middle of the offering.");
        _held = false;
        HoldAt = -1f;
        Clear();
    }

    internal static string Describe() => "offering scene: " + (_root != null ? "at " + Age.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s" + (_struck ? ", struck" : "") : "not running") + ", last " + _outcome;
}
