using System;
using System.IO;
using Based.Core;
using S1API.Internal.Abstraction;
using S1API.Saveables;

namespace Based.Persistence;

public sealed class BasedSave : Saveable
{
    internal static BasedSave? Instance { get; private set; }
    private static string _saveId = Guid.NewGuid().ToString("N");
    internal static string SaveId => _saveId;
    // False from the start of a load until OnLoaded, OnCreated or a host snapshot settles the ID. Until
    // then SaveId is a placeholder and must not act as the payment session.
    internal static bool SaveIdKnown { get; private set; }
    [SaveableField("based_state")] private SavedWorld _world = new();
    // The empty state the field holds until S1API reads the stored one.
    private SavedWorld _unread;
    private static bool _loaded;
    public override SaveableLoadOrder LoadOrder => SaveableLoadOrder.BeforeBaseGame;

    public BasedSave() { Instance = this; _unread = _world; }

    internal static void BeginLoad()
    {
        _saveId = Guid.NewGuid().ToString("N");
        SaveIdKnown = false;
        _loaded = false;
        if (Instance != null) Instance._world = Instance._unread = new SavedWorld { SaveId = _saveId };
    }

    internal static void AdoptSession(string id)
    {
        if (string.IsNullOrEmpty(id)) throw new ArgumentException("Missing Based save identity.", nameof(id));
        _saveId = id;
        SaveIdKnown = true;
    }

    internal static void Capture(BasedState state)
    {
        if (Instance == null) throw new InvalidOperationException("S1API has not registered BasedSave.");
        Instance._world = new SavedWorld { SaveId = _saveId, State = state };
    }

    protected override void OnLoaded()
    {
        try
        {
            // S1API 3.3.0 keeps the field's value when it cannot read the file and still calls OnLoaded. Restoring the
            // empty state would take every expansion away, and the next save would replace the stored construction.
            string? folder = Il2CppScheduleOne.Persistence.LoadManager.Instance?.LoadedGameFolderPath;
            if (ReferenceEquals(_world, _unread) && !string.IsNullOrEmpty(folder) && File.Exists(StoredFile(folder)))
                throw new InvalidOperationException("S1API could not read " + StoredFile(folder) + ". Saving is off so the " +
                    "stored construction is not overwritten; the [Saveables] error above says why.");
            if (_world == null || _world.State == null || string.IsNullOrEmpty(_world.SaveId))
                throw new InvalidOperationException("Based save data is incomplete.");
            Instance = this;
            _saveId = _world.SaveId;
            SaveIdKnown = true;
            _loaded = true;
            Mod.Restore(_world.State);
        }
        catch (Exception error) { Mod.Fail("loading Based save", error); }
    }

    protected override void OnCreated()
    {
        if (_loaded) return;
        Instance = this;
        _world = new SavedWorld { SaveId = _saveId, State = Mod.Engine.ExportState() };
        SaveIdKnown = true;
        _loaded = true;
        Mod.Log("Created Based state for this save.");
    }

    // S1API 3.3.0-beta.2 and older stop loading the remaining saveables after one throws, so OnLoaded and OnCreated
    // can both stay out and the payment session never starts. Runs on the host once the game is loaded.
    internal static void EnsureLoaded(string? saveFolder)
    {
        if (SaveIdKnown) return;
        if (Instance == null) throw new InvalidOperationException("S1API has not registered BasedSave.");
        if (string.IsNullOrEmpty(saveFolder))
            throw new InvalidOperationException("S1API did not load Based's save data and the save folder is unknown. Saving is off so stored construction is not overwritten.");
        string file = StoredFile(saveFolder);
        // Saving now would write an empty state over the stored one.
        if (File.Exists(file))
            throw new InvalidOperationException("S1API did not load Based's save data from " + file + ". Another mod's save data probably " +
                "failed to load first; look for a [Saveables] warning above. Saving is off so the stored construction is not overwritten. " +
                "Update S1API or fix that mod, then load the save again.");
        Instance._world = new SavedWorld { SaveId = _saveId, State = Mod.Engine.ExportState() };
        SaveIdKnown = true;
        _loaded = true;
        Mod.Warn("S1API did not set up Based's save data for this save; Based created it itself.");
    }

    private static string StoredFile(string saveFolder) =>
        Path.Combine(saveFolder, "Modded", "Saveables", nameof(BasedSave), "based_state.json");

    protected override void OnSaved() => Mod.Log("Based state saved at revision " + _world.State.Revision + ".");

    private sealed class SavedWorld
    {
        public string SaveId { get; set; } = _saveId;
        public BasedState State { get; set; } = new();
    }
}
