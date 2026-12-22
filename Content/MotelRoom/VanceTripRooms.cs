using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Four rooms behind the corridor's doors (VanceTripMotel):
// - Dealer: Benji bags what he deals here, still moving, and holds a bag out. Taking it brings the next wave of the trip.
// - Bathroom: somebody lies in a tub of black broth and breathes. The mirror shows the player too late, and then somebody else.
// - Circle: customers sit in the dark and chew. When somebody comes in they all look, and their arms grow towards them.
// - Birthday: 1994. A cake of meat, teeth for candles, guests with the player's face who sing far too slowly.
//
// Room space as in VanceTripMotel: x along the corridor, z into the room, origin on the doorway's floor. The figures of a
// room exist only as long as the player is near its door.
internal static class VanceTripRooms
{
    internal const string TakeBag = "Take the bag", LineFresh = "Fresh today. They still move.", LineFree = "First one's free. You pay with the second.";
    internal const string BlowOut = "Blow out the candles", LineTurn = "Made a wish? Don't turn around.";
    private const string SpeakerBenji = "Benji", Straightforward = "Region_Downtown/ParkingGarage/Outdoor chair prop (1)/outdoor chair";
    private const float Near = 9.5f;

    // ---------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------

    private static GameObject? Put(Transform parent, string group, string name, Vector3 at, Quaternion turn, Vector3? scale = null) =>
        SecretDAssets.Spawn(group, name, parent, parent.TransformPoint(at), parent.rotation * turn, scale);

    private static GameObject? Put(Transform parent, string group, string name, Vector3 at, float yaw = 0f, float scale = 1f) =>
        Put(parent, group, name, at, Quaternion.Euler(0f, yaw, 0f), Vector3.one * scale);

    // Which way somebody on the game's own chair looks, as the yaw it stands with on the map.
    private static float SeatFront(string piece)
    {
        var source = VanceTripPieces.Source(piece);
        var seat = source != null ? source.GetComponentInParent<Il2CppScheduleOne.AvatarFramework.Animation.AvatarSeat>() : null;
        if (seat != null && seat.SittingPoint != null) return seat.SittingPoint.eulerAngles.y;
        VanceTripKit.WarnOnce("seat-front", "Vance trips: the chair has no seat to read its front from; it may stand turned.");
        return 0f;
    }

    private static void Stains(Transform room, string name, Color colour, Vector3 middle, Vector2 area, int count, System.Random rng)
    {
        for (int i = 0; i < count; i++)
        {
            float size = .35f + .75f * (float)rng.NextDouble();
            var at = middle + new Vector3(((float)rng.NextDouble() - .5f) * area.x, .0062f + i * .0005f, ((float)rng.NextDouble() - .5f) * area.y);
            VanceTripKit.Panel(room, "Stain", at, Vector3.up, new Vector2(size, size), VanceTripKit.Stain(name, colour, 3 + i % 4), (float)rng.NextDouble() * 360f);
        }
    }

    // Where the player's feet are in the room's space.
    private static Vector3 Feet(Transform room) =>
        PlayerSingletonMovement() is { } body ? room.InverseTransformPoint(body.position) : new Vector3(0f, 0f, -99f);

    private static Transform? PlayerSingletonMovement() =>
        Il2CppScheduleOne.DevUtilities.PlayerSingleton<PlayerMovement>.InstanceExists ? Il2CppScheduleOne.DevUtilities.PlayerSingleton<PlayerMovement>.Instance.transform : null;

    // What of a room is only there while somebody can see it.
    private static Transform Stage(Transform room)
    {
        var stage = new GameObject("Stage").transform;
        stage.SetParent(room, false);
        return stage;
    }

    private static bool Show(Transform stage, Vector3 feet)
    {
        bool near = feet.sqrMagnitude < Near * Near;
        if (stage.gameObject.activeSelf != near) stage.gameObject.SetActive(near);
        return near;
    }

    private static Material Tiled(string name, float width, float height)
    {
        string key = name + " " + Mathf.RoundToInt(width * 100f) + "x" + Mathf.RoundToInt(height * 100f);
        if (TiledLooks.TryGetValue(key, out var known) && known != null) return known;
        var source = SecretDAssets.MaterialFor(name);
        if (source == null) return VanceTripKit.Mat("tile-standin", new Color(.62f, .68f, .6f), .5f);
        var look = new Material(source) { name = source.name + " " + key };
        foreach (string map in new[] { "_BaseMap", "_BumpMap" })
            if (look.HasProperty(map)) look.SetTextureScale(map, new Vector2(width / TileSize, height / TileSize));
        look.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        TiledLooks[key] = look;
        return look;
    }

    private const float TileSize = 1.2f;
    private static readonly Dictionary<string, Material> TiledLooks = new();

