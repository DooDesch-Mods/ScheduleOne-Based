using Based.Core;
using Based.Persistence;
using Based.Runtime;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.PlayerScripts;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The throne bad trip (plan 5.7, a side path any night after chapter 2 opened): under Vigil at night, sitting on the Sewer
// King's throne in the Sewer Office sinks the camera into the trash, the eyes close and the player lands in a cathedral of
// trash (pocket world slot 6). The King, giant, rises from his throne there and chases the player round a ring of pipes
// for two minutes; he catches them or the time runs out. The player wakes lying in the skip bin behind Hyland Medical, the
// pockets empty.
//
// The pockets: when the eyes close, this peer sends every hotbar item (the game's own item JSON) and the cash to the host,
// which keeps them per player in its save (VanceThroneSave) with the King's note on top, and only on the host's yes are
// the slots cleared. A pile lies on the real throne for everyone while any player has one there (story fact
// "vance.throne.<player>" = entries left); its owner takes it back at the throne, as much as the pockets hold. Whatever no
// longer fits goes back to the host, so nothing is lost and nothing is handed out twice (the host removes what it gives;
// a resent request gets the same answer).
internal static class VanceThroneTrip
{
    // Player-visible lines.
    internal const string SpeakerKing = "Sewer King";
    internal const string LineIntro = "Who sat in my chair?";
    internal const string LineMid = "I can smell your pockets.";
    internal const string LineCaught = "Got you. Your pockets stay on my throne.";
    internal const string LineTimeout = "Run, then. Your pockets stay on my throne.";
    internal const string NoteTitle = "From the King";
    internal const string NoteBody = "THIS CHAIR IS MINE.\nI emptied your pockets onto it.\nCount them. I did.\nSit again and I keep the teeth.\n\n- K.";
    internal const string TakeThings = "Take your things";
    internal const string PocketsFull = "Your pockets are full";
    internal const string KingWord = "KING";

    internal const int Slot = 6;
    internal const string KeyPilePrefix = "vance.throne.";
    internal static string KeyPile(string playerId) => KeyPilePrefix + playerId;
    private const string Note = "#note", Cash = "#cash:";
    private const int MaxEntries = 40, MaxEntryLength = 16000;

    internal static readonly VanceTripWorld.Look Look = new() { Ambient = new Color(.33f, .34f, .27f), Fog = new Color(.012f, .014f, .008f) };

    // The skip bin behind Hyland Medical, 47 m east of the throne on the surface (scene dump 2026-12-21): open at the top,
    // floor at y .14. The player lies inside, then stands on its north side, away from the building.
    private const string BinPath = "@Businesses/Hyland Medical/Exterior/Disposal skip bin";
    private static readonly Vector3 BinInsideGuess = new(101.25f, .14f, 71.91f);
    private static readonly Vector3 BinStandGuess = new(101.3f, .06f, 73.9f);

    // Where a dropped throne trip puts the player back: in front of the throne, facing it.
    internal static readonly Vector3 ThroneStand = new(53.2f, -9f, 72.05f);
    internal const float ThroneYaw = 90f;

    private const float ChaseSeconds = 120f, MidAt = 50f, IntroSeconds = 3.6f, CatchDistance = 2.1f, KingScale = 2.6f;

    private enum Stage { Off, Intro, Chase, Ending }

    private static Transform? _root, _king;
    private static Stage _stage;
    private static float _stageAt, _chaseTime, _stepPhase, _kingYaw;
    private static bool _midSaid, _kingStandIn;
    private static readonly List<Vector3> Trail = new();
    private static int _trailIndex;
    private static string _state = "never";

    // The pile on the real throne, the bin scene, the note.
    /// <summary>Debug only: the King stays on his throne and the chase never starts, for shots of the cathedral.</summary>
    internal static bool Hold;
    private static float _nextSlow;
    private static bool _taking, _binBlocked;
    private static Vector3 _binEye;
    private static Quaternion _binLook = Quaternion.identity;
    private static int _binRetakes;
    private static float _binAt = -1f;
    private const string BinBlock = "Based_VanceThroneBin";
    private static string _pockets = "untouched", _taken = "never";

    /// <summary>True while the King's chase in the cathedral runs.</summary>
    internal static bool Running => _stage != Stage.Off;
    private static bool _introSaid, _caught;

    // ---------------------------------------------------------------------------------------------------------------
    // When the throne takes the player
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Whether sitting down now starts the throne trip, and why not.</summary>
    internal static bool Wanted(out string why)
    {
        if (!VanceTrips.Vigil()) { why = "not under Vigil"; return false; }
        if (!VanceStory.Night()) { why = "not at night"; return false; }
        if (VanceStory.Chapter < 2) { why = "chapter " + VanceStory.Chapter + " (the throne trip opens with chapter 2)"; return false; }
        if (VanceTrips.Now != VanceTrips.Phase.Idle) { why = "a trip runs (" + VanceTrips.Now + ")"; return false; }
        why = "under Vigil at night in chapter " + VanceStory.Chapter;
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Host
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Listen()
    {
        VanceStory.HandleData("throne-stash", HostStash);
        VanceStory.HandleData("throne-take", HostTake);
    }

    // arg 0: the pockets of a trip (the King's note goes on top); 1: what a player could not carry, put back as it was.
    private static (bool, string, string) HostStash(int peer, string playerId, int arg, string data)
    {
        List<string>? entries;
        try { entries = JsonConvert.DeserializeObject<List<string>>(data); }
        catch (Exception error) { return (false, "unreadable items: " + error.Message, ""); }
        if (entries == null) return (false, "no item list", "");
        if (entries.Count > MaxEntries || entries.Any(e => string.IsNullOrEmpty(e) || e.Length > MaxEntryLength)) return (false, "the item list is too long or has an empty entry", "");
        var pile = VanceThroneSave.Of(playerId).ToList();
        if (arg == 0 && !pile.Contains(Note)) pile.Insert(0, Note);
        pile.AddRange(entries);
        if (!VanceThroneSave.Put(playerId, pile)) return (false, "no save object on the host", "");
        Sync(playerId, pile.Count, (arg == 0 ? "the pockets of a throne trip" : "put back") + ", " + entries.Count + " entries");
        return (true, "stored " + entries.Count + ", " + pile.Count + " on the throne", "");
    }

    // arg: the empty slots the player has. Cash needs none; everything else takes one slot.
    private static (bool, string, string) HostTake(int peer, string playerId, int arg, string data)
    {
        var pile = VanceThroneSave.Of(playerId).ToList();
        if (pile.Count == 0) return (false, "nothing of " + playerId + " on the throne", "");
        var given = new List<string>();
        var kept = new List<string>();
        int room = Math.Max(0, arg);
        foreach (var entry in pile)
        {
            if (entry.StartsWith(Cash, StringComparison.Ordinal)) given.Add(entry);
            else if (room > 0)
            {
                given.Add(entry);
                room--;
            }
            else kept.Add(entry);
        }
        if (given.Count == 0) return (false, "no room in the pockets (" + pile.Count + " on the throne)", "");
        if (!VanceThroneSave.Put(playerId, kept)) return (false, "no save object on the host", "");
        Sync(playerId, kept.Count, "taken back, " + given.Count + " entries");
        return (true, "gave " + given.Count + ", " + kept.Count + " left", JsonConvert.SerializeObject(given));
    }

    private static void Sync(string playerId, int count, string why)
    {
        if (Mod.Engine.GetFact(KeyPile(playerId)).Value == count) return;
        VanceStory.HostSet(KeyPile(playerId), count, "the throne pile of " + playerId + ": " + why);
    }

    // Host, every few seconds: the facts follow the save's piles (both load from different save parts).
    private static void Reconcile()
    {
        if (!NativeBus.IsHost || VanceThroneSave.Instance == null) return;
        var counts = VanceThroneSave.Counts().ToDictionary(c => c.PlayerId, c => c.Count);
        foreach (var pair in counts) Sync(pair.Key, pair.Value, "the save's pile");
        foreach (var fact in Mod.Engine.FactsStartingWith(KeyPilePrefix))
        {
            string player = fact.Key.Substring(KeyPilePrefix.Length);
            if (fact.Value > 0 && !counts.ContainsKey(player)) Sync(player, 0, "no pile in the save");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The pockets (this peer)
    // ---------------------------------------------------------------------------------------------------------------

    private static int EmptySlots()
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return 0;
        var slots = PlayerSingleton<PlayerInventory>.Instance.hotbarSlots;
        int free = 0;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i] != null && slots[i].ItemInstance == null && !slots[i].IsLocked && !slots[i].IsAddLocked) free++;
        return free;
    }

