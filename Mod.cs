using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Based.Content;
using Based.Content.Ming;
using Based.Core;
using Based.Persistence;
using Based.Runtime;
using Based.UI;
using HarmonyLib;
using Il2CppFishNet;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Dialogue;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.Persistence;
using Il2CppScheduleOne.UI;
using Il2CppScheduleOne.Variables;
using MapExpansions;
using MelonLoader;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Events;
#if SNITCH
using Snitch.Api;
#endif

[assembly: MelonInfo(typeof(Based.Mod), "Based", DooDesch.ModVersion.Current, "DooDesch", "https://github.com/DooDesch-Mods/ScheduleOne-Based")]
[assembly: MelonGame("TVGS", "Schedule I")]
[assembly: MelonAdditionalDependencies("MapExpansions", "Personnel", "Sideload")]

namespace Based;

public sealed class Mod : MelonMod
{
    private const string Wire = "BASED-STATE1:";
    private const float VendorWarnAfter = 30f;
    private const float RequestInterval = 5f, ProgressInterval = 2f;
    private const float PlanRequestTimeout = 3f;
    private const float HoldCheckInterval = 1f;
    // Counted from the moment the loading screen is closed: it still fades out then, and a notice sent during the fade
    // is gone before it is seen.
    private const float PausedNoticeDelay = 5f;

    // Built on first use, not in the type initializer: the site types need S1API, and the missing-mods check has to
    // run first so a missing S1API still reaches the player.
    private static IReadOnlyList<SiteDefinition>? _sites;
    internal static IReadOnlyList<SiteDefinition> Sites => _sites ??= new[]
        { MingSite.Create(), Content.StorageUnit.StorageSite.Create(), Content.Bungalow.BungalowSite.Create(), Content.MotelRoom.MotelSite.Create(),
          Content.Sewer.SewerSite.Create(), Content.Backrooms.BackroomsSite.Create(), Content.Barn.BarnSite.Create() };
    // The vendors that name missing mods, without building the sites.
    private static readonly (string NpcId, string ContainerId, string Choice)[] NoticeVendors =
    {
        (MingSite.VendorNpcId, MingSite.VendorContainerId, MingSite.RequestChoice),
        (Content.MotelRoom.MotelSite.VendorNpcId, Content.MotelRoom.MotelSite.VendorContainerId, Content.MotelRoom.MotelSite.RequestChoice)
    };
    internal static Mod Instance { get; private set; } = null!;
    internal static UpgradeEngine Engine { get; private set; } = null!;
    // Set when the world and the saved state no longer match; only this blocks saving.
    internal static string Failure { get; private set; } = "";
    // Per base id: the names of the items that held that site's build back last night. A hold stops only its own site.
    private static Dictionary<string, string> _holds = new(StringComparer.Ordinal);
    internal static IReadOnlyDictionary<string, string> Holds => _holds;
    internal static string HeldAt(SiteDefinition site) => _holds.TryGetValue(site.Base.Id, out string? names) ? names : "";

    private sealed class Vendor
    {
        public S1API.Entities.NPC Npc = null!;
        // Empty for menu sites, whose vendor offers one entry for all of them.
        public DialogueController.DialogueChoice? Choice;
        public DialogueHandler Handler = null!;
    }

    private static readonly Dictionary<SiteDefinition, Vendor> Vendors = new();
    private static readonly HashSet<SiteDefinition> MissingVendors = new();
    private static readonly Dictionary<int, string> PeerSnapshots = new();
    private static readonly List<BuildableItem> Outlined = new();
    private static readonly HashSet<string> ContainedErrors = new();
    private static readonly HashSet<string> NoticeBound = new(), NoticeMissing = new();
    private static SiteDefinition? _planRequest;
    private const float SaveLoadGrace = 3f;
    private static float _planRequestedAt, _nextBind, _nextRequest, _nextProgress, _nextHoldCheck, _loadedAt = -1;
    private static bool _main, _snapshotReceived, _worldDirty = true, _initialized, _waitingNetwork, _saveWarningShown;
    // The world shows the current construction state and nothing failed.
    internal static bool WorldSettled => !_worldDirty && Failure.Length == 0;

    /// <summary>False until Based started (it stays off for a missing or outdated required mod, or when its start
    /// failed); patches then leave the game alone.</summary>
    internal static bool Initialized => _initialized;
    // A loaded save holds started construction while required mods are missing; the player hears it once the game is loaded.
    private static string _pausedNotice = "";
    // When the loading screen was last seen closed; -1 while it is open.
    private static float _screenClearAt = -1;
    private static string _lastWorld = "", _lastAck = "";

    private sealed class HostAuthority : IAuthority
    {
        public bool CanMutate => InstanceFinder.IsServer;
    }

    public override void OnInitializeMelon()
    {
        Instance = this;
        Text.Register();
        try
        {
            _skipBuildNights = MelonPreferences.CreateCategory("Based", "Based").CreateEntry("SkipBuildNights", false, "Skip build nights",
                "A construction order pays for every build the site still lacks and finishes them at once. In co-op the host's setting counts.");
        }
        catch (Exception error) { LoggerInstance.Error("[Based] SkipBuildNights setting not set up: " + error); }
        try { StaffIdleLife.Initialize(); }
        catch (Exception error) { LoggerInstance.Error("[Based] Idle animations not set up: " + error); }
        try { ChatterDirector.Initialize(); }
        catch (Exception error) { LoggerInstance.Error("[Based] Staff chatter not set up: " + error); }
        try { Content.Barn.TripStage.Initialize(); }
        catch (Exception error) { LoggerInstance.Error("[Based] The setting for the trips not set up: " + error); }
        try { StaffReactions.Initialize(); }
        catch (Exception error) { LoggerInstance.Error("[Based] Staff reactions not set up: " + error); }
        MissingMods.Check();
        if (MissingMods.Any)
        {
            LoggerInstance.Error("Based stays off: " + MissingMods.Line + " " + string.Join(", ", NoticeVendors.Select(v => v.NpcId).Distinct()) + " names them in the dialogue.");
            // The patches serve the expansion and its save, and without S1API neither exists; several of them reach
            // S1API types and would throw on every call.
            if (!MissingMods.S1ApiLoaded)
            {
                HarmonyInstance.UnpatchSelf();
                LoggerInstance.Msg("Removed Based's patches; the game runs unchanged apart from the notice.");
            }
            return;
        }
        InitializeWithRequiredMods();
    }

    // Holds every first use of a required mod. The runtime resolves those types when it compiles this method, so
    // OnInitializeMelon must not contain them, and inlining would put them back there.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeWithRequiredMods()
    {
        SiteDefinition.ValidateAll(Sites);
        var foreignMenu = Sites.FirstOrDefault(s => s.Menu && s.VendorNpcId != PlanCopies.RayId && s.VendorNpcId != JenDesk.JenId);
        if (foreignMenu != null) throw new InvalidOperationException(foreignMenu.Base.Id + ": only Ray and Jen offer a menu of builds.");
        var plainJen = Sites.FirstOrDefault(s => !s.Menu && s.VendorNpcId == JenDesk.JenId);
        if (plainJen != null) throw new InvalidOperationException(plainJen.Base.Id + ": Jen only serves menu sites.");
        Engine = new UpgradeEngine(Sites.Select(s => s.Base), new HostAuthority());
        Engine.SkipSetting = () => _skipBuildNights?.Value ?? false;
        Engine.FinishedAtOnce += FinishedAtOnce;
        Log(Engine.SkipSetting() ? "Build nights are skipped (MelonPreferences Based.SkipBuildNights)." : "Builds take their nights (MelonPreferences Based.SkipBuildNights is off).");
        foreach (var site in Sites) site.RegisterWorld();
#if DEBUG
        DockProbe.Register();
        if (Environment.GetEnvironmentVariable("BASED_GCPROBE") == "1") GcProbe.Watch();
#endif
        Payments.Initialize(Engine, Changed);
        Payments.ValidatePurchase = ValidatePurchase;
        Payments.PurchaseApplied += SayPurchaseLine;
        NativeBus.HostReceived += ReceiveHost;
        NativeBus.ClientReceived += ReceiveClient;
        Tips.Listen();
        Secrets.Listen();
        Content.MotelRoom.MotelTunnel.Listen();
        Content.MotelRoom.VanceQuest.Listen();
        Content.MotelRoom.VanceStory.Listen();
        Content.MotelRoom.VanceHangouts.Listen();
        Content.MotelRoom.VanceFavours.Listen();
        Content.MotelRoom.VanceTrips.Listen();
        Content.MotelRoom.VanceRewards.Listen();
        Content.MotelRoom.VancePapers.Listen();
        Content.Sewer.SewerBlast.Listen();
        Content.Sewer.SewerOrder.Listen();
        Content.Sewer.SewerUnveil.Listen();
        FirstLook.Listen();
        Content.Barn.RyeSack.Listen();
        Content.Barn.DailyBread.Listen();
        Content.Barn.Beer.Listen();
        Content.Barn.BarnOffering.Listen();
        Content.Barn.LastSupper.Listen();
        Content.Barn.BreadLoaves.Listen();
        Content.Barn.BrewGear.Listen();
        Content.Barn.BarnTasting.Listen();
        MapExpansionsApi.PeerWorldStateRequested += SendSnapshot;
        S1API.GameTime.TimeManager.OnSleepStart += NightRain.SleepStarted;
        S1API.GameTime.TimeManager.OnSleepEnd += SleepEnded;
        foreach (var site in Sites) site.Crew?.Initialize(Log, Warn);
        Content.Guests.GuestCrew.Instance.Initialize(Log, Warn);
        Content.MotelRoom.MotelVance.Initialize();
        _initialized = true;
        LoggerInstance.Msg("Based initialized; " + Sites.Count + " site(s) registered with MapExpansions.");
    }

    // Every mod has registered its expansions by now.
    public override void OnLateInitializeMelon()
    {
        if (!_initialized) return;
        StandIn();
        TakeGuests();
    }

