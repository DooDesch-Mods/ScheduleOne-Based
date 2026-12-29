using Based.Core;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.ItemFramework;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Product;
using MapExpansions;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Events;
using static Based.Content.SiteKit;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Mr. Vance's tunnel from the cellar into the sewer's west arm. He digs it himself in three stages, each in the night after
// the players put enough things into the lidded bucket by his bed (3, then 8, then 15, any item, every piece counts):
// V1 a hole in the cellar's east wall, V2 the gallery with its 30 steps down to the back of the sewer's end wall, V3 the
// breakthrough. The stages are upgrades of the motel base without price, crew or folder page (MotelDefinition.TunnelIds);
// the host starts the next one as soon as the bucket holds enough and the east wall is bare.
//
// The world states (on the annex expansion, each a finished cellar plus the tunnel) open the cellar's east wall, cut the
// sewer shell where the gallery crosses it, and for V3 open the end wall. The tunnel itself is the Secret D group
// "tunnel" (Art/SecretD/tunnel/BRIEF.md), placed here on every peer from its own snapshot.
internal static class MotelTunnel
{
    internal static readonly string[] States = { "cellar-tunnel-1", "cellar-tunnel-2", "cellar-tunnel-3" };

    // The model's frame: its origin is the floor in the middle of the hole, on the wall's inner face; F is the end of the
    // gallery on the back face of the sewer's end wall.
    internal static readonly Vector3 Origin = new(-68.2f, MotelCellar.CellarFloor, 84.0f);
    private static readonly Vector3 GalleryEnd = new(-53.62f, -7.5f, 90.45f);
    internal const float HoleSouth = 83.2f, HoleNorth = 84.8f, HoleTop = MotelCellar.CellarFloor + 2.2f;

    // The sewer's west arm ends at "B Tunnel Cap (1)", a single face with a box collider; V3 breaks through it south of the
    // Gully 3 ladder.
    private const string CapParent = "B Tunnel Cap (1)";
    private const float CapWest = -53.62f, CapEast = -53.5f, CapSouth = 89.5f, CapNorth = 93.5f, CapBottom = -7.75f, CapTop = -4.5f;
    private const float BreachSouth = 89.75f, BreachNorth = 91.15f, BreachBottom = -7.5f, BreachTop = -5.6f;
    // The brick face round the breach in the model (Art/SecretD/tunnel: Y 5.62..7.28, Z -5.16..-2.84 from the origin).
    private const float BrickSouth = 89.62f, BrickNorth = 91.28f, BrickBottom = -7.56f, BrickTop = -5.24f;

    // Where the gallery crosses the black shell round the sewer (its west face at x -57.55).
    private static readonly Bounds ShellCrossing = BoundsOf(-57.8f, -7.9f, 88.4f, -57.3f, -3.6f, 91.6f);
    // Everything the tunnel occupies, for the cellar's ambient light and the rain.
    internal static readonly Bounds Zone = BoundsOf(-68.3f, -7.9f, 82.9f, CapWest, -.25f, 91.9f);

    // Nothing may stand in front of the hole when Vance starts it.
    private static readonly Bounds WallFront = BoundsOf(-69.1f, MotelCellar.CellarFloor + .05f, HoleSouth, -68.21f, HoleTop - .1f, HoleNorth);

    internal static void Add(WorldStateDefinition state, CopyDefinition geometry, int tunnel)
    {
        if (tunnel >= 2)
            state.Rules.Add(new ObjectRule
            {
                Id = "tunnel-shell", Name = "Cube.001", Parent = "Sewer shell", Side = WorldSide.Main, Effect = ObjectEffect.Cut,
                Area = ShellCrossing
            });
        if (tunnel >= 3)
        {
            // The model's broken brick face lies in the cap's own plane and frames the hole; the cap goes wherever the
            // bricks are, so the two never draw over each other.
            var breach = BoundsOf(CapWest - .1f, BrickBottom, BrickSouth, CapEast + .1f, BrickTop, BrickNorth);
            state.Rules.Add(new ObjectRule { Id = "tunnel-cap", Name = "Cap", Parent = CapParent, Side = WorldSide.Main, Effect = ObjectEffect.Cut, Area = breach });
            // A box collider cannot be cut: it goes, and blocks stand round the breach in its place.
            state.Rules.Add(new ObjectRule
            {
                Id = "tunnel-cap-collider", Name = "Cap", Parent = CapParent, Side = WorldSide.Main, Effect = ObjectEffect.NoCollision,
                Area = BoundsOf(CapWest, CapBottom, CapSouth, CapEast, CapTop, CapNorth)
            });
            Block(geometry, "tunnel-cap-south", CapWest, CapBottom, CapSouth, CapEast, CapTop, BreachSouth);
            Block(geometry, "tunnel-cap-north", CapWest, CapBottom, BreachNorth, CapEast, CapTop, CapNorth);
            // Over the hole the wall is solid only from the top of the brick face: under a lintel at BreachTop (1.9 m) a
            // standing player, 1.85 m tall, could not get back from the sewer into the tunnel.
            Block(geometry, "tunnel-cap-head", CapWest, BrickTop, BreachSouth, CapEast, CapTop, BreachNorth);
        }
        // Rain falls wherever no roof is defined; the tunnel lies under the ground.
        state.WeatherCover.Add(Zone);
    }

