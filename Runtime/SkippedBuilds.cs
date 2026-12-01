using System.Runtime.CompilerServices;
using Based.Content;
using Based.Core;
using Based.UI;
using MapExpansions;
using UnityEngine;

namespace Based.Runtime;

// A finished build whose world MapExpansions could only partly build, such as a loading dock whose slot another mod
// already uses. The rest of the build stands and saving stays on; the player hears about the missing part once and the
// plan offers to undo the build for its price.
internal static class SkippedBuilds
{
    internal sealed record Part(string Kind, string PartId, string Reason, string Holder);

    private static bool? _available;
    private static float _nextCheck;
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);
    private static readonly HashSet<string> ReadErrors = new(StringComparer.Ordinal);

    // MapExpansions reports skipped parts from API 0.9.0 on. Only Read names the new member, so a method compiled against
    // it never runs on an older MapExpansions.
    internal static bool Available => _available ??= Detect();

    private static bool Detect()
    {
        bool found = typeof(MapExpansionsApi).GetMethod("GetSkippedParts", new[] { typeof(string) }) != null;
        Mod.Log(found ? "MapExpansions reports parts it had to leave out; a build without them can be undone."
                      : "This MapExpansions does not report parts it left out; a build missing a part is not offered for undo.");
        return found;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Part[] Read(string expansionId) =>
        MapExpansionsApi.GetSkippedParts(expansionId).Select(p => new Part(p.Kind, p.PartId, p.Reason, p.Holder)).ToArray();

    // Whether MapExpansions left one part of an expansion out. False on a MapExpansions that does not report skipped parts.
    internal static bool Skipped(string expansionId, string kind, string partId)
    {
        if (!Available) return false;
        try { return Read(expansionId).Any(p => p.Kind == kind && p.PartId == partId); }
        catch (Exception error)
        {
            if (ReadErrors.Add(expansionId + ":" + error.Message))
                Mod.Warn("Skipped parts of " + expansionId + " could not be read: " + error);
            return false;
        }
    }

    // The parts a finished upgrade stands without, read from every world state it sets.
    internal static IReadOnlyList<Part> Of(SiteDefinition site, string upgradeId)
    {
        if (!Available || Mod.StageOf(site, upgradeId) != UpgradeStage.Complete) return Array.Empty<Part>();
        var parts = new List<Part>();
        foreach (var effect in site.UpgradeOf(upgradeId).Effects.Where(e => e.Kind == UpgradeEffectKinds.WorldState))
        {
            try { parts.AddRange(Read(effect.TargetId)); }
            catch (Exception error)
            {
                if (ReadErrors.Add(effect.TargetId + ":" + error.Message))
                    Mod.Warn("Skipped parts of " + effect.TargetId + " could not be read; the build is not offered for undo: " + error);
            }
        }
        return parts;
    }

    // The sentence for the player, in English for the log or translated for the screen.
    internal static string Sentence(SiteDefinition site, string upgradeId, Part part, bool translate)
    {
        // A dock is named by its property ("Sweatshop stands without its loading dock"); the build's own list name
        // already says "Loading dock".
        string name = part.Kind == "dock" && site.PropertyName.Length > 0 ? site.PropertyName
            : site.FollowUp(upgradeId)?.ListName ?? site.Title;
        string holder = part.Holder.Length > 0 ? part.Holder : "another mod";
        if (!translate)
            return part.Kind == "dock" ? string.Format("{0} stands without its loading dock: {1} uses that dock slot.", name, holder)
                : string.Format("{0} stands without one of its parts.", name);
        string shownHolder = part.Holder.Length > 0 ? part.Holder : Text.T("another mod");
        return part.Kind == "dock" ? Text.T("{0} stands without its loading dock: {1} uses that dock slot.", Text.T(name), shownHolder)
            : Text.T("{0} stands without one of its parts.", Text.T(name));
    }

    // Once a second, so a part MapExpansions leaves out after a deferred placement is reported too.
    internal static void Tick()
    {
        if (Time.unscaledTime < _nextCheck) return;
        _nextCheck = Time.unscaledTime + 1f;
        if (!Available) return;
        foreach (var site in Mod.Sites)
        foreach (var upgrade in site.Base.Upgrades)
        foreach (var part in Of(site, upgrade.Id))
        {
            if (!Reported.Add(site.Base.Id + "/" + upgrade.Id + "/" + part.Kind + "/" + part.PartId + "/" + part.Reason)) continue;
            Mod.Warn(Sentence(site, upgrade.Id, part, translate: false) + " Saving stays on; the build plan can undo it for its price. " + part.Reason);
            try
            {
                if (Notices.Send("Based", Sentence(site, upgrade.Id, part, translate: true), null, 12f, true))
                    Mod.Log("Missing part notice shown for " + site.Base.Id + "/" + upgrade.Id + "/" + part.PartId + ".");
                else Mod.Warn("Missing part notice for " + site.Base.Id + "/" + upgrade.Id + " could not be shown; the log line above names it.");
            }
            catch (Exception error) { Mod.Warn("Missing part notice could not be shown: " + error.Message); }
        }
    }

    // After an undo the same part may be missing again on the next build, and then the player hears about it again.
    internal static void Forget(SiteDefinition site, string upgradeId) =>
        Reported.RemoveWhere(k => k.StartsWith(site.Base.Id + "/" + upgradeId + "/", StringComparison.Ordinal));

    internal static void Reset()
    {
        Reported.Clear();
        ReadErrors.Clear();
        _nextCheck = 0f;
    }
}
