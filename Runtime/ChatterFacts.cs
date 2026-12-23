using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.PlayerScripts;
using UnityEngine;

namespace Based.Runtime;

/// <summary>
/// The game facts and placeholders Based registers for the staff chatter, and the polls that turn game changes into
/// triggers (pay, rank up, new product, arrest, construction). Host only. Members that differ between game 0.4.7 and
/// 0.4.8 are read by name through reflection, so one DLL binds on both.
/// </summary>
internal static partial class ChatterFacts
{
    private const float PollEvery = 2f, StorageEvery = 30f;
    private static float _nextPoll;
    private static int _rank = -1, _tier = -1, _products = -1;
    private static readonly Dictionary<string, int> _arrestMinutes = new(StringComparer.Ordinal);
    private static readonly Dictionary<IntPtr, bool> _paid = new();
    private static readonly Dictionary<string, int> _cycles = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, double> _builtAt = new(StringComparer.Ordinal);
    private static double _newProductAt = double.NaN, _arrestedAt = double.NaN;
    private static readonly Dictionary<string, StorageSummary> _storage = new(StringComparer.Ordinal);

    private sealed class StorageSummary
    {
        internal float At;
        internal string? Product;
        internal int DrugType = -1;
        internal int Quality = -1;
        internal int Stations;
    }

    internal static void Reset()
    {
        _nextPoll = 0f;
        _rank = _tier = _products = -1;
        _arrestMinutes.Clear();
        _paid.Clear();
        _cycles.Clear();
        _builtAt.Clear();
        _storage.Clear();
        _newProductAt = _arrestedAt = double.NaN;
        ResetWorld();
    }

