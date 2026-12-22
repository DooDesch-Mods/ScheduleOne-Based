using System.Globalization;
using Based.Core;
using Based.Runtime;
using Based.UI;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.Money;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The night talks on Mr. Vance's mattress ("Sit with him"), his daily gift and the escalating hints of what is due.
//
// A talk is a short scene (VanceScene): the camera sinks to the mattress, he breathes and smacks and speaks his lines one after
// another, then the player stands up. The host decides who may hear which talk ("talk" request); the gift is one per day and
// player ("gift" request). The hints are his lines in the daily talk: each kind of hint has a counter fact, the stage shown is
// the number of times it was given, and the host counts a hint when the player's talk showed it.
internal static class VanceHangouts
{
    // ---- player-visible text -----------------------------------------------------------------------------------

    internal const string PromptSit = "Sit with him", ChoiceGift = "Anything for me today?", NoticeNotTonight = "Not tonight.", NoticeNoGift = "He has nothing for you today.";
    internal const string LineAsleep = "Hnnn... mmh... the wall... hnnn...";
    internal const string LineTonight = "Not yet. Tonight. When the clock says three-three-three. Where I dig.";

    private static readonly string[][] Talks =
    {
        new[]
        {
            "Sit, landlord. Not there. The wet side is mine.",
            "Mama said sleep is where the town eats you. She kept her eyes open.",
            "I kept her eyes too.",
            "They don't blink. I don't blink. Saves water."
        },
        new[]
        {
            "I had a deacon once. Big man. Loved a hymn.",
            "He had lovely hands. He still has them. Not his own anymore.",
            "He holds the lid down for me, down there. Every night. Very reliable.",
            "Whose lid? Nobody's lid. A figure of speech, landlord."
        },
        new[]
        {
            "The last Mass, we were all in Room One. The whole congregation. Shoes off.",
            "Then everybody went into the pipes. Together. Like a sneeze.",
            "I heard them singing in the pipes for eleven years.",
            "Then only humming.",
            "I stayed. Somebody had to count."
        },
        new[]
        {
            "Same spoon since I was born.",
            "It has dug four miles. It still tastes of Mama.",
            "I lick it every night. Once for each mile, once for the soup.",
            "You can have the soup. Cold. Years of it. No? Rude."
        },
        // Talk 5 is written from the save; see TalkLines.
        Array.Empty<string>(),
        new[]
        {
            "You've seen the whole house now, landlord.",
            "Nobody sees the whole house and stays a tenant.",
            "There's a barn out where the road gives up. Nineteen seventy-one.",
            "Look in the cellar in the morning."
        }
    };

    private const string Talk5Nights = "You sleep on your left side. You drool. I counted {0} nights. Every single one.";
    private const string Talk5Money = "You made ${0} in all that time. I smelled every dollar come down my stairs. Mostly it smells like feet.";
    private const string Talk5NoMoney = "I smelled every dollar you made come down my stairs. Mostly it smells like feet.";
    private const string Talk5Wall = "Your name is on my wall now. Fourth row. Don't look. Look.";

    private static readonly string[] GiftLines =
    {
        "Still warm.",
        "Here. Found it in the mattress. Don't count the legs.",
        "Don't open it near food. I did. Twice.",
        "Fresh. Fresh-ish. It moved earlier."
    };

    private enum Hint { Talk = 0, Harvest = 1, Call = 2, Order = 3 }
    private static readonly string[] HintNames = { "talk", "harvest", "call", "order" };

    private static readonly string[][] HintLines =
    {
        new[] { "The mattress gets cold without company.", "I saved you the dry side.", "Tonight. Sit with me. I won't touch. Much." },
        new[] { "You sell my sweat and never ask where it comes from.", "Come down where the wall weeps, after dark. Bring a strong stomach.", "West arm, at night. I'll be the one licking." },
        new[] { "Someone called for you last night. You were asleep. They don't like sleepers.", "we sang for you. you snored.", "They only call once a night, Landlord. Keep the phone warm and your eyes open." },
        new[] { "Wrong. Tastes like a Tuesday.", "Backwards. My jars know better than you.", "The jars, Landlord. Oldest first.", "(He only shakes his head.)" }
    };

