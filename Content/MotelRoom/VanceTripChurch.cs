using Based.Core;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Trip 3 (chapter 5, the finale): a church in the sewer. Pews of the congregation in robes, the Sewer King and the goblin as
// deacons at the altar, Mr. Vance preaching from the pulpit. At the altar the chalice: taking the sacrament, he says the
// line, and two things to choose from light up, a bell (Wake them) and a candle snuffer (Let them sleep). The host keeps the
// first choice for the world; every tripper in the church sees it play out from the stored fact: the congregation rises
// into the pipes, or Mr. Vance lies down and snores. Then the player wakes at the crawl hatch.
internal static class VanceTripChurch
{
    internal const string LineSermon1 = "Brothers. Sisters. Tenant.";
    internal const string LineSermon2 = "We sang in the pipes for thirty years. Tonight the landlord came.";
    internal const string LineSacrament = "Landlord. You decide who sleeps.";
    internal const string TakeSacrament = "Take the sacrament";
    internal const string ChoiceWake = "Wake them", ChoiceSleep = "Let them sleep";
    internal const string LineWoken = "Up they go. Mind the pipes.";
    internal const string LineAsleep = "Finally.";

    internal static readonly VanceTripWorld.Look Look = new() { Ambient = new Color(.33f, .35f, .31f), Fog = new Color(.01f, .015f, .012f) };

    private enum Stage { Sermon, Offered, Waiting, Playing, Done }

    private static Transform? _root;
    private static Stage _stage;
    private static float _stageAt;
    private static bool _preached;
    private static GameObject? _choices, _vance;
    private static readonly List<Transform> Congregation = new();
    private static VanceStory.Choice _played;
    private static AudioSource? _snore;
    // Where Mr. Vance faces at the pulpit, and whether he has landed when he topples.
    private static float _vanceYaw = 200f;
    private static bool _landed;

