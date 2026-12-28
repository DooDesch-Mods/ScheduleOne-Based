using System.Globalization;
using System.Text.Json.Nodes;
using Based.Content;
using Based.Core;
using Based.UI;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppScheduleOne.Building;
using Il2CppScheduleOne.EntityFramework;
using Il2CppScheduleOne.ItemFramework;
using Il2CppScheduleOne.Management;
using Il2CppScheduleOne.Persistence;
using Il2CppScheduleOne.Persistence.Datas;
using Il2CppScheduleOne.Tiles;
using UnityEngine;
using UnityEngine.Events;
using Grid = Il2CppScheduleOne.Tiles.Grid;
using Property = Il2CppScheduleOne.Property.Property;

namespace Based.Runtime;

// The crew's move: a construction order can include the crew clearing the marked walls. On the host, the objects that
// stand there are written down with the game's own save data (contents, plants, settings) and taken out of the world;
// the links other objects had to them (a botanist's pots, a packager's routes) are written down too. Once the build is
// finished, every object goes back through the game's own loader, onto its old spot or, when that spot is gone, onto
// the nearest free one, and the links are restored. Until then nobody can place anything in the room.
internal static class CrewMoves
{
    private const float TickInterval = 2f;
    private const float LockNoticeInterval = 15f;
    // How far around a marked wall a placement area counts as part of the room the crew works in.
    private const float RoomMargin = 1f;
    // How far from its old spot a wall object may go back onto another wall.
    private const float SurfaceSearch = 8f;
    // Metres a turned spot counts as farther than one in the item's own facing.
    private const float RotationCost = 1f;
    private static float _nextTick, _nextLockNotice = -1;
    private static long _lockRevision = -1;
    private static readonly HashSet<string> Locked = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> LockedBy = new(StringComparer.Ordinal);
    // The sleep cycle of the last attempt per build that left objects without a spot; they try again the next night.
    private static readonly Dictionary<string, long> StuckAt = new(StringComparer.Ordinal);

    // True while the crew puts objects back: their own placement checks must not see the room as closed.
    internal static bool Restoring { get; private set; }

    internal static void ResetForMenu()
    {
        StuckAt.Clear();
        Locked.Clear();
        LockedBy.Clear();
        _lockRevision = -1;
    }

    // The names of what the crew holds for a build, for the plan.
    internal static string[] HeldNames(SiteDefinition site, string upgradeId) =>
        Mod.Engine.MoveJobs().FirstOrDefault(j => j.BaseId == site.Base.Id && j.UpgradeId == upgradeId)?.Items.Select(i => i.Name).Distinct().ToArray()
        ?? Array.Empty<string>();

    // Host, before the world follows a new state: a build ordered with the crew's move and not yet cleared gets cleared
    // now, so its construction never starts with objects on its walls.
    internal static void PackDue()
    {
        if (!NativeBus.IsHost) return;
        var load = LoadManager.Instance;
        if (load == null || !load.IsGameLoaded || load.IsLoading) return;
        var jobs = Mod.Engine.MoveJobs();
        foreach (var site in Mod.Sites)
        {
            string? upgradeId = Mod.Constructing(site);
            if (upgradeId == null || !Mod.Engine.GetUpgrade(site.Base.Id, upgradeId).Movers) continue;
            if (jobs.Any(j => j.BaseId == site.Base.Id && j.UpgradeId == upgradeId)) continue;
            try { Pack(site, upgradeId); }
            catch (Exception error) { Mod.Error("Crew move of " + site.Base.Id + "/" + upgradeId + " failed before anything was taken out: " + error); }
        }
    }