    // ---- geometry -----------------------------------------------------------------------------------------------

    // His mattress in the cellar (MotelVanceCorner): 0.9 m by 1.85 m, its west edge against the west wall.
    private static readonly Vector3 MattressAt = new(-73.4f, MotelCellar.CellarFloor, 84.825f);
    private static readonly Vector3 SeatEye = new(-73.5f, MotelCellar.CellarFloor + .72f, 84.45f);
    private const float Near = 30f;

    // ---- state ----------------------------------------------------------------------------------------------------

    internal sealed record Offer(string Choice, string Text, string Node, string Reply, Action Chosen);

    internal const string ChoiceGiftId = "VANCE_GIFT", ChoiceRobeId = "VANCE_ROBE";
    internal const string ChoiceRobe = "Do you have something to wear?";
    internal const string LineRobe = "They left them by the pipes. Empty. This one fits you. It was Hester's. She won't mind. She's up.";

    private static GameObject? _seat;
    private static InteractableObject? _seatTalk;
    private static bool _listening, _asking, _track = true;
    private static float _nextSlow, _nextKey;
    private static int _cachedKey;
    // The hint each answer of the talk being built shows, counted when that answer is displayed: slot 0 his first line, slot 1
    // his answer to the shown mix.
    private static readonly (Hint Kind, int Stage)?[] Pending = new (Hint Kind, int Stage)?[2];
    private static int _slot;
    private static List<Offer> _offers = new();
    private static int _lastGift = -1;

    internal static string Me
    {
        get
        {
            string id = NativeBus.LocalPlayerId;
            return id.Length > 0 ? id : "local";
        }
    }

    // ---- host handlers --------------------------------------------------------------------------------------------

    internal static void Listen()
    {
        if (_listening) return;
        _listening = true;
        VanceStory.Handle("talk", HostTalk);
        VanceStory.Handle("gift", HostGift);
        VanceStory.Handle("hint", HostHint);
        VanceStory.Handle("tonight", HostTonight);
    }

    private static (bool Ok, string Reason) HostTalk(int peer, string player, int talk)
    {
        if (talk < 1 || talk > 6) return Refuse("talk", player, "bad-talk");
        if (!VanceStory.RentTold) return Refuse("talk", player, "rent-not-told");
        if (VanceStory.Asleep) return Refuse("talk", player, "asleep");
        if (!VanceStory.Night()) return Refuse("talk", player, "not-night");
        if (VanceStory.HeardBy(talk, player)) return Refuse("talk", player, "heard-already");
        if (VanceStory.Has(VanceStory.TalkBit(talk)))
        {
            // The world had this talk already: the player only hears it, nothing moves on.
            VanceStory.HostHeard(talk, player, "caught up");
            return (true, "caught-up");
        }
        if (talk != VanceStory.DueTalk()) return Refuse("talk", player, "not-due (due " + VanceStory.DueTalk() + ")");
        if (VanceStory.TalkedTonight()) return Refuse("talk", player, "talked-tonight");
        VanceStory.HostHeard(talk, player, "night talk " + talk + " with " + player);
        return (true, "heard");
    }

    private static (bool Ok, string Reason) HostGift(int peer, string player, int arg)
    {
        if (!VanceStory.RentTold) return Refuse("gift", player, "rent-not-told");
        if (VanceStory.Asleep) return Refuse("gift", player, "asleep");
        int today = VanceStory.Day + 1;
        if (today < 1) return Refuse("gift", player, "no-clock");
        string key = VanceStory.KeyGift(player);
        if (Mod.Engine.GetFact(key).Value == today) return Refuse("gift", player, "given-today");
        if (!VanceStory.HostSet(key, today, "daily gift for " + player)) return Refuse("gift", player, "not-recorded");
        return (true, "gift");
    }

    // arg = kind * 10 + the stage that was shown; the counter becomes at least stage + 1.
    private static (bool Ok, string Reason) HostHint(int peer, string player, int arg)
    {
        int kind = arg / 10, stage = arg % 10;
        if (kind < 0 || kind >= HintNames.Length) return Refuse("hint", player, "bad-kind");
        string key = VanceStory.KeyHint(HintNames[kind]);
        int have = Mod.Engine.GetFact(key).Value;
        if (have > stage) return (true, "already-counted");
        return VanceStory.HostSet(key, stage + 1, HintNames[kind] + " hint stage " + stage + " given to " + player) ? (true, "counted") : (false, "not-recorded");
    }

