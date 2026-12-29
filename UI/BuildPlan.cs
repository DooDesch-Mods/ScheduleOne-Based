using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Based.Content;
using Based.Core;
using Based.Runtime;
using Newtonsoft.Json;
using Sideload.Api;
using UnityEngine;
using UnityEngine.UI;

namespace Based.UI;

internal static class BuildPlan
{
    internal const string SurfaceId = "based-plan";
    private const float PushInterval = .25f;
    private const float PixelsPerMetre = 30f, MaxDrawingWidth = 260f, MaxDrawingHeight = 145f;
    private const float WallPixels = 4f;
    private static GameObject? _root;
    private static SurfaceHandle? _surface;
    private static bool _closeRequested;
    private static string _notice = "", _lastPushed = "", _noticeUpgrade = "", _selected = "";
    private static UpgradeStage _noticeStage;
    private static float _nextPush;
    private static Il2CppScheduleOne.State.State? _gameState;
    private static IntPtr _gameStateParent;
    private static bool _gameStatePushed;
    private static volatile bool _gameStateLeft;
    // The state every build had when the player last closed the board, so the page plays what changed since then once.
    private static readonly Dictionary<string, string> Seen = new(StringComparer.Ordinal);
    private static readonly HashSet<string> WithoutPhoto = new(StringComparer.Ordinal);
    internal static SiteDefinition? Site { get; private set; }
    // Opened from the folder rather than in the vendor's conversation, so nothing else holds the mouse or ends the plan.
    internal static bool Standalone { get; private set; }