    private static void Pack(SiteDefinition site, string upgradeId)
    {
        string key = site.Base.Id + "/" + upgradeId;
        var property = PropertyOf(site) ?? throw new InvalidOperationException("the property " + site.Base.PropertyId + " is not in the scene");
        var items = Mod.BlockingItems(site, upgradeId);
        var job = new MoveJob { BaseId = site.Base.Id, UpgradeId = upgradeId, Packed = true, DropsReturned = true };
        var guids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            string guid = item.GUID.ToString();
            string json = item.GetSaveData().GetJson(false);
            var at = item.transform.position;
            job.Items.Add(new MovedItem(guid, item.GetManagementName(), json, at.x, at.y, at.z));
            guids.Add(guid);
            var grid = item.TryCast<GridItem>()?.OwnerGrid;
            if (grid != null) AddOnce(job.Grids, grid.GUID.ToString());
            var surface = item.TryCast<SurfaceItem>()?.ParentSurface;
            if (surface != null) AddOnce(job.Surfaces, surface.GUID.ToString());
        }
        LockRoom(site, upgradeId, property, job);
        if (guids.Count > 0) job.Refs.AddRange(Links(property, guids));
        // The record is stored before anything leaves the world, so a save in between keeps every object.
        var stored = Mod.Engine.PutMoveJob(job);
        if (!stored.Applied) throw new InvalidOperationException("the crew move could not be stored: " + stored.Reason);
        Mod.Log("Crew move of " + key + ": " + job.Items.Count + " object(s) and " + job.Refs.Count + " link(s) written down; room closed on "
            + job.Grids.Count + " grid(s) and " + job.Surfaces.Count + " wall(s).");
        foreach (var item in items)
        {
            string name = item.GetManagementName(), guid = item.GUID.ToString();
            try
            {
                item.Destroy_Server();
                // The destroyed object keeps its GUID registered, and the loader skips a registered GUID.
                Il2Cpp.GUIDManager.DeregisterObject(item.Cast<Il2CppScheduleOne.IGUIDRegisterable>());
                Mod.Log("Crew move of " + key + ": took " + name + " (" + guid + ") off the marked walls.");
            }
            catch (Exception error) { Mod.Error("Crew move of " + key + ": " + name + " (" + guid + ") could not be taken out; it stays on the walls: " + error); }
        }
    }

    private static void AddOnce(List<string> list, string value)
    {
        if (!list.Contains(value)) list.Add(value);
    }

    // Every placement area of the room: the areas the moved objects stood in and every grid and wall near a marked wall.
    private static void LockRoom(SiteDefinition site, string upgradeId, Property property, MoveJob job)
    {
        var areas = site.KeepClearOf(upgradeId).Select(a => { var b = a; b.Expand(RoomMargin * 2f); return b; }).ToArray();
        foreach (var grid in property.Grids)
        {
            if (grid == null) continue;
            foreach (var tile in grid.Tiles)
                if (tile != null && areas.Any(a => a.Contains(tile.transform.position))) { AddOnce(job.Grids, grid.GUID.ToString()); break; }
        }
        foreach (var area in areas)
            foreach (var hit in Physics.OverlapBox(area.center, area.extents, Quaternion.identity, ~0, QueryTriggerInteraction.Collide))
            {
                var surface = hit.GetComponentInParent<Surface>();
                if (surface != null && surface.ParentProperty?.Pointer == property.Pointer) AddOnce(job.Surfaces, surface.GUID.ToString());
            }
    }

    // The configuration fields of the objects and employees that stay and point at a moved object. The game clears such a
    // link when its object is destroyed, so each one is written down as it was.
    private static IEnumerable<MovedRef> Links(Property property, HashSet<string> moved)
    {
        foreach (var configurable in property.Configurables)
        {
            if (configurable == null) continue;
            string owner = OwnerGuid(configurable);
            if (owner.Length == 0 || moved.Contains(owner)) continue;
            var fields = configurable.Configuration?.Fields;
            if (fields == null) continue;
            for (int i = 0; i < fields.Count; i++)
            {
                var (kind, json) = FieldData(fields[i]);
                if (kind.Length == 0 || !moved.Any(json.Contains)) continue;
                yield return new MovedRef(owner, i, kind, json);
            }
        }
    }

    private static (string Kind, string Json) FieldData(ConfigField field)
    {
        var single = field.TryCast<ObjectField>();
        if (single != null) return ("Object", JsonUtility.ToJson(single.GetData()));
        var list = field.TryCast<ObjectListField>();
        if (list != null) return ("ObjectList", JsonUtility.ToJson(list.GetData()));
        var routes = field.TryCast<RouteListField>();
        if (routes != null) return ("RouteList", JsonUtility.ToJson(routes.GetData()));
        return ("", "");
    }

    private static string OwnerGuid(IConfigurable configurable)
    {
        var item = configurable.TryCast<BuildableItem>();
        if (item != null) return item.GUID.ToString();
        var npc = configurable.TryCast<Il2CppScheduleOne.NPCs.NPC>();
        return npc != null ? npc.GUID.ToString() : "";
    }

    private static Property? PropertyOf(SiteDefinition site) =>
        Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.Property.PropertyManager>.Instance?.GetProperty(site.Base.PropertyId);

    // Host, every frame: puts back what the crew holds for finished builds.
    internal static void Tick()
    {
        if (!NativeBus.IsHost || Time.unscaledTime < _nextTick) return;
        _nextTick = Time.unscaledTime + TickInterval;
        var load = LoadManager.Instance;
        if (load == null || !load.IsGameLoaded || load.IsLoading || !Mod.WorldSettled) return;
        bool changed = false;
        long cycle = Mod.Engine.ExportState().LastSleepCycle;
        foreach (var job in Mod.Engine.MoveJobs())
        {
            string key = job.BaseId + "/" + job.UpgradeId;
            var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == job.BaseId);
            bool known = site != null && site.Base.Upgrades.Any(u => u.Id == job.UpgradeId);
            if (known && Mod.Engine.GetUpgrade(job.BaseId, job.UpgradeId).Stage != UpgradeStage.Complete) continue;
            if (StuckAt.TryGetValue(key, out long tried) && tried == cycle) continue;
            var manager = BuildManager.Instance;
            if (manager == null || manager.isBuilding)
            {
                Mod.Log("Crew move of " + key + " waits: the host is placing something.");
                continue;
            }
            try { changed |= Settle(site, job, cycle); }
            catch (Exception error)
            {
                StuckAt[key] = cycle;
                Mod.Error("Crew move of " + key + " could not put everything back; it tries again after the next night: " + error);
            }
        }
        if (changed) Mod.Changed();
    }

    private static bool Settle(SiteDefinition? site, MoveJob job, long cycle)
    {
        string key = job.BaseId + "/" + job.UpgradeId;
        var property = site != null ? PropertyOf(site) : null;
        if (property == null) throw new InvalidOperationException("the property of " + key + " is not in the scene");
        if (!job.DropsReturned) ForgetReturned(key, job);
        int back = 0, moved = 0;
        Restoring = true;
        try
        {
            // Objects that hang from another one (grow lights on a suspension rack) need their holder back first.
            foreach (var item in job.Items.OrderBy(i => i.Json.Contains("ProceduralGridItemData", StringComparison.Ordinal) ? 1 : 0).ToList())
            {
                try
                {
                    var outcome = Restore(key, item, property);
                    if (outcome == Outcome.NoRoom) continue;
                    if (outcome == Outcome.Home) back++; else moved++;
                    // Out of the record at once: whatever happens from here on, this object never goes back a second
                    // time, also not after the player picked it up.
                    job.Items.Remove(item);
                    Store(key, job);
                }
                catch (Exception error)
                {
                    Mod.Error("Crew move of " + key + ": " + item.Name + " (" + item.Guid + ") could not go back; the crew keeps it: " + error);
                }
            }
        }
        finally { Restoring = false; }
        string title = site != null ? Text.T(site.PropertyName) : "Based";
        if (job.Items.Count > 0)
        {
            StuckAt[key] = cycle;
            string names = string.Join(Text.ItemSeparator, job.Items.Select(i => i.Name).Distinct());
            Mod.Warn("Crew move of " + key + ": " + back + " back on their spot, " + moved + " on another spot, " + job.Items.Count + " without a free spot (" + names + "); next try after the next night.");
            Notices.Send(title, Text.T("The crew found no room for {0} and tries again tomorrow.", Text.Items(names)), null, 8f, true);
            return back + moved > 0;
        }
        int linked = 0;
        foreach (var link in job.Refs)
        {
            // The game's own screens follow a restored link and can throw. The objects stand again at this point, so one
            // link must neither stop the others nor keep the room closed.
            try { if (RestoreLink(key, property, link)) linked++; }
            catch (Exception error)
            {
                Mod.Warn("Crew move of " + key + ": restoring the " + link.Kind + " link of " + link.Owner + " field " + link.Field
                    + " failed; that setting may have to be made again: " + error);
            }
        }
        var removed = Mod.Engine.RemoveMoveJob(job.BaseId, job.UpgradeId);
        if (!removed.Applied) Mod.Error("Crew move of " + key + " is done, but its record could not be removed: " + removed.Reason);
        StuckAt.Remove(key);
        Mod.Log("Crew move of " + key + " done: " + back + " object(s) back on their spot, " + moved + " on another spot, " + linked + " of " + job.Refs.Count + " link(s) restored; room open.");
        if (back + moved > 0) Notices.Send(title, Text.T("The crew put everything back."), null, 6f, true);
        return true;
    }

    private static void Store(string key, MoveJob job)
    {
        var stored = Mod.Engine.PutMoveJob(job);
        if (!stored.Applied) Mod.Error("Crew move of " + key + ": the objects still held could not be stored: " + stored.Reason);
    }

    private static bool Stands(MovedItem moved)
    {
        var item = Il2Cpp.GUIDManager.GetObject<BuildableItem>(new Il2CppSystem.Guid(moved.Guid));
        return item != null && !item.IsDestroyed;
    }

    // A record without DropsReturned can list objects that were put back before a link restore failed and that the
    // player has picked up since; putting those back again would copy them. The crew put them back if some of them stand
    // and either a night has passed since the build was finished or most of them stand. With none of them standing the
    // record reads like one whose objects never left the crew, so all of them go back.
    private static void ForgetReturned(string key, MoveJob job)
    {
        var gone = job.Items.Where(i => !Stands(i)).ToList();
        int standing = job.Items.Count - gone.Count;
        // A record of a build this Based no longer knows has no finishing night to compare with.
        var state = Mod.Engine.ExportState();
        var upgrade = state.Upgrades.FirstOrDefault(u => u.BaseId == job.BaseId && u.UpgradeId == job.UpgradeId);
        bool nightSince = upgrade != null && state.LastSleepCycle > upgrade.LastSleepCycle;
        bool returned = standing > 0 && (nightSince || standing > gone.Count);
        Mod.Log("Crew move of " + key + ": record of an older Based, " + standing + " of " + job.Items.Count + " object(s) stand, night since the build: "
            + nightSince + "; " + (returned ? "the crew had put them back." : "the crew still holds them."));
        job.DropsReturned = true;
        if (!returned) return;
        foreach (var item in gone)
            Mod.Warn("Crew move of " + key + ": " + item.Name + " (" + item.Guid + ") was put back and is gone since; it does not go back a second time.");
        job.Items.RemoveAll(gone.Contains);
        Store(key, job);
    }

    private enum Outcome { Home, Elsewhere, NoRoom }

    private static Outcome Restore(string key, MovedItem moved, Property property)
    {
        var existing = Il2Cpp.GUIDManager.GetObject<BuildableItem>(new Il2CppSystem.Guid(moved.Guid));
        if (existing != null && !existing.IsDestroyed)
        {
            Mod.Warn("Crew move of " + key + ": " + moved.Name + " (" + moved.Guid + ") already stands in the world; nothing to put back.");
            return Outcome.Home;
        }
        if (existing != null) Il2Cpp.GUIDManager.DeregisterObject(existing.Cast<Il2CppScheduleOne.IGUIDRegisterable>());
        var data = JsonUtility.FromJson(moved.Json, Il2CppType.Of<DynamicSaveData>())?.Cast<DynamicSaveData>()
            ?? throw new FormatException("the saved data does not read as DynamicSaveData");
        var item = JsonNode.Parse(data.BaseData) as JsonObject ?? throw new FormatException("the saved base data is not an object");
        var at = new Vector3(moved.X, moved.Y, moved.Z);
        string where;
        bool home;
        if (item["GridGUID"] != null)
        {
            if (!PlaceOnGrid(item, property, at, out home, out where)) { Mod.Warn("Crew move of " + key + ": no free floor spot for " + moved.Name + ": " + where); return Outcome.NoRoom; }
        }
        else if (item["ParentSurfaceGUID"] != null)
        {
            if (!PlaceOnSurface(item, property, at, out home, out where)) { Mod.Warn("Crew move of " + key + ": no free wall spot for " + moved.Name + ": " + where); return Outcome.NoRoom; }
        }
        else { home = true; where = "as saved"; }
        data.BaseData = item.ToJsonString();
        var load = LoadManager.Instance;
        var loader = load.GetObjectLoader(data.DataType) ?? throw new InvalidOperationException("the game has no loader for " + data.DataType);
        // Loaders apply settings once loading completes; here the crew completes this one load by itself.
        var original = load.onLoadComplete;
        var deferred = new UnityEvent();
        load.onLoadComplete = deferred;
        try { loader.Load(data); }
        finally { load.onLoadComplete = original; }
        var placed = Il2Cpp.GUIDManager.GetObject<BuildableItem>(new Il2CppSystem.Guid(moved.Guid));
        if (placed == null || placed.IsDestroyed) throw new InvalidOperationException("the game's " + data.DataType + " loader created nothing");
        deferred.Invoke();
        Mod.Log("Crew move of " + key + ": put " + moved.Name + " (" + moved.Guid + ") back " + where + ".");
        return home ? Outcome.Home : Outcome.Elsewhere;
    }

    // False when the object or employee that held the link is gone.
    private static bool RestoreLink(string key, Property property, MovedRef link)
    {
        IConfigurable? owner = null;
        foreach (var configurable in property.Configurables)
            if (configurable != null && OwnerGuid(configurable) == link.Owner) { owner = configurable; break; }
        var fields = owner?.Configuration?.Fields;
        if (fields == null || link.Field < 0 || link.Field >= fields.Count)
        {
            Mod.Warn("Crew move of " + key + ": the link of " + link.Owner + " field " + link.Field + " has no owner any more; skipped.");
            return false;
        }
#if DEBUG
        if (DebugFailLinks) throw new InvalidOperationException("Forced by baseddiag crewlinkfail.");
#endif
        var field = fields[link.Field];
        switch (link.Kind)
        {
            case "Object":
                Need(field.TryCast<ObjectField>(), link).Load(Read<ObjectFieldData>(link.Json));
                break;
            case "ObjectList":
                Need(field.TryCast<ObjectListField>(), link).Load(Read<ObjectListFieldData>(link.Json));
                break;
            case "RouteList":
                Need(field.TryCast<RouteListField>(), link).Load(Read<RouteListData>(link.Json));
                break;
            default: throw new InvalidOperationException("unknown link kind " + link.Kind);
        }
        Mod.Log("Crew move of " + key + ": restored the " + link.Kind + " link of " + link.Owner + " field " + link.Field + ".");
        return true;
    }