    private static (bool Ok, string Reason) HostTonight(int peer, string player, int arg)
    {
        if (!VanceStory.Opened(2)) return Refuse("tonight", player, "chapter-closed");
        if (!TonightReady()) return Refuse("tonight", player, "something-is-due");
        return VanceStory.HostMark(VanceStory.Milestone.Tonight, "the right mix shown after the talk, the letters and the harvest") ? (true, "tonight") : (false, "not-recorded");
    }

    private static (bool Ok, string Reason) Refuse(string kind, string player, string reason)
    {
        Mod.Log("Vance hangouts: '" + kind + "' for " + player + " refused: " + reason + ".");
        return (false, reason);
    }

    /// <summary>True when the second talk, the letters and the harvest are done: the right mix then gets "Tonight.".</summary>
    internal static bool TonightReady() => VanceStory.Has(VanceStory.Milestone.Talk2 | VanceStory.Milestone.Mail | VanceStory.Milestone.Harvest);

    // ---- the night talks --------------------------------------------------------------------------------------------

    /// <summary>The talk this player may sit through now (1 to 6), or 0: the due one, or one the world had that this player missed.</summary>
    internal static int TalkFor(string player)
    {
        if (!VanceStory.RentTold || VanceStory.Asleep || !VanceStory.Night()) return 0;
        int due = VanceStory.DueTalk();
        if (due > 0 && !VanceStory.TalkedTonight() && !VanceStory.HeardBy(due, player)) return due;
        for (int talk = 1; talk <= 6; talk++)
            if (VanceStory.Has(VanceStory.TalkBit(talk)) && !VanceStory.HeardBy(talk, player)) return talk;
        return 0;
    }

    private static string[] TalkLines(int talk)
    {
        if (talk != 5) return Talks[talk - 1].Select(l => Text.T(l)).ToArray();
        float earned = 0f;
        bool money = false;
        try
        {
            var manager = NetworkSingleton<MoneyManager>.Instance;
            if (manager != null)
            {
                earned = manager.LifetimeEarnings;
                money = earned > 0f;
            }
        }
        catch (Exception error) { Mod.Warn("Vance hangouts: the lifetime earnings could not be read for talk 5: " + error.Message); }
        string cash = ((long)earned).ToString("N0", CultureInfo.InvariantCulture);
        return new[]
        {
            Text.T(Talk5Nights, Math.Max(0, VanceStory.Day)),
            money ? Text.T(Talk5Money, cash) : Text.T(Talk5NoMoney),
            Text.T(Talk5Wall)
        };
    }

    /// <summary>The player sits down at his mattress: the host is asked first, the scene plays when it says yes.</summary>
    internal static void Sit(string how)
    {
        if (VanceScene.Active || _asking)
        {
            Mod.Log("Vance hangouts: sit ignored, " + (_asking ? "the host has not answered yet" : "a scene runs") + ".");
            return;
        }
        int talk = TalkFor(Me);
        if (talk == 0)
        {
            Mod.Log("Vance hangouts: nothing to hear for " + Me + " now (" + how + "): night " + VanceStory.Night() + ", due " + VanceStory.DueTalk() + ", talked tonight " + VanceStory.TalkedTonight() + ", asleep " + VanceStory.Asleep + ".");
            return;
        }
        _asking = true;
        Mod.Log("Vance hangouts: " + Me + " sits down for talk " + talk + " (" + how + "), asking the host.");
        VanceStory.Request("talk", talk, (ok, reason) =>
        {
            _asking = false;
            if (!ok)
            {
                Mod.Warn("Vance hangouts: the host refused talk " + talk + " (" + reason + ").");
                Notices.Send(Text.T("Mr. Vance"), Text.T(NoticeNotTonight), null, 4f, false);
                return;
            }
            Play(talk);
        });
    }