    // ---------------------------------------------------------------------------------------------------------------
    // Benji's shop
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Dealer(Transform room, Light lamp, System.Random rng)
    {
        const float top = .74f;
        var tableAt = new Vector3(1.05f, 0f, 3.55f);
        float Roll(float from, float to) => from + (float)rng.NextDouble() * (to - from);
        Put(room, "motel", "party_table", tableAt);
        VanceTripKit.Blocker(room, "TableBlock", tableAt + Vector3.up * .37f, new Vector3(1.5f, .74f, .8f));
        // One bare lamp hangs low over the goods.
        VanceTripKit.Lamp(room, "ShopLamp", tableAt + new Vector3(0f, 1.35f, -.1f), new Color(.86f, 1f, .58f), 4.2f, 2.3f);

        var stage = Stage(room);
        var moving = new List<(Transform What, Vector3 At, Quaternion Turn, float Phase, float Kick)>();
        void Goods(Transform parent, string group, string name, Vector3 at, float yaw, float scale, float kick)
        {
            var piece = Put(parent, group, name, at, yaw, scale);
            if (piece != null && kick > 0f) moving.Add((piece.transform, piece.transform.localPosition, piece.transform.localRotation, Roll(0f, 9f), kick));
        }
        // The heaps nearest the player's side, the filled bags in rows beside them.
        for (int i = 0; i < 11; i++) Goods(stage, "motel", "finger", tableAt + new Vector3(Roll(-.62f, -.2f), top + .012f + (i % 3) * .012f, Roll(-.3f, .1f)), Roll(0f, 360f), 1f, Roll(.4f, 1f));
        for (int i = 0; i < 5; i++) Goods(stage, "motel", "grub", tableAt + new Vector3(Roll(-.12f, .2f), top + .004f, Roll(-.32f, .05f)), Roll(0f, 360f), Roll(.7f, 1.1f), 1f);
        for (int i = 0; i < 14; i++) Goods(stage, "corner", i % 3 == 0 ? "tooth_molar" : "tooth_incisor", tableAt + new Vector3(Roll(-.3f, .3f), top + .008f, Roll(-.36f, -.1f)), Roll(0f, 360f), 1f, 0f);
        for (int i = 0; i < 6; i++)
        {
            var bagAt = tableAt + new Vector3(.34f + (i % 2) * .19f, top + .02f + i / 4 * .03f, -.24f + (i / 2) * .2f);
            Bagged(stage, bagAt, Quaternion.Euler(90f, Roll(-14f, 14f), 0f), i, moving);
        }
        // His stock: bags on a line behind him, jars on the shelf, and what it was made from on the carpet.
        const float line = 5.05f;
        VanceTripKit.Box(stage, "Line", new Vector3((VanceTripMotel.UnitLeft + VanceTripMotel.UnitRight) / 2f, 2.12f, line), new Vector3(VanceTripMotel.UnitRight - VanceTripMotel.UnitLeft, .008f, .008f), VanceTripKit.Mat("shop-line", new Color(.06f, .05f, .04f), .3f), false);
        for (int i = 0; i < 9; i++)
        {
            float x = VanceTripMotel.UnitLeft + .35f + i * .42f;
            Bagged(stage, new Vector3(x, 1.93f - Roll(0f, .02f), line), Quaternion.Euler(0f, Roll(-24f, 24f), Roll(-6f, 6f)), i, moving);
        }
        var shelfAt = new Vector3(VanceTripMotel.UnitLeft + .3f, 0f, 3.2f);
        Put(room, "corner", "shelf", shelfAt, 90f);
        VanceTripKit.Blocker(room, "ShelfBlock", shelfAt + Vector3.up * .8f, new Vector3(.5f, 1.6f, 1.3f));
        Stains(room, "shop-blood", new Color(.2f, .012f, .01f), new Vector3(.9f, 0f, 2.6f), new Vector2(2.6f, 1.7f), 7, rng);
        // What fell off the table.
        for (int i = 0; i < 5; i++) Goods(stage, "motel", "finger", new Vector3(Roll(-.4f, 1.6f), .012f, Roll(1.2f, 2.9f)), Roll(0f, 360f), 1f, Roll(.2f, .8f));

        var benji = VancePuppet.Of(VanceTripFigures.Find<Il2CppScheduleOne.NPCs.CharacterClasses.Benji>()?.Avatar, stage, tableAt + new Vector3(0f, 0f, .78f), 180f, "Benji");
        var held = new GameObject("HeldBag").transform;
        held.SetParent(stage, false);
        held.localPosition = tableAt + new Vector3(-.1f, 1.12f, -.35f);
        Bagged(held, Vector3.zero, Quaternion.identity, 1, moving);
        bool taken = false, spoke = false;
        float took = 0f;
        VanceTripKit.Interact(held, "Bag", Vector3.zero, new Vector3(.4f, .45f, .4f), () => Text.T(TakeBag), () =>
        {
            taken = true;
            took = Time.time;
            held.gameObject.SetActive(false);
            VanceSounds.Play(VanceSounds.Kind.Gulp, .9f);
            VanceBadTrip.WaveNow("Benji's bag");
            VanceJuice.Punch(9f);
            VanceJuice.Shake(.5f);
            VanceJuice.Splat(new Color(.3f, .02f, .02f), 5, .8f);
            if (benji?.Head != null) VanceJuice.Burst(VanceJuice.Dirt.Blood, benji.Head.position, .7f, 2f, VanceJuice.Eye);
            VanceTripUi.Say(SpeakerBenji, Text.T(LineFree), 3.4f);
            Mod.Log("Vance trips: the player took Benji's bag.");
        });
        VanceTripKit.Play("chew", room, tableAt + Vector3.up, .3f, true);

        VanceTrips.Animate(() =>
        {
            var feet = Feet(room);
            if (!Show(stage, feet)) return;
            float now = Time.time;
            lamp.intensity = Mathf.PerlinNoise(now * 5f, 2.2f) > .3f ? .7f : .1f;
            foreach (var (what, at, turn, phase, kick) in moving)
            {
                if (what == null) continue;
                // Still for a while, then a fit of twitching.
                float fit = Mathf.Max(0f, Mathf.Sin(now * 1.3f + phase * 2f) - .35f) * kick;
                what.localRotation = turn * Quaternion.Euler(0f, Mathf.Sin(now * 31f + phase) * 22f * fit, Mathf.Sin(now * 23f + phase) * 14f * fit);
                what.localPosition = at + new Vector3(0f, Mathf.Abs(Mathf.Sin(now * 27f + phase)) * .008f * fit, 0f);
            }
            if (benji == null) return;
            bool offers = !taken && feet.z > .6f && (feet - tableAt).magnitude < 3.2f;
            var table = room.TransformPoint(tableAt + new Vector3(0f, top + .12f, 0f));
            var side = room.right;
            // Both hands sort; the right one stops when there is somebody to sell to.
            benji.LeftTo = table + side * (-.4f + .16f * Mathf.Sin(now * 2.6f)) + room.up * (.05f * Mathf.Sin(now * 5.2f)) - room.forward * .1f;
            benji.RightTo = offers ? room.TransformPoint(tableAt + new Vector3(-.1f, 1.24f + .02f * Mathf.Sin(now * 1.9f), -.3f)) : table + side * (.35f + .14f * Mathf.Sin(now * 2.1f)) + room.up * (.05f * Mathf.Cos(now * 4.4f));
            benji.Reach = Mathf.MoveTowards(benji.Reach, offers ? 1.55f : 1.15f, Time.deltaTime * .9f);
            benji.LookAt = feet.z > .3f ? VanceJuice.Eye : table;
            benji.SnapEvery = taken ? .12f : feet.z > .3f ? .55f : 1.3f;
            // After the deal his eyes all but burst.
            float burst = taken ? Mathf.Clamp01((now - took) / .5f) : 0f;
            benji.Eyes = Mathf.Lerp(1.15f, 3.1f + .35f * Mathf.Sin(now * 19f), burst);
            benji.NeckLength = 1f + .9f * burst;
            if (offers && !spoke)
            {
                spoke = true;
                benji.Feel("Meth");
                VanceTripUi.Say(SpeakerBenji, Text.T(LineFresh), 3f);
            }
            if (held.gameObject.activeSelf == taken) held.gameObject.SetActive(!taken);
            benji.Draw();
            // The bag hangs from his fingers wherever the arm is.
            if (benji.RightHand != null && !taken)
                held.position = benji.RightHand.position + (benji.RightHand.position - benji.RightHand.parent.position).normalized * .12f - room.up * .1f;
        });
        stage.gameObject.SetActive(false);
    }