    internal static (Vector3 At, float Yaw) Build(Transform root, System.Random rng)
    {
        _root = root;
        VanceTripKit.Play("Late_Night_Ambience_Quiet_Distant_Rumble_01", root, null, .7f, true);
        VanceTripKit.Play("SFX_FireSmall_L", root, new Vector3(0f, 1.4f, 17f), 1f, true);
        _stage = Stage.Sermon;
        _preached = false;
        _played = VanceStory.Choice.None;
        Congregation.Clear();
        var brick = VanceTripKit.GameMat("A tunnels walls", () => VanceTripKit.Mat("church-brick", Color.white, .25f, VanceTripKit.Cached("church-brick", () => VanceTripKit.Wallpaper("church-brick", new Color(.3f, .27f, .22f), new Color(.22f, .22f, .18f), 61)), new Vector2(6f, 3f)));
        var wet = VanceTripKit.GameMat("A tunnels walkway", () => VanceTripKit.Mat("church-floor", Color.white, .7f, VanceTripKit.Cached("church-floor", () => VanceTripKit.Speckle("church-floor", new Color(.2f, .21f, .18f), new Color(.1f, .11f, .09f), .1f, 67)), new Vector2(5f, 10f)));
        var pipe = VanceTripKit.GameMat("sewer pipe material", () => VanceTripKit.Mat("church-pipe", new Color(.32f, .3f, .24f), .5f));

        // The nave is the sewer's market hall at almost twice its size: a passage at the bottom of a wide stair, the platform
        // the congregation sits on, and four great pipes at the far end like an organ.
        const float side1 = 18f, side2 = 10.8f, stairs = 2.7f, low = -1.8f, front = 7.2f, top = 10.8f, end = 21.6f, high = 9f;
        var frame = VanceTripPieces.Frame(root, "Market hall", new Vector3(82f, -5.5f, 31f), Vector3.zero, 90f, 1.8f);
        bool real = VanceTripPieces.Take(frame, "Sewer/Market Room/market room") != null;
        void Solid(string name, Vector3 at, Vector3 size, Material material)
        {
            if (real) VanceTripKit.Blocker(root, name, at, size);
            else VanceTripKit.Box(root, name, at, size, material);
        }
        Solid("Passage", new Vector3(0f, low - .1f, front / 2f), new Vector3(side1 * 2f, .2f, front), wet);
        Solid("Platform", new Vector3(0f, low / 2f, (top + end) / 2f), new Vector3(side2 * 2f, -low, end - top), wet);
        Solid("WallStart", new Vector3(0f, (low + high) / 2f, -.1f), new Vector3(side1 * 2f, high - low, .2f), brick);
        Solid("WallEnd", new Vector3(0f, high / 2f, end - 1.8f), new Vector3(side2 * 2f, high, .2f), brick);
        foreach (int side in new[] { -1, 1 })
        {
            Solid("PlatformFront", new Vector3(side * (stairs + side2) / 2f, low / 2f, (front + top) / 2f), new Vector3(side2 - stairs, -low, top - front), wet);
            Solid("PassageEnd", new Vector3(side * (side1 + .1f), (low + high) / 2f, front / 2f), new Vector3(.2f, high - low, front), brick);
            Solid("PassageSide", new Vector3(side * (side1 + side2) / 2f, (low + high) / 2f, front + .1f), new Vector3(side1 - side2, high - low, .2f), brick);
            Solid("Wall", new Vector3(side * (side2 + .1f), high / 2f, (front + end) / 2f), new Vector3(.2f, high, end - front), brick);
        }
        if (!real) VanceTripKit.Box(root, "Vault", new Vector3(0f, high + .1f, end / 2f), new Vector3(side1 * 2f, .2f, end), brick, false);
        // The stair is walked on a ramp under its steps.
        float rise = Mathf.Atan2(-low, top - front);
        var under = new Vector3(0f, low / 2f, (front + top) / 2f) + new Vector3(0f, -Mathf.Cos(rise), Mathf.Sin(rise)) * .1f;
        var ramp = VanceTripKit.Blocker(root, "Ramp", under, new Vector3(stairs * 2f, .2f, new Vector2(low, top - front).magnitude));
        ramp.transform.localRotation = Quaternion.Euler(-rise * Mathf.Rad2Deg, 0f, 0f);
        if (!real) VanceTripKit.Box(root, "Stair", under, new Vector3(stairs * 2f, .19f, new Vector2(low, top - front).magnitude), wet, false, ramp.transform.localRotation);

        // Pews in four blocks, the congregation in the front ones and beside the aisle, facing the altar at the far end.
        var faces = VanceTripFigures.Pick(rng, 8);
        int seat = 0;
        for (int row = 0; row < 3; row++)
        {
            float z = 11.9f + row * 1.5f;
            foreach (float x in new[] { -2.5f, 2.5f, -5.4f, 5.4f })
            {
                var pew = VanceTripKit.Model("26_chapel", root, new Vector3(x, 0f, z), Quaternion.Euler(0f, 180f, 0f), 1f, "pew");
                if (pew != null) pew.transform.localPosition -= Quaternion.Euler(0f, 180f, 0f) * PartOffset(pew, "pew");
                else VanceTripKit.Box(root, "Pew", new Vector3(x, .25f, z), new Vector3(2.6f, .5f, .5f), VanceTripKit.Mat("pew-standin", new Color(.3f, .2f, .12f), .3f));
                if (Mathf.Abs(x) > 3f && row != 2) continue;
                var figure = VanceTripFigures.Robed(faces.Count > 0 ? faces[seat % faces.Count] : null, root, new Vector3(x + (seat % 2 == 0 ? -.5f : .5f), 0f, z + .1f), 0f, "Member " + seat, sitting: true);
                Congregation.Add(figure.transform);
                seat++;
            }
        }
        // Candles mark the edge of the platform on both sides of the stair.
        for (int i = 0; i < 6; i++)
            VanceTripKit.Model("23_candles", root, new Vector3((i % 2 == 0 ? -1f : 1f) * (3.3f + i / 2 * 2.2f), 0f, 7.75f), Quaternion.Euler(0f, i * 53f, 0f), 1.7f);

        // The altar, the pulpit, the deacons and the preacher.
        var altarAt = new Vector3(0f, 0f, 17.2f);
        var altar = VanceTripKit.Model("26_chapel", root, altarAt, Quaternion.Euler(0f, 180f, 0f), 1f, "altar");
        if (altar != null) altar.transform.localPosition -= Quaternion.Euler(0f, 180f, 0f) * PartOffset(altar, "altar");
        else VanceTripKit.Box(root, "Altar", altarAt + new Vector3(0f, .5f, 0f), new Vector3(2f, 1f, .8f), VanceTripKit.Mat("altar-standin", new Color(.32f, .22f, .14f), .3f));
        var cloth = VanceTripKit.Model("26_chapel", root, altarAt, Quaternion.Euler(0f, 180f, 0f), 1f, "altar_cloth");
        if (cloth != null) cloth.transform.localPosition -= Quaternion.Euler(0f, 180f, 0f) * PartOffset(cloth, "altar_cloth");
        var pulpitAt = new Vector3(3f, 0f, 17.6f);
        var pulpit = VanceTripKit.Model("26_chapel", root, pulpitAt, Quaternion.Euler(0f, 200f, 0f), 1f, "pulpit");
        if (pulpit != null) pulpit.transform.localPosition -= Quaternion.Euler(0f, 200f, 0f) * PartOffset(pulpit, "pulpit");
        // He preaches from a step behind the pulpit, so his head and shoulders show over it.
        var stepAt = pulpitAt + new Vector3(.25f, 0f, .75f);
        if (VanceTripKit.Part("31_trip_props", "pulpit_step", root, stepAt, Quaternion.identity) == null)
            VanceTripKit.Box(root, "PulpitStep", stepAt + new Vector3(0f, .2f, 0f), new Vector3(1.1f, .4f, .9f), VanceTripKit.Mat("pulpit-step", new Color(.26f, .18f, .12f), .3f));
        _vanceYaw = 200f;
        _landed = false;
        _vance = VanceTripFigures.Standing(MotelVance.Native?.Avatar, root, stepAt + new Vector3(0f, .4f, 0f), 200f, "Vance");
        VanceTripKit.Lamp(root, "PulpitLight", pulpitAt + new Vector3(-.3f, 2.3f, -.5f), new Color(1f, .8f, .55f), 5f, 2.6f);
        var king = VanceTripFigures.Find<Il2CppScheduleOne.NPCs.CharacterClasses.SewerKing>();
        var goblin = VanceTripFigures.Find<Il2CppScheduleOne.NPCs.CharacterClasses.SewerGoblin>();
        if (VanceTripFigures.Standing(king?.Avatar, root, new Vector3(-2.6f, 0f, 17.8f), 160f, "King") == null)
        {
            VanceTripFigures.Robed(null, root, new Vector3(-2.6f, 0f, 17.8f), 160f, "King", sitting: false, scale: 1.25f);
            Mod.Log("Vance trips: the Sewer King is not in the scene; a tall robed deacon stands in.");
        }
        if (VanceTripFigures.Standing(goblin?.Avatar, root, new Vector3(-1.4f, 0f, 18.5f), 170f, "Goblin", .8f) == null)
        {
            VanceTripFigures.Robed(null, root, new Vector3(-1.4f, 0f, 18.5f), 170f, "Goblin", sitting: false, scale: .7f);
            Mod.Log("Vance trips: the goblin is not in the scene; a small robed deacon stands in.");
        }
        var chaliceAt = altarAt + new Vector3(0f, 1.02f, -.05f);
        if (VanceTripKit.Model("24_chalice", root, chaliceAt, Quaternion.identity, 1.6f) == null)
            VanceTripKit.Box(root, "Chalice", chaliceAt + new Vector3(0f, .1f, 0f), new Vector3(.12f, .2f, .12f), VanceTripKit.Mat("chalice-standin", new Color(.7f, .62f, .4f), .8f), false);
        foreach (float x in new[] { -.75f, .75f })
            VanceTripKit.Model("23_candles", root, altarAt + new Vector3(x, 1.02f, .1f), Quaternion.Euler(0f, x > 0 ? 200f : -20f, 0f), 1.2f);
        VanceTripKit.Lamp(root, "AltarLight", altarAt + new Vector3(0f, 1.8f, -.4f), new Color(1f, .78f, .5f), 9f, 3f);
        VanceTripKit.Lamp(root, "NaveLight", new Vector3(0f, 7f, 12f), new Color(.72f, .85f, .7f), 22f, 5f);
        VanceTripKit.Lamp(root, "StairLight", new Vector3(0f, 2.4f, 4f), new Color(1f, .78f, .52f), 17f, 5.5f);
        // Pale light over the pews, enough to make out the hoods.
        foreach (float x in new[] { -4f, 4f })
            VanceTripKit.Lamp(root, "PewLight", new Vector3(x, 3.8f, 13.6f), new Color(.7f, .82f, .68f), 10f, 3f);
        // Warm light from the floor up the organ of pipes.
        foreach (float x in new[] { -6f, 6f })
            VanceTripKit.Lamp(root, "PipeLight", new Vector3(x, 1.2f, 18.2f), new Color(1f, .7f, .42f), 9f, 3f);
        VanceTripKit.Interact(root, "Sacrament", chaliceAt + new Vector3(0f, .1f, -.3f), new Vector3(.6f, .6f, .6f), () => Text.T(TakeSacrament), Offer, () => _stage == Stage.Sermon);

        // The two choices, dark until the sacrament is taken.
        _choices = new GameObject("Choices");
        _choices.transform.SetParent(root, false);
        var bellAt = altarAt + new Vector3(-1.6f, 0f, -1.2f);
        var snuffAt = altarAt + new Vector3(1.6f, 0f, -1.2f);
        // Two iron stands (Bob models), a brass hand bell on the one, the candles on the other; boxes and a ball when missing.
        var bellGlow = VanceTripKit.Glow("bell", new Color(.9f, .75f, .35f), 1.2f);
        if (VanceTripKit.Part("31_trip_props", "stand", _choices.transform, bellAt, Quaternion.identity) == null)
            VanceTripKit.Box(_choices.transform, "BellStand", bellAt + new Vector3(0f, .5f, 0f), new Vector3(.3f, 1f, .3f), pipe);
        var handBell = VanceTripKit.Part("31_trip_props", "altar_bell", _choices.transform, bellAt + new Vector3(0f, 1f, 0f), Quaternion.identity, 1.3f);
        if (handBell != null) VanceTripKit.Paint(handBell, "altar_bell", bellGlow);
        else
        {
            var bell = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(bell.GetComponent<Collider>());
            bell.transform.SetParent(_choices.transform, false);
            bell.transform.localPosition = bellAt + new Vector3(0f, 1.15f, 0f);
            bell.transform.localScale = new Vector3(.3f, .32f, .3f);
            bell.GetComponent<MeshRenderer>().sharedMaterial = bellGlow;
        }
        if (VanceTripKit.Part("31_trip_props", "stand", _choices.transform, snuffAt, Quaternion.identity) == null)
            VanceTripKit.Box(_choices.transform, "SnuffStand", snuffAt + new Vector3(0f, .5f, 0f), new Vector3(.3f, 1f, .3f), pipe);
        VanceTripKit.Model("23_candles", _choices.transform, snuffAt + new Vector3(0f, 1f, 0f), Quaternion.identity, 1.4f);
        VanceTripKit.Lamp(_choices.transform, "BellLight", bellAt + new Vector3(0f, 1.6f, -.3f), new Color(1f, .85f, .5f), 3f, 1.4f);
        VanceTripKit.Lamp(_choices.transform, "SnuffLight", snuffAt + new Vector3(0f, 1.6f, -.3f), new Color(.6f, .7f, 1f), 3f, 1.4f);
        VanceTripKit.Interact(_choices.transform, "ChooseWake", bellAt + new Vector3(0f, 1f, 0f), new Vector3(.6f, 1.6f, .6f), () => Text.T(ChoiceWake), () => Choose(1, "the bell"), () => _stage == Stage.Offered);
        VanceTripKit.Interact(_choices.transform, "ChooseSleep", snuffAt + new Vector3(0f, 1f, 0f), new Vector3(.6f, 1.6f, .6f), () => Text.T(ChoiceSleep), () => Choose(2, "the snuffer"), () => _stage == Stage.Offered);
        _choices.SetActive(false);

        VanceTrips.Animate(Step);
        Mod.Log("Vance trips: trip 3 built: " + Congregation.Count + " robed members, deacons " + (king != null ? "King" : "stand-in") + "/" + (goblin != null ? "goblin" : "stand-in") + ", Mr. Vance " + (_vance != null ? "at the pulpit" : "missing") + ".");
        return (new Vector3(0f, low, 1.2f), 0f);
    }

