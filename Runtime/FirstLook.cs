using Based.Content.Barn;
using Based.Content.Bungalow;
using Based.Content.Ming;
using Based.Content.MotelRoom;
using Based.Content.Sewer;
using Based.Content.StorageUnit;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Misc;
using Il2CppScheduleOne.PlayerScripts;
using MapExpansions;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Runtime;

// The first look at a finished build. A room stays dark after its last night until the first player walks in; then its
// lamps catch one after the other. A build without lamps gets one last blow and its dust when a player comes near. The
// save state holds where a build stands (fact "unveil.<upgrade>": 1 waits, 2 seen); a build finished before this existed
// has no fact and stays as it is. The picture is each peer's own. The sewer office has its own moment (SewerUnveil), and
// the motel's cellar has Mr. Vance.
internal static class FirstLook
{
    private const string Kind = "first-look";
    private const int Waits = 1, Seen = 2;
    // Reach is how near a player has to come to a build without lamps, Settle how long a build waits at least.
    private const float Reach = 5f, Settle = 2.5f, LampGap = .55f, ShowTail = 1.5f;

    // Switches are the places of the wall switches the lamps follow; a build without any has no lamps.
    private sealed record Build(string UpgradeId, string Expansion, Bounds Area, params Vector3[] Switches);

    private static readonly Build[] Builds =
    {
        new(MingDefinition.UpgradeId, MingDefinition.ExpansionId, Box(-60f, -.3f, 135.9f, -54f, 2.6f, 145.1f), new Vector3(-63.5f, 1.07f, 141.01f)),
        new(BungalowDefinition.StoreyId, BungalowDefinition.StoreyExpansionId, Box(-176f, -.7f, 109.35f, -163.85f, 2.3f, 121.5f),
            new Vector3(-170f, .5f, 114.6f), new Vector3(-169.85f, .5f, 117.75f)),
        new(BungalowDefinition.SunroomId, BungalowDefinition.SunroomExpansionId, Box(-183f, -3.8f, 109.35f, -176.17f, -1f, 121.35f), new Vector3(-176.15f, -2.5f, 112.8f)),
        new(MotelDefinition.AnnexId, MotelDefinition.ExpansionId, Box(-73.89f, .6f, 75.94f, -67.89f, 3.7f, 80.69f), new Vector3(-67.88f, 1.96f, 77.97f)),
        new(MotelDefinition.BackRoomId, MotelDefinition.BackRoomExpansionId, Box(-80.74f, .6f, 81.66f, -74.24f, 3.7f, 86.66f), new Vector3(-74.23f, 1.96f, 84.89f)),
        new(StorageDefinition.LoftId, StorageDefinition.ExpansionId, Box(-8.75f, 2.8f, 103.8f, -2.2f, 6.2f, 113.8f), new Vector3(-8.75f, 4.45f, 104.5f)),
        new(StorageDefinition.EastId, StorageDefinition.ExpansionId, Box(-2.2f, 2.8f, 103.8f, 3.2f, 6.2f, 113.8f), new Vector3(.55f, 4.45f, 103.8f)),
        new(StorageDefinition.SouthId, StorageDefinition.ExpansionId, Box(-2.2f, 2.8f, 94f, 3.2f, 6.2f, 101.35f), new Vector3(.55f, 4.45f, 101.31f)),
        new(BungalowDefinition.CarportId, BungalowDefinition.CarportExpansionId, Box(-168.4f, -4f, 104.6f, -162.3f, -1.2f, 110.7f)),
        new(BungalowDefinition.DeckId, BungalowDefinition.DeckExpansionId, Box(-194f, -3.7f, 107.85f, -188f, -2.8f, 117.85f)),
        new(MingDefinition.DockUpgradeId, MingDefinition.DockExpansionId, Box(-60f, -4f, 145.5f, -56f, -2.6f, 151.5f)),
        new(MotelDock.UpgradeId, MotelDock.ExpansionId, MotelDock.Bay),
        new(StorageDefinition.BayId, StorageDefinition.BayExpansionId, Box(-5.7f, .1f, 98.5f, -2.3f, 1.5f, 104.5f)),
        new(BarnDefinition.GreenhouseId, BarnDefinition.GreenhouseExpansionId,
            Box(BarnGreenhouse.West, 0f, BarnGreenhouse.South, BarnGreenhouse.East, 5.2f, BarnGreenhouse.North), BarnGreenhouse.SwitchSpot),
        // Its top lies under the barn's floor: whoever stands in the barn is not down there yet.
        new(BarnDefinition.CellarId, BarnDefinition.CellarExpansionId,
            Box(BarnCellar.West, BarnCellar.Floor - .2f, BarnCellar.South, BarnCellar.East, 0f, BarnCellar.North), BarnCellar.SwitchSpot),
        new(BarnDefinition.LeanToId, BarnDefinition.LeanToExpansionId,
            Box(BarnLeanTo.West, -.2f, BarnLeanTo.South, BarnLeanTo.East, 3.4f, BarnLeanTo.North), BarnLeanTo.SwitchSpot),
        new(BarnDefinition.DockId, BarnDefinition.DockExpansionId, BarnDock.Bay)
    };