    internal static void Open(SiteDefinition site, bool standalone = false)
    {
        if (_root != null) return;
        if (!Surfaces.Available) throw new InvalidOperationException("Sideload Surfaces is required for the construction plan.");
        _root = new GameObject("Based_ConstructionPlan");
        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 2000;
        _root.AddComponent<GraphicRaycaster>();
        var scaler = _root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.matchWidthOrHeight = .5f;
        var holder = new GameObject("Plan");
        var rect = holder.AddComponent<RectTransform>();
        rect.SetParent(_root.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        Site = site;
        Standalone = standalone;
        _notice = _lastPushed = "";
        _selected = _noticeUpgrade = "";
        Payments.ClearSettledStatus();
        Mod.PlanOpened(site, Marked(site));
        if (standalone) PushGameState();
        _surface = Surfaces.Mount(rect, SurfaceId, "Based.Assets.based", designShortSide: 540)
            .OnCall("plan.state", _ => State(site))
            .OnCall("plan.take", _ =>
            {
                RememberNoticeStage(site);
                _notice = ProjectFolder.Give(site);
                return _notice;
            })
            .OnCall("plan.buy", kind =>
            {
                if (kind != "rights" && kind != "construction" && kind != "movers")
                {
                    Mod.Warn("Construction plan sent an unknown purchase: " + kind);
                    return "invalid-purchase";
                }
                Payments.ClearSettledStatus();
                string upgradeId = RememberNoticeStage(site);
                // The list of builds sells only the permit they all need.
                if (upgradeId.Length == 0 && site.Menu && kind == "rights") upgradeId = site.UpgradeId;
                if (upgradeId.Length == 0)
                {
                    Mod.Warn("Construction plan sent a purchase while it shows the list of builds.");
                    return "invalid-purchase";
                }
                _notice = Mod.Purchase(site, upgradeId, kind == "rights" ? PurchaseKind.Rights : PurchaseKind.Construction, kind == "movers");
                if (kind == "rights" && upgradeId == site.UpgradeId && _notice.Length == 0) ProjectFolder.GiveAfterPayment(site);
                return _notice;
            })
            .OnCall("plan.select", upgradeId =>
            {
                upgradeId ??= "";
                if (upgradeId.Length > 0 && (!Listed(site).Contains(upgradeId) || !Mod.Shown(site, upgradeId)))
                {
                    Mod.Warn("Construction plan sent an unknown build: '" + upgradeId + "' for " + site.Base.Id + ".");
                    return "invalid-build";
                }
                _selected = upgradeId;
                _notice = "";
                Payments.ClearSettledStatus();
                Mod.PlanOpened(site, Marked(site));
                Mod.Log("Construction plan of " + site.Base.Id + " shows " + (upgradeId.Length > 0 ? upgradeId : "the list of builds") + ".");
                return "ok";
            })
            .OnCall("plan.undo", _ =>
            {
                Payments.ClearSettledStatus();
                string upgradeId = RememberNoticeStage(site);
                if (upgradeId.Length == 0)
                {
                    Mod.Warn("Construction plan sent an undo while it shows the list of builds.");
                    return "invalid-undo";
                }
                _notice = Mod.Undo(site, upgradeId);
                // The answer belongs to the stage the build went back to.
                RememberNoticeStage(site);
                return _notice;
            })
            .OnCall("plan.sound", name => PlanSounds.Play(name) ? "ok" : "unknown-sound")
            .OnCall("plan.close", _ => { _closeRequested = true; return "ok"; });
        Content.Guests.GuestPhoto.Publish(site, (name, png) => _surface.Image(name, png));
        Mod.Log("Construction plan opened for " + site.Base.Id + ".");
    }

    internal static void Tick()
    {
        if (_closeRequested)
        {
            _closeRequested = false;
            Mod.EndPlan();
            return;
        }
        if (_gameStateLeft)
        {
            _gameStateLeft = false;
            // Right-click or Escape on a build goes back to the list of builds; on the list it closes the plan.
            if (Site != null && _selected.Length > 0)
            {
                _selected = "";
                _notice = "";
                _gameStatePushed = false;
                PushGameState();
                Mod.PlanShows(Site, Marked(Site));
                _lastPushed = "";
                _nextPush = 0f;
                Mod.Log("Construction plan of " + Site.Base.Id + " went back to the list of builds (right-click or Escape).");
                return;
            }
            Close("the game left its UI state (right-click or Escape)");
            return;
        }
        if (Site == null || Time.unscaledTime < _nextPush) return;
        _nextPush = Time.unscaledTime + PushInterval;
        string state = State(Site);
        if (state == _lastPushed) return;
        _lastPushed = state;
        _surface?.Emit("plan.changed", state);
    }

    internal static void Close(string reason)
    {
        Mod.ClearOutlines();
        if (_root == null) return;
        Mod.Log("Construction plan closed because " + reason + ".");
        if (Site != null) NoteSeen(Site, overwrite: true);
        PopGameState();
        Surfaces.Unmount(SurfaceId);
        UnityEngine.Object.Destroy(_root);
        _root = null;
        _surface = null;
        Site = null;
        Standalone = false;
        _closeRequested = false;
        ProjectFolder.NoteClosed();
    }

    // The game's own UI state frees the mouse, stops the player and answers Escape.
    private static void PushGameState()
    {
        _gameStateLeft = false;
        var inGame = Il2CppScheduleOne.SceneState.Current?.InGame;
        if (inGame == null) throw new InvalidOperationException("The game has no in-game state machine.");
        if (_gameState == null || _gameStateParent != inGame.Pointer)
        {
            var parent = inGame.TryCast<Il2CppScheduleOne.State.IStateMachine>() ?? new Il2CppScheduleOne.State.IStateMachine(inGame.Pointer);
            _gameState = new Il2CppScheduleOne.State.State("Based_ConstructionPlan", parent, Il2CppScheduleOne.State.StateProperties.EPreset.UINoInventory, null);
            _gameState.EnableAutoExitListener(1);
            _gameState.add_OnRemovedFromStack(Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Il2CppSystem.Action>((Action)GameStateRemoved));
            _gameStateParent = inGame.Pointer;
        }
        _gameState.PushToDefaultParent();
        _gameStatePushed = true;
        Mod.Log("Construction plan pushed the game's UI state.");
    }

    // Called from inside the state machine's pop, so the plan closes on the next frame.
    private static void GameStateRemoved()
    {
        if (_gameStatePushed) _gameStateLeft = true;
    }

    private static void PopGameState()
    {
        if (!_gameStatePushed || _gameState == null) return;
        _gameStatePushed = false;
        _gameStateLeft = false;
        try { _gameState.RemoveFromDefaultParent(); }
        catch (Exception error) { Mod.Warn("Leaving the game's UI state failed: " + error.Message); }
    }

    private static string Price(int amount) => string.Format(CultureInfo.InvariantCulture, "${0:N0}", amount);

    internal static string State(SiteDefinition site) => State(site, Standalone, wall: false);

    // The page on the folder: everything the plan reports, nothing to press.
    internal static string WallState(SiteDefinition site) => State(site, readOnly: true, wall: true);

    // A refusal belongs to the stage and upgrade it was given for, so it ends when either moves on.
    private static string RememberNoticeStage(SiteDefinition site)
    {
        string upgradeId = _selected;
        _noticeUpgrade = upgradeId;
        _noticeStage = upgradeId.Length > 0 ? Mod.Engine.GetUpgrade(site.Base.Id, upgradeId).Stage : default;
        return upgradeId;
    }

    // The build whose blockers the world outlines: the one on the page, or on the list the one under construction.
    private static string Marked(SiteDefinition site) => _selected.Length > 0 ? _selected : Mod.Constructing(site) ?? "";

    // The builds of the list in order. A permit is no build; the list sells it below the photos.
    private static IEnumerable<string> Listed(SiteDefinition site) => site.Menu ? site.FollowUps.Select(f => f.UpgradeId) : site.BuildIds;

    // Why a build cannot be ordered now, or empty. The engine refuses the same purchases.
    private static string LockReason(SiteDefinition site, string upgradeId)
    {
        var stage = Mod.StageOf(site, upgradeId);
        if (stage is UpgradeStage.Constructing or UpgradeStage.Complete) return "";
        if (site.Menu && Mod.StageOf(site, site.UpgradeId) != UpgradeStage.Complete) return Text.T("Needs a building permit first.");
        string? building = Mod.Constructing(site);
        if (building != null) return Text.T("Locked until {0} is finished.", NameOf(site, building));
        var missing = site.UpgradeOf(upgradeId).Prerequisites.FirstOrDefault(p => Mod.StageOf(site, p) != UpgradeStage.Complete);
        return missing != null ? Text.T("Needs {0} first.", Mod.Shown(site, missing) ? NameOf(site, missing) : Mystery) : "";
    }

    private const string Mystery = "???";

    // The first upgrade has no list name of its own; the plan drawing names its new room.
    private static string NameOf(SiteDefinition site, string upgradeId) => Text.T(site.FollowUp(upgradeId)?.ListName
        ?? site.Plan.FirstOrDefault(r => r.Kind == PlanRoomKind.New && r.Label != null).Label ?? site.Title);

    private static string CardState(SiteDefinition site, string upgradeId) =>
        !Mod.Shown(site, upgradeId) ? "mystery"
        : Mod.StageOf(site, upgradeId) switch
        {
            UpgradeStage.Complete => "done",
            UpgradeStage.Constructing => "building",
            _ => LockReason(site, upgradeId).Length > 0 ? "locked" : "open"
        };

    private static string SeenKey(SiteDefinition site, string upgradeId) => site.Base.Id + "/" + upgradeId;

    // Without overwrite only builds nobody has looked at yet are noted: the state a loaded save starts with.
    internal static void NoteSeen(SiteDefinition site, bool overwrite)
    {
        foreach (string id in Listed(site))
            if (overwrite || !Seen.ContainsKey(SeenKey(site, id))) Seen[SeenKey(site, id)] = CardState(site, id);
    }

    internal static void ForgetSeen() => Seen.Clear();

    // The photo of the finished build in the page's folder; a build without one hangs up the mystery photo.
    private static string Photo(string upgradeId, string state, bool guest)
    {
        const string None = "photo-mystery";
        if (state == "mystery") return None;
        if (guest) return Content.Guests.GuestPhoto.NameOf(upgradeId);
        string name = "photo-" + upgradeId.Replace('.', '-');
        if (typeof(BuildPlan).Assembly.GetManifestResourceInfo("Based.Assets.based." + name + ".jpg") != null) return name;
        if (WithoutPhoto.Add(upgradeId)) Mod.Warn("No photo for the build " + upgradeId + " (Assets/based/" + name + ".jpg); the board shows the mystery photo.");
        return None;
    }

    private static object Card(SiteDefinition site, string upgradeId, bool wall)
    {
        string cardState = CardState(site, upgradeId);
        bool mystery = cardState == "mystery";
        var upgrade = site.UpgradeOf(upgradeId);
        var state = Mod.Engine.GetUpgrade(site.Base.Id, upgradeId);
        int staff = site.FollowUp(upgradeId)?.Staff ?? 0;
        int nights = upgrade.ConstructionCycles + (state.RainDelayed ? 1 : 0);
        bool building = cardState == "building";
        bool atOnce = Mod.Engine.SkipsNights && cardState == "open";
        return new
        {
            id = upgradeId,
            name = mystery ? Mystery : NameOf(site, upgradeId),
            price = mystery || cardState == "done" || building ? ""
                : atOnce && !upgrade.IsPermit ? Price(Mod.Engine.PriceOf(site.Base.Id, Mod.Ordered(site, upgradeId)))
                : Price(upgrade.ConstructionPrice + (state.Stage == UpgradeStage.RightsMissing ? upgrade.RightsPrice : 0)),
            nights = mystery || cardState == "done" || atOnce ? ""
                : building ? ConstructionJournal.NightsLeft(Math.Max(0, upgrade.ConstructionCycles - state.CompletedCycles)) : Nights(nights),
            staff = !mystery && staff > 0 ? Text.T("+{0} staff", staff) : "",
            state = cardState,
            seen = !wall && Seen.TryGetValue(SeenKey(site, upgradeId), out string? seen) ? seen : cardState,
            stamp = cardState == "done" ? Text.T("Finished") : "",
            strip = building ? Text.T("Under construction") : "",
            nightsTotal = building ? nights : 0,
            nightsDone = building ? Math.Min(nights, state.CompletedCycles + (state.RainDelayed ? 1 : 0)) : 0,
            status = cardState == "locked" ? LockReason(site, upgradeId) : cardState == "open" ? Text.T("Can be built now") : "",
            photo = Photo(upgradeId, cardState, site.Guest != null)
        };
    }

    private static string Nights(int nights) => nights == 1 ? Text.T("One night") : Text.T("{0} nights", nights);

    // Every build of the site as a photo, whether it can be ordered or not.
    private static string ListState(SiteDefinition site, bool wall)
    {
        bool owned = Mod.Owns(site);
        bool broken = Mod.Failure.Length > 0;
        var ids = Listed(site).ToArray();
        bool permit = site.Menu && Mod.StageOf(site, site.UpgradeId) != UpgradeStage.Complete;
        var skipped = ids.Select(id => (Id: id, Parts: SkippedBuilds.Of(site, id))).FirstOrDefault(s => s.Parts.Count > 0);
        return JsonConvert.SerializeObject(new
        {
            mode = "menu",
            title = Text.T(site.Title),
            wall,
            count = ids.Count(id => Mod.StageOf(site, id) == UpgradeStage.Complete) + " / " + ids.Length,
            hint = permit || wall ? "" : Text.T("Pick a build."),
            builds = ids.Select(id => Card(site, id, wall)).ToArray(),
            permit = permit && !wall ? Text.T("Buy permit") + " - " + Price(site.Upgrade.RightsPrice) : "",
            canBuyPermit = permit && owned && !broken,
            take = !wall && ProjectFolder.Offered(site) ? Text.T("Take the project folder") : "",
            notice = broken ? Text.T("Construction paused because the expansion could not be applied.")
                : !owned ? Text.T(site.BuyFirst)
                : Mod.HeldAt(site).Length > 0 && Mod.Constructing(site) != null ? Text.T("On hold: move {0} off the red walls.", Text.Items(Mod.HeldAt(site)))
                : _noticeUpgrade.Length == 0 && _notice.Length > 0 && !wall ? _notice
                : skipped.Id != null ? SkippedBuilds.Sentence(site, skipped.Id, skipped.Parts[0], translate: true) : "",
            payment = wall ? "" : Payments.StatusText
        });
    }

    // A named room counts the unnamed rooms of its kind that join it, directly or through each other (the sweatshop's
    // side strips). A part standing apart, like the loft's outside stair, keeps the number the same in every state.
    private static float LabelArea(PlanRoom named, IReadOnlyList<PlanRoom> rooms)
    {
        const float Touch = .05f;
        var joined = new List<PlanRoom> { named };
        var open = rooms.Where(o => o.Kind == named.Kind && o.Label == null).ToList();
        for (bool grew = true; grew;)
        {
            grew = false;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var o = open[i];
                if (!joined.Any(j => o.MinX <= j.MaxX + Touch && j.MinX <= o.MaxX + Touch && o.MinZ <= j.MaxZ + Touch && j.MinZ <= o.MaxZ + Touch)) continue;
                joined.Add(o);
                open.RemoveAt(i);
                grew = true;
            }
        }
        return joined.Sum(o => (o.MaxX - o.MinX) * (o.MaxZ - o.MinZ));
    }

