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

    internal static readonly VanceTripWorld.Look Look = new() { Ambient = new Color(.2f, .21f, .16f), Fog = new Color(.012f, .014f, .008f) };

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
    private static GameObject? _pile;
    private static int _pileShown = -1;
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

    private static void Receive(List<string> entries, string reason)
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
                    back.Add(entry);
                    continue;
                }
            }
            if (instance == null)
            {
                Mod.Error("Vance throne: an item from the throne did not load (see the game's log line above), it stays on the throne: " + entry);
                back.Add(entry);
                continue;
            }
            if (instance.Definition == null)
            {
                // A definition unloaded under the item: the inventory would refuse it and the thing would be gone.
                Mod.Error("Vance throne: " + (entry == Note ? "the King's note" : "an item") + " from the throne has no live item definition; it stays on the throne.");
                back.Add(entry);
                continue;
            }
            if (!inventory.CanItemFitInInventory(instance, instance.Quantity))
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

    // The walkable rooms in the world's local space, x0, z0, x1, z1 and the ceiling height: the nave with the King's throne
    // and a ring of pipes round a solid core. The bounds sit on half metres, so the grid's cell centres are whole metres.
    private static readonly (float X0, float Z0, float X1, float Z1, float H)[] Rooms =
    {
        (-12.5f, -8.5f, 12.5f, 8.5f, 12f),
        (-33.5f, -3.5f, 33.5f, 3.5f, 7f),
        (26.5f, -3.5f, 33.5f, 73.5f, 7f),
        (-33.5f, 66.5f, 33.5f, 73.5f, 7f),
        (-33.5f, -3.5f, -26.5f, 73.5f, 7f),
    };

    private const float GridX0 = -36.5f, GridZ0 = -10.5f;
    private const int GridNX = 73, GridNZ = 87, Chunk = 8;

    internal static (Vector3 At, float Yaw) Build(Transform root, System.Random rng)
    {
        _root = root;
        _stage = Stage.Intro;
        _stageAt = Time.time;
        _chaseTime = 0f;
        _midSaid = _introSaid = _caught = false;
        Trail.Clear();
        _trailIndex = 0;

        var h = new float[GridNX, GridNZ];
        for (int i = 0; i < GridNX; i++)
        for (int j = 0; j < GridNZ; j++)
        {
            float cx = GridX0 + i + .5f, cz = GridZ0 + j + .5f;
            foreach (var r in Rooms)
                if (cx > r.X0 && cx < r.X1 && cz > r.Z0 && cz < r.Z1) h[i, j] = Math.Max(h[i, j], r.H);
        }
        var sludge = VanceTripKit.GameMat("A tunnels walkway", () => VanceTripKit.Mat("throne-floor", Color.white, .65f, VanceTripKit.Cached("throne-floor", () => VanceTripKit.Speckle("throne-floor", new Color(.2f, .19f, .13f), new Color(.09f, .1f, .06f), .14f, 401)), new Vector2(2f, 2f)));
        var pipeWall = VanceTripKit.GameMat("B tunnels walls", () => VanceTripKit.Mat("throne-pipe", Color.white, .35f, VanceTripKit.Cached("throne-pipe", () => VanceTripKit.Speckle("throne-pipe", new Color(.3f, .27f, .21f), new Color(.2f, .14f, .09f), .08f, 403)), new Vector2(2f, 1f)));
        var naveWall = VanceTripKit.GameMat("C tunnels walls", () => VanceTripKit.Mat("throne-nave", Color.white, .2f, VanceTripKit.Cached("throne-nave", () => VanceTripKit.Wallpaper("throne-nave", new Color(.24f, .2f, .15f), new Color(.17f, .17f, .12f), 409)), new Vector2(3f, 3f)));
        int floors = Rects(h, (a, b) => a > 0 && b > 0, (x0, z0, w, d, _) => VanceTripKit.Box(root, "Floor", new Vector3(x0 + w / 2f, -.15f, z0 + d / 2f), new Vector3(w, .3f, d), sludge));
        int ceilings = Rects(h, (a, b) => a > 0 && a == b, (x0, z0, w, d, height) => VanceTripKit.Box(root, "Ceiling", new Vector3(x0 + w / 2f, height + .15f, z0 + d / 2f), new Vector3(w, .3f, d), height > 8f ? naveWall : pipeWall));
        int walls = Walls(root, h, pipeWall, naveWall);

        DressPipes(root, rng);
        DressNave(root, rng);
        int trash = Trash(root, rng);
        BuildKing(root);
        VanceTrips.Animate(Step);
        var spawn = new Vector3(0f, 0f, 5.5f);
        Trail.Add(spawn);
        _state = "built: " + floors + " floors, " + ceilings + " ceilings, " + walls + " walls, " + trash + " pieces of trash, King " + (_kingStandIn ? "stand-in" : "baked");
        Mod.Log("Vance throne: the trash cathedral is " + _state + ".");
        return (spawn, 180f);
    }

    // Greedy rectangles over the grid, at most Chunk cells a side (so no box gets more lights than URP gives one object).
    // same(a, b) says whether cell b joins a rectangle started on a cell of value a.
    private static int Rects(float[,] h, Func<float, float, bool> same, Action<float, float, float, float, float> make)
    {
        var used = new bool[GridNX, GridNZ];
        int count = 0;
        for (int j = 0; j < GridNZ; j++)
        for (int i = 0; i < GridNX; i++)
        {
            if (used[i, j] || h[i, j] <= 0f) continue;
            float v = h[i, j];
            int w = 1;
            while (i + w < GridNX && w < Chunk && !used[i + w, j] && same(v, h[i + w, j])) w++;
            int d = 1;
            while (j + d < GridNZ && d < Chunk)
            {
                bool row = true;
                for (int k = 0; k < w && row; k++) row = !used[i + k, j + d] && same(v, h[i + k, j + d]);
                if (!row) break;
                d++;
            }
            for (int a = 0; a < w; a++)
            for (int b = 0; b < d; b++) used[i + a, j + b] = true;
            make(GridX0 + i, GridZ0 + j, w, d, v);
            count++;
        }
        return count;
    }

    // A wall on every cell edge where the heights on both sides differ, from the lower ceiling (or the floor) up to the
    // higher; equal runs along a line are merged, at most Chunk cells long.
    private static int Walls(Transform root, float[,] h, Material pipe, Material nave)
    {
        float At(int i, int j) => i < 0 || j < 0 || i >= GridNX || j >= GridNZ ? 0f : h[i, j];
        int count = 0;
        for (int line = 0; line <= GridNX; line++)
        {
            int start = -1;
            (float, float) key = default;
            for (int j = 0; j <= GridNZ; j++)
            {
                float a = j < GridNZ ? At(line - 1, j) : 0f, b = j < GridNZ ? At(line, j) : 0f;
                var k = a == b ? (0f, 0f) : (Math.Min(a, b), Math.Max(a, b));
                if (start >= 0 && (k != key || j - start >= Chunk))
                {
                    float len = j - start;
                    VanceTripKit.Box(root, "Wall", new Vector3(GridX0 + line, (key.Item1 + key.Item2) / 2f, GridZ0 + start + len / 2f), new Vector3(.4f, key.Item2 - key.Item1, len), key.Item2 > 8f ? nave : pipe);
                    count++;
                    start = -1;
                }
                if (start < 0 && k.Item2 > 0f) { start = j; key = k; }
            }
        }
        for (int line = 0; line <= GridNZ; line++)
        {
            int start = -1;
            (float, float) key = default;
            for (int i = 0; i <= GridNX; i++)
            {
                float a = i < GridNX ? At(i, line - 1) : 0f, b = i < GridNX ? At(i, line) : 0f;
                var k = a == b ? (0f, 0f) : (Math.Min(a, b), Math.Max(a, b));
                if (start >= 0 && (k != key || i - start >= Chunk))
                {
                    float len = i - start;
                    VanceTripKit.Box(root, "Wall", new Vector3(GridX0 + start + len / 2f, (key.Item1 + key.Item2) / 2f, GridZ0 + line), new Vector3(len, key.Item2 - key.Item1, .4f), key.Item2 > 8f ? nave : pipe);
                    count++;
                    start = -1;
                }
                if (start < 0 && k.Item2 > 0f) { start = i; key = k; }
            }
        }
        return count;
    }

    // The ring's look: rusted ribs every five metres so the square tunnels read as pipes, a gutter of black water, small
    // pipes along the walls and a green lamp every ten metres.
    private static void DressPipes(Transform root, System.Random rng)
    {
        var rib = VanceTripKit.GameMat("A tunnels trim", () => VanceTripKit.Mat("throne-rib", new Color(.26f, .17f, .1f), .5f));
        var water = VanceTripKit.GameMat("A tunnels canal", () => VanceTripKit.Mat("throne-water", new Color(.08f, .1f, .05f), .95f));
        var small = VanceTripKit.Mat("throne-smallpipe", new Color(.33f, .31f, .25f), .55f);
        // Each run: start, end (centre line), and the axis across it.
        var runs = new (Vector3 A, Vector3 B)[]
        {
            (new Vector3(12.5f, 0f, 0f), new Vector3(30f, 0f, 0f)), (new Vector3(-30f, 0f, 0f), new Vector3(-12.5f, 0f, 0f)),
            (new Vector3(30f, 0f, 0f), new Vector3(30f, 0f, 70f)), (new Vector3(30f, 0f, 70f), new Vector3(-30f, 0f, 70f)),
            (new Vector3(-30f, 0f, 70f), new Vector3(-30f, 0f, 0f)),
        };
        int lamp = 0;
        foreach (var (a, b) in runs)
        {
            var along = (b - a).normalized;
            var across = Vector3.Cross(Vector3.up, along);
            float length = (b - a).magnitude;
            var yaw = Quaternion.LookRotation(along);
            VanceTripKit.Box(root, "Gutter", (a + b) / 2f + Vector3.up * .01f, new Vector3(1.1f, .02f, length), water, false, yaw);
            foreach (int side in new[] { -1, 1 })
            {
                // Flanged 2 m segments (Bob model) along the wall; one plain cylinder when they are missing.
                var pipeHeight = Vector3.up * ((side > 0 ? .6f : 5.4f) - .225f);
                int count = Mathf.Max(1, Mathf.RoundToInt(length / 2f)), laid = 0;
                for (int k = 0; k < count; k++)
                {
                    var centre = a + along * (length * (k + .5f) / count) + across * side * 3.1f + pipeHeight;
                    if (VanceTripKit.Part("32_sewer_props", "pipe_seg_small", root, centre, yaw) != null) laid++;
                }
                if (laid > 0) continue;
                var pipe = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.Destroy(pipe.GetComponent<Collider>());
                pipe.name = "WallPipe";
                pipe.transform.SetParent(root, false);
                pipe.transform.localPosition = (a + b) / 2f + across * side * 3.1f + Vector3.up * (side > 0 ? .6f : 5.4f);
                pipe.transform.localRotation = yaw * Quaternion.Euler(90f, 0f, 0f);
                pipe.transform.localScale = new Vector3(.45f, length / 2f, .45f);
                pipe.GetComponent<MeshRenderer>().sharedMaterial = small;
            }
            for (float s = 2.5f; s < length; s += 5f)
            {
                var at = a + along * s;
                foreach (int side in new[] { -1, 1 })
                    VanceTripKit.Box(root, "Rib", at + across * side * 3.3f + Vector3.up * 3.5f, new Vector3(.35f, 7f, .5f), rib, false, yaw);
                VanceTripKit.Box(root, "Rib", at + Vector3.up * 6.8f, new Vector3(6.6f, .35f, .5f), rib, false, yaw);
                if (lamp++ % 2 == 0)
                {
                    var light = VanceTripKit.Lamp(root, "PipeLamp", at + Vector3.up * 6.2f, new Color(.55f, .85f, .45f), 11f, 1.25f);
                    light.renderMode = LightRenderMode.ForcePixel;
                }
            }
        }
    }

    // The nave: the King's throne against the south wall, pews facing it, candles, tall glowing windows of trash glass and
    // his name over the throne.
    private static void DressNave(Transform root, System.Random rng)
    {
        var throneAt = new Vector3(0f, 0f, -7.2f);
        var source = GameObject.Find("Sewer Office Contents Container/GarbageThrone_Built(Clone)");
        GameObject? throne = source != null ? VanceTripKit.CopyVisual(source, root, "KingThrone", colliders: false) : null;
        if (throne != null)
        {
            // The real throne faces west; turned to face north (+z) and made fit for a giant.
            throne.transform.localPosition = throneAt;
            throne.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            throne.transform.localScale = Vector3.one * 2.6f;
        }
        else
        {
            Mod.Log("Vance throne: the real throne is not loaded; the cathedral's throne is a heap of boxes.");
            var heap = VanceTripKit.Mat("throne-heap", new Color(.25f, .21f, .14f), .2f);
            VanceTripKit.Box(root, "ThroneSeat", throneAt + new Vector3(0f, 1.1f, 0f), new Vector3(3f, 2.2f, 2.4f), heap, false);
            VanceTripKit.Box(root, "ThroneBack", throneAt + new Vector3(0f, 3.4f, -1f), new Vector3(3.2f, 4.6f, .6f), heap, false, Quaternion.Euler(-6f, 0f, 0f));
        }
        var gold = new Color(1f, .8f, .35f);
        var word = VanceTripKit.Words(root, "KingWord", new Vector3(0f, 9.2f, -8.25f), Vector3.forward, Text.T(KingWord), 9f, gold, 12f);
        word.fontStyle = Il2CppTMPro.FontStyles.Bold;
        VanceTripKit.Lamp(root, "ThroneLight", throneAt + new Vector3(0f, 6f, 3f), new Color(1f, .75f, .4f), 12f, 1.6f);
        for (int k = 0; k < 6; k++)
        {
            float x = -3.6f + k * 1.45f;
            VanceTripKit.Model("23_candles", root, throneAt + new Vector3(x, 0f, 2.6f + (k % 2) * .4f), Quaternion.Euler(0f, k * 47f, 0f), 2f);
        }
        foreach (int side in new[] { -1, 1 })
        for (int row = 0; row < 3; row++)
        {
            var at = new Vector3(side * 4.2f, 0f, -2.6f + row * 2.4f);
            var pew = VanceTripKit.Model("26_chapel", root, at, Quaternion.identity, 1f, "pew");
            if (pew != null) pew.transform.localPosition -= VanceTripChurch.PartOffset(pew, "pew");
            else VanceTripKit.Box(root, "Pew", at + new Vector3(0f, .25f, 0f), new Vector3(2.6f, .5f, .5f), VanceTripKit.Mat("pew-standin", new Color(.3f, .2f, .12f), .3f), false);
        }
        // Windows of trash glass high on the north wall and over the pipe mouths.
        var tints = new[] { new Color(.9f, .55f, .2f), new Color(.35f, .8f, .35f), new Color(.75f, .2f, .18f) };
        for (int k = 0; k < 3; k++)
        {
            var glass = VanceTripKit.Glow("throne-glass-" + k, tints[k], 1.4f, VanceTripKit.Cached("throne-glass-" + k, () => VanceTripKit.Speckle("throne-glass-" + k, tints[k], tints[k] * .35f, .25f, 420 + k)));
            VanceTripKit.Panel(root, "Window", new Vector3(-7f + k * 7f, 6.8f, 8.25f), Vector3.back, new Vector2(2.4f, 6.5f), glass);
        }
        VanceTripKit.Lamp(root, "NaveLight", new Vector3(0f, 9f, 2f), new Color(.6f, .75f, .5f), 22f, 1.7f);
        VanceTripKit.Lamp(root, "NaveLightE", new Vector3(9f, 5f, 0f), new Color(.8f, .6f, .35f), 11f, 1.4f);
        VanceTripKit.Lamp(root, "NaveLightW", new Vector3(-9f, 5f, 0f), new Color(.8f, .6f, .35f), 11f, 1.4f);
    }

    // The trash: copies of the game's own litter and bags, small along the pipes, giant in the nave, heaped into pillars
    // by the walls. Without the trash manager the heaps are boxes.
    private static int Trash(Transform root, System.Random rng)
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
            if (t != null) t.SetActive(false);
            templates[index] = t;
            return t;
        }
        int placed = 0;
        void Put(Vector3 at, float scale, bool useBag)
        {
            var template = useBag ? Copy(-1) : sources.Count > 0 ? Copy(rng.Next(sources.Count)) : null;
            if (template == null)
            {
                VanceTripKit.Box(holder, "Heap", at + Vector3.up * .25f * scale, new Vector3(.6f, .5f, .5f) * scale, heapMat, false, Quaternion.Euler(0f, rng.Next(360), rng.Next(-15, 15)));
                placed++;
                return;
            }
            var copy = Object.Instantiate(template, holder);
            copy.name = useBag ? "Bag" : "Litter";
            copy.transform.localPosition = at;
            copy.transform.localRotation = Quaternion.Euler(rng.Next(-20, 20), rng.Next(360), rng.Next(-20, 20));
            copy.transform.localScale = Vector3.one * scale;
            copy.SetActive(true);
            placed++;
        }
        // Along the pipe ring: litter by the walls.
        for (int k = 0; k < 90; k++)
        {
            int side = rng.Next(4);
            float s = (float)rng.NextDouble();
            float off = (rng.Next(2) == 0 ? -1f : 1f) * (2.2f + (float)rng.NextDouble() * .9f);
            var at = side switch
            {
                0 => new Vector3(Mathf.Lerp(-33f, 33f, s), 0f, off),
                1 => new Vector3(30f + off, 0f, Mathf.Lerp(0f, 70f, s)),
                2 => new Vector3(Mathf.Lerp(-30f, 30f, s), 0f, 70f + off),
                _ => new Vector3(-30f + off, 0f, Mathf.Lerp(0f, 70f, s)),
            };
            if (Mathf.Abs(at.x) < 12f && Mathf.Abs(at.z) < 8f) continue;
            Put(at, 1.2f + (float)rng.NextDouble() * 1.4f, rng.Next(4) == 0);
        }
        // The nave: giant litter and pillars of bags in the corners.
        for (int k = 0; k < 18; k++)
            Put(new Vector3(((float)rng.NextDouble() - .5f) * 22f, 0f, rng.Next(2) == 0 ? -6.6f - (float)rng.NextDouble() : 6.6f + (float)rng.NextDouble()), 3f + (float)rng.NextDouble() * 3f, false);
        foreach (var corner in new[] { new Vector3(-10.8f, 0f, -6.8f), new Vector3(10.8f, 0f, -6.8f), new Vector3(-10.8f, 0f, 6.8f), new Vector3(10.8f, 0f, 6.8f) })
            for (int level = 0; level < 5; level++)
                Put(corner + Vector3.up * level * 1.7f, 3.2f, true);
        return placed;
    }

    private static void BuildKing(Transform root)
    {
        var king = VanceTripFigures.Find<Il2CppScheduleOne.NPCs.CharacterClasses.SewerKing>();
        var start = new Vector3(0f, 0f, -4.6f);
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
        if (Math.Sign(before) != Math.Sign(now)) VanceTripKit.Play("stomp", _king, Vector3.zero, 1f, false);
    }

    private static void End(bool caught)
    {
        if (_stage != Stage.Chase) return;
        _stage = Stage.Ending;
        _stageAt = Time.time;
        _caught = caught;
        _state =(caught ? "caught" : "ran out of time") + " after " + _chaseTime.ToString("0") + " s";
        VanceTripUi.ClearLines();
        VanceTripUi.Say(Text.T(SpeakerKing), Text.T(caught ? LineCaught : LineTimeout), 3.4f);
        if (caught) VanceQuestUi.Whisper();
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
        Pile();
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

    // The pile on the seat while anyone's things lie there: bundles and the note on top, the same on every peer.
    private static void Pile()
    {
        int count = AllPiles();
        bool near = PlayerSingleton<PlayerMovement>.InstanceExists && Vector3.Distance(PlayerSingleton<PlayerMovement>.Instance.transform.position, ThroneStand) < 70f;
        int want = near ? count : 0;
        if (want == _pileShown && (_pile != null) == (want > 0)) return;
        if (_pile != null) Object.Destroy(_pile);
        _pile = null;
        _pileShown = want;
        if (want <= 0) return;
        var seat = new Vector3(54.55f, -8.45f, 72.05f);
        if (Physics.Raycast(new Vector3(54.55f, -7.4f, 72.05f), Vector3.down, out RaycastHit hit, 1.8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) seat.y = hit.point.y;
        _pile = new GameObject("Based_VanceThronePile");
        _pile.transform.position = seat;
        _pile.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
        var rng = new System.Random(want * 13 + 5);
        var colours = new[] { new Color(.35f, .28f, .18f), new Color(.22f, .25f, .2f), new Color(.4f, .36f, .3f), new Color(.18f, .17f, .2f) };
        int bundles = Math.Min(7, Math.Max(2, want));
        for (int k = 0; k < bundles; k++)
        {
            var size = new Vector3(.18f + (float)rng.NextDouble() * .16f, .08f + (float)rng.NextDouble() * .1f, .14f + (float)rng.NextDouble() * .12f);
            var at = new Vector3(((float)rng.NextDouble() - .5f) * .5f, size.y / 2f + (k / 3) * .09f, ((float)rng.NextDouble() - .5f) * .35f);
            var turn = Quaternion.Euler(0f, rng.Next(360), 0f);
            // Tied cloth bundles (Bob models, four sizes); plain blocks when the model is missing.
            if (VanceTripKit.Part("31_trip_props", "bundle_" + (k % 4), _pile.transform, at - new Vector3(0f, size.y / 2f, 0f), turn) == null)
                VanceTripKit.Box(_pile.transform, "Bundle", at, size, VanceTripKit.Mat("throne-bundle-" + (k % colours.Length), colours[k % colours.Length], .2f), false, turn);
        }
        var paper = VanceTripKit.Mat("throne-note", Color.white, .1f, VanceQuestUi.SheetTexture(false));
        VanceTripKit.Panel(_pile.transform, "Note", new Vector3(.05f, .3f, 0f), Vector3.up, new Vector2(.2f, .27f), paper, 12f);
        Mod.Log("Vance throne: a pile of " + count + " thing(s) lies on the throne at " + seat.ToString("F2") + (HasMine ? " (some are this player's)" : "") + ".");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Misc
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Closed()
    {
        _root = null;
        _king = null;
        _stage = Stage.Off;
        Trail.Clear();
    }

    internal static void Reset()
    {
        if (_binAt >= 0f) Mod.Warn("Vance throne: the scene changed during the bin scene.");
        Closed();
        _pile = null;
        _pileShown = -1;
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
        + ", pile " + (_pile != null ? "shown" : "none") + (Wanted(out var why) ? ", the throne would take the player" : ", the throne would not take the player: " + why);
}