    // The chapel set holds the pew, the altar and the pulpit side by side; a part shown alone is moved back to the origin.
    internal static Vector3 PartOffset(GameObject model, string part)
    {
        foreach (var r in model.GetComponentsInChildren<MeshRenderer>(false))
            if (r.name.StartsWith(part, StringComparison.Ordinal))
            {
                var local = model.transform.InverseTransformPoint(r.bounds.center);
                return new Vector3(local.x, 0f, local.z);
            }
        return Vector3.zero;
    }

    private static void Offer()
    {
        if (_stage != Stage.Sermon) return;
        _stage = Stage.Offered;
        _stageAt = Time.unscaledTime;
        if (_choices != null) _choices.SetActive(true);
        VanceTripUi.ClearLines();
        VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(LineSacrament), 5f);
        VanceQuestUi.Whisper();
        Mod.Log("Vance trips: the sacrament is taken; the bell and the snuffer light up.");
    }

    /// <summary>A choice from this tripper: asks the host, which keeps the first one for the world.</summary>
    internal static void Choose(int choice, string how)
    {
        // Once the world's choice plays (or played), nothing interrupts it; the console may skip only the sacrament.
        if (_stage == Stage.Playing || _stage == Stage.Done || (_stage != Stage.Offered && how != "console"))
        {
            Mod.Log("Vance trips: choice " + choice + " ignored (" + how + "), the stage is " + _stage + ".");
            return;
        }
        _stage = Stage.Waiting;
        _stageAt = Time.unscaledTime;
        Mod.Log("Vance trips: this tripper chooses " + (choice == 1 ? "Wake them" : "Let them sleep") + " (" + how + ").");
        VanceStory.Request("choice", choice, (ok, reason) =>
        {
            if (ok) Mod.Log("Vance trips: the host answered the choice: " + reason + ".");
            else
            {
                Mod.Warn("Vance trips: the host refused the choice: " + reason + ".");
                if (_stage == Stage.Waiting) _stage = Stage.Offered;
            }
        });
    }

    // Every head in the church snaps round to the player and stays on them, further than a neck goes; the bodies on the
    // pews never move. The three at the altar turn whole.
    private static void Watch(Vector3 player)
    {
        float snap = 700f * Time.deltaTime;
        foreach (var member in Congregation)
        {
            if (member == null) continue;
            float yaw = Towards(member.localPosition, player) - member.localEulerAngles.y;
            foreach (string part in new[] { "Face", "Hood" })
            {
                var head = member.Find(part);
                if (head != null) head.localRotation = Quaternion.RotateTowards(head.localRotation, Quaternion.Euler(0f, yaw, 0f), snap);
            }
        }
        foreach (string name in new[] { "King", "Goblin" })
        {
            var one = _root!.Find(name);
            if (one != null) one.localRotation = Quaternion.RotateTowards(one.localRotation, Quaternion.Euler(0f, Towards(one.localPosition, player), 0f), snap);
        }
        if (_vance == null) return;
        _vanceYaw = Mathf.MoveTowardsAngle(_vanceYaw, Towards(_vance.transform.localPosition, player), snap);
        _vance.transform.localRotation = Quaternion.Euler(0f, _vanceYaw, 0f);
    }

    private static float Towards(Vector3 from, Vector3 to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;

    // Per frame: the sermon as the player comes near, and the stored choice playing out for everyone in the church.
    private static void Step()
    {
        if (_root == null || !PlayerSingleton<PlayerMovement>.InstanceExists) return;
        var feet = _root.InverseTransformPoint(PlayerSingleton<PlayerMovement>.Instance.transform.position);
        if (!_preached && feet.z > 9f)
        {
            _preached = true;
            VanceJuiceMoments.Seen();
            VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(LineSermon1), 3f);
            VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(LineSermon2), 4.5f);
        }
        if (_preached && _stage != Stage.Playing && _stage != Stage.Done) Watch(feet);
        var chosen = VanceStory.Chosen;
        if (chosen != VanceStory.Choice.None && _played == VanceStory.Choice.None && _stage != Stage.Done)
        {
            _played = chosen;
            _stage = Stage.Playing;
            _stageAt = Time.unscaledTime;
            if (_choices != null) _choices.SetActive(false);
            VanceTripUi.ClearLines();
            VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(chosen == VanceStory.Choice.WakeThem ? LineWoken : LineAsleep), 3.5f);
            if (chosen == VanceStory.Choice.LetThemSleep && _vance != null) _snore = VanceTripKit.Play("snore", _vance.transform, new Vector3(0f, 1.2f, 0f), .9f, true);
            _landed = false;
            if (chosen == VanceStory.Choice.WakeThem)
            {
                VanceTripKit.Play("horror tremolo", _root, null, .9f, false);
                VanceJuiceMoments.Risen();
            }
            Mod.Log("Vance trips: the church plays the choice " + chosen + ".");
        }
        if (_stage != Stage.Playing) return;
        float age = Time.unscaledTime - _stageAt;
        if (_played == VanceStory.Choice.WakeThem)
        {
            for (int i = 0; i < Congregation.Count; i++)
            {
                var member = Congregation[i];
                if (member == null) continue;
                float t = Mathf.Clamp01((age - i * .35f) / 3.5f);
                var p = member.localPosition;
                member.localPosition = new Vector3(p.x, Mathf.Lerp(0f, 8f, t * t), p.z);
                member.localRotation = Quaternion.Euler(0f, t * 540f, 0f);
                if (t >= 1f) member.gameObject.SetActive(false);
            }
        }
        else if (_vance != null)
        {
            // He lies down where he preached: a slow topple onto his back.
            float t = Mathf.Clamp01(age / 2.5f);
            _vance.transform.localRotation = Quaternion.Euler(-88f * t * t, _vanceYaw, 0f);
            if (t >= 1f && !_landed)
            {
                _landed = true;
                VanceJuiceMoments.Toppled(_vance.transform.position);
            }
        }
        if (age > 8f)
        {
            _stage = Stage.Done;
            VanceTrips.Finish("the choice was played");
        }
    }
}