    private static string State(SiteDefinition site, bool readOnly, bool wall)
    {
        // The page on the folder always lists every build.
        string upgradeId = wall ? "" : _selected;
        if (upgradeId.Length == 0) return ListState(site, wall);
        var followUp = site.FollowUp(upgradeId);
        var state = Mod.Engine.GetUpgrade(site.Base.Id, upgradeId);
        var upgrade = site.UpgradeOf(upgradeId);
        var expansion = Mod.Engine.GetUpgrade(site.Base.Id, site.UpgradeId);
        string phase = Mod.Engine.CurrentPhase(state.BaseId, state.UpgradeId) ?? "";
        int nights = Math.Max(0, upgrade.ConstructionCycles - state.CompletedCycles);
        // The night rain took is part of this build's work.
        int totalNights = upgrade.ConstructionCycles + (state.RainDelayed ? 1 : 0);
        bool ordering = state.Stage is UpgradeStage.RightsMissing or UpgradeStage.RightsOwned;
        string reason = LockReason(site, upgradeId);
        // The vendor sells the first upgrade; the folder orders everything after it.
        bool locked = readOnly && followUp == null && !site.Found;
        bool rightsSold = upgrade.RightsPrice > 0;
        bool buyRights = rightsSold && state.Stage == UpgradeStage.RightsMissing;
        string done = followUp?.Done ?? "Ready to move in";
        bool owned = Mod.Owns(site);
        bool broken = Mod.Failure.Length > 0;
        // A build with its own drawing marks its own openings; the others mark the first upgrade's.
        bool ownPlan = followUp is { Plan.Count: > 0 };
        var missing = SkippedBuilds.Of(site, upgradeId);
        // The crew's move is offered while something stands on the walls this order would open.
        bool offerMovers = !Mod.Engine.SkipsNights && !locked && !buyRights && ordering && owned && !broken && reason.Length == 0
            && Mod.BlockingItems(site, upgradeId).Length > 0;
        // With build nights skipped one order pays for every build the site still lacks.
        bool atOnce = ordering && !buyRights && Mod.Engine.SkipsNights;
        int construction = atOnce ? Mod.Engine.PriceOf(site.Base.Id, Mod.Ordered(site, upgradeId)) : upgrade.ConstructionPrice;
        var heldByCrew = state.Stage == UpgradeStage.Constructing ? CrewMoves.HeldNames(site, upgradeId) : Array.Empty<string>();
        return JsonConvert.SerializeObject(new
        {
            mode = "plan",
            back = Text.T("All builds"),
            card = Card(site, upgradeId, wall),
            title = Text.T(followUp?.Title ?? site.Title),
            status = state.Stage switch
            {
                UpgradeStage.Complete => Text.T(done),
                UpgradeStage.Constructing => Text.T(site.PhaseTitles.TryGetValue(phase, out string? title) ? title : "Construction confirmed"),
                _ => ""
            },
            progress = state.Stage == UpgradeStage.Constructing ? ConstructionJournal.NightsLeft(nights) : "",
            stage = state.Stage.ToString(),
            buyKind = buyRights ? "rights" : "construction",
            ordering,
            wall,
            canOrder = ordering && !locked,
            canBuy = owned && !broken && ordering && !locked && reason.Length == 0,
            take = !locked && (site.Menu || followUp == null) && ProjectFolder.Offered(site) ? Text.T("Take the project folder") : "",
            undo = !locked && missing.Count > 0 && NativeBus.IsHost ? Text.T("Undo build") + " - " + Price(state.ConstructionPaid) : "",
            buy = buyRights ? Text.T("Buy rights") + " - " + Price(upgrade.RightsPrice)
                : Text.T("Order construction") + " - " + Price(construction),
            movers = offerMovers ? Text.T("With the crew's move") + " - " + Price(upgrade.ConstructionPrice + CrewMove.Fee) : "",
            rightsShown = rightsSold,
            rightsLabel = Text.T("Expansion rights"),
            rights = Price(upgrade.RightsPrice),
            rightsPaid = state.Stage != UpgradeStage.RightsMissing,
            constructionLabel = Text.T("Construction"),
            construction = Price(construction),
            constructionPaid = state.Stage >= UpgradeStage.Constructing,
            duration = atOnce ? "" : totalNights == 1 ? Text.T("One night of work") : Text.T("{0} nights of work", totalNights),
            cash = Text.T("Cash only"),
            notes = (heldByCrew.Length > 0
                    // The crew holds the room: the site's own rules about using it and clearing walls no longer apply.
                    ? Notes(null, null, upgrade, state.Stage, state.RainDelayed)
                    : Notes(site, followUp, upgrade, state.Stage, state.RainDelayed))
                .Concat(offerMovers ? new[] { Text.T("For {0} more, the crew moves what stands on the red walls and puts it back after the build. Nothing can be placed in the room until then.", Price(CrewMove.Fee)) } : Array.Empty<string>())
                .Concat(heldByCrew.Length > 0
                    ? new[] { Text.T("The crew holds {0} until the build is done.", Text.Items(string.Join(Text.ItemSeparator, heldByCrew))) } : Array.Empty<string>())
                .ToArray(),
            notice = broken ? Text.T("Construction paused because the expansion could not be applied.")
                : !owned ? Text.T(site.BuyFirst)
                : Mod.HeldAt(site).Length > 0 && Mod.Constructing(site) != null ? Text.T("On hold: move {0} off the red walls.", Text.Items(Mod.HeldAt(site)))
                : reason.Length > 0 && ordering ? reason
                : locked && ordering ? Text.T(site.OrderEntry)
                : state.Stage == _noticeStage && upgradeId == _noticeUpgrade && _notice.Length > 0 ? _notice
                : missing.Count > 0 ? SkippedBuilds.Sentence(site, upgradeId, missing[0], translate: true) : "",
            // The confirmation answers a purchase, so it ends with the ordering. Every other status stays until it clears.
            payment = locked || (!ordering && Payments.StatusText == Text.T("Payment confirmed.")) ? "" : Payments.StatusText,
            steps = Steps(site, upgrade, state, phase, done),
            drawing = Drawing(site.PlanOf(upgradeId), ownPlan ? state.Stage : expansion.Stage)
        });
    }