    /// <summary>True when the point lies in the tunnel's box and a stage of it stands.</summary>
    internal static bool Contains(Vector3 at) => _shownStage > 0 && Zone.Contains(at);

    // ---------------------------------------------------------------------------------------------------------------
    // Stages and the bucket (shared state, host decides)
    // ---------------------------------------------------------------------------------------------------------------

    private static UpgradeState Cellar => Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId);

    /// <summary>How many stages are finished (0 to 3).</summary>
    internal static int Finished()
    {
        int done = 0;
        while (done < MotelDefinition.TunnelIds.Length && Stage(done) == UpgradeStage.Complete) done++;
        return done;
    }

    private static UpgradeStage Stage(int index) => Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.TunnelIds[index]).Stage;

    /// <summary>True while Vance digs the next stage tonight.</summary>
    internal static bool Digging()
    {
        int next = Finished();
        return next < MotelDefinition.TunnelIds.Length && Stage(next) == UpgradeStage.Constructing;
    }

    // The bucket counts up for good; stage k needs the demands of all stages up to k.
    private static int Needed(int stage)
    {
        int sum = 0;
        for (int i = 0; i <= stage && i < MotelDefinition.TunnelDemands.Length; i++) sum += MotelDefinition.TunnelDemands[i];
        return sum;
    }

    /// <summary>The bucket's count towards the next stage and that stage's demand; false when nothing is asked.</summary>
    internal static bool Demand(out int have, out int need)
    {
        have = need = 0;
        if (Cellar.Stage != UpgradeStage.Complete || Cellar.StoryStep < MotelDefinition.StoryTold) return false;
        int next = Finished();
        if (next >= MotelDefinition.TunnelIds.Length || Digging()) return false;
        need = MotelDefinition.TunnelDemands[next];
        have = Math.Min(need, Math.Max(0, Cellar.Offerings - (Needed(next) - need)));
        return have < need;
    }

    /// <summary>True when something placed stands in front of the cellar's east wall where the hole goes.</summary>
    internal static bool WallBlocked(out string what)
    {
        what = "";
        var seen = new HashSet<int>();
        foreach (var c in Physics.OverlapBox(WallFront.center, WallFront.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Collide))
        {
            if (c == null) continue;
            var item = c.GetComponentInParent<BuildableItem>();
            if (item == null || !seen.Add(item.GetInstanceID())) continue;
            what += (what.Length > 0 ? ", " : "") + item.name;
        }
        return what.Length > 0;
    }

    // Host: starts the next stage once the bucket holds enough. Runs each second from Tick.
    private static void HostStart()
    {
        if (!NativeBus.IsHost || Cellar.Stage != UpgradeStage.Complete || Cellar.StoryStep < MotelDefinition.StoryTold) return;
        int next = Finished();
        if (next >= MotelDefinition.TunnelIds.Length || Stage(next) == UpgradeStage.Constructing) return;
        if (Cellar.Offerings < Needed(next)) return;
        if (next == 0 && WallBlocked(out string what))
        {
            if (_blockedLogged != what) Mod.Log("Mr. Vance's tunnel waits: the bucket is full but " + what + " stands in front of the cellar's east wall.");
            _blockedLogged = what;
            return;
        }
        _blockedLogged = "";
        string? gate = VanceStory.TunnelGate(next);
        if (gate != null)
        {
            if (_gateLogged != gate) Mod.Log("Mr. Vance's tunnel waits: the bucket is full but " + gate + ".");
            _gateLogged = gate;
            return;
        }
        _gateLogged = "";
        string id = MotelDefinition.TunnelIds[next];
        string command = "vance-" + id + "-" + Guid.NewGuid().ToString("N");
        var begun = Mod.Engine.BeginPurchase(new PurchaseCommand(command, MotelDefinition.BaseId, id, PurchaseKind.Construction, VancePayer));
        if (begun.Status != PurchaseStatus.PaymentPending)
        {
            WarnOnce("start-" + id + begun.Reason, "Mr. Vance's tunnel stage " + id + " could not start: " + begun.Reason + ".");
            return;
        }
        var paid = Mod.Engine.AcknowledgePayment(command, new PaymentAcknowledgement(true, command, VancePayer, begun.Payment?.Amount ?? 0));
        if (paid.Status != PurchaseStatus.Applied)
        {
            Mod.Error("Mr. Vance's tunnel stage " + id + " was not started: " + paid.Status + " " + paid.Reason + ".");
            return;
        }
        Mod.Changed();
        Mod.Log("Mr. Vance's tunnel stage " + id + " starts: the bucket holds " + Cellar.Offerings + " of " + Needed(next) + "; he digs tonight; revision " + paid.Revision + ".");
    }

    private const string VancePayer = "based-vance";
    private static string _blockedLogged = "", _gateLogged = "";

    // Host, after the night: the morning after V2 Donna texts about the crack in the asphalt, once.
    internal static void SleepEnded()
    {
        var gallery = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.TunnelIds[1]);
        if (gallery.Stage != UpgradeStage.Complete || gallery.StoryStep >= 1) return;
        var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == MotelDefinition.BaseId);
        if (site == null)
        {
            Mod.Warn("Donna's text about the crack could not go out: the motel site is not registered.");
            return;
        }
        var result = Mod.Engine.AdvanceStory(MotelDefinition.BaseId, MotelDefinition.TunnelIds[1], 1);
        if (!result.Applied)
        {
            Mod.Warn("Donna's text about the crack not sent: " + result.Reason + ".");
            return;
        }
        Mod.Changed();
        Secrets.VendorText(site, LineCrack, "crack in the asphalt after the gallery");
    }

    internal const string LineCrack = "There's a crack in the asphalt at the turning circle. And it smells. I don't want to know.";

    // His talk while the tunnel is the topic; null leaves him his general lines.
    internal const string LineHole = "Hear that? Water. Behind my wall, the east one. Put three of your product in my bucket. Something for the jaw. Then I dig.";
    internal const string LineGallery = "Spoons bend down there. Eight of your product this time. The bucket by my bed. Green, white, caps. I'm not picky.";
    internal const string LineBreach = "Bricks. Old bricks. Somebody laid them for us in ninety-four. Fifteen of your product, landlord, and I'm through.";
    internal const string LineTonight = "Tonight I dig. Sleep, landlord. I won't.";
    internal const string LineBlocked = "Your things are on my east wall. Move them. Then I dig.";
    private static readonly string[] DemandLines = { LineHole, LineGallery, LineBreach };

    internal static string? VanceLine()
    {
        if (Cellar.StoryStep < MotelDefinition.StoryTold) return null;
        if (Digging()) return LineTonight;
        int next = Finished();
        if (next >= DemandLines.Length) return null;
        if (next == 0 && Cellar.Offerings >= Needed(0) && WallBlocked(out _)) return LineBlocked;
        if (Cellar.Offerings >= Needed(next) && VanceStory.TunnelGate(next) != null) return VanceStory.GateLine(next);
        return DemandLines[next];
    }

    /// <summary>Changes whenever Vance's tunnel line would change, so his talk is rebuilt before the player presses the key.</summary>
    internal static int TalkKey()
    {
        if (Cellar.StoryStep < MotelDefinition.StoryTold) return 0;
        int next = Finished();
        bool blocked = next == 0 && Cellar.Offerings >= Needed(0) && _wallBlockedNow;
        bool gated = next < MotelDefinition.TunnelIds.Length && Cellar.Offerings >= Needed(next) && VanceStory.TunnelGate(next) != null;
        return 1 + next * 8 + (Digging() ? 1 : 0) + (blocked ? 2 : 0) + (gated ? 4 : 0);
    }

    private static bool _wallBlockedNow;

    // ---------------------------------------------------------------------------------------------------------------
    // The bucket: each peer offers from its own hand; the host counts
    // ---------------------------------------------------------------------------------------------------------------

    private const string Wire = "BASED-TUNNEL1:";
    private const float ResendInterval = 3f;
    internal static readonly Vector3 BucketAt = new(-73.25f, MotelCellar.CellarFloor, 86.15f + MotelCellar.NorthShift);
    private static GameObject? _bucket;
    private static InteractableObject? _bucketTalk;
    private static bool _listening;

    private sealed class Packet
    {
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public int Amount { get; set; }
        public string What { get; set; } = "";
        public bool Accepted { get; set; }
        public string Reason { get; set; } = "";
    }

    private sealed class Pending
    {
        public Packet Packet = null!;
        public Action Refund = null!;
        public float NextSend;
        public int Sends;
    }

    private static readonly Dictionary<string, Pending> Waiting = new(StringComparer.Ordinal);

    internal static void Listen()
    {
        if (_listening) return;
        NativeBus.HostReceived += ReceiveHost;
        NativeBus.ClientReceived += ReceiveClient;
        _listening = true;
    }

    private static HotbarSlot? HeldSlot(out ItemInstance? item)
    {
        item = null;
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return null;
        var slot = PlayerSingleton<PlayerInventory>.Instance.equippedSlot;
        item = slot?.ItemInstance;
        return item == null || item.Quantity <= 0 ? null : slot;
    }

    // He takes product only, any kind: a loose piece or a baggie counts 1, a jar 5, a brick 20 (the packaging's quantity).
    private static int Units(ItemInstance item)
    {
        var product = item.TryCast<ProductItemInstance>();
        return product == null ? 0 : Math.Max(1, product.Amount);
    }

    private static bool Offerable(ItemInstance item) => Units(item) > 0;

    private static void Offer()
    {
        if (!Demand(out int have, out int need))
        {
            Mod.Log("Mr. Vance's bucket: nothing asked for right now; nothing taken.");
            return;
        }
        var slot = HeldSlot(out var item);
        if (slot == null || item == null)
        {
            Mod.Log("Mr. Vance's bucket: the player holds nothing; nothing taken.");
            return;
        }
        if (!Offerable(item))
        {
            Mod.Log("Mr. Vance's bucket: " + item.ID + " is not product; nothing taken.");
            return;
        }
        // Whole packages only; what a package brings over the stage's demand counts towards the next stage.
        int per = Units(item);
        int take = Math.Min(item.Quantity, (need - have + per - 1) / per);
        int units = take * per;
        var refund = item.GetCopy(take);
        string what = take + "x " + item.ID + " (" + units + " unit" + (units == 1 ? "" : "s") + ")";
        slot.ChangeQuantity(-take);
        VanceJuiceMoments.Bucket();
        Mod.Log("Mr. Vance's bucket: " + what + " taken from the hand (" + have + " -> " + Math.Min(need, have + units) + " of " + need + ").");
        var packet = new Packet { Kind = "offer", Id = Guid.NewGuid().ToString("N"), Amount = units, What = what };
        void GiveBack()
        {
            var inventory = PlayerSingleton<PlayerInventory>.Instance;
            if (inventory != null && inventory.CanItemFitInInventory(refund, refund.Quantity))
            {
                inventory.AddItemToInventory(refund);
                Mod.Log("Mr. Vance's bucket: " + what + " given back to the inventory.");
            }
            else Mod.Error("Mr. Vance's bucket: " + what + " could not be given back: no room in the inventory.");
        }
        if (NativeBus.IsHost)
        {
            if (!Apply(-1, packet)) GiveBack();
            return;
        }
        Waiting[packet.Id] = new Pending { Packet = packet, Refund = GiveBack };
        Mod.Log("Mr. Vance's bucket: offering " + packet.Id + " (" + what + ") goes to the host.");
        ResendTick();
    }

    private static void ResendTick()
    {
        if (NativeBus.IsHost || Waiting.Count == 0) return;
        float now = Time.unscaledTime;
        foreach (var pending in Waiting.Values.Where(p => now >= p.NextSend).ToArray())
        {
            pending.NextSend = now + ResendInterval;
            pending.Sends++;
            NativeBus.SendToHost(Wire + JsonConvert.SerializeObject(pending.Packet));
            if (pending.Sends > 1) Mod.Log("Mr. Vance's bucket: offering " + pending.Packet.Id + " sent to the host again (" + pending.Sends + ").");
        }
    }

    // Host: counts an offering. More than the stage needs carries on to the next; after the last stage he takes nothing.
    private static bool Apply(int peer, Packet packet)
    {
        string who = peer < 0 ? "the host" : "peer " + peer;
        if (Cellar.Stage != UpgradeStage.Complete || Cellar.StoryStep < MotelDefinition.StoryTold)
        {
            Mod.Warn("Mr. Vance's bucket: offering " + packet.Id + " (" + packet.What + ") from " + who + " refused: he has not asked for anything yet.");
            return false;
        }
        if (Cellar.Offerings >= Needed(MotelDefinition.TunnelIds.Length - 1))
        {
            Mod.Warn("Mr. Vance's bucket: offering " + packet.Id + " (" + packet.What + ") from " + who + " refused: the tunnel is paid in full.");
            return false;
        }
        var result = Mod.Engine.AddOffering(packet.Id, MotelDefinition.BaseId, MotelDefinition.CellarId, packet.Amount);
        if (result.Reason == "duplicate")
        {
            Mod.Log("Mr. Vance's bucket: offering " + packet.Id + " from " + who + " arrived again; it counted already.");
            return true;
        }
        if (!result.Applied)
        {
            Mod.Warn("Mr. Vance's bucket: offering " + packet.Id + " (" + packet.What + ") from " + who + " refused: " + result.Reason + ".");
            return false;
        }
        Mod.Changed();
        Mod.Log("Mr. Vance's bucket: " + packet.What + " from " + who + " counted; the bucket holds " + Cellar.Offerings + " in all; revision " + result.Revision + ".");
        HostStart();
        return true;
    }

    private static void ReceiveHost(int peer, string payload)
    {
        if (!payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty offering.");
            if (packet.Kind != "offer") throw new InvalidOperationException("Unexpected offering kind '" + packet.Kind + "'.");
            bool counted = Apply(peer, packet);
            NativeBus.SendToPeer(peer, Wire + JsonConvert.SerializeObject(new Packet { Kind = "ack", Id = packet.Id, Accepted = counted, Reason = counted ? "counted" : "refused" }));
        }
        catch (Exception error) { Mod.Warn("Rejected bucket message from peer " + peer + ": " + error.Message); }
    }

    private static void ReceiveClient(string payload)
    {
        if (NativeBus.IsHost || !payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty bucket answer.");
            if (packet.Kind != "ack") throw new InvalidOperationException("Unexpected bucket answer kind '" + packet.Kind + "'.");
            if (!Waiting.Remove(packet.Id, out var pending))
            {
                Mod.Log("Mr. Vance's bucket: answer " + packet.Id + " ignored: no open offering with that id.");
                return;
            }
            if (packet.Accepted)
            {
                Mod.Log("Mr. Vance's bucket: offering " + packet.Id + " (" + pending.Packet.What + ") counted by the host after " + pending.Sends + " send(s).");
                return;
            }
            Mod.Warn("Mr. Vance's bucket: offering " + packet.Id + " (" + pending.Packet.What + ") refused by the host; it goes back to the player.");
            pending.Refund();
        }
        catch (Exception error) { Mod.Warn("Rejected bucket answer from the host: " + error.Message); }
    }

    // A trigger over the lidded bucket by his bed, on the layer doors use, so walking and placing pass through it.
    private static void EnsureBucket()
    {
        if (_bucket != null) return;
        var go = new GameObject("Based_VanceBucket");
        int doorLayer = LayerMask.NameToLayer("Door");
        go.layer = doorLayer >= 0 ? doorLayer : 0;
        go.transform.position = BucketAt + new Vector3(0f, .22f, 0f);
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(.42f, .46f, .42f);
        var talk = go.AddInteraction();
        talk.MaxInteractionRange = 2f;
        talk.onHovered.AddListener((UnityAction)BucketHover);
        talk.onInteractStart.AddListener((UnityAction)(() =>
        {
            try { Offer(); }
            catch (Exception error) { Mod.Error("Mr. Vance's bucket: the offering failed: " + error); }
        }));
        _bucket = go;
        _bucketTalk = talk;
        Mod.Log("Mr. Vance's bucket can take offerings at " + BucketAt + ".");
    }

    private static void BucketHover()
    {
        if (_bucketTalk == null) return;
        if (!Demand(out int have, out int need))
        {
            // A full bucket shows its count as a plain label until the stage stands; with nothing asked at all (before
            // he tells the player, after the last stage) the bucket offers nothing.
            int next = Finished();
            bool asked = Cellar.Stage == UpgradeStage.Complete && Cellar.StoryStep >= MotelDefinition.StoryTold
                         && next < MotelDefinition.TunnelDemands.Length;
            if (asked)
            {
                int full = MotelDefinition.TunnelDemands[next];
                _bucketTalk.SetMessage(Text.T("Mr. Vance's bucket ({0}/{1})", full, full));
                _bucketTalk.SetInteractableState(InteractableObject.EInteractableState.Label);
            }
            else
            {
                _bucketTalk.SetMessage(Text.T("Mr. Vance's bucket ({0}/{1})", 0, 0));
                _bucketTalk.SetInteractableState(InteractableObject.EInteractableState.Disabled);
            }
            return;
        }
        var slot = HeldSlot(out var item);
        if (slot != null && item != null && Offerable(item))
        {
            _bucketTalk.SetMessage(Text.T("Put it in Mr. Vance's bucket ({0}/{1})", have, need));
            _bucketTalk.SetInteractableState(InteractableObject.EInteractableState.Default);
        }
        else
        {
            _bucketTalk.SetMessage(Text.T("Mr. Vance's bucket ({0}/{1})", have, need));
            _bucketTalk.SetInteractableState(InteractableObject.EInteractableState.Label);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The model, the room shell's hole, lights and the digging sound (every peer)
    // ---------------------------------------------------------------------------------------------------------------

    private const string Group = "tunnel";
    private static GameObject? _root;
    private static int _shownStage = -1, _built = -1;
    private static float _next, _nextSound;
    private static bool _modelWarned;
    private static readonly List<(Light Light, float Intensity)> Lights = new();
    private static AudioSource? _sound;
    private static readonly List<AudioClip> Scrapes = new();
    private static bool _scrapesTried;

    // Each stage's parts; "_col" parts become colliders and are not drawn. The breach needs none of its own: the blocks
    // round the hole (Add) close the wall, and the bundle's tunnel_breach_col would put the low lintel back.
    private static readonly string[][] Parts =
    {
        Array.Empty<string>(),
        new[] { "tunnel_alcove", "tunnel_alcove_col" },
        new[] { "tunnel_gallery", "tunnel_gallery_col", "tunnel_end_brick", "tunnel_timbers", "tunnel_cable", "tunnel_bulb_1", "tunnel_bulb_2", "tunnel_bulb_3", "tunnel_bulb_4", "tunnel_bulb_5" },
        new[] { "tunnel_gallery", "tunnel_gallery_col", "tunnel_breach", "tunnel_timbers", "tunnel_cable", "tunnel_bulb_1", "tunnel_bulb_2", "tunnel_bulb_3", "tunnel_bulb_4", "tunnel_bulb_5" },
    };

    private static readonly Color Bulb = new(1f, .78f, .5f);

    internal static void Tick()
    {
        ResendTick();
        if (Time.unscaledTime >= _next)
        {
            _next = Time.unscaledTime + 1f;
            Check();
        }
        Dig();
        VanceBreach.Tick(_built >= 3 && _root != null);
    }

    private static void Check()
    {
        bool cellar = Cellar.Stage == UpgradeStage.Complete;
        if (cellar)
        {
            EnsureBucket();
            HostStart();
            _wallBlockedNow = Finished() == 0 && WallBlocked(out _);
        }
        if (_bucket != null && _bucket.activeSelf != cellar) _bucket.SetActive(cellar);
        // The stage that stands is the one whose world state is applied; until then the room keeps its wall.
        int stage = 0;
        if (cellar)
        {
            string world = MapExpansionsApi.GetWorldState(MotelDefinition.ExpansionId);
            int index = Array.IndexOf(States, world);
            if (index >= 0 && MapExpansionsApi.IsWorldStateApplied(MotelDefinition.ExpansionId)) stage = index + 1;
        }
        if (stage == _shownStage && (stage == 0 || _built == stage)) return;
        if (stage != _shownStage) Mod.Log("Mr. Vance's tunnel: stage " + stage + " stands (" + (stage == 0 ? "none" : States[stage - 1]) + ").");
        _shownStage = stage;
        MotelCellarLiner.TunnelHole(stage > 0);
        Build(stage);
    }

    private static void Build(int stage)
    {
        if (_root != null) Object.Destroy(_root);
        _root = null;
        Lights.Clear();
        _built = stage;
        if (stage == 0) return;
        if (!SecretDAssets.Available || !SecretDAssets.Has(Group, "tunnel_marker_o") || !SecretDAssets.Has(Group, "tunnel_marker_f"))
        {
            if (!_modelWarned) Mod.Error("Mr. Vance's tunnel: the Secret D group '" + Group + "' or its markers are missing; the hole stays open without a tunnel.");
            _modelWarned = true;
            return;
        }
        var earth = MotelCellarLiner.Look("earth");
        var floor = MotelCellarLiner.Look("floor");
        var timber = MotelCellarLiner.Look("timber");
        if (earth == null || floor == null)
        {
            // The liner makes its materials with the cellar; the next check builds the tunnel once they exist.
            _built = -1;
            Mod.Log("Mr. Vance's tunnel waits for the cellar's earth materials.");
            return;
        }
        var root = new GameObject("Based_MotelTunnel");
        if (!Frame(root.transform, out var turn, out var at, out string fit))
        {
            Object.Destroy(root);
            return;
        }
        int drawn = 0, colliders = 0, bulbs = 0;
        foreach (string name in Parts[stage])
        {
            var go = SecretDAssets.Spawn(Group, name, root.transform, at, turn);
            if (go == null)
            {
                Mod.Warn("Mr. Vance's tunnel: part " + name + " is missing in the bundle.");
                continue;
            }
            if (name.EndsWith("_col", StringComparison.Ordinal))
            {
                foreach (var filter in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (filter.sharedMesh == null) continue;
                    filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
                    colliders++;
                }
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) Object.Destroy(r);
                continue;
            }
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.Destroy(c);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string m = mats[i] != null ? mats[i].name : "";
                    if (m.Contains("tunnel_earth")) mats[i] = earth;
                    else if (m.Contains("tunnel_floor")) mats[i] = floor;
                    else if (m.Contains("tunnel_timber")) mats[i] = timber ?? earth;
                }
                r.sharedMaterials = mats;
                if (!name.StartsWith("tunnel_bulb", StringComparison.Ordinal)) MotelCellarLights.Own(r);
                else r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                drawn++;
            }
            if (name.StartsWith("tunnel_bulb", StringComparison.Ordinal))
            {
                var glowAt = go.GetComponentInChildren<Renderer>()?.bounds.center ?? go.transform.position;
                AddLight(root.transform, name, glowAt);
                bulbs++;
            }
        }
        _root = root;
        Physics.SyncTransforms();
        Mod.Log("Mr. Vance's tunnel built for stage " + stage + ": " + drawn + " renderers, " + colliders + " colliders, " + bulbs + " bulbs (" + fit + ").");
    }

    // Spawns the two markers, finds the quarter turn that puts the far marker where the gallery ends, and the shift that
    // puts the origin marker on the origin.
    private static bool Frame(Transform root, out Quaternion turn, out Vector3 at, out string fit)
    {
        turn = Quaternion.identity;
        at = Origin;
        fit = "";
        var o = SecretDAssets.Spawn(Group, "tunnel_marker_o", root, Origin, Quaternion.identity);
        var f = SecretDAssets.Spawn(Group, "tunnel_marker_f", root, Origin, Quaternion.identity);
        if (o == null || f == null)
        {
            Mod.Error("Mr. Vance's tunnel: its markers could not be placed.");
            return false;
        }
        Vector3 Centre(GameObject g) => g.GetComponentInChildren<Renderer>()?.bounds.center ?? g.transform.position;
        Vector3 co = Centre(o), cf = Centre(f);
        Object.Destroy(o);
        Object.Destroy(f);
        var expected = GalleryEnd - Origin;
        float best = float.MaxValue;
        int bestYaw = 0;
        for (int yaw = 0; yaw < 360; yaw += 90)
        {
            var r = Quaternion.Euler(0f, yaw, 0f);
            float off = (r * (cf - co) - expected).magnitude;
            if (off >= best) continue;
            best = off;
            bestYaw = yaw;
        }
        if (best > .1f)
        {
            Mod.Error("Mr. Vance's tunnel: its far marker misses the gallery's end by " + best.ToString("0.00") + " m at every quarter turn; not built.");
            return false;
        }
        turn = Quaternion.Euler(0f, bestYaw, 0f);
        at = Origin - turn * (co - Origin);
        fit = "turned " + bestYaw + " deg, far marker off by " + best.ToString("0.000") + " m";
        return true;
    }

    private static void AddLight(Transform root, string name, Vector3 at)
    {
        var glow = new GameObject("Light-" + name);
        glow.transform.SetParent(root, false);
        glow.transform.position = at + Vector3.down * .06f;
        var light = glow.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = Bulb;
        light.range = 3.2f;
        light.intensity = .8f;
        // A bulb whose light reaches the ground's height casts shadows, so the ground keeps it from the world above.
        light.shadows = at.y + light.range > -.2f ? LightShadows.Hard : LightShadows.None;
        Lights.Add((light, light.intensity));
    }

    // While Vance digs, at night, the scraping comes from the face he digs at.
    private static readonly Vector3[] DigFaces =
    {
        new(-68.1f, -1.4f, 84.0f),
        new(-66.8f, -1.4f, 84.0f),
        new(-53.8f, -6.5f, 90.45f),
    };

    private static void Dig()
    {
        if (Time.unscaledTime < _nextSound) return;
        _nextSound = Time.unscaledTime + 1f;
        if (!Digging() || !NetworkSingleton<TimeManager>.InstanceExists) return;
        int time = NetworkSingleton<TimeManager>.Instance.CurrentTime;
        if (time >= 600 && time < 2000) return;
        if (!_scrapesTried)
        {
            _scrapesTried = true;
            for (int i = 1; i <= 8; i++)
            {
                var clip = SecretDAssets.Audio("tunnel_scrape_" + i);
                if (clip == null) break;
                Scrapes.Add(clip);
            }
            if (Scrapes.Count == 0) Mod.Warn("Mr. Vance's digging: no scrape sound in the bundle; he digs in silence.");
            else Mod.Log("Mr. Vance's digging: " + Scrapes.Count + " scrape sound(s).");
        }
        if (Scrapes.Count == 0) return;
        if (_sound == null)
        {
            var holder = new GameObject("Based_VanceDigging");
            _sound = holder.AddComponent<AudioSource>();
            _sound.playOnAwake = false;
            _sound.spatialBlend = 1f;
            _sound.minDistance = 2f;
            _sound.maxDistance = 22f;
            _sound.rolloffMode = AudioRolloffMode.Logarithmic;
            GameSound.Adopt(_sound, .7f);
        }
        if (_sound.isPlaying) return;
        _sound.transform.position = DigFaces[Math.Min(Finished(), DigFaces.Length - 1)];
        _sound.pitch = UnityEngine.Random.Range(.9f, 1.08f);
        _sound.clip = Scrapes[UnityEngine.Random.Range(0, Scrapes.Count)];
        _sound.Play();
        VanceJuiceMoments.DigStrike(_sound.transform.position, Lights);
        _nextSound = Time.unscaledTime + _sound.clip.length + UnityEngine.Random.Range(2f, 9f);
    }

    internal static void Reset()
    {
        _root = null;
        _bucket = null;
        _bucketTalk = null;
        _shownStage = _built = -1;
        _next = _nextSound = 0f;
        _modelWarned = false;
        Lights.Clear();
        if (_sound != null) Object.Destroy(_sound.gameObject);
        _sound = null;
        Waiting.Clear();
        _blockedLogged = "";
        _wallBlockedNow = false;
        Warned.Clear();
    }

    private static readonly HashSet<string> Warned = new();

    private static void WarnOnce(string key, string message)
    {
        if (Warned.Add(key)) Mod.Warn(message);
    }

    internal static string Describe()
    {
        bool asked = Demand(out int have, out int need);
        WallBlocked(out string what);
        return "tunnel: finished " + Finished() + "/3, digging " + Digging() + ", shown stage " + _shownStage + ", model " + (_root != null ? "built" : "none")
            + ", bucket " + Cellar.Offerings + " in all" + (asked ? " (" + have + "/" + need + " towards the next stage)" : ", nothing asked")
            + ", wall " + (what.Length > 0 ? "blocked by " + what : "bare") + ", open offerings " + Waiting.Count + ".";
    }

