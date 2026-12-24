using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.GameTime;
using Newtonsoft.Json;
using UnityEngine;

namespace Based.Content.MotelRoom;

// The quest line "Room One" from the paid rent to the finale: its chapters, the milestones that close them and the channel
// a client uses to ask the host for a milestone.
//
// Chapters: 0 Room One (the rent), 1 The Pipes Breathe (the tunnel), 2 The Sacrament, 3 The Vigil (trip 1), 4 The Toy Town
// (trip 2), 5 The Landlord (trip 3 and the choice). A chapter opens on the morning after the one before it was closed, so a
// player waits at least one night between chapters. Chapters 0 to 2 read their old state too (cellar story, tunnel flags),
// so a save from before this quest line continues where it stood.
//
// Shared state is a set of story facts ("vance.*") on the host. A milestone is one bit of "vance.ms"; the talk a player heard
// is that player's mark on "vance.talk.<n>". Everything that changes the facts runs on the host: a client asks with
// Request(kind, arg) and hears back once the host decided. The parts of the quest register a host handler per kind.
internal static class VanceStory
{
    internal const int Chapters = 6;

    [Flags]
    internal enum Milestone
    {
        None = 0,
        Talk1 = 1 << 0, Talk2 = 1 << 1, Talk3 = 1 << 2, Talk4 = 1 << 3, Talk5 = 1 << 4, Talk6 = 1 << 5,
        Nails = 1 << 6, MailOut = 1 << 7, Mail = 1 << 8, Harvest = 1 << 9, Tonight = 1 << 10,
        Trip1 = 1 << 11, Trash = 1 << 12, Tooth = 1 << 13, ToothTaken = 1 << 14, Trip2 = 1 << 15, Trip3 = 1 << 16,
        BarnPolaroid = 1 << 17, Polaroid = 1 << 18, Breach = 1 << 19
    }

    internal enum Choice { None = 0, WakeThem = 1, LetThemSleep = 2 }

    internal const string KeyMilestones = "vance.ms", KeyChapter = "vance.chapter", KeyChoice = "vance.choice", KeyTalkNight = "vance.talknight",
        KeyTrash = "vance.trash", KeyAsleep = "vance.asleep", KeyMilestoneDay = "vance.msday";
    internal static string KeyTalk(int talk) => "vance.talk." + talk;
    internal static string KeyGift(string playerId) => "vance.gift." + playerId;
    internal static string KeyHint(string kind) => "vance.hint." + kind;

    private const string Wire = "BASED-VANCESTORY1:";
    private const float ResendInterval = 3f;
    private const int MaxSends = 20;

    internal delegate (bool Ok, string Reason) HostHandler(int peer, string playerId, int arg);

    /// <summary>A host handler that also reads a text payload from the asker and answers with one (items as game JSON).</summary>
    internal delegate (bool Ok, string Reason, string Data) DataHandler(int peer, string playerId, int arg, string data);

    private sealed class Packet
    {
        public string Kind { get; set; } = "";
        public string Id { get; set; } = "";
        public string Request { get; set; } = "";
        public string Player { get; set; } = "";
        public int Arg { get; set; }
        public bool Accepted { get; set; }
        public string Reason { get; set; } = "";
        public string Data { get; set; } = "";
    }

    private sealed class Pending
    {
        public Packet Packet = null!;
        public Action<bool, string, string>? Done;
        public float NextSend;
        public int Sends;
    }

    private static readonly Dictionary<string, HostHandler> Handlers = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Pending> Waiting = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, DataHandler> DataHandlers = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (bool Ok, string Reason, string Data)> Answered = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Warned = new();
    private static bool _listening;
    private static int _lastChapter = -1;

    // ---------------------------------------------------------------------------------------------------------------
    // Reading the state (every peer, from its snapshot)
    // ---------------------------------------------------------------------------------------------------------------

    internal static Milestone Done => (Milestone)Mod.Engine.GetFact(KeyMilestones).Value;
    internal static bool Has(Milestone milestone) => (Done & milestone) == milestone;
    internal static Choice Chosen => (Choice)Mod.Engine.GetFact(KeyChoice).Value;
    internal static int TrashFed => Mod.Engine.GetFact(KeyTrash).Value;