    /// <summary>Plays talk n on this peer without asking the host (the console and the answered request use it).</summary>
    internal static bool Play(int talk)
    {
        var lines = TalkLines(talk);
        var look = MotelVance.Spot + new Vector3(0f, 1.15f, 0f);
        var beats = new List<VanceScene.Beat> { new(.2f, () => VanceSounds.Play(VanceSounds.Kind.Breath, .5f)) };
        float at = 1.6f;
        foreach (string line in lines)
        {
            float hold = VanceScene.ReadTime(line);
            string spoken = line;
            beats.Add(new(at - .35f, () => VanceSounds.Play(VanceSounds.Kind.Smack, .55f)));
            beats.Add(new(at, () => VanceScene.Subtitle(spoken, hold)));
            at += hold + .9f;
            beats.Add(new(at - .8f, () => VanceSounds.Play(VanceSounds.Kind.Breath, .4f)));
        }
        bool started = VanceScene.Begin("talk " + talk, SeatEye, look, 1.2f, beats, at + .6f, why => Mod.Log("Vance hangouts: talk " + talk + " is over (" + why + ")."));
        if (started) Mod.Log("Vance hangouts: talk " + talk + " plays, " + lines.Length + " lines.");
        return started;
    }

    // ---- the seat on the mattress ---------------------------------------------------------------------------------

    private static void BuildSeat()
    {
        try
        {
            _seat = new GameObject("Based_VanceSeat");
            _seat.transform.position = MattressAt + new Vector3(0f, .3f, 0f);
            int doorLayer = LayerMask.NameToLayer("Door");
            _seat.layer = doorLayer >= 0 ? doorLayer : 0;
            var box = _seat.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(.9f, .6f, 1.85f);
            _seatTalk = _seat.AddComponent<InteractableObject>();
            _seatTalk.MaxInteractionRange = 2.6f;
            _seatTalk.SetMessage(Text.T(PromptSit));
            var talk = _seatTalk;
            _seatTalk.onHovered.AddListener((UnityAction)(() =>
            {
                talk.SetMessage(Text.T(PromptSit));
                bool free = !VanceScene.Active && !_asking && TalkFor(Me) > 0;
                talk.SetInteractableState(free ? InteractableObject.EInteractableState.Default : InteractableObject.EInteractableState.Disabled);
            }));
            _seatTalk.onInteractStart.AddListener((UnityAction)(() =>
            {
                try { Sit("interaction"); }
                catch (Exception error) { Mod.Error("Vance hangouts: sitting down failed: " + error); }
            }));
            Mod.Log("Vance hangouts: the seat is built on the mattress at " + MattressAt + ".");
        }
        catch (Exception error)
        {
            Mod.Error("Vance hangouts: the seat could not be built: " + error);
            if (_seat != null) Object.Destroy(_seat);
            _seat = null;
            _seatTalk = null;
        }
    }

    private static void SlowTick()
    {
        var player = Player.Local;
        bool near = player != null && Vector3.Distance(player.transform.position, MattressAt) < Near;
        bool wanted = near && VanceStory.RentTold;
        if (wanted && _seat == null) BuildSeat();
        else if (!wanted && _seat != null && !VanceScene.Active)
        {
            Object.Destroy(_seat);
            _seat = null;
            _seatTalk = null;
            Mod.Log("Vance hangouts: the seat is removed (the player is far away).");
        }
        // While he sleeps he snores; the loop plays for a player who is close.
        bool snoring = near && VanceStory.Asleep && MotelVance.Present;
        VanceSounds.Snore(snoring, MotelVance.Spot + new Vector3(0f, .5f, 0f));
    }

    internal static void Tick()
    {
        VanceScene.Tick();
        if (Time.unscaledTime < _nextSlow) return;
        _nextSlow = Time.unscaledTime + 1f;
        SlowTick();
    }

    // ---- his talk: offers and hints -----------------------------------------------------------------------------

    /// <summary>The extra choices of his daily talk: the gift, the letters, the trash bags. Rebuilt whenever his talk is.</summary>
    internal static List<Offer> Offers()
    {
        var offers = new List<Offer>();
        if (VanceStory.Asleep || !VanceStory.RentTold)
        {
            _offers = offers;
            return offers;
        }
        if (GiftAvailable()) offers.Add(new Offer(ChoiceGiftId, ChoiceGift, "GIFT", GiftLine(), AskGift));
        // The finale's reward for waking the congregation: one robe per player.
        if (VanceRobe.Earned && !VanceRobe.GivenTo(Me)) offers.Add(new Offer(ChoiceRobeId, ChoiceRobe, "ROBE", Text.T(LineRobe), AskRobe));
        offers.AddRange(VanceFavours.Offers());
        _offers = offers;
        return offers;
    }

