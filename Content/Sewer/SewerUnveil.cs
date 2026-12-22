using Based.Content.MotelRoom;
using Based.Content.SiteCrews;
using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Misc;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.Sewer;

// The first look at a finished part of the sewer office. The rooms stay dark and the crew waits until a player comes to the
// opening; the foreman then throws the breaker and the lamps go on row by row. The loading hatch opens once instead. The
// save state holds where a part stands (fact "unveil.<upgrade>": 1 waits, 2 seen); a build finished before this existed has
// no fact and stays lit. The picture itself is each peer's own.
internal static class SewerUnveil
{
    internal const string HallPhase = "unveil-hall", RoomPhase = "unveil-room", HatchPhase = "unveil-hatch";
    private const string Kind = "sewer-unveil";
    private const int Waits = 1, Seen = 2;
    private const float Near = 2.4f, CrewReach = 26f, CrewPatience = 8f;

    // At is where a player has to come; Rows are the lamps that go on together, the nearest to the opening first.
    private sealed record Part(string UpgradeId, string Phase, Vector3 At, string Expansion, string[][] Rows, Vector3 Box, Vector3 BoxOut);

    private static readonly Part[] Parts =
    {
        new(SewerDefinition.HallId, HallPhase, new Vector3((SewerHall.DoorWest + SewerHall.DoorEast) / 2f, SewerHall.Floor, SewerHall.OfficeNorth), SewerDefinition.HallExpansionId,
            new[] { new[] { "hall-bar-sw", "hall-bar-se" }, new[] { "hall-bar-mw", "hall-bar-me" }, new[] { "hall-bar-nw", "hall-bar-ne" } },
            new Vector3(53.17f, -7.55f, SewerHall.OfficeNorth), Vector3.back),
        new(SewerDefinition.RoomId, RoomPhase, new Vector3(SewerHall.OfficeWest, SewerHall.Floor, (SewerChamber.DoorSouth + SewerChamber.DoorNorth) / 2f), SewerDefinition.RoomExpansionId,
            new[] { new[] { "room-bar-s" }, new[] { "room-bar-n" } }, new Vector3(SewerHall.OfficeWest, -7.55f, 73.64f), Vector3.right),
        new(SewerDock.UpgradeId, HatchPhase, new Vector3(SewerDock.HatchX, SewerHall.Floor, SewerDock.HatchZ), SewerDefinition.RoomExpansionId,
            Array.Empty<string[]>(), Vector3.zero, Vector3.zero)
    };

    private sealed class Bar
    {
        internal string Name = "";
        internal GameObject Owner = null!;
        internal Light[] Lights = Array.Empty<Light>();
        internal readonly List<(MeshRenderer Renderer, int Slot)> Surfaces = new();
        internal bool? Shown;
    }

    private static readonly Dictionary<string, int> LastFact = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Bar> Bars = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Lit = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, (GameObject Box, Transform Lever, GameObject Eye)> Boxes = new(StringComparer.Ordinal);
    private static Material? _on, _off;
    private static Part? _showing, _lingers;
    private static float _showEnds, _leverFrom = -1f, _nextLook, _nextAsk, _firstAsk = -1f, _nextHold;

    internal static void Listen() => VanceStory.Handle(Kind, (_, player, arg) => Open(player, arg));

    /// <summary>Host: these parts were finished tonight and wait for the first look.</summary>
    internal static void Finished(string upgradeId)
    {
        if (Parts.All(p => p.UpgradeId != upgradeId)) return;
        var set = Mod.Engine.SetFact(Fact(upgradeId), Waits);
        Mod.Log("Sewer unveil: " + upgradeId + " is finished and waits for the first look (" + set.Reason + ").");
    }

    /// <summary>The finished part the crew still stands at, or null.</summary>
    internal static string? CrewAt => (_showing ?? Parts.FirstOrDefault(p => LastFact.GetValueOrDefault(p.UpgradeId) == Waits) ?? _lingers)?.UpgradeId;

    internal static string? PhaseOf(string upgradeId) => Parts.FirstOrDefault(p => p.UpgradeId == upgradeId)?.Phase;

    private static string Fact(string upgradeId) => "unveil." + upgradeId;

    private static bool Applied(Part part) =>
        MapExpansions.MapExpansionsApi.IsWorldStateApplied(part.UpgradeId == SewerDock.UpgradeId ? SewerDock.ExpansionId : part.Expansion);

