using Based.Content.MotelRoom;
using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Tools;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Sewer;

// The breakthrough of the north hall and of the mushroom room. On the order day charges hang on the marked wall, wired to a
// detonator on the foreman table. The player who presses it starts a countdown for everyone; the host then opens the first
// night of the build at once. Nobody has to: the crew does the same work during the next night. Everything here is each
// peer own scenery; only the lit fuse goes through the save state (fact "blast.<upgrade>").
internal static class SewerBlast
{
    private const float Countdown = 5f, ClearOf = 3.6f, HearsIt = 60f;
    private const string Kind = "sewer-blast";

    private sealed record Wall(string UpgradeId, Vector3 Out, Vector3 Middle, Vector3[] Charges);

    // Out points from the wall into the office. The charges sit in the corners of the marked opening and one low in its middle.
    private static readonly Wall[] Walls =
    {
        new(SewerDefinition.HallId, Vector3.back, new Vector3((SewerHall.DoorWest + SewerHall.DoorEast) / 2f, -8f, SewerHall.OfficeNorth), new[]
        {
            new Vector3(49.95f, -7.35f, SewerHall.OfficeNorth), new Vector3(52.25f, -7.35f, SewerHall.OfficeNorth), new Vector3(51.1f, -8f, SewerHall.OfficeNorth),
            new Vector3(49.95f, -8.55f, SewerHall.OfficeNorth), new Vector3(52.25f, -8.55f, SewerHall.OfficeNorth)
        }),
        new(SewerDefinition.RoomId, Vector3.right, new Vector3(SewerHall.OfficeWest, -8f, (SewerChamber.DoorSouth + SewerChamber.DoorNorth) / 2f), new[]
        {
            new Vector3(SewerHall.OfficeWest, -7.35f, SewerChamber.DoorSouth + .2f), new Vector3(SewerHall.OfficeWest, -7.35f, SewerChamber.DoorNorth - .2f),
            new Vector3(SewerHall.OfficeWest, -8.55f, SewerChamber.DoorSouth + .2f), new Vector3(SewerHall.OfficeWest, -8.55f, SewerChamber.DoorNorth - .2f)
        })
    };

    private static readonly List<(Light Light, GameObject Eye)> Blinks = new();
    private static readonly List<Transform> Chunks = new();
    private static GameObject? _scene;
    private static Transform? _plunger;
    private static Wall? _wall;
    private static float _litAt = -1f, _nextLook, _nextBeep, _blinkUntil, _dustUntil, _nextDust, _blownAt = -100f, _nextCheck, _plungerUp;
    private static bool _litHere;
    private static string _refusal = "";
    private static Vector3 _dustAt;

    internal static void Listen() => VanceStory.Handle(Kind, (_, player, arg) => LightFuse(player, arg));

    /// <summary>This build starts with a wall that can be blown.</summary>
    internal static bool Blasts(string upgradeId) => WallOf(upgradeId) != null;

    /// <summary>A wall came down a moment ago, so the morning noise of the building site stays away.</summary>
    internal static bool JustBlew => Time.unscaledTime - _blownAt < 8f;

    private static Wall? WallOf(string upgradeId) => Walls.FirstOrDefault(w => w.UpgradeId == upgradeId);

    private static bool Ready(string upgradeId)
    {
        var state = Mod.Engine.GetUpgrade(SewerDefinition.BaseId, upgradeId);
        return state.Stage == UpgradeStage.Constructing && state.CompletedCycles == 0;
    }

    private static string Fact(string upgradeId) => "blast." + upgradeId;

    internal static void Tick()
    {
        TickDust();
        if (_litAt >= 0f) { Burn(); return; }
        if (_plungerUp < 1f) MovePlunger(1f);
        if (Time.unscaledTime < _nextLook) { Blink(1.2f, false); return; }
        _nextLook = Time.unscaledTime + .2f;
        var wall = Walls.FirstOrDefault(w => Ready(w.UpgradeId));
        if (wall != _wall || wall != null && _scene == null)
        {
            Clear(wall == null ? "no wall waits for a blast" : "the wall of " + wall.UpgradeId + " is next");
            _wall = wall;
            if (wall != null) Build(wall);
        }
        if (wall == null) return;
        if (Mod.Engine.GetFact(Fact(wall.UpgradeId)).Value == 0) return;
        if (NativeBus.IsHost && !_litHere)
        {
            // Saved while the fuse burned: the wall still stands, so the players light it again.
            var reset = Mod.Engine.SetFact(Fact(wall.UpgradeId), 0);
            Mod.Log("Sewer blast: a fuse left over in the save is out again (" + reset.Reason + ").");
            Mod.Changed();
            return;
        }
        Begin();
    }