#if DEBUG
    // Debug: sets the finished stages directly (0 to 3), the bucket's count, and whether a stage is under way.
    internal static void DebugStage(int finished, bool digging)
    {
        if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can change the tunnel.");
        var state = Mod.Engine.ExportState();
        for (int i = 0; i < MotelDefinition.TunnelIds.Length; i++)
        {
            var u = state.Upgrades.First(s => s.BaseId == MotelDefinition.BaseId && s.UpgradeId == MotelDefinition.TunnelIds[i]);
            u.Stage = i < finished ? UpgradeStage.Complete : i == finished && digging ? UpgradeStage.Constructing : UpgradeStage.RightsMissing;
            u.CompletedCycles = i < finished ? 1 : 0;
            if (i >= finished) u.StoryStep = 0;
        }
        var cellar = state.Upgrades.First(s => s.BaseId == MotelDefinition.BaseId && s.UpgradeId == MotelDefinition.CellarId);
        cellar.Offerings = finished == 0 ? 0 : Needed(finished - 1);
        if (digging && finished < MotelDefinition.TunnelIds.Length) cellar.Offerings = Needed(finished);
        state.Revision++;
        Mod.Engine.RestoreState(state);
        Mod.Changed();
        Mod.Log("baseddiag: tunnel set to " + finished + " finished stage(s)" + (digging ? ", the next one under way" : "") + ", bucket " + cellar.Offerings + "; revision " + state.Revision + ".");
    }

    internal static void DebugOffer(int amount)
    {
        if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can fill the bucket from the console.");
        if (!Apply(-1, new Packet { Kind = "offer", Id = Guid.NewGuid().ToString("N"), Amount = amount, What = amount + "x console" }))
            throw new InvalidOperationException("the bucket refused " + amount + ".");
    }

    internal static void DebugOfferHeld() => Offer();

    // The game's Equip takes the new slot in hand and leaves the old one there; the number keys put the old one away first.
    internal static void DebugEquip(PlayerInventory inventory, HotbarSlot slot)
    {
        if (inventory.EquippedSlotIndex != -1) inventory.equippedSlot?.Deselect();
        inventory.Equip(slot);
    }

    // Takes the hotbar slot that holds the item in hand, as the player does with its number key.
    internal static void DebugHold(string itemId)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance ?? throw new InvalidOperationException("no player inventory.");
        foreach (var slot in inventory.hotbarSlots)
        {
            if (slot?.ItemInstance == null || slot.ItemInstance.ID != itemId) continue;
            DebugEquip(inventory, slot);
            Mod.Log("baseddiag: tunnel hold: " + slot.ItemInstance.Quantity + "x " + itemId + " in hand (slot " + inventory.EquippedSlotIndex + ").");
            return;
        }
        throw new InvalidOperationException("no hotbar slot holds " + itemId + ".");
    }
#endif
}