    private sealed class Lamp
    {
        internal GameObject Owner = null!;
        internal Vector3 At;
        internal Light[] Lights = Array.Empty<Light>();
        internal readonly List<(MeshRenderer Renderer, int Slot, Material On, Material Off)> Surfaces = new();
        internal bool Lit;
        internal bool? Shown;
    }

    private static readonly Dictionary<string, int> LastFact = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, float> WaitsSince = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Lamp[]> Lamps = new(StringComparer.Ordinal);
    private static Build? _showing;
    private static float _showEnds, _nextLook, _nextAsk, _nextHold;

    private static bool HasLamps(Build build) => build.Switches.Length > 0;

    // The storey's landing outside the front door lies within its outline.
    private static readonly Bounds Landing = Box(-169.95f, -1f, 109f, -163f, 3f, 115.4f);

    private static bool InRoom(Build build, Vector3 at) =>
        build.Area.Contains(at) && !(build.UpgradeId == BungalowDefinition.StoreyId && Landing.Contains(at));

    private static string Fact(string upgradeId) => "unveil." + upgradeId;

    private static bool Waiting(Build build) => LastFact.GetValueOrDefault(build.UpgradeId) == Waits;

    internal static void Listen() => Content.MotelRoom.VanceStory.Handle(Kind, (_, player, arg) => Open(player, arg));

    /// <summary>Host: this build was finished tonight and waits for its first look.</summary>
    internal static void Finished(string upgradeId)
    {
        if (Builds.All(b => b.UpgradeId != upgradeId)) return;
        var set = Mod.Engine.SetFact(Fact(upgradeId), Waits);
        Mod.Log("First look: " + upgradeId + " is finished and waits (" + set.Reason + ").");
    }

    internal static void Tick()
    {
        Hold();
        if (Time.unscaledTime < _nextLook) return;
        _nextLook = Time.unscaledTime + .15f;
        if (_showing != null && Time.unscaledTime >= _showEnds)
        {
            Lamps.Remove(_showing.UpgradeId);
            _showing = null;
        }
        foreach (var build in Builds)
        {
            int fact = Mod.Engine.GetFact(Fact(build.UpgradeId)).Value;
            int before = LastFact.GetValueOrDefault(build.UpgradeId);
            LastFact[build.UpgradeId] = fact;
            if (fact == Waits && before != Waits) WaitsSince[build.UpgradeId] = Time.unscaledTime;
            if (before == Waits && fact == Seen) Show(build);
        }
        AskWhenThere();
    }

