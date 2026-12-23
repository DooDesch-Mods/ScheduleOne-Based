using Based.Core;
using Based.Runtime;
using Based.UI;
using HarmonyLib;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Product;
using Newtonsoft.Json;
using UnityEngine;
using SideCallSpec = Sideload.Api.CallSpec;
using SideCalls = Sideload.Api.Calls;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Mr. Vance's hidden quest, Update 1: the congregation flyer at the tunnel's breach, the morning after it the three year jars
// on his shelf and the hymn note in the west arm, a call from "Room One" at 3:33 every night until a player answers, his night
// talk about shrooms from below, the "Show him the mix" choice, and the whisper and the eyes when a player takes the mix.
//
// Shared state lives in the story step of the third tunnel stage (vance.tunnel-3) as bit flags: which piece was taken and
// whether the morning after the flyer has come. Only the host changes it; a client asks the host and gets its item once the
// host says yes, so a piece can be taken once per world. Whether a player answered the call is the player's own mark in that
// stage's SeenBy list. The call, the reading panel, the whisper and the eyes run on the peer of the player they are for.
internal static class VanceQuest
{
    internal enum Piece { Flyer, Hymn, JarWall, JarSpoon, JarCandy }
    internal enum Mix { None, Right, Wrong }

    internal const int FlyerTaken = 1, Revealed = 2, HymnTaken = 4, JarWallTaken = 8, JarSpoonTaken = 16, JarCandyTaken = 32;

    // Player-visible lines.
    internal const string LineCall = "First the wall weeps. Then the spoon. Then the sweet.";
    internal const string CallerName = "Room One";
    internal const string LineNotYet = "Not yet.";
    internal const string ChoiceMixText = "Show him the mix";
    private static readonly string[] NightLines =
    {
        "Bring me the pale caps from below. The sewer grows them. I can smell them through the wall.",
        "Shrooms, landlord. The kind that grow in the dark, down where the pipes sweat. From below.",
        "That cold chamber of yours down in the sewer. Things grow in it that never saw the sun. Bring me those."
    };

    private const string Wire = "BASED-VANCEQUEST1:";
    private const string CallId = "based.vance.roomone";
    private const float ResendInterval = 3f, RingSeconds = 90f, MixRefresh = .5f, TripDelay = VanceJuiceMoments.SwallowSeconds, EyesSeconds = 1f;
    private const int MaxSends = 20;

    private static string UpgradeId => MotelDefinition.TunnelIds[2];
    private static UpgradeState State => Mod.Engine.GetUpgrade(MotelDefinition.BaseId, UpgradeId);

    /// <summary>True once the breakthrough stands: from then on the quest lives.</summary>
    internal static bool Active => State.Stage == UpgradeStage.Complete;
    internal static int Flags => Active ? State.StoryStep : 0;

    internal static int Bit(Piece piece) => piece switch
    {
        Piece.Flyer => FlyerTaken,
        Piece.Hymn => HymnTaken,
        Piece.JarWall => JarWallTaken,
        Piece.JarSpoon => JarSpoonTaken,
        _ => JarCandyTaken
    };

    internal static string ItemId(Piece piece) => piece switch
    {
        Piece.Flyer => VanceQuestItems.Flyer,
        Piece.Hymn => VanceQuestItems.Hymn,
        Piece.JarWall => VanceQuestItems.JarWall,
        Piece.JarSpoon => VanceQuestItems.JarSpoon,
        _ => VanceQuestItems.JarCandy
    };

    // The flyer lies from the breakthrough on; the hymn and the jars from the morning after the flyer was taken.
    private static bool Wanted(Piece piece, int flags) =>
        (flags & Bit(piece)) == 0 && (piece == Piece.Flyer || (flags & Revealed) != 0);

    private static readonly Piece[] AllPieces = { Piece.Flyer, Piece.Hymn, Piece.JarWall, Piece.JarSpoon, Piece.JarCandy };
    private static readonly HashSet<Piece> Forced = new();
    private static readonly Dictionary<string, bool> Applied = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Warned = new();
    private static bool _listening, _wasActive;
    private static float _next, _tripAt, _nextMix;
    private static int _ringDay = -1;
    private static int _heldDay = -1;
    // True while the call rings because the night reached 3:33; only that call is withdrawn when the night is over, a
    // call from the console rings out on its own.
    private static bool _ringByNight;
    private static Mix _mix;
    private static string _mixName = "";
    private static Sprite? _callerPicture;

    private sealed class Packet
    {
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string Item { get; set; } = "";
        public bool Accepted { get; set; }
        public string Reason { get; set; } = "";
    }

    private sealed class Pending
    {
        public Packet Packet = null!;
        public float NextSend;
        public int Sends;
    }

    private static readonly Dictionary<Piece, Pending> Waiting = new();