#if DEBUG
    // Set by "baseddiag crewlinkfail": every link restore throws, as the game's screens can.
    internal static bool DebugFailLinks;
#endif

    private static T Need<T>(T? field, MovedRef link) where T : class =>
        field ?? throw new InvalidOperationException("field " + link.Field + " of " + link.Owner + " is no " + link.Kind + " field any more");

    private static T Read<T>(string json) where T : Il2CppSystem.Object =>
        JsonUtility.FromJson(json, Il2CppType.Of<T>())?.Cast<T>() ?? throw new FormatException("the saved link does not read as " + typeof(T).Name);

    // The old grid and spot first; else the free spot nearest to where the object stood, on that grid and then on the
    // property's other grids. Every spot passes the game's own placement check.
    private static bool PlaceOnGrid(JsonObject item, Property property, Vector3 at, out bool home, out string where)
    {
        home = false;
        var definition = Definition(item);
        var prefab = definition.BuiltItem.TryCast<GridItem>() ?? throw new InvalidOperationException(definition.ID + " is no grid item");
        string gridGuid = (string?)item["GridGUID"] ?? "";
        var origin = item["OriginCoordinate"] as JsonObject ?? throw new FormatException("the saved grid item has no OriginCoordinate");
        int x = (int)Math.Round((double)origin["x"]!), y = (int)Math.Round((double)origin["y"]!);
        int rotation = (int?)item["Rotation"] ?? 0;
        var own = Il2Cpp.GUIDManager.GetObject<Grid>(new Il2CppSystem.Guid(gridGuid));
        var manager = BuildManager.Instance ?? throw new InvalidOperationException("the game's BuildManager is missing");
        manager.StartBuilding(definition.GetDefaultInstance(1));
        try
        {
            var handler = manager.currentBuildHandler?.GetComponent<BuildUpdate_Grid>() ?? throw new InvalidOperationException("StartBuilding made no grid build handler");
            string reason = "its grid is gone";
            if (own != null && GridSpotValid(handler, own, x, y, rotation, out reason))
            {
                home = true;
                where = "on its spot";
                return true;
            }
            string first = reason;
            var grids = new List<Grid>();
            if (own != null) grids.Add(own);
            foreach (var grid in property.Grids)
                if (grid != null && (own == null || grid.Pointer != own.Pointer)) grids.Add(grid);
            int[] rotations = { rotation, (rotation + 90) % 360, (rotation + 180) % 360, (rotation + 270) % 360 };
            // The nearest spot wins; a turned item counts as RotationCost metres farther, so it keeps its own facing
            // unless that costs a long way. Grids other than its own come after every spot on its own grid.
            var candidates = new List<(Grid Grid, Tile Tile, int Rotation, float Cost)>();
            for (int g = 0; g < grids.Count; g++)
                foreach (var tile in grids[g].Tiles)
                {
                    if (tile == null) continue;
                    float distance = Vector3.Distance(tile.transform.position, at) + g * 1000f;
                    foreach (int r in rotations) candidates.Add((grids[g], tile, r, distance + (r == rotation ? 0f : RotationCost)));
                }
            foreach (var (grid, tile, r, _) in candidates.OrderBy(c => c.Cost))
            {
                if (!GridSpotValid(handler, grid, tile.x, tile.y, r, out _)) continue;
                item["GridGUID"] = grid.GUID.ToString();
                origin["x"] = tile.x;
                origin["y"] = tile.y;
                item["Rotation"] = r;
                where = "on grid " + grid.name + " at [" + tile.x + "," + tile.y + "] rotation " + r + ", its own spot failed: " + first;
                return true;
            }
            where = "its own spot failed (" + first + ") and no grid of the property has room";
            return false;
        }
        finally { if (manager.isBuilding) manager.StopBuilding(); }
    }

    private static BuildableItemDefinition Definition(JsonObject item)
    {
        string itemString = (string?)item["ItemString"] ?? throw new FormatException("the saved object has no ItemString");
        string id = (string?)(JsonNode.Parse(itemString) as JsonObject)?["ID"] ?? throw new FormatException("the saved ItemString has no ID");
        var definition = Il2CppScheduleOne.Registry.GetItem(id)?.TryCast<BuildableItemDefinition>();
        if (definition?.BuiltItem == null) throw new InvalidOperationException("the game has no buildable item '" + id + "'");
        return definition;
    }

    // The game's own grid placement check, run on the build ghost at the spot; the same check as RoomProbe's.
    private static bool GridSpotValid(BuildUpdate_Grid handler, Grid grid, int x, int y, int rotation, out string reason)
    {
        var ghost = handler.BuildableItemClass;
        var origin = grid.GetTile(new Coordinate(x, y));
        reason = "";
        if (ghost == null || origin == null) { reason = "ghost or origin tile is missing"; return false; }
        ghost.transform.rotation = grid.transform.rotation * (Quaternion.Inverse(ghost.BuildPoint.rotation) * ghost.transform.rotation);
        ghost.transform.Rotate(ghost.BuildPoint.up, rotation);
        ghost.transform.position = origin.transform.position - (ghost.OriginFootprint.transform.position - ghost.transform.position);
        Physics.SyncTransforms();
        var pairs = Coordinate.BuildCoordinateMatches(new Coordinate(x, y), ghost.FootprintX, ghost.FootprintY, rotation);
        foreach (var pair in pairs)
        {
            var tile = grid.GetTile(pair.coord2);
            var footprint = ghost.GetFootprintTile(pair.coord1);
            if (tile == null) { reason = $"footprint [{pair.coord2.x},{pair.coord2.y}] has no tile"; return false; }
            // The game's own tile check judges occupants: a pot may stand under a suspension rack.
            if (footprint == null || footprint.AreCornerObstaclesBlocked(tile) || !grid.IsTileValidAtCoordinate(pair.coord2, footprint, ghost))
            { reason = $"the game rejects [{tile.x},{tile.y}]"; return false; }
        }
        if (ghost.GetPenetration(out float px, out float pz, out float py) && Mathf.Max(Mathf.Abs(px), Mathf.Max(Mathf.Abs(pz), Mathf.Abs(py))) > .01f)
        { reason = $"it would stand in a wall (x={px:0.00}, z={pz:0.00}, y={py:0.00})"; return false; }
        if (WallOpenings.Blocks(DrawnBounds(ghost))) { reason = "it would stand in the way through a breakthrough"; return false; }
        ghost.CalculateFootprintTileIntersections();
        handler.CheckIntersections();
        if (!handler._validPosition || handler.closestIntersection?.tile?.OwnerGrid?.Pointer != grid.Pointer)
        { reason = "the game's build check refuses the spot"; return false; }
        return true;
    }

    // The old wall first; else the wall nearest to where the object hung, at the point of that wall closest to it.
    private static bool PlaceOnSurface(JsonObject item, Property property, Vector3 at, out bool home, out string where)
    {
        home = false;
        string surfaceGuid = (string?)item["ParentSurfaceGUID"] ?? "";
        var own = Il2Cpp.GUIDManager.GetObject<Surface>(new Il2CppSystem.Guid(surfaceGuid));
        // A wall that stands still counts as the item's home, unless a breakthrough has opened the wall at the old spot.
        if (own != null && own.gameObject.activeInHierarchy && !WallOpenings.Open(at))
        {
            home = true;
            where = "on its wall";
            return true;
        }
        var definition = Definition(item);
        var manager = BuildManager.Instance ?? throw new InvalidOperationException("the game's BuildManager is missing");
        manager.StartBuilding(definition.GetDefaultInstance(1));
        try
        {
            var handler = manager.currentBuildHandler?.GetComponent<BuildUpdate_Surface>() ?? throw new InvalidOperationException("StartBuilding made no wall build handler");
            var ghost = handler.BuildableItemClass;
            var seen = new HashSet<IntPtr>();
            var candidates = new List<(Surface Surface, BoxCollider Box, float Distance)>();
            foreach (var hit in Physics.OverlapSphere(at, SurfaceSearch, ~0, QueryTriggerInteraction.Collide))
            {
                var surface = hit.GetComponentInParent<Surface>();
                if (surface == null || surface.ParentProperty?.Pointer != property.Pointer || !seen.Add(surface.Pointer)) continue;
                var box = surface.GetComponent<BoxCollider>();
                if (box != null) candidates.Add((surface, box, (box.ClosestPoint(at) - at).sqrMagnitude));
            }
            // Each face offers the point nearest to the old spot and points beside it along the face, every 0.6 m up to
            // 3 m, kept a little inside its edges; the nearest of all is tried first.
            var spots = new List<(Surface Surface, BoxCollider Box, Vector3 Normal, Vector3 Point, float Distance)>();
            foreach (var (surface, box, _) in candidates)
                foreach (var face in surface.ValidFaces)
                {
                    Vector3 normalLocal = Face(face);
                    Vector3 local = box.transform.InverseTransformPoint(at) - box.center;
                    Vector3 half = box.size * .5f;
                    Vector3 along = normalLocal.y != 0 ? Vector3.zero : normalLocal.x != 0 ? Vector3.forward : Vector3.right;
                    for (int step = -5; step <= 5; step++)
                    {
                        if (step != 0 && along == Vector3.zero) continue;
                        Vector3 shifted = local + along * (step * .6f);
                        Vector3 onFace = new(
                            normalLocal.x != 0 ? normalLocal.x * half.x : Mathf.Clamp(shifted.x, -half.x * .9f, half.x * .9f),
                            normalLocal.y != 0 ? normalLocal.y * half.y : Mathf.Clamp(shifted.y, -half.y * .9f, half.y * .9f),
                            normalLocal.z != 0 ? normalLocal.z * half.z : Mathf.Clamp(shifted.z, -half.z * .9f, half.z * .9f));
                        Vector3 point = box.transform.TransformPoint(box.center + onFace);
                        spots.Add((surface, box, normalLocal, point, (point - at).sqrMagnitude));
                    }
                }
            foreach (var (surface, box, normalLocal, point, _) in spots.OrderBy(s => s.Distance))
                {
                    if (WallOpenings.Open(point) || !handler.IsSurfaceValidForItem(surface, box, point)) continue;
                    Vector3 normal = box.transform.TransformDirection(normalLocal).normalized;
                    ghost.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    ghost.transform.rotation = Quaternion.LookRotation(normal, Vector3.up) * Quaternion.Inverse(ghost.BuildPoint.rotation) * ghost.transform.rotation;
                    ghost.transform.position += point - ghost.BuildPoint.position;
                    Physics.SyncTransforms();
                    if (ghost.GetPenetration(out float px, out float pz, out float py) && Mathf.Max(Mathf.Abs(px), Mathf.Max(Mathf.Abs(pz), Mathf.Abs(py))) > .01f) continue;
                    if (!property.DoBoundsContainPoint(ghost.BoundingCollider.bounds.center) || WallOpenings.Overlaps(DrawnBounds(ghost)) || OverlapsPlacedItem(ghost)) continue;
                    var position = surface.GetRelativePosition(ghost.transform.position);
                    var rotation = surface.GetRelativeRotation(ghost.transform.rotation);
                    item["ParentSurfaceGUID"] = surface.GUID.ToString();
                    item["RelativePosition"] = new JsonObject { ["x"] = position.x, ["y"] = position.y, ["z"] = position.z };
                    item["RelativeRotation"] = new JsonObject { ["x"] = rotation.x, ["y"] = rotation.y, ["z"] = rotation.z, ["w"] = rotation.w };
                    where = "on wall " + surface.name + " near its old spot, which is gone or open";
                    return true;
                }
            where = "its own wall is gone and no wall within " + SurfaceSearch.ToString(CultureInfo.InvariantCulture) + " m has room";
            return false;
        }
        finally { if (manager.isBuilding) manager.StopBuilding(); }
    }

    private static Vector3 Face(Surface.EFace face) => face switch
    {
        Surface.EFace.Front => Vector3.forward, Surface.EFace.Back => Vector3.back,
        Surface.EFace.Top => Vector3.up, Surface.EFace.Bottom => Vector3.down,
        Surface.EFace.Left => Vector3.left, Surface.EFace.Right => Vector3.right,
        _ => throw new ArgumentOutOfRangeException(nameof(face))
    };

    // What the item draws, which is wider than its bounding collider on hanging items such as clocks.
    private static Bounds DrawnBounds(BuildableItem ghost)
    {
        Bounds? drawn = null;
        foreach (var renderer in ghost.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled) continue;
            if (drawn is Bounds sum) { sum.Encapsulate(renderer.bounds); drawn = sum; }
            else drawn = renderer.bounds;
        }
        return drawn ?? ghost.BoundingCollider.bounds;
    }

    private static bool OverlapsPlacedItem(BuildableItem ghost)
    {
        var box = ghost.BoundingCollider;
        var extents = Vector3.Scale(box.size * .48f, box.transform.lossyScale);
        foreach (var hit in Physics.OverlapBox(box.transform.TransformPoint(box.center), extents, box.transform.rotation, ~0, QueryTriggerInteraction.Ignore))
        {
            var item = hit.GetComponentInParent<BuildableItem>();
            if (item != null && item.Pointer != ghost.Pointer && !item.isGhost && !item.IsDestroyed) return true;
        }
        return false;
    }