    // ---- the fuse -------------------------------------------------------------------------------------------------

    // Host: a player pressed the detonator.
    private static (bool Ok, string Reason) LightFuse(string playerId, int index)
    {
        if (index < 0 || index >= Walls.Length) return (false, "unknown-wall");
        var wall = Walls[index];
        if (!Ready(wall.UpgradeId)) return (false, "not-waiting");
        if (_litAt >= 0f || Mod.Engine.GetFact(Fact(wall.UpgradeId)).Value != 0) return (false, "already-lit");
        string refusal = Refusal(wall);
        if (refusal.Length > 0) return (false, refusal);
        var set = Mod.Engine.SetFact(Fact(wall.UpgradeId), 1);
        if (!set.Applied) return (false, set.Reason);
        _litHere = true;
        Mod.Log("Sewer blast: " + playerId + " pressed the detonator for " + wall.UpgradeId + "; " + Countdown.ToString("0") + " s to the bang.");
        Mod.Changed();
        return (true, "lit");
    }

    // Why the wall may not go now, in the player words; empty when it may.
    private static string Refusal(Wall wall)
    {
        var site = Mod.Sites.First(s => s.Base.Id == SewerDefinition.BaseId);
        if (Mod.BlockingItems(site, wall.UpgradeId).Length > 0) return Text.T("Clear the red walls first");
        var players = Player.PlayerList;
        for (int i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player == null || !player.Health.IsAlive) continue;
            if (Vector3.Distance(player.transform.position + Vector3.up, wall.Middle) < ClearOf) return Text.T("Someone is too close to the wall");
        }
        return "";
    }

    private static string Prompt()
    {
        if (_wall == null || _litAt >= 0f) return "";
        // The check looks at every item on the wall, so a hover does not run it every frame.
        if (Time.unscaledTime >= _nextCheck)
        {
            _nextCheck = Time.unscaledTime + .4f;
            _refusal = Refusal(_wall);
        }
        return _refusal.Length > 0 ? _refusal : Text.T("Blow the wall");
    }

    private static void Press()
    {
        if (_wall == null || _litAt >= 0f) return;
        VanceJuice.Sound(SewerHall.TableFace, .9f, "Small_Hand_Bar_Clamp_Squeeze_Trigger_Single_01", "Small_Hand_Bar_Clamp_Squeeze_Trigger_Single_02");
        VanceJuice.Kick(1.6f);
        VanceStory.Request(Kind, Array.IndexOf(Walls, _wall), (ok, reason) =>
        {
            if (ok) return;
            _nextCheck = 0f;
            Mod.Log("Sewer blast: the detonator did nothing (" + reason + ").");
        });
    }

    private static void Begin()
    {
        _litAt = Time.unscaledTime;
        _nextBeep = 0f;
        VanceJuice.Sound(SewerHall.TableFace, 1f, "Metal impact 2");
        VanceJuice.Sound(_wall!.Middle, .8f, "Electricity spark 1", "Electricity spark 2");
        SewerCrew.Instance.TakeCover(Countdown + .7f);
        // The rubble is made now, so nothing has to load in the moment of the bang.
        PrepareChunks(_wall);
        Mod.Log("Sewer blast: the fuse of " + _wall.UpgradeId + " burns.");
    }

    private static void Burn()
    {
        var wall = _wall!;
        float age = Time.unscaledTime - _litAt, left = Countdown - age;
        MovePlunger(0f);
        bool open = !Ready(wall.UpgradeId);
        if (left > 0f && !open)
        {
            if (age >= _nextBeep)
            {
                float gap = Mathf.Lerp(.09f, .62f, left / Countdown);
                _nextBeep = age + gap;
                _blinkUntil = Time.unscaledTime + gap * .5f;
                VanceJuice.Hit(wall.Middle, 1f, Mathf.Lerp(1.35f, 1f, left / Countdown), VanceTripKit.Clip("Microwave_Oven_Small_Single_Beep_01"), 40f);
                VanceJuice.Shake(.05f * VanceJuice.Closeness(wall.Middle, 12f));
            }
            Blink(0f, Time.unscaledTime < _blinkUntil);
            return;
        }
        Bang(wall);
        SewerCrew.Instance.Gesture("Flinch_Backward");
        _litAt = -1f;
        _wall = null;
        if (!NativeBus.IsHost) return;
        _litHere = false;
        // The world changes under the flash and the first dust; the pictures of the bang get one frame before the work.
        VanceJuice.After(.06f, "the wall opens", () => Open(wall));
    }

    private static void Open(Wall wall)
    {
        var opened = Mod.Engine.OpenFirstNight(SewerDefinition.BaseId, wall.UpgradeId);
        var reset = Mod.Engine.SetFact(Fact(wall.UpgradeId), 0);
        if (opened.Applied) Mod.Log("Sewer blast: the wall of " + wall.UpgradeId + " is open; the first night of the build is done.");
        else Mod.Warn("Sewer blast: the wall of " + wall.UpgradeId + " was not opened by the blast: " + opened.Reason + " (fuse " + reset.Reason + ").");
        Mod.Changed();
    }

    // ---- the bang -------------------------------------------------------------------------------------------------

    private static void Bang(Wall wall)
    {
        _blownAt = Time.unscaledTime;
        var at = wall.Middle + wall.Out * .3f;
        float near = VanceJuice.Closeness(at, HearsIt * .45f);
        VanceJuice.Hit(at, 1f, .8f, VanceTripKit.Clip("hq-explosion-6288"), HearsIt);
        VanceJuice.Hit(at, 1f, 1f, VanceSounds.ClipOf(VanceSounds.Kind.Boom), HearsIt);
        Mod.Log("Sewer blast: bang at " + wall.UpgradeId + " (" + Chunks.Count + " bricks, closeness " + near.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ").");
        Flash(at);
        FlyChunks(wall);
        if (_scene != null) Object.Destroy(_scene);
        _scene = null;
        _plunger = null;
        Blinks.Clear();
        if (near <= 0f) return;
        SewerDust.Blast(wall.Middle, wall.Out);
        VanceJuice.Kick(-10f * near, 3f * near, 7f * near);
        VanceJuice.Punch(24f * near);
        VanceJuice.Shake(near);
        VanceJuice.Burst(VanceJuice.Dirt.Sparks, at, 2.4f, 2f, wall.Out);
        var along = Vector3.Cross(Vector3.up, wall.Out);
        for (int i = 0; i < 9; i++)
        {
            var spot = at + along * UnityEngine.Random.Range(-1.3f, 1.3f) + Vector3.up * UnityEngine.Random.Range(-.8f, 1f) + wall.Out * (i * .28f);
            float scale = UnityEngine.Random.Range(2.2f, 3.4f);
            VanceJuice.After(i * .07f, "the dust of the blast", () =>
            {
                VanceJuice.Burst(VanceJuice.Dirt.Mortar, spot, scale, 7f, wall.Out);
                if (scale > 2.8f) VanceJuice.Burst(VanceJuice.Dirt.Smoke, spot, scale * .7f, 7f);
            });
        }
        VanceJuice.After(.1f, "dirt on the lens", () => VanceJuice.Splat(new Color(.27f, .22f, .16f, .85f), near > .6f ? 16 : 7, near > .6f ? 1.2f : .8f));
        // The ears close for a moment, then the rubble is heard settling.
        if (near > .45f) VanceJuice.After(.45f, "ringing ears", () => VanceJuice.Hush(1.1f));
        for (int i = 0; i < 5; i++)
            VanceJuice.After(1.7f + i * .42f, "settling rubble", () =>
            {
                VanceJuice.Sound(at, .55f, VanceSounds.Kind.Thud, UnityEngine.Random.Range(.8f, 1.3f));
                VanceJuice.Burst(VanceJuice.Dirt.Dust, at + along * UnityEngine.Random.Range(-1.2f, 1.2f) + Vector3.up * .9f, 1f, 4f);
            });
        _dustAt = wall.Middle;
        _dustUntil = Time.unscaledTime + 24f;
        _nextDust = Time.unscaledTime + 1f;
    }

    // One hard light that dies within a third of a second.
    private static void Flash(Vector3 at)
    {
        var holder = new GameObject("Based_SewerBlastFlash");
        var lamp = VanceTripKit.Lamp(holder.transform, "Flash", at, new Color(1f, .82f, .55f), 22f, 14f);
        for (int i = 1; i <= 8; i++)
        {
            float power = 14f * Mathf.Pow(1f - i / 8f, 2f);
            VanceJuice.After(i * .045f, "the flash", () => { if (lamp != null) lamp.intensity = power; });
        }
        Object.Destroy(holder, .5f);
    }

    // The hole keeps smoking while the crew goes in.
    private static void TickDust()
    {
        if (Time.unscaledTime >= _dustUntil || Time.unscaledTime < _nextDust) return;
        float left = (_dustUntil - Time.unscaledTime) / 24f;
        _nextDust = Time.unscaledTime + Mathf.Lerp(2.6f, .8f, left);
        var spot = _dustAt + new Vector3(UnityEngine.Random.Range(-.9f, .9f), UnityEngine.Random.Range(-.7f, .9f), UnityEngine.Random.Range(-.4f, .4f));
        VanceJuice.Burst(VanceJuice.Dirt.Dust, spot, Mathf.Lerp(.8f, 2.2f, left), 6f);
        SewerDust.Puff(spot, new Vector3(UnityEngine.Random.Range(-.4f, .4f), .1f, UnityEngine.Random.Range(-.4f, .4f)), .5f, Mathf.Lerp(1.4f, 2.6f, left), 6f, new Color(.23f, .195f, .155f, .3f * left));
    }

    private static void PrepareChunks(Wall wall)
    {
        DropChunks();
        for (int i = 0; i < 34; i++)
        {
            var along = Vector3.Cross(Vector3.up, wall.Out);
            var at = wall.Middle + along * UnityEngine.Random.Range(-1.35f, 1.35f) + Vector3.up * UnityEngine.Random.Range(-.85f, 1f) + wall.Out * .15f;
            var brick = SecretDAssets.Spawn("tunnel", "tunnel_lastbrick_" + (1 + i % 6), null, at, UnityEngine.Random.rotation);
            if (brick == null) continue;
            brick.SetActive(false);
            Chunks.Add(brick.transform);
        }
        if (Chunks.Count == 0) Mod.Warn("Sewer blast: the brick models are missing; the wall goes without flying bricks.");
    }

    private static void FlyChunks(Wall wall)
    {
        var along = Vector3.Cross(Vector3.up, wall.Out);
        for (int i = 0; i < Chunks.Count; i++)
        {
            var brick = Chunks[i];
            if (brick == null) continue;
            brick.gameObject.SetActive(true);
            var speed = wall.Out * UnityEngine.Random.Range(2.2f, 8.5f) + along * UnityEngine.Random.Range(-2.4f, 2.4f) + Vector3.up * UnityEngine.Random.Range(.4f, 4.2f);
            VanceJuice.ThrowBlock(brick, speed, SewerHall.Floor, UnityEngine.Random.Range(14f, 24f), i % 4 == 0 ? .5f : 0f, "Cardboard impact 1", "Metal impact 1");
        }
        Chunks.Clear();
    }

    private static void DropChunks()
    {
        foreach (var chunk in Chunks) if (chunk != null) Object.Destroy(chunk.gameObject);
        Chunks.Clear();
    }

    // ---- the scenery ----------------------------------------------------------------------------------------------

    private static void Build(Wall wall)
    {
        _scene = new GameObject("Based_SewerBlast");
        var root = _scene.transform;
        var source = BombModel();
        var red = VanceTripKit.Glow("blast-eye", new Color(1f, .08f, .04f), 3.5f);
        var cable = VanceTripKit.Mat("blast-cable", new Color(.05f, .05f, .05f), .3f);
        foreach (var at in wall.Charges)
        {
            var spot = at + wall.Out * .06f;
            Charge(root, source, spot, wall.Out);
            var eye = VanceTripKit.Box(root, "Eye", spot + wall.Out * .07f + Vector3.up * .05f, Vector3.one * .038f, red, false);
            var light = VanceTripKit.Lamp(root, "Eye light", spot + wall.Out * .16f + Vector3.up * .05f, new Color(1f, .12f, .06f), 2.4f, 1.4f);
            Blinks.Add((light, eye));
        }
        // From charge to charge, down the wall and over the floor to the table.
        for (int i = 1; i < wall.Charges.Length; i++) Cable(root, wall.Charges[i - 1] + wall.Out * .02f, wall.Charges[i] + wall.Out * .02f, .05f, cable);
        var last = wall.Charges[wall.Charges.Length - 1] + wall.Out * .03f;
        var foot = new Vector3(last.x, SewerHall.Floor + .012f, last.z);
        float top = TableTop();
        var box = new Vector3(SewerHall.TableFace.x + .32f, top, SewerHall.TableFace.z + .12f);
        var under = new Vector3(box.x, SewerHall.Floor + .012f, box.z + .42f);
        Cable(root, last, foot, 0f, cable);
        Cable(root, foot, new Vector3(foot.x + (under.x - foot.x) * .5f, foot.y, foot.z + (under.z - foot.z) * .35f), 0f, cable);
        Cable(root, new Vector3(foot.x + (under.x - foot.x) * .5f, foot.y, foot.z + (under.z - foot.z) * .35f), under, 0f, cable);
        Cable(root, under, new Vector3(box.x, top + .03f, box.z + .4f), 0f, cable);
        Cable(root, new Vector3(box.x, top + .03f, box.z + .4f), box + new Vector3(0f, .03f, .05f), 0f, cable);
        Detonator(root, box);
        Mod.Log("Sewer blast: " + wall.Charges.Length + " charges hang on the wall of " + wall.UpgradeId + (source != null ? "" : " (boxes: the game bomb was not found)") + "; the detonator is on the table.");
    }

    // The bomb the game itself puts under the manor.
    private static GameObject? BombModel()
    {
        foreach (var place in Resources.FindObjectsOfTypeAll<BombPlantLocation>())
            if (place != null && place.BombModel != null) return place.BombModel;
        VanceTripKit.WarnOnce("sewer-bomb", "Sewer blast: no bomb of the game to copy; the charges are plain boxes.");
        return null;
    }

    private static void Charge(Transform root, GameObject? source, Vector3 at, Vector3 outward)
    {
        const float wide = .26f;
        if (source != null)
        {
            var copy = VanceTripKit.CopyVisual(source, root, "Charge", false, inactive: true);
            if (copy != null && Extent(copy, out var bounds) && bounds.size.magnitude > .001f)
            {
                float scale = wide / Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                copy.transform.localScale *= scale;
                // The thinnest side lies on the wall.
                var thin = bounds.size.x < bounds.size.y && bounds.size.x < bounds.size.z ? Vector3.right : bounds.size.y < bounds.size.z ? Vector3.up : Vector3.forward;
                copy.transform.rotation = Quaternion.AngleAxis(UnityEngine.Random.Range(-7f, 7f), outward) * Quaternion.FromToRotation(thin, outward) * copy.transform.rotation;
                if (Extent(copy, out bounds)) copy.transform.position += at - bounds.center;
                Tape(root, at, outward);
                return;
            }
            if (copy != null) Object.Destroy(copy);
        }
        var side = Vector3.Cross(Vector3.up, outward);
        var stick = VanceTripKit.Mat("blast-stick", new Color(.55f, .1f, .07f), .25f);
        for (int i = -1; i <= 1; i++) VanceTripKit.Box(root, "Stick", at + side * (i * .055f), new Vector3(.045f, .24f, .045f), stick, false);
        Tape(root, at, outward);
    }

    private static void Tape(Transform root, Vector3 at, Vector3 outward)
    {
        var tape = VanceTripKit.Mat("blast-tape", new Color(.42f, .43f, .45f), .45f);
        foreach (float turn in new[] { 24f, -21f })
            VanceTripKit.Box(root, "Tape", at - outward * .045f, new Vector3(.46f, .045f, .006f), tape, false,
                Quaternion.LookRotation(outward) * Quaternion.Euler(0f, 0f, turn));
    }

    private static bool Extent(GameObject model, out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) bounds = renderer.bounds;
            else bounds.Encapsulate(renderer.bounds);
            any = true;
        }
        return any;
    }

    // A cable as short straight pieces; with sag it hangs through between its ends.
    private static void Cable(Transform root, Vector3 from, Vector3 to, float sag, Material material)
    {
        int pieces = sag > 0f ? 6 : 1;
        var last = from;
        for (int i = 1; i <= pieces; i++)
        {
            float t = i / (float)pieces;
            var next = Vector3.Lerp(from, to, t) + Vector3.down * (sag * 4f * t * (1f - t));
            var way = next - last;
            if (way.sqrMagnitude > .000001f)
                VanceTripKit.Box(root, "Cable", (last + next) / 2f, new Vector3(.014f, .014f, way.magnitude + .008f), material, false, Quaternion.LookRotation(way));
            last = next;
        }
    }

    private static float TableTop()
    {
        var face = SewerHall.TableFace;
        var hits = Physics.RaycastAll(new Vector3(face.x + .32f, face.y + .9f, face.z + .12f), Vector3.down, 1.6f, ~0, QueryTriggerInteraction.Ignore);
        float top = float.MinValue;
        for (int i = 0; i < hits.Length; i++)
            if (hits[i].point.y < face.y + .5f && hits[i].collider.GetComponentInParent<Player>() == null) top = Mathf.Max(top, hits[i].point.y);
        return top > SewerHall.Floor + .4f ? top : face.y;
    }

    // The old kind with a T handle: pressed down it closes the circuit.
    private static void Detonator(Transform root, Vector3 at)
    {
        var wood = VanceTripKit.Mat("blast-box", new Color(.36f, .07f, .05f), .2f);
        var steel = VanceTripKit.Mat("blast-steel", new Color(.55f, .56f, .58f), .6f);
        var grip = VanceTripKit.Mat("blast-grip", new Color(.12f, .08f, .05f), .3f);
        VanceTripKit.Box(root, "Detonator", at + Vector3.up * .085f, new Vector3(.17f, .17f, .13f), wood, false);
        VanceTripKit.Box(root, "Detonator lid", at + Vector3.up * .173f, new Vector3(.18f, .012f, .14f), steel, false);
        VanceTripKit.Box(root, "Detonator foot", at + Vector3.up * .006f, new Vector3(.18f, .012f, .14f), steel, false);
        var plunger = new GameObject("Plunger");
        plunger.transform.SetParent(root, false);
        plunger.transform.localPosition = at + Vector3.up * .18f;
        VanceTripKit.Box(plunger.transform, "Rod", Vector3.up * .05f, new Vector3(.016f, .13f, .016f), steel, false);
        VanceTripKit.Box(plunger.transform, "Handle", Vector3.up * .118f, new Vector3(.15f, .024f, .028f), grip, false);
        _plunger = plunger.transform;
        _plungerUp = 1f;
        VanceTripKit.Interact(root, "Sewer detonator", at + Vector3.up * .16f, new Vector3(.34f, .4f, .34f), Prompt, Press, () => _litAt < 0f && _refusal.Length == 0, 2.6f);
    }

    private static void MovePlunger(float to)
    {
        if (_plunger == null || Mathf.Approximately(_plungerUp, to)) return;
        float next = Mathf.MoveTowards(_plungerUp, to, Time.unscaledDeltaTime * 9f);
        _plunger.localPosition += Vector3.up * ((next - _plungerUp) * .1f);
        _plungerUp = next;
    }

    // Waiting, the lights wink in turn; on the burning fuse all blink together with the beep.
    private static void Blink(float period, bool on)
    {
        for (int i = 0; i < Blinks.Count; i++)
        {
            var (light, eye) = Blinks[i];
            if (light == null || eye == null) continue;
            bool lit = period > 0f ? Mathf.Repeat(Time.unscaledTime + i * period / Blinks.Count, period) < .3f : on;
            if (light.enabled != lit) light.enabled = lit;
            if (eye.activeSelf != lit) eye.SetActive(lit);
            light.intensity = period > 0f ? 2.2f : 4.5f;
        }
    }

    private static void Clear(string why)
    {
        if (_scene != null)
        {
            Object.Destroy(_scene);
            Mod.Log("Sewer blast: charges and detonator are gone (" + why + ").");
        }
        _scene = null;
        _plunger = null;
        Blinks.Clear();
        DropChunks();
    }

    internal static void Reset()
    {
        Clear("the scene is left");
        _wall = null;
        _litAt = -1f;
        _litHere = false;
        _dustUntil = 0f;
        _nextLook = 0f;
        _blownAt = -100f;
        _refusal = "";
    }

#if DEBUG
    internal static string DebugPress()
    {
        if (_wall == null) return "no wall waits for a blast";
        _nextCheck = 0f;
        string prompt = Prompt();
        Press();
        return "detonator pressed (prompt was " + prompt + ")";
    }

    internal static string Describe() => "wall " + (_wall?.UpgradeId ?? "none") + ", scenery " + (_scene != null) + ", lights " + Blinks.Count + ", fuse " +
        (_litAt >= 0f ? "burns" : "out") + ", facts " + string.Join(" ", Mod.Engine.FactsStartingWith("blast.").Select(f => f.Key + "=" + f.Value));
#endif
}