    private static void AskWhenThere()
    {
        // The morning's own notice and sound come first.
        if (_showing != null || Time.unscaledTime < _nextAsk || ConstructionJournal.NewsDue || ConstructionSounds.Playing) return;
        int index = Array.FindIndex(Builds, b => Waiting(b) && Time.unscaledTime - WaitsSince.GetValueOrDefault(b.UpgradeId) > Settle
            && MapExpansionsApi.IsWorldStateApplied(b.Expansion) && PlayerAt(b));
        if (index < 0) return;
        _nextAsk = Time.unscaledTime + .6f;
        Content.MotelRoom.VanceStory.Request(Kind, index, (ok, reason) =>
        {
            if (!ok) Mod.Log("First look: " + Builds[index].UpgradeId + " not yet (" + reason + ").");
        });
    }

    private static bool PlayerAt(Build build)
    {
        var player = Player.Local;
        if (player == null || !player.Health.IsAlive || !PlayerSingleton<PlayerCamera>.InstanceExists) return false;
        var camera = PlayerSingleton<PlayerCamera>.Instance;
        // A menu or the sleep screen covers the view.
        if (camera.activeUIElements.Count > 0) return false;
        var at = player.transform.position;
        if (HasLamps(build)) return InRoom(build, at);
        var eye = camera.transform.position;
        var towards = build.Area.center - eye;
        return Mathf.Sqrt(build.Area.SqrDistance(at)) < Reach && Vector3.Dot(camera.transform.forward, towards.normalized) > .6f;
    }

    // Host: the first player is there.
    private static (bool Ok, string Reason) Open(string playerId, int arg)
    {
        if (arg < 0 || arg >= Builds.Length) return (false, "unknown-build");
        var build = Builds[arg];
        if (Mod.Engine.GetFact(Fact(build.UpgradeId)).Value != Waits) return (false, "nothing-waits");
        var set = Mod.Engine.SetFact(Fact(build.UpgradeId), Seen);
        if (!set.Applied) return (false, set.Reason);
        Mod.Log("First look: " + playerId + " gets the first look at " + build.UpgradeId + ".");
        SwitchOn(build);
        Mod.Changed();
        return (true, "seen");
    }

    // The lamps follow their wall switches; those are on from here, so the next press does what it says.
    private static void SwitchOn(Build build)
    {
        if (!HasLamps(build)) return;
        var switches = Object.FindObjectsOfType<ModularSwitch>();
        foreach (var place in build.Switches)
        {
            var modular = switches.FirstOrDefault(s => Vector3.Distance(s.transform.position, place) < .4f);
            if (modular == null) Mod.Warn("First look: no light switch at " + place + " for " + build.UpgradeId + "; its lamps go on without it.");
            else if (!modular.isOn) modular.SendIsOn(true);
        }
    }

    // ---- the moment -----------------------------------------------------------------------------------------------

    private static void Show(Build build)
    {
        _showing = build;
        if (!HasLamps(build)) { LastBlow(build); return; }
        var eye = PlayerSingleton<PlayerCamera>.InstanceExists ? PlayerSingleton<PlayerCamera>.Instance.transform.position : build.Area.center;
        var lamps = LampsOf(build).OrderBy(l => (l.At - eye).sqrMagnitude).ToArray();
        float time = .35f;
        for (int i = 0; i < lamps.Length; i++)
        {
            var lamp = lamps[i];
            bool last = i == lamps.Length - 1;
            // The tube catches, drops out and catches again.
            VanceJuice.After(time, "a lamp", () => { lamp.Lit = true; Catch(lamp, last); });
            VanceJuice.After(time + .07f, "a lamp", () => lamp.Lit = false);
            VanceJuice.After(time + .15f, "a lamp", () => lamp.Lit = true);
            time += LampGap;
        }
        _showEnds = Time.unscaledTime + time + ShowTail;
        Mod.Log("First look: " + lamps.Length + " lamps of " + build.UpgradeId + " go on.");
    }

