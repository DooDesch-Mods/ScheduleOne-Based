using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.NPCs;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.UI;
using Il2CppScheduleOne.Vehicles;
using Newtonsoft.Json;
using UnityEngine;
using Object = UnityEngine.Object;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// The story's papers on the player's own walls. With a paper in the hand a wall of an own property shows where it would
// hang, and a click pins it there. The host keeps the list in the save state, every peer builds the sheets from it. A tap of
// the interact key reads a hung paper, holding the key takes it down.
internal static class VancePapers
{
    private const string HangKind = "paper-hang", TakeKind = "paper-take";
    private const float Reach = 2.4f, HoldSeconds = .5f, Gap = .005f;

    private sealed class Hung
    {
        internal GameObject Root = null!;
        internal bool Lying;
    }

    private static readonly Dictionary<string, Hung> Sheets = new(StringComparer.Ordinal);
    private static GameObject? _root, _ghost;
    private static string _ghostItem = "";
    private static float _roll = 2f, _nextDrop, _busyUntil, _pressedAt;
    private static string _pressed = "";
    private static long _revision = -1;
    private static int _mask;

    /// <summary>The paper in the hand would go onto the wall ahead, so a click hangs it instead of opening it.</summary>
    internal static bool WallAhead { get; private set; }

    internal static void Listen()
    {
        VanceStory.HandleData(HangKind, (_, player, _, data) => HostHang(player, data));
        VanceStory.HandleData(TakeKind, (_, player, _, data) => HostTake(player, data));
    }

    internal static void Tick()
    {
        Show();
        if (NativeBus.IsHost) DropLoose();
        Aim();
        if (_pressed.Length > 0 && Time.unscaledTime - _pressedAt >= HoldSeconds)
        {
            string id = _pressed;
            _pressed = "";
            TakeDown(id);
        }
    }

    // ---- hanging a paper ------------------------------------------------------------------------------------------

    private static void Aim()
    {
        WallAhead = false;
        string item = Held();
        Vector3 at = default, normal = default;
        if (item.Length > 0 && Time.unscaledTime >= _busyUntil && Free()) WallAhead = Wall(VancePaperSheet.SizeOf(VancePaperSheet.LookOf(item)), out at, out normal, out _);
        if (!WallAhead)
        {
            if (_ghost != null) _ghost.SetActive(false);
            return;
        }
        if (_ghost == null || _ghostItem != item)
        {
            if (_ghost != null) Object.Destroy(_ghost);
            _ghost = new GameObject("Based_PaperGhost");
            VancePaperSheet.BuildItem(_ghost.transform, item, Vector3.zero, Quaternion.identity, 0f, pinned: false);
            _ghostItem = item;
        }
        _ghost.SetActive(true);
        // The sheet hovers a little off the wall until it is pinned.
        float lift = .022f + .006f * Mathf.Sin(Time.unscaledTime * 4f);
        _ghost.transform.SetPositionAndRotation(at + normal * lift, Quaternion.LookRotation(normal) * Quaternion.Euler(0f, 0f, _roll));
        var canvas = Singleton<InteractionCanvas>.Instance;
        if (canvas != null)
            canvas.EnableInteractionDisplay(at, Text.T("Hang up"), Color.white, canvas.LeftMouseIcon, Color.white, "", 1f, new Vector2(32f, 32f), true);
        if (GameInput.GetButtonDown(GameInput.ButtonCode.PrimaryClick)) Hang(item, at, normal);
    }

    private static string Held()
    {
        if (!PlayerSingleton<PlayerInventory>.InstanceExists) return "";
        string? id = PlayerSingleton<PlayerInventory>.Instance.equippedSlot?.ItemInstance?.ID;
        return VanceQuestItems.Of(id) is { Paper: true } item ? item.Id : "";
    }

    private static bool Free()
    {
        if (VanceQuestUi.ReaderOpen || VanceQuestUi.ClosedThisFrame || VanceTripWorld.Inside || GameInput.IsTyping) return false;
        if (!PlayerSingleton<PlayerCamera>.InstanceExists || PlayerSingleton<PlayerCamera>.Instance.activeUIElements.Count > 0) return false;
        // Something to use is under the crosshair already, a hung paper for example.
        return !Singleton<InteractionManager>.InstanceExists || Singleton<InteractionManager>.Instance.HoveredInteractableObject == null;
    }