    internal static void ChoiceSelected(string choice)
    {
        var offer = _offers.FirstOrDefault(o => o.Choice == choice);
        if (offer == null)
        {
            Mod.Warn("Vance hangouts: the choice " + choice + " was selected but no offer of that name is built.");
            return;
        }
        try { offer.Chosen(); }
        catch (Exception error) { Mod.Error("Vance hangouts: the choice " + choice + " failed: " + error); }
    }

    internal static IEnumerable<string> ChoiceIds => new[] { ChoiceGiftId, ChoiceRobeId }.Concat(VanceFavours.ChoiceIds);

    private static void AskRobe() => VanceRewards.GiveRobe((ok, reason) =>
    {
        if (ok) Mod.Log("Vance hangouts: he handed over a congregation robe.");
        else Mod.Warn("Vance hangouts: no robe handed over (" + reason + ").");
    });

    private static bool GiftAvailable() =>
        VanceStory.RentTold && !VanceStory.Asleep && VanceStory.Day >= 0 && Mod.Engine.GetFact(VanceStory.KeyGift(Me)).Value != VanceStory.Day + 1;

    private static string GiftLine()
    {
        int next = UnityEngine.Random.Range(0, GiftLines.Length);
        if (next == _lastGift) next = (next + 1) % GiftLines.Length;
        _lastGift = next;
        return Text.T(GiftLines[next]);
    }

    private static void AskGift()
    {
        if (!VanceFavours.HasRoom(MotelVanceWares.Ids[0], VanceStory.GiftCount))
        {
            Mod.Log("Vance hangouts: no gift asked for, the pockets are full.");
            Notices.Send(Text.T("Mr. Vance"), Text.T("No room in your pockets."), null, 5f, false);
            return;
        }
        VanceStory.Request("gift", 0, (ok, reason) =>
        {
            if (!ok)
            {
                Mod.Warn("Vance hangouts: the host gave no gift (" + reason + ").");
                Notices.Send(Text.T("Mr. Vance"), Text.T(NoticeNoGift), null, 5f, false);
                return;
            }
            GiveGift();
        });
    }

    private static void GiveGift()
    {
        int count = VanceStory.GiftCount;
        for (int i = 0; i < count; i++)
        {
            string ware = MotelVanceWares.Ids[UnityEngine.Random.Range(0, MotelVanceWares.Ids.Length)];
            if (!VanceFavours.GiveOrHold(ware)) Mod.Error("Vance hangouts: the gift " + ware + " could not be put in the inventory; it is lost for today.");
            else Mod.Log("Vance hangouts: the daily gift is 1 x " + ware + " (" + (i + 1) + " of " + count + ").");
        }
    }

    private static int Stage(Hint kind) => Mod.Engine.GetFact(VanceStory.KeyHint(HintNames[(int)kind])).Value;

    private static string HintLine(Hint kind, int stage)
    {
        var lines = HintLines[(int)kind];
        return Text.T(lines[Math.Min(Math.Max(stage, 0), lines.Length - 1)]);
    }

    /// <summary>Forgets which hint the talk about to be built shows; called before every build.</summary>
    internal static void ClearPending()
    {
        Pending[0] = null;
        Pending[1] = null;
    }

    /// <summary>His line of the day when the quest has one: sleeping, hungry, or a hint of what is due. Null leaves him his general lines.</summary>
    internal static string? EntryLine(bool track = true)
    {
        _track = track;
        _slot = 0;
        if (track) Pending[0] = null;
        if (!VanceStory.RentTold) return null;
        if (VanceStory.Asleep) return Text.T(LineAsleep);
        string? demand = VanceFavours.DemandLine();
        if (demand != null) return demand;
        return DueHint();
    }