    internal static void Register()
    {
        void F(string id, Func<ChatterContext, bool> fact) => ChatterRegistry.RegisterFact(id, fact, "based");
        void P(string id, Func<ChatterContext, string?> value) => ChatterRegistry.RegisterPlaceholder(id, value, "based");

        // Money: the watcher's cash is only known for the host's own player; others count as unknown (false).
        F("cash.broke", c => Cash(c) is float v && v < 100f);
        F("cash.low", c => Cash(c) is float v && v < 1000f);
        F("cash.high", c => Cash(c) is float v && v > 10000f);
        F("cash.rich", c => Cash(c) is float v && v > 100000f);
        F("bank.high", _ => Online() > 50000f);
        F("lifetime.huge", _ => Money()?.LifetimeEarnings > 1000000f);

        F("rank.low", _ => RankIndex() is int r && r >= 0 && r <= 3);
        F("rank.mid", _ => RankIndex() is int r && r >= 4 && r <= 7);
        F("rank.high", _ => RankIndex() is int r && r >= 8);

        F("police.pursuit", _ => AnyPlayer(p => PursuitLevel(p) > 0));
        F("police.recentarrest", _ => AnyPlayer(p => p.CrimeData != null && p.CrimeData.MinsSinceLastArrested < 1440));
        F("curfew", _ => NetworkSingleton<Il2CppScheduleOne.Law.CurfewManager>.Instance?.IsCurrentlyActive == true);

        F("cartel.hostile", _ => CartelStatus() == 2);
        F("cartel.truce", _ => CartelStatus() == 1);
        F("cartel.defeated", _ => CartelStatus() == 3);

        F("customers.few", _ => Il2CppScheduleOne.Economy.Customer.UnlockedCustomers?.Count < 10);
        F("customers.many", _ => Il2CppScheduleOne.Economy.Customer.UnlockedCustomers?.Count > 40);
        F("dealers.none", _ => RecruitedDealers() == 0);
        F("dealers.some", _ => RecruitedDealers() > 0);

        F("product.weed", c => Storage(c).DrugType == 0);
        F("product.meth", c => Storage(c).DrugType == 1);
        F("product.cocaine", c => Storage(c).DrugType == 2);
        F("product.shrooms", c => Storage(c).DrugType == 4);
        F("product.none", c => Storage(c).Product == null);
        F("quality.high", c => Storage(c).Quality >= 3);
        F("quality.low", c => Storage(c).Quality is >= 0 and <= 1);
        F("mix.new", _ => !double.IsNaN(_newProductAt) && GameMinutes() - _newProductAt < 1440);

        F("base.motel", c => c.PropertyCode == "motelroom");
        F("base.sweatshop", c => c.PropertyCode == "sweatshop");
        F("base.bungalow", c => c.PropertyCode == "bungalow");
        F("base.barn", c => c.PropertyCode == "barn");
        F("base.docks", c => c.PropertyCode == "dockswarehouse");
        F("base.storage", c => c.PropertyCode == "storageunit");
        F("base.other", c => !KnownBases.Contains(c.PropertyCode));
        F("base.built", c => _builtAt.TryGetValue(c.PropertyCode, out var at) && GameMinutes() - at < 2880);
        F("base.crowded", c => StaffAt(c) >= 6);
        F("base.alone", c => StaffAt(c) == 1);
        F("base.stations.many", c => Storage(c).Stations >= 10);

        F("role.botanist", c => (int)c.Speaker.EmployeeType == 0);
        F("role.packager", c => (int)c.Speaker.EmployeeType == 1);
        F("role.handler", c => (int)c.Speaker.EmployeeType == 1);
        F("role.chemist", c => (int)c.Speaker.EmployeeType == 2);
        F("role.cleaner", c => (int)c.Speaker.EmployeeType == 3);
        F("paid", c => c.Speaker.PaidForToday);
        F("unpaid", c => !c.Speaker.PaidForToday);
        F("work.issue", c => !c.Speaker.PaidForToday || c.Speaker.TicksSinceLastWork >= 5 && WorkIssueCount(c.Speaker) > 0);
        F("waiting", c => c.Speaker.WaitOutside != null && c.Speaker.WaitOutside.Active);
        F("working", c => c.Speaker.WaitOutside == null || !c.Speaker.WaitOutside.Active);

        F("time.morning", _ => Hour() is >= 6 and < 11);
        F("time.day", _ => Hour() is >= 11 and < 18);
        F("time.evening", _ => Hour() is >= 18 and < 22);
        F("time.night", _ => Hour() is >= 22 or < 6);
        F("day.weekend", _ => Day() is 5 or 6);
        F("day.monday", _ => Day() == 0);
        F("day.friday", _ => Day() == 4);
        F("rain", Raining);

        foreach (var region in Regions)
        {
            string name = region;
            F("region." + name.ToLowerInvariant(), c => string.Equals(RegionOf(c), name, StringComparison.Ordinal));
        }

        F("player.weapon", c => HeldKind(c) == "weapon");
        F("player.product", c => HeldKind(c) == "product");
        F("player.item", c => HeldKind(c) is "item" or "weapon" or "product");
        F("player.empty", c => HeldKind(c) == "empty");
        F("player.vehicle", c => c.Watcher != null && InVehicle(c.Watcher));
        F("boss.starer", c => Persistence.ChatterSave.StarerBases.Contains(c.PropertyCode));
        F("watchers.two", c => ChatterDirector.WatchersAt(c.PropertyCode) >= 2);

        P("name", c => c.Speaker.FirstName);
        P("colleague", c => c.Cache.TryGetValue("colleague", out var name) ? name as string : Colleague(c));
        P("boss", c => c.Watcher?.PlayerName ?? Player.Local?.PlayerName);
        P("base", c => Il2CppScheduleOne.Property.Property.OwnedProperties?.ToArray().FirstOrDefault(p => p != null && p.PropertyCode == c.PropertyCode)?.PropertyName);
        P("otherbase", OtherBase);
        P("region", RegionOf);
        P("product", c => Storage(c).Product);
        P("wage", c => "$" + Math.Round(c.Speaker.DailyWage).ToString("0", CultureInfo.InvariantCulture));
        P("cash", c => Cash(c) is float v ? Short(v) : null);
        P("rank", _ => RankName());
        P("item", HeldName);
    }

    private static readonly HashSet<string> KnownBases = new(StringComparer.Ordinal) { "motelroom", "sweatshop", "bungalow", "barn", "dockswarehouse", "storageunit" };
    private static readonly string[] Regions = { "Northtown", "Westville", "Downtown", "Docks", "Suburbia", "Uptown" };

    // ---------------------------------------------------------------------------------------------- polls --