    /// <summary>Hands every hotbar item and the cash to the host; on its yes the slots are cleared.</summary>
    internal static void EmptyPockets(string why)
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists)
        {
            Mod.Warn("Vance throne: no inventory to empty (" + why + "); the pockets stay as they are.");
            _pockets = "no inventory";
            return;
        }
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        var entries = new List<string>();
        var taken = new List<(Il2CppScheduleOne.PlayerScripts.HotbarSlot Slot, IntPtr Item)>();
        var slots = inventory.hotbarSlots;
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            var item = slot?.ItemInstance;
            if (slot == null || item == null) continue;
            if (slot.IsLocked || slot.IsRemovalLocked)
            {
                Mod.Warn("Vance throne: slot " + i + " (" + item.ID + ") is locked by the game and stays in the pocket.");
                continue;
            }
            string json;
            try { json = item.GetItemData().GetJson(false); }
            catch (Exception error)
            {
                Mod.Error("Vance throne: " + item.ID + " in slot " + i + " could not be written; it stays in the pocket: " + error.Message);
                continue;
            }
            entries.Add(json);
            taken.Add((slot, item.Pointer));
        }
        float cash = inventory.cashInstance != null ? inventory.cashInstance.Balance : 0f;
        if (cash > 0f) entries.Add(Cash + cash.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        _pockets = "asking the host to keep " + taken.Count + " item(s)" + (cash > 0f ? " and $" + cash.ToString("0") : "");
        Mod.Log("Vance throne: the King empties the pockets (" + why + "): " + taken.Count + " item(s), cash " + cash.ToString("0.##") + ".");
        VanceStory.RequestData("throne-stash", 0, JsonConvert.SerializeObject(entries), (ok, reason, _) =>
        {
            if (!ok)
            {
                _pockets = "kept, the host said " + reason;
                Mod.Warn("Vance throne: the host did not take the pockets (" + reason + "); they stay full.");
                return;
            }
            int cleared = 0;
            foreach (var (slot, pointer) in taken)
            {
                if (slot == null || slot.ItemInstance == null || slot.ItemInstance.Pointer != pointer)
                {
                    Mod.Warn("Vance throne: a slot changed before the host answered; it is left as it is now.");
                    continue;
                }
                slot.ClearStoredInstance();
                cleared++;
            }
            if (cash > 0f && Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.Money.MoneyManager>.InstanceExists)
                Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.Money.MoneyManager>.Instance.ChangeCashBalance(-cash, false, false);
            _pockets = "emptied: " + cleared + " slot(s), cash " + cash.ToString("0.##") + " (" + reason + ")";
            Mod.Log("Vance throne: the pockets lie on the throne now: " + _pockets + ".");
        });
    }

    /// <summary>The owner takes their things back from the throne, as much as the pockets hold.</summary>
    internal static void TakeBack(string how)
    {
        if (_taking)
        {
            Mod.Log("Vance throne: take ignored (" + how + "), the host has not answered the last one.");
            return;
        }
        int free = EmptySlots();
        _taking = true;
        Mod.Log("Vance throne: taking the things back from the throne (" + how + "), " + free + " empty slot(s).");
        VanceStory.RequestData("throne-take", free, "", (ok, reason, data) =>
        {
            _taking = false;
            if (!ok)
            {
                _taken = "refused: " + reason;
                Mod.Log("Vance throne: nothing taken from the throne: " + reason + ".");
                return;
            }
            List<string>? entries = null;
            try { entries = JsonConvert.DeserializeObject<List<string>>(data); }
            catch (Exception error) { Mod.Error("Vance throne: the host's items could not be read; they are lost from the pile: " + error.Message + " | " + data); }
            if (entries != null) Receive(entries, reason);
        });
    }

#if DEBUG
    /// <summary>The note alone, through the same path as a take from the throne.</summary>
    internal static string DebugGiveNote()
    {
        Receive(new List<string> { Note }, "console");
        return _taken;
    }
