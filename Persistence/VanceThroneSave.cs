using System.Collections.Generic;
using System.Linq;
using S1API.Internal.Abstraction;
using S1API.Saveables;

namespace Based.Persistence;

/// <summary>
/// What lies on the Sewer King's throne after a throne trip (Content/MotelRoom/VanceThroneTrip): per player the emptied
/// pockets, each entry the game's own item JSON, "#cash:" with a balance, or "#note" for the King's note. Only the host's copy
/// counts; clients learn the counts from the story facts.
/// </summary>
public sealed class VanceThroneSave : Saveable
{
    internal static VanceThroneSave? Instance { get; private set; }
    [SaveableField("based_vance_throne")] private ThroneData? _data = new();
    private bool _loaded;
    public override SaveableLoadOrder LoadOrder => SaveableLoadOrder.BeforeBaseGame;

    public VanceThroneSave() { Instance = this; }

    internal static IReadOnlyList<string> Of(string playerId)
    {
        var pile = Instance?._data?.Piles.FirstOrDefault(p => p.PlayerId == playerId);
        return pile?.Entries.ToArray() ?? System.Array.Empty<string>();
    }

    internal static IEnumerable<(string PlayerId, int Count)> Counts() =>
        Instance?._data?.Piles.Select(p => (p.PlayerId, p.Entries.Count)) ?? Enumerable.Empty<(string, int)>();

    /// <summary>Host: replaces a player's pile; an empty list removes it. False without a save object.</summary>
    internal static bool Put(string playerId, List<string> entries)
    {
        if (Instance == null)
        {
            Mod.Error("Vance throne: no save object; the pile of " + playerId + " cannot be kept.");
            return false;
        }
        Instance._data ??= new ThroneData();
        Instance._data.Piles.RemoveAll(p => p.PlayerId == playerId);
        if (entries.Count > 0) Instance._data.Piles.Add(new ThronePile { PlayerId = playerId, Entries = entries.ToList() });
        return true;
    }

    protected override void OnLoaded()
    {
        Instance = this;
        _loaded = true;
        _data ??= new ThroneData();
        Mod.Log("Vance throne: loaded " + _data.Piles.Count + " pile(s) on the throne (" + string.Join(", ", _data.Piles.Select(p => p.PlayerId + " " + p.Entries.Count)) + ").");
    }

    protected override void OnCreated()
    {
        Instance = this;
        // S1API may call this after OnLoaded in the same load; the loaded piles stay.
        if (_loaded) return;
        _data = new ThroneData();
    }

    protected override void OnSaved() => Mod.Log("Vance throne: saved " + (_data?.Piles.Count ?? 0) + " pile(s).");
}

public sealed class ThroneData
{
    public int Schema { get; set; } = 1;
    public List<ThronePile> Piles { get; set; } = new();
}

public sealed class ThronePile
{
    public string PlayerId { get; set; } = "";
    public List<string> Entries { get; set; } = new();
}
