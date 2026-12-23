using Based.Core;
using Based.Runtime;
using DooDesch.Transition;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The Vigil trips (quest "Room One", chapters 3 to 5): under Vigil at night glowing tally marks lead the tripping player to the
// trip's entrance (VanceTripPath); there the eyes close and open in the Vance world (VanceTripWorld, built by VanceTripMotel,
// VanceTripTown and VanceTripChurch); the trip ends at its exit or when the effect runs out, and the player wakes.
//
// Which trip: VanceStory.StoryTrip() (1 to 3). With no story trip open and the trips repeatable, a replay: the motel corridor
// with its rooms shuffled, or the toy town for a player who carries the tooth, waking at a random spot. The finale never
// comes again. Every peer builds its own world; trippers on one night build the same one (same slot, same seed) and meet
// in it. The host owns the outcome: "polaroid" (the first wake on Vance's mattress), "trip" (a finished story trip 1 or 2)
// and "choice" (the finale; the first chooser decides for the world).
internal static class VanceTrips
{
    // Player-visible lines.
    internal const string SpeakerVance = "Mr. Vance", SpeakerDonna = "Donna";
    internal const string LineCounted = "You were gone six minutes. I counted.";
    internal const string PolaroidTitle = "Polaroid";
    internal const string PolaroidBody = "You, asleep on his mattress.\nDay {0}.";

    internal const string KeyRobesDay = "vance.robesday";
    internal static string KeyPolaroidDay(string playerId) => "vance.polaroid." + playerId;

    // The tooth from "Feed him trash" (VanceFavours); the trips only read it by id.
    internal const string ToothId = "based_vance_tooth";
    private const string TransitionKey = "Based.VanceTrip";

    internal enum Phase { Idle, Closing, Inside, Waking }

    // Bin: the skip bin behind Hyland Medical, where the King throws whoever he caught (VanceThroneTrip). Manhole: a street
    // manhole, for whoever got away from him. Circle: the burnt circle in the Barn's nave (BarnOffering).
    internal enum Wake { Entrance, Mattress, Roof, Dumpster, Porch, Grate, Bin, Manhole, Circle }

    /// <summary>The throne bad trip runs as trip 4: its own world slot, no story milestone, no entrance on the path.</summary>
    internal const int ThroneTrip = 4;

    /// <summary>The offering in the Barn runs as trip 5: Daily Bread leads into it, not the Vigil (BarnOffering).</summary>
    internal const int OfferingTrip = 5;

    // Surface spots to wake at (feet), with the facing.
    private static readonly Dictionary<Wake, (Vector3 At, float Yaw)> Spots = new()
    {
        [Wake.Roof] = (new Vector3(-70.2f, 6.1f, 84.2f), 90f),
        [Wake.Dumpster] = (new Vector3(-71.12f, .45f, 79.79f), 90f),
        // Beside the round table and chairs east of Donna's office.
        [Wake.Porch] = (new Vector3(-56.5f, .3f, 73.4f), 250f),
        [Wake.Grate] = (new Vector3(-51.5f, .15f, 93.1f), 180f),
    };

    // The covers in the streets; the player stands beside one, looking away from it.
    private static readonly Vector3[] Covers = { new(30f, .1f, 86f), new(52.5f, .1f, 52.5f), new(.5f, .1f, 52.5f), new(-51.5f, .1f, 91.5f) };

    private static Phase _phase = Phase.Idle;
    // Set when a trip ends; the entrances stay shut until the player is RearmDistance away from all of them.
    private static bool _rearm;
    private const float RearmDistance = 4f;
    // A refused screen transition (another one still runs) is tried again from this time on, not every frame.
    private static float _retryAt;
    private static int _trip, _seed, _entrance;
    private static bool _replay, _finished;
    private static Wake _wake;
    private static float _minutes;
    private static int _lastTime = -1;
    private static float _phaseAt;
    private static readonly List<Action> Animations = new();

    internal static Phase Now => _phase;

    /// <summary>Debug: counts as under Vigil without taking the mix (the console has no way to consume a product).</summary>
    internal static bool ForceVigil;

    /// <summary>True while this peer's player is under Vigil (the right mix), or the debug switch says so.</summary>
    internal static bool Vigil() => ForceVigil || _phase == Phase.Inside && _trip != OfferingTrip || VanceQuest.UnderVigil();
    internal static int Trip => _trip;
    internal static bool Replay => _replay;

    /// <summary>Registers a per-frame action of the open world (a bobbing head, a mouth); cleared with the world.</summary>
    internal static void Animate(Action step) => Animations.Add(step);

    // ---------------------------------------------------------------------------------------------------------------
    // Host
    // ---------------------------------------------------------------------------------------------------------------

    internal static void Listen()
    {
        VanceStory.Handle("polaroid", HostPolaroid);
        VanceStory.Handle("trip", HostTrip);
        VanceStory.Handle("choice", HostChoice);
        VanceThroneTrip.Listen();
        VanceBreach.Listen();
        foreach (var entrance in VanceTripPath.Entrances) VanceJournal.Points["trip" + entrance.Trip] = entrance.Stand;
    }