    // Without a site, only the crew's own notes: used while the crew holds the room.
    private static string[] Notes(SiteDefinition? site, SiteFollowUp? followUp, UpgradeDefinition upgrade, UpgradeStage stage, bool rainDelayed)
    {
        if (stage == UpgradeStage.Complete) return Array.Empty<string>();
        var notes = (followUp?.Notes ?? site?.Restrictions ?? Array.Empty<string>()).Select(r => Text.T(r)).ToList();
        if (stage == UpgradeStage.Constructing)
            notes.Add(Text.T(upgrade.Phases.Count > 0 ? "The crew finishes one stage each night you sleep." : "The crew builds it the night you sleep."));
        if (stage == UpgradeStage.Constructing && rainDelayed) notes.Add(Text.T("Rain cost this build one night."));
        return notes.ToArray();
    }

    private static object[] Steps(SiteDefinition site, UpgradeDefinition upgrade, UpgradeState state, string phase, string done)
    {
        bool complete = state.Stage == UpgradeStage.Complete;
        int current = upgrade.Phases.ToList().FindIndex(p => p.Id == phase);
        var steps = upgrade.Phases.Select((p, i) => (object)new
        {
            label = Text.T(site.PhaseTitles[p.Id]),
            state = complete || i < current ? "done" : i == current ? "active" : "todo"
        }).ToList();
        steps.Add(new { label = Text.T(done), state = complete ? "done" : "todo" });
        return steps.ToArray();
    }