    private static UpgradeState Cellar => Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.CellarId);

    /// <summary>True once the rent is paid and Mr. Vance was told: from then on the quest line runs.</summary>
    internal static bool RentTold => Runtime.StorySwitch.On && Cellar.Stage == UpgradeStage.Complete && Cellar.StoryStep >= MotelDefinition.StoryTold;

    /// <summary>The chapter open now (0 to 5). The stored value counts, and chapters 1 and 2 also open from their old state.</summary>
    internal static int Chapter
    {
        get
        {
            int stored = Mod.Engine.GetFact(KeyChapter).Value;
            int derived = !RentTold ? 0 : (VanceQuest.Flags & VanceQuest.Revealed) != 0 ? 2 : 1;
            return Math.Max(0, Math.Min(Chapters - 1, Math.Max(stored, derived)));
        }
    }

    /// <summary>Whether a chapter's steps are open: chapter 3 also from "Tonight." on, because its trip starts that night.</summary>
    internal static bool Opened(int chapter) => Chapter >= chapter || chapter == 3 && Has(Milestone.Tonight);

    /// <summary>Whether a chapter's closing milestones are all done.</summary>
    internal static bool Closed(int chapter) => chapter switch
    {
        0 => RentTold,
        1 => (VanceQuest.Flags & VanceQuest.FlyerTaken) != 0,
        2 => Has(Milestone.Tonight),
        3 => Has(Milestone.Trip1 | Milestone.Talk3),
        4 => Has(Milestone.Trip2 | Milestone.Talk4),
        5 => Has(Milestone.Trip3 | Milestone.Talk6),
        _ => false
    };

    /// <summary>True once the finale was played and its last talk heard.</summary>
    internal static bool Finished => Closed(5);

    internal static Milestone TalkBit(int talk) => (Milestone)(1 << (talk - 1));

    /// <summary>
    /// The night talk that is due now (1 to 6) for the world, or 0 when none is: each talk belongs to a chapter and waits for
    /// what comes before it there.
    /// </summary>
    internal static int DueTalk()
    {
        int chapter = Chapter;
        if (chapter >= 1 && !Has(Milestone.Talk1)) return 1;
        if (chapter >= 2 && !Has(Milestone.Talk2)) return 2;
        if (chapter >= 3 && Has(Milestone.Trip1) && !Has(Milestone.Talk3)) return 3;
        if (chapter >= 4 && Has(Milestone.Trip2) && !Has(Milestone.Talk4)) return 4;
        if (chapter >= 5 && !Has(Milestone.Talk5)) return 5;
        if (chapter >= 5 && Has(Milestone.Trip3) && !Has(Milestone.Talk6)) return 6;
        return 0;
    }

    /// <summary>True when a talk was already had in this night, so the next one waits for the next night.</summary>
    internal static bool TalkedTonight() => Mod.Engine.GetFact(KeyTalkNight).Value == NightId() && NightId() > 0;

    /// <summary>Whether this peer's player heard talk n.</summary>
    internal static bool HeardBy(int talk, string playerId) => playerId.Length > 0 && Mod.Engine.GetFact(KeyTalk(talk)).Players.Contains(playerId);

    /// <summary>The story trip a Vigil night leads to now (1 to 3), or 0 when no story trip is open.</summary>
    internal static int StoryTrip()
    {
        int chapter = Chapter;
        // "Tonight." means the same night: the first trip opens with the right mix shown, before chapter 3 opens.
        if (Has(Milestone.Tonight) && !Has(Milestone.Trip1)) return 1;
        if (chapter >= 4 && Has(Milestone.ToothTaken) && !Has(Milestone.Trip2)) return 2;
        if (chapter >= 5 && Has(Milestone.Talk5) && !Has(Milestone.Trip3)) return 3;
        return 0;
    }

    internal const string LineSitFirst = "The mattress gets cold without company. Sit with me one night, landlord. Then I dig.";
    internal const string LineNailsFirst = "My nails catch on the roots. Something sharp for my feet, landlord. Then I dig.";

    /// <summary>
    /// Why Mr. Vance does not dig the next tunnel stage although the bucket is full, or null when he may: the first stage waits
    /// for the first night talk, the third for his toenails.
    /// </summary>
    internal static string? TunnelGate(int next) => next switch
    {
        0 when !Has(Milestone.Talk1) => "nobody sat with him at night yet",
        2 when !Has(Milestone.Nails) => "his toenails are not cut yet",
        _ => null
    };

    /// <summary>His line while the tunnel waits for a hangout.</summary>
    internal static string GateLine(int next) => next == 2 ? LineNailsFirst : LineSitFirst;

    /// <summary>How many wares his daily gift holds: two once the congregation was let sleep (the finale's reward), else one.</summary>
    internal static int GiftCount => Has(Milestone.Trip3) && Chosen == Choice.LetThemSleep ? 2 : 1;

    /// <summary>True for the one night Mr. Vance sleeps after "Let them sleep": he snores and cannot be talked to.</summary>
    internal static bool Asleep => Mod.Engine.GetFact(KeyAsleep).Value > 0;

    /// <summary>True from the first trip on: a Vigil night without a story trip open replays a trip (the chapter 3 reward).</summary>
    internal static bool TripsRepeatable => Has(Milestone.Trip1);

    // ---------------------------------------------------------------------------------------------------------------
    // Time
    // ---------------------------------------------------------------------------------------------------------------

    internal static bool Night()
    {
        if (!NetworkSingleton<TimeManager>.InstanceExists) return false;
        int time = NetworkSingleton<TimeManager>.Instance.CurrentTime;
        return time >= 2000 || time < 600;
    }

    internal static int Day => NetworkSingleton<TimeManager>.InstanceExists ? NetworkSingleton<TimeManager>.Instance.ElapsedDays : -1;

    /// <summary>A number for the night now: the day it began on plus one, so the hours after midnight count to the evening before. 0 by day.</summary>
    internal static int NightId()
    {
        if (!NetworkSingleton<TimeManager>.InstanceExists || !Night()) return 0;
        var time = NetworkSingleton<TimeManager>.Instance;
        return time.CurrentTime < 600 ? time.ElapsedDays : time.ElapsedDays + 1;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Changing the state (host)
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Host: marks milestones done. Returns false and logs when the host could not record it.</summary>
    internal static bool HostMark(Milestone milestone, string why)
    {
        if (!NativeBus.IsHost)
        {
            Mod.Warn("Vance story: " + milestone + " not recorded, only the host records milestones (" + why + ").");
            return false;
        }
        var before = Done;
        if ((before & milestone) == milestone)
        {
            Mod.Log("Vance story: " + milestone + " was done already (" + why + ").");
            return true;
        }
        var result = Mod.Engine.SetFact(KeyMilestones, (int)(before | milestone));
        if (!result.Applied)
        {
            Mod.Error("Vance story: " + milestone + " could not be recorded: " + result.Reason + " (" + why + ").");
            return false;
        }
        Mod.Engine.SetFact(KeyMilestoneDay, Math.Max(0, Day));
        Mod.Changed();
        Mod.Log("Vance story: " + milestone + " done (" + why + "); milestones " + (int)before + " -> " + (int)(before | milestone) + ", chapter " + Chapter + (Closed(Chapter) ? " is closed and the next opens on the next morning" : "") + "; revision " + result.Revision + ".");
        return true;
    }

    /// <summary>Host: sets a plain fact and logs the outcome.</summary>
    internal static bool HostSet(string key, int value, string why)
    {
        var result = Mod.Engine.SetFact(key, value);
        if (!result.Applied && result.Reason != "unchanged")
        {
            Mod.Error("Vance story: " + key + " could not be set to " + value + ": " + result.Reason + " (" + why + ").");
            return false;
        }
        if (result.Applied)
        {
            Mod.Changed();
            Mod.Log("Vance story: " + key + " = " + value + " (" + why + ").");
        }
        return true;
    }

    /// <summary>Host: records that a player heard a talk; the world's talk bit is set by the first listener.</summary>
    internal static void HostHeard(int talk, string playerId, string why)
    {
        var mark = Mod.Engine.MarkFact(KeyTalk(talk), playerId);
        if (!mark.Applied && mark.Reason != "already-marked") Mod.Warn("Vance story: talk " + talk + " not marked for " + playerId + ": " + mark.Reason + ".");
        else if (mark.Applied) Mod.Changed();
        if (!Has(TalkBit(talk)))
        {
            HostMark(TalkBit(talk), why);
            HostSet(KeyTalkNight, NightId(), "talk " + talk + " had tonight");
        }
    }

    // Host, after a sleep: a closed chapter opens the next one; the morning after the trash the tooth lies in the bucket,
    // the morning after the last talk the barn polaroid lies in the cellar.
    internal static void SleepEnded()
    {
        if (!NativeBus.IsHost) return;
        int chapter = Chapter;
        if (chapter >= 2 && Closed(chapter) && chapter < Chapters - 1)
            HostSet(KeyChapter, chapter + 1, "the morning after chapter " + chapter + " closed");
        else if (chapter < 2 && Mod.Engine.GetFact(KeyChapter).Value < chapter)
            HostSet(KeyChapter, chapter, "the chapter reached from the old state");
        else Mod.Log("Vance story: the morning passes in chapter " + chapter + " (" + (Closed(chapter) ? "closed" : "open") + ").");
        if (Has(Milestone.Trash) && !Has(Milestone.Tooth)) HostMark(Milestone.Tooth, "the morning after he ate the trash");
        if (Has(Milestone.Talk6) && !Has(Milestone.BarnPolaroid)) HostMark(Milestone.BarnPolaroid, "the morning after the last talk");
        int asleep = Mod.Engine.GetFact(KeyAsleep).Value;
        if (asleep > 0 && Day > asleep) HostSet(KeyAsleep, 0, "Mr. Vance woke up after his one night of sleep");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Requests: a peer asks the host for a milestone
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Listen()
    {
        if (_listening) return;
        NativeBus.HostReceived += ReceiveHost;
        NativeBus.ClientReceived += ReceiveClient;
        _listening = true;
    }

    /// <summary>Registers what the host does for a kind of request. One handler per kind.</summary>
    internal static void Handle(string kind, HostHandler handler)
    {
        if (Handlers.ContainsKey(kind)) Mod.Warn("Vance story: the handler for '" + kind + "' is replaced.");
        Handlers[kind] = handler;
    }

    /// <summary>Registers a host handler that takes and gives a text payload. One handler per kind.</summary>
    internal static void HandleData(string kind, DataHandler handler)
    {
        if (DataHandlers.ContainsKey(kind)) Mod.Warn("Vance story: the data handler for '" + kind + "' is replaced.");
        DataHandlers[kind] = handler;
    }

    /// <summary>
    /// Asks the host to apply a request for this peer's player. On the host it runs at once. Done runs on this peer with the
    /// host's answer; a client that hears nothing after the resends gets (false, "no-answer").
    /// </summary>
    internal static void Request(string kind, int arg, Action<bool, string>? done = null) =>
        RequestData(kind, arg, "", done == null ? null : (ok, reason, _) => done(ok, reason));

    /// <summary>A request with a text payload both ways; the payload goes to a handler registered with HandleData.</summary>
    internal static void RequestData(string kind, int arg, string data, Action<bool, string, string>? done)
    {
        string id = Guid.NewGuid().ToString("N");
        var packet = new Packet { Kind = "ask", Id = id, Request = kind, Player = LocalPlayer, Arg = arg, Data = data ?? "" };
        if (NativeBus.IsHost)
        {
            var answer = Apply(-1, packet);
            Finish(done, answer.Ok, answer.Reason, answer.Data, kind);
            return;
        }
        Waiting[id] = new Pending { Packet = packet, Done = done };
        Mod.Log("Vance story: asking the host for '" + kind + "' (" + arg + (packet.Data.Length > 0 ? ", " + packet.Data.Length + " chars" : "") + ", " + id + ").");
        ResendTick();
    }

    /// <summary>The player id requests carry for this peer ("local" before the network names one).</summary>
    internal static string LocalPlayer => NativeBus.LocalPlayerId.Length > 0 ? NativeBus.LocalPlayerId : "local";

    private static void Finish(Action<bool, string, string>? done, bool ok, string reason, string data, string kind)
    {
        if (done == null) return;
        try { done(ok, reason, data); }
        catch (Exception error) { Mod.Error("Vance story: the answer to '" + kind + "' could not be handled: " + error); }
    }

    private static (bool Ok, string Reason, string Data) Apply(int peer, Packet packet)
    {
        if (Answered.TryGetValue(packet.Id, out var before))
        {
            Mod.Log("Vance story: request " + packet.Id + " ('" + packet.Request + "') arrived again; answered " + (before.Ok ? "yes" : "no") + " before.");
            return before;
        }
        (bool Ok, string Reason, string Data) answer;
        try
        {
            if (DataHandlers.TryGetValue(packet.Request, out var dataHandler)) answer = dataHandler(peer, packet.Player, packet.Arg, packet.Data ?? "");
            else if (Handlers.TryGetValue(packet.Request, out var handler))
            {
                var plain = handler(peer, packet.Player, packet.Arg);
                answer = (plain.Ok, plain.Reason, "");
            }
            else
            {
                Mod.Warn("Vance story: no handler for request '" + packet.Request + "' from " + (peer < 0 ? "the host" : "peer " + peer) + ".");
                answer = (false, "unknown-request", "");
            }
        }
        catch (Exception error)
        {
            Mod.Error("Vance story: the request '" + packet.Request + "' failed on the host: " + error);
            answer = (false, "error", "");
        }
        Answered[packet.Id] = answer;
        if (Answered.Count > 256) Answered.Clear();
        Mod.Log("Vance story: '" + packet.Request + "' (" + packet.Arg + ") from " + (peer < 0 ? "the host" : "peer " + peer) + " for " + packet.Player + ": " + (answer.Ok ? "yes" : "no") + ", " + answer.Reason + ".");
        return answer;
    }

    internal static void Tick()
    {
        ResendTick();
        int chapter = Chapter;
        if (chapter != _lastChapter)
        {
            if (_lastChapter >= 0) Mod.Log("Vance story: chapter " + _lastChapter + " -> " + chapter + ".");
            _lastChapter = chapter;
        }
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
                Mod.Warn("Vance story: the host never answered '" + pending.Packet.Request + "' after " + pending.Sends + " sends; giving up.");
                Finish(pending.Done, false, "no-answer", "", pending.Packet.Request);
                continue;
            }
            pending.NextSend = now + ResendInterval;
            pending.Sends++;
            NativeBus.SendToHost(Wire + JsonConvert.SerializeObject(pending.Packet));
            if (pending.Sends > 1) Mod.Log("Vance story: request " + pending.Packet.Id + " sent to the host again (" + pending.Sends + ").");
        }
    }

    private static void ReceiveHost(int peer, string payload)
    {
        if (!payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty request.");
            if (packet.Kind != "ask") throw new InvalidOperationException("Unexpected kind '" + packet.Kind + "'.");
            if (string.IsNullOrWhiteSpace(packet.Player) || string.IsNullOrWhiteSpace(packet.Request)) throw new InvalidOperationException("Request without player or kind.");
            var answer = Apply(peer, packet);
            NativeBus.SendToPeer(peer, Wire + JsonConvert.SerializeObject(new Packet { Kind = "ack", Id = packet.Id, Request = packet.Request, Player = packet.Player, Arg = packet.Arg, Accepted = answer.Ok, Reason = answer.Reason, Data = answer.Data }));
        }
        catch (Exception error) { Mod.Warn("Vance story: rejected message from peer " + peer + ": " + error.Message); }
    }

    private static void ReceiveClient(string payload)
    {
        if (NativeBus.IsHost || !payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<Packet>(payload.Substring(Wire.Length)) ?? throw new InvalidOperationException("Empty answer.");
            if (packet.Kind != "ack") throw new InvalidOperationException("Unexpected answer kind '" + packet.Kind + "'.");
            if (!Waiting.TryGetValue(packet.Id, out var pending))
            {
                Mod.Log("Vance story: answer " + packet.Id + " ignored, no open request with that id.");
                return;
            }
            Waiting.Remove(packet.Id);
            Mod.Log("Vance story: the host answered '" + packet.Request + "' after " + pending.Sends + " send(s): " + (packet.Accepted ? "yes" : "no") + ", " + packet.Reason + ".");
            Finish(pending.Done, packet.Accepted, packet.Reason, packet.Data ?? "", packet.Request);
        }
        catch (Exception error) { Mod.Warn("Vance story: rejected answer from the host: " + error.Message); }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Misc
    // ---------------------------------------------------------------------------------------------------------------

    internal static void WarnOnce(string key, string message)
    {
        if (Warned.Add(key)) Mod.Warn(message);
    }

    internal static void Reset()
    {
        Waiting.Clear();
        Answered.Clear();
        Warned.Clear();
        _lastChapter = -1;
    }

    internal static string Describe()
    {
        var done = Done;
        var open = Enum.GetValues(typeof(Milestone)).Cast<Milestone>().Where(m => m != Milestone.None && (done & m) == m).Select(m => m.ToString());
        return "vance story: chapter " + Chapter + (Closed(Chapter) ? " (closed)" : "") + ", milestones [" + string.Join(",", open) + "], due talk " + DueTalk()
            + (TalkedTonight() ? " (talked tonight)" : "") + ", story trip " + StoryTrip() + ", choice " + Chosen + ", trash " + TrashFed + ", night " + NightId();
    }

#if DEBUG
    // baseddiag site=motelroom story [status | journal | chapter <0-5> | mark <milestone> | clear <milestone> | choice <none|wake|sleep> | talkreset | morning]
    internal static string Debug(List<string> args)
    {
        // args[0] is "story"; the debug command drops the "site=" token.
        string sub = args.Count > 1 ? args[1].ToLowerInvariant() : "status";
        if (sub == "status") return Describe();
        if (sub == "journal") return VanceJournal.DebugPage();
        if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can change the story.");
        switch (sub)
        {
            case "chapter":
            {
                if (args.Count < 3 || !int.TryParse(args[2], out int chapter) || chapter < 0 || chapter >= Chapters) throw new ArgumentException("story chapter <0-5>");
                HostSet(KeyChapter, chapter, "console");
                return "story chapter set: " + Describe();
            }
            case "mark":
            case "clear":
            {
                // Several milestones may be named at once.
                var milestone = Milestone.None;
                bool known = args.Count > 2;
                foreach (string name in args.Skip(2))
                {
                    if (Enum.TryParse(name, true, out Milestone one) && one != Milestone.None) milestone |= one;
                    else known = false;
                }
                if (!known) throw new ArgumentException("story " + sub + " <" + string.Join("|", Enum.GetNames(typeof(Milestone)).Skip(1)) + ">");
                var next = sub == "mark" ? Done | milestone : Done & ~milestone;
                HostSet(KeyMilestones, (int)next, "console " + sub);
                return "story " + sub + " " + milestone + ": " + Describe();
            }
            case "choice":
            {
                string what = args.Count > 2 ? args[2].ToLowerInvariant() : "";
                var choice = what switch { "none" => Choice.None, "wake" => Choice.WakeThem, "sleep" => Choice.LetThemSleep, _ => throw new ArgumentException("story choice <none|wake|sleep>") };
                HostSet(KeyChoice, (int)choice, "console");
                return "story choice: " + Describe();
            }
            case "talkreset":
                for (int talk = 1; talk <= 6; talk++) Mod.Engine.MarkFact(KeyTalk(talk), "", reset: true);
                HostSet(KeyTalkNight, 0, "console");
                Mod.Changed();
                return "story talks reset for every player: " + Describe();
            case "heard":
            {
                if (args.Count < 3 || !int.TryParse(args[2], out int upTo) || upTo < 0 || upTo > 6) throw new ArgumentException("story heard <0-6>");
                for (int talk = 1; talk <= 6; talk++) Mod.Engine.MarkFact(KeyTalk(talk), "", reset: true);
                for (int talk = 1; talk <= upTo; talk++) Mod.Engine.MarkFact(KeyTalk(talk), NativeBus.LocalPlayerId);
                HostSet(KeyTalkNight, 0, "console");
                Mod.Changed();
                return "story: this player heard the talks up to " + upTo + ": " + Describe();
            }
            case "morning":
                SleepEnded();
                return "story morning run: " + Describe();
            default:
                throw new ArgumentException("story [status | journal | chapter <0-5> | mark <milestone> | clear <milestone> | choice <none|wake|sleep> | talkreset | morning]");
        }
    }
#endif
}