    private static (bool, string) HostPolaroid(int peer, string playerId, int arg)
    {
        if (!VanceStory.Has(VanceStory.Milestone.Tonight)) return (false, "no trip was open");
        var mark = Mod.Engine.SetFact(KeyPolaroidDay(playerId), Math.Max(0, VanceStory.Day));
        if (!mark.Applied && mark.Reason != "unchanged") Mod.Warn("Vance trips: the polaroid day for " + playerId + " was not stored: " + mark.Reason + ".");
        else Mod.Changed();
        bool first = !VanceStory.Has(VanceStory.Milestone.Polaroid);
        if (first && !VanceStory.HostMark(VanceStory.Milestone.Polaroid, "the first wake on his mattress (" + playerId + ")")) return (false, "not recorded");
        return (true, first ? "first polaroid" : "another polaroid");
    }

    private static (bool, string) HostTrip(int peer, string playerId, int arg)
    {
        var milestone = arg switch { 1 => VanceStory.Milestone.Trip1, 2 => VanceStory.Milestone.Trip2, _ => VanceStory.Milestone.None };
        if (milestone == VanceStory.Milestone.None) return (false, "trip " + arg + " is not finished this way");
        if (VanceStory.Has(milestone)) return (true, "trip " + arg + " was finished before");
        if (VanceStory.StoryTrip() != arg) return (false, "trip " + arg + " is not the open story trip (" + VanceStory.StoryTrip() + ")");
        return VanceStory.HostMark(milestone, "story trip " + arg + " finished by " + playerId) ? (true, "trip " + arg + " finished") : (false, "not recorded");
    }