    internal static void Tick()
    {
        MoveLevers();
        Hold();
        if (Time.unscaledTime < _nextLook) return;
        _nextLook = Time.unscaledTime + .15f;
        if (_showing != null && Time.unscaledTime >= _showEnds)
        {
            _lingers = _showing;
            _showing = null;
        }
        // The crew walks off once nobody is left to see it vanish.
        if (_lingers != null && !AnyoneWithin(new Vector3(51f, -8f, 73f), CrewReach)) _lingers = null;
        foreach (var part in Parts)
        {
            int fact = Mod.Engine.GetFact(Fact(part.UpgradeId)).Value;
            int before = LastFact.GetValueOrDefault(part.UpgradeId);
            LastFact[part.UpgradeId] = fact;
            if (fact > 0 && part.Rows.Length > 0 && Applied(part)) Breaker(part, fact == Seen);
            if (before == Waits && fact == Seen) Show(part);
        }
        AskWhenNear();
    }

    // ---- the first look -------------------------------------------------------------------------------------------

    private static void AskWhenNear()
    {
        var part = _showing != null ? null : Parts.FirstOrDefault(p => LastFact.GetValueOrDefault(p.UpgradeId) == Waits && Applied(p) && PlayerAt(p));
        if (part == null) { _firstAsk = -1f; return; }
        if (Time.unscaledTime < _nextAsk) return;
        _nextAsk = Time.unscaledTime + .6f;
        if (_firstAsk < 0f) _firstAsk = Time.unscaledTime;
        VanceStory.Request(Kind, Array.IndexOf(Parts, part) + (Time.unscaledTime - _firstAsk > CrewPatience ? Parts.Length : 0), (ok, reason) =>
        {
            if (!ok) Mod.Log("Sewer unveil: " + part.UpgradeId + " not yet (" + reason + ").");
        });
    }