    // A clear bag with something in it that would rather be out.
    private static void Bagged(Transform parent, Vector3 at, Quaternion turn, int kind, List<(Transform, Vector3, Quaternion, float, float)> moving)
    {
        var bag = Put(parent, "motel", "bag", at, turn);
        if (bag == null) return;
        foreach (var r in bag.GetComponentsInChildren<MeshRenderer>(true))
        {
            var looks = r.sharedMaterials;
            for (int i = 0; i < looks.Length; i++)
                if (looks[i] != null && looks[i].name.Contains("glass")) looks[i] = _bagLook ??= MotelVanceCorner.JarGlass(r) ?? looks[i];
            r.sharedMaterials = looks;
        }
        var inside = turn * new Vector3(0f, .06f, 0f);
        for (int k = 0; k < 2; k++)
        {
            var piece = Put(parent, "motel", kind % 2 == 0 ? "grub" : "finger", at + inside + turn * new Vector3(-.02f + .04f * k, 0f, 0f), turn * Quaternion.Euler(-80f, 25f - 50f * k, 0f), Vector3.one * .8f);
            if (piece != null) moving.Add((piece.transform, piece.transform.localPosition, piece.transform.localRotation, kind * 1.7f + k, .8f));
        }
    }

    private static Material? _bagLook;

    // ---------------------------------------------------------------------------------------------------------------
    // The bathroom
    // ---------------------------------------------------------------------------------------------------------------

    private const float BathLeft = -1.5f, BathRight = 2.1f, BathDepth = 3.9f, BathHeight = 2.7f;
    private const float GlassHalf = .6f, GlassLow = .3f, GlassHigh = 2.1f;