#if DEBUG
    internal static void DebugItems(SiteDefinition site, IReadOnlyList<string> guids)
    {
        // No argument or a build id: what blocks that build. GUIDs: those objects.
        bool byGuid = guids.Count > 0 && Guid.TryParse(guids[0], out _);
        string upgradeId = !byGuid && guids.Count > 0 ? guids[0] : Mod.Constructing(site) ?? site.UpgradeId;
        var items = byGuid
            ? guids.Select(g => (Guid: g, Item: Il2Cpp.GUIDManager.GetObject<BuildableItem>(new Il2CppSystem.Guid(g)))).ToList()
            : upgradeId == "all"
            ? EveryObject(site).Select(i => (Guid: i.GUID.ToString(), Item: i)).ToList()
            : Mod.BlockingItems(site, upgradeId).Select(i => (Guid: i.GUID.ToString(), Item: i)).ToList();
        foreach (var (guid, item) in items)
        {
            if (item == null || item.IsDestroyed) { Mod.Log("baseddiag crewitem " + guid + " absent."); continue; }
            string json = item.GetSaveData().GetJson(false);
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)))[..12];
            var at = item.transform.position;
            var grid = item.TryCast<GridItem>();
            string spot = grid != null ? "grid=" + grid.OwnerGrid?.name + " origin=" + grid._originCoordinate.x + "," + grid._originCoordinate.y + " rot=" + grid._rotation
                : "wall=" + item.TryCast<SurfaceItem>()?.ParentSurface?.name;
            Mod.Log(FormattableString.Invariant($"baseddiag crewitem {guid} present name='{item.GetManagementName()}' pos={at.x:0.00},{at.y:0.00},{at.z:0.00} {spot} sha={hash} bytes={json.Length}."));
        }
        Mod.Log("baseddiag crewitems listed: " + items.Count + ".");
    }

    private static List<BuildableItem> EveryObject(SiteDefinition site)
    {
        var property = PropertyOf(site) ?? throw new InvalidOperationException("the property " + site.Base.PropertyId + " is not in the scene");
        var list = new List<BuildableItem>();
        foreach (var item in property.BuildableItems) if (item != null) list.Add(item);
        return list;
    }

    // crewpickup <n> <guid...>: the player picks up the first n of these objects the game lets them, as by hand.
    internal static void DebugPickup(int count, IEnumerable<string> guids)
    {
        var picked = new List<string>();
        foreach (string guid in guids)
        {
            if (picked.Count >= count) break;
            var item = Il2Cpp.GUIDManager.GetObject<BuildableItem>(new Il2CppSystem.Guid(guid));
            if (item == null || item.IsDestroyed || !item.CanBePickedUp(out _)) continue;
            string id = item.ItemInstance.Definition.ID;
            try { item.PickupItem(); }
            catch (Exception error) { Mod.Warn("baseddiag: picking up " + id + " threw: " + error); }
            picked.Add(guid);
            Mod.Log("baseddiag: picked up " + id + " (" + guid + ").");
        }
        Mod.Log("baseddiag: crewpickup done " + picked.Count + " [" + string.Join(",", picked) + "]");
    }

    // Every object the scene holds for the property, also one the property's own list or the GUID register lost.
    internal static void DebugPlaced(SiteDefinition site)
    {
        var property = PropertyOf(site) ?? throw new InvalidOperationException("No property.");
        var spots = new Dictionary<string, int>(StringComparer.Ordinal);
        var guids = new HashSet<string>(StringComparer.Ordinal);
        int count = 0, sameGuid = 0, unregistered = 0;
        foreach (var item in UnityEngine.Object.FindObjectsOfType<BuildableItem>())
        {
            if (item == null || item.isGhost || item.IsDestroyed || item.ParentProperty?.Pointer != property.Pointer) continue;
            count++;
            if (!guids.Add(item.GUID.ToString())) sameGuid++;
            var registered = Il2Cpp.GUIDManager.GetObject<BuildableItem>(item.GUID);
            if (registered == null || registered.Pointer != item.Pointer) unregistered++;
            var at = item.transform.position;
            string spot = (item.ItemInstance?.Definition?.ID ?? item.name) + " at " + at.x.ToString("F2", CultureInfo.InvariantCulture) + ","
                + at.y.ToString("F2", CultureInfo.InvariantCulture) + "," + at.z.ToString("F2", CultureInfo.InvariantCulture);
            spots[spot] = spots.TryGetValue(spot, out int n) ? n + 1 : 1;
        }
        var doubled = spots.Where(s => s.Value > 1).Select(s => s.Value + "x " + s.Key).ToArray();
        Mod.Log("baseddiag placed: objects=" + count + " doubled=" + doubled.Length + " sameguid=" + sameGuid + " unregistered=" + unregistered
            + " listed=" + property.BuildableItems.Count + " [" + string.Join("; ", doubled) + "]");
    }

    // crewlock [itemId]: the game's build check on every tile of every grid the crew closed, once as a player meets it
    // and once as the crew does when it puts things back. A closed room refuses every spot to the player only.
    internal static void DebugLock(string itemId)
    {
        var definition = Il2CppScheduleOne.Registry.GetItem(itemId)?.TryCast<BuildableItemDefinition>() ?? throw new ArgumentException("No buildable item " + itemId);
        var manager = BuildManager.Instance ?? throw new InvalidOperationException("No BuildManager.");
        if (manager.isBuilding) throw new InvalidOperationException("Stop placing first.");
        var guids = Mod.Engine.MoveJobs().SelectMany(j => j.Grids).Distinct().ToList();
        if (guids.Count == 0) { Mod.Log("baseddiag crewlock: no closed grid."); return; }
        manager.StartBuilding(definition.GetDefaultInstance(1));
        try
        {
            var handler = manager.currentBuildHandler.GetComponent<BuildUpdate_Grid>();
            foreach (string guid in guids)
            {
                var grid = Il2Cpp.GUIDManager.GetObject<Grid>(new Il2CppSystem.Guid(guid));
                if (grid == null) { Mod.Log("baseddiag crewlock: grid " + guid + " not in the scene."); continue; }
                int player = 0, crew = 0, tiles = 0;
                foreach (var tile in grid.Tiles)
                {
                    if (tile == null) continue;
                    tiles++;
                    if (GridSpotValid(handler, grid, tile.x, tile.y, 0, out _)) player++;
                    Restoring = true;
                    try { if (GridSpotValid(handler, grid, tile.x, tile.y, 0, out _)) crew++; }
                    finally { Restoring = false; }
                }
                Mod.Log("baseddiag crewlock: grid " + grid.name + " (" + guid + ") tiles=" + tiles + " player-valid=" + player + " crew-valid=" + crew + ".");
            }
        }
        finally { if (manager.isBuilding) manager.StopBuilding(); }
        Mod.Log("baseddiag crewlock: done.");
    }
