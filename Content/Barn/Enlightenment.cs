using Based.Content.MotelRoom;
using Based.Runtime;
using Il2CppScheduleOne.Audio;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.FX;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Barn;

// What Daily Bread does. It begins with candlelight, a quiet choir and hooded figures at a distance that are gone when
// looked at, and grows into the trip of BreadTrip.cs. A customer stops every few steps, folds the hands, prays and stares at
// the sky; in between one may follow a player for a while and sing. The view, the sound and the pose are each peer's own;
// only the host moves a customer or holds the feet still.
internal static class Enlightenment
{
    private const string Label = "BasedEnlightenment";
    private const int Priority = 6;
    // A customer prays for this long, then walks for that long.
    private const float Pray = 14f, Walk = 20f, Bow = 6f, Follow = 13f;

    private static readonly string[] Prayers =
    {
        "Give us this day.", "I hear them singing.", "The bread was warm.", "Somebody lit the candles.", "Forgive us the harvest."
    };

    private static bool _on;
    private static float _ended = -99f, _level, _dip, _nextFigure, _figureUntil, _seenFor;
    private static GameObject? _root, _figure;
    private static Light? _light;
    private static AudioSource? _choir;
    private static int _figures;

    private static readonly Dictionary<string, Praying> Customers = new(StringComparer.Ordinal);

    private sealed class Praying
    {
        internal NativeNpc Npc = null!;
        internal float Began;
        internal bool Still, Follows, Sings;
        internal float Weight, Sky, NextStep;
        internal Dictionary<string, Transform>? Bones;
        internal AudioSource? Murmur, Song;
    }

    internal static bool Active => _on;

    /// <summary>The bread still works in the blood, or did a moment ago when something else replaced it.</summary>
    internal static bool Fresh => _on || Time.time - _ended < 1f;

    // -------------------------------------------------------------------------------------------------------------------
    // The player
    // -------------------------------------------------------------------------------------------------------------------

    internal static void PlayerStarts()
    {
        ClearShroomLook();
        // Bread and beer together at night are the Last Supper; beside Mr. Vance, or on the burnt circle at night, the bread
        // is an offering.
        if (AnthonysFire.Fresh && !BarnOffering.BesideHim && LastSupper.Begin("the bread after the beer")) return;
        if (BarnOffering.Eaten()) return;
        if (_on) return;
        _on = true;
        _figures = 0;
        _nextFigure = Time.time + 12f;
        BreadTrip.Begin();
        Mod.Log("Enlightenment: this player sees the candlelight.");
    }

    internal static void PlayerEnds(string why)
    {
        if (!_on) return;
        _on = false;
        _ended = Time.time;
        BreadTrip.End(why);
        Mod.Log("Enlightenment: the candles go out (" + why + "), " + _figures + " figure(s) were seen.");
    }

    // The bread runs on the scripts of the game's shroom, whose view swims in loud colours. The candlelight takes its place.
    internal static void ClearShroomLook()
    {
        string? name = Player.Local != null ? Player.Local.ConsumedProduct?.Name : null;
        if (Singleton<PostProcessingManager>.InstanceExists)
        {
            var post = Singleton<PostProcessingManager>.Instance;
            post.SetPsychedelicEffectActive(false);
            if (name != null)
            {
                post.ChromaticAberrationController.RemoveOverride(name);
                post.SaturationController.RemoveOverride(name);
                post.BloomController.RemoveOverride(name);
            }
        }
        if (Singleton<EnvironmentFX>.InstanceExists) Singleton<EnvironmentFX>.Instance.SetEnvironmentScrollingActive(false);
        if (Singleton<MusicManager>.InstanceExists) Singleton<MusicManager>.Instance.SetMusicDistorted(false);
        if (Singleton<AudioManager>.InstanceExists) Singleton<AudioManager>.Instance.SetDistorted(false);
    }