    // The mirror is a hole in the back wall onto the same room built the other way round, so everything in it is as sharp as
    // the room itself. The one who stands in there copies the player, a little late.
    internal static void Bathroom(Transform room)
    {
        const float middle = (BathLeft + BathRight) / 2f, width = BathRight - BathLeft;
        VanceTripKit.Box(room, "BackLeft", new Vector3((BathLeft - GlassHalf) / 2f, BathHeight / 2f, BathDepth + .01f), new Vector3(-GlassHalf - BathLeft, BathHeight, .02f), Tiled("motel_tile", -GlassHalf - BathLeft, BathHeight));
        VanceTripKit.Box(room, "BackRight", new Vector3((BathRight + GlassHalf) / 2f, BathHeight / 2f, BathDepth + .01f), new Vector3(BathRight - GlassHalf, BathHeight, .02f), Tiled("motel_tile", BathRight - GlassHalf, BathHeight));
        VanceTripKit.Box(room, "BackLow", new Vector3(0f, GlassLow / 2f, BathDepth + .01f), new Vector3(GlassHalf * 2f, GlassLow, .02f), Tiled("motel_tile", GlassHalf * 2f, GlassLow));
        VanceTripKit.Box(room, "BackHigh", new Vector3(0f, (GlassHigh + BathHeight) / 2f, BathDepth + .01f), new Vector3(GlassHalf * 2f, BathHeight - GlassHigh, .02f), Tiled("motel_tile", GlassHalf * 2f, BathHeight - GlassHigh));
        VanceTripKit.Blocker(room, "BackBlock", new Vector3(middle, BathHeight / 2f, BathDepth + .1f), new Vector3(width, BathHeight, .2f));
        Put(room, "motel", "mirror_frame", new Vector3(0f, (GlassLow + GlassHigh) / 2f, BathDepth), Quaternion.Euler(0f, 180f, 0f), new Vector3(GlassHalf * 2f / .9f, (GlassHigh - GlassLow) / 1.3f, 1f));

        var bath = new GameObject("Bath").transform;
        bath.SetParent(room, false);
        Fill(bath);
        // In the mirror the door is shut, whatever it is out here.
        var other = Object.Instantiate(bath.gameObject, room).transform;
        other.name = "Mirrored";
        other.localPosition = new Vector3(0f, 0f, BathDepth * 2f);
        other.localRotation = Quaternion.identity;
        other.localScale = new Vector3(1f, 1f, -1f);
        foreach (var collider in other.GetComponentsInChildren<Collider>(true)) Object.Destroy(collider);
        VanceTripKit.Box(other, "Front", new Vector3(middle, BathHeight / 2f, -.01f), new Vector3(width, BathHeight, .02f), Tiled("motel_tile", width, BathHeight), false);
        VanceTripKit.Box(other, "ShutDoor", new Vector3(0f, 1.06f, .02f), new Vector3(1.07f, 2.12f, .05f), VanceTripKit.GameMat("wood_mediumbrown", () => VanceTripKit.Mat("motel-trim", new Color(.22f, .14f, .09f), .2f)), false);
        VanceTripKit.Blocker(room, "Left", new Vector3(BathLeft - .1f, BathHeight / 2f, BathDepth / 2f), new Vector3(.2f, BathHeight, BathDepth));
        VanceTripKit.Blocker(room, "Right", new Vector3(BathRight + .1f, BathHeight / 2f, BathDepth / 2f), new Vector3(.2f, BathHeight, BathDepth));
        VanceTripKit.Blocker(room, "TubBlock", TubAt + Vector3.up * .37f, new Vector3(.85f, .74f, 1.86f));

        var lamps = new List<Light>
        {
            VanceTripKit.Lamp(room, "BathLamp", new Vector3(.2f, 2.3f, 1.9f), new Color(.72f, 1f, .78f), 6f, 1.5f),
            VanceTripKit.Lamp(room, "MirrorLamp", new Vector3(.2f, 2.3f, BathDepth * 2f - 1.9f), new Color(.72f, 1f, .78f), 6f, 1.5f),
        };
        VanceTripKit.Play("Factory_Ambience_Low_Pulsating_Tone_02", room, new Vector3(middle, 1f, 2.6f), .25f, true);

        var stage = Stage(room);
        var bather = VanceTripFigures.Pick(new System.Random(1994), 1).FirstOrDefault()?.Avatar;
        var tubs = new List<(VancePuppet Body, bool Mirrored)>();
        foreach (bool mirrored in new[] { false, true })
        {
            var body = VancePuppet.Of(bather, stage, Vector3.zero, 0f, mirrored ? "Bather in the mirror" : "Bather", VanceTripKit.Pose.Straight, scale: .96f);
            if (body != null) tubs.Add((body, mirrored));
        }
        var broths = new[] { bath, other }.Select(b => VanceTripKitFind(b, "tub_broth")).Where(b => b != null).Select(b => (b!, b!.localPosition)).ToList();
        var player = Player.Local != null ? Player.Local.Avatar : null;
        var twin = VancePuppet.Of(player, stage, new Vector3(0f, 0f, BathDepth * 2f - 1f), 180f, "Reflection");
        var mirror = twin != null && player != null ? new Reflection(room, player, twin) : null;
        float nextBubble = 0f;

        VanceTrips.Animate(() =>
        {
            var feet = Feet(room);
            bool near = Show(stage, feet);
            if (other.gameObject.activeSelf != near) other.gameObject.SetActive(near);
            if (!near)
            {
                mirror?.Leave();
                return;
            }
            float now = Time.time, breath = Mathf.Sin(now * 1.15f);
            float dark = mirror != null ? mirror.Step(feet) : 0f;
            float glow = (Mathf.PerlinNoise(now * 7f, .4f) > .26f ? 1.5f : .5f) * (1f - dark);
            foreach (var lamp in lamps) lamp.intensity = glow;
            foreach (var (broth, at) in broths) broth.localPosition = at + new Vector3(0f, .018f * breath, 0f);
            bool close = feet.z > .2f && (feet - TubAt).magnitude < 1.7f;
            foreach (var (body, mirrored) in tubs)
            {
                // On the back in the broth: feet at the tap, the head on the high end, chest rising with every breath.
                float slope = 27f + 1.6f * breath + (close ? 3f : 0f);
                Vector3 Flip(Vector3 p) => mirrored ? new Vector3(p.x, p.y, BathDepth * 2f - p.z) : p;
                var foot = Flip(TubAt + new Vector3(0f, .16f, -.72f));
                var along = new Vector3(0f, Mathf.Sin(slope * Mathf.Deg2Rad), Mathf.Cos(slope * Mathf.Deg2Rad) * (mirrored ? -1f : 1f));
                var root = body.Body.transform;
                root.position = room.TransformPoint(foot);
                var up = room.TransformDirection(along);
                root.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(room.up, up), up);
                // One arm hangs over the rim, far too long, and comes for whoever stands beside the tub.
                body.Reach = Mathf.MoveTowards(body.Reach, close ? 1.75f : 1.35f, Time.deltaTime * .35f);
                var rim = close ? new Vector3(Mathf.Clamp(feet.x + .15f, -.5f, 1.1f), .85f, Mathf.Clamp(feet.z, 1.6f, 3.6f)) : TubAt + new Vector3(-.62f, .4f, .3f);
                if (mirrored) body.LeftTo = room.TransformPoint(Flip(rim));
                else body.RightTo = room.TransformPoint(rim);
                body.LookAt = close ? room.TransformPoint(Flip(room.InverseTransformPoint(VanceJuice.Eye))) : room.TransformPoint(Flip(TubAt + new Vector3(0f, 3f, -1.2f)));
                body.SnapEvery = close ? .3f : 2.6f;
                body.Eyes = close ? 1.7f : .9f;
                body.Draw();
            }
            if (now < nextBubble) return;
            nextBubble = now + UnityEngine.Random.Range(close ? .5f : 1.6f, close ? 1.4f : 4f);
            VanceJuice.Sound(room.TransformPoint(TubAt + Vector3.up * .6f), .35f, close ? VanceSounds.Kind.Breath : VanceSounds.Kind.Squelch, UnityEngine.Random.Range(.6f, .85f));
        });
        stage.gameObject.SetActive(false);
    }

    private static readonly Vector3 TubAt = new(1.62f, 0f, 2.82f);

    // Everything of the bathroom that has a counterpart in the mirror.
    private static void Fill(Transform bath)
    {
        const float middle = (BathLeft + BathRight) / 2f, width = BathRight - BathLeft;
        VanceTripKit.Box(bath, "Floor", new Vector3(middle, -.095f, BathDepth / 2f), new Vector3(width, .2f, BathDepth), Tiled("motel_tile", width, BathDepth));
        VanceTripKit.Box(bath, "Ceiling", new Vector3(middle, BathHeight + .1f, BathDepth / 2f), new Vector3(width, .2f, BathDepth), VanceTripKit.GameMat("concrete light beige", () => VanceTripKit.Mat("bath-ceiling", new Color(.55f, .55f, .46f), .05f)));
        foreach (float x in new[] { BathLeft - .1f, BathRight + .1f })
            VanceTripKit.Box(bath, "Side", new Vector3(x, BathHeight / 2f, BathDepth / 2f), new Vector3(.2f, BathHeight, BathDepth), Tiled("motel_tile", BathDepth, BathHeight), false);
        foreach (string part in new[] { "tub", "tub_tap", "tub_broth" }) Put(bath, "motel", part, TubAt, 90f, 1.15f);
        // The curtain is drawn back to the tap's end.
        Put(bath, "motel", "curtain", new Vector3(TubAt.x - .46f, .12f, TubAt.z - .62f), Quaternion.Euler(0f, 90f, 0f), new Vector3(.36f, 1.2f, 1.3f));
        VanceTripPieces.Place(bath, "Region_Westville/Tattoo Parlour New/tattoo parlour/Interior/Standalone Sink/standalone sink", new Vector3(BathLeft + .3f, 0f, 2.5f), 90f);
        VanceTripPieces.Tube(bath, new Vector3(.2f, BathHeight, 1.9f), 0f, 1f, new Color(.72f, 1f, .78f), .1f, 0f);
        // What was wiped along the tiles towards the tub.
        for (int i = 0; i < 6; i++)
            VanceTripKit.Panel(bath, "Smear", new Vector3(.2f + i * .16f, .007f + i * .0006f, 1.1f + i * .24f), Vector3.up, new Vector2(.34f + .08f * (i % 3), .62f), VanceTripKit.Stain("bath-smear", new Color(.13f, .015f, .01f), 3 + i % 3), 200f + i * 9f);
    }

    private static Transform? VanceTripKitFind(Transform root, string part)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == "Based_SecretD_" + part) return t;
        Mod.Warn("Vance trips: the bathroom has no " + part + ".");
        return null;
    }

    // The player's figure behind the glass. It repeats what the player's own body did a moment ago. Once somebody has looked
    // long enough it stops, tilts its head, grins, comes up to the glass and puts a hand on it; then the light fails and it
    // is a reflection again.
    private sealed class Reflection
    {
        private const float Late = .38f, LookFor = 4.5f, Turned = 7.5f;
        private readonly Transform _room;
        private readonly Il2CppScheduleOne.AvatarFramework.Avatar _player;
        private readonly VancePuppet _twin;
        private readonly List<(Transform Own, Transform Copy)> _bones = new();
        private readonly Queue<(float At, Vector3 Place, Vector3 Ahead, Vector3 Hips, Quaternion[] Turns)> _seen = new();
        private readonly Transform? _ownHips, _hips;
        private readonly Animator? _animator;
        private AnimatorCullingMode _culling;
        private bool _watching, _grinned;
        private float _looked, _wakes = -1f, _rest;

        internal Reflection(Transform room, Il2CppScheduleOne.AvatarFramework.Avatar player, VancePuppet twin)
        {
            _room = room;
            _player = player;
            _twin = twin;
            _ownHips = VanceTripKit.Bone(player, "Hips");
            _hips = VanceTripKit.Bone(twin.Avatar, "Hips");
            foreach (string name in new[] { "Hips", "Spine", "Spine1", "Spine2", "Neck", "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand", "RightShoulder", "RightArm", "RightForeArm", "RightHand", "LeftUpLeg", "LeftLeg", "LeftFoot", "RightUpLeg", "RightLeg", "RightFoot" })
            {
                var own = VanceTripKit.Bone(player, name);
                var copy = VanceTripKit.Bone(twin.Avatar, name);
                if (own != null && copy != null) _bones.Add((own, copy));
            }
            _animator = player.GetComponentInChildren<Animator>(true);
            Mod.Log("Vance trips: the mirror follows " + _bones.Count + " bones of the player.");
        }

        // The game does not move a body no camera draws, and nobody draws their own.
        private void Watch()
        {
            if (_watching || _animator == null) return;
            _watching = true;
            _culling = _animator.cullingMode;
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        internal void Leave()
        {
            _seen.Clear();
            _looked = 0f;
            _wakes = -1f;
            if (!_watching) return;
            _watching = false;
            if (_animator != null) _animator.cullingMode = _culling;
        }

        /// <summary>One frame; returns how far the light has failed, 0 to 1.</summary>
        internal float Step(Vector3 feet)
        {
            if (_player == null || _twin.Body == null) return 0f;
            Watch();
            var root = _player.transform;
            var turns = new Quaternion[_bones.Count];
            for (int i = 0; i < turns.Length; i++) turns[i] = _bones[i].Own.localRotation;
            _seen.Enqueue((Time.time, _room.InverseTransformPoint(root.position), _room.InverseTransformDirection(root.forward), _ownHips != null ? _ownHips.localPosition : Vector3.zero, turns));
            while (_seen.Count > 1 && _seen.Peek().At < Time.time - Late) _seen.Dequeue();

            var eye = _room.InverseTransformPoint(VanceJuice.Eye);
            var ahead = _room.InverseTransformDirection(VanceJuice.Ahead);
            bool inside = feet.z > .25f;
            bool looks = inside && feet.z > 1.1f && Mathf.Abs(eye.x) < 1.1f && ahead.z > .82f;
            float t = _wakes >= 0f ? Time.time - _wakes : -1f;
            if (t < 0f)
            {
                _looked = looks ? _looked + Time.deltaTime : Mathf.Max(0f, _looked - Time.deltaTime);
                if (_looked > LookFor && Time.time > _rest)
                {
                    _wakes = Time.time;
                    _grinned = false;
                    Mod.Log("Vance trips: the reflection stops following the player.");
                }
                Follow(inside);
                return 0f;
            }

            // It has stopped. From here on it does what it likes.
            var twin = _twin.Body.transform;
            var glass = new Vector3(Mathf.Clamp(eye.x, -.35f, .35f), 0f, BathDepth + .42f);
            var here = _room.InverseTransformPoint(twin.position);
            _twin.Tilt = 26f * Mathf.SmoothStep(0f, 1f, (t - .9f) / .5f);
            _twin.LookAt = _room.TransformPoint(eye);
            _twin.SnapEvery = .25f;
            if (t > 1.7f && !_grinned)
            {
                _grinned = true;
                _twin.Feel("Cheery");
                VanceSounds.Play(VanceSounds.Kind.Gasp, .5f);
            }
            if (t > 2.6f)
            {
                here = Vector3.MoveTowards(here, glass, Time.deltaTime * (t > 4.6f ? 2.4f : .8f));
                here.y = glass.y;
                twin.position = _room.TransformPoint(here);
                _twin.LeftTo = _room.TransformPoint(new Vector3(eye.x + .22f, 1.5f, BathDepth + .06f));
                _twin.RightTo = _room.TransformPoint(new Vector3(eye.x - .22f, 1.42f, BathDepth + .06f));
                _twin.Reach = Mathf.Min(1.4f, _twin.Reach + Time.deltaTime * .25f);
            }
            _twin.Eyes = Mathf.Lerp(1f, 2.4f, (t - 1.7f) / 3f);
            _twin.Draw();
            if (t < Turned) return Mathf.PerlinNoise(t * 9f, 3f) > .7f ? .6f : 0f;
            if (t < Turned + .05f) VanceJuice.Sound(_room.TransformPoint(new Vector3(0f, 1.4f, BathDepth)), .9f, VanceSounds.Kind.Thud);
            if (t < Turned + 1.1f) return 1f;
            _wakes = -1f;
            _looked = 0f;
            _rest = Time.time + 20f;
            _twin.LeftTo = _twin.RightTo = null;
            _twin.Reach = 1f;
            _twin.Tilt = 0f;
            _twin.Eyes = 1f;
            _twin.Feel("Neutral");
            Mod.Log("Vance trips: the light is back and the reflection follows again.");
            return 0f;
        }

        private void Follow(bool shown)
        {
            var (_, place, ahead, hips, turns) = _seen.Peek();
            var twin = _twin.Body.transform;
            if (_twin.Body.activeSelf != shown) _twin.Body.SetActive(shown);
            if (!shown) return;
            twin.position = _room.TransformPoint(new Vector3(place.x, place.y, BathDepth * 2f - place.z));
            twin.rotation = Quaternion.LookRotation(_room.TransformDirection(new Vector3(ahead.x, ahead.y, -ahead.z)), _room.up);
            for (int i = 0; i < _bones.Count && i < turns.Length; i++) _bones[i].Copy.localRotation = turns[i];
            if (_hips != null) _hips.localPosition = hips;
            var eye = _room.InverseTransformPoint(VanceJuice.Eye);
            var way = _room.InverseTransformDirection(VanceJuice.Ahead);
            // The face is the mirror image of where the player looks.
            _twin.LookAt = _room.TransformPoint(new Vector3(eye.x, eye.y, BathDepth * 2f - eye.z) + new Vector3(way.x, way.y, -way.z) * 3f);
            _twin.SnapEvery = .02f;
            _twin.DrawPosed();
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The customers
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Circle(Transform room, Light lamp, System.Random rng)
    {
        const int seats = 7;
        const float radius = 1.72f, seat = .56f;
        var middle = new Vector3((VanceTripMotel.UnitLeft + VanceTripMotel.UnitRight) / 2f, 0f, 3.65f);
        var customers = VanceTripFigures.Pick(rng, seats);
        var stage = Stage(room);
        var figures = new List<VancePuppet>();
        float chairFront = SeatFront(Straightforward);
        for (int i = 0; i < seats; i++)
        {
            // The gap in the circle is on the door's side.
            float angle = 205f + (i + 1) * 310f / (seats + 1);
            var at = middle + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * radius;
            if (VanceTripPieces.Place(room, Straightforward, at, 0f) is { } chair) chair.localRotation = Quaternion.Euler(0f, angle + 180f - chairFront, 0f);
            else VanceTripKit.Box(room, "Stool", at + Vector3.up * .22f, new Vector3(.4f, .44f, .4f), VanceTripKit.Mat("bed-frame", new Color(.3f, .2f, .13f), .2f), false);
            VanceTripKit.Blocker(room, "ChairBlock", at + Vector3.up * .45f, new Vector3(.55f, .9f, .55f), angle);
            if (i >= customers.Count) continue;
            var figure = VancePuppet.Of(customers[i].Avatar, stage, at, angle + 180f, "Customer " + i, VanceTripKit.Pose.Seated, seat);
            if (figure == null) continue;
            figure.LookAt = room.TransformPoint(middle + Vector3.up * .3f);
            figures.Add(figure);
        }
        // What they are having, and what they had.
        Stains(room, "circle-blood", new Color(.24f, .012f, .01f), middle, new Vector2(2.6f, 2.6f), 11, rng);
        for (int i = 0; i < 5; i++)
        {
            var bone = middle + Quaternion.Euler(0f, 205f + (i + 1.5f) * 310f / (seats + 1), 0f) * Vector3.forward * 1.15f;
            Put(room, "motel", "plate", bone, i * 70f);
            Put(room, "motel", i % 2 == 0 ? "grub" : "finger", bone + Vector3.up * .025f, i * 50f);
        }
        Put(room, "motel", "plate", middle, 0f, 2.1f);
        for (int i = 0; i < 16; i++) Put(room, "motel", i % 4 == 0 ? "grub" : "finger", middle + new Vector3(((float)rng.NextDouble() - .5f) * .34f, .03f + .012f * (i % 4), ((float)rng.NextDouble() - .5f) * .34f), (float)rng.NextDouble() * 360f);
        VanceTripKit.Lamp(room, "CircleLamp", middle + Vector3.up * 1.75f, new Color(1f, .5f, .32f), 5f, 3.2f);
        var chewing = new List<AudioSource>();
        foreach (float side in new[] { -1f, 1f })
            if (VanceTripKit.Play("chew", room, middle + new Vector3(side * 1.2f, 1.1f, .4f * side), .55f, true) is { } sound)
            {
                sound.pitch = 1f + .11f * side;
                chewing.Add(sound);
            }

        float noticed = -1f, hum = 0f;
        VanceTrips.Animate(() =>
        {
            var feet = Feet(room);
            if (!Show(stage, feet)) return;
            bool inside = feet.z > .35f && feet.z < VanceTripMotel.UnitDepth;
            if (inside && noticed < 0f)
            {
                noticed = Time.time;
                VanceJuice.Sound(null, .7f, VanceSounds.Kind.Crack);
                VanceJuice.Hush(1.1f);
                Mod.Log("Vance trips: the customers look at the player.");
            }
            else if (!inside && noticed >= 0f && feet.z < -.2f) noticed = -1f;
            float since = noticed >= 0f ? Time.time - noticed : -1f;
            // One beat of silence when they look, then they go on chewing, now at the player.
            bool still = since >= 0f && since < 1.5f;
            foreach (var sound in chewing)
                if (sound != null) sound.mute = still;
            float close = inside ? 1f - Mathf.Clamp01(((feet - middle).magnitude - .5f) / 3.4f) : 0f;
            lamp.intensity = Mathf.Lerp(.55f, .12f, close);
            VanceJuice.HoldEdge(close * .55f);
            for (int i = 0; i < figures.Count; i++)
            {
                var figure = figures[i];
                float bite = still ? 0f : Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Time.time * 5.4f + i * 1.7f)), 3f);
                var eye = VanceJuice.Eye;
                figure.LookAt = since >= 0f ? eye : room.TransformPoint(middle + Vector3.up * (.35f - .12f * bite));
                if (still && since < .1f) figure.FaceNow();
                figure.SnapEvery = since >= 0f ? .16f : .5f;
                figure.Tilt = 7f * bite * (i % 2 == 0 ? 1f : -1f);
                figure.Eyes = Mathf.Lerp(.9f, 2f, close);
                figure.Reach = Mathf.MoveTowards(figure.Reach, Mathf.Lerp(1f, 2.5f, close * close), Time.deltaTime * 1.4f);
                figure.NeckLength = Mathf.Lerp(1f, 1.9f, close);
                bool reaches = since > 1.5f && close > .12f;
                var chest = eye - room.up * .45f;
                var across = figure.Body.transform.right * .16f;
                figure.LeftTo = reaches ? chest - across : null;
                figure.RightTo = reaches ? chest + across : null;
                figure.Draw();
            }
            if (close < .55f || Time.time < hum) return;
            hum = Time.time + UnityEngine.Random.Range(1.6f, 3.2f);
            VanceSounds.Ear(UnityEngine.Random.value < .5f ? VanceSounds.Kind.Smack : VanceSounds.Kind.Lick, UnityEngine.Random.value < .5f ? -1f : 1f, .6f);
        });
        stage.gameObject.SetActive(false);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Birthday 1994
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Birthday(Transform room, Light lamp, System.Random rng)
    {
        const float top = .74f;
        var tableAt = new Vector3(1.31f, 0f, 3.5f);
        var cakeAt = tableAt + new Vector3(0f, top, -.05f);
        float Roll(float from, float to) => from + (float)rng.NextDouble() * (to - from);
        Put(room, "motel", "party_table", tableAt);
        VanceTripKit.Blocker(room, "TableBlock", tableAt + Vector3.up * .37f, new Vector3(1.5f, .74f, .8f));
        Put(room, "motel", "cake", cakeAt);
        foreach (float x in new[] { -.55f, .55f })
        foreach (float z in new[] { -.24f, .24f }) Put(room, "motel", "plate", tableAt + new Vector3(x, top, z), Roll(0f, 90f));
        Put(room, "motel", "bunting", new Vector3(1.31f, 2.42f, 4.9f), 0f, 1.25f);
        for (int i = 0; i < 6; i++)
        {
            var at = new Vector3(i % 2 == 0 ? Roll(-.95f, -.5f) : Roll(3.1f, 3.6f), Roll(1.35f, 1.9f), Roll(1.6f, 5.6f));
            Put(room, "motel", "balloon", at, Roll(0f, 360f), Roll(.85f, 1.1f));
        }
        Stains(room, "party-blood", new Color(.22f, .012f, .01f), new Vector3(1.31f, 0f, 2.6f), new Vector2(3.4f, 2.2f), 8, rng);
        for (int i = 0; i < 5; i++) Put(room, "motel", "balloon_limp", new Vector3(Roll(-.8f, 3.3f), .02f, Roll(1.2f, 5.6f)), Roll(0f, 360f));
        var flames = new List<Transform>();
        var fire = VanceTripKit.Glow("cake-flame", new Color(1f, .55f, .16f), 5f);
        foreach (var (y, radius, count) in new[] { (.125f, .178f, 9), (.222f, .124f, 6), (.305f, .06f, 4) })
            for (int i = 0; i < count; i++)
            {
                var at = cakeAt + new Vector3(0f, y, 0f) + Quaternion.Euler(0f, i * 360f / count + y * 200f, 0f) * new Vector3(0f, 0f, radius);
                Put(room, "corner", "tooth_incisor", at, i * 47f, 1.3f);
                var flame = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                flame.name = "Flame";
                Object.Destroy(flame.GetComponent<Collider>());
                flame.transform.SetParent(room, false);
                flame.transform.localPosition = at + Vector3.up * .062f;
                flame.transform.localScale = new Vector3(.011f, .032f, .011f);
                var drawn = flame.GetComponent<MeshRenderer>();
                drawn.sharedMaterial = fire;
                drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                flames.Add(flame.transform);
            }
        var candle = VanceTripKit.Lamp(room, "CakeLight", cakeAt + Vector3.up * .55f, new Color(1f, .62f, .28f), 3.6f, 1.9f);
        var song = VanceTripKit.Play("birthday", room, tableAt + Vector3.up * 1.4f, .8f, true);

        var stage = Stage(room);
        var guests = new List<VancePuppet>();
        var places = new[] { new Vector3(-.62f, 0f, .85f), new Vector3(0f, 0f, 1f), new Vector3(.62f, 0f, .85f), new Vector3(-1.25f, 0f, .1f), new Vector3(1.25f, 0f, .1f) };
        var player = Player.Local != null ? Player.Local.Avatar : null;
        for (int i = 0; i < places.Length; i++)
        {
            var away = -places[i];
            var guest = VancePuppet.Of(player, stage, tableAt + places[i], Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg, "Guest " + i, scale: Roll(.93f, 1.06f));
            if (guest == null) break;
            guest.Feel("Cheery");
            if (guest.Head != null && guest.Avatar.Eyes != null && guest.Avatar.Eyes.LeftEye != null && guest.Avatar.Eyes.RightEye != null)
            {
                var up = guest.Body.transform.up;
                var crown = (guest.Avatar.Eyes.LeftEye.transform.position + guest.Avatar.Eyes.RightEye.transform.position) * .5f + up * .13f;
                var hat = SecretDAssets.Spawn("motel", "hat", stage, crown, guest.Body.transform.rotation * Quaternion.Euler(Roll(-9f, 4f), Roll(0f, 360f), Roll(-9f, 9f)), Vector3.one * 1.15f);
                if (hat != null) hat.transform.SetParent(guest.Head, true);
            }
            guests.Add(guest);
        }

        float blown = -1f;
        bool behind = false;
        VanceTripKit.Interact(room, "Cake", cakeAt + Vector3.up * .15f, new Vector3(.62f, .5f, .62f), () => Text.T(BlowOut), () =>
        {
            blown = Time.time;
            foreach (var flame in flames) flame.gameObject.SetActive(false);
            candle.enabled = lamp.enabled = false;
            if (song != null) song.Stop();
            VanceSounds.Play(VanceSounds.Kind.Breath, 1f);
            VanceJuice.Hush(3f);
            for (int i = 0; i < 3; i++) VanceJuice.Burst(VanceJuice.Dirt.Smoke, room.TransformPoint(cakeAt + new Vector3(-.12f + .12f * i, .3f, 0f)), .25f, 1.6f);
            Mod.Log("Vance trips: the player blew out the candles; " + guests.Count + " guests move.");
        }, () => blown < 0f);

        VanceTrips.Animate(() =>
        {
            var feet = Feet(room);
            if (!Show(stage, feet)) return;
            float now = Time.time;
            bool inside = feet.z > .4f;
            if (blown < 0f)
            {
                candle.intensity = 1.6f + .5f * Mathf.PerlinNoise(now * 8f, 1f);
                for (int i = 0; i < flames.Count; i++) flames[i].localScale = new Vector3(.011f, .026f + .014f * Mathf.PerlinNoise(now * 9f, i * 3.1f), .011f);
            }
            else if (!behind && now - blown > 1.5f)
            {
                behind = true;
                // They stand in a half circle at the player's back, close enough to touch.
                var back = room.InverseTransformDirection(-VanceJuice.Ahead);
                back.y = 0f;
                back = back.sqrMagnitude > .01f ? back.normalized : Vector3.back;
                for (int i = 0; i < guests.Count; i++)
                {
                    var at = feet + Quaternion.Euler(0f, (i - (guests.Count - 1) / 2f) * 34f, 0f) * back * (1.05f + .12f * (i % 2));
                    at = new Vector3(Mathf.Clamp(at.x, VanceTripMotel.UnitLeft + .35f, VanceTripMotel.UnitRight - .35f), 0f, Mathf.Clamp(at.z, .35f, VanceTripMotel.UnitDepth - .4f));
                    var root = guests[i].Body.transform;
                    root.localPosition = at;
                    root.localRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(feet - at, Vector3.up).normalized);
                    guests[i].FaceNow();
                }
                VanceTripUi.Say(Text.T(VanceTrips.SpeakerVance), Text.T(LineTurn), 3f);
            }
            else if (behind && !lamp.enabled && now - blown > 2.7f)
            {
                lamp.enabled = true;
                lamp.color = new Color(1f, .16f, .08f);
                VanceSounds.Ear(VanceSounds.Kind.Breath, UnityEngine.Random.value < .5f ? -1f : 1f, .9f);
            }
            if (behind && lamp.enabled) lamp.intensity = Mathf.PerlinNoise(now * 11f, 7f) > .35f ? 1.5f : .15f;
            for (int i = 0; i < guests.Count; i++)
            {
                var guest = guests[i];
                // While they sing they sway together and gape at the cake, or at who comes in. Behind the player nothing moves
                // but the heads.
                guest.LookAt = behind || inside ? VanceJuice.Eye : room.TransformPoint(cakeAt + Vector3.up * .2f);
                guest.SnapEvery = behind ? .1f : inside ? .7f : 2f;
                guest.Tilt = blown < 0f ? 16f * Mathf.Sin(now * 1.1f) : behind ? 20f * (i % 2 == 0 ? 1f : -1f) : 0f;
                guest.Eyes = behind ? 2.2f : 1.05f;
                guest.NeckLength = behind ? 1.55f : 1f;
                guest.Reach = Mathf.MoveTowards(guest.Reach, behind ? 1.6f : 1.25f, Time.deltaTime);
                // They clap out of time; behind the player the hands come up to the shoulders.
                var body = guest.Body.transform;
                float clap = .05f + .16f * Mathf.Abs(Mathf.Sin(now * 2.6f + i * 1.3f));
                var hands = behind ? VanceJuice.Eye - room.up * .28f : body.position + body.up * 1.12f + body.forward * .42f;
                if (behind) clap = .24f;
                guest.LeftTo = hands - body.right * clap;
                guest.RightTo = hands + body.right * clap;
                guest.Draw();
            }
        });
        stage.gameObject.SetActive(false);
    }
}