    // The plans of other mods, once all of them had their turn. They join Based's own sites before any save is loaded.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TakeGuests()
    {
        try
        {
            var guests = Content.Guests.GuestSites.Close(Sites);
            if (guests.Count == 0) return;
            var all = Sites.Concat(guests).ToArray();
            SiteDefinition.ValidateAll(all);
            Engine.AddDefinitions(guests.Select(s => s.Base));
            _sites = all;
        }
        catch (Exception error)
        {
            Content.Guests.GuestSites.Drop();
            Error("The property plans of other mods could not be taken; Based runs without them: " + error);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StandIn() => Content.Backrooms.BackroomsSite.StandIn();

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        // The folder item is an S1API item; without S1API there is nothing to register it with.
        if (sceneName == "Main" && MissingMods.S1ApiLoaded) RegisterItems();
        if (MissingMods.Any)
        {
            MissingModsSceneLoaded(sceneName);
            return;
        }
        if (_initialized) InitializedSceneLoaded(sceneName);
    }

    // The runtime compiles a method as a whole, so the S1API types of the normal path stay out of OnSceneWasLoaded.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InitializedSceneLoaded(string sceneName)
    {
        if (sceneName == "Menu")
        {
            _main = false;
#if DEBUG
            DockProbe.ResetForMenu();
            RoomProbe.ResetForMenu();
#endif
            BuildPlan.Close("the game returned to the menu");
            BuildPlan.ForgetSeen();
            ConstructionJournal.Reset();
            CrewMoves.ResetForMenu();
            ProjectFolder.Reset();
            PlanCopies.Reset();
            Tips.Reset();
            Secrets.Reset();
            StoryQuests.Reset();
            FindQuests.Reset();
            Content.MotelRoom.MotelSecret.Reset();
            Content.MotelRoom.MotelCellarLights.Reset();
            Content.MotelRoom.MotelCellarTrash.Reset();
            Content.Barn.BarnCellarFinds.Reset();
            Content.Barn.BlackRye.Reset();
            Content.Barn.BrewWork.Reset();
            Content.Barn.BrewModels.Reset();
            Content.Barn.Enlightenment.Reset();
            Content.Barn.AnthonysFire.Reset();
            Content.Barn.LastSupper.Reset();
            Content.Barn.TripBodies.Reset();
            Content.Barn.TripStage.Reset();
            Content.Barn.BarnOffering.Reset();
            Content.Barn.BarnDecor.Reset();
            Content.Barn.BarnJournal.Reset();
            Content.Barn.BreadLoaves.Reset();
            Content.Barn.BrewGear.Reset();
            Content.Barn.BarnTasting.Reset();
            Content.MotelRoom.MotelVance.Reset();
            Content.MotelRoom.MotelVanceStash.Reset();
            Content.MotelRoom.MotelVanceCorner.Reset();
            Content.MotelRoom.MotelCellarLiner.Reset();
            Content.MotelRoom.MotelTunnel.Reset();
            Content.MotelRoom.VanceQuest.Reset();
            Content.MotelRoom.VanceStory.Reset();
            Content.MotelRoom.VanceJournal.Reset();
            Content.MotelRoom.VanceHangouts.Reset();
            Content.MotelRoom.VanceFavours.Reset();
            Content.MotelRoom.VanceTrips.Reset();
            Content.MotelRoom.VanceRewards.Reset();
            Content.MotelRoom.MotelJumpscare.Reset();
            Content.StorageUnit.StorageVfx.Reset();
            Content.Bungalow.BungalowVfx.Reset();
            Content.Bungalow.BungalowPlaque.Reset();
            Content.Bungalow.BungalowCake.Reset();
#if DEBUG
            Content.MotelRoom.MotelDockSign.Reset();
#endif
            Content.MotelRoom.MotelCurtains.Reset();
            Content.MotelRoom.MotelBackRoomCeiling.Reset();
            Content.MotelRoom.MotelFalseWallSkirting.Reset();
            Content.Bungalow.BungalowDoors.Reset();
            Content.MotelRoom.MotelDoors.Reset();
            Content.StorageUnit.StorageLadder.Reset();
            RayMenu.Reset();
            JenDesk.Reset();
            Content.Sewer.SewerCover.Reset();
            Content.Ming.MingLight.Reset();
            Content.Sewer.SewerHatch.Reset();
            Content.Sewer.SewerPallet.Reset();
            Content.Sewer.SewerBlast.Reset();
            Content.Sewer.SewerDust.Reset();
            Content.Sewer.SewerUnveil.Reset();
            FirstLook.Reset();
            Content.Sewer.SewerNote.Reset();
            Content.MotelRoom.VancePapers.Reset();
            StaffRoom.Reset();
            foreach (var site in Sites) site.Crew?.Cleanup();
            Content.Guests.GuestCrew.Instance.Cleanup();
            Content.Guests.GuestSites.Reset();
            Payments.ResetForMenu();
            NativeBus.Stop();
            Engine.Reset();
            BasedSave.BeginLoad();
            Vendors.Clear();
            MissingVendors.Clear();
            PeerSnapshots.Clear();
            ContainedErrors.Clear();
            Outlined.Clear();
            SkippedBuilds.Reset();
            StaffRescue.Reset();
            StaffIdleLife.Reset();
            ChatterDirector.Reset();
            StaffReactions.Reset();
            _planRequest = null;
            _lastWorld = _lastAck = Failure = "";
            _holds = new(StringComparer.Ordinal);
            _snapshotReceived = _saveWarningShown = false;
            _lastSleepCount = -1;
            _lastSleepEndAt = -1;
            _nextRequest = _nextProgress = 0;
            _loadedAt = -1;
            _worldDirty = true;
        }
        else if (sceneName == "Main")
        {
            _main = true;
            _nextBind = 0;
            _worldDirty = true;
            try { Content.MotelRoom.MotelCurtains.AddSlots(); }
            catch (Exception error) { Contain("motel curtain slots", error); }
            try { MotelRoofKeepOut.Apply(); }
            catch (Exception error) { Contain("keeping employees off the motel roof", error); }
        }
    }

    // The game drops every runtime item before a scene change, so the folder comes back with each Main scene. A joining
    // client reads items from the host's spawn data before the scene's network objects run Start, so this cannot wait.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterItems()
    {
        try { ProjectFolder.Register(); }
        catch (Exception error) { MelonLogger.Error("[Based] Registering the project folder failed: " + error); }
        try { Content.MotelRoom.MotelVanceWares.Register(); }
        catch (Exception error) { MelonLogger.Error("[Based] Registering Mr. Vance's wares failed: " + error); }
        try { Content.MotelRoom.VanceQuestItems.Register(); }
        catch (Exception error) { MelonLogger.Error("[Based] Registering Mr. Vance's quest items failed: " + error); }
        try { Content.MotelRoom.VanceRobe.Register(); }
        catch (Exception error) { MelonLogger.Error("[Based] Registering the congregation robe failed: " + error); }
        try { Content.Barn.BlackRye.Register(); }
        catch (Exception error) { MelonLogger.Error("[Based] Registering black rye failed: " + error); }
        try { Content.Barn.Beer.Register(); }
        catch (Exception error) { MelonLogger.Error("[Based] Registering the beer failed: " + error); }
        try { Content.Barn.BrewStations.Register(); }
        catch (Exception error) { MelonLogger.Error("[Based] Registering the brewing stations failed: " + error); }
        try { Content.Barn.BarnDecor.Register(); }
        catch (Exception error) { MelonLogger.Error("[Based] Registering the Barn's decor failed: " + error); }
    }

    // The save state of the last save must not carry over into the next one, with or without the required mods.
    private static void MissingModsSceneLoaded(string sceneName)
    {
        if (sceneName == "Menu")
        {
            _main = false;
            if (MissingMods.S1ApiLoaded) BeginSaveLoad();
            NoticeBound.Clear();
            ContainedErrors.Clear();
            Failure = "";
            _saveWarningShown = false;
            _pausedNotice = "";
            _screenClearAt = -1;
        }
        else if (sceneName == "Main")
        {
            _main = true;
            _nextBind = 0;
        }
    }

    // BasedSave is an S1API saveable; this method keeps it out of callers that run without S1API.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void BeginSaveLoad() => BasedSave.BeginLoad();

    public override void OnUpdate()
    {
        if (MissingMods.Any)
        {
            if (_main) TickMissingMods();
            return;
        }
        if (!_initialized || !_main) return;
#if SNITCH
        using (Profiler.Sample("Based.Frame")) Frame();
#else
        Frame();
#endif
    }

    // Mr. Vance's own clips go on his bones after the animator ran.
    public override void OnLateUpdate()
    {
        if (MissingMods.Any || !_initialized || !_main) return;
        LateFrame();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void LateFrame()
    {
        Timed("Based.VanceModel", "Mr. Vance's model", Content.MotelRoom.MotelVanceModel.LateTick);
        Timed("Based.CellarDark", "the cellar's ambient light", Content.MotelRoom.MotelCellarLights.LateTick);
        Timed("Based.VanceTripWorld", "the Vance world's light", Content.MotelRoom.VanceTrips.LateTick);
        Timed("Based.CrewArms", "the crew's arms", Content.Sewer.SewerCrew.Instance.LateTick);
        Timed("Based.Praying", "the praying customers", Content.Barn.Enlightenment.LateTick);
        Timed("Based.BreadTrip", "the heads of the bread trip", Content.Barn.BreadTrip.LateTick);
        Timed("Based.BeerDrink", "the bottle at the mouth", Content.Barn.BeerDrink.LateTick);
        Timed("Based.Drinking", "the drinking customers", Content.Barn.AnthonysFire.LateTick);
        Timed("Based.TripBodies", "other players on bread and beer", Content.Barn.TripBodies.LateTick);
        Timed("Based.LastSupper", "the camera of the Last Supper", Content.Barn.LastSupper.LateTick);
        // Last of all: it bends the view the frame is drawn with.
        Timed("Based.TripStage", "the picture of the trips", Content.Barn.TripStage.LateTick);
#if DEBUG
        Timed("Based.DebugWalk", "the debug walk", DebugWalk.Tick);
#endif
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Frame()
    {
        try
        {
            // The plan has to stay closable after a failure, so it runs before the failure check.
            TickPlan();
            // The folder reports a failed expansion too, so it runs before the failure check as well.
            if (LoadManager.Instance?.IsGameLoaded == true)
            {
                TickFolder();
                // The curtains are vanilla state on a vanilla property: they follow the save and the other players
                // whether or not construction sync runs, so they tick before its gates.
                Timed("Based.Curtains", "motel curtains", Content.MotelRoom.MotelCurtains.Tick);
                Timed("Based.BackRoomCeiling", "motel back room ceiling", Content.MotelRoom.MotelBackRoomCeiling.Tick);
                Timed("Based.FalseWallSkirting", "motel false wall skirting", Content.MotelRoom.MotelFalseWallSkirting.Tick);
            }
            if (Broken) return;
            if (!NativeBus.Start()) return;
            if (!NativeBus.IsConnected)
            {
                if (!_waitingNetwork) { Log("Waiting for the game's network session before syncing construction."); _waitingNetwork = true; }
                return;
            }
            if (_waitingNetwork) { Log("Game network session connected; construction sync resumed."); _waitingNetwork = false; }
            if (NativeBus.IsHost && BasedSave.SaveIdKnown) Payments.SetSession(BasedSave.SaveId);
            if (Failure.Length == 0)
            {
                Payments.Tick();
                Timed("Based.Tips", "tips", Tips.Tick);
                Timed("Based.Secrets", "hidden build actions", Secrets.Tick);
                Timed("Based.StoryQuests", "story pages", () => StoryQuests.Tick(Sites));
                Timed("Based.FindQuests", "find pages", () => FindQuests.Tick(Sites));
                TickClientSync();
                if (_worldDirty) ApplyWorld();
            }
            if (Broken) return;
            var load = LoadManager.Instance;
            if (load == null || !load.IsGameLoaded) return;
            if (_loadedAt < 0) _loadedAt = Time.unscaledTime;
            // OnCreated runs on the load-complete event, so the check waits a moment past it.
            if (NativeBus.IsHost && !BasedSave.SaveIdKnown && Time.unscaledTime - _loadedAt > SaveLoadGrace)
            {
                try { BasedSave.EnsureLoaded(load.LoadedGameFolderPath); }
                catch (Exception error) { Fail("loading Based save", error); return; }
            }
            try { SkippedBuilds.Tick(); }
            catch (Exception error) { Contain("missing part report", error); }
            if (Time.unscaledTime >= _nextBind)
            {
                _nextBind = Time.unscaledTime + 1f;
                foreach (var site in Sites.Where(s => !s.Menu && !s.Found)) BindVendor(site);
                try { PlanCopies.Tick(Time.unscaledTime - _loadedAt); }
                catch (Exception error) { Contain("plan copies at Ray", error); }
                try { RayMenu.Tick(Time.unscaledTime - _loadedAt); }
                catch (Exception error) { Contain("expansion menu at Ray", error); }
                try { JenDesk.Tick(Time.unscaledTime - _loadedAt); }
                catch (Exception error) { Contain("sewer office builds at Jen", error); }
                try { Content.Sewer.SewerCover.Tick(); }
                catch (Exception error) { Contain("sky cover of the sewer office rooms", error); }
                try { Content.Ming.MingLight.Tick(); }
                catch (Exception error) { Contain("indoor light of the Sweatshop wing", error); }
            }
            Timed("Based.Crew", "crew", () => { foreach (var site in Sites) TickCrew(site); });
            Timed("Based.GuestCrew", "the crew for other mods' builds", Content.Guests.GuestCrew.Instance.TickSites);
            Timed("Based.Guests", "other mods' properties", () => { if (NativeBus.IsHost || _snapshotReceived) Content.Guests.GuestSites.Tick(Time.unscaledTime - _loadedAt); });
            Timed("Based.StaffRescue", "staff check", () => StaffRescue.Tick(Sites));
            Timed("Based.StaffLimit", "employee limit", StaffRoom.Guard);
            Timed("Based.IdleLife", "idle animations", StaffIdleLife.Tick);
            Timed("Based.Chatter", "staff chatter", ChatterDirector.Tick);
            Timed("Based.Reactions", "staff reactions", StaffReactions.Tick);
            Timed("Based.StorageEffects", "storage site effects", TickStorageEffects);
            Timed("Based.Hold", "blocking items", TickHold);
            Timed("Based.CrewMoves", "crew moves", CrewMoves.Tick);
            Timed("Based.Journal", "journal", TickJournal);
            Timed("Based.BungalowDoors", "bungalow doors", Content.Bungalow.BungalowDoors.Tick);
            Timed("Based.MotelDoors", "motel doors", Content.MotelRoom.MotelDoors.Tick);
            Timed("Based.BungalowPlaque", "sunroom plaque", Content.Bungalow.BungalowPlaque.Tick);
            Timed("Based.BungalowCake", "birthday cake", Content.Bungalow.BungalowCake.Tick);
#if DEBUG
            Timed("Based.MotelDockSign", "motel dock sign", Content.MotelRoom.MotelDockSign.Tick);
#endif
            Timed("Based.SewerHatch", "sewer loading hatch", Content.Sewer.SewerHatch.Tick);
            Timed("Based.SewerBlast", "the sewer blast", Content.Sewer.SewerBlast.Tick);
            Timed("Based.SewerDust", "the dust of the sewer blast", Content.Sewer.SewerDust.Tick);
            Timed("Based.SewerUnveil", "the first look at a sewer room", Content.Sewer.SewerUnveil.Tick);
            Timed("Based.FirstLook", "the first look at a finished build", FirstLook.Tick);
            Timed("Based.SewerNote", "Jen's note", Content.Sewer.SewerNote.Tick);
            Timed("Based.VancePapers", "papers on the walls", Content.MotelRoom.VancePapers.Tick);
            Timed("Based.SewerPallet", "goods on the sewer pallet", Content.Sewer.SewerPallet.Tick);
            Timed("Based.SewerPalletMenu", "van storage opened at the sewer pallet", Content.Sewer.SewerPallet.Watch);
            Timed("Based.MotelSecret", "motel secret", Content.MotelRoom.MotelSecret.Tick);
            Timed("Based.CellarLights", "motel cellar lights", Content.MotelRoom.MotelCellarLights.Tick);
            Timed("Based.CellarTrash", "motel cellar trash", Content.MotelRoom.MotelCellarTrash.Tick);
            Timed("Based.BarnCellar", "the barn cellar's niche and trash", Content.Barn.BarnCellarFinds.Tick);
            Timed("Based.BlackRye", "black rye", Content.Barn.BlackRye.Tick);
            Timed("Based.DailyBread", "Daily Bread", Content.Barn.DailyBread.Tick);
            Timed("Based.Beer", "Last Rites", Content.Barn.Beer.Tick);
            Timed("Based.BrewModels", "the kettles and barrels", Content.Barn.BrewModels.Tick);
            Timed("Based.BrewWork", "the brewing by hand", Content.Barn.BrewWork.Tick);
            Timed("Based.RyeDig", "the digging in the sack of rye", Content.Barn.RyeDig.Tick);
            Timed("Based.BrewWords", "the words over the brewing", Content.Barn.BrewWork.TickWords);
            Timed("Based.TripBodies", "other players on bread and beer", Content.Barn.TripBodies.Tick);
            Timed("Based.Enlightenment", "the effect of Daily Bread", Content.Barn.Enlightenment.Tick);
            Timed("Based.AnthonysFire", "the effect of Last Rites", Content.Barn.AnthonysFire.Tick);
            Timed("Based.LastSupper", "the Last Supper", Content.Barn.LastSupper.Tick);
            Timed("Based.TripStage", "the picture of the trips", Content.Barn.TripStage.Tick);
            Timed("Based.BarnOffering", "the offering in the Barn", Content.Barn.BarnOffering.Tick);
            Timed("Based.BarnDecor", "candle stands and crosses", Content.Barn.BarnDecor.Tick);
            Timed("Based.BreadLoaves", "the loaves on the oven's tray", Content.Barn.BreadLoaves.Tick);
            Timed("Based.BrewGear", "the brewing gear from the hardware stores", Content.Barn.BrewGear.Tick);
            Timed("Based.BarnTasting", "Mr. Vance in the Barn's cellar", Content.Barn.BarnTasting.Tick);
            Timed("Based.BarnJournal", "the page Daily Bread", Content.Barn.BarnJournal.Tick);
            Timed("Based.Vance", "Mr. Vance", Content.MotelRoom.MotelVance.Tick);
            Timed("Based.CellarLiner", "the dug cellar walls", Content.MotelRoom.MotelCellarLiner.Tick);
            Timed("Based.VanceTunnel", "Mr. Vance's tunnel", Content.MotelRoom.MotelTunnel.Tick);
            Timed("Based.VanceCorner", "Mr. Vance's corner", Content.MotelRoom.MotelVanceCorner.Tick);
            Timed("Based.CellarScare", "cellar scare", Content.MotelRoom.MotelJumpscare.Tick);
            Timed("Based.VanceQuest", "Mr. Vance's hidden quest", Content.MotelRoom.VanceQuest.Tick);
            Timed("Based.VanceStory", "the Room One chapters", Content.MotelRoom.VanceStory.Tick);
            Timed("Based.VanceJournal", "the Room One journal page", Content.MotelRoom.VanceJournal.Tick);
            Timed("Based.VanceHangouts", "the night talks and the daily gift", Content.MotelRoom.VanceHangouts.Tick);
            Timed("Based.VanceFavours", "the favours", Content.MotelRoom.VanceFavours.Tick);
            Timed("Based.VanceTrips", "the Vigil trips", Content.MotelRoom.VanceTrips.Tick);
            Timed("Based.VanceRewards", "the chapter rewards", Content.MotelRoom.VanceRewards.Tick);
        }
        catch (Exception error) { Contain("runtime update", error); }
    }

    // One per-frame tick: a failure is contained to it, and a Debug build with Snitch shows its time as its own section.
    private static void Timed(string section, string what, Action tick)
    {
#if DEBUG
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
#if SNITCH
        using (Profiler.Sample(section))
#endif
        {
            try { tick(); }
            catch (Exception error) { Contain(what, error); }
        }
#if DEBUG
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        Cost.TryGetValue(section, out var cost);
        Cost[section] = (cost.Total + ms, Math.Max(cost.Max, ms), cost.Calls + 1);
#endif
    }

#if DEBUG
    // Time per Based section since the last "baseddiag perf reset": total ms, worst call, calls.
    internal static readonly Dictionary<string, (double Total, double Max, int Calls)> Cost = new(StringComparer.Ordinal);

    internal static string Perf(List<string> args)
    {
        if (args.Count > 1 && args[1] == "reset") { Cost.Clear(); return "reset"; }
        return string.Join(" | ", Cost.OrderByDescending(c => c.Value.Total)
            .Select(c => c.Key + " avg " + (c.Value.Total / Math.Max(1, c.Value.Calls)).ToString("0.000") + " ms, max "
                + c.Value.Max.ToString("0.00") + " ms, calls " + c.Value.Calls));
    }
#endif

    private static void TickStorageEffects()
    {
        var site = Sites.FirstOrDefault(s => s.Base.Id == Content.StorageUnit.StorageDefinition.BaseId);
        if (site == null) return;
        try { Content.StorageUnit.StorageVfx.Tick(Constructing(site) != null); }
        catch (Exception error) { Contain("storage site effects", error); }
        try { Content.StorageUnit.StorageLadder.Tick(); }
        catch (Exception error) { Contain("storage ladder", error); }
        var bungalow = Sites.FirstOrDefault(s => s.Base.Id == Content.Bungalow.BungalowDefinition.BaseId);
        if (bungalow == null) return;
        try { Content.Bungalow.BungalowVfx.Tick(Constructing(bungalow) == Content.Bungalow.BungalowDefinition.StoreyId); }
        catch (Exception error) { Contain("bungalow site effects", error); }
    }

    // The quest names what still stands on each held site's walls, so the list shrinks while the player clears them.
    // Every held site is checked against its own build, so one cleared site does not end the hold of another.
    private static void TickHold()
    {
        if (!NativeBus.IsHost || _holds.Count == 0 || Time.unscaledTime < _nextHoldCheck) return;
#if DEBUG
        if (DebugHoldPinned) return;
#endif
        _nextHoldCheck = Time.unscaledTime + HoldCheckInterval;
        foreach (var site in Sites.Where(s => _holds.ContainsKey(s.Base.Id)).ToArray())
        {
            string? upgradeId = Constructing(site);
            SetHeld(site, upgradeId == null ? "" : BlockerNames(BlockingItems(site, upgradeId)));
        }
    }

    internal static UpgradeStage StageOf(SiteDefinition site, string upgradeId) => Engine.GetUpgrade(site.Base.Id, upgradeId).Stage;

    internal static string? Constructing(SiteDefinition site) => site.ConstructingId(id => StageOf(site, id));

    // Every build of every site that is complete, permits included.
    private static List<(SiteDefinition Site, string UpgradeId)> Finished() =>
        Sites.SelectMany(site => site.BuildIds.Distinct().Where(id => StageOf(site, id) == UpgradeStage.Complete).Select(id => (site, id))).ToList();

    private static void TickFolder()
    {
        try { ProjectFolder.Tick(); }
        catch (Exception error) { Contain("project folder", error); }
    }

    private static void TickJournal()
    {
        if (!NativeBus.IsHost && !_snapshotReceived) return;
        try { ConstructionJournal.Tick(Sites); }
        catch (Exception error) { Contain("construction quest", error); }
    }

    private static void TickClientSync()
    {
        if (NativeBus.IsHost) return;
        // A request can arrive before the host is ready to answer, so it repeats until a snapshot came back.
        if (!_snapshotReceived && Time.unscaledTime >= _nextRequest)
        {
            _nextRequest = Time.unscaledTime + RequestInterval;
            NativeBus.SendToHost(Wire + JsonConvert.SerializeObject(new StatePacket { Kind = "request" }));
        }
        if (!_snapshotReceived) return;
        if (!WorldApplied())
        {
            // Applying a finished expansion can hold the main thread for many seconds; the host keeps the join while
            // these reports come.
            if (Time.unscaledTime < _nextProgress) return;
            _nextProgress = Time.unscaledTime + ProgressInterval;
            NativeBus.SendToHost(Wire + JsonConvert.SerializeObject(new StatePacket
                { Kind = "progress", SaveId = BasedSave.SaveId, Revision = Engine.Revision }));
            return;
        }
        string key = BasedSave.SaveId + ":" + Engine.Revision;
        if (_lastAck == key) return;
        NativeBus.SendToHost(Wire + JsonConvert.SerializeObject(new StatePacket
            { Kind = "ack", SaveId = BasedSave.SaveId, Revision = Engine.Revision }));
        _lastAck = key;
    }

    private static void TickCrew(SiteDefinition site)
    {
        if (site.Crew == null) return;
        try
        {
            // The crew follows the build under construction; the crew decides which builds and stages it works on.
            string? building = Constructing(site);
            // A finished sewer room keeps its crew until somebody has seen the lamps go on.
            string? unveil = building == null && site.Base.Id == Content.Sewer.SewerDefinition.BaseId ? Content.Sewer.SewerUnveil.CrewAt : null;
            string followed = building ?? unveil ?? site.UpgradeId;
            var state = Engine.GetUpgrade(site.Base.Id, followed);
            if (site.Crew is Content.SiteCrews.ConstructionCrew crew)
            {
                crew.Follow(followed);
                crew.RainedOut(state.WasRainedOut());
            }
            site.Crew.Update(state.Stage, unveil != null ? Content.Sewer.SewerUnveil.PhaseOf(unveil) : Engine.CurrentPhase(state.BaseId, state.UpgradeId));
            site.Crew.Tick();
        }
        catch (Exception error) { Contain("crew of " + site.Base.Id, error); }
    }

    private static void TickPlan()
    {
        try
        {
            if (_planRequest != null)
            {
                if (VendorTalking(_planRequest))
                {
                    var site = _planRequest;
                    _planRequest = null;
                    BuildPlan.Open(site);
                }
                else if (Time.unscaledTime > _planRequestedAt + PlanRequestTimeout)
                {
                    Warn("Construction plan not opened: the conversation with " + _planRequest.VendorNpcId + " ended first.");
                    _planRequest = null;
                }
            }
            if (BuildPlan.Site != null && !BuildPlan.Standalone && !VendorTalking(BuildPlan.Site)) BuildPlan.Close("the conversation ended");
            BuildPlan.Tick();
        }
        catch (Exception error)
        {
            Contain("construction plan", error);
            BuildPlan.Close("of an error");
        }
    }

    private static bool VendorTalking(SiteDefinition site) =>
        Vendors.TryGetValue(site, out var vendor) && vendor.Npc.Dialogue.IsDialogueInProgress;

    // A menu site has no choice of its own: the vendor's menu entry serves it, and the plan only needs his conversation.
    internal static void RegisterMenuVendor(SiteDefinition site, S1API.Entities.NPC npc, DialogueHandler handler)
    {
        if (Vendors.ContainsKey(site)) return;
        Vendors[site] = new Vendor { Npc = npc, Handler = handler };
        Log(site.VendorNpcId + "'s menu entry serves the plan of " + site.Base.Id + ".");
    }

    private static void BindVendor(SiteDefinition site)
    {
        if (Vendors.TryGetValue(site, out var bound))
        {
            RefreshChoice(site, bound);
            return;
        }
        var vendor = AddVendorChoice(site, Text.T(site.VendorLine), () => RequestPlan(site));
        if (vendor == null) return;
        RefreshChoice(site, vendor);
        Log(site.VendorNpcId + "'s dialogue extended with the construction plan.");
    }

    // Without the required mods the entry stays, owned room or not, and its line says what is missing.
    private static void TickMissingMods()
    {
        try
        {
            if (LoadManager.Instance?.IsGameLoaded != true || Time.unscaledTime < _nextBind) return;
            if (_loadedAt < 0) _loadedAt = Time.unscaledTime;
            _nextBind = Time.unscaledTime + 1f;
            // The game counts as loaded while "Generating NPC Mugshots" still runs under the loading screen; with a large
            // mod set that outlasts any fixed delay, so the delay starts once the loading screen is closed.
            var loading = LoadingScreen.Instance;
            if (loading != null && loading.IsOpen) _screenClearAt = -1;
            else if (_screenClearAt < 0) _screenClearAt = Time.unscaledTime;
            if (_pausedNotice.Length > 0 && _screenClearAt >= 0 && Time.unscaledTime - _screenClearAt >= PausedNoticeDelay) ShowPausedNotice();
            foreach (var vendor in NoticeVendors)
            {
                if (NoticeBound.Contains(vendor.NpcId)) continue;
                if (!MissingModsNotice.Bind(vendor.NpcId, vendor.ContainerId, Text.T(vendor.Choice), MissingMods.Line,
                        line => Log("The player asked for the expansion: " + line)))
                {
                    if (Time.unscaledTime - _loadedAt > VendorWarnAfter && NoticeMissing.Add(vendor.NpcId))
                        Warn(vendor.NpcId + " is missing from this save; nobody names the missing mods.");
                    continue;
                }
                NoticeBound.Add(vendor.NpcId);
                Log(vendor.NpcId + "'s dialogue names the missing mods.");
            }
        }
        catch (Exception error) { Contain("missing mods notice", error); }
    }

    // Without it the property looks as if it was never ordered and the money as if it was lost (issue #132). The
    // build and its payments stay in the save and come back with the missing mod.
    private static void ShowPausedNotice()
    {
        if (!Notices.Send(_pausedNotice, MissingMods.Line, null, 15f, true)) return;
        Log("Construction notice shown: " + _pausedNotice + ": " + MissingMods.Line);
        // This notice already says saving is off, so a refused save right after it does not show the same box again.
        if (_pausedNotice == Text.T("Construction paused, saving is off")) _saveWarningShown = true;
        _pausedNotice = "";
    }

    private static Vendor? AddVendorChoice(SiteDefinition site, string line, Action chosen)
    {
        var npc = S1API.Entities.NPC.Get(site.VendorNpcId);
        if (npc == null)
        {
            if (Time.unscaledTime - _loadedAt > VendorWarnAfter && MissingVendors.Add(site))
                Warn(site.VendorNpcId + " is missing from this save; the plan for " + site.Base.Id + " stays unavailable.");
            return null;
        }
        var controller = npc.gameObject.GetComponentInChildren<DialogueController>(true);
        var handler = npc.gameObject.GetComponentInChildren<DialogueHandler>(true);
        if (controller == null || handler == null) throw new InvalidOperationException(site.VendorNpcId + " has no dialogue controller or handler.");
        npc.Dialogue.BuildAndRegisterContainer(site.VendorContainerId, b => b.AddNode("ENTRY", line));
        Conversation? container = null;
        for (int i = 0; i < handler.dialogueContainers.Count; i++)
            if (handler.dialogueContainers[i].name == site.VendorContainerId) container = handler.dialogueContainers[i];
        if (container == null) throw new InvalidOperationException("S1API did not register the conversation " + site.VendorContainerId + ".");
        var choice = new DialogueController.DialogueChoice
        {
            Conversation = container,
            Priority = 55,
            onChoosen = new UnityEvent()
        };
        choice.onChoosen.AddListener(chosen);
        controller.AddDialogueChoice(choice, 55);
        var vendor = new Vendor { Npc = npc, Choice = choice, Handler = handler };
        Vendors[site] = vendor;
        return vendor;
    }

    // The choice offers what is possible right now: nothing before the room is owned or once the work is done.
    private static void RefreshChoice(SiteDefinition site, Vendor vendor)
    {
        if (vendor.Choice == null) return;
        var stage = Engine.GetUpgrade(site.Base.Id, site.UpgradeId).Stage;
        vendor.Choice.Enabled = Owns(site) && stage != UpgradeStage.Complete;
        vendor.Choice.ChoiceText = Text.T(stage == UpgradeStage.Constructing ? site.ProgressChoice : site.RequestChoice);
    }

    // The plan hangs on the vendor's conversation, whose last line ends on any click or key. The plan ends it instead.
    internal static bool HoldsConversation(DialogueHandler handler)
    {
#if DEBUG
        if (DebugFreeConversation) return false;
#endif
        var site = BuildPlan.Standalone ? _planRequest : BuildPlan.Site ?? _planRequest;
        return site != null && Vendors.TryGetValue(site, out var vendor) && vendor.Handler.Pointer == handler.Pointer;
    }

    internal static void RequestPlan(SiteDefinition site)
    {
        _planRequest = site;
        _planRequestedAt = Time.unscaledTime;
    }

    internal static bool Owns(SiteDefinition site) => S1API.Property.PropertyManager.GetOwnedProperties()
        .Any(p => p.PropertyCode == site.Base.PropertyId);

    // A site by base id, property code or index; without a key the first site, so old commands keep their meaning.
    internal static SiteDefinition FindSite(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return Sites[0];
        var site = Sites.FirstOrDefault(s => string.Equals(s.Base.Id, key, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.Base.PropertyId, key, StringComparison.OrdinalIgnoreCase));
        if (site != null) return site;
        if (int.TryParse(key, out int index) && index >= 0 && index < Sites.Count) return Sites[index];
        throw new ArgumentException("Unknown site '" + key + "'. Known: "
            + string.Join(", ", Sites.Select((s, i) => i + "=" + s.Base.Id + " (" + s.Base.PropertyId + ")")) + ".");
    }

    private static MelonPreferences_Entry<bool>? _skipBuildNights;

    // The builds an order covers while it can still be placed: all the site lacks while build nights are skipped.
    internal static IReadOnlyList<string> Ordered(SiteDefinition site, string upgradeId) =>
        Engine.SkipsNights && Engine.GetUpgrade(site.Base.Id, upgradeId).Stage is UpgradeStage.RightsMissing or UpgradeStage.RightsOwned
            ? Engine.Bundle(site.Base.Id, upgradeId) : new[] { upgradeId };

    // What a morning does for a finished build, for builds finished by their order.
    private static void FinishedAtOnce(string baseId, IReadOnlyList<string> upgradeIds)
    {
        Log("Builds finished by their order at " + baseId + ": " + string.Join(", ", upgradeIds) + ".");
        foreach (string upgradeId in upgradeIds)
        {
            try
            {
                Content.Sewer.SewerUnveil.Finished(upgradeId);
                FirstLook.Finished(upgradeId);
            }
            catch (Exception error) { Error("The first look at " + upgradeId + " could not be set up: " + error); }
        }
    }

    private static string? ValidatePurchase(PurchaseCommand command)
    {
        var site = Sites.FirstOrDefault(s => s.Base.Id == command.BaseId);
        if (site == null) return "unknown-base";
        if (!Owns(site)) return Text.T(site.BuyFirst);
        // A story's payment is open only while its story waits for it.
        var story = site.Stories.FirstOrDefault(s => s.Payment?.PermitId == command.UpgradeId);
        if (story != null && Engine.GetUpgrade(site.Base.Id, story.UpgradeId).StoryStep != story.Payment!.OpenAt)
        {
            Log("Payment " + command.UpgradeId + " refused: the story of " + story.UpgradeId + " is not at step " + story.Payment.OpenAt + ".");
            return Text.T("This payment is not due.");
        }
        // Only a build with marked walls needs them free; the Sweatshop's dock stands outside the room.
        if (command.Kind != PurchaseKind.Construction) return null;
        var items = BlockingItems(site, command.UpgradeId);
        // With the crew's move bought, the crew clears the walls itself once the order applies.
        if (items.Length > 0 && !command.Movers) return BlockedText(items);
        var vehicles = BlockingVehicles(site, command.UpgradeId);
        if (vehicles.Length > 0)
        {
            Log("Construction order refused, vehicles stand in the way: " + string.Join(", ", vehicles) + ".");
            return VehicleBlockedText(site, command.UpgradeId, vehicles);
        }
        return null;
    }

    // The names of the vehicles standing in the follow-up's vehicle-clear areas, once each. A vehicle counts by any of its
    // colliders inside an area.
    internal static string[] BlockingVehicles(SiteDefinition site, string upgradeId)
    {
        var found = new Dictionary<IntPtr, string>();
        var others = new Dictionary<IntPtr, string>();
        foreach (var area in Ordered(site, upgradeId).SelectMany(site.VehicleClearOf))
        {
            var colliders = Physics.OverlapBox(area.center, area.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < colliders.Length; i++)
            {
                var vehicle = colliders[i].GetComponentInParent<Il2CppScheduleOne.Vehicles.LandVehicle>();
                if (vehicle == null) continue;
                // Traffic and police cars pass through or stop there; the player cannot move them, so they do not block.
                if (vehicle.IsPlayerOwned) found[vehicle.Pointer] = vehicle.VehicleName;
                else others[vehicle.Pointer] = vehicle.VehicleName;
            }
        }
        if (others.Count > 0)
            Log("Vehicle-clear check for " + site.Base.Id + "/" + upgradeId + ": ignored vehicles the player does not own: " + string.Join(", ", others.Values) + ".");
        // Two cars of the same model stay two entries, with a count.
        return found.Values.GroupBy(n => n).Select(g => g.Count() > 1 ? g.Key + " (" + g.Count() + ")" : g.Key).ToArray();
    }

    private static string VehicleBlockedText(SiteDefinition site, string upgradeId, string[] vehicles) =>
        Text.T(Ordered(site, upgradeId).Select(site.FollowUp).First(f => f is { VehicleClear.Count: > 0 })!.VehicleBlocked, Text.Items(string.Join(Text.ItemSeparator, vehicles)));

    // The vendor texts the buyer; without the vendor in the save the line goes out as a notification.
    private static void SayPurchaseLine(PurchaseCommand command)
    {
        if (command.Kind != PurchaseKind.Construction) return;
        var site = Sites.FirstOrDefault(s => s.Base.Id == command.BaseId);
        if (site == null)
        {
            Warn("No purchase line: the applied purchase names the unknown base " + command.BaseId + ".");
            return;
        }
        string upgradeId = command.UpgradeId;
        // The vendor's line announces work that starts; an order without build nights has none.
        if (Engine.SkipsNights) { Log("No purchase line for " + upgradeId + ": build nights are skipped."); return; }
        string key = site.FollowUp(upgradeId)?.PurchaseLine ?? "";
        if (key.Length == 0) return;
        string line = Text.T(key);
        try
        {
            if (site.Found)
            {
                Notices.Send(Text.T(site.PropertyName), line, null, 8f, false);
                Log("Purchase line of " + upgradeId + " shown: " + line);
                return;
            }
            var vendor = S1API.Entities.NPC.Get(site.VendorNpcId);
            if (vendor == null)
            {
                Warn("The vendor " + site.VendorNpcId + " is not in this save; the purchase line goes out as a notification.");
                Notices.Send(Text.T(site.PropertyName), line, null, 8f, false);
                return;
            }
            vendor.SendTextMessage(line, null, 1f, false);
            Log("Purchase line texted by " + site.VendorNpcId + ": " + line);
        }
        catch (Exception error) { Warn("The purchase line of " + upgradeId + " could not be sent: " + error); }
    }

    internal static string ActiveUpgradeId(SiteDefinition site) =>
        site.ActiveUpgradeId(id => Engine.GetUpgrade(site.Base.Id, id).Stage, id => Shown(site, id));

    // False for a hidden build nobody has found yet: no folder, no plan, no journal shows it.
    internal static bool Shown(SiteDefinition site, string upgradeId) =>
        site.Shown(upgradeId, id => Engine.GetUpgrade(site.Base.Id, id).Discovered);

    internal static string Purchase(SiteDefinition site, string upgradeId, PurchaseKind kind, bool movers = false)
    {
        if (Failure.Length > 0) return Text.T("Construction paused because the expansion could not be applied.");
        if (!Owns(site)) return Text.T(site.BuyFirst);
        if (!NativeBus.IsHost && !_snapshotReceived) return Text.T("Waiting for the host's construction plan.");
        if (movers && kind != PurchaseKind.Construction)
        {
            Warn("Purchase refused: the crew's move comes only with a construction order (" + site.Base.Id + "/" + upgradeId + ").");
            return Text.T("The purchase could not be started.");
        }
        if (kind == PurchaseKind.Construction)
        {
            var items = OutlineBlocking(site, upgradeId);
            if (movers && items.Length == 0)
            {
                Log("Construction order with the crew's move refused: nothing stands on the marked walls of " + site.Base.Id + "/" + upgradeId + ".");
                return Text.T("Nothing stands on the red walls.");
            }
            if (items.Length > 0 && !movers)
            {
                Log("Construction order refused, on the marked walls: " + BlockerNames(items) + ".");
                return BlockedText(items);
            }
            if (movers) Log("Construction order with the crew's move for " + site.Base.Id + "/" + upgradeId + "; the crew takes " + BlockerNames(items) + ".");
            var vehicles = BlockingVehicles(site, upgradeId);
            if (vehicles.Length > 0)
            {
                Log("Construction order refused, vehicles stand in the way: " + string.Join(", ", vehicles) + ".");
                return VehicleBlockedText(site, upgradeId, vehicles);
            }
        }
        try
        {
            Payments.Request(kind, site.Base.Id, upgradeId, movers);
            Log("Purchase requested: " + kind + (movers ? " with the crew's move" : "") + " of " + site.Base.Id + "/" + upgradeId + ".");
            return "";
        }
        catch (InvalidOperationException error)
        {
            Warn("Purchase refused: " + error.Message);
            return error.Message;
        }
    }

    // A finished build that stands without a part goes back for its price, so it can be ordered again once the other
    // mod's part is gone. Rights stay bought.
    internal static string Undo(SiteDefinition site, string upgradeId)
    {
        string key = site.Base.Id + "/" + upgradeId;
        if (Failure.Length > 0) { Warn("Undo of " + key + " refused: " + Failure); return Text.T("Construction paused because the expansion could not be applied."); }
        if (!NativeBus.IsHost) { Log("Undo of " + key + " refused: only the host undoes a build."); return Text.T("Only the host can undo a build."); }
        if (SkippedBuilds.Of(site, upgradeId).Count == 0) { Warn("Undo of " + key + " refused: the build stands complete."); return Text.T("This build stands complete."); }
        var result = Engine.Undo(site.Base.Id, upgradeId);
        if (!result.Applied) { Warn("Undo of " + key + " refused by the engine: " + result.Reason + "."); return Text.T("This build cannot be undone now."); }
        Log("Build undone: " + key + ", revision " + result.Revision + "; refunding " + result.Refund + " to " + (result.PayerId.Length > 0 ? result.PayerId : "the host") + ".");
        string notice = RefundUndo(key, result);
        SkippedBuilds.Forget(site, upgradeId);
        Changed();
        try
        {
            if (!Notices.Send("Based", notice, null, 8f, true)) Warn("Undo notice for " + key + " could not be shown.");
        }
        catch (Exception error) { Warn("Undo notice could not be shown: " + error.Message); }
        return notice;
    }

    // The engine has already taken the build back, so a failed payment is logged with its amount and payer.
    private static string RefundUndo(string key, UndoResult result)
    {
        string price = string.Format(System.Globalization.CultureInfo.InvariantCulture, "${0:N0}", result.Refund);
        if (result.Refund <= 0) { Log("Undo of " + key + " refunds nothing: no construction price was paid."); return Text.T("Build undone."); }
        try
        {
            if (result.PayerId.Length == 0 || result.PayerId == NativeBus.LocalPlayerId)
            {
                float before = S1API.Money.Money.GetCashBalance();
                S1API.Money.Money.ChangeCashBalance(result.Refund, true, true);
                Log("Undo refund of " + result.Refund + " for " + key + " paid in cash: " + before + " -> " + S1API.Money.Money.GetCashBalance() + ".");
                return Text.T("Build undone, {0} refunded in cash.", price);
            }
            // Cash lives on the payer's machine; the host reaches another player's money only through the shared balance.
            S1API.Money.Money.CreateOnlineTransaction("Based refund", result.Refund, 1f, key);
            Log("Undo refund of " + result.Refund + " for " + key + " paid to the online balance; the payer " + result.PayerId + " is another player.");
            return Text.T("Build undone, {0} refunded to the bank account.", price);
        }
        catch (Exception error)
        {
            Error("Undo refund of " + result.Refund + " for " + key + " to " + result.PayerId + " failed; the build is undone and the money is owed: " + error);
            return Text.T("Build undone, the refund of {0} failed.", price);
        }
    }

    // The outlines end with the plan, so the text names every blocker at once.
    private static string BlockedText(BuildableItem[] items) => Text.T("Move {0} off the red walls.", Text.Items(BlockerNames(items)));

    // The game's own item names, unchanged, joined with Text.ItemSeparator. Holds carry this raw list to the clients,
    // so each peer quotes and joins it in its own language.
    private static string BlockerNames(BuildableItem[] items) => string.Join(Text.ItemSeparator, items.Select(i => i.GetManagementName()).Distinct());

    internal static BuildableItem[] BlockingItems(SiteDefinition site) => BlockingItems(site, site.UpgradeId);

    internal static BuildableItem[] BlockingItems(SiteDefinition site, string upgradeId)
    {
        var items = new Dictionary<IntPtr, BuildableItem>();
        foreach (var area in Ordered(site, upgradeId).SelectMany(site.KeepClearOf))
        {
            var colliders = Physics.OverlapBox(area.center, area.extents, Quaternion.identity);
            for (int i = 0; i < colliders.Length; i++)
            {
                var item = colliders[i].GetComponentInParent<BuildableItem>();
                if (item != null && !item.IsDestroyed) items[item.Pointer] = item;
            }
        }
        return items.Values.ToArray();
    }

    // Only for the player looking at the plan: the host must not light up items for a request from elsewhere.
    internal static BuildableItem[] OutlineBlocking(SiteDefinition site, string upgradeId)
    {
        ClearOutlines();
        var items = BlockingItems(site, upgradeId);
        foreach (var item in items)
        {
            item.ShowOutline(Color.yellow);
            Outlined.Add(item);
        }
        return items;
    }

    internal static void ClearOutlines()
    {
        foreach (var item in Outlined)
            if (item != null && !item.IsDestroyed) item.HideOutline();
        Outlined.Clear();
    }

    // Marks what stands in the way of the build the plan shows: once its rights are bought, or right away when it
    // sells no rights. An empty id is the list of builds, which marks nothing.
    internal static void PlanShows(SiteDefinition site, string upgradeId)
    {
        if (upgradeId.Length == 0) { ClearOutlines(); return; }
        var state = Engine.GetUpgrade(site.Base.Id, upgradeId);
        bool orderable = state.Stage is UpgradeStage.RightsOwned or UpgradeStage.Constructing
            || state.Stage == UpgradeStage.RightsMissing && (site.Found || upgradeId != site.UpgradeId) && site.UpgradeOf(upgradeId).RightsPrice == 0;
        if (orderable) OutlineBlocking(site, upgradeId);
        else ClearOutlines();
    }

    internal static void PlanOpened(SiteDefinition site, string upgradeId)
    {
        PlanShows(site, upgradeId);
        // The hold only names last night's blocker, so it ends as soon as the player has moved the item. Only the plan
        // of the held build itself can tell: the list of builds or another build outlines nothing on these walls.
#if DEBUG
        if (DebugHoldPinned) return;
#endif
        if (NativeBus.IsHost && HeldAt(site).Length > 0 && upgradeId.Length > 0 && upgradeId == Constructing(site) && Outlined.Count == 0)
            SetHeld(site, "");
    }

    private static void SetHeld(SiteDefinition site, string items)
    {
        if (HeldAt(site) == items) return;
        if (items.Length > 0) _holds[site.Base.Id] = items;
        else _holds.Remove(site.Base.Id);
        Log(items.Length > 0 ? "Construction hold of " + site.Base.Id + " names: " + items + "." : "Construction hold of " + site.Base.Id + " cleared.");
        BroadcastSnapshot();
    }

    internal static void EndPlan()
    {
        var site = BuildPlan.Site;
        bool conversation = !BuildPlan.Standalone;
        BuildPlan.Close("the player closed it");
        if (conversation && site != null && Vendors.TryGetValue(site, out var vendor)) vendor.Npc.Dialogue.End();
    }

#if DEBUG
    // Lets a test see the conversation end the plan, as it does without the hold.
    internal static bool DebugFreeConversation;

    // A test names the hold itself, so the hold check and the plan leave the names alone until it is cleared.
    internal static bool DebugHoldPinned;

    internal static void DebugHeld(SiteDefinition site, string names)
    {
        if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host names the construction hold.");
        DebugHoldPinned = names.Length > 0;
        SetHeld(site, names);
    }

    internal static void DebugBlockers(SiteDefinition site, string upgradeId)
    {
        var property = UnityEngine.Object.FindObjectsOfType<Il2CppScheduleOne.Property.Property>().FirstOrDefault(p => p.PropertyCode == site.Base.PropertyId);
        Log("baseddiag: blockers=" + BlockerNames(BlockingItems(site, upgradeId)) + "; vehicles=" + string.Join(", ", BlockingVehicles(site, upgradeId))
            + "; upgrade=" + upgradeId + "; culled=" + (property?.IsContentCulled.ToString() ?? "no property")
            + "; placed items=" + (property?.BuildableItems.Count.ToString() ?? "?"));
    }

    internal static void DebugPlan(SiteDefinition site)
    {
        if (!Vendors.TryGetValue(site, out var vendor)) throw new InvalidOperationException(site.VendorNpcId + " dialogue is not ready.");
        vendor.Npc.Dialogue.Start(site.VendorContainerId);
        RequestPlan(site);
    }

    // Stands in for a sleep: the next construction cycle and the same morning as after a real sleep.
    internal static void DebugAdvance()
    {
        AdvanceCycle(Engine.ExportState().LastSleepCycle + 1);
        Morning();
    }

    // A jump to another construction state starts over, so one bad state does not need a restart of the game.
    internal static void DebugClearFailure()
    {
        Failure = "";
        ContainedErrors.Clear();
    }
#endif

    internal static void Restore(BasedState state)
    {
        if (MissingMods.Any)
        {
            // Started work has world that cannot be built now, and saving would drop what stands in that room.
            if (state.Upgrades.Any(u => u.Stage is UpgradeStage.Constructing or UpgradeStage.Complete))
            {
                Fail("loading Based save", new InvalidOperationException("Construction has started and required mods are missing. " + MissingMods.Line));
                _pausedNotice = Text.T("Construction paused, saving is off");
            }
            else if (state.Upgrades.Any(u => u.Stage == UpgradeStage.RightsOwned || u.RightsPaid > 0 || u.ConstructionPaid > 0))
            {
                // Bought rights build nothing yet, so saving stays on and keeps them in the save as loaded.
                Log("Saved Based state has paid rights and no construction; it stays as it is until the required mods are back.");
                _pausedNotice = Text.T("Expansion paused");
            }
            else Log("Saved Based state has no construction; it stays as it is until the required mods are back.");
            return;
        }
        Engine.RestoreState(state);
        Payments.SetSession(BasedSave.SaveId);
        _worldDirty = true;
        if (!ApplyWorld()) return;
        Log(WorldApplied()
            ? "Saved Based state and world restored before property objects."
            : "Saved Based state restored; world placement is pending.");
    }

    private static void SleepEnded(int skippedMinutes)
    {
        if (!NativeBus.IsHost) { Log("Sleep ended; the host advances construction."); return; }
        if (!_main) { Log("Sleep ended outside the main scene; construction unchanged."); return; }
        if (Failure.Length > 0) { Warn("Sleep ended; construction unchanged because of an earlier failure: " + Failure); return; }
        try { AdvanceCycle(NightCycle((long)VariableDatabase.Instance.GetValue<float>("Sleep_Count"))); }
        catch (Exception error) { Fail("sleep transition", error); }
        Morning();
    }

    // The game's sleep count of the last night seen in this session and when it ended; a second end of the same sleep
    // repeats the count within moments, a real next night comes minutes later.
    private static long _lastSleepCount = -1;
    private static float _lastSleepEndAt = -1;
    private const float SameSleepWindow = 30f;

    // The night's construction cycle. Normally the game's sleep count; but a save whose Based state is ahead of the
    // game's count (a restored or copied game save, a reset count) would otherwise skip every night as already
    // processed, so a new night that the count does not cover is taken as the cycle after the last one processed.
    private static long NightCycle(long sleepCount)
    {
        bool repeated = sleepCount == _lastSleepCount && _lastSleepEndAt >= 0 && Time.unscaledTime - _lastSleepEndAt < SameSleepWindow;
        _lastSleepCount = sleepCount;
        _lastSleepEndAt = Time.unscaledTime;
        long last = Engine.ExportState().LastSleepCycle;
        if (repeated || sleepCount > last) return sleepCount;
        Warn("The game's sleep count " + sleepCount + " is not past the last construction cycle " + last + "; this night counts as cycle " + (last + 1) + ".");
        return last + 1;
    }

    // Host, after the night's construction cycle.
    private static void Morning()
    {
        try { Content.MotelRoom.MotelVance.SleepEnded(); }
        catch (Exception error) { Error("Mr. Vance's trade could not open after the sleep: " + error); }
        try { Content.MotelRoom.MotelTunnel.SleepEnded(); }
        catch (Exception error) { Error("Donna's text about Mr. Vance's tunnel failed after the sleep: " + error); }
        try { Content.MotelRoom.VanceQuest.SleepEnded(); }
        catch (Exception error) { Error("Mr. Vance's hidden quest could not move on after the sleep: " + error); }
        try { Content.MotelRoom.VanceStory.SleepEnded(); }
        catch (Exception error) { Error("The Room One chapters could not move on after the sleep: " + error); }
        try { Content.MotelRoom.VanceHangouts.SleepEnded(); }
        catch (Exception error) { Error("the night talks and the daily gift could not move on after the sleep: " + error); }
        try { Content.MotelRoom.VanceFavours.SleepEnded(); }
        catch (Exception error) { Error("the favours could not move on after the sleep: " + error); }
        try { Content.MotelRoom.VanceTrips.SleepEnded(); }
        catch (Exception error) { Error("the Vigil trips could not move on after the sleep: " + error); }
        try { Content.MotelRoom.VanceRewards.SleepEnded(); }
        catch (Exception error) { Error("the chapter rewards could not move on after the sleep: " + error); }
    }

    private static void AdvanceCycle(long cycle)
    {
        // A blocked site keeps its own build where it is; the builds on every other site go on.
        var held = new HashSet<string>(StringComparer.Ordinal);
        foreach (var site in Sites)
        {
            string? upgradeId = Constructing(site);
            string name = upgradeId == null ? "" : BlockerNames(BlockingItems(site, upgradeId));
            // Without its property the work of another mod's build stops, and nothing is lost.
            if (upgradeId != null && Content.Guests.GuestSites.Waiting(site))
            {
                Log("Construction of " + site.Base.Id + " paused in sleep cycle " + cycle + ": its property is not in this game.");
                held.Add(site.Base.Id);
            }
            if (name.Length > 0)
            {
                Warn("Construction of " + site.Base.Id + " held in sleep cycle " + cycle + ": " + name + " stands on a marked wall.");
                held.Add(site.Base.Id);
            }
            SetHeld(site, name);
        }
        var before = Engine.ExportState();
        var finishedBefore = Finished();
        // The night's weather is read once and serves both the rain delay and the hidden builds.
        bool rained = NightRain.Take(out string source);
        var waiting = Secrets.WaitingTonight();
        DelayForRain(cycle, rained, source, held);
        var result = Engine.AdvanceSleep(cycle, held);
        if (!result.Applied) { Log("Sleep skipped: " + result.Reason); return; }
        _worldDirty = true;
        if (!ApplyWorld())
        {
            Engine.RestoreState(before);
            // The other targets already moved on to the next night; put the world back to the restored plan. A second
            // failure stays logged and keeps saving off.
            Warn("Sleep cycle " + cycle + " not applied; the world goes back to the state before the night.");
            _worldDirty = true;
            if (ApplyWorld())
                Warn("World re-applied for the state before sleep cycle " + cycle + "; the failure stays set, so saving and construction sync stay off: " + Failure);
            else Warn("Re-applying the world for the state before sleep cycle " + cycle + " failed too; saving stays off.");
            return;
        }
        var texts = Secrets.RecordMissed(cycle, waiting, rained, source);
        foreach (var (_, upgradeId) in Finished().Except(finishedBefore))
        {
            Content.Sewer.SewerUnveil.Finished(upgradeId);
            FirstLook.Finished(upgradeId);
        }
        Changed();
        foreach (var text in texts) text();
        Log("Construction sleep cycle " + cycle + " applied; revision " + Engine.Revision + ".");
        // A stage that finished in this sleep leaves the crew's trash behind, once, on the host.
        foreach (var (site, upgradeId) in Finished().Except(finishedBefore))
        {
            try { ConstructionLitter.Drop(site, upgradeId); }
            catch (Exception error) { Contain("construction litter for " + upgradeId, error); }
        }
    }

    // Rain on a night spent without a roof costs a running build one night, once per build. The delay is recorded
    // before AdvanceSleep, which then leaves that build where it is and moves the others on.
    private static void DelayForRain(long cycle, bool rained, string source, IReadOnlyCollection<string> held)
    {
        foreach (var site in Sites)
        {
            string? upgradeId = Constructing(site);
            if (upgradeId == null) continue;
            string name = site.Base.Id + "/" + upgradeId;
            // A held build does not move tonight anyway, so rain must not use up its one delay.
            if (held.Contains(site.Base.Id)) continue;
            if (Engine.GetUpgrade(site.Base.Id, upgradeId).RainDelayed)
            {
                Log("No rain delay for " + name + " in sleep cycle " + cycle + ": rain already cost this build a night (rain " + (rained ? "seen" : "not seen") + ", " + source + ").");
                continue;
            }
            if (!Engine.IsOpenToRain(site.Base.Id, upgradeId))
            {
                Log("No rain delay for " + name + " in sleep cycle " + cycle + ": the build is not open to rain (rain " + (rained ? "seen" : "not seen") + ", " + source + ").");
                continue;
            }
            if (!rained)
            {
                Log("No rain delay for " + name + " in sleep cycle " + cycle + ": no rain seen (" + source + ").");
                continue;
            }
            var delay = Engine.DelayForRain(site.Base.Id, upgradeId, cycle);
            if (delay.Applied) Log("Construction of " + name + " delayed one night by rain in sleep cycle " + cycle + " (" + source + ").");
            else Warn("Rain delay of " + name + " in sleep cycle " + cycle + " refused: " + delay.Reason + ".");
        }
    }

    internal static void Changed()
    {
        // A build ordered with the crew's move is cleared before the world shows its construction.
        CrewMoves.PackDue();
        _worldDirty = true;
        if (!ApplyWorld()) return;
        BasedSave.Capture(Engine.ExportState());
        BroadcastSnapshot();
    }

    private static void BroadcastSnapshot()
    {
        if (!NativeBus.IsHost) return;
        foreach (int peer in PeerSnapshots.Keys.ToArray())
        {
            // One unreachable client must not stop the others from getting the new state.
            try
            {
                if (!InstanceFinder.ServerManager.Clients.ContainsKey(peer)) { PeerSnapshots.Remove(peer); continue; }
                SendSnapshot(peer);
            }
            catch (Exception error) { Warn("Snapshot for peer " + peer + " failed: " + error.Message); }
        }
    }

    // Each target ends up with one state: the phase under construction wins over finished upgrades on the same target.
    private static Dictionary<string, string> DesiredWorld()
    {
        var desired = new Dictionary<string, string>(StringComparer.Ordinal);
        var underConstruction = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in Engine.Definitions)
        foreach (var upgrade in definition.Upgrades)
        foreach (var effect in upgrade.Effects.Where(e => e.Kind == UpgradeEffectKinds.WorldState))
        {
            var state = Engine.GetUpgrade(definition.Id, upgrade.Id);
            string? phaseId = Engine.CurrentPhase(definition.Id, upgrade.Id);
            string wanted = state.Stage == UpgradeStage.Complete ? effect.StateId
                : state.Stage == UpgradeStage.Constructing ? upgrade.ConstructionWorldState(phaseId) : "";
            if (underConstruction.Contains(effect.TargetId)) continue;
            if (state.Stage == UpgradeStage.Constructing && wanted.Length > 0) underConstruction.Add(effect.TargetId);
            if (wanted.Length > 0 || !desired.ContainsKey(effect.TargetId)) desired[effect.TargetId] = wanted;
        }
        return desired;
    }

    private const string WorldStateFailure = "applying world state ";

    // A failed world state leaves the other targets built, so what stands in them (Mr. Vance, the dug cellar, the sewer
    // rooms) keeps running; buying, construction, sync and saving stay off. Every other failure stops the whole frame.
    private static bool Broken => Failure.Length > 0 && !Failure.StartsWith(WorldStateFailure, StringComparison.Ordinal);

#if DEBUG
    // Set by "baseddiag failstate": this target's world state fails on every apply, also after loading a save again.
    internal static string DebugFailState = "";
#endif

    private static bool ApplyWorld()
    {
        var requested = new List<string>();
        bool failed = false;
        // A state that fails leaves the other targets alone: a broken back room must not keep the loading dock away.
        foreach (var target in DesiredWorld())
        {
#if DEBUG
            if (target.Key == DebugFailState)
            {
                Fail(WorldStateFailure + target.Key + "/" + target.Value, new InvalidOperationException("Forced by baseddiag failstate."));
                failed = true;
                continue;
            }
#endif
            if (Content.Guests.GuestSites.Defer(target.Key, target.Value)) continue;
            if (!MapExpansionsApi.TrySetWorldState(target.Key, target.Value, out string error))
            {
                Fail(WorldStateFailure + target.Key + "/" + target.Value + Content.Guests.GuestSites.Origin(target.Key), new InvalidOperationException(error));
                failed = true;
                continue;
            }
            requested.Add(target.Key + "/" + target.Value);
        }
        if (failed) return false;
        // Employees above the game's limit would be dropped on load, and the next save would lose them for good.
        try
        {
            foreach (var site in Sites.Where(s => !s.Found)) StaffRoom.Apply(site);
        }
        catch (Exception error)
        {
            Fail("raising the employee limit", error);
            return false;
        }
        _worldDirty = false;
        // On a client, a state that failed once and now applied leaves nothing broken behind. Keeping the failure would
        // stop a joining client's sync for good: it never acknowledges the host's snapshot, and the host drops it. The
        // host keeps its failure: the game may already have dropped employees above the limit while loading, and the
        // next save would lose them for good.
        if (!NativeBus.IsHost && Failure.StartsWith(WorldStateFailure, StringComparison.Ordinal))
        {
            Log("World states applied after an earlier failure; construction sync resumes. Earlier: " + Failure);
            Failure = "";
        }
        string desiredStates = string.Join(",", requested);
        if (_lastWorld != desiredStates)
        {
            _lastWorld = desiredStates;
            Log("World states requested: " + desiredStates);
        }
        return true;
    }

    private static string Snapshot() => Wire + JsonConvert.SerializeObject(new StatePacket
        { Kind = "snapshot", SaveId = BasedSave.SaveId, Revision = Engine.Revision, State = Engine.ExportSnapshot(),
          Guests = Content.Guests.GuestSites.Ids,
          Holds = new Dictionary<string, string>(_holds, StringComparer.Ordinal), HeldBy = _holds.Values.FirstOrDefault() ?? "" });

    // A state that waits for another mod's property does not count, but on a client it holds the answer back for a while.
    private static bool WorldApplied()
    {
        var desired = DesiredWorld();
        bool Waits(KeyValuePair<string, string> target) => Content.Guests.GuestSites.Defer(target.Key, target.Value);
        bool applied = desired.Where(t => !Waits(t)).All(t => MapExpansionsApi.IsWorldStateApplied(t.Key));
        return applied && (NativeBus.IsHost || !Content.Guests.GuestSites.KeepsJoinWaiting());
    }

    // Host and client: another mod's property came into the scene, so what waited for it can stand.
    internal static void ReapplyWorld(string why)
    {
        Log("World states applied again: " + why + ".");
        _worldDirty = true;
        ApplyWorld();
    }

    private static void SendSnapshot(int peer)
    {
        if (!MapExpansionsApi.RequirePeerWorldStateAck(peer, Engine.Revision))
            throw new InvalidOperationException("Could not guard world-state replication for peer " + peer);
        PeerSnapshots[peer] = BasedSave.SaveId + ":" + Engine.Revision;
        NativeBus.SendToPeer(peer, Snapshot());
    }

    private static void ReceiveHost(int peer, string payload)
    {
        if (!payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<StatePacket>(payload.Substring(Wire.Length))
                ?? throw new InvalidOperationException("Empty state packet.");
            if (packet.Kind == "request") SendSnapshot(peer);
            else if (packet.Kind == "progress")
            {
                string current = packet.SaveId + ":" + packet.Revision;
                if (!PeerSnapshots.TryGetValue(peer, out string? sent) || sent != current)
                {
                    Log("Snapshot progress ignored: peer " + peer + " reports " + current + ", sent " + (sent ?? "nothing") + ".");
                    return;
                }
                if (!JoinProgress.Available)
                    Log("Snapshot progress of peer " + peer + " not passed on: this MapExpansions has no join progress.");
                else if (!JoinProgress.Report(peer, packet.Revision))
                    Log("Snapshot progress of peer " + peer + " for revision " + packet.Revision + " not taken by MapExpansions.");
            }
            else if (packet.Kind == "ack")
            {
                // One purchase sends several revisions, so an answer to an earlier one can arrive after the next went out.
                if (packet.SaveId == BasedSave.SaveId && packet.Revision < Engine.Revision)
                {
                    Log("Older snapshot acknowledgement ignored: revision " + packet.Revision + " after " + Engine.Revision + ", peer " + peer + ".");
                    return;
                }
                string key = packet.SaveId + ":" + packet.Revision;
                if (!PeerSnapshots.TryGetValue(peer, out string? expected) || expected != key)
                    throw new InvalidOperationException("Snapshot acknowledgement does not match peer/session/revision.");
                if (!MapExpansionsApi.ConfirmPeerWorldStateAck(peer, packet.Revision))
                    throw new InvalidOperationException("MapExpansions rejected snapshot acknowledgement.");
            }
        }
        catch (Exception error) { Warn("Rejected snapshot message from peer " + peer + ": " + error); }
    }

    private static void ReceiveClient(string payload)
    {
        if (NativeBus.IsHost || !payload.StartsWith(Wire, StringComparison.Ordinal)) return;
        try
        {
            var packet = JsonConvert.DeserializeObject<StatePacket>(payload.Substring(Wire.Length))
                ?? throw new InvalidOperationException("Empty state packet.");
            if (packet.Kind != "snapshot" || packet.State == null || string.IsNullOrEmpty(packet.SaveId))
                throw new InvalidOperationException("Invalid host snapshot.");
            if (_snapshotReceived && packet.State.Revision < Engine.Revision)
            {
                Log("Older host snapshot ignored: revision " + packet.State.Revision + " after " + Engine.Revision + ".");
                return;
            }
            BasedSave.AdoptSession(packet.SaveId);
            Content.Guests.GuestSites.HostHas(packet.Guests);
            Restore(packet.State);
            _holds = new Dictionary<string, string>(packet.Holds ?? new Dictionary<string, string>(), StringComparer.Ordinal);
            // A host of 1.6.1 or older sends one hold without its site; it was the first site under construction.
            if (packet.Holds == null && packet.HeldBy.Length > 0 && Sites.FirstOrDefault(s => Constructing(s) != null) is { } oldHeld)
                _holds[oldHeld.Base.Id] = packet.HeldBy;
            _snapshotReceived = true;
            _lastAck = "";
        }
        catch (Exception error) { Fail("host snapshot", error); }
    }

    internal sealed class StatePacket
    {
        public string Kind { get; set; } = "";
        public string SaveId { get; set; } = "";
        public long Revision { get; set; }
        public BasedState? State { get; set; }
        // Per base id: what holds that site's build. HeldBy stays for clients of 1.6.1 and older, which read one hold.
        public Dictionary<string, string>? Holds { get; set; }
        public string HeldBy { get; set; } = "";
        // The ids of the plans other mods handed in on the host; null from a host that knows none of this.
        public string[]? Guests { get; set; }
    }

    // Saving was refused, so the player gets told once instead of finding out after a quit.
    internal static void WarnSaveBlocked()
    {
        Warn("Save blocked because the expansion is incomplete: " + Failure);
        if (_saveWarningShown) return;
        _saveWarningShown = true;
        try
        {
            if (MissingMods.Any) Notices.Send(Text.T("Construction paused, saving is off"), MissingMods.Line, null, 8f, false);
            else Notices.Send(Content.Guests.GuestSites.OwnerInFailure(Failure) ?? "Based", Text.T("Saving is off: the expansion could not be applied."), null, 8f, false);
        }
        catch (Exception error) { Warn("Save warning could not be shown: " + error.Message); }
    }

    internal static void Log(string message) => Instance.LoggerInstance.Msg("[Based] " + message);
    internal static void Warn(string message) => Instance.LoggerInstance.Warning("[Based] " + message);
    internal static void Error(string message) => Instance.LoggerInstance.Error("[Based] " + message);

    // An error in the crew or the plan costs that feature, not the player's ability to save.
    private static void Contain(string operation, Exception error)
    {
        if (ContainedErrors.Add(operation + ":" + error.Message))
            MelonLogger.Error("[Based] " + operation + " failed; saving stays on: " + error);
    }

    internal static void Fail(string operation, Exception error)
    {
        string failure = operation + ": " + error.Message;
        if (Failure != failure) MelonLogger.Error("[Based] " + failure + "\n" + error);
        Failure = failure;
    }
}

[HarmonyPatch(typeof(DialogueHandler), nameof(DialogueHandler.ContinueSubmitted))]
internal static class KeepConversationUnderPlan
{
    private static bool Prefix(DialogueHandler __instance)
    {
        if (!Mod.HoldsConversation(__instance)) return true;
        Mod.Log("Click under the construction plan ignored; the conversation stays open.");
        return false;
    }
}

// The join keepalive came with a later MapExpansions than Based's minimum. Only Report names the new member, so a method
// that calls it is never compiled against an older MapExpansions, and the host's message handler keeps working there.
internal static class JoinProgress
{
    private static bool? _available;

    internal static bool Available => _available ??= Detect();

    private static bool Detect()
    {
        bool found = typeof(MapExpansionsApi).GetMethod("ReportPeerWorldStateProgress", new[] { typeof(int), typeof(long) }) != null;
        Mod.Log(found ? "MapExpansions takes join progress; a slow join is kept alive."
                      : "This MapExpansions has no join progress; a slow join can run into its time limit.");
        return found;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool Report(int peer, long revision) => MapExpansionsApi.ReportPeerWorldStateProgress(peer, revision);
}

// The game saves through both overloads, and the short one can be inlined into its callers.
[HarmonyPatch]
internal static class PreventUnsafeSave
{
    // Save() and Save(string) exist on 0.4.7 and 0.4.8; both are picked by their parameter list. A missing one is
    // logged and skipped so the other still gets its patch.
    private static IEnumerable<MethodBase> TargetMethods()
    {
        var shortSave = AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Save), new Type[0]);
        var pathSave = AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Save), new[] { typeof(string) });
        if (shortSave == null) MelonLoader.MelonLogger.Warning("[Based] SaveManager.Save() was not found; a failed load can be saved over through it.");
        else yield return shortSave;
        if (pathSave == null) MelonLoader.MelonLogger.Warning("[Based] SaveManager.Save(string) was not found; a failed load can be saved over through it.");
        else yield return pathSave;
    }

    private static bool Prefix()
    {
        if (Mod.Failure.Length == 0) return true;
        Mod.WarnSaveBlocked();
        return false;
    }
}