    private static int Mask()
    {
        if (_mask != 0) return _mask;
        _mask = Physics.DefaultRaycastLayers;
        foreach (string name in new[] { "Player", "NPC", "Invisible", "Viewmodel", "Trash", "UI", "Grid", "Preview" })
        {
            int layer = LayerMask.NameToLayer(name);
            if (layer >= 0) _mask &= ~(1 << layer);
        }
        return _mask;
    }

    // An upright, unmoving surface of an own property that carries the whole sheet.
    private static bool Wall(Vector2 size, out Vector3 at, out Vector3 normal, out string why)
    {
        at = normal = default;
        var eye = PlayerSingleton<PlayerCamera>.Instance.transform;
        if (!Physics.Raycast(eye.position, eye.forward, out var hit, Reach, Mask(), QueryTriggerInteraction.Ignore)) { why = "nothing ahead"; return false; }
        if (Mathf.Abs(hit.normal.y) > .08f) { why = "not upright"; return false; }
        var thing = hit.collider;
        if (thing.attachedRigidbody != null || thing.GetComponentInParent<BuildableItem>() != null || thing.GetComponentInParent<NPC>() != null ||
            thing.GetComponentInParent<LandVehicle>() != null || thing.GetComponentInParent<Il2CppScheduleOne.Doors.DoorController>() != null)
        {
            why = "not a wall: " + thing.name;
            return false;
        }
        normal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
        at = hit.point;
        if (WallOpenings.Open(at)) { why = "an opening"; return false; }
        if (!Own(at + normal * .2f)) { why = "not an own property"; return false; }
        var right = Vector3.Cross(Vector3.up, normal);
        for (int corner = 0; corner < 4; corner++)
        {
            var from = at + normal * .1f + right * ((corner & 1) == 0 ? size.x : -size.x) * .5f + Vector3.up * ((corner & 2) == 0 ? size.y : -size.y) * .5f;
            if (!Physics.Raycast(from, -normal, out var edge, .125f, Mask(), QueryTriggerInteraction.Ignore) || edge.distance < .07f) { why = "no room for the sheet"; return false; }
        }
        why = "";
        return true;
    }

    private static bool Own(Vector3 point)
    {
        var owned = Il2CppScheduleOne.Property.Property.OwnedProperties;
        for (int i = 0; owned != null && i < owned.Count; i++)
            if (owned[i] != null && owned[i].DoBoundsContainPoint(point)) return true;
        return false;
    }

    private static void Hang(string item, Vector3 at, Vector3 normal)
    {
        _busyUntil = Time.unscaledTime + 5f;
        int day = item == VanceQuestItems.Polaroid ? Math.Max(1, Mod.Engine.GetFact(VanceTrips.KeyPolaroidDay(NativeBus.LocalPlayerId)).Value) : 0;
        var paper = new HungPaper
        {
            Item = item, X = at.x, Y = at.y, Z = at.z, Yaw = Mathf.Atan2(normal.x, normal.z) * Mathf.Rad2Deg, Roll = _roll, Arg = day
        };
        VanceStory.RequestData(HangKind, 0, JsonConvert.SerializeObject(paper), (ok, reason, _) =>
        {
            _busyUntil = Time.unscaledTime + .35f;
            if (!ok)
            {
                Mod.Warn("Vance papers: " + item + " was not hung up: " + reason + ".");
                return;
            }
            Remove(item);
            _roll = UnityEngine.Random.Range(-5f, 5f);
            VanceJuice.Sound(at, .8f, VanceSounds.Kind.Thud, 1.7f);
            VanceJuice.Punch(-.7f);
            VanceJuice.Burst(VanceJuice.Dirt.Dust, at, .35f, 1.4f, normal);
        });
    }

    private static void Remove(string item)
    {
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        var slot = inventory.equippedSlot?.ItemInstance?.ID == item ? inventory.equippedSlot : null;
        for (int i = 0; slot == null && i < inventory.hotbarSlots.Count; i++)
            if (inventory.hotbarSlots[i]?.ItemInstance?.ID == item) slot = inventory.hotbarSlots[i];
        if (slot == null) { Mod.Error("Vance papers: " + item + " hangs on the wall, but it was no longer in the hotbar to take away."); return; }
        slot.ChangeQuantity(-1);
    }