    private static void Catch(Lamp lamp, bool last)
    {
        var at = lamp.At;
        VanceJuice.Hit(at, 1f, last ? .72f : .82f, VanceTripKit.Clip("Metal impact 1"));
        VanceJuice.Hit(at, .9f, .85f, VanceTripKit.Clip("Light switch on"));
        VanceJuice.Sound(at, .55f, "Electricity spark 1", "Electricity spark 2", "Electricity spark 3");
        VanceJuice.Burst(VanceJuice.Dirt.Dust, at + Vector3.down * .15f, 1.2f, 5f, Vector3.down);
        VanceJuice.Burst(VanceJuice.Dirt.Sparks, at + Vector3.down * .08f, .7f, 1.2f, Vector3.down);
        for (int i = 0; i < 3; i++)
            SewerDust.Puff(at + new Vector3((i - 1) * .35f, -.25f, 0f), new Vector3((i - 1) * .3f, -.7f, UnityEngine.Random.Range(-.3f, .3f)), .4f, 1.5f, 4f, new Color(.55f, .5f, .42f, .16f));
        float near = VanceJuice.Closeness(at, 12f);
        VanceJuice.Shake((last ? .28f : .18f) * near);
        VanceJuice.Kick((last ? -1.4f : -.8f) * near);
    }