    private static bool PlayerAt(Part part)
    {
        var player = Player.Local;
        if (player == null || !player.Health.IsAlive) return false;
        // A menu or the sleep screen covers the view.
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || PlayerSingleton<PlayerCamera>.Instance.activeUIElements.Count > 0) return false;
        var away = player.transform.position - part.At;
        return Mathf.Abs(away.y) < 2.5f && new Vector2(away.x, away.z).magnitude < (part.Rows.Length > 0 ? Near : Near + 1f);
    }

    // Host: a player stands at the opening. The argument is the part, plus the number of parts once he waited long enough
    // that a crew stuck somewhere no longer holds the moment up.
    private static (bool Ok, string Reason) Open(string playerId, int arg)
    {
        if (arg < 0 || arg >= Parts.Length * 2) return (false, "unknown-part");
        var part = Parts[arg % Parts.Length];
        if (Mod.Engine.GetFact(Fact(part.UpgradeId)).Value != Waits) return (false, "nothing-waits");
        bool building = Mod.Constructing(Mod.Sites.First(s => s.Base.Id == SewerDefinition.BaseId)) != null;
        if (arg < Parts.Length && !building && !SewerCrew.Instance.InPlace(0)) return (false, "the foreman is on his way");
        var set = Mod.Engine.SetFact(Fact(part.UpgradeId), Seen);
        if (!set.Applied) return (false, set.Reason);
        Mod.Log("Sewer unveil: " + playerId + " gets the first look at " + part.UpgradeId + (building ? " while the crew builds elsewhere." : "."));
        SewerCrew.Instance.Gesture("GrabItem", 0);
        if (part.Rows.Length > 0) SwitchOn();
        Mod.Changed();
        return (true, "seen");
    }

    // The lamps follow the office's wall switch; it is on from here, so the next press does what it says.
    private static void SwitchOn()
    {
        var wall = GameObject.Find(SewerHall.RoomSwitch);
        var modular = wall != null ? wall.GetComponent<ModularSwitch>() : null;
        if (modular == null) { Mod.Warn("Sewer unveil: the office's light switch was not found; the new lamps go on without it."); return; }
        if (!modular.isOn) modular.SendIsOn(true);
    }

    private static void Show(Part part)
    {
        _showing = part;
        _lingers = null;
        bool crew = Mod.Constructing(Mod.Sites.First(s => s.Base.Id == SewerDefinition.BaseId)) == null;
        if (part.Rows.Length == 0) { ShowHatch(crew); return; }
        Lit.Clear();
        foreach (string name in part.Rows.SelectMany(r => r)) if (Bars.TryGetValue(name, out var bar)) bar.Shown = null;
        var at = part.Box + part.BoxOut * .12f;
        if (crew) SewerCrew.Instance.Say(0, Text.T("Let there be light."), 3f);
        VanceJuice.After(.55f, "the breaker", () =>
        {
            _leverFrom = Time.unscaledTime;
            VanceJuice.Sound(at, 1f, "Metal impact 2");
            VanceJuice.Sound(at, 1f, "Light switch on");
            VanceJuice.Burst(VanceJuice.Dirt.Sparks, at, 1.1f, 1.5f, part.BoxOut);
            VanceJuice.Shake(.18f * VanceJuice.Closeness(at, 10f));
        });
        float time = 1.35f;
        for (int row = 0; row < part.Rows.Length; row++)
        {
            var names = part.Rows[row];
            bool last = row == part.Rows.Length - 1;
            VanceJuice.After(time, "a row of lamps", () => Row(names, last));
            // The tube catches, drops out and catches again.
            VanceJuice.After(time + .07f, "a row of lamps", () => { foreach (string name in names) Lit.Remove(name); });
            VanceJuice.After(time + .15f, "a row of lamps", () => { foreach (string name in names) Lit.Add(name); });
            time += .78f;
        }
        if (crew) VanceJuice.After(time - .1f, "the crew claps", () => SewerCrew.Instance.Arms(CrewArms.Pose.Clap, 5.5f));
        _showEnds = Time.unscaledTime + time + 6f;
        Mod.Log("Sewer unveil: the lamps of " + part.UpgradeId + " go on in " + part.Rows.Length + " rows" + (crew ? ", the crew claps." : "."));
    }

    private static void Row(string[] names, bool last)
    {
        foreach (string name in names)
        {
            Lit.Add(name);
            if (!Bars.TryGetValue(name, out var bar) || bar.Owner == null) continue;
            var at = Middle(bar.Owner);
            float near = VanceJuice.Closeness(at, 22f);
            VanceJuice.Hit(at, 1f, last ? .72f : .82f, VanceTripKit.Clip("Metal impact 1"), 34f);
            VanceJuice.Hit(at, .9f, .85f, VanceTripKit.Clip("Light switch on"), 34f);
            VanceJuice.Sound(at, .55f, "Electricity spark 1", "Electricity spark 2", "Electricity spark 3");
            VanceJuice.Burst(VanceJuice.Dirt.Dust, at + Vector3.down * .15f, 1.5f, 6f, Vector3.down);
            for (int i = 0; i < 3; i++)
                SewerDust.Puff(at + new Vector3((i - 1) * .35f, -.25f, 0f), new Vector3((i - 1) * .3f, -.7f, UnityEngine.Random.Range(-.3f, .3f)), .5f, 1.9f, 5.5f, new Color(.55f, .5f, .42f, .2f));
            VanceJuice.Burst(VanceJuice.Dirt.Sparks, at + Vector3.down * .08f, .7f, 1.2f, Vector3.down);
            VanceJuice.Shake((last ? .3f : .2f) * near);
        }
        VanceJuice.Kick(last ? -1.6f : -.9f);
    }

    private static void ShowHatch(bool crew)
    {
        if (crew) SewerCrew.Instance.Say(0, Text.T("Watch your head."), 3f);
        VanceJuice.After(.6f, "the hatch opens", () => SewerHatch.Force(true, "the first look"));
        if (crew) VanceJuice.After(6.2f, "the crew claps", () => SewerCrew.Instance.Arms(CrewArms.Pose.Clap, 5f));
        VanceJuice.After(15f, "the hatch closes", () => SewerHatch.Force(null, "the first look"));
        _showEnds = Time.unscaledTime + 15f;
        Mod.Log("Sewer unveil: the loading hatch opens for the first look" + (crew ? ", the crew claps." : "."));
    }

    // ---- the lamps ------------------------------------------------------------------------------------------------

    // The wall switch and the game's own light culling both write to these lamps, so their state is set again while a room
    // waits or its rows go on.
    private static void Hold()
    {
        var part = _showing;
        if (part == null && Time.unscaledTime < _nextHold) return;
        _nextHold = Time.unscaledTime + .15f;
        foreach (var dark in Parts)
        {
            if (dark.Rows.Length == 0 || dark != part && LastFact.GetValueOrDefault(dark.UpgradeId) != Waits || !Applied(dark)) continue;
            foreach (string name in dark.Rows.SelectMany(r => r))
                if (Find(dark, name) is { } bar) Set(bar, dark == part && Lit.Contains(name));
        }
    }

    private static Vector3 PlaceOf(string name)
    {
        bool hall = name.StartsWith("hall-", StringComparison.Ordinal);
        var (_, x, z) = (hall ? SewerHall.Lamps : SewerChamber.Lamps).First(l => name.EndsWith("-" + l.Name, StringComparison.Ordinal));
        return new Vector3(x, SewerHall.BarPivot.y, z);
    }

    private static Bar? Find(Part part, string name)
    {
        if (Bars.TryGetValue(name, out var known) && known.Owner != null) return known;
        // A copied lamp keeps the name of the office's lamp, so its place tells which one it is.
        var root = GameObject.Find("MapExpansions." + part.Expansion);
        var place = PlaceOf(name);
        var copy = root != null
            ? root.GetComponentsInChildren<Light>(true).FirstOrDefault(l => new Vector2(l.transform.position.x - place.x, l.transform.position.z - place.z).magnitude < .4f)?.transform.parent
            : null;
        if (copy == null)
        {
            VanceTripKit.WarnOnce("unveil-" + name, "Sewer unveil: the lamp " + name + " was not found; it is lit from the start.");
            return null;
        }
        var bar = new Bar { Name = name, Owner = copy.gameObject, Lights = copy.GetComponentsInChildren<Light>(true).ToArray() };
        ReadMaterials();
        foreach (var renderer in copy.GetComponentsInChildren<MeshRenderer>(true))
        {
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
                if (materials[i] != null && (materials[i] == _on || materials[i] == _off)) bar.Surfaces.Add((renderer, i));
        }
        if (bar.Lights.Length == 0 || bar.Surfaces.Count == 0)
            Mod.Warn("Sewer unveil: " + name + " has " + bar.Lights.Length + " lights and " + bar.Surfaces.Count + " glowing surfaces.");
        Bars[name] = bar;
        return bar;
    }

    // The lit and the dead tube of the office's own lamp, of which the new ones are copies.
    private static void ReadMaterials()
    {
        if (_on != null && _off != null) return;
        var source = GameObject.Find(SewerHall.Bar);
        var lamp = source != null ? source.GetComponentInChildren<ToggleableLight>(true) : null;
        if (lamp == null) { VanceTripKit.WarnOnce("unveil-bar", "Sewer unveil: the office's lamp was not found; the tubes keep glowing in the dark room."); return; }
        _on = lamp.lightOnMat;
        _off = lamp.lightOffMat;
    }

    private static void Set(Bar bar, bool on)
    {
        foreach (var light in bar.Lights)
        {
            if (light == null) continue;
            var optimized = light.GetComponent<OptimizedLight>();
            if (optimized != null) { if (optimized.Enabled != on) optimized.Enabled = on; }
            else if (light.enabled != on) light.enabled = on;
        }
        var wanted = on ? _on : _off;
        if (wanted == null) return;
        foreach (var (renderer, slot) in bar.Surfaces)
        {
            if (renderer == null) continue;
            var materials = renderer.sharedMaterials;
            if (slot >= materials.Length || materials[slot] == wanted) continue;
            materials[slot] = wanted;
            renderer.sharedMaterials = materials;
        }
        if (bar.Shown == on) return;
        bar.Shown = on;
        Mod.Log("Sewer unveil: " + bar.Name + (on ? " is on." : " is dark."));
    }

    private static Vector3 Middle(GameObject owner)
    {
        var renderer = owner.GetComponentInChildren<MeshRenderer>();
        return renderer != null ? renderer.bounds.center : owner.transform.position;
    }

    // ---- the breaker box ------------------------------------------------------------------------------------------

    private static void Breaker(Part part, bool on)
    {
        if (Boxes.TryGetValue(part.UpgradeId, out var known) && known.Box != null) return;
        var root = new GameObject("Based_SewerBreaker").transform;
        root.SetPositionAndRotation(part.Box, Quaternion.LookRotation(part.BoxOut));
        var shell = VanceTripKit.Mat("breaker-shell", new Color(.33f, .36f, .37f), .35f);
        var plate = VanceTripKit.Mat("breaker-plate", new Color(.2f, .22f, .23f), .4f);
        var steel = VanceTripKit.Mat("breaker-steel", new Color(.58f, .59f, .6f), .6f);
        var red = VanceTripKit.Mat("breaker-red", new Color(.6f, .07f, .05f), .35f);
        var warn = VanceTripKit.Mat("breaker-warn", new Color(.82f, .62f, .08f), .3f);
        VanceTripKit.Box(root, "Shell", new Vector3(0f, 0f, .055f), new Vector3(.3f, .44f, .11f), shell, false);
        VanceTripKit.Box(root, "Door", new Vector3(0f, 0f, .114f), new Vector3(.26f, .4f, .012f), plate, false);
        VanceTripKit.Box(root, "Sign", new Vector3(0f, .145f, .122f), new Vector3(.13f, .055f, .004f), warn, false);
        foreach (float side in new[] { -.075f, .075f })
        {
            VanceTripKit.Box(root, "Conduit", new Vector3(side, .22f + .42f, .03f), new Vector3(.028f, .84f, .028f), steel, false);
            VanceTripKit.Box(root, "Hinge", new Vector3(-.135f, side * 1.7f, .118f), new Vector3(.014f, .05f, .016f), steel, false);
        }
        VanceTripKit.Box(root, "Slot", new Vector3(.02f, -.035f, .122f), new Vector3(.03f, .2f, .004f), VanceTripKit.Mat("breaker-slot", new Color(.03f, .03f, .03f), .1f), false);
        var lever = new GameObject("Lever").transform;
        lever.SetParent(root, false);
        lever.localPosition = new Vector3(.02f, -.035f, .118f);
        VanceTripKit.Box(lever, "Arm", new Vector3(0f, 0f, .05f), new Vector3(.018f, .018f, .1f), steel, false);
        VanceTripKit.Box(lever, "Grip", new Vector3(0f, 0f, .112f), new Vector3(.032f, .032f, .05f), red, false);
        lever.localRotation = Quaternion.Euler(on ? -52f : 52f, 0f, 0f);
        var eye = VanceTripKit.Box(root, "Eye", new Vector3(-.075f, -.13f, .124f), new Vector3(.022f, .022f, .012f), VanceTripKit.Glow("breaker-eye", new Color(.2f, 1f, .3f), 2.2f), false);
        eye.SetActive(on);
        Boxes[part.UpgradeId] = (root.gameObject, lever, eye);
    }

    private static void MoveLevers()
    {
        if (_leverFrom < 0f || _showing == null) return;
        if (!Boxes.TryGetValue(_showing.UpgradeId, out var box) || box.Box == null) { _leverFrom = -1f; return; }
        float t = Mathf.Clamp01((Time.unscaledTime - _leverFrom) / .12f);
        box.Lever.localRotation = Quaternion.Euler(Mathf.Lerp(52f, -52f, t), 0f, 0f);
        if (t < 1f) return;
        box.Eye.SetActive(true);
        _leverFrom = -1f;
    }

    private static bool AnyoneWithin(Vector3 at, float reach)
    {
        var players = Player.PlayerList;
        for (int i = 0; i < players.Count; i++)
            if (players[i] != null && Vector3.Distance(players[i].transform.position, at) < reach) return true;
        return false;
    }

    internal static void Reset()
    {
        foreach (var box in Boxes.Values) if (box.Box != null) Object.Destroy(box.Box);
        Boxes.Clear();
        Bars.Clear();
        Lit.Clear();
        LastFact.Clear();
        _on = _off = null;
        _showing = _lingers = null;
        _leverFrom = _firstAsk = -1f;
        _nextLook = _nextAsk = _nextHold = 0f;
    }

#if DEBUG
    // Puts a finished part back to waiting for its first look.
    internal static string DebugWait(string name)
    {
        var part = Parts.FirstOrDefault(p => p.Phase == "unveil-" + name);
        if (part == null) return "parts are hall, room, hatch";
        if (!NativeBus.IsHost) return "host only";
        var set = Mod.Engine.SetFact(Fact(part.UpgradeId), Waits);
        if (Boxes.Remove(part.UpgradeId, out var box) && box.Box != null) Object.Destroy(box.Box);
        Mod.Changed();
        return part.UpgradeId + " waits for the first look (" + set.Reason + ")";
    }

    internal static string Describe() => "crew at " + (CrewAt ?? "nothing") + ", showing " + (_showing?.UpgradeId ?? "nothing") + ", lamps " +
        string.Join(" ", Bars.Values.Select(b => b.Name + "=" + (b.Shown == true ? "on" : "dark") + "(" + b.Lights.Length + "/" + b.Surfaces.Count + ")")) + ", foreman in place " + SewerCrew.Instance.InPlace(0) +
        ", facts " + string.Join(" ", Mod.Engine.FactsStartingWith("unveil.").Select(f => f.Key + "=" + f.Value));
#endif
}