    // Lays the site's rectangles out in pixels with north at the top. The marks on the walls end with the construction.
    private static object Drawing(IReadOnlyList<PlanRoom> plan, UpgradeStage stage)
    {
        var solid = plan.Where(r => r.Kind != PlanRoomKind.Opening).ToArray();
        float minX = solid.Min(r => r.MinX), maxX = solid.Max(r => r.MaxX);
        float minZ = solid.Min(r => r.MinZ), maxZ = solid.Max(r => r.MaxZ);
        // A large site shrinks to the space left of the text instead of running off the paper.
        float scale = Mathf.Min(PixelsPerMetre, MaxDrawingWidth / (maxX - minX), MaxDrawingHeight / (maxZ - minZ));
        Box Place(float x0, float z0, float x1, float z1) => new(
            (x0 - minX) * scale,
            (maxZ - z1) * scale,
            (x1 - x0) * scale,
            (z1 - z0) * scale);
        var cuts = stage == UpgradeStage.Complete ? Array.Empty<PlanRoom>() : plan.Where(r => r.Kind == PlanRoomKind.Opening).ToArray();
        return new
        {
            width = Mathf.Ceil((maxX - minX) * scale),
            height = Mathf.Ceil((maxZ - minZ) * scale),
            fills = solid.Select(r =>
            {
                // A pixel of overlap keeps the paper from showing between two rooms of one colour.
                var box = Place(r.MinX, r.MinZ, r.MaxX, r.MaxZ);
                return new { kind = r.Kind.ToString().ToLowerInvariant(), left = box.left - .5f, top = box.top - .5f, width = box.width + 1f, height = box.height + 1f };
            }).ToArray(),
            walls = Outline(solid).Select(w => Thick(Place(w.x0, w.z0, w.x1, w.z1))).ToArray(),
            cuts = cuts.Select(r => Place(r.MinX, r.MinZ, r.MaxX, r.MaxZ)).ToArray(),
            labels = solid.Where(r => r.Label != null).Select(r =>
            {
                var box = Place(r.MinX, r.MinZ, r.MaxX, r.MaxZ);
                float area = LabelArea(r, solid);
                return new
                {
                    box.left,
                    box.top,
                    box.width,
                    box.height,
                    area = Mathf.RoundToInt(area).ToString(CultureInfo.InvariantCulture) + " m²",
                    name = Text.T(r.Label!)
                };
            }).ToArray()
        };
    }