    private static void LastBlow(Build build)
    {
        var middle = build.Area.center;
        VanceJuice.Hit(middle, .8f, .7f, VanceTripKit.Clip("punch_whoosh_11"));
        VanceJuice.After(.25f, "the last blow", () =>
        {
            VanceJuice.Hit(middle, 1f, .6f, VanceTripKit.Clip("Wood impact 2"));
            VanceJuice.Hit(middle, .7f, .7f, VanceTripKit.Clip("Metal impact 3"));
            VanceJuice.Shake(.3f * VanceJuice.Closeness(middle, 14f));
            Vector3 low = build.Area.min, high = build.Area.max;
            for (int i = 0; i < 14; i++)
            {
                // Around the edge, falling from the top of the build and rolling outwards.
                float turn = i / 14f * Mathf.PI * 2f;
                var out_ = new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn));
                var at = new Vector3(Mathf.Clamp(middle.x + out_.x * 9f, low.x, high.x), high.y, Mathf.Clamp(middle.z + out_.z * 9f, low.z, high.z));
                SewerDust.Puff(at, out_ * .8f + Vector3.down * 1.1f, .5f, 2.2f, 4f, new Color(.55f, .5f, .42f, .3f));
                if (i % 4 == 0) VanceJuice.Burst(VanceJuice.Dirt.Dust, at, 1.4f, 5f, Vector3.down);
            }
        });
        VanceJuice.After(.6f, "the last blow", () => VanceJuice.Hit(middle, .7f, 1f, VanceTripKit.Clip("success_elegant_19")));
        _showEnds = Time.unscaledTime + ShowTail;
        Mod.Log("First look: the last blow on " + build.UpgradeId + ".");
    }

    // ---- the lamps ------------------------------------------------------------------------------------------------

    // The wall switch and the game's own light culling both write to these lamps, so their state is set again while a room
    // waits or its lamps go on.
    private static void Hold()
    {
        if (_showing == null && Time.unscaledTime < _nextHold) return;
        _nextHold = Time.unscaledTime + .15f;
        foreach (var build in Builds)
            if (HasLamps(build) && (build == _showing || Waiting(build)) && MapExpansionsApi.IsWorldStateApplied(build.Expansion))
                foreach (var lamp in LampsOf(build)) Set(lamp);
    }

    private static Lamp[] LampsOf(Build build)
    {
        if (Lamps.TryGetValue(build.UpgradeId, out var known) && known.All(l => l.Owner != null)) return known;
        var root = GameObject.Find("MapExpansions." + build.Expansion + "/Copies");
        var found = new List<Lamp>();
        for (int i = 0; root != null && i < root.transform.childCount; i++)
        {
            var copy = root.transform.GetChild(i);
            var lights = copy.GetComponentsInChildren<Light>(true).ToArray();
            if (lights.Length == 0 || !InRoom(build, lights[0].transform.position)) continue;
            var lamp = new Lamp { Owner = copy.gameObject, At = lights[0].transform.position, Lights = lights };
            Glowing(lamp);
            if (lamp.Surfaces.Count == 0) Mod.Warn("First look: " + copy.name + " in " + build.UpgradeId + " has no glowing surface; only its light goes out.");
            found.Add(lamp);
        }
        if (found.Count == 0) VanceTripKit.WarnOnce("first-look-" + build.UpgradeId, "First look: no lamps found in " + build.UpgradeId + "; the room is lit from the start.");
        else Mod.Log("First look: " + build.UpgradeId + " has " + found.Count + " lamps with " + found.Sum(l => l.Surfaces.Count) + " glowing surfaces.");
        // Found none: the empty answer is kept too, until the save is left.
        return Lamps[build.UpgradeId] = found.ToArray();
    }

    // A copied lamp has lost its script, but it still wears the lit or the dead material of a lamp that has one.
    private static void Glowing(Lamp lamp)
    {
        var pairs = new Dictionary<int, (Material On, Material Off)>();
        foreach (var source in Resources.FindObjectsOfTypeAll<ToggleableLight>())
        {
            if (source.lightOnMat == null || source.lightOffMat == null) continue;
            pairs[source.lightOnMat.GetInstanceID()] = pairs[source.lightOffMat.GetInstanceID()] = (source.lightOnMat, source.lightOffMat);
        }
        foreach (var renderer in lamp.Owner.GetComponentsInChildren<MeshRenderer>(true))
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
                if (materials[i] != null && pairs.TryGetValue(materials[i].GetInstanceID(), out var pair)) lamp.Surfaces.Add((renderer, i, pair.On, pair.Off));
        }
    }

    private static void Set(Lamp lamp)
    {
        foreach (var light in lamp.Lights)
        {
            if (light == null) continue;
            var optimized = light.GetComponent<OptimizedLight>();
            if (optimized != null) { if (optimized.Enabled != lamp.Lit) optimized.Enabled = lamp.Lit; }
            else if (light.enabled != lamp.Lit) light.enabled = lamp.Lit;
        }
        foreach (var (renderer, slot, on, off) in lamp.Surfaces)
        {
            if (renderer == null) continue;
            var wanted = lamp.Lit ? on : off;
            var materials = renderer.sharedMaterials;
            if (slot >= materials.Length || materials[slot] == wanted) continue;
            materials[slot] = wanted;
            renderer.sharedMaterials = materials;
        }
        if (lamp.Shown == lamp.Lit) return;
        lamp.Shown = lamp.Lit;
        Mod.Log("First look: the lamp at " + lamp.At + (lamp.Lit ? " is on." : " is dark."));
    }

    private static Bounds Box(float x1, float y1, float z1, float x2, float y2, float z2)
    {
        var box = new Bounds();
        box.SetMinMax(new Vector3(x1, y1, z1), new Vector3(x2, y2, z2));
        return box;
    }

    internal static void Reset()
    {
        LastFact.Clear();
        WaitsSince.Clear();
        Lamps.Clear();
        _showing = null;
        _showEnds = _nextLook = _nextAsk = _nextHold = 0f;
    }

#if DEBUG
    // Puts a finished build back to waiting for its first look.
    internal static string DebugWait(string name)
    {
        var build = Builds.FirstOrDefault(b => b.UpgradeId == name || b.UpgradeId.EndsWith("-" + name, StringComparison.Ordinal));
        if (build == null) return "builds are " + string.Join(", ", Builds.Select(b => b.UpgradeId));
        if (!NativeBus.IsHost) return "host only";
        Lamps.Remove(build.UpgradeId);
        var set = Mod.Engine.SetFact(Fact(build.UpgradeId), Waits);
        Mod.Changed();
        return build.UpgradeId + " waits for its first look (" + set.Reason + ")";
    }

    internal static string Describe() => "showing " + (_showing?.UpgradeId ?? "nothing") + ", " + string.Join(", ", Builds.Select(b => b.UpgradeId + "=" + LastFact.GetValueOrDefault(b.UpgradeId)
        + (Lamps.TryGetValue(b.UpgradeId, out var lamps) ? " (" + lamps.Count(l => l.Shown == true) + " of " + lamps.Length + " lamps on)" : "")));
#endif
}