    private static (bool Ok, string Reason, string Data) HostHang(string player, string data)
    {
        var paper = JsonConvert.DeserializeObject<HungPaper>(data);
        if (paper == null || VanceQuestItems.Of(paper.Item) is not { Paper: true }) return (false, "not-a-paper", "");
        paper.Id = Guid.NewGuid().ToString("N");
        paper.Lying = false;
        var hung = Mod.Engine.HangPaper(paper);
        if (!hung.Applied) return (false, hung.Reason, "");
        Mod.Log("Vance papers: " + player + " hung " + paper.Item + " at (" + paper.X.ToString("0.00") + ", " + paper.Y.ToString("0.00") + ", " + paper.Z.ToString("0.00") + ").");
        Mod.Changed();
        return (true, "hung", "");
    }

    // ---- reading and taking down ----------------------------------------------------------------------------------

    private static void TakeDown(string id)
    {
        var paper = Mod.Engine.Papers().FirstOrDefault(p => p.Id == id);
        if (paper == null) { Mod.Log("Vance papers: the paper is already gone from the wall."); return; }
        var definition = Registry.GetItem(paper.Item);
        if (definition == null) { Mod.Error("Vance papers: the item " + paper.Item + " is not registered; the paper stays on the wall."); return; }
        var inventory = PlayerSingleton<PlayerInventory>.Instance;
        if (!inventory.CanItemFitInInventory(definition.GetDefaultInstance(1), 1))
        {
            Mod.Log("Vance papers: no room in the inventory for " + paper.Item + "; it stays on the wall.");
            Singleton<NotificationsManager>.Instance?.SendNotification(Text.T("Your pockets are full"), Text.T("The paper stays on the wall"), definition.Icon, 4f);
            return;
        }
        VanceStory.RequestData(TakeKind, 0, id, (ok, reason, item) =>
        {
            if (!ok) { Mod.Warn("Vance papers: the paper did not come down: " + reason + "."); return; }
            inventory.AddItemToInventory(Registry.GetItem(item).GetDefaultInstance(1));
            VanceJuice.Sound(null, .6f, VanceSounds.Kind.Scrape, 1.6f);
            VanceJuice.Punch(.5f);
            Mod.Log("Vance papers: " + item + " is back in the inventory.");
        });
    }

    private static (bool Ok, string Reason, string Data) HostTake(string player, string id)
    {
        var result = Mod.Engine.TakePaper(id, out var taken);
        if (!result.Applied || taken == null) return (false, result.Reason, "");
        Mod.Log("Vance papers: " + player + " took down " + taken.Item + ".");
        Mod.Changed();
        return (true, "taken", taken.Item);
    }

    // ---- the sheets in the world ----------------------------------------------------------------------------------

    private static void Show()
    {
        long revision = Mod.Engine.Revision;
        if (revision == _revision && _root != null) return;
        _revision = revision;
        if (_root == null) { _root = new GameObject("Based_VancePapers"); Sheets.Clear(); }
        var papers = Mod.Engine.Papers();
        foreach (string gone in Sheets.Keys.Where(id => papers.All(p => p.Id != id || p.Lying != Sheets[id].Lying)).ToArray())
        {
            Object.Destroy(Sheets[gone].Root);
            Sheets.Remove(gone);
        }
        for (int i = 0; i < papers.Count; i++)
        {
            var paper = papers[i];
            if (Sheets.ContainsKey(paper.Id)) continue;
            try { Sheets[paper.Id] = new Hung { Root = Sheet(paper, i), Lying = paper.Lying }; }
            catch (Exception error)
            {
                Sheets[paper.Id] = new Hung { Root = new GameObject("Based_BrokenPaper"), Lying = paper.Lying };
                Mod.Error("Vance papers: " + paper.Item + " could not be shown: " + error);
            }
        }
    }