    /// <summary>Turns game changes into chatter triggers. Polling instead of the game's events: several of those
    /// changed or vanished in 0.4.8 (onNewProductCreated, onRankUp as event, EPursuitLevel moved).</summary>
    internal static void Poll(float now)
    {
        if (now < _nextPoll) return;
        _nextPoll = now + PollEvery;
        double minutes = GameMinutes();

        var level = NetworkSingleton<Il2CppScheduleOne.Levelling.LevelManager>.Instance;
        if (level != null)
        {
            int rank = (int)level.Rank, tier = level.Tier;
            if (_rank >= 0 && (rank > _rank || rank == _rank && tier > _tier))
            {
                Mod.Log("Chatter: rank up to " + level.Rank + " " + tier + ".");
                ChatterDirector.RaiseEverywhere("rankup", 1440f);
            }
            _rank = rank;
            _tier = tier;
        }

        int products = Il2CppScheduleOne.Product.ProductManager.DiscoveredProducts?.Count ?? -1;
        if (_products >= 0 && products > _products)
        {
            _newProductAt = minutes;
            Mod.Log("Chatter: a new product was discovered (" + products + " now).");
            ChatterDirector.RaiseEverywhere("newmix", 1440f);
        }
        if (products >= 0) _products = products;

        var players = Player.PlayerList;
        for (int i = 0; players != null && i < players.Count; i++)
        {
            var player = players[i];
            var crime = player?.CrimeData;
            if (player == null || crime == null) continue;
            string id = player.PlayerCode ?? player.PlayerName ?? i.ToString(CultureInfo.InvariantCulture);
            int mins = crime.MinsSinceLastArrested;
            if (_arrestMinutes.TryGetValue(id, out int before) && mins < before && mins < 60)
            {
                _arrestedAt = minutes;
                Mod.Log("Chatter: " + player.PlayerName + " was arrested.");
                ChatterDirector.RaiseEverywhere("arrested", 1440f);
            }
            _arrestMinutes[id] = mins;
        }

        var manager = NetworkSingleton<EmployeeManager>.Instance;
        if (manager?.AllEmployees != null)
            foreach (var employee in manager.AllEmployees)
            {
                if (employee == null || employee.AssignedProperty == null) continue;
                bool paid = employee.PaidForToday;
                if (_paid.TryGetValue(employee.Pointer, out bool was) && paid && !was)
                {
                    Mod.Log("Chatter: " + employee.FirstName + " was paid at " + employee.AssignedProperty.PropertyCode + ".");
                    ChatterDirector.Raise(employee.AssignedProperty.PropertyCode, "pay");
                }
                _paid[employee.Pointer] = paid;
            }

        foreach (var site in Mod.Sites)
        {
            int cycles = 0;
            foreach (var upgrade in site.Base.Upgrades)
            {
                var state = Mod.Engine.GetUpgrade(site.Base.Id, upgrade.Id);
                if (state != null) cycles += state.CompletedCycles;
            }
            string code = site.Base.PropertyId;
            if (_cycles.TryGetValue(site.Base.Id, out int had) && cycles > had)
            {
                _builtAt[code] = minutes;
                Mod.Log("Chatter: construction moved on at " + code + ".");
                ChatterDirector.Raise(code, "build");
            }
            _cycles[site.Base.Id] = cycles;
        }
        PollWorld(now);
    }

    // ------------------------------------------------------------------------------------------- readers --

    private static Il2CppScheduleOne.Money.MoneyManager? Money() => NetworkSingleton<Il2CppScheduleOne.Money.MoneyManager>.Instance;

    // Cash of the host's own player; a client's cash is not known on the host.
    private static float? Cash(ChatterContext context)
    {
        var watcher = context.Watcher ?? Player.Local;
        if (watcher == null || Player.Local == null || watcher.Pointer != Player.Local.Pointer) return null;
        return Money()?.cashBalance;
    }