    // The hint for what blocks the story now: the talk, then the harvest, then a missed call. Day lines count up with the
    // number of times they were given; at night the last stage stands.
    private static string? DueHint()
    {
        bool night = VanceStory.Night();
        int due = VanceStory.DueTalk();
        if (due > 0 && !VanceStory.TalkedTonight() && !VanceStory.HeardBy(due, Me))
            return Staged(Hint.Talk, night);
        if (VanceStory.Chapter == 2 && !VanceStory.Has(VanceStory.Milestone.Harvest))
            return Staged(Hint.Harvest, night);
        if (VanceQuest.Active && !night && Stage(Hint.Call) > 0 && !VanceQuest.Answered())
            return HintLine(Hint.Call, Stage(Hint.Call) >= 3 ? 2 : 0);
        return null;
    }

    private static string Staged(Hint kind, bool night)
    {
        int last = HintLines[(int)kind].Length - 1;
        if (night) return HintLine(kind, last);
        int stage = Math.Min(Stage(kind), last);
        if (_track) Pending[_slot] = (kind, stage);
        return HintLine(kind, stage);
    }

    /// <summary>The line of the "Show him the mix" answer: the order hint for a wrong mix, "Tonight." or "Not yet." for the right one.</summary>
    internal static string MixLine(VanceQuest.Mix mix)
    {
        _track = true;
        _slot = 1;
        Pending[1] = null;
        if (mix == VanceQuest.Mix.Wrong)
        {
            int stage = Math.Min(Stage(Hint.Order), HintLines[(int)Hint.Order].Length - 1);
            Pending[1] = (Hint.Order, stage);
            return HintLine(Hint.Order, stage);
        }
        if (VanceStory.Has(VanceStory.Milestone.Tonight) || TonightReady()) return Text.T(LineTonight);
        string? hint = null;
        bool night = VanceStory.Night();
        int due = VanceStory.DueTalk();
        if (due > 0 && !VanceStory.TalkedTonight() && !VanceStory.HeardBy(due, Me)) hint = Staged(Hint.Talk, night);
        else if (VanceStory.Chapter == 2 && !VanceStory.Has(VanceStory.Milestone.Harvest)) hint = Staged(Hint.Harvest, night);
        return hint == null ? Text.T(VanceQuest.LineNotYet) : Text.T(VanceQuest.LineNotYet) + " " + hint;
    }

    /// <summary>One of his answers was shown: the host counts the hint it held.</summary>
    internal static void AnswerShown(int slot)
    {
        if (Pending[slot] is not { } pending) return;
        Pending[slot] = null;
        int arg = (int)pending.Kind * 10 + pending.Stage;
        VanceStory.Request("hint", arg, (ok, reason) =>
        {
            if (!ok) Mod.Warn("Vance hangouts: the " + pending.Kind + " hint (stage " + pending.Stage + ") was not counted: " + reason + ".");
        });
    }

    /// <summary>The right mix was shown and nothing is due: the host marks "Tonight.".</summary>
    internal static void MixShownRight()
    {
        if (VanceStory.Has(VanceStory.Milestone.Tonight)) return;
        if (!TonightReady())
        {
            Mod.Log("Vance hangouts: the right mix was shown, but something is due first (milestones " + VanceStory.Done + ").");
            return;
        }
        VanceStory.Request("tonight", 0, (ok, reason) =>
        {
            if (!ok) Mod.Warn("Vance hangouts: 'Tonight.' was not recorded: " + reason + ".");
        });
    }

    /// <summary>Changes whenever his offers or his line of the day change, so his talk is rebuilt before the player presses the key.</summary>
    internal static int TalkKey()
    {
        if (Time.unscaledTime < _nextKey) return _cachedKey;
        _nextKey = Time.unscaledTime + .5f;
        int key = 0;
        try
        {
            if (VanceStory.RentTold)
            {
                key = 1;
                if (VanceStory.Asleep) key |= 2;
                if (GiftAvailable()) key |= 4;
                key |= VanceFavours.TalkKey() << 3;
                string? line = EntryLine(track: false);
                key = HashCode.Combine(key, line ?? "");
            }
        }
        catch (Exception error) { Mod.Warn("Vance hangouts: his talk key could not be read: " + error.Message); }
        _cachedKey = key;
        return key;
    }

    // ---- the morning (host) -----------------------------------------------------------------------------------------