    private readonly record struct Box(float left, float top, float width, float height);

    private static Box Thick(Box line) =>
        new(line.left - WallPixels / 2, line.top - WallPixels / 2, line.width + WallPixels, line.height + WallPixels);

    // The rooms' edges cut the plan into cells; a wall runs wherever a covered cell meets an empty one.
    private static List<(float x0, float z0, float x1, float z1)> Outline(PlanRoom[] rooms)
    {
        var xs = rooms.SelectMany(r => new[] { r.MinX, r.MaxX }).Distinct().OrderBy(v => v).ToArray();
        var zs = rooms.SelectMany(r => new[] { r.MinZ, r.MaxZ }).Distinct().OrderBy(v => v).ToArray();
        bool Covered(int i, int j) =>
            i >= 0 && j >= 0 && i < xs.Length - 1 && j < zs.Length - 1
            && rooms.Any(r => r.MinX <= xs[i] && r.MaxX >= xs[i + 1] && r.MinZ <= zs[j] && r.MaxZ >= zs[j + 1]);
        var walls = new List<(float x0, float z0, float x1, float z1)>();
        // Pieces in a line become one wall, so rounding cannot leave a step where two of them meet.
        void Add(float x0, float z0, float x1, float z1)
        {
            int joined = walls.FindIndex(w => x0 == x1 ? w.x0 == x0 && w.x1 == x0 && w.z1 == z0 : w.z0 == z0 && w.z1 == z0 && w.x1 == x0);
            if (joined < 0) walls.Add((x0, z0, x1, z1));
            else walls[joined] = (walls[joined].x0, walls[joined].z0, x1, z1);
        }
        for (int i = 0; i < xs.Length - 1; i++)
        for (int j = 0; j < zs.Length - 1; j++)
        {
            if (!Covered(i, j)) continue;
            if (!Covered(i - 1, j)) Add(xs[i], zs[j], xs[i], zs[j + 1]);
            if (!Covered(i + 1, j)) Add(xs[i + 1], zs[j], xs[i + 1], zs[j + 1]);
        }
        for (int j = 0; j < zs.Length - 1; j++)
        for (int i = 0; i < xs.Length - 1; i++)
        {
            if (!Covered(i, j)) continue;
            if (!Covered(i, j - 1)) Add(xs[i], zs[j], xs[i + 1], zs[j]);
            if (!Covered(i, j + 1)) Add(xs[i], zs[j + 1], xs[i + 1], zs[j + 1]);
        }
        return walls;
    }
}