    // onlineBalance is a field in 0.4.7 and a property in 0.4.8; the interop names both the same.
    private static float Online()
    {
        var money = Money();
        if (money == null) return 0f;
        var member = (MemberInfo?)money.GetType().GetProperty("onlineBalance") ?? money.GetType().GetField("onlineBalance");
        object? value = member is PropertyInfo p ? p.GetValue(money) : member is FieldInfo f ? f.GetValue(money) : null;
        return value == null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture);
    }

    private static int? RankIndex()
    {
        var level = NetworkSingleton<Il2CppScheduleOne.Levelling.LevelManager>.Instance;
        return level == null ? null : (int)level.Rank;
    }

    private static string? RankName()
    {
        var level = NetworkSingleton<Il2CppScheduleOne.Levelling.LevelManager>.Instance;
        return level == null ? null : level.Rank.ToString().Replace('_', ' ');
    }

    // EPursuitLevel is nested in PlayerCrimeData in 0.4.7 and top-level in 0.4.8, so the value is read by name.
    private static int PursuitLevel(Player player)
    {
        var crime = player.CrimeData;
        if (crime == null) return 0;
        var value = crime.GetType().GetProperty("CurrentPursuitLevel")?.GetValue(crime);
        return value == null ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static bool AnyPlayer(Func<Player, bool> test)
    {
        var players = Player.PlayerList;
        for (int i = 0; players != null && i < players.Count; i++)
            if (players[i] != null && test(players[i])) return true;
        return false;
    }

    private static int CartelStatus()
    {
        var cartel = NetworkSingleton<Il2CppScheduleOne.Cartel.Cartel>.Instance;
        return cartel == null ? -1 : (int)cartel.Status;
    }

    private static int RecruitedDealers()
    {
        var dealers = Il2CppScheduleOne.Economy.Dealer.AllPlayerDealers;
        int count = 0;
        for (int i = 0; dealers != null && i < dealers.Count; i++)
            if (dealers[i] != null && dealers[i].IsRecruited) count++;
        return count;
    }

    // The list's element type changed in 0.4.8 (NoWorkReason with strings, then enums), so only its count is read.
    private static int WorkIssueCount(Employee employee)
    {
        var list = employee.GetType().GetProperty("WorkIssues")?.GetValue(employee);
        var count = list?.GetType().GetProperty("Count")?.GetValue(list);
        return count == null ? 0 : Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static int Hour()
    {
        var time = NetworkSingleton<Il2CppScheduleOne.GameTime.TimeManager>.Instance;
        return time == null ? 12 : time.CurrentTime / 100;
    }

    private static int Day()
    {
        var time = NetworkSingleton<Il2CppScheduleOne.GameTime.TimeManager>.Instance;
        return time == null ? -1 : (int)time.CurrentDay;
    }

    /// <summary>Game time in minutes since the save started.</summary>
    internal static double GameMinutes()
    {
        var time = NetworkSingleton<Il2CppScheduleOne.GameTime.TimeManager>.Instance;
        if (time == null) return 0;
        int now = time.CurrentTime;
        return time.ElapsedDays * 1440.0 + now / 100 * 60 + now % 100;
    }

    private static int StaffAt(ChatterContext context)
    {
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        int count = 0;
        if (manager?.AllEmployees != null)
            foreach (var employee in manager.AllEmployees)
                if (employee != null && !employee.Fired && employee.AssignedProperty != null && employee.AssignedProperty.PropertyCode == context.PropertyCode) count++;
        return count;
    }

    private static string? Colleague(ChatterContext context)
    {
        var manager = NetworkSingleton<EmployeeManager>.Instance;
        if (manager?.AllEmployees == null) return null;
        Employee? best = null;
        float distance = 15f;
        var at = context.Speaker.transform.position;
        foreach (var employee in manager.AllEmployees)
        {
            if (employee == null || employee.Pointer == context.Speaker.Pointer || employee.Fired || employee.AssignedProperty == null
                || employee.AssignedProperty.PropertyCode != context.PropertyCode) continue;
            float d = Vector3.Distance(employee.transform.position, at);
            if (d < distance) { distance = d; best = employee; }
        }
        return best?.FirstName;
    }

    private static string? OtherBase(ChatterContext context)
    {
        var owned = Il2CppScheduleOne.Property.Property.OwnedProperties;
        var names = new List<string>();
        for (int i = 0; owned != null && i < owned.Count; i++)
        {
            var property = owned[i];
            if (property != null && property.PropertyCode != context.PropertyCode && !string.IsNullOrEmpty(property.PropertyName)) names.Add(property.PropertyName);
        }
        return names.Count == 0 ? null : names[UnityEngine.Random.Range(0, names.Count)];
    }

    private static string Short(float value) =>
        value >= 1000000f ? "$" + (value / 1000000f).ToString("0.#", CultureInfo.InvariantCulture) + "M"
        : value >= 1000f ? "$" + (value / 1000f).ToString("0", CultureInfo.InvariantCulture) + "k"
        : "$" + Math.Round(value).ToString("0", CultureInfo.InvariantCulture);

    // The product the base stores most, its type and quality, and how many stations stand there. Scanning every slot
    // costs, so each base is read at most every 30 s.
    private static StorageSummary Storage(ChatterContext context)
    {
        float now = Time.time;
        if (_storage.TryGetValue(context.PropertyCode, out var cached) && now - cached.At < StorageEvery) return cached;
        var summary = new StorageSummary { At = now };
        _storage[context.PropertyCode] = summary;
        var property = Il2CppScheduleOne.Property.Property.OwnedProperties?.ToArray().FirstOrDefault(p => p != null && p.PropertyCode == context.PropertyCode);
        if (property?.BuildableItems == null) return summary;
        var totals = new Dictionary<string, (int Quantity, string Name, int Type, int Quality)>(StringComparer.Ordinal);
        foreach (var buildable in property.BuildableItems)
        {
            if (buildable == null) continue;
            if (IsStation(buildable)) summary.Stations++;
            var storage = buildable.TryCast<Il2CppScheduleOne.ObjectScripts.PlaceableStorageEntity>()?.StorageEntity;
            if (storage?.ItemSlots == null) continue;
            foreach (var slot in storage.ItemSlots)
            {
                var product = slot?.ItemInstance?.TryCast<Il2CppScheduleOne.Product.ProductItemInstance>();
                if (product == null) continue;
                var definition = product.Definition?.TryCast<Il2CppScheduleOne.Product.ProductDefinition>();
                if (definition == null) continue;
                string id = product.ID;
                totals.TryGetValue(id, out var entry);
                totals[id] = (entry.Quantity + slot!.Quantity, definition.Name, (int)definition.DrugType, (int)product.Quality);
            }
        }
        if (totals.Count > 0)
        {
            var top = totals.Values.OrderByDescending(t => t.Quantity).First();
            summary.Product = top.Name;
            summary.DrugType = top.Type;
            summary.Quality = top.Quality;
        }
        return summary;
    }

    private static bool IsStation(Il2CppScheduleOne.EntityFramework.BuildableItem buildable) =>
        buildable.TryCast<Il2CppScheduleOne.ObjectScripts.PackagingStation>() != null
        || buildable.TryCast<Il2CppScheduleOne.ObjectScripts.MixingStation>() != null
        || buildable.TryCast<Il2CppScheduleOne.ObjectScripts.ChemistryStation>() != null
        || buildable.TryCast<Il2CppScheduleOne.ObjectScripts.Pot>() != null
        || buildable.TryCast<Il2CppScheduleOne.ObjectScripts.DryingRack>() != null
        || buildable.TryCast<Il2CppScheduleOne.ObjectScripts.LabOven>() != null
        || buildable.TryCast<Il2CppScheduleOne.ObjectScripts.Cauldron>() != null
        || buildable.TryCast<Il2CppScheduleOne.ObjectScripts.BrickPress>() != null;

#if DEBUG
    internal static string Describe(ChatterContext context)
    {
        var on = new List<string>();
        foreach (var id in FactIds()) if (ChatterRegistry.Fact(id, context)) on.Add(id);
        var values = new List<string>();
        foreach (var id in new[] { "name", "colleague", "boss", "base", "otherbase", "region", "product", "wage", "cash", "rank", "item" })
            values.Add(id + "=" + (ChatterRegistry.Value(id, context) ?? "-"));
        return "facts " + string.Join(",", on) + "; " + string.Join(", ", values);
    }

    private static IEnumerable<string> FactIds() => new[]
    {
        "cash.broke", "cash.low", "cash.high", "cash.rich", "bank.high", "lifetime.huge", "rank.low", "rank.mid", "rank.high",
        "police.pursuit", "police.recentarrest", "curfew", "cartel.hostile", "cartel.truce", "cartel.defeated",
        "customers.few", "customers.many", "dealers.none", "dealers.some", "product.weed", "product.meth", "product.cocaine",
        "product.shrooms", "product.none", "quality.high", "quality.low", "mix.new", "base.motel", "base.sweatshop",
        "base.bungalow", "base.barn", "base.docks", "base.storage", "base.other", "base.built", "base.crowded", "base.alone",
        "base.stations.many", "role.botanist", "role.chemist", "role.packager", "role.cleaner", "role.handler", "paid",
        "unpaid", "work.issue", "waiting", "working", "time.morning", "time.day", "time.evening", "time.night",
        "day.weekend", "day.monday", "day.friday", "rain", "region.northtown", "region.westville", "region.downtown",
        "region.docks", "region.suburbia", "region.uptown", "player.weapon", "player.product", "player.item",
        "player.empty", "player.vehicle", "boss.starer", "watchers.two",
    };
#endif
}
