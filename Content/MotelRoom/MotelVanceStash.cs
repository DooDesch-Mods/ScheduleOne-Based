using Based.Core;
using DooDesch.Compat;
using Il2CppScheduleOne.Economy;
using Il2CppScheduleOne.Storage;
using Il2CppScheduleOne.UI;
using UnityEngine;
using NativeNpc = Il2CppScheduleOne.NPCs.NPC;

namespace Based.Content.MotelRoom;

// Mr. Vance's stash is the vanilla dead drop behind the motel (MotelVance.DeadDrop). The game, and S1API for a stash bound
// to a dead drop, switch a supplier stash's interaction off until the supplier is unlocked, so that dead drop did not react
// at all for every player who has not reached him yet. Until his trade opens it works and reads like any other dead drop;
// once it opens it carries his stash texts again.
internal static class MotelVanceStash
{
    private const float CheckInterval = 1f;
    private static float _nextCheck;
    private static bool? _deadDropMode;
    private static SupplierStash? _stash;
    private static int _hookedStash;
    private static bool _unlocked;
    private static string _stashMessage = "", _stashName = "";
    private static readonly HashSet<string> Warned = new();

    internal static void Tick(NativeNpc native, bool unlocked)
    {
        if (Time.unscaledTime < _nextCheck) return;
        _nextCheck = Time.unscaledTime + CheckInterval;
        _unlocked = unlocked;
        var supplier = native.TryCast<Supplier>();
        if (supplier == null)
        {
            WarnOnce("supplier", "Motel dead drop: Mr. Vance has no vanilla Supplier component; the dead drop is left as S1API set it.");
            return;
        }
        var stash = supplier.Stash;
        if (stash == null || stash.IntObj == null || stash.Storage == null)
        {
            WarnOnce("stash", "Motel dead drop: Mr. Vance's stash is not bound yet (stash=" + (stash != null) + ").", info: true);
            return;
        }
        var deadDrop = stash.GetComponent<DeadDrop>();
        if (deadDrop == null)
        {
            WarnOnce("deaddrop", "Motel dead drop: Mr. Vance's stash is not on a dead drop; nothing to keep open.");
            return;
        }
        _stash = stash;
        Hook(stash, deadDrop);
        if (unlocked)
        {
            if (_deadDropMode != false) AsStash(stash);
        }
        else if (_deadDropMode != true || !stash.IntObj.enabled) AsDeadDrop(stash, deadDrop);
    }

    // S1API writes "You owe Mr. Vance ..." into the subtitle on every open; this listener is added after it and runs after it.
    private static void Hook(SupplierStash stash, DeadDrop deadDrop)
    {
        int id = stash.GetInstanceID();
        if (_hookedStash == id) return;
        _hookedStash = id;
        _deadDropMode = null;
        _stashMessage = GameCompat.Get<string>(stash.IntObj, "_currentMessage", "message") ?? string.Empty;
        _stashName = stash.Storage.StorageEntityName ?? string.Empty;
        string name = deadDrop.DeadDropName;
        stash.IntObj.onInteractStart.AddListener((UnityEngine.Events.UnityAction)(() =>
        {
            if (!_unlocked && stash != null && stash.Storage != null) stash.Storage.StorageEntitySubtitle = name;
        }));
        Mod.Log("Motel dead drop: hooked '" + name + "' (Mr. Vance's stash, stash text '" + _stashMessage + "').");
    }

    private static void AsDeadDrop(SupplierStash stash, DeadDrop deadDrop)
    {
        stash.IntObj.enabled = true;
        var reference = OtherDeadDrop(deadDrop);
        string message = string.Empty, title = string.Empty;
        if (reference != null)
        {
            var interactable = reference.Storage != null ? reference.Storage.GetComponentInChildren<StorageEntityInteractable>(true) : null;
            if (interactable != null) message = GameCompat.Get<string>(interactable, "_currentMessage", "message") ?? string.Empty;
            if (reference.Storage != null) title = reference.Storage.StorageEntityName ?? string.Empty;
        }
        if (message.Length > 0) stash.IntObj.SetMessage(message);
        else WarnOnce("message", "Motel dead drop: no other dead drop's prompt to copy; it keeps the prompt '" + _stashMessage + "'.");
        if (title.Length > 0) stash.Storage.StorageEntityName = title;
        else WarnOnce("title", "Motel dead drop: no other dead drop's title to copy; it keeps the title '" + _stashName + "'.");
        stash.Storage.StorageEntitySubtitle = deadDrop.DeadDropName;
        _deadDropMode = true;
        Mod.Log("Motel dead drop: '" + deadDrop.DeadDropName + "' works as a dead drop until Mr. Vance trades (prompt '" + message + "', title '" + title + "').");
    }

    private static void AsStash(SupplierStash stash)
    {
        if (_stashMessage.Length > 0) stash.IntObj.SetMessage(_stashMessage);
        if (_stashName.Length > 0) stash.Storage.StorageEntityName = _stashName;
        stash.IntObj.enabled = true;
        _deadDropMode = false;
        Mod.Log("Motel dead drop: Mr. Vance trades; the dead drop is his stash ('" + _stashName + "').");
    }

    private static DeadDrop? OtherDeadDrop(DeadDrop own)
    {
        foreach (var drop in DeadDrop.DeadDrops)
        {
            if (drop == null || drop == own || drop.Storage == null) continue;
            if (drop.GetComponent<SupplierStash>() != null) continue;
            return drop;
        }
        return null;
    }

    internal static string Describe()
    {
        string live = "no stash";
        if (_stash != null && _stash.IntObj != null && _stash.Storage != null)
            live = "interact enabled=" + _stash.IntObj.enabled + ", prompt='" + GameCompat.Get<string>(_stash.IntObj, "_currentMessage", "message")
                + "', title='" + _stash.Storage.StorageEntityName + "', subtitle='" + _stash.Storage.StorageEntitySubtitle + "'";
        string menu = "menu closed";
        if (Il2CppScheduleOne.DevUtilities.Singleton<StorageMenu>.InstanceExists)
        {
            var m = Il2CppScheduleOne.DevUtilities.Singleton<StorageMenu>.Instance;
            if (m.IsOpen) menu = "menu open '" + (m.TitleLabel != null ? m.TitleLabel.text : "?") + "' / '" + (m.SubtitleLabel != null ? m.SubtitleLabel.text : "?") + "'";
        }
        return "motel dead drop: mode=" + (_deadDropMode == null ? "unset" : _deadDropMode.Value ? "dead drop" : "stash") + ", vance unlocked=" + _unlocked
            + ", " + live + ", " + menu;
    }

    // Debug: closes the open storage menu, as the player's Escape would.
    internal static string CloseMenu()
    {
        if (!Il2CppScheduleOne.DevUtilities.Singleton<StorageMenu>.InstanceExists) return "motel dead drop: no storage menu";
        var m = Il2CppScheduleOne.DevUtilities.Singleton<StorageMenu>.Instance;
        if (!m.IsOpen) return "motel dead drop: storage menu was not open";
        m.Close();
        return "motel dead drop: storage menu closed";
    }

    internal static void Reset()
    {
        _nextCheck = 0;
        _deadDropMode = null;
        _hookedStash = 0;
        _stash = null;
        _unlocked = false;
        _stashMessage = _stashName = string.Empty;
        Warned.Clear();
    }

    private static void WarnOnce(string key, string message, bool info = false)
    {
        if (!Warned.Add(key)) return;
        if (info) Mod.Log(message);
        else Mod.Warn(message);
    }
}