#endif

    // On every peer: the grids and walls of a room whose objects the crew holds. Null when the area is open.
    internal static string? LockedSite(string guid)
    {
        if (Restoring || Mod.Engine == null) return null;
        long revision = Mod.Engine.Revision;
        if (revision != _lockRevision)
        {
            _lockRevision = revision;
            Locked.Clear();
            LockedBy.Clear();
            foreach (var job in Mod.Engine.MoveJobs())
                foreach (string area in job.Grids.Concat(job.Surfaces))
                    if (Locked.Add(area)) LockedBy[area] = job.BaseId;
        }
        return Locked.Contains(guid) ? LockedBy[guid] : null;
    }

    internal static void TellLocked(string baseId)
    {
        if (Time.unscaledTime < _nextLockNotice) return;
        _nextLockNotice = Time.unscaledTime + LockNoticeInterval;
        var site = Mod.Sites.FirstOrDefault(s => s.Base.Id == baseId);
        Mod.Log("Placement refused in the room of " + baseId + ": the crew holds its objects until the build is done.");
        if (!Notices.Send(site != null ? Text.T(site.PropertyName) : "Based", Text.T("The crew works in this room until the build is done."), null, 5f, false))
            Mod.Warn("The notice about the closed room could not be shown.");
    }
}

// The room the crew works in takes no new objects until the build is done. S1API has no placement rule to hook into, so
// the game's own placement checks are patched.
[HarmonyPatch(typeof(BuildUpdate_Grid), nameof(BuildUpdate_Grid.CheckIntersections))]
internal static class CrewMoveGridLock
{
    private static void Postfix(BuildUpdate_Grid __instance)
    {
        try
        {
            if (!__instance._validPosition) return;
            var grid = __instance.closestIntersection?.tile?.OwnerGrid;
            if (grid == null) return;
            string? site = CrewMoves.LockedSite(grid.GUID.ToString());
            if (site == null) return;
            __instance._validPosition = false;
            CrewMoves.TellLocked(site);
        }
        catch (Exception error) { Mod.Error("The closed-room check on a floor placement failed; the placement stays as the game decided: " + error); }
    }
}

[HarmonyPatch(typeof(BuildUpdate_Surface), nameof(BuildUpdate_Surface.IsSurfaceValidForItem))]
internal static class CrewMoveSurfaceLock
{
    private static void Postfix(Surface surface, Vector3 hitPoint, ref bool __result)
    {
        try
        {
            if (!__result || surface == null) return;
            // The game's wall surface still spans a breakthrough; an item there would hang in the air.
            if (WallOpenings.Open(hitPoint)) { __result = false; return; }
            string? site = CrewMoves.LockedSite(surface.GUID.ToString());
            if (site == null) return;
            __result = false;
            CrewMoves.TellLocked(site);
        }
        catch (Exception error) { Mod.Error("The closed-room check on a wall placement failed; the placement stays as the game decided: " + error); }
    }
}