    internal static void SleepEnded()
    {
        if (!NativeBus.IsHost) return;
        // The 3:33 call that nobody picked up: the first miss is his line, the second is a text, the third his last line.
        if (VanceQuest.Active && (VanceQuest.Flags & VanceQuest.FlyerTaken) != 0)
        {
            var upgrade = Mod.Engine.GetUpgrade(MotelDefinition.BaseId, MotelDefinition.TunnelIds[2]);
            if (upgrade.SeenBy.Count == 0)
            {
                int missed = Math.Min(3, Stage(Hint.Call) + 1);
                if (VanceStory.HostSet(VanceStory.KeyHint("call"), missed, "the call at 3:33 went unanswered") && missed == 2)
                    MotelVance.SendText(HintLines[(int)Hint.Call][1], "the second hint of the missed call");
            }
            else Mod.Log("Vance hangouts: the call was answered; no missed-call hint.");
        }
    }

    internal static void Reset()
    {
        if (_seat != null) Object.Destroy(_seat);
        _seat = null;
        _seatTalk = null;
        _asking = false;
        ClearPending();
        _offers = new List<Offer>();
        _cachedKey = 0;
        _nextKey = _nextSlow = 0f;
        VanceScene.Reset();
        VanceSounds.Reset();
    }

    internal static string Describe() =>
        "hangout: talk for " + Me + " now " + TalkFor(Me) + ", due " + VanceStory.DueTalk() + ", talked tonight " + VanceStory.TalkedTonight()
        + ", gift " + (GiftAvailable() ? "ready" : "taken today") + ", hints talk " + Stage(Hint.Talk) + " harvest " + Stage(Hint.Harvest) + " call " + Stage(Hint.Call)
        + " order " + Stage(Hint.Order) + " donna " + Mod.Engine.GetFact(VanceStory.KeyHint("donna")).Value + ", seat " + (_seat != null ? "built" : "not built") + ", " + VanceScene.Describe();

#if DEBUG
    // baseddiag site=motelroom hangout [status | sit | play <1-6> | gift | hint <talk|harvest|call|order|donna> [stage] | line | mixline <right|wrong> | donna | marks | tonight | morning | asleep <0|1> | nextnight | reset | mark <milestone> | chapter <0-5>]
    internal static string Debug(List<string> args)
    {
        string sub = args.Count > 1 ? args[1].ToLowerInvariant() : "status";
        switch (sub)
        {
            case "status":
                return Describe();
            case "sit":
                Sit("console");
                return "hangout sit: " + Describe();
            case "play":
            {
                if (args.Count < 3 || !int.TryParse(args[2], out int talk) || talk < 1 || talk > 6) throw new ArgumentException("hangout play <1-6>");
                return "hangout play " + talk + ": " + (Play(talk) ? "started" : "not started");
            }
            case "gift":
                AskGift();
                return "hangout gift: asked";
            case "line":
                return "hangout line: entry '" + (EntryLine() ?? "none") + "', pending " + (Pending[0] is { } p ? p.Kind + " " + p.Stage : "none");
            case "hint":
            {
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can set a hint stage.");
                if (args.Count < 3) throw new ArgumentException("hangout hint <talk|harvest|call|order|donna> [stage]");
                int stage = args.Count > 3 && int.TryParse(args[3], out int s) ? s : 0;
                VanceStory.HostSet(VanceStory.KeyHint(args[2].ToLowerInvariant()), stage, "console");
                return "hangout hint " + args[2] + " = " + stage + ": " + Describe();
            }
            case "marks":
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can clear the marks.");
                for (int talk = 1; talk <= 6; talk++) Mod.Engine.MarkFact(VanceStory.KeyTalk(talk), "", reset: true);
                Mod.Changed();
                return "hangout marks: every player's heard-marks are cleared, the milestones stay: " + Describe();
            case "tonight":
                VanceQuest.MixShown();
                return "hangout tonight: the mix was shown";
            case "free":
            {
                // Whether the player can walk and look right now, and what holds them if not.
                var cam = PlayerSingleton<PlayerCamera>.Instance;
                var open = new List<string>();
                foreach (var element in cam.activeUIElements) open.Add(element);
                return "hangout free: move " + PlayerSingleton<PlayerMovement>.Instance.CanMove + ", look " + cam.CanLook + ", mouse " + Cursor.lockState + ", open [" + string.Join(", ", open) + "], " + VanceScene.Describe();
            }
            case "morning":
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host runs a morning.");
                VanceStory.SleepEnded();
                SleepEnded();
                VanceFavours.SleepEnded();
                return "hangout morning: the host's morning steps ran: " + VanceStory.Describe();
            case "asleep":
            {
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can put him to sleep.");
                bool on = args.Count > 2 && args[2] == "1";
                VanceStory.HostSet(VanceStory.KeyAsleep, on ? Math.Max(0, VanceStory.Day) + 1 : 0, "console");
                return "hangout asleep " + (on ? "on" : "off") + ": " + Describe();
            }
            case "nextnight":
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can start a new night.");
                VanceStory.HostSet(VanceStory.KeyTalkNight, 0, "console: the next night");
                return "hangout nextnight: " + Describe();
            case "mixline":
            {
                string which = args.Count > 2 ? args[2].ToLowerInvariant() : "right";
                string line = MixLine(which == "wrong" ? VanceQuest.Mix.Wrong : VanceQuest.Mix.Right);
                return "hangout mixline " + which + ": '" + line + "', pending " + (Pending[1] is { } m ? m.Kind + " " + m.Stage : "none");
            }
            case "donna":
            {
                // One staged text of Donna's missed nights, without a sleep: the same function the night uses.
                var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == MotelDefinition.BaseId) ?? throw new InvalidOperationException("The motel site is not registered.");
                var followUp = site.FollowUp(MotelDefinition.CellarId) ?? throw new InvalidOperationException("The cellar has no follow-up.");
                string text = Secrets.NextMissedStage(site.Base.Id + "/" + MotelDefinition.CellarId, followUp);
                if (text.Length > 0) Secrets.VendorText(site, text, "missed-night notice (console)");
                return "hangout donna: " + (text.Length > 0 ? "sent '" + text + "'" : "silent");
            }
            case "reset":
            {
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can reset the hangouts.");
                foreach (string kind in HintNames.Append("donna")) VanceStory.HostSet(VanceStory.KeyHint(kind), 0, "console reset");
                VanceStory.HostSet(VanceStory.KeyGift(Me), 0, "console reset");
                for (int talk = 1; talk <= 6; talk++) Mod.Engine.MarkFact(VanceStory.KeyTalk(talk), "", reset: true);
                VanceStory.HostSet(VanceStory.KeyTalkNight, 0, "console reset");
                if (args.Count > 2 && args[2] == "all")
                {
                    // Back to a story that has not started: no milestones, chapter 0, nothing fed, no nails.
                    foreach (string key in new[] { VanceStory.KeyMilestones, VanceStory.KeyChapter, VanceStory.KeyTrash, VanceStory.KeyAsleep, VanceFavours.KeyNailsDay, VanceStory.KeyChoice, VanceTrips.KeyRobesDay })
                        VanceStory.HostSet(key, 0, "console reset all");
                }
                Mod.Changed();
                return "hangout reset: " + Describe();
            }
            case "mark":
            {
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can mark a milestone.");
                if (args.Count < 3 || !Enum.TryParse(args[2], true, out VanceStory.Milestone milestone) || milestone == VanceStory.Milestone.None)
                    throw new ArgumentException("hangout mark <" + string.Join("|", Enum.GetNames(typeof(VanceStory.Milestone)).Skip(1)) + ">");
                VanceStory.HostMark(milestone, "console");
                return "hangout mark " + milestone + ": " + VanceStory.Describe();
            }
            case "chapter":
            {
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host can set the chapter.");
                if (args.Count < 3 || !int.TryParse(args[2], out int chapter) || chapter < 0 || chapter >= VanceStory.Chapters) throw new ArgumentException("hangout chapter <0-5>");
                VanceStory.HostSet(VanceStory.KeyChapter, chapter, "console");
                return "hangout chapter " + chapter + ": " + VanceStory.Describe();
            }
            default:
                throw new ArgumentException("hangout [status | sit | play <1-6> | gift | hint <kind> [stage] | line | reset | mark <milestone> | chapter <0-5>]");
        }
    }
#endif
}
