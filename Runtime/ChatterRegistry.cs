using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Il2CppScheduleOne.Employees;
using Il2CppScheduleOne.PlayerScripts;
using MelonLoader.Utils;
using Newtonsoft.Json.Linq;

namespace Based.Runtime;

/// <summary>What a fact or placeholder of the staff chatter sees: the employee that would speak, its base and the
/// player who watches it. Built on the host.</summary>
public sealed class ChatterContext
{
    internal ChatterContext(Employee speaker, string propertyCode, Player? watcher, string trigger)
    {
        Speaker = speaker;
        PropertyCode = propertyCode;
        Watcher = watcher;
        Trigger = trigger;
    }

    /// <summary>The employee that would say the line.</summary>
    public Employee Speaker { get; }

    /// <summary>Property code of the employee's base, e.g. "sweatshop".</summary>
    public string PropertyCode { get; }

    /// <summary>The player who watches the speaker; null for a reply nobody looks at directly.</summary>
    public Player? Watcher { get; }

    /// <summary>The trigger that picks the line ("look", "pay", ...).</summary>
    public string Trigger { get; }

    // Values computed once per context, shared by facts and placeholders that need the same lookup.
    internal readonly Dictionary<string, object?> Cache = new(StringComparer.Ordinal);
}

internal sealed class ChatterLine
{
    internal string Key = "";
    internal string Owner = "";
    internal HashSet<string> On = new(StringComparer.Ordinal);
    internal string[] When = Array.Empty<string>();
    internal string[] Not = Array.Empty<string>();
    internal string? Mood;
    internal string[] Replies = Array.Empty<string>();
    internal bool IsReply;
    internal readonly Dictionary<string, string> Text = new(StringComparer.Ordinal);
    internal string[] Placeholders = Array.Empty<string>();
}

/// <summary>
/// Lines, facts and placeholders of the staff chatter. Based's own packs are embedded resources
/// (Chatter/en/*.json, translations in Chatter/&lt;lang&gt;/*.json); more come from UserData/Based/Chatter/*.json and from
/// other mods through BasedApi. Based uses the same calls for its own content.
/// </summary>
internal static class ChatterRegistry
{
    internal static readonly string[] DefaultTriggers = { "look", "linger", "pair" };
    private static readonly Regex Placeholder = new(@"\{([a-z]+)\}", RegexOptions.Compiled);

    private static readonly Dictionary<string, ChatterLine> _lines = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Func<ChatterContext, bool>> _facts = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Func<ChatterContext, string?>> _placeholders = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _brokenFacts = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _brokenPlaceholders = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _unknownReported = new(StringComparer.Ordinal);
    // Translations that arrived before their English line, applied when it comes.
    private static readonly Dictionary<string, Dictionary<string, string>> _early = new(StringComparer.Ordinal);

    internal static IReadOnlyDictionary<string, ChatterLine> Lines => _lines;
    internal static int FactCount => _facts.Count;
    internal static int PlaceholderCount => _placeholders.Count;

