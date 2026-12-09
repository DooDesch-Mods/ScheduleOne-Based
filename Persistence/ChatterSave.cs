using System.Collections.Generic;
using S1API.Internal.Abstraction;
using S1API.Saveables;

namespace Based.Persistence;

/// <summary>What the staff chatter remembers in the save: the bases whose crew learned that the boss likes to stare.</summary>
public sealed class ChatterSave : Saveable
{
    internal static ChatterSave? Instance { get; private set; }
    [SaveableField("based_chatter")] private ChatterMemoryData? _data = new();
    public override SaveableLoadOrder LoadOrder => SaveableLoadOrder.BeforeBaseGame;

    public ChatterSave() { Instance = this; }

    internal static IReadOnlyCollection<string> StarerBases => Instance?._data?.StarerBases ?? (IReadOnlyCollection<string>)System.Array.Empty<string>();

    internal static void MarkStarer(string baseCode)
    {
        if (Instance == null)
        {
            Mod.Warn("Chatter memory: no save object yet; '" + baseCode + "' is not remembered.");
            return;
        }
        Instance._data ??= new ChatterMemoryData();
        if (Instance._data.StarerBases.Contains(baseCode)) return;
        Instance._data.StarerBases.Add(baseCode);
        Mod.Log("Chatter memory: the crew at " + baseCode + " now knows the boss likes to stare.");
    }

    protected override void OnLoaded()
    {
        Instance = this;
        _data ??= new ChatterMemoryData();
        Mod.Log("Chatter memory loaded: " + _data.StarerBases.Count + " base(s) know the boss likes to stare.");
    }

    protected override void OnCreated()
    {
        Instance = this;
        _data = new ChatterMemoryData();
    }

    protected override void OnSaved() => Mod.Log("Chatter memory saved: " + (_data?.StarerBases.Count ?? 0) + " base(s).");
}

public sealed class ChatterMemoryData
{
    public int Schema { get; set; } = 1;
    public List<string> StarerBases { get; set; } = new();
}