    private static GameObject Sheet(HungPaper paper, int index)
    {
        var root = new GameObject("Based_Paper_" + paper.Item);
        root.transform.SetParent(_root!.transform, false);
        var wall = Quaternion.Euler(0f, paper.Yaw, 0f);
        var away = wall * Vector3.forward;
        // Sheets that overlap keep a hair of distance, so they do not flicker.
        float gap = Gap + index % 12 * .0008f;
        var at = new Vector3(paper.X, paper.Y, paper.Z);
        root.transform.SetPositionAndRotation(paper.Lying ? at + away * .4f + Vector3.up * gap : at + away * gap, paper.Lying ? Quaternion.LookRotation(Vector3.up, -away) : wall);
        VancePaperSheet.BuildItem(root.transform, paper.Item, Vector3.zero, Quaternion.identity, paper.Roll, pinned: !paper.Lying);
        string id = paper.Id, item = paper.Item;
        int day = paper.Arg;
        bool readable = VancePaperSheet.Readable(item);
        var size = VancePaperSheet.SizeOf(VancePaperSheet.LookOf(item));
        var target = VanceTripKit.Interact(root.transform, "Paper " + item, new Vector3(0f, 0f, .02f), new Vector3(size.x + .02f, size.y + .02f, .05f),
            () => Text.T(readable ? "Read (hold to take)" : "Hold to take"), () => { _pressed = id; _pressedAt = Time.unscaledTime; });
        target.onInteractEnd.AddListener((UnityEngine.Events.UnityAction)(() =>
        {
            if (_pressed != id) return;
            _pressed = "";
            if (readable) VancePaperSheet.Read(item, day);
        }));
        return root;
    }

    // Host: the wall behind a paper went away, so the paper lies on the floor in front of the hole.
    private static void DropLoose()
    {
        if (Time.unscaledTime < _nextDrop) return;
        _nextDrop = Time.unscaledTime + 1f;
        bool any = false;
        foreach (var paper in Mod.Engine.Papers())
        {
            var at = new Vector3(paper.X, paper.Y, paper.Z);
            if (paper.Lying || !WallOpenings.Open(at)) continue;
            var from = at + Quaternion.Euler(0f, paper.Yaw, 0f) * Vector3.forward * .4f;
            float floor = Physics.Raycast(from, Vector3.down, out var hit, 6f, Mask(), QueryTriggerInteraction.Ignore) ? hit.point.y : at.y - 1.5f;
            var drop = Mod.Engine.DropPaper(paper.Id, floor);
            Mod.Log("Vance papers: the wall behind " + paper.Item + " is open; it falls to the floor (" + drop.Reason + ").");
            any |= drop.Applied;
        }
        if (any) Mod.Changed();
    }

    internal static void Reset()
    {
        if (_root != null) Object.Destroy(_root);
        if (_ghost != null) Object.Destroy(_ghost);
        _root = _ghost = null;
        Sheets.Clear();
        _ghostItem = _pressed = "";
        _revision = -1;
        _busyUntil = _nextDrop = 0f;
        WallAhead = false;
    }

#if DEBUG
    // Hangs the paper in the hand on the wall ahead, as the click does.
    internal static string DebugHang()
    {
        string item = Held();
        if (item.Length == 0) return "no paper in the hand";
        if (!Wall(VancePaperSheet.SizeOf(VancePaperSheet.LookOf(item)), out var at, out var normal, out string why)) return "no wall: " + why;
        Hang(item, at, normal);
        return "hanging " + item + " at " + at;
    }

    internal static string DebugTake()
    {
        var first = Mod.Engine.Papers().FirstOrDefault();
        if (first == null) return "no paper hangs";
        TakeDown(first.Id);
        return "taking " + first.Item;
    }

    internal static string Describe()
    {
        string wall = "no camera";
        if (PlayerSingleton<PlayerCamera>.InstanceExists) wall = Wall(VancePaperSheet.Size, out _, out _, out string why) ? "wall ahead" : why;
        return Mod.Engine.Papers().Count + " papers in the state, " + Sheets.Values.Count(s => s.Root != null) + " shown, in the hand " + (Held().Length > 0 ? Held() : "none") + ", ahead: " + wall + "; " +
            string.Join(" ", Mod.Engine.Papers().Select(p => p.Item + (p.Lying ? " lying" : "") + "(" + p.X.ToString("0.00") + "," + p.Y.ToString("0.00") + "," + p.Z.ToString("0.00") + ")")) + Pictures();
    }

    // What each hung polaroid draws: the photo of now, nothing, or a picture that is not the photo.
    private static string Pictures()
    {
        string text = "";
        foreach (var sheet in Sheets.Values)
            foreach (var part in sheet.Root != null ? sheet.Root.GetComponentsInChildren<MeshRenderer>(true) : Array.Empty<MeshRenderer>())
            {
                if (part.name != "Picture") continue;
                var map = part.sharedMaterial != null ? part.sharedMaterial.GetTexture("_BaseMap") : null;
                text += "; polaroid picture " + (map == null ? "none" : VanceNapPhoto.Is(map) ? "photo" : "other " + map.name);
            }
        return text;
    }
#endif
}