    internal static void LoadBuiltIn()
    {
        var assembly = typeof(ChatterRegistry).Assembly;
        // Default manifest names turn folders into dots: Based.Chatter.en.money.json, Based.Chatter.de.money.json.
        var names = assembly.GetManifestResourceNames().Where(n => n.StartsWith("Based.Chatter.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)).ToList();
        int lines = 0, translated = 0;
        foreach (var name in names.OrderBy(n => n.StartsWith("Based.Chatter.en.", StringComparison.Ordinal) ? 0 : 1))
        {
            string lang = name.Substring("Based.Chatter.".Length).Split('.')[0];
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream == null) { Mod.Warn("Chatter pack " + name + " could not be opened."); continue; }
            using var reader = new StreamReader(stream);
            string json = reader.ReadToEnd();
            if (lang == "en") lines += RegisterPack(json, "based", name);
            else translated += RegisterTranslation(lang, JObject.Parse(json), name);
        }
        Mod.Log("Chatter: " + lines + " built-in lines and " + translated + " translations loaded from " + names.Count + " packs.");
    }

    internal static void LoadUserData()
    {
        string folder = Path.Combine(MelonEnvironment.UserDataDirectory, "Based", "Chatter");
        if (!Directory.Exists(folder))
        {
            Mod.Log("Chatter: no player packs (" + folder + " does not exist).");
            return;
        }
        foreach (var path in Directory.GetFiles(folder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try { Mod.Log("Chatter: player pack " + Path.GetFileName(path) + " added " + RegisterPack(File.ReadAllText(path), "userdata", path) + " lines."); }
            catch (Exception error) { Mod.Warn("Chatter: player pack " + Path.GetFileName(path) + " not loaded: " + error.Message); }
        }
    }

    /// <summary>Adds the lines and translations of one pack; returns how many lines were taken.</summary>
    internal static int RegisterPack(string json, string owner, string source)
    {
        var pack = JObject.Parse(json);
        int taken = 0;
        foreach (var item in pack["lines"] as JArray ?? new JArray())
        {
            if (item is not JObject entry) continue;
            string key = (string?)entry["key"] ?? "";
            if (key.Length == 0) { Mod.Warn("Chatter: a line without key in " + source + " was skipped."); continue; }
            if (_lines.ContainsKey(key)) { Mod.Warn("Chatter: line " + key + " from " + source + " rejected: the key is taken by " + _lines[key].Owner + "."); continue; }
            var line = new ChatterLine
            {
                Key = key,
                Owner = owner,
                On = new HashSet<string>(Strings(entry["on"]), StringComparer.Ordinal),
                When = Strings(entry["when"]),
                Not = Strings(entry["not"]),
                Mood = (string?)entry["mood"],
                Replies = Strings(entry["replies"]),
                IsReply = (bool?)entry["reply"] ?? false,
            };
            if (line.On.Count == 0) line.On.UnionWith(DefaultTriggers);
            if (entry["text"] is JObject texts)
                foreach (var pair in texts) line.Text[pair.Key] = (string?)pair.Value ?? "";
            else line.Text["en"] = (string?)entry["text"] ?? "";
            if (string.IsNullOrWhiteSpace(line.Text.TryGetValue("en", out var en) ? en : null))
            {
                Mod.Warn("Chatter: line " + key + " from " + source + " rejected: it has no English text.");
                continue;
            }
            line.Placeholders = Placeholder.Matches(line.Text["en"]).Select(m => m.Groups[1].Value).Distinct().ToArray();
            if (_early.TryGetValue(key, out var waiting))
            {
                foreach (var pair in waiting) line.Text.TryAdd(pair.Key, pair.Value);
                _early.Remove(key);
            }
            _lines[key] = line;
            taken++;
        }
        if (pack["translations"] is JObject translations)
            foreach (var pair in translations)
                if (pair.Value is JObject table) RegisterTranslation(pair.Key, table, source);
        return taken;
    }

    private static int RegisterTranslation(string lang, JObject table, string source)
    {
        int count = 0;
        foreach (var pair in table)
        {
            string text = (string?)pair.Value ?? "";
            if (text.Length == 0) continue;
            if (_lines.TryGetValue(pair.Key, out var line)) line.Text[lang] = text;
            else
            {
                if (!_early.TryGetValue(pair.Key, out var waiting)) _early[pair.Key] = waiting = new Dictionary<string, string>(StringComparer.Ordinal);
                waiting[lang] = text;
            }
            count++;
        }
        return count;
    }

    private static string[] Strings(JToken? token) =>
        token is JArray array ? array.Select(t => (string?)t ?? "").Where(s => s.Length > 0).ToArray()
        : token != null && token.Type == JTokenType.String ? new[] { (string)token! } : Array.Empty<string>();

    internal static bool RegisterFact(string id, Func<ChatterContext, bool> fact, string owner)
    {
        if (string.IsNullOrWhiteSpace(id) || fact == null) { Mod.Warn("Chatter: a fact without id or function from " + owner + " was rejected."); return false; }
        if (_facts.ContainsKey(id)) { Mod.Warn("Chatter: fact " + id + " from " + owner + " rejected: the id is taken."); return false; }
        _facts[id] = fact;
        return true;
    }

    internal static bool RegisterPlaceholder(string id, Func<ChatterContext, string?> value, string owner)
    {
        if (string.IsNullOrWhiteSpace(id) || value == null) { Mod.Warn("Chatter: a placeholder without id or function from " + owner + " was rejected."); return false; }
        if (_placeholders.ContainsKey(id)) { Mod.Warn("Chatter: placeholder " + id + " from " + owner + " rejected: the id is taken."); return false; }
        _placeholders[id] = value;
        return true;
    }

    // An unknown fact counts as false, so a line of a mod that is not loaded is never said.
    internal static bool Fact(string id, ChatterContext context)
    {
        if (!_facts.TryGetValue(id, out var fact))
        {
            if (_unknownReported.Add(id)) Mod.Log("Chatter: fact " + id + " is not registered; lines that need it stay silent.");
            return false;
        }
        if (_brokenFacts.Contains(id)) return false;
        try { return fact(context); }
        catch (Exception error)
        {
            _brokenFacts.Add(id);
            Mod.Warn("Chatter: fact " + id + " is off for this session: " + error.Message);
            return false;
        }
    }

    internal static string? Value(string id, ChatterContext context)
    {
        if (!_placeholders.TryGetValue(id, out var value) || _brokenPlaceholders.Contains(id)) return null;
        try { return value(context); }
        catch (Exception error)
        {
            _brokenPlaceholders.Add(id);
            Mod.Warn("Chatter: placeholder {" + id + "} is off for this session: " + error.Message);
            return null;
        }
    }

    internal static bool Fits(ChatterLine line, ChatterContext context)
    {
        foreach (var fact in line.When) if (!Fact(fact, context)) return false;
        foreach (var fact in line.Not) if (Fact(fact, context)) return false;
        return true;
    }

    /// <summary>Every placeholder value of the line, or null when one has none right now.</summary>
    internal static Dictionary<string, string>? Values(ChatterLine line, ChatterContext context)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in line.Placeholders)
        {
            string? value = Value(id, context);
            if (string.IsNullOrEmpty(value)) return null;
            values[id] = value!;
        }
        return values;
    }

    /// <summary>The line in the language, or the English text the host sent when the key is unknown here.</summary>
    internal static string Render(string key, string lang, string fallback, IReadOnlyDictionary<string, string> values)
    {
        string text = fallback;
        if (_lines.TryGetValue(key, out var line))
            text = line.Text.TryGetValue(lang, out var local) && local.Length > 0 ? local : line.Text["en"];
        return Placeholder.Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
    }

    internal static void ResetSession()
    {
        _brokenFacts.Clear();
        _brokenPlaceholders.Clear();
    }
}