    internal static void Listen()
    {
        if (_listening) return;
        NativeBus.HostReceived += ReceiveHost;
        NativeBus.ClientReceived += ReceiveClient;
        _listening = true;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Per frame and per second
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Tick()
    {
        VanceQuestUi.Tick();
        VanceQuestThrone.Tick();
        ResendTick();
        PollReading();
        if (_tripAt > 0f && Time.unscaledTime >= _tripAt)
        {
            _tripAt = 0f;
            VanceJuiceMoments.Hit();
            bool whispered = VanceQuestUi.Whisper();
            int eyes = VanceQuestUi.ShowEyes(EyesSeconds);
            Mod.Log("Vance quest: the mix takes hold: whisper " + (whispered ? "played" : "not played") + ", " + eyes + " pair(s) of eyes on the walls for " + EyesSeconds.ToString("0.0") + " s.");
        }
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        SlowTick();
    }

    private static void SlowTick()
    {
        bool active = Active;
        if (active != _wasActive)
        {
            _wasActive = active;
            Mod.Log("Vance quest: " + (active ? "begins, the breakthrough stands (flags " + Flags + ")." : "is dormant, the breakthrough does not stand."));
        }
        int flags = Flags;
        foreach (var piece in AllPieces)
        {
            bool wanted = active && Wanted(piece, flags) || Forced.Contains(piece);
            bool built = VanceQuestWorld.IsBuilt(piece);
            if (!wanted && built) VanceQuestWorld.Remove(piece, active ? "taken" : "the quest is dormant");
            else if (wanted && !built && (Forced.Contains(piece) || VanceQuestWorld.PlayerNear(piece)))
            {
                try { VanceQuestWorld.Build(piece, Take); }
                catch (Exception error) { Mod.Error("Vance quest: the " + piece + " pick-up could not be built: " + error); }
            }
        }
        if (active) CallTick(flags);
        VanceQuestThrone.SlowTick(active);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Taking a piece: the host decides, the taker gets the item
    // ---------------------------------------------------------------------------------------------------------------

    private static void Take(Piece piece)
    {
        if (!Active)
        {
            Mod.Warn("Vance quest: " + piece + " not taken, the quest is dormant.");
            return;
        }
        if (Waiting.ContainsKey(piece))
        {
            Mod.Log("Vance quest: " + piece + " not taken again, the host has not answered yet.");
            return;
        }
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        if (inventory == null)
        {
            Mod.Warn("Vance quest: " + piece + " not taken, there is no player inventory.");
            return;
        }
        var definition = Il2CppScheduleOne.Registry.GetItem(ItemId(piece));
        if (definition == null)
        {
            Mod.Error("Vance quest: " + piece + " not taken, the item " + ItemId(piece) + " is not registered.");
            return;
        }
        if (!inventory.CanItemFitInInventory(definition.GetDefaultInstance(1), 1))
        {
            Mod.Log("Vance quest: " + piece + " not taken, the inventory is full.");
            Notices.Send(Text.T("Congregation of the Long Night"), Text.T("No room in your pockets."), null, 5f, false);
            return;
        }
        if (NativeBus.IsHost)
        {
            if (ApplyTake(-1, "host-" + Guid.NewGuid().ToString("N"), piece)) Give(piece);
            return;
        }
        var packet = new Packet { Kind = "take", Id = Guid.NewGuid().ToString("N"), Item = piece.ToString() };
        Waiting[piece] = new Pending { Packet = packet };
        Mod.Log("Vance quest: asking the host for " + piece + " (" + packet.Id + ").");
        ResendTick();
    }

    private static void Give(Piece piece)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        var definition = Il2CppScheduleOne.Registry.GetItem(ItemId(piece));
        if (inventory == null || definition == null)
        {
            Mod.Error("Vance quest: the host gave " + piece + " away but this player cannot receive " + ItemId(piece) + " (" + (inventory == null ? "no inventory" : "item missing") + ").");
            return;
        }
        var instance = definition.GetDefaultInstance(1);
        if (!inventory.CanItemFitInInventory(instance, 1))
        {
            Mod.Error("Vance quest: " + ItemId(piece) + " was taken from the world but the inventory filled up meanwhile; it is lost.");
            return;
        }
        inventory.AddItemToInventory(instance);
        VanceJuiceMoments.Find(ItemId(piece));
        VanceQuestWorld.Remove(piece, "taken by this player");
        Mod.Log("Vance quest: " + ItemId(piece) + " added to the inventory.");
    }

    // Host: marks the piece as taken. A packet that arrives again after a lost answer counts as the same take.
    private static bool ApplyTake(int peer, string packetId, Piece piece)
    {
        string who = peer < 0 ? "the host" : "peer " + peer;
        if (Applied.TryGetValue(packetId, out bool before))
        {
            Mod.Log("Vance quest: take " + packetId + " (" + piece + ") from " + who + " arrived again; answered " + (before ? "yes" : "no") + " before.");
            return before;
        }
        bool ok = ApplyTakeOnce(who, piece);
        Applied[packetId] = ok;
        return ok;
    }

    private static bool ApplyTakeOnce(string who, Piece piece)
    {
        if (!Active)
        {
            Mod.Warn("Vance quest: " + piece + " from " + who + " refused, the breakthrough does not stand.");
            return false;
        }
        int flags = Flags;
        if ((flags & Bit(piece)) != 0)
        {
            Mod.Log("Vance quest: " + piece + " from " + who + " refused, it was taken already (flags " + flags + ").");
            return false;
        }
        if (piece != Piece.Flyer && (flags & Revealed) == 0)
        {
            Mod.Warn("Vance quest: " + piece + " from " + who + " refused, the morning after the flyer has not come (flags " + flags + ").");
            return false;
        }
        int next = flags | Bit(piece);
        var result = Mod.Engine.AdvanceStory(MotelDefinition.BaseId, UpgradeId, next);
        if (!result.Applied)
        {
            Mod.Warn("Vance quest: " + piece + " from " + who + " refused: " + result.Reason + ".");
            return false;
        }
        Mod.Changed();
        Mod.Log("Vance quest: " + piece + " taken by " + who + "; flags " + flags + " -> " + next + "; revision " + result.Revision + ".");
        return true;
    }

    private static void ResendTick()
    {
        if (NativeBus.IsHost || Waiting.Count == 0) return;
        float now = Time.unscaledTime;
        foreach (var pair in Waiting.Where(p => now >= p.Value.NextSend).ToArray())
        {
            var pending = pair.Value;
            if (pending.Sends >= MaxSends)
            {
                Waiting.Remove(pair.Key);
                Mod.Warn("Vance quest: the host never answered for " + pair.Key + " after " + pending.Sends + " sends; giving up.");
                continue;
            }
            pending.NextSend = now + ResendInterval;
            pending.Sends++;
            NativeBus.SendToHost(Wire + JsonConvert.SerializeObject(pending.Packet));
            if (pending.Sends > 1) Mod.Log("Vance quest: take " + pending.Packet.Id + " sent to the host again (" + pending.Sends + ").");
        }
    }

    private static void ReceiveHost(int peer, string payload)
    {
        if (!payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty take.");
            if (packet.Kind != "take") throw new InvalidOperationException("Unexpected kind '" + packet.Kind + "'.");
            if (!Enum.TryParse(packet.Item, out Piece piece) || !Enum.IsDefined(typeof(Piece), piece)) throw new InvalidOperationException("Unknown piece '" + packet.Item + "'.");
            bool accepted = ApplyTake(peer, packet.Id, piece);
            NativeBus.SendToPeer(peer, Wire + JsonConvert.SerializeObject(new Packet { Kind = "ack", Id = packet.Id, Item = packet.Item, Accepted = accepted, Reason = accepted ? "taken" : "refused" }));
        }
        catch (Exception error) { Mod.Warn("Vance quest: rejected message from peer " + peer + ": " + error.Message); }
    }

    private static void ReceiveClient(string payload)
    {
        if (NativeBus.IsHost || !payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty answer.");
            if (packet.Kind != "ack") throw new InvalidOperationException("Unexpected answer kind '" + packet.Kind + "'.");
            if (!Enum.TryParse(packet.Item, out Piece piece)) throw new InvalidOperationException("Unknown piece '" + packet.Item + "'.");
            if (!Waiting.TryGetValue(piece, out var pending) || pending.Packet.Id != packet.Id)
            {
                Mod.Log("Vance quest: answer " + packet.Id + " ignored, no open request for " + packet.Item + " with that id.");
                return;
            }
            Waiting.Remove(piece);
            if (!packet.Accepted)
            {
                Mod.Warn("Vance quest: the host refused " + piece + " (" + packet.Reason + "); it was taken already.");
                return;
            }
            Mod.Log("Vance quest: the host gave " + piece + " after " + pending.Sends + " send(s).");
            Give(piece);
        }
        catch (Exception error) { Mod.Warn("Vance quest: rejected answer from the host: " + error.Message); }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The morning after the flyer (host)
    // ---------------------------------------------------------------------------------------------------------------

    internal static void SleepEnded()
    {
        if (!Active)
        {
            Mod.Log("Vance quest: the morning passes, the breakthrough does not stand yet.");
            return;
        }
        int flags = Flags;
        if ((flags & FlyerTaken) == 0)
        {
            Mod.Log("Vance quest: the morning passes, nobody took the flyer yet (flags " + flags + ").");
            return;
        }
        if ((flags & Revealed) != 0)
        {
            Mod.Log("Vance quest: the morning passes, the jars and the hymn are out already (flags " + flags + ").");
            return;
        }
        var result = Mod.Engine.AdvanceStory(MotelDefinition.BaseId, UpgradeId, flags | Revealed);
        if (!result.Applied)
        {
            Mod.Warn("Vance quest: the morning after the flyer could not be recorded: " + result.Reason + ".");
            return;
        }
        Mod.Changed();
        Mod.Log("Vance quest: the morning after the flyer: three jars stand on Mr. Vance's shelf and the hymn note lies in the west arm; flags " + flags + " -> " + (flags | Revealed) + "; revision " + result.Revision + ".");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Reading the flyer and the hymn in the hand
    // ---------------------------------------------------------------------------------------------------------------

    private static void PollReading()
    {
        if (VanceQuestUi.ReaderOpen || VanceQuestUi.ClosedThisFrame) return;
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return;
        string? held = PlayerSingleton<PlayerInventory>.Instance.equippedSlot?.ItemInstance?.ID;
        if (held != VanceQuestItems.Flyer && held != VanceQuestItems.Hymn) return;
        if (!GameInput.GetButtonDown(GameInput.ButtonCode.PrimaryClick) || GameInput.IsTyping) return;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || PlayerSingleton<PlayerCamera>.Instance.activeUIElements.Count > 0) return;
        if (VancePapers.WallAhead) return;
        Read(held == VanceQuestItems.Flyer);
    }

    internal static void Read(bool flyer)
    {
        VanceQuestUi.ShowReader(Text.T(flyer ? VanceQuestItems.FlyerTitle : VanceQuestItems.HymnTitle), Text.T(flyer ? VanceQuestItems.FlyerBody : VanceQuestItems.HymnBody), handwritten: !flyer);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The call from Room One (this peer's player)
    // ---------------------------------------------------------------------------------------------------------------

    internal static bool Answered()
    {
        string id = NativeBus.LocalPlayerId;
        return id.Length > 0 && State.SeenBy.Contains(id);
    }

    private static void CallTick(int flags)
    {
        if ((flags & FlyerTaken) == 0) return;
        if (!NetworkSingleton<TimeManager>.InstanceExists) return;
        int time = NetworkSingleton<TimeManager>.Instance.CurrentTime;
        bool window = time >= 333 && time < 400;
        // A call still ringing when the night is over is the one a sleeper missed.
        if (!window && _ringByNight && SideCalls.Available && SideCalls.IsRinging(CallId))
        {
            _ringByNight = false;
            SideCalls.Withdraw(CallId, "the night is over");
            Mod.Log("Vance quest: the call from " + CallerName + " went unanswered; it comes again tomorrow night.");
            return;
        }
        if (!window) return;
        string id = NativeBus.LocalPlayerId;
        if (id.Length == 0)
        {
            WarnOnce("noid", "Vance quest: no call, this peer has no player id yet.");
            return;
        }
        if (Answered()) return;
        var player = Player.Local;
        if (player == null || player.IsSleeping) return;
        int day = NetworkSingleton<TimeManager>.Instance.ElapsedDays;
        if (_ringDay == day) return;
        if (VanceTripWorld.Inside)
        {
            // Nobody picks up a phone in a trip; it rings as soon as they are out, or tomorrow night.
            if (_heldDay != day) Mod.Log("Vance quest: the call waits, the player is inside a trip.");
            _heldDay = day;
            return;
        }
        _ringDay = day;
        _ringByNight = Ring("3:33 on day " + day);
    }

    internal static bool Ring(string why)
    {
        if (!SideCalls.Available)
        {
            WarnOnce("nocalls", "Vance quest: the call from " + CallerName + " cannot ring, Sideload phone calls are not available.");
            return false;
        }
        _callerPicture ??= CallerPicture();
        var spec = new SideCallSpec
        {
            CallerName = Text.T(CallerName),
            Lines = new[] { Text.T(LineCall) },
            Picture = _callerPicture,
            RingAgainIfHungUp = true,
            RingForSeconds = RingSeconds
        };
        var handle = SideCalls.Ring(CallId, spec);
        handle.OnAnswered(() => CallAnswered("answered"));
        handle.OnHeard(() => Mod.Log("Vance quest: the call from " + CallerName + " was heard to the end."));
        handle.OnMissed(() => Mod.Log("Vance quest: the call from " + CallerName + " rang out unanswered."));
        handle.OnDeclined(() => Mod.Log("Vance quest: the call from " + CallerName + " was declined; it comes again tomorrow night."));
        if (!handle.Placed)
        {
            Mod.Warn("Vance quest: Sideload did not place the call from " + CallerName + " (" + why + ").");
            return false;
        }
        Mod.Log("Vance quest: the phone rings with the call from " + CallerName + " (" + why + ").");
        return true;
    }

    internal static void CallAnswered(string how)
    {
        string id = NativeBus.LocalPlayerId;
        var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == MotelDefinition.BaseId);
        if (site == null)
        {
            Mod.Warn("Vance quest: the answered call is not recorded, the motel site is not registered.");
            return;
        }
        Mod.Log("Vance quest: the call from " + CallerName + " was " + how + " by " + id + ": \"" + LineCall + "\"");
        Secrets.MarkSeen(site, UpgradeId);
    }

    // A dark square with a pale mark, the caller's picture on the card.
    private static Sprite? CallerPicture()
    {
        try
        {
            const int S = 48;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                bool mark = x >= 20 && x < 28 && y >= 10 && y < 38;
                px[y * S + x] = mark ? new Color32(214, 200, 160, 255) : new Color32(30, 22, 20, 255);
            }
            var texture = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "Based_RoomOneCaller" };
            texture.SetPixels32(px);
            texture.Apply();
            texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, S, S), new Vector2(.5f, .5f), 100f);
            sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return sprite;
        }
        catch (Exception error)
        {
            Mod.Warn("Vance quest: the caller's picture could not be drawn; the card shows the default: " + error.Message);
            return null;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Mr. Vance's talk
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>True from the flyer on, at night: his general lines then include the ones about shrooms from below.</summary>
    private static bool NightTalk()
    {
        if (!Active || (Flags & FlyerTaken) == 0 || !NetworkSingleton<TimeManager>.InstanceExists) return false;
        int time = NetworkSingleton<TimeManager>.Instance.CurrentTime;
        return time >= 2000 || time < 600;
    }

    internal const string LineAfterFlyer = "Nineteen ninety-four. They're still awake down there. Sleep, landlord. Look at my shelf in the morning.";

    /// <summary>His line from the flyer until the morning after it, which sends the player to sleep; null otherwise.</summary>
    internal static string? FlyerLine() => Active && (Flags & FlyerTaken) != 0 && (Flags & Revealed) == 0 ? LineAfterFlyer : null;

    /// <summary>The extra general lines of this moment; empty when the quest does not add any.</summary>
    internal static string[] ExtraGeneral() => NightTalk() ? NightLines : Array.Empty<string>();

    /// <summary>Changes whenever the quest changes what he says or offers, so his talk is rebuilt before the player presses the key.</summary>
    internal static int TalkKey() => (int)MixOffer() + (NightTalk() ? 3 : 0) + (FlyerLine() != null ? 6 : 0) + (VanceTrips.Vigil() ? 12 : 0) + (VanceHangouts.TonightReady() ? 24 : 0);

    /// <summary>Whether the player carries the right mix, a wrong-order mix of the same wares, or neither. Cached for half a second.</summary>
    internal static Mix MixOffer(bool refresh = false)
    {
        if (!refresh && Time.unscaledTime < _nextMix) return _mix;
        _nextMix = Time.unscaledTime + MixRefresh;
        string name = "";
        var now = Active ? ScanInventory(out name) : Mix.None;
        _mixName = name;
        if (now != _mix) Mod.Log("Vance quest: the player now carries " + (now == Mix.None ? "no mix of his" : now == Mix.Right ? "the right mix (" + _mixName + ")" : "his wares in the wrong order (" + _mixName + ")") + ".");
        _mix = now;
        return _mix;
    }

    /// <summary>The player chose "Show him the mix": by day he gives it back, at night he feeds it to the player (VanceFeeding).</summary>
    internal static void MixShown()
    {
        var kind = MixOffer(refresh: true);
        Mod.Log("Vance quest: the player showed Mr. Vance a mix; it was " + (kind == Mix.Right ? "the right order: \"" + LineNotYet + "\" until the talk, the letters and the harvest are done, then tonight" : kind == Mix.Wrong ? "the wrong order: he hints at the jars" : "no longer in the inventory") + ".");
        // The right mix with everything done asks the host for "Tonight."; before that his answer is "Not yet." and a hint.
        if (kind != Mix.Right) return;
        VanceHangouts.MixShownRight();
        VanceFeeding.Shown();
    }

    private static Mix ScanInventory(out string name)
    {
        name = "";
        var best = Mix.None;
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return best;
        var slots = PlayerSingleton<PlayerInventory>.Instance.hotbarSlots;
        for (int i = 0; i < slots.Count; i++)
        {
            var product = slots[i]?.ItemInstance?.TryCast<ProductItemInstance>();
            var definition = product?.Definition?.TryCast<ProductDefinition>();
            if (definition == null) continue;
            var kind = Classify(definition);
            if (kind > best)
            {
                best = kind;
                name = definition.Name + " [" + definition.ID + "]";
            }
        }
        return best;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The recipe chain
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Walks the product's recipes back to its root. Right: the shroom base, then Wall Sweat, Spoon Dust and Cave Candy, in that
    /// order. Wrong: the same three wares in another order. The walk reads the mixers each step added, not the effects.
    /// </summary>
    internal static Mix Classify(ProductDefinition definition)
    {
        var chains = new List<List<string>>();
        Walk(definition, new List<string>(), chains, new HashSet<string>(StringComparer.Ordinal), 0);
        string wall = MotelVanceWares.Ids[0], spoon = MotelVanceWares.Ids[1], candy = MotelVanceWares.Ids[2];
        var best = Mix.None;
        foreach (var chain in chains)
        {
            // The last entry is the root product; the mixers before it run from the top down.
            string root = chain[chain.Count - 1];
            if (root != "root:shroom" || chain.Count != 4) continue;
            var applied = new List<string> { chain[2], chain[1], chain[0] };
            if (applied[0] == wall && applied[1] == spoon && applied[2] == candy) return Mix.Right;
            if (applied.Contains(wall) && applied.Contains(spoon) && applied.Contains(candy)) best = Mix.Wrong;
        }
        return best;
    }

    private static void Walk(ProductDefinition definition, List<string> mixers, List<List<string>> chains, HashSet<string> path, int depth)
    {
        if (depth > 6 || !path.Add(definition.ID)) return;
        bool stepped = false;
        var recipes = definition.Recipes;
        for (int i = 0; recipes != null && i < recipes.Count; i++)
        {
            var recipe = recipes[i];
            if (recipe == null || recipe.Ingredients == null) continue;
            ProductDefinition? input = null;
            string? mixer = null;
            for (int k = 0; k < recipe.Ingredients.Count; k++)
            {
                var item = recipe.Ingredients[k]?.Item;
                if (item == null) continue;
                var asProduct = item.TryCast<ProductDefinition>();
                if (asProduct != null) input = asProduct;
                else mixer = item.ID;
            }
            // A mix that adds an effect the product already has outputs the product itself: that recipe goes nowhere.
            if (input == null || mixer == null || input.ID == definition.ID) continue;
            stepped = true;
            Walk(input, new List<string>(mixers) { mixer }, chains, path, depth + 1);
        }
        if (!stepped)
        {
            var chain = new List<string>(mixers) { "root:" + definition.ID };
            chains.Add(chain);
        }
        path.Remove(definition.ID);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Taking the mix (this peer's player)
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Consumed(Player player, ProductItemInstance? product)
    {
        if (player == null || product == null || player != Player.Local) return;
        var definition = product.Definition?.TryCast<ProductDefinition>();
        if (definition == null) return;
        var kind = Classify(definition);
        if (kind != Mix.Right)
        {
            Mod.Log("Vance quest: " + definition.ID + " consumed; the chain is " + kind + ", a plain trip.");
            return;
        }
        _tripAt = Time.unscaledTime + TripDelay;
        VanceJuiceMoments.Swallow();
        Mod.Log("Vance quest: the right mix (" + definition.ID + ") was taken; the whisper and the eyes follow in " + TripDelay.ToString("0.0") + " s.");
    }

    /// <summary>True while the mix goes down and has not taken hold yet.</summary>
    internal static bool Swallowing => _tripAt > 0f;

    /// <summary>True while the local player's active product is the right mix.</summary>
    internal static bool UnderVigil()
    {
        var player = Player.Local;
        var definition = player?.ConsumedProduct?.Definition?.TryCast<ProductDefinition>();
        return definition != null && Classify(definition) == Mix.Right;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Misc
    // ---------------------------------------------------------------------------------------------------------------

    private static void WarnOnce(string key, string message)
    {
        if (Warned.Add(key)) Mod.Warn(message);
    }

    internal static void Reset()
    {
        VanceQuestWorld.Reset();
        VanceQuestUi.Reset();
        VanceQuestThrone.Reset();
        Forced.Clear();
        Applied.Clear();
        Warned.Clear();
        Waiting.Clear();
        _wasActive = false;
        _ringDay = -1;
        _tripAt = 0f;
        _next = _nextMix = 0f;
        _mix = Mix.None;
        _mixName = "";
        _callerPicture = null;
    }

    internal static string Describe()
    {
        int flags = Flags;
        string sideload = SideCalls.Available ? (SideCalls.IsRinging(CallId) ? "ringing" : "idle") : "unavailable";
        return "vance quest: active " + Active + ", flags " + flags + " (flyer " + ((flags & FlyerTaken) != 0) + ", revealed " + ((flags & Revealed) != 0)
            + ", hymn " + ((flags & HymnTaken) != 0) + ", jars " + ((flags & JarWallTaken) != 0) + "/" + ((flags & JarSpoonTaken) != 0) + "/" + ((flags & JarCandyTaken) != 0)
            + "), call answered by this player " + Answered() + ", call " + sideload + ", mix " + _mix + ", night talk " + NightTalk() + ", " + VanceQuestWorld.Describe() + ".";
    }

#if DEBUG
    // baseddiag site=motelroom quest [status | step <0-3> | spawn <flyer|hymn|jars|all|clear> | take <piece> | night | call [answer|reset] |
    // mix <right|wrong|status> | eyes [seconds] | whisper | read <flyer|hymn> | throne [sit|status] | vance]
    internal static string Debug(List<string> args)
    {
        string what = args.Count > 1 ? args[1].ToLowerInvariant() : "status";
        switch (what)
        {
            case "status":
                return Describe() + " " + VanceQuestItems.Describe() + ". " + VanceQuestUi.Describe() + ". " + VanceQuestThrone.Describe();
            case "step":
            {
                if (args.Count < 3 || !int.TryParse(args[2], out int level) || level < 0 || level > 3) throw new ArgumentException("quest step <0|1|2|3>: 0 nothing, 1 flyer taken, 2 and the morning after, 3 everything taken");
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can set the quest.");
                int value = level switch { 0 => 0, 1 => FlyerTaken, 2 => FlyerTaken | Revealed, _ => FlyerTaken | Revealed | HymnTaken | JarWallTaken | JarSpoonTaken | JarCandyTaken };
                var result = Mod.Engine.SetStory(MotelDefinition.BaseId, UpgradeId, value);
                if (result.Applied) Mod.Changed();
                Applied.Clear();
                return "quest step " + level + " = flags " + value + ": " + result.Reason;
            }
            case "spawn":
            {
                string which = args.Count > 2 ? args[2].ToLowerInvariant() : "all";
                if (which == "clear")
                {
                    Forced.Clear();
                    VanceQuestWorld.RemoveAll("debug clear");
                    return "quest spawn: cleared";
                }
                var chosen = which switch
                {
                    "flyer" => new[] { Piece.Flyer },
                    "hymn" => new[] { Piece.Hymn },
                    "jars" => new[] { Piece.JarWall, Piece.JarSpoon, Piece.JarCandy },
                    "all" => AllPieces,
                    _ => throw new ArgumentException("quest spawn <flyer|hymn|jars|all|clear>")
                };
                foreach (var piece in chosen)
                {
                    Forced.Add(piece);
                    VanceQuestWorld.Build(piece, Take);
                }
                return "quest spawn " + which + ": " + VanceQuestWorld.Describe();
            }
            case "take":
            {
                if (args.Count < 3 || !Enum.TryParse(args[2], true, out Piece piece)) throw new ArgumentException("quest take <Flyer|Hymn|JarWall|JarSpoon|JarCandy>");
                Take(piece);
                return "quest take " + piece + ": asked";
            }
            case "night":
                SleepEnded();
                return "quest night: the morning hook ran";
            case "call":
            {
                string sub = args.Count > 2 ? args[2].ToLowerInvariant() : "now";
                if (sub == "answer")
                {
                    CallAnswered("answered by the console");
                    if (SideCalls.IsRinging(CallId)) SideCalls.Withdraw(CallId, "answered by the console");
                    return "quest call: answer recorded";
                }
                if (sub == "reset")
                {
                    var result = Mod.Engine.MarkSeen(MotelDefinition.BaseId, UpgradeId, NativeBus.LocalPlayerId, reset: true);
                    if (result.Applied) Mod.Changed();
                    _ringDay = -1;
                    return "quest call: answered marks cleared: " + result.Reason;
                }
                return "quest call: " + (Ring("console") ? "ringing" : "not placed");
            }
            case "mix":
            {
                string sub = args.Count > 2 ? args[2].ToLowerInvariant() : "status";
                if (sub == "status") return "quest mix: " + MixOffer(refresh: true) + " " + _mixName;
                if (sub == "use") return UseMix();
                if (sub != "right" && sub != "wrong") throw new ArgumentException("quest mix <right|wrong|status>");
                return GiveMix(sub == "right");
            }
            case "kit": return KitStatus(args.Count > 2 ? args[2] : "ogkush");
            case "eyes":
            {
                float seconds = args.Count > 2 && float.TryParse(args[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) ? s : EyesSeconds;
                return "quest eyes: " + VanceQuestUi.ShowEyes(seconds) + " panels";
            }
            case "whisper":
                return "quest whisper: " + (VanceQuestUi.Whisper() ? "played" : "failed");
            case "read":
                if (args.Count < 3) throw new ArgumentException("quest read <flyer|hymn>");
                Read(args[2].Equals("flyer", StringComparison.OrdinalIgnoreCase));
                return "quest read: opened";
            case "throne":
                return VanceQuestThrone.Debug(args);
            case "icons":
                return VanceQuestIconStudio.Render(args.Count > 2 ? args[2] : System.IO.Path.Combine(Environment.CurrentDirectory, "BasedVanceIcons"));
            case "vance":
                return "quest vance: mix " + MixOffer(refresh: true) + ", night talk " + NightTalk() + ", extra lines " + ExtraGeneral().Length + ", flyer line " + (FlyerLine() != null) + ", talk key " + TalkKey();
            default:
                throw new ArgumentException("quest status | step <0-3> | spawn <flyer|hymn|jars|all|clear> | take <piece> | night | call [now|answer|reset] | mix <right|wrong|status> | eyes [s] | whisper | read <flyer|hymn> | throne [status|sit] | vance");
        }
    }

    // Takes one Vigil from the hotbar the way the product in the hand does.
    private static string UseMix()
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance ?? throw new InvalidOperationException("No player inventory.");
        for (int i = 0; i < inventory.hotbarSlots.Count; i++)
        {
            var slot = inventory.hotbarSlots[i];
            var product = slot?.ItemInstance?.TryCast<ProductItemInstance>();
            var definition = product?.Definition?.TryCast<ProductDefinition>();
            if (definition == null || Classify(definition) != Mix.Right) continue;
            Player.Local.ConsumeProduct(product);
            slot!.ChangeQuantity(-1);
            return "quest mix: took one " + definition.ID;
        }
        return "quest mix: no Vigil in the hotbar";
    }

    // What the hotbar holds of the things a story scene needs, for the script that hands them out.
    private static string KitStatus(string productId)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        if (inventory == null) return "quest kit: no player inventory";
        int product = 0, trimmers = 0, bags = 0, mixes = 0, free = 0;
        var other = new List<string>();
        for (int i = 0; i < inventory.hotbarSlots.Count; i++)
        {
            var item = inventory.hotbarSlots[i]?.ItemInstance;
            if (item == null) { free++; continue; }
            var definition = item.Definition?.TryCast<ProductDefinition>();
            if (definition != null && Classify(definition) == Mix.Right) mixes += item.Quantity;
            else if (item.ID == productId) product += item.Quantity;
            else if (item.ID == "trimmers") trimmers += item.Quantity;
            else if (item.ID == "trashbag") bags += item.Quantity;
            else other.Add(item.ID + "x" + item.Quantity);
        }
        float cash = inventory.cashInstance != null ? inventory.cashInstance.Balance : 0f;
        return "quest kit: product=" + product + " trimmers=" + trimmers + " trashbag=" + bags + " mix=" + mixes + " free=" + free + " cash=" + (int)cash
            + " other=" + (other.Count > 0 ? string.Join(",", other) : "none");
    }

    // Builds a chain of shroom products the way the mixing station records them: the base shroom, then each of Mr. Vance's wares,
    // every step a new product with its recipe, and puts the last one in the inventory.
    private static string GiveMix(bool right)
    {
        var manager = NetworkSingleton<ProductManager>.Instance ?? throw new InvalidOperationException("The product manager is not ready.");
        var inventory = PlayerSingleton<PlayerInventory>.Instance ?? throw new InvalidOperationException("No player inventory.");
        string[] order = right
            ? new[] { MotelVanceWares.Ids[0], MotelVanceWares.Ids[1], MotelVanceWares.Ids[2] }
            : new[] { MotelVanceWares.Ids[2], MotelVanceWares.Ids[0], MotelVanceWares.Ids[1] };
        string parent = "shroom";
        // One chain per order, made once: another run would announce the same products again.
        foreach (string mixer in order)
        {
            string id = "vigiltest1" + (right ? "r" : "w") + mixer.Replace("based_", "");
            if (Il2CppScheduleOne.Registry.GetItem(id) == null)
            {
                manager.CreateShroom_Server((right ? "" : "Not ") + (mixer == order[^1] ? "The Vigil" : "Vigil base " + mixer.Replace("based_", "")), id, EDrugType.Shrooms,
                    new Il2CppSystem.Collections.Generic.List<string>(),
                    ShroomDefinition.GetAppearanceSettings(new Il2CppSystem.Collections.Generic.List<Il2CppScheduleOne.Effects.Effect>()));
                if (Il2CppScheduleOne.Registry.GetItem(id) == null) throw new InvalidOperationException("The test product " + id + " was not created.");
                manager.CreateMixRecipe(null, parent, mixer, id);
            }
            parent = id;
        }
        var item = Il2CppScheduleOne.Registry.GetItem(parent)!.GetDefaultInstance(5);
        if (!inventory.CanItemFitInInventory(item, 5)) throw new InvalidOperationException("No room for the test product.");
        inventory.AddItemToInventory(item);
        _nextMix = 0f;
        return "quest mix " + (right ? "right" : "wrong") + ": 5x " + parent + " added, chain shroom > " + string.Join(" > ", order);
    }
#endif
}

// S1API has no event for a player consuming a product, so the quest watches the game's own call. Reported upstream as a wish;
// until S1API offers a hook this postfix is the only way to see a consume on the local player.
[HarmonyPatch(typeof(Player), nameof(Player.ConsumeProduct), new Type[] { typeof(ProductItemInstance) })]
internal static class VanceQuestConsumePatch
{
    private static void Postfix(Player __instance, ProductItemInstance __0)
    {
        try { VanceQuest.Consumed(__instance, __0); }
        catch (Exception error) { Mod.Error("Vance quest: the consume check failed: " + error); }
    }
}