    private static (bool, string) HostChoice(int peer, string playerId, int arg)
    {
        if (arg != 1 && arg != 2) return (false, "choice " + arg + " is unknown");
        if (VanceStory.Chosen != VanceStory.Choice.None) return (true, "chosen before: " + VanceStory.Chosen);
        if (VanceStory.StoryTrip() != 3) return (false, "the finale is not open (story trip " + VanceStory.StoryTrip() + ")");
        var choice = (VanceStory.Choice)arg;
        if (!VanceStory.HostSet(VanceStory.KeyChoice, arg, "the finale's choice by " + playerId)) return (false, "not recorded");
        VanceStory.HostMark(VanceStory.Milestone.Trip3, "the finale chosen by " + playerId + ": " + choice);
        if (choice == VanceStory.Choice.WakeThem) VanceStory.HostSet(KeyRobesDay, Math.Max(1, VanceStory.Day), "the robes lie in the sewer from the next morning");
        else VanceStory.HostSet(VanceStory.KeyAsleep, Math.Max(1, VanceStory.Day), "Mr. Vance sleeps tonight");
        return (true, "chosen: " + choice);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Every frame
    // ---------------------------------------------------------------------------------------------------------------

    private static float _health = -1f;
#if DEBUG
    private static float _lost, _lostAt;
#endif

    /// <summary>
    /// Logs every loss of health while a trip runs, with where the player was: nothing in a trip hurts on purpose, so
    /// a death in the Vance world must leave a line that says when it happened.
    /// </summary>
    private static void WatchHealth()
    {
        var health = Player.Local?.Health;
        if (health == null) { _health = -1f; return; }
        float now = health.CurrentHealth;
        if (_phase != Phase.Idle && _health >= 0f && now < _health - .01f)
            Mod.Warn("Vance trips: the player lost " + (_health - now).ToString("0.#") + " health in phase " + _phase + " (now " + now.ToString("0.#")
                + (health.IsAlive ? "" : ", dead") + ") at " + Player.Local!.transform.position.ToString("F1") + ".");
#if DEBUG
        // Outside a trip a slow loss (a deadly effect, a fight) is summed up and reported about once a second.
        if (_phase == Phase.Idle && _health >= 0f && now < _health - .001f) _lost += _health - now;
        if (_lost > 0f && (Time.unscaledTime >= _lostAt || !health.IsAlive))
        {
            Mod.Log("Vance trips: the player lost " + _lost.ToString("0.#") + " health outside a trip (now " + now.ToString("0.#") + (health.IsAlive ? "" : ", dead")
                + ", deadly effect " + health.AfflictedWithLethalEffect + ") at " + Player.Local!.transform.position.ToString("F1") + ".");
            _lost = 0f;
            _lostAt = Time.unscaledTime + 1f;
        }
#endif
        _health = now;
    }

    internal static void Tick()
    {
        VanceJuice.Tick();
        VanceTripUi.Tick();
        VanceFeeding.Tick();
        VanceTripPath.Tick(_phase == Phase.Idle && PathWanted(), VanceFeeding.Calling);
        VanceTripSleepwalkers.Tick();
        VanceTripGags.Tick();
        VanceBadTrip.Tick();
        VanceThroneTrip.Tick();
        PollPolaroid();
        CountMinutes();
        WatchHealth();
        switch (_phase)
        {
            case Phase.Idle:
                if (_rearm)
                {
                    // Waking at an entrance must not swallow the player straight back: it takes them again only once
                    // they have walked away from it.
                    if (!VanceTripPath.Near(RearmDistance)) { _rearm = false; Mod.Log("Vance trips: the entrances take the player again (walked away)."); }
                }
                else if (Time.unscaledTime >= _retryAt && PathWanted() && VanceTripPath.AtEntrance(out int entrance)) Begin(entrance, "the player reached the entrance");
                break;
            case Phase.Inside:
                for (int i = Animations.Count - 1; i >= 0; i--)
                {
                    try { Animations[i](); }
                    catch (Exception error)
                    {
                        Mod.Warn("Vance trips: an animation of the world failed and stops: " + error.Message);
                        Animations.RemoveAt(i);
                    }
                }
                // A trip ends at its own exit only: running out of Vigil or of the night does not cut it short.
                if (!VanceTripWorld.Inside) WakeAtOnce("the player is no longer in the world");
                break;
            case Phase.Closing when Time.unscaledTime - _phaseAt > 12f:
                Mod.Warn("Vance trips: the eyes never finished closing; the trip is dropped.");
                Drop("transition stuck");
                break;
        }
        VanceTripWake.Tick();
    }

    internal static void LateTick()
    {
        VanceTripWorld.LateTick();
        // Before the gags: a head hidden inside Mr. Vance's stays hidden.
        VanceBadTrip.LateTick();
        VanceTripGags.LateTick();
        VanceJuice.LateTick();
        VanceLamp.LateTick();
    }

    /// <summary>True while the eyes close or open between two worlds.</summary>
    internal static bool Fading => _phase is Phase.Closing or Phase.Waking;

    /// <summary>Whether the tally path shows for this peer's player now, and so whether an entrance can take them.</summary>
    internal static bool PathWanted()
    {
        if (!Vigil() || !VanceStory.Night()) return false;
        // The way opens when the mix takes hold, not while it still goes down.
        if (VanceQuest.Swallowing || VanceScene.Active) return false;
        return VanceStory.StoryTrip() > 0 || VanceStory.TripsRepeatable;
    }

    /// <summary>The trip a Vigil night leads to now: (trip, replay).</summary>
    internal static (int Trip, bool Replay) Planned()
    {
        int story = VanceStory.StoryTrip();
        if (story > 0) return (story, false);
        if (!VanceStory.TripsRepeatable) return (0, false);
        int night = Math.Max(1, VanceStory.NightId());
        bool town = CarriesTooth() && new System.Random(night * 31 + 7).Next(2) == 0;
        return (town ? 2 : 1, true);
    }

    /// <summary>The entrance the path leads to: the story trip's own, or for a replay one picked by the night.</summary>
    internal static int PlannedEntrance()
    {
        var plan = Planned();
        if (plan.Trip == 0) return 0;
        if (!plan.Replay) return plan.Trip;
        return 1 + new System.Random(Math.Max(1, VanceStory.NightId()) * 17 + 3).Next(3);
    }

    internal static bool CarriesTooth()
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return false;
        var slots = PlayerSingleton<PlayerInventory>.Instance.hotbarSlots;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i]?.ItemInstance?.ID == ToothId) return true;
        return false;
    }

    private static void CountMinutes()
    {
        if (!NetworkSingleton<TimeManager>.InstanceExists) return;
        int time = NetworkSingleton<TimeManager>.Instance.CurrentTime;
        if (_lastTime >= 0 && time != _lastTime && _phase == Phase.Inside)
        {
            int before = _lastTime / 100 * 60 + _lastTime % 100, now = time / 100 * 60 + time % 100;
            int delta = (now - before + 1440) % 1440;
            if (delta < 600) _minutes += delta;
        }
        _lastTime = time;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Going in
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The throne takes the player: the eyes close and the trash cathedral opens.</summary>
    internal static bool BeginThrone(string why) => Begin(0, why, ThroneTrip);

    /// <summary>The bread takes the player: the eyes close and the Barn's church of 1971 opens.</summary>
    internal static bool BeginOffering(string why, bool again) => Begin(0, why, OfferingTrip, again);

    // Where a trip that cannot finish puts the player back: its entrance, the front of the throne for the throne trip.
    private static (Vector3 Stand, float Yaw) EntranceStand()
    {
        if (_trip == OfferingTrip) return (Barn.BarnOffering.Stand, Barn.BarnOffering.StandYaw);
        if (_trip == ThroneTrip || _entrance == 0) return (VanceThroneTrip.ThroneStand, VanceThroneTrip.ThroneYaw);
        var entrance = VanceTripPath.Of(_entrance);
        return (entrance.Stand, entrance.Yaw);
    }

    /// <summary>Starts the trip through an entrance: the eyes close, the world is built, the player is put in.</summary>
    internal static bool Begin(int entrance, string why, int forceTrip = 0, bool forceReplay = false)
    {
        if (_phase != Phase.Idle)
        {
            Mod.Log("Vance trips: begin ignored (" + why + "), the phase is " + _phase + ".");
            return false;
        }
        var plan = forceTrip > 0 ? (forceTrip, forceReplay) : Planned();
        if (plan.Item1 == 0)
        {
            Mod.Log("Vance trips: no trip is open (" + why + ").");
            return false;
        }
        _trip = plan.Item1;
        _replay = plan.Item2;
        _entrance = entrance;
        _seed = _replay ? Math.Max(1, VanceStory.NightId()) * 7919 + _trip : _trip * 1000;
        _minutes = 0f;
        _finished = false;
        _phase = Phase.Closing;
        _phaseAt = Time.unscaledTime;
        Mod.Log("Vance trips: trip " + _trip + (_trip == ThroneTrip ? " (the throne)" : _trip == OfferingTrip ? " (the offering" + (_replay ? ", again)" : ")") : _replay ? " (replay, seed " + _seed + ")" : " (story)") + " begins at entrance " + entrance + " (" + why + ").");
        VanceQuestUi.Whisper();
        bool started = ScreenTransition.Play(new TransitionRequest
        {
            Mechanism = VeilMode.EyelidsAndBlack,
            CloseSeconds = 2.2f,
            OpenSeconds = 1.6f,
            HoldSeconds = .8f,
            LockMovement = true,
            LockCamera = true,
            Key = TransitionKey,
            DuringBlack = GoIn,
            // The offering opens and shuts the eyes itself.
            KeepClosedAfter = () => _phase == Phase.Inside && _trip == OfferingTrip,
        });
        if (!started)
        {
            Mod.Warn("Vance trips: the eyes could not close, another screen transition runs; the entrance tries again in 2 s.");
            _phase = Phase.Idle;
            _trip = 0;
            _retryAt = Time.unscaledTime + 2f;
            return false;
        }
        VanceJuiceMoments.Suck(2.2f);
        return true;
    }

    private static void GoIn()
    {
        try
        {
            Animations.Clear();
            var spawn = BuildWorld();
            if (!VanceTripWorld.Enter(spawn.At, spawn.Yaw))
            {
                Drop("the player could not be put in");
                return;
            }
            _phase = Phase.Inside;
            _phaseAt = Time.unscaledTime;
            VanceTripPath.Clear("the trip began");
            VanceJuiceMoments.Land(.8f);
        }
        catch (Exception error)
        {
            Mod.Error("Vance trips: building the world failed: " + error);
            Drop("build error");
        }
    }

    private static (Vector3 At, float Yaw) BuildWorld()
    {
        var rng = new System.Random(_seed);
        // Each kind of world has its own slot: the story trips 1 to 3, the motel replay 4, the town replay 5, the throne 6.
        // Trippers on one night who planned the same world build it alike in one slot and meet there; two different worlds
        // never share coordinates, so nobody walks through rooms only the other one sees.
        int slot = _replay ? 3 + _trip : _trip;
        switch (_trip)
        {
            case ThroneTrip:
            {
                VanceQuestThrone.HandOver();
                var root = VanceTripWorld.Open(VanceThroneTrip.Slot, "cathedral", VanceThroneTrip.Look);
                var local = VanceThroneTrip.Build(root, rng);
                _wake = Wake.Bin;
                return (root.TransformPoint(local.At), local.Yaw);
            }
            case OfferingTrip:
            {
                if (Player.Local != null) Player.Local.ClearProduct();
                var root = VanceTripWorld.Open(Barn.BarnOfferingTrip.Slot, "barn-church", Barn.BarnOfferingTrip.Look);
                var local = Barn.BarnOfferingTrip.Build(root, rng, _replay);
                _wake = _replay ? Wake.Circle : Wake.Mattress;
                return (root.TransformPoint(local.At), local.Yaw);
            }
            case 2:
            {
                var root = VanceTripWorld.Open(slot, _replay ? "toy-town-replay" : "toy-town", VanceTripTown.Look);
                var local = VanceTripTown.Build(root, rng, _replay);
                _wake = (Wake)(2 + rng.Next(4));
                return (root.TransformPoint(local.At), local.Yaw);
            }
            case 3:
            {
                var root = VanceTripWorld.Open(slot, "church", VanceTripChurch.Look);
                var local = VanceTripChurch.Build(root, rng);
                _wake = Wake.Entrance;
                return (root.TransformPoint(local.At), local.Yaw);
            }
            default:
            {
                var root = VanceTripWorld.Open(slot, _replay ? "motel-replay" : "motel", VanceTripMotel.Look);
                var local = VanceTripMotel.Build(root, rng, _replay);
                _wake = _replay ? (Wake)(1 + rng.Next(5)) : Wake.Mattress;
                return (root.TransformPoint(local.At), local.Yaw);
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Coming out
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>The trip's exit was reached (rent paid, the hall heard, the choice made): the player wakes at the planned spot.</summary>
    internal static void Finish(string why)
    {
        if (_phase != Phase.Inside)
        {
            Mod.Log("Vance trips: finish ignored (" + why + "), the phase is " + _phase + ".");
            return;
        }
        _finished = true;
        if (!_replay && _trip <= 2)
        {
            int trip = _trip;
            VanceStory.Request("trip", trip, (ok, reason) =>
            {
                if (ok) Mod.Log("Vance trips: the host recorded story trip " + trip + ": " + reason + ".");
                else Mod.Warn("Vance trips: the host did not record story trip " + trip + ": " + reason + ".");
            });
        }
        if (_trip == OfferingTrip) Barn.BarnOffering.Offered();
        Out(why, slow: true);
    }

    /// <summary>The running trip wakes somewhere else than planned; set before Finish.</summary>
    internal static void WakeAt(Wake wake) => _wake = wake;

    /// <summary>The trip ends without its exit (the effect ran out): the player wakes at once where the trip began.</summary>
    internal static void WakeAtOnce(string why)
    {
        if (_phase != Phase.Inside) return;
        _wake = _trip == ThroneTrip ? VanceThroneTrip.CutOff() : _trip == OfferingTrip ? Wake.Circle : Wake.Entrance;
        Out(why, slow: false);
    }

    private static void Out(string why, bool slow)
    {
        _phase = Phase.Waking;
        _phaseAt = Time.unscaledTime;
        var wake = _wake;
        bool story = !_replay && _trip == 1 && _finished;
        Mod.Log("Vance trips: trip " + _trip + " ends (" + why + "); waking at " + wake + (story ? " with the polaroid" : "") + ".");
        bool started = ScreenTransition.Play(new TransitionRequest
        {
            Mechanism = VeilMode.EyelidsAndBlack,
            CloseSeconds = slow ? 1.8f : .6f,
            OpenSeconds = 2.4f,
            HoldSeconds = slow ? 1.2f : .4f,
            LockMovement = true,
            LockCamera = true,
            Key = TransitionKey,
            DuringBlack = () => { Arrive(wake, story); VanceJuiceMoments.Wake(slow ? 1.2f : .4f); },
        });
        if (!started)
        {
            Mod.Warn("Vance trips: the wake transition could not start; the player is moved out at once.");
            Arrive(wake, story);
        }
    }

    // The solid surface under a wake spot (a roof, a bin lid, a porch deck); the spot as written when nothing is hit.
    private static Vector3 Ground(Vector3 at)
    {
        var hits = Physics.RaycastAll(at + Vector3.up * 2.5f, Vector3.down, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (var hit in hits)
            if (hit.point.y > best && hit.point.y < at.y + 2.4f) best = hit.point.y;
        if (float.IsNegativeInfinity(best))
        {
            Mod.Warn("Vance trips: no ground under the wake spot " + at + "; the player is put there as written.");
            return at;
        }
        return new Vector3(at.x, best, at.z);
    }

    private static void Arrive(Vector3 at, float yaw, string where)
    {
        VanceTripWorld.Leave(at, yaw, "waking at " + where);
        VanceTripWorld.Close("the trip ended");
        VanceThroneTrip.Closed();
        Barn.BarnOfferingTrip.Closed();
        Animations.Clear();
        VanceTripUi.ClearLines();
    }

    private static void Arrive(Wake wake, bool story)
    {
        try
        {
            if (wake == Wake.Mattress)
            {
                Arrive(VanceTripWake.MattressStand, 0f, "Mr. Vance's mattress");
                VanceTripWake.Mattress(story, _trip == OfferingTrip ? Barn.BarnOffering.LineDream : null);
            }
            else if (wake == Wake.Circle) Arrive(Barn.BarnOffering.Stand, Barn.BarnOffering.StandYaw, "the burnt circle");
            else if (wake == Wake.Entrance)
            {
                var entrance = EntranceStand();
                Arrive(entrance.Stand, entrance.Yaw, "the entrance");
            }
            else if (wake == Wake.Bin)
            {
                var bin = VanceThroneTrip.Bin();
                Arrive(bin.Inside, bin.Yaw, "the skip bin");
                VanceThroneTrip.BinScene(bin.Inside);
            }
            else if (wake == Wake.Manhole)
            {
                var cover = Covers[UnityEngine.Random.Range(0, Covers.Length)];
                Arrive(Ground(cover + Vector3.forward * 1.6f), 0f, "a manhole at " + cover);
                VanceThroneTrip.Surfaced(cover);
            }
            else
            {
                var spot = Spots[wake];
                Arrive(Ground(spot.At), spot.Yaw, wake.ToString());
            }
            Mod.Log("Vance trips: awake at " + wake + ".");
        }
        catch (Exception error)
        {
            Mod.Error("Vance trips: waking failed: " + error);
            if (VanceTripWorld.Inside) VanceTripWorld.Leave(EntranceStand().Stand, 0f, "the wake failed");
        }
        finally
        {
            _phase = Phase.Idle;
            _trip = 0;
            _rearm = true;
        }
    }

    private static void Drop(string why)
    {
        Mod.Warn("Vance trips: the trip is dropped (" + why + ").");
        if (VanceTripWorld.Inside) VanceTripWorld.Leave(EntranceStand().Stand, 0f, why);
        VanceTripWorld.Close(why);
        VanceThroneTrip.Closed();
        if (_trip == OfferingTrip)
        {
            Barn.BarnOfferingTrip.Closed(dropped: true);
            Barn.BarnOffering.Dropped();
        }
        ScreenTransition.ForceReset(TransitionKey);
        Animations.Clear();
        _phase = Phase.Idle;
        _trip = 0;
        _rearm = true;
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The polaroid in the hand
    // ---------------------------------------------------------------------------------------------------------------

    private static void PollPolaroid()
    {
        VanceNapPhoto.Tick(VanceStory.Has(VanceStory.Milestone.Polaroid) && Mod.Engine.GetFact(KeyPolaroidDay(NativeBus.LocalPlayerId)).Value > 0);
        if (VanceQuestUi.ReaderOpen || VanceQuestUi.ClosedThisFrame) return;
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return;
        if (PlayerSingleton<PlayerInventory>.Instance.equippedSlot?.ItemInstance?.ID != VanceQuestItems.Polaroid) return;
        if (!GameInput.GetButtonDown(GameInput.ButtonCode.PrimaryClick) || GameInput.IsTyping) return;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || PlayerSingleton<PlayerCamera>.Instance.activeUIElements.Count > 0) return;
        if (VancePapers.WallAhead) return;
        ShowPolaroid();
    }

    private static void ShowPolaroid()
    {
        int day = Mod.Engine.GetFact(KeyPolaroidDay(NativeBus.LocalPlayerId)).Value;
        VanceQuestUi.ShowPhoto(VanceNapPhoto.Picture(), Text.T(PolaroidTitle), Text.T(PolaroidBody, day > 0 ? day : Math.Max(1, VanceStory.Day)));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Misc
    // ---------------------------------------------------------------------------------------------------------------

    internal static void SleepEnded()
    {
        VanceTripPath.Refresh("the morning");
    }

    internal static void Reset()
    {
        VanceTripWorld.Reset();
        VanceTripPath.Reset();
        VanceTripWake.Reset();
        VanceTripSleepwalkers.Reset();
        VanceTripUi.Reset();
        VanceTripKit.Reset();
        VanceThroneTrip.Reset();
        Barn.BarnOfferingTrip.Reset();
        VanceNapPhoto.Reset();
        VanceTripGags.Reset();
        VanceBadTrip.Reset();
        VanceJuice.Reset();
        VanceBreach.Reset();
        VanceLamp.Reset();
        ScreenTransition.ForceReset(TransitionKey);
        Animations.Clear();
        _phase = Phase.Idle;
        _trip = 0;
        _rearm = false;
        _lastTime = -1;
    }

    internal static string Describe()
    {
        var plan = Planned();
        return "trip: phase " + _phase + (_rearm ? " (entrances shut until the player walks away)" : "") + (_trip > 0 ? ", trip " + _trip + (_replay ? " replay" : " story") + ", " + _minutes.ToString("0") + " min in, wake " + _wake : "")
            + ", planned " + plan.Trip + (plan.Replay ? " replay" : "") + " via entrance " + PlannedEntrance() + ", path " + (PathWanted() ? "wanted" : "off")
            + " (vigil " + Vigil() + ", night " + VanceStory.Night() + "), tooth " + CarriesTooth() + ", choice " + VanceStory.Chosen
            + " | " + VanceTripWorld.Describe() + " | " + VanceTripPath.Describe() + " | " + VanceTripWake.Describe() + " | " + VanceTripSleepwalkers.Describe() + " | " + VanceThroneTrip.Describe() + " | " + VanceTripGags.Describe() + " | " + VanceBadTrip.Describe() + " | " + VanceTripKit.Describe();
    }

#if DEBUG
    // baseddiag site=motelroom trip [status | go <1|2|3> [replay] | path [on|off] | at <1|2|3> | wake [entrance|mattress|roof|dumpster|porch|grate] |
    // finish | choose <1|2> | pay | hall | polaroid | mattress [story] | vigil <on|off> | reset | sleepwalker <on|off> |
    // throne [status | sit | go | hold [off] | catch | timeout | exit | escape | take | note [close] | bin] | gags [on|off|status|hold [off]|goblin|congregation|equip <id>]]
    internal static string Debug(List<string> args)
    {
        string sub = args.Count > 1 ? args[1].ToLowerInvariant() : "status";
        switch (sub)
        {
            case "status":
                return Describe();
            case "sounds":
                return "trip sounds: " + Based.Runtime.GameSound.Report();
            case "go":
            {
                int trip = args.Count > 2 && int.TryParse(args[2], out int t) ? t : 1;
                bool replay = args.Count > 3 && args[3] == "replay";
                if (trip < 1 || trip > 3) throw new ArgumentException("trip go <1|2|3> [replay]");
                bool begun = Begin(Math.Min(trip, 3), "console", trip, replay);
                return "trip go " + trip + (replay ? " replay" : "") + ": " + (begun ? "the eyes close" : "refused") + "; " + Describe();
            }
            case "path":
            {
                string what = args.Count > 2 ? args[2] : "status";
                // trip path on [entrance] [seen] | off
                if (what is "on" or "off")
                {
                    VanceTripPath.Force = what == "on";
                    VanceTripPath.ForceTarget = what == "on" && args.Count > 3 && int.TryParse(args[3], out int lead) ? lead : 0;
                    VanceTripPath.ForceSeen = what == "on" && args.Contains("seen");
                }
                return "trip path: " + VanceTripPath.Describe();
            }
            // trip route <x y z x y z>: the way on foot between two feet positions. trip walk <metres>: onto the laid trail.
            case "route":
            {
                var n = args.Skip(2).Select(a => float.Parse(a, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                if (n.Length != 6) throw new ArgumentException("trip route <x y z x y z>");
                return VanceTripTrail.DebugRoute(new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5]));
            }
            case "walk":
                return VanceTripTrail.DebugWalk(args.Count > 2 ? float.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 0f);
            case "at":
            {
                int which = args.Count > 2 && int.TryParse(args[2], out int e) ? e : 1;
                var entrance = VanceTripPath.Of(which);
                VanceTripWorld.Put(entrance.Stand + (entrance.Stand - entrance.Mark).normalized * 2f, entrance.Yaw);
                return "trip at entrance " + which + ": the player stands 2 m before " + entrance.Stand;
            }
            case "wake":
            {
                string where = args.Count > 2 ? args[2] : "entrance";
                if (!Enum.TryParse(where, true, out Wake wake)) throw new ArgumentException("trip wake <entrance|mattress|roof|dumpster|porch|grate>");
                if (_phase != Phase.Inside) throw new InvalidOperationException("No trip runs (phase " + _phase + ").");
                _wake = wake;
                Out("console", slow: true);
                return "trip wake at " + wake;
            }
            case "juice":
                return VanceJuiceMoments.Debug(args.Skip(2).ToArray());
            case "lamp":
                return VanceLamp.Debug(args.Skip(2).ToArray());
            case "bad":
                return VanceBadTrip.Debug(args.Skip(2).ToArray());
            case "finish":
                Finish("console");
                return "trip finish: " + Describe();
            case "choose":
            {
                int choice = args.Count > 2 && int.TryParse(args[2], out int c) ? c : 1;
                VanceTripChurch.Choose(choice, "console");
                return "trip choose " + choice + " asked";
            }
            // trip motel <room|checkout> [in]: before or inside one of the corridor's doors.
            case "motel":
                return VanceTripMotel.DebugGo(args.Count > 2 ? args[2] : "", args.Count > 3 && args[3] == "in");
            case "pay":
                VanceTripMotel.Pay("console");
                return "trip pay: " + Describe();
            case "hall":
                VanceTripTown.OpenHall("console");
                return "trip hall: " + Describe();
            case "mattress":
                VanceTripWorld.Put(VanceTripWake.MattressStand, 0f);
                VanceTripWake.Mattress(args.Count > 2 && args[2] == "story");
                return "trip mattress scene: " + VanceTripWake.Describe();
            case "polaroid":
                if (args.Count > 2 && args[2] == "photo") return "trip " + VanceNapPhoto.DebugTake();
                if (args.Count > 2 && args[2] == "show") { ShowPolaroid(); return "trip polaroid shown"; }
                if (args.Count > 2 && args[2] == "close") { VanceQuestUi.CloseReader("console"); return "trip polaroid closed"; }
                VanceTripWake.GivePolaroid("console");
                return "trip polaroid asked";
            case "robes":
                if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host sets the robes' day.");
                VanceStory.HostSet(KeyRobesDay, Math.Max(1, VanceStory.Day - 1), "console: the robes are due now");
                VanceTripPath.Refresh("console robes");
                return "trip robes due: " + VanceTripPath.Describe();
            case "show":
                // show <path below Map/Hyland Point | item:id | clear>: a piece of the game alone in the dark, to look at.
                return "trip show: " + VanceTripPieces.Show(string.Join(" ", args.Skip(2)));
            case "look":
            {
                // look <r> <g> <b> [lamp factor]: tries a world's ambient light and scales its lamps, for setting the light by eye.
                float Number(int i, float fallback) => args.Count > i && float.TryParse(args[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float f) ? f : fallback;
                return VanceTripWorld.TryLook(new Color(Number(2, .2f), Number(3, .2f), Number(4, .2f)), Number(5, 1f));
            }
            case "face":
            {
                // face <x> <y> <z>: turns the player's own view to a point, so a test scene starts on what it is about.
                var spot = new float[3];
                for (int i = 0; i < 3; i++)
                    if (args.Count < i + 3 || !float.TryParse(args[i + 2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out spot[i]))
                        return "trip face needs three numbers: x y z";
                var view = Il2CppScheduleOne.PlayerScripts.PlayerCamera.Instance;
                if (view == null) return "trip face: no player camera yet";
                view.LookAt(new Vector3(spot[0], spot[1], spot[2]), .05f);
                return "trip face: looking at " + string.Join(" ", args.Skip(2).Take(3));
            }
            case "vigil":
                ForceVigil = args.Count > 2 && args[2] == "on";
                return "trip vigil forced " + ForceVigil;
            case "sleepwalker":
                VanceTripSleepwalkers.Preview = args.Count > 2 && args[2] == "on";
                return "trip sleepwalker preview " + VanceTripSleepwalkers.Preview;
            case "throne":
            {
                string what = args.Count > 2 ? args[2].ToLowerInvariant() : "status";
                switch (what)
                {
                    case "status":
                        return VanceThroneTrip.Describe() + " | " + VanceQuestThrone.Describe();
                    case "sit":
                        VanceTripWorld.Put(VanceThroneTrip.ThroneStand, VanceThroneTrip.ThroneYaw);
                        VanceQuestThrone.Sit("console");
                        return "trip throne sit: " + VanceQuestThrone.Describe();
                    case "go":
                        return "trip throne go: " + (BeginThrone("console") ? "the eyes close" : "refused") + "; " + Describe();
                    case "hold":
                        VanceThroneTrip.Hold = !(args.Count > 3 && args[3].Equals("off", StringComparison.OrdinalIgnoreCase));
                        return "trip throne hold: the King " + (VanceThroneTrip.Hold ? "stays on his throne" : "may chase again");
                    case "catch":
                    case "timeout":
                        return "trip throne " + what + ": " + (VanceThroneTrip.ForceEnd(what == "catch") ? "the chase ends" : "no chase runs");
                    case "exit":
                    case "escape":
                        return "trip throne " + what + ": " + VanceThroneTrip.DebugExit(what == "escape");
                    case "take":
                        VanceThroneTrip.TakeBack("console");
                        return "trip throne take asked";
                    case "bag":
                        if (args.Count > 3 && args[3].Equals("close", StringComparison.OrdinalIgnoreCase))
                            return "trip throne bag close: " + VanceThroneBags.Close("console");
                        return "trip throne bag: " + VanceThroneBags.Open("console") + "; " + VanceThroneBags.Describe();
                    case "givenote":
                        return "trip throne givenote: " + VanceThroneTrip.DebugGiveNote();
                    case "note":
                        if (args.Count > 3 && args[3].Equals("close", StringComparison.OrdinalIgnoreCase))
                        {
                            VanceQuestUi.CloseReader("console");
                            return "trip throne note closed";
                        }
                        VanceThroneTrip.ReadNote();
                        return "trip throne note read";
                    case "bin":
                    {
                        var bin = VanceThroneTrip.Bin();
                        VanceTripWorld.Put(bin.Inside, bin.Yaw);
                        VanceThroneTrip.BinScene(bin.Inside);
                        return "trip throne bin scene at " + bin.Inside;
                    }
                    default:
                        throw new ArgumentException("trip throne [status | sit | go | hold [off] | catch | timeout | exit | escape | take | note [close] | bin]");
                }
            }
            case "gags":
            {
                string what = args.Count > 2 ? args[2].ToLowerInvariant() : "status";
                if (what == "on") VanceTripGags.Force = true;
                else if (what == "off") VanceTripGags.Force = false;
                else if (what == "hold") VanceTripGags.Hold = !(args.Count > 3 && args[3].Equals("off", StringComparison.OrdinalIgnoreCase));
                else if (what == "goblin" || what == "congregation") return "trip gags " + what + ": " + VanceTripGags.Summon(what) + "; " + VanceTripGags.Describe();
                else if (what == "equip")
                {
                    // Equips the first hotbar slot holding the item (the console cannot press a hotbar key).
                    string id = args.Count > 3 ? args[3] : "baseballbat";
                    var inventory = PlayerSingleton<PlayerInventory>.Instance;
                    for (int i = 0; i < inventory.hotbarSlots.Count; i++)
                        if (inventory.hotbarSlots[i]?.ItemInstance?.ID == id)
                        {
                            MotelTunnel.DebugEquip(inventory, inventory.hotbarSlots[i]);
                            return "trip gags equip: slot " + i + " (" + id + ") equipped";
                        }
                    throw new InvalidOperationException("No hotbar slot holds " + id + ".");
                }
                return "trip gags: " + VanceTripGags.Describe();
            }
            case "reset":
                if (_phase == Phase.Inside || VanceTripWorld.Inside) Drop("console reset");
                VanceTripPath.Force = VanceTripPath.ForceSeen = false;
                VanceTripPath.ForceTarget = 0;
                VanceTripGags.Force = false;
                VanceThroneTrip.Hold = false;
                VanceTripGags.Hold = false;
                ForceVigil = false;
                VanceBadTrip.Force = false;
                VanceFeeding.Reset();
                VanceScene.Reset();
                if (Player.Local != null) Player.Local.ClearProduct();
                VanceTripPath.Refresh("console reset");
                return "trip reset: " + Describe();
            default:
                throw new ArgumentException("trip [status | bad <sub> | go <1|2|3> [replay] | path [on|off] | at <1|2|3> | wake <spot> | finish | choose <1|2> | pay | hall | mattress [story] | polaroid | vigil <on|off> | robes | sleepwalker <on|off> | throne <sub> | gags [on|off] | reset]");
        }
    }
#endif
}