    internal static void Tick()
    {
        TickCustomers();
        if (_on && Player.Local != null && Player.Local.ConsumedProduct == null && !_forced) PlayerEnds("nothing is in the blood any more");
        if (!_on && _level <= 0f) return;
        if (!Singleton<PostProcessingManager>.InstanceExists || !PlayerSingleton<PlayerCamera>.InstanceExists) return;
        _level = Mathf.MoveTowards(_level, _on ? 1f : 0f, Time.deltaTime / 4f);
        if (_level <= 0f)
        {
            Release();
            return;
        }
        var camera = PlayerSingleton<PlayerCamera>.Instance.transform;
        if (_root == null)
        {
            _root = new GameObject("Based_Enlightenment");
            _light = VanceTripKit.Lamp(_root.transform, "Candle", Vector3.zero, new Color(1f, .62f, .27f), 10f, 0f);
            _choir = VanceTripKit.Play("choir", _root.transform, null, 0f, true);
        }
        _root.transform.position = camera.position + camera.forward * .6f - Vector3.up * .5f;
        _dip = Mathf.MoveTowards(_dip, 0f, Time.deltaTime / .5f);
        // Two speeds of noise: the slow lean of a flame in a draught and its quick flutter.
        float flicker = .72f + .34f * Mathf.PerlinNoise(Time.time * 1.7f, 3f) + .22f * (Mathf.PerlinNoise(Time.time * 9f, 7f) - .5f);
        float glow = flicker * (1f - _dip) * _level;
        if (_light != null) _light.intensity = 2.1f * glow;
        // From the rye on the trip has its own voices.
        if (_choir != null) GameSound.Drive(_choir, .20f * _level * (.75f + .25f * Mathf.PerlinNoise(Time.time * .2f, 11f)) * Mathf.Clamp01((BreadTrip.RyeAt + 4f - BreadTrip.Age) / 4f));
        BreadTrip.Tick(_level, Mathf.Lerp(1f, flicker, .5f));
        var post = Singleton<PostProcessingManager>.Instance;
        var tint = Color.Lerp(new Color(.44f, .31f, .22f), new Color(1f, .86f, .64f), Mathf.Clamp01(flicker * (1f - _dip)));
        post.ColorFilterController.AddOverride(Color.Lerp(Color.white, tint, _level), Priority, Label);
        post.SaturationController.AddOverride(-22f * _level, Priority, Label);
        TickFigure(camera);
    }

