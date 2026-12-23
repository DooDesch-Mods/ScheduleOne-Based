using System;
using Based.Runtime;
using Il2CppScheduleOne.Employees;

namespace Based;

/// <summary>
/// Lets other mods add staff chatter lines, facts, placeholders and idle activities. Based registers its own content
/// through the same calls. See docs/staff-chatter.md.
/// A mod that should also run without Based calls this only after MelonBase.FindMelon("Based", "DooDesch") returned
/// a mod, and from a method of its own, so the runtime never loads Based's types when Based is missing.
/// </summary>
public static class BasedApi
{
    /// <summary>Rises with every change of this API. 1: chatter packs, facts, placeholders, idle activities, events.
    /// 2: builds and project folders.</summary>
    public const int Version = 2;

    public static class Chatter
    {
        /// <summary>Adds the lines and translations of a JSON pack. Returns how many lines were taken; a line whose
        /// key is taken is rejected with a warning in the log.</summary>
        public static int RegisterPack(string json)
        {
            string owner = Caller();
            try
            {
                int taken = ChatterRegistry.RegisterPack(json, owner, "a pack from " + owner);
                Mod.Log("Chatter: " + owner + " added " + taken + " lines.");
                return taken;
            }
            catch (Exception error)
            {
                Mod.Warn("Chatter: the pack from " + owner + " was not read: " + error.Message);
                return 0;
            }
        }

        /// <summary>A fact lines can name in "when" and "not". Runs on the host.</summary>
        public static bool RegisterFact(string id, Func<bool> fact) =>
            fact != null && ChatterRegistry.RegisterFact(id, _ => fact(), Caller());

        /// <summary>A fact that looks at the speaking employee, its base or the watching player. Runs on the host.</summary>
        public static bool RegisterFact(string id, Func<ChatterContext, bool> fact) => ChatterRegistry.RegisterFact(id, fact, Caller());

        /// <summary>A placeholder {id} for line texts. A null or empty value skips the line. Runs on the host.</summary>
        public static bool RegisterPlaceholder(string id, Func<string?> value) =>
            value != null && ChatterRegistry.RegisterPlaceholder(id, _ => value(), Caller());

        /// <summary>A placeholder that looks at the context. Runs on the host.</summary>
        public static bool RegisterPlaceholder(string id, Func<ChatterContext, string?> value) => ChatterRegistry.RegisterPlaceholder(id, value, Caller());

        /// <summary>Raised on the host after an employee said a line: key, English text, employee.</summary>
        public static event Action<string, string, Employee>? OnLineSpoken
        {
            add => ChatterDirector.LineSpoken += value;
            remove => ChatterDirector.LineSpoken -= value;
        }

        /// <summary>Queues a trigger (see the doc's trigger table, or one of your own) at a base by property code.</summary>
        public static void Raise(string propertyCode, string trigger, float seconds = 600f) => ChatterDirector.Raise(propertyCode, trigger, seconds);
    }

    public static class Staff
    {
        /// <summary>Adds something waiting employees can do. Returns false when the id is taken or the values are invalid.</summary>
        public static bool RegisterIdleActivity(IdleActivity activity) => IdleActivities.Register(activity);

        /// <summary>Removes an idle activity by id.</summary>
        public static bool UnregisterIdleActivity(string id) => IdleActivities.Unregister(id);

        /// <summary>Raised on the host when an employee starts an idle activity: activity id, employee.</summary>
        public static event Action<string, Employee>? OnIdleActivityStarted
        {
            add => StaffIdleLife.ActivityStarted += value;
            remove => StaffIdleLife.ActivityStarted -= value;
        }
    }

    /// <summary>Reads the builds Based runs, for a mod whose world shows their progress. Valid on host and clients once a
    /// save is loaded.</summary>
    public static class Builds
    {
        /// <summary>True once the build is ordered and paid; it stays true when it is finished.</summary>
        public static bool IsOrdered(string upgradeId) => StageOf(upgradeId) >= Core.UpgradeStage.Constructing;

        /// <summary>True once the build is finished.</summary>
        public static bool IsComplete(string upgradeId) => StageOf(upgradeId) == Core.UpgradeStage.Complete;

        /// <summary>Nights of work done and nights the build takes, or (0, 0) for an unknown id.</summary>
        public static (int Done, int Total) Nights(string upgradeId)
        {
            var site = SiteOf(upgradeId);
            if (site == null) return (0, 0);
            int total = site.UpgradeOf(upgradeId).ConstructionCycles;
            if (IsComplete(upgradeId)) return (total, total);
            return (Math.Min(total, Mod.Engine.GetUpgrade(site.Base.Id, upgradeId).CompletedCycles), total);
        }

        /// <summary>True while this player carries the build's project folder or one hangs on a wall.</summary>
        public static bool HasFolder(string upgradeId) => SiteOf(upgradeId) is { } site && ProjectFolder.Present(site);

        /// <summary>Hands this player the project folder of a build whose folder is found in the world. Returns an empty
        /// string, or the translated reason why not.</summary>
        public static string GiveFolder(string upgradeId)
        {
            var site = SiteOf(upgradeId);
            if (site == null || !site.Found)
            {
                Mod.Warn("API: " + Caller() + " asked for the folder of " + upgradeId + ", which no found site has.");
                return "unknown-build";
            }
            return ProjectFolder.Give(site);
        }

        private static Core.UpgradeStage StageOf(string upgradeId) =>
            SiteOf(upgradeId) is { } site ? Mod.StageOf(site, upgradeId) : Core.UpgradeStage.RightsMissing;

        private static Content.SiteDefinition? SiteOf(string upgradeId)
        {
            if (!Mod.Initialized) return null;
            foreach (var site in Mod.Sites)
                foreach (string id in site.BuildIds)
                    if (id == upgradeId) return site;
            return null;
        }
    }

    // The calling mod's assembly name, for log lines and owner fields.
    private static string Caller()
    {
        var frames = new System.Diagnostics.StackTrace().GetFrames();
        foreach (var frame in frames ?? Array.Empty<System.Diagnostics.StackFrame>())
        {
            var assembly = frame.GetMethod()?.DeclaringType?.Assembly;
            if (assembly != null && assembly != typeof(BasedApi).Assembly) return assembly.GetName().Name ?? "another mod";
        }
        return "based";
    }
}