#endif

    /// <summary>One throne entry as an item: cash as a cash item, the note marker as the King's note, the rest from its
    /// saved data. Null (logged) when it cannot be made; the caller keeps the entry.</summary>
    internal static Il2CppScheduleOne.ItemFramework.ItemInstance? Make(string entry)
    {
        if (entry.StartsWith(Cash, StringComparison.Ordinal))
        {
            if (!float.TryParse(entry.Substring(Cash.Length), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float amount))
            {
                Mod.Error("Vance throne: a cash entry could not be read, it stays on the throne: " + entry);
                return null;
            }
            var definition = Il2CppScheduleOne.Registry.GetItem("cash");
            var cash = definition != null ? definition.GetDefaultInstance(1)?.TryCast<Il2CppScheduleOne.ItemFramework.CashInstance>() : null;
            if (cash == null)
            {
                Mod.Error("Vance throne: the game's cash item is not there; $" + amount + " stays on the throne.");
                return null;
            }
            cash.SetBalance(amount, false);
            return cash;
        }
        Il2CppScheduleOne.ItemFramework.ItemInstance? instance;
        if (entry == Note)
        {
            var note = Il2CppScheduleOne.Registry.GetItem(VanceQuestItems.KingNote);
            instance = note != null ? note.GetDefaultInstance(1) : null;
        }
        else
        {
            try { instance = Il2CppScheduleOne.Persistence.ItemDeserializer.LoadItem(entry); }
            catch (Exception error)
            {
                Mod.Error("Vance throne: an item from the throne could not be read, it stays on the throne: " + error.Message + " | " + entry);
                return null;
            }
        }
        if (instance == null)
        {
            Mod.Error("Vance throne: an item from the throne did not load (see the game's log line above), it stays on the throne: " + entry);
            return null;
        }
        if (instance.Definition == null)
        {
            // A definition unloaded under the item: the inventory would refuse it and the thing would be gone.
            Mod.Error("Vance throne: " + (entry == Note ? "the King's note" : "an item") + " from the throne has no live item definition; it stays on the throne.");
            return null;
        }
        return instance;
    }

    /// <summary>An item as a throne entry, the reverse of Make. Null (logged) when it cannot be written.</summary>
    internal static string? Entry(Il2CppScheduleOne.ItemFramework.ItemInstance item)
    {
        var cash = item.TryCast<Il2CppScheduleOne.ItemFramework.CashInstance>();
        if (cash != null) return cash.Balance > 0f ? Cash + cash.Balance.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : null;
        if (item.ID == VanceQuestItems.KingNote) return Note;
        try { return item.GetItemData().GetJson(false); }
        catch (Exception error)
        {
            Mod.Error("Vance throne: " + item.ID + " could not be written and is lost from the bag: " + error.Message);
            return null;
        }
    }

    /// <summary>Puts throne entries straight into the pockets; what does not fit goes back on the throne.</summary>
    internal static void Receive(List<string> entries, string reason)
    {
        var inventory = PlayerSingleton<PlayerInventory>.InstanceExists ? PlayerSingleton<PlayerInventory>.Instance : null;
        var back = new List<string>();
        var ids = new List<string>();
        int items = 0;
        float cash = 0f;
        foreach (var entry in entries)
        {
            if (inventory == null)
            {
                back.Add(entry);
                continue;
            }
            if (entry.StartsWith(Cash, StringComparison.Ordinal))
            {
                if (float.TryParse(entry.Substring(Cash.Length), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float amount)
                    && Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.Money.MoneyManager>.InstanceExists)
                {
                    Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.Money.MoneyManager>.Instance.ChangeCashBalance(amount, true, true);
                    cash += amount;
                }
                else back.Add(entry);
                continue;
            }
            // Whatever cannot be made into an item stays on the throne, logged, rather than vanishing.
            var instance = Make(entry);
            if (instance == null || !inventory.CanItemFitInInventory(instance, instance.Quantity))
            {
                back.Add(entry);
                continue;
            }
            inventory.AddItemToInventory(instance);
            ids.Add(instance.ID + "x" + instance.Quantity);
            items++;
        }
        _taken = items + " item(s), cash " + cash.ToString("0.##") + ", " + back.Count + " put back (" + reason + ")";
        Mod.Log("Vance throne: taken back from the throne: " + _taken + " [" + string.Join(" ", ids) + "]; the pockets hold " + Pockets() + ".");
        if (back.Count == 0) return;
        VanceStory.RequestData("throne-stash", 1, JsonConvert.SerializeObject(back), (ok, answer, _) =>
        {
            if (ok) Mod.Log("Vance throne: " + back.Count + " thing(s) that did not fit lie on the throne again (" + answer + ").");
            else Mod.Error("Vance throne: " + back.Count + " thing(s) that did not fit could not go back on the throne (" + answer + "): " + string.Join(" | ", back));
        });
    }

    private static int MyPile => Mod.Engine.GetFact(KeyPile(VanceStory.LocalPlayer)).Value;

    /// <summary>The prompt on the throne: the owner of a pile takes it before anyone sits.</summary>
    internal static bool HasMine => MyPile > 0;

    internal static bool CanTake(out string message)
    {
        message = Text.T(TakeThings);
        if (EmptySlots() > 0) return true;
        message = Text.T(PocketsFull);
        return false;
    }

    private static int AllPiles() => Mod.Engine.FactsStartingWith(KeyPilePrefix).Sum(f => Math.Max(0, f.Value));

    // ---------------------------------------------------------------------------------------------------------------
    // The cathedral (pocket world)
    // ---------------------------------------------------------------------------------------------------------------

    // The nave is the sewer's round room at twice its size round the origin, with a mouth on both sides (x). A ring of the
    // sewer's own tunnels, also doubled, leads from the one mouth to the other: its centre line runs along x and z = 70 and
    // x = 30 on both sides, with a quarter circle at each corner.
    private const float NaveRadius = 12f, NaveHeight = 12f, Mouth = 16f, RingX = 30f, RingZ = 70f, Bend = 10f;
    private const float PipeHalf = 4f, PipeHeight = 6.5f, CurbInner = 2.9f, CurbHeight = .5f;
    private const string TunnelStraight = "Sewer/Tunnels/B Tunnel Straight (1)/B tunnels/Straight";
    private const string TunnelBend = "Sewer/Tunnels/B Tunnel Bend (1)/B tunnels/Bend";
    private const string RoundRoom = "Sewer/Round Room/Round room/Main";

    // The ring's centre line in short pieces; Centre is the middle of the circle a piece belongs to, null on the straights.
    private static List<(Vector3 A, Vector3 B, Vector3? Centre)> Ring()
    {
        var ring = new List<(Vector3, Vector3, Vector3?)>();
        const int steps = 8;
        foreach (int side in new[] { -1, 1 })
        {
            Vector3 P(float x, float z) => new(side * x, 0f, z);
            void Arc(float centreZ, bool far)
            {
                var centre = P(RingX - Bend, centreZ);
                Vector3 On(int k)
                {
                    float a = k * Mathf.PI / 2f / steps;
                    return far ? P(RingX - Bend + Bend * Mathf.Cos(a), centreZ + Bend * Mathf.Sin(a)) : P(RingX - Bend + Bend * Mathf.Sin(a), centreZ - Bend * Mathf.Cos(a));
                }
                for (int k = 0; k < steps; k++) ring.Add((On(k), On(k + 1), centre));
            }
            ring.Add((P(Mouth, 0f), P(RingX - Bend, 0f), null));
            Arc(Bend, far: false);
            ring.Add((P(RingX, Bend), P(RingX, RingZ - Bend), null));
            Arc(RingZ - Bend, far: true);
            ring.Add((P(RingX - Bend, RingZ), P(0f, RingZ), null));
        }
        return ring;
    }

    internal static (Vector3 At, float Yaw) Build(Transform root, System.Random rng)
    {
        _root = root;
        VanceTripKit.Play("cave_ambience_02_loop", root, null, .8f, true);
        _heart = null;
        _stage = Stage.Intro;
        _stageAt = Time.time;
        _chaseTime = 0f;
        _midSaid = _introSaid = _caught = false;
        Trail.Clear();
        _trailIndex = 0;

        var sludge = VanceTripKit.GameMat("A tunnels walkway", () => VanceTripKit.Mat("throne-floor", Color.white, .65f, VanceTripKit.Cached("throne-floor", () => VanceTripKit.Speckle("throne-floor", new Color(.2f, .19f, .13f), new Color(.09f, .1f, .06f), .14f, 401)), new Vector2(2f, 2f)));
        var pipeWall = VanceTripKit.GameMat("B tunnels walls", () => VanceTripKit.Mat("throne-pipe", Color.white, .35f, VanceTripKit.Cached("throne-pipe", () => VanceTripKit.Speckle("throne-pipe", new Color(.3f, .27f, .21f), new Color(.2f, .14f, .09f), .08f, 403)), new Vector2(2f, 1f)));
        var naveWall = VanceTripKit.GameMat("C tunnels walls", () => VanceTripKit.Mat("throne-nave", Color.white, .2f, VanceTripKit.Cached("throne-nave", () => VanceTripKit.Wallpaper("throne-nave", new Color(.24f, .2f, .15f), new Color(.17f, .17f, .12f), 409)), new Vector2(3f, 3f)));
        var ring = Ring();
        int tunnels = Tunnels(root);
        bool nave = VanceTripPieces.Take(VanceTripPieces.Frame(root, "Nave", new Vector3(40f, -9.25f, 36f), Vector3.zero, 0f, 2f), RoundRoom) != null;
        int walls = Shell(root, ring, tunnels == TunnelPieces, nave, sludge, pipeWall, naveWall);

        DressPipes(root, ring);
        DressNave(root, rng);
        int trash = Trash(root, rng, ring);
        BuildKing(root);
        VanceTrips.Animate(Step);
        var spawn = new Vector3(0f, 0f, 5.5f);
        Trail.Add(spawn);
        _state = "built: " + (nave ? "round room" : "box nave") + ", " + tunnels + " of " + TunnelPieces + " tunnels, " + walls + " walls, " + trash + " pieces of trash, King " + (_kingStandIn ? "stand-in" : "baked");
        Mod.Log("Vance throne: the trash cathedral is " + _state + ".");
        return (spawn, 180f);
    }

    private const int TunnelPieces = 14;

    // The ring from the game's tunnel pieces, stretched along their run where a straight is longer or shorter than one piece.
    private static int Tunnels(Transform root)
    {
        int placed = 0;
        void Straight(Vector3 centre, float yaw, float length)
        {
            // One piece is 10 m long.
            var frame = VanceTripPieces.Frame(root, "Tunnel", new Vector3(27f, -9.25f, 56f), centre, yaw, new Vector3(2f, 2f, length / 10f));
            if (VanceTripPieces.Take(frame, TunnelStraight) != null) placed++;
        }
        void Corner(Vector3 corner, float yaw)
        {
            if (VanceTripPieces.Take(VanceTripPieces.Frame(root, "Bend", new Vector3(27f, -9.25f, 66f), corner, yaw, 2f), TunnelBend) != null) placed++;
        }
        foreach (int side in new[] { -1, 1 })
        {
            Straight(new Vector3(side * (Mouth + RingX - Bend) / 2f, 0f, 0f), 90f, RingX - Bend - Mouth);
            const int parts = 3;
            float part = (RingZ - 2f * Bend) / parts;
            for (int k = 0; k < parts; k++) Straight(new Vector3(side * RingX, 0f, Bend + part * (k + .5f)), 0f, part);
            Straight(new Vector3(side * (RingX - Bend) / 2f, 0f, RingZ), 90f, RingX - Bend);
        }
        Corner(new Vector3(-RingX, 0f, RingZ), 0f);
        Corner(new Vector3(RingX, 0f, RingZ), 90f);
        Corner(new Vector3(RingX, 0f, 0f), 180f);
        Corner(new Vector3(-RingX, 0f, 0f), 270f);
        return placed;
    }

    // What stops the player, the King's eyes and the thrown light: walls and curbs along the ring and round the nave. They
    // are invisible under the game's pieces and stand for themselves where those are missing.
    private static int Shell(Transform root, List<(Vector3 A, Vector3 B, Vector3? Centre)> ring, bool tunnels, bool nave, Material sludge, Material pipeWall, Material naveWall)
    {
        int count = 0;
        void Solid(string name, Vector3 at, Vector3 size, float yaw, bool hidden, Material material)
        {
            if (hidden) VanceTripKit.Blocker(root, name, at, size, yaw);
            else VanceTripKit.Box(root, name, at, size, material, true, Quaternion.Euler(0f, yaw, 0f));
            count++;
        }
        const float thick = .4f;
        VanceTripKit.Blocker(root, "Ground", new Vector3(0f, -.25f, 29f), new Vector3(76f, .5f, 96f));
        foreach (var (a, b, centre) in ring)
        {
            var middle = (a + b) / 2f;
            var along = (b - a).normalized;
            var across = Vector3.Cross(Vector3.up, along);
            float yaw = Quaternion.LookRotation(along).eulerAngles.y, length = (b - a).magnitude;
            foreach (int side in new[] { -1, 1 })
            {
                // In a bend the inner wall is shorter than the centre line, the outer one longer.
                float Long(float offset) => centre is { } c ? length * (Vector3.Dot(across * side, c - middle) > 0f ? 1f - offset / Bend : 1f + offset / Bend) + .1f : length;
                Solid("Wall", middle + across * side * (PipeHalf + thick / 2f) + Vector3.up * PipeHeight / 2f, new Vector3(thick, PipeHeight, Long(PipeHalf + thick)), yaw, tunnels, pipeWall);
                Solid("Curb", middle + across * side * (CurbInner + PipeHalf) / 2f + Vector3.up * CurbHeight / 2f, new Vector3(PipeHalf - CurbInner, CurbHeight, Long(PipeHalf)), yaw, tunnels, pipeWall);
            }
            if (tunnels) continue;
            VanceTripKit.Box(root, "Floor", middle + Vector3.down * .14f, new Vector3(PipeHalf * 2f, .3f, length * 1.45f), sludge, false, Quaternion.Euler(0f, yaw, 0f));
            VanceTripKit.Box(root, "Ceiling", middle + Vector3.up * (PipeHeight + .15f), new Vector3(PipeHalf * 2f + .8f, .3f, length * 1.45f), pipeWall, false, Quaternion.Euler(0f, yaw, 0f));
        }

        // The round room has a deep basin in its middle: the nave gets a floor over it, a step into both mouths included.
        VanceTripKit.Box(root, "NaveFloor", new Vector3(0f, -.15f, 0f), new Vector3(23f, .3f, 24.4f), sludge, false);
        const int steps = 12;
        float gap = Mathf.Asin(PipeHalf / NaveRadius), arc = (Mathf.PI - 2f * gap) / steps;
        foreach (int side in new[] { -1, 1 })
        {
            VanceTripKit.Box(root, "MouthFloor", new Vector3(side * 13.75f, -.17f, 0f), new Vector3(4.5f, .3f, PipeHalf * 2f), sludge, false);
            for (int k = 0; k < steps; k++)
            {
                float angle = gap + arc * (k + .5f);
                var outward = new Vector3(Mathf.Cos(angle), 0f, side * Mathf.Sin(angle));
                Solid("NaveWall", outward * (NaveRadius + thick / 2f) + Vector3.up * NaveHeight / 2f, new Vector3(2f * NaveRadius * Mathf.Tan(arc / 2f) + .2f, NaveHeight, thick), Quaternion.LookRotation(outward).eulerAngles.y, nave, naveWall);
            }
            foreach (int half in new[] { -1, 1 })
                Solid("MouthWall", new Vector3(side * 13.7f, NaveHeight / 2f, half * (PipeHalf + thick / 2f)), new Vector3(4.8f, NaveHeight, thick), 0f, nave, naveWall);
        }
        if (!nave) VanceTripKit.Box(root, "NaveCeiling", new Vector3(0f, NaveHeight + .15f, 0f), new Vector3(Mouth * 2f, .3f, 25f), naveWall, false);
        return count;
    }

    // The ring's light: a sick green tube under the vault every ten metres.
    private static void DressPipes(Transform root, List<(Vector3 A, Vector3 B, Vector3? Centre)> ring)
    {
        float next = 3f;
        foreach (var (a, b, _) in ring)
        {
            float length = (b - a).magnitude;
            var along = (b - a) / length;
            for (; next < length; next += 10f)
                VanceTripPieces.Tube(root, a + along * next + Vector3.up * (PipeHeight - .05f), Quaternion.LookRotation(along).eulerAngles.y, 2.2f, new Color(.68f, .88f, .58f), 12f, 3.2f).renderMode = LightRenderMode.ForcePixel;
            next -= length;
        }
    }

    // The nave: the King's throne against the south wall, pews facing it, candles, tall glowing windows of trash glass and
    // his name over the throne.
    private const float PewScale = 1.6f;

    private static void DressNave(Transform root, System.Random rng)
    {
        var throneAt = new Vector3(0f, 0f, -8.6f);
        var source = GameObject.Find("Sewer Office Contents Container/GarbageThrone_Built(Clone)");
        GameObject? throne = source != null ? VanceTripKit.CopyVisual(source, root, "KingThrone", colliders: false) : null;
        if (throne != null)
        {
            // Unturned, the seat faces north (+z) down the nave; made fit for a giant.
            throne.transform.localPosition = throneAt;
            throne.transform.localRotation = Quaternion.identity;
            throne.transform.localScale = Vector3.one * 3.2f;
        }
        else
        {
            Mod.Log("Vance throne: the real throne is not loaded; the cathedral's throne is a heap of boxes.");
            var heap = VanceTripKit.Mat("throne-heap", new Color(.25f, .21f, .14f), .2f);
            VanceTripKit.Box(root, "ThroneSeat", throneAt + new Vector3(0f, 1.1f, 0f), new Vector3(3f, 2.2f, 2.4f), heap, false);
            VanceTripKit.Box(root, "ThroneBack", throneAt + new Vector3(0f, 3.4f, -1f), new Vector3(3.2f, 4.6f, .6f), heap, false, Quaternion.Euler(-6f, 0f, 0f));
        }
        var gold = new Color(1f, .8f, .35f);
        var word = VanceTripKit.Words(root, "KingWord", new Vector3(0f, 9.4f, -10.4f), Vector3.forward, Text.T(KingWord), 9f, gold, 12f);
        word.fontStyle = Il2CppTMPro.FontStyles.Bold;
        VanceTripKit.Lamp(root, "ThroneLight", throneAt + new Vector3(0f, 6f, 3f), new Color(1f, .8f, .52f), 15f, 5f);
        for (int k = 0; k < 6; k++)
        {
            float x = -3.6f + k * 1.45f;
            VanceTripKit.Model("23_candles", root, throneAt + new Vector3(x, 0f, 2.6f + (k % 2) * .4f), Quaternion.Euler(0f, k * 47f, 0f), 2f);
        }
        foreach (int side in new[] { -1, 1 })
        for (int row = 0; row < 3; row++)
        {
            var at = new Vector3(side * 5.2f, 0f, -2.4f + row * 2.8f);
            var pew = VanceTripKit.Model("26_chapel", root, at, Quaternion.identity, PewScale, "pew");
            if (pew != null) pew.transform.localPosition -= VanceTripChurch.PartOffset(pew, "pew") * PewScale;
            else VanceTripKit.Box(root, "Pew", at + new Vector3(0f, .25f, 0f), new Vector3(2.6f, .5f, .5f), VanceTripKit.Mat("pew-standin", new Color(.3f, .2f, .12f), .3f), false);
        }
        // Windows of trash glass high on the wall across from the throne: a tooth, a crown, a bottle.
        var tints = new[] { new Color(.78f, .4f, .1f), new Color(.16f, .5f, .2f), new Color(.62f, .12f, .08f) };
        var seconds = new[] { new Color(.2f, .42f, .16f), new Color(.72f, .5f, .12f), new Color(.7f, .42f, .12f) };
        var signs = new[] { new Color(.9f, .84f, .66f), new Color(.95f, .72f, .2f), new Color(.35f, .75f, .4f) };
        for (int k = 0; k < 3; k++)
        {
            var glass = VanceTripKit.Glow("throne-glass-" + k, Color.white, 1.1f, VanceTripKit.Cached("throne-glass-" + k, () => VanceTripKit.StainedGlass("throne-glass-" + k, tints[k], seconds[k], signs[k], k, 420 + k)));
            float angle = (90f - (k - 1) * 32f) * Mathf.Deg2Rad;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            VanceTripKit.Panel(root, "Window", outward * (NaveRadius - .35f) + Vector3.up * 6.8f, -outward, new Vector2(2.4f, 6.5f), glass);
        }
        VanceTripKit.Lamp(root, "NaveLight", new Vector3(0f, 9f, 2f), new Color(.75f, .82f, .62f), 26f, 5f);
        VanceTripKit.Lamp(root, "NaveLightE", new Vector3(9f, 5f, 0f), new Color(.95f, .76f, .5f), 14f, 4f);
        VanceTripKit.Lamp(root, "NaveLightW", new Vector3(-9f, 5f, 0f), new Color(.95f, .76f, .5f), 14f, 4f);
    }

    // The trash: copies of the game's own litter and bags, small along the pipes, giant in the nave, heaped into pillars
    // by the walls. Without the trash manager the heaps are boxes.
    private static int Trash(Transform root, System.Random rng, List<(Vector3 A, Vector3 B, Vector3? Centre)> ring)
    {
        var sources = new List<GameObject>();
        GameObject? bag = null;
        if (Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.Trash.TrashManager>.InstanceExists)
        {
            var manager = Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.Trash.TrashManager>.Instance;
            if (manager.TrashPrefabs != null)
                foreach (var item in manager.TrashPrefabs)
                    if (item != null) sources.Add(item.gameObject);
            if (manager.TrashBagPrefab != null) bag = manager.TrashBagPrefab.gameObject;
        }
        if (sources.Count == 0) Mod.Warn("Vance throne: the game's trash prefabs were not found; the cathedral is dressed with boxes only.");
        var heapMat = VanceTripKit.Mat("throne-heap", new Color(.25f, .21f, .14f), .2f);
        var templates = new Dictionary<int, GameObject?>();
        var holder = new GameObject("Trash").transform;
        holder.SetParent(root, false);
        // One copy per source kept inactive; the scatter instantiates it.
        GameObject? Copy(int index)
        {
            if (templates.TryGetValue(index, out var t)) return t;
            var src = index < 0 ? bag : sources[index];
            t = src != null ? VanceTripKit.CopyVisual(src, holder, "Template", colliders: false) : null;
            if (t != null)
            {
                // The copy is made in the prefab's own space: a prefab scaled at its root needs that scale again.
                t.transform.localScale = src!.transform.localScale;
                t.SetActive(false);
            }
            templates[index] = t;
            return t;
        }
        int placed = 0;
        // Puts one piece down and tells how high it reaches over at.
        float Put(Vector3 at, float scale, bool useBag)
        {
            var template = useBag ? Copy(-1) : sources.Count > 0 ? Copy(rng.Next(sources.Count)) : null;
            if (template == null)
            {
                VanceTripKit.Box(holder, "Heap", at + Vector3.up * .25f * scale, new Vector3(.6f, .5f, .5f) * scale, heapMat, false, Quaternion.Euler(0f, rng.Next(360), rng.Next(-15, 15)));
                placed++;
                return .5f * scale;
            }
            var copy = Object.Instantiate(template, holder);
            copy.name = useBag ? "Bag" : "Litter";
            copy.transform.localPosition = at;
            copy.transform.localScale = template.transform.localScale * scale;
            copy.SetActive(true);
            // Only quarter turns away from upright: the bounds of a piece at a slant are bigger than the piece, and it would
            // float by the difference. Tall litter like bottles lies on its side half of the time.
            copy.transform.localRotation = Quaternion.identity;
            bool tall = Extent() is { } upright && upright.size.y > 1.3f * Mathf.Max(upright.size.x, upright.size.z);
            copy.transform.localRotation = Quaternion.Euler(0f, rng.Next(360), 0f) * (tall && rng.Next(2) == 0 ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity);
            placed++;
            // Many litter pivots sit in the middle of the item: its lowest point goes onto the floor.
            if (Extent() is not { } lies) return 0f;
            copy.transform.position += Vector3.up * (holder.position.y + at.y - lies.min.y - .01f * scale);
            return lies.size.y;

            Bounds? Extent()
            {
                Bounds? all = null;
                foreach (var r in copy.GetComponentsInChildren<MeshRenderer>(false))
                {
                    var b = r.bounds;
                    if (all is { } so) b.Encapsulate(so);
                    all = b;
                }
                return all;
            }
        }
        // Along the pipe ring: litter in the trench by the curbs.
        float total = ring.Sum(r => (r.B - r.A).magnitude);
        for (int k = 0; k < 90; k++)
        {
            float s = (float)rng.NextDouble() * total;
            foreach (var (a, b, _) in ring)
            {
                float length = (b - a).magnitude;
                if (s > length)
                {
                    s -= length;
                    continue;
                }
                var along = (b - a) / length;
                float off = (rng.Next(2) == 0 ? -1f : 1f) * (1.6f + (float)rng.NextDouble() * .9f);
                Put(a + along * s + Vector3.Cross(Vector3.up, along) * off, 1f + (float)rng.NextDouble(), rng.Next(4) == 0);
                break;
            }
        }
        // The nave: giant litter along the wall, away from the throne and the mouths, and four pillars of bags.
        for (int k = 0; k < 18; k++)
        {
            float angle = (30f + (float)rng.NextDouble() * 120f) * Mathf.Deg2Rad, r = 9.4f + (float)rng.NextDouble();
            var at = new Vector3(Mathf.Cos(angle) * r, 0f, Mathf.Sin(angle) * r);
            if (Mathf.Abs(at.x) > 4.5f && rng.Next(2) == 0) at.z = -at.z;
            Put(at, 2f + (float)rng.NextDouble() * 2f, false);
        }
        foreach (var corner in new[] { new Vector3(-7.4f, 0f, -6.8f), new Vector3(7.4f, 0f, -6.8f), new Vector3(-7.4f, 0f, 6.8f), new Vector3(7.4f, 0f, 6.8f) })
        {
            // Each bag sinks a little into the one below.
            float height = 0f;
            for (int level = 0; level < 6; level++) height += Put(corner + Vector3.up * height, 3.2f, true) * .82f;
        }
        return placed;
    }

    private static void BuildKing(Transform root)
    {
        var king = VanceTripFigures.Find<Il2CppScheduleOne.NPCs.CharacterClasses.SewerKing>();
        // Beside his throne, so the player sees both when the trip begins.
        var start = new Vector3(-2.5f, 0f, -4.4f);
        var figure = VanceTripFigures.Standing(king?.Avatar, root, start, 0f, "King", KingScale);
        _kingStandIn = figure == null;
        if (figure == null)
        {
            figure = VanceTripFigures.Robed(null, root, start, 0f, "King", sitting: false, scale: KingScale * 1.1f);
            Mod.Log("Vance throne: the Sewer King is not in the scene; a giant robed figure chases instead.");
        }
        _king = figure.transform;
        _kingYaw = 0f;
        VanceTripKit.Lamp(_king, "KingGlow", new Vector3(0f, 2.2f, .8f), new Color(.9f, .55f, .3f), 6f, .9f);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The chase (every frame while the world is open)
    // ---------------------------------------------------------------------------------------------------------------

    private static void Step()
    {
        if (_root == null || _king == null || !PlayerSingleton<PlayerMovement>.InstanceExists) return;
        float dt = Time.deltaTime;
        var player = _root.InverseTransformPoint(PlayerSingleton<PlayerMovement>.Instance.transform.position) + Vector3.down;
        player.y = 0f;
        if (Trail.Count == 0 || (player - Trail[Trail.Count - 1]).sqrMagnitude > .36f)
        {
            Trail.Add(player);
            if (Trail.Count > 2000)
            {
                Trail.RemoveRange(0, 500);
                _trailIndex = Math.Max(0, _trailIndex - 500);
            }
        }
        float age = Time.time - _stageAt;
        var kingAt = _king.localPosition;
        switch (_stage)
        {
            case Stage.Intro:
                Face(player - kingAt, dt);
                if (age > .6f && !_introSaid)
                {
                    _introSaid = true;
                    VanceTripUi.Say(Text.T(SpeakerKing), Text.T(LineIntro), 2.6f);
                }
                if (age >= IntroSeconds && !Hold)
                {
                    _stage = Stage.Chase;
                    if (_root != null) _heart = VanceTripKit.Play("heartbeat-02-225103", _root, null, .45f, true);
                    _stageAt = Time.time;
                    Mod.Log("Vance throne: the King gets up and gives chase.");
                }
                break;
            case Stage.Chase:
            {
                _chaseTime += dt;
                float speed = Mathf.Min(6.4f, 4.4f + .018f * _chaseTime);
                Vector3 target;
                if (Sees(kingAt, player))
                {
                    target = player;
                    _trailIndex = Trail.Count - 1;
                }
                else
                {
                    while (_trailIndex < Trail.Count - 1 && (Trail[_trailIndex] - kingAt).sqrMagnitude < .8f) _trailIndex++;
                    target = Trail[Mathf.Clamp(_trailIndex, 0, Trail.Count - 1)];
                }
                var to = target - kingAt;
                to.y = 0f;
                float step = Mathf.Min(speed * dt, to.magnitude);
                if (to.sqrMagnitude > .0001f)
                {
                    kingAt += to.normalized * step;
                    Face(to, dt);
                }
                Walk(kingAt, speed, dt);
                VanceJuiceMoments.Hunted(_king.position, _heart);
                var flat = player - kingAt;
                flat.y = 0f;
                if (flat.magnitude < CatchDistance) End(caught: true);
                else if (_chaseTime >= ChaseSeconds) End(caught: false);
                else if (!_midSaid && _chaseTime >= MidAt)
                {
                    _midSaid = true;
                    VanceTripUi.Say(Text.T(SpeakerKing), Text.T(LineMid), 2.8f);
                }
                break;
            }
            case Stage.Ending:
                Face(player - kingAt, dt);
                if (age > 1.6f)
                {
                    _stage = Stage.Off;
                    VanceTrips.Finish(_caught ? "the King caught the player" : "the chase ran out of time");
                }
                break;
        }
    }

    private static bool Sees(Vector3 king, Vector3 player)
    {
        if (_root == null) return false;
        var from = _root.TransformPoint(king + Vector3.up * 3.2f);
        var to = _root.TransformPoint(player + Vector3.up * 1.5f);
        var dir = to - from;
        float d = dir.magnitude;
        if (d < 1f) return true;
        // Short of the player, so the player's own collider does not count as a wall.
        return !Physics.Raycast(from, dir / d, d - .8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    private static void Face(Vector3 direction, float dt)
    {
        if (_king == null) return;
        direction.y = 0f;
        if (direction.sqrMagnitude < .01f) return;
        float want = Quaternion.LookRotation(direction).eulerAngles.y;
        _kingYaw = Mathf.MoveTowardsAngle(_kingYaw, want, 260f * dt);
        _king.localRotation = Quaternion.Euler(_stage == Stage.Chase ? 7f : 0f, _kingYaw, 0f);
    }

    // A heavy walk: the body bobs and sways with each stride and every foot lands with a thud.
    private static void Walk(Vector3 at, float speed, float dt)
    {
        if (_king == null) return;
        float before = Mathf.Sin(_stepPhase);
        _stepPhase += dt * speed * 1.15f;
        float now = Mathf.Sin(_stepPhase);
        _king.localPosition = new Vector3(at.x, Mathf.Abs(now) * .28f, at.z);
        _king.localRotation = Quaternion.Euler(7f, _kingYaw, now * 4f);
        if (Math.Sign(before) != Math.Sign(now))
        {
            VanceTripKit.Play("stomp", _king, Vector3.zero, 1f, false);
            VanceJuiceMoments.Footfall(_king.position);
        }
    }

    // The player's own heart, beating while the King is after them.
    private static AudioSource? _heart;

    private static void End(bool caught)
    {
        if (_stage != Stage.Chase) return;
        _stage = Stage.Ending;
        _stageAt = Time.time;
        _caught = caught;
        if (_heart != null) Object.Destroy(_heart.gameObject);
        _state =(caught ? "caught" : "ran out of time") + " after " + _chaseTime.ToString("0") + " s";
        VanceTripUi.ClearLines();
        VanceTripUi.Say(Text.T(SpeakerKing), Text.T(caught ? LineCaught : LineTimeout), 3.4f);
        if (caught)
        {
            VanceQuestUi.Whisper();
            VanceJuiceMoments.Caught();
        }
        else VanceJuiceMoments.HuntOver();
        Mod.Log("Vance throne: the chase ends: " + _state + ".");
    }

    /// <summary>Debug: ends the chase now, caught or by the clock.</summary>
    internal static bool ForceEnd(bool caught)
    {
        if (_stage == Stage.Intro) { _stage = Stage.Chase; _stageAt = Time.time; }
        if (_stage != Stage.Chase) return false;
        End(caught);
        return true;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Waking in the skip bin
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Where the player stands after climbing out of the bin, and the point inside it they lie at.</summary>
    internal static (Vector3 Stand, float Yaw, Vector3 Inside) Bin()
    {
        var bin = GameObject.Find(BinPath);
        if (bin == null)
        {
            Mod.Warn("Vance throne: the skip bin behind Hyland Medical is not in the scene; the dumped position is used.");
            return (BinStandGuess, 180f, BinInsideGuess);
        }
        var bounds = new Bounds(bin.transform.position, Vector3.zero);
        bool any = false;
        foreach (var r in bin.GetComponentsInChildren<Renderer>(false))
        {
            if (r == null) continue;
            if (!any) bounds = r.bounds;
            else bounds.Encapsulate(r.bounds);
            any = true;
        }
        if (!any) return (BinStandGuess, 180f, BinInsideGuess);
        var inside = new Vector3(bounds.center.x, BinInsideGuess.y, bounds.center.z);
        var stand = new Vector3(bounds.center.x, BinStandGuess.y, bounds.max.z + 1.1f);
        Mod.Log("Vance throne: the skip bin '" + BinPath + "' spans " + bounds.min.ToString("F2") + " to " + bounds.max.ToString("F2") + "; the player wakes inside at " + inside.ToString("F2") + " and climbs out to " + stand.ToString("F2") + ".");
        return (stand, 180f, inside);
    }

    /// <summary>The wake scene: lying in the bin looking up at the sky, then the camera climbs out to the player's head.</summary>
    internal static void BinScene(Vector3 inside)
    {
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || !PlayerSingleton<PlayerMovement>.InstanceExists)
        {
            Mod.Warn("Vance throne: no bin scene, the player camera or movement is missing.");
            return;
        }
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        PlayerSingleton<PlayerMovement>.Instance.CanMove = false;
        camera.AddActiveUIElement(BinBlock);
        _binBlocked = true;
        // Lying on the back with the head to the west: the view goes up, the top of the screen towards the head.
        _binEye = inside + Vector3.up * .42f;
        _binLook = Quaternion.LookRotation(new Vector3(.3f, 1f, 0f).normalized, Vector3.left);
        camera.OverrideTransform(_binEye, _binLook, 0f);
        _binAt = Time.unscaledTime;
        _binRetakes = 0;
        Mod.Log("Vance throne: the player wakes lying in the skip bin, the pockets " + _pockets + ".");
    }

    private static void BinTick()
    {
        if (_binAt < 0f) return;
        float age = Time.unscaledTime - _binAt;
        // The wake's eyes-open runs on after the black and the game can put the camera back on the player meanwhile;
        // while the player still lies in the bin, the view is put back (a few times at most, each logged).
        if (_binBlocked && age > .3f && age < 4.2f && _binRetakes < 3 && PlayerSingleton<PlayerCamera>.InstanceExists
            && Vector3.Distance(PlayerSingleton<PlayerCamera>.Instance.transform.position, _binEye) > .25f)
        {
            _binRetakes++;
            PlayerSingleton<PlayerCamera>.Instance.OverrideTransform(_binEye, _binLook, 0f);
            Mod.Log("Vance throne: the view in the skip bin was taken back by the game; lying again (" + _binRetakes + ").");
        }
        if (age > 4.2f && _binBlocked)
        {
            if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.StopTransformOverride(1.3f);
            _binBlocked = false;
            Mod.Log("Vance throne: the player climbs out of the skip bin.");
        }
        if (age > 5.7f) ReleaseBin("done");
    }

    private static void ReleaseBin(string why)
    {
        if (_binAt < 0f) return;
        if (_binBlocked && PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.StopTransformOverride(0f);
        _binBlocked = false;
        _binAt = -1f;
        if (PlayerSingleton<PlayerMovement>.InstanceExists) PlayerSingleton<PlayerMovement>.Instance.CanMove = true;
        else Mod.Warn("Vance throne: the player's movement could not be given back after the bin, it is gone.");
        if (PlayerSingleton<PlayerCamera>.InstanceExists) PlayerSingleton<PlayerCamera>.Instance.RemoveActiveUIElement(BinBlock);
        Mod.Log("Vance throne: the player is up after the bin (" + why + ").");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Every frame (outside the world): the pile on the throne, the note in the hand, the bin scene
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Tick()
    {
        BinTick();
        PollNote();
        if (Time.unscaledTime < _nextSlow) return;
        _nextSlow = Time.unscaledTime + 2f;
        Reconcile();
        VanceThroneBags.Tick();
    }

    private static void PollNote()
    {
        if (VanceQuestUi.ReaderOpen || VanceQuestUi.ClosedThisFrame) return;
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return;
        if (PlayerSingleton<PlayerInventory>.Instance.equippedSlot?.ItemInstance?.ID != VanceQuestItems.KingNote) return;
        if (!GameInput.GetButtonDown(GameInput.ButtonCode.PrimaryClick) || GameInput.IsTyping) return;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || PlayerSingleton<PlayerCamera>.Instance.activeUIElements.Count > 0) return;
        ReadNote();
    }

    internal static void ReadNote() => VanceQuestUi.ShowReader(Text.T(NoteTitle), Text.T(NoteBody), handwritten: true);

    // ---------------------------------------------------------------------------------------------------------------
    // Misc
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Closed()
    {
        _root = null;
        _king = null;
        _stage = Stage.Off;
        Trail.Clear();
        VanceJuiceMoments.HuntOver();
        // The black of the blow goes while the screen is black anyway.
        VanceTripUi.Black(false, atOnce: true);
    }

    internal static void Reset()
    {
        if (_binAt >= 0f) Mod.Warn("Vance throne: the scene changed during the bin scene.");
        Closed();
        VanceThroneBags.Reset();
        _taking = _binBlocked = false;
        _binAt = -1f;
        _nextSlow = 0f;
    }

    /// <summary>What the local player carries now: the filled hotbar slots by item id and the cash.</summary>
    internal static string Pockets()
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return "no inventory";
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        var ids = new List<string>();
        var slots = inventory.hotbarSlots;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i]?.ItemInstance != null) ids.Add(slots[i].ItemInstance.ID + "x" + slots[i].Quantity);
        float cash = inventory.cashInstance != null ? inventory.cashInstance.Balance : 0f;
        return ids.Count + " slot(s) filled [" + string.Join(" ", ids) + "], cash " + cash.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static string Describe() =>
        "throne trip: pockets now " + Pockets() + ", " +(_stage != Stage.Off ? "stage " + _stage + ", chase " + _chaseTime.ToString("0") + " s, trail " + Trail.Count + "/" + _trailIndex + ", " : "") + "last " + _state
        + ", pockets " + _pockets + ", taken " + _taken + ", piles " + AllPiles() + " (mine " + MyPile + ")" + (NativeBus.IsHost ? ", saved " + string.Join(" ", VanceThroneSave.Counts().Select(c => c.PlayerId + ":" + c.Count)) : "")
        + ", " + VanceThroneBags.Describe() + (Wanted(out var why) ? ", the throne would take the player" : ", the throne would not take the player: " + why);
}