    private static void TickFigure(Transform camera)
    {
        if (_figure == null)
        {
            if (!_on || Time.time < _nextFigure || BreadTrip.Age > BreadTrip.RyeAt) return;
            _nextFigure = Time.time + 1.5f;
            if (FindPlace(camera, out var at)) Stand(at, camera.position);
            return;
        }
        var to = _figure.transform.position + Vector3.up * 1.4f - camera.position;
        bool looked = Vector3.Angle(camera.forward, to) < 11f && !Physics.Linecast(camera.position, camera.position + to * .97f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        _seenFor = looked ? _seenFor + Time.deltaTime : 0f;
        if (_seenFor < .45f && to.magnitude > 5f && Time.time < _figureUntil && _on) return;
        // The flame ducks and the place is empty.
        if (looked) _dip = 1f;
        Object.Destroy(_figure);
        _figure = null;
        _seenFor = 0f;
        _nextFigure = Time.time + UnityEngine.Random.Range(9f, 20f);
    }

    // A clear spot at the edge of the view with ground under it, on the level the player stands on.
    private static bool FindPlace(Transform camera, out Vector3 at)
    {
        at = default;
        float side = UnityEngine.Random.value < .5f ? -1f : 1f;
        var ahead = Vector3.ProjectOnPlane(camera.forward, Vector3.up).normalized;
        if (ahead.sqrMagnitude < .5f) return false;
        var way = Quaternion.AngleAxis(side * UnityEngine.Random.Range(26f, 46f), Vector3.up) * ahead;
        float far = UnityEngine.Random.Range(8f, 17f);
        if (Physics.SphereCast(camera.position, .4f, way, out RaycastHit wall, far + 1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) far = wall.distance - 1f;
        if (far < 6f) return false;
        var over = camera.position + way * far;
        if (!Physics.Raycast(over, Vector3.down, out RaycastHit ground, 3.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || ground.normal.y < .8f) return false;
        at = ground.point;
        return Mathf.Abs(camera.position.y - at.y) < 2.6f;
    }

    private static void Stand(Vector3 at, Vector3 watcher)
    {
        var to = watcher - at;
        _figure = new GameObject("Based_EnlightenmentFigure");
        _figure.transform.position = at;
        VanceTripFigures.Robed(null, _figure.transform, Vector3.zero, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, "Figure", false);
        _figureUntil = Time.time + 22f;
        _seenFor = 0f;
        _figures++;
    }

    private static void Release()
    {
        if (Singleton<PostProcessingManager>.InstanceExists)
        {
            Singleton<PostProcessingManager>.Instance.ColorFilterController.RemoveOverride(Label);
            Singleton<PostProcessingManager>.Instance.SaturationController.RemoveOverride(Label);
        }
        if (_root != null) Object.Destroy(_root);
        if (_figure != null) Object.Destroy(_figure);
        _root = _figure = null;
        _light = null;
        _choir = null;
        _level = _dip = 0f;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // The customers
    // -------------------------------------------------------------------------------------------------------------------

    internal static void CustomerStarts(string id)
    {
        var npc = Il2CppScheduleOne.NPCs.NPCManager.GetNPC(id);
        if (npc == null)
        {
            Mod.Warn("Enlightenment: the customer '" + id + "' was not found; nobody prays.");
            return;
        }
        if (Customers.ContainsKey(id)) return;
        Customers[id] = new Praying { Npc = npc, Began = Time.time };
        Mod.Log("Enlightenment: " + DooDesch.Compat.GameCompat.NpcFullName(npc) + " begins to pray.");
    }

    internal static void CustomerEnds(string id)
    {
        if (!Customers.TryGetValue(id, out var praying)) return;
        Customers.Remove(id);
        LetGo(praying);
        Mod.Log("Enlightenment: " + id + " is done praying.");
    }

    private static void TickCustomers()
    {
        if (Customers.Count == 0) return;
        foreach (var (id, praying) in Customers.ToList())
        {
            var npc = praying.Npc;
            if (npc == null) { Customers.Remove(id); continue; }
            bool able = npc.IsConscious && !npc.IsPanicked && !npc.isInBuilding && !npc.IsInVehicle;
            float round = (Time.time - praying.Began) % (Pray + Walk);
            bool still = able && round < Pray;
            // First the head is bowed, then the eyes go up.
            praying.Sky = Mathf.MoveTowards(praying.Sky, still && round > Bow ? 1f : 0f, Time.deltaTime / 1.2f);
            Accompany(praying, able && round > Pray + 1f && round < Pray + Follow);
            praying.Weight = Mathf.MoveTowards(praying.Weight, still ? 1f : 0f, Time.deltaTime / .6f);
            if (still == praying.Still) continue;
            praying.Still = still;
            Hold(npc, still);
            if (!still) { Quiet(praying); continue; }
            if (!Near(npc, 20f)) continue;
            npc.DialogueHandler.ShowWorldspaceDialogue(Text.T(Prayers[UnityEngine.Random.Range(0, Prayers.Length)]), 4.5f);
            praying.Murmur = VanceTripKit.Play("mumble", npc.Avatar.transform, new Vector3(0f, 1.6f, 0f), .28f, true);
        }
    }

    // Between two prayers the customer walks after the nearest player and sings. Every peer hears it; the host walks the
    // customer, whose own way through the day waits for these seconds.
    private static void Accompany(Praying praying, bool wanted)
    {
        var npc = praying.Npc;
        Player? near = null;
        if (wanted)
        {
            float best = 14f * 14f;
            var players = Player.PlayerList;
            for (int i = 0; players != null && i < players.Count; i++)
            {
                if (players[i] == null) continue;
                float far = (players[i].transform.position - npc.transform.position).sqrMagnitude;
                if (far < best) (best, near) = (far, players[i]);
            }
        }
        bool sings = near != null;
        if (sings != praying.Sings)
        {
            praying.Sings = sings;
            if (praying.Song != null) Object.Destroy(praying.Song.gameObject);
            praying.Song = sings ? VanceTripKit.Play("choir", npc.Avatar.transform, new Vector3(0f, 1.6f, 0f), .45f, true) : null;
        }
        if (!NativeBus.IsHost || npc.Movement == null) return;
        var schedule = npc.GetComponentInChildren<Il2CppScheduleOne.NPCs.NPCScheduleManager>(true);
        var customer = npc.GetComponent<Il2CppScheduleOne.Economy.Customer>();
        // Whoever waits for a deal or does something else of the game's own is left alone.
        bool free = schedule != null && (customer == null || customer.CurrentContract == null) && (praying.Follows || schedule.ScheduleEnabled && npc.Behaviour != null && npc.Behaviour.activeBehaviour == null);
        if (near != null && free)
        {
            if (!praying.Follows)
            {
                praying.Follows = true;
                schedule!.DisableSchedule();
                Mod.Log("Enlightenment: " + DooDesch.Compat.GameCompat.NpcFullName(npc) + " follows " + near.PlayerName + " and sings.");
            }
            if (Time.time < praying.NextStep) return;
            praying.NextStep = Time.time + .8f;
            var to = near.transform.position - npc.transform.position;
            if (to.sqrMagnitude > 2.6f * 2.6f) npc.Movement.SetDestination(near.transform.position - to.normalized * 1.9f);
            else if (npc.Movement.IsMoving) npc.Movement.Stop();
        }
        else StopFollowing(praying);
    }

    private static void StopFollowing(Praying praying)
    {
        if (!praying.Follows) return;
        praying.Follows = false;
        if (praying.Npc == null) return;
        var schedule = praying.Npc.GetComponentInChildren<Il2CppScheduleOne.NPCs.NPCScheduleManager>(true);
        if (schedule != null) schedule.EnableSchedule();
        Mod.Log("Enlightenment: " + DooDesch.Compat.GameCompat.NpcFullName(praying.Npc) + " goes on with the day.");
    }

    // Movement is the host's; the other peers follow the position it sends.
    private static void Hold(NativeNpc npc, bool still)
    {
        if (!NativeBus.IsHost || npc.Movement == null || npc.Movement.SpeedController == null) return;
        if (still) npc.Movement.SpeedController.AddSpeedControl(Label, 0f, 90, Il2CppScheduleOne.NPCs.SpeedControl.EType.Absolute);
        else npc.Movement.SpeedController.RemoveSpeedControl(Label);
    }

    private static void Quiet(Praying praying)
    {
        if (praying.Murmur != null) Object.Destroy(praying.Murmur.gameObject);
        praying.Murmur = null;
    }

    private static void LetGo(Praying praying)
    {
        Quiet(praying);
        if (praying.Song != null) Object.Destroy(praying.Song.gameObject);
        praying.Song = null;
        StopFollowing(praying);
        if (praying.Npc != null) Hold(praying.Npc, false);
    }

    private static bool Near(NativeNpc npc, float distance) =>
        PlayerSingleton<PlayerCamera>.InstanceExists && (PlayerSingleton<PlayerCamera>.Instance.transform.position - npc.transform.position).sqrMagnitude < distance * distance;

    // After the animator: the arms fold before the chest and the head sinks. Every aim sets a direction, so it comes out the
    // same when the animator did not run in between.
    internal static void LateTick()
    {
        foreach (var praying in Customers.Values)
        {
            if (praying.Weight <= 0f || praying.Npc == null || praying.Npc.Avatar == null || !praying.Npc.isVisible || !Near(praying.Npc, 30f)) continue;
            Fold(praying);
        }
    }

    private static void Fold(Praying praying)
    {
        var avatar = praying.Npc.Avatar;
        if (praying.Bones == null)
        {
            praying.Bones = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (string bone in new[] { "LeftArm", "LeftForeArm", "LeftHand", "RightArm", "RightForeArm", "RightHand", "Neck", "Head" })
            {
                var found = VanceTripKit.Bone(avatar, bone);
                if (found != null) praying.Bones[bone] = found;
                else VanceTripKit.WarnOnce("pray-" + bone, "Enlightenment: " + DooDesch.Compat.GameCompat.NpcFullName(praying.Npc) + " has no bone " + bone + "; that part does not pray.");
            }
        }
        var up = avatar.transform.up;
        var ahead = avatar.transform.forward;
        var right = avatar.transform.right;
        float weight = Mathf.SmoothStep(0f, 1f, praying.Weight);
        void Aim(string from, string to, Vector3 way)
        {
            if (!praying.Bones.TryGetValue(from, out var a) || !praying.Bones.TryGetValue(to, out var b) || a == null || b == null) return;
            a.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(b.position - a.position, way), weight) * a.rotation;
        }
        Aim("LeftArm", "LeftForeArm", -up + ahead * .42f - right * .10f);
        Aim("RightArm", "RightForeArm", -up + ahead * .42f + right * .10f);
        Aim("LeftForeArm", "LeftHand", up * .62f + ahead * .62f + right * .58f);
        Aim("RightForeArm", "RightHand", up * .62f + ahead * .62f - right * .58f);
        if (praying.Bones.TryGetValue("Head", out var head) && head != null)
            head.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(head.up, up + ahead * Mathf.Lerp(.55f, -.62f, Mathf.SmoothStep(0f, 1f, praying.Sky))), weight) * head.rotation;
    }

    internal static void Reset()
    {
        // The scene took the customers and the lights with it.
        Customers.Clear();
        _on = _forced = false;
        BreadTrip.Reset();
        Release();
    }

    // Debug: the player's view without the bread.
    private static bool _forced;

    internal static void Force(bool on)
    {
        _forced = on;
        if (on) PlayerStarts();
        else PlayerEnds("debug");
    }

    internal static string Describe() => "enlightenment: player " + _on + " level " + _level.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
        + ", figure " + (_figure != null ? Where(_figure.transform.position) : "none") + ", figures " + _figures
        + ", customers " + (Customers.Count == 0 ? "none" : string.Join(", ", Customers.Select(c => c.Key + (c.Value.Still ? " praying" : " walking")
            + (c.Value.Npc != null ? " at " + Where(c.Value.Npc.transform.position) + " facing " + Where(c.Value.Npc.Avatar.transform.forward) : ""))));

    private static string Where(Vector3 v) => string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:0.00}, {1:0.00}, {2:0.00})", v.x, v.y, v.z);
}
