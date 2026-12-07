using System;
using HarmonyLib;
using Il2CppScheduleOne.Interaction;
using UnityEngine;
using UnityEngine.Events;
using Property = Il2CppScheduleOne.Property.Property;

namespace Based.Content.MotelRoom;

// The annex and the back room carry working copies of the room's curtains. The room's own curtains are in the
// property's Toggleables list: the property saves their state by list index and syncs each toggle over the network by
// the same index. The copies take part in both through one slot each, appended behind the vanilla entries, so the
// vanilla indices stay as they are.
//
// A slot holds a placeholder toggle on an inactive object under the property, never the copy itself: the copies come and
// go with the construction stages and may appear after the save has loaded, while the property reads the list on load,
// on every toggle and when a client joins. The placeholder carries the state; the copy mirrors it.
// - The player toggles the copy: the placeholder follows, and its toggle reports to the property, which saves and syncs.
// - The property sets the placeholder (save load, a toggle from another player): the copy follows, if it exists.
// - A copy appears: it takes the placeholder's state and is posed at the end of that state's clip, because a copy is
//   cloned from the live room with the room's pose at that moment.
//
// Slots are added when the Main scene loads, on host and client alike, before the save loads and before a client's
// property receives the host's states, so both sides use the same indices. A save without these entries loads them as
// open; vanilla without Based reads only its own entries and ignores the rest, and its next save writes only its own
// entries, so the copies' states are lost then and come back open.
//
// A peer without the slots (Based off, or the slots failed there) would index past its list when another peer sends a
// slot's state, and the exception would drop the rest of that network packet. ToggleStateGuard below skips such an
// index on every peer that runs Based.
//
// S1API has no API for property toggleables; this works on the vanilla list directly.
internal static class MotelCurtains
{
    private const string PropertyCode = "motelroom";
    // The room's own toggleables in 0.4.7f12; another count means a game update changed the list, and the slots' saved
    // states would land on other entries.
    private const int ExpectedVanilla = 1;
    private const float CheckInterval = .25f;
    private const string OpenClip = "Motel curtain open";
    private const string CloseClip = "Motel curtain close";

    // A scene-wide GameObject.Find costs tens of milliseconds on this map, so the expansion's root is looked up once and
    // again only while it is missing, at most this often.
    private const float RootSearchInterval = 5f;

    private sealed class Slot
    {
        internal readonly string Name;
        internal readonly string Path;
        internal readonly string RootName;
        internal readonly string ChildPath;
        internal GameObject? Root;
        internal float NextRootSearch;
        internal InteractableToggleable? Placeholder;
        internal InteractableToggleable? Copy;
        internal int CopyId;
        internal int Index = -1;

        internal Slot(string name, string path)
        {
            Name = name;
            Path = path;
            int split = path.IndexOf('/');
            RootName = path.Substring(0, split);
            ChildPath = path.Substring(split + 1);
        }
    }

    private static readonly Slot[] Slots =
    {
        new("annex", "MapExpansions." + MotelDefinition.ExpansionId + "/Copies/Curtains"),
        new("canal", "MapExpansions." + MotelDefinition.BackRoomExpansionId + "/Copies/Curtains"),
    };

    private static Property? _property;
    private static float _next;
    // Copies that already carry the Interacted listener: a copy hidden by a stage and shown again is found anew but is
    // the same object.
    private static readonly System.Collections.Generic.HashSet<int> Listened = new();

    // Runs when the Main scene has loaded: every scene object has run Awake, the property's own toggle listeners are in
    // place, and neither the save nor the host's states have reached the property yet.
    internal static void AddSlots()
    {
        Reset();
        Property? property = null;
        foreach (var candidate in Property.Properties)
            if (candidate != null && candidate.PropertyCode == PropertyCode) { property = candidate; break; }
        if (property == null)
        {
            Mod.Error($"Motel curtains: the property '{PropertyCode}' is not in the scene; the copied curtains are neither saved nor synced.");
            return;
        }
        var list = property.Toggleables;
        if (list == null)
        {
            Mod.Error($"Motel curtains: the property '{PropertyCode}' has no toggleable list; the copied curtains are neither saved nor synced.");
            return;
        }
        int vanilla = list.Count;
        if (vanilla != ExpectedVanilla)
            Mod.Warn($"Motel curtains: '{PropertyCode}' has {vanilla} own toggleable(s), {ExpectedVanilla} expected; a game update changed " +
                     "the list, so curtain states saved before it may load on other curtains.");
        foreach (var slot in Slots)
        {
            var holder = new GameObject("Based curtain slot " + slot.Name);
            holder.SetActive(false);
            holder.transform.SetParent(property.transform, false);
            var placeholder = holder.AddComponent<InteractableToggleable>();
            placeholder.onToggle ??= new UnityEvent();
            placeholder.onActivate ??= new UnityEvent();
            placeholder.onDeactivate ??= new UnityEvent();
            var bound = slot;
            placeholder.onToggle.AddListener((UnityAction)(() => Reported(property, bound)));
            placeholder.onActivate.AddListener((UnityAction)(() => Mirror(bound)));
            placeholder.onDeactivate.AddListener((UnityAction)(() => Mirror(bound)));
            slot.Placeholder = placeholder;
            slot.Index = list.Count;
            list.Add(placeholder);
        }
        _property = property;
        Mod.Log($"Motel curtains: slots added to '{PropertyCode}' behind its {vanilla} own toggleable(s): " +
                string.Join(", ", Array.ConvertAll(Slots, s => $"{s.Name} at {s.Index}")) + ".");
    }

    internal static void Tick()
    {
        if (_property == null || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + CheckInterval;
        foreach (var slot in Slots)
        {
            if (slot.Placeholder == null) continue;
            var found = FindCopy(slot);
            if (found == null)
            {
                if (slot.Copy != null || slot.CopyId != 0)
                {
                    Mod.Log($"Motel curtains: the {slot.Name} copy is gone; its slot {slot.Index} keeps the state {(slot.Placeholder.IsActivated ? "closed" : "open")}.");
                    slot.Copy = null;
                    slot.CopyId = 0;
                }
                continue;
            }
            if (found.GetInstanceID() == slot.CopyId) continue;
            Bind(slot, found);
        }
    }

    // The slot's copy while it is shown; a copy that a stage hides counts as gone, as with GameObject.Find.
    private static GameObject? FindCopy(Slot slot)
    {
        if (slot.Root == null)
        {
            if (Time.unscaledTime < slot.NextRootSearch) return null;
            slot.NextRootSearch = Time.unscaledTime + RootSearchInterval;
            slot.Root = GameObject.Find(slot.RootName);
            if (slot.Root == null) return null;
        }
        var child = slot.Root.transform.Find(slot.ChildPath);
        return child != null && child.gameObject.activeInHierarchy ? child.gameObject : null;
    }

    private static void Bind(Slot slot, GameObject found)
    {
        slot.CopyId = found.GetInstanceID();
        slot.Copy = null;
        var toggle = found.GetComponent<InteractableToggleable>();
        var animation = found.GetComponent<Animation>();
        if (toggle == null || animation == null)
        {
            Mod.Warn($"Motel curtains: the {slot.Name} copy at '{slot.Path}' is left as copied: toggle {(toggle != null ? "present" : "missing")}, " +
                     $"animation {(animation != null ? "present" : "missing")}.");
            return;
        }
        bool closed = slot.Placeholder!.IsActivated;
        toggle.SetState(closed);
        if (Listened.Add(toggle.GetInstanceID()))
        {
            toggle.onToggle ??= new UnityEvent();
            var bound = slot;
            toggle.onToggle.AddListener((UnityAction)(() => Interacted(bound, toggle)));
        }
        slot.Copy = toggle;
        string clip = closed ? CloseClip : OpenClip;
        if (animation.GetClip(clip) == null)
        {
            Mod.Warn($"Motel curtains: the {slot.Name} copy is bound to slot {slot.Index} but not posed: the animation has no clip '{clip}'.");
            return;
        }
        animation.Play(clip);
        var state = animation[clip];
        state.normalizedTime = 1f;
        animation.Sample();
        Mod.Log($"Motel curtains: the {slot.Name} copy is bound to slot {slot.Index} and posed {(closed ? "closed" : "open")} ('{clip}' at its end).");
    }

    // The player toggled a copy: the placeholder takes the new state, and its own toggle reports it to the property.
    private static void Interacted(Slot slot, InteractableToggleable copy)
    {
        var placeholder = slot.Placeholder;
        if (placeholder == null)
        {
            Mod.Warn($"Motel curtains: the {slot.Name} copy was toggled, but its slot is gone; the state is neither saved nor synced.");
            return;
        }
        if (placeholder.IsActivated != copy.IsActivated) placeholder.Toggle();
    }

    // The placeholder's toggle, from a copy or from the save: the property marks itself changed and sends the state to
    // every player, as it does for the room's own curtains.
    private static void Reported(Property property, Slot slot)
    {
        if (property == null || slot.Placeholder == null)
        {
            Mod.Warn($"Motel curtains: the {slot.Name} slot toggled after its property was unloaded; nothing sent.");
            return;
        }
        string state = slot.Placeholder.IsActivated ? "closed" : "opened";
        if (!property.IsSpawned)
        {
            // The property saves the state, but it has nobody to send it to yet; a joining client gets it from the host.
            // 0.4.7 saves only properties flagged as changed; 0.4.8 writes every saveable on every save and has no flag.
            if (!DooDesch.Compat.GameCompat.Is048) DooDesch.Compat.GameCompat.Set(property, true, "HasChanged");
            Mod.Log($"Motel curtains: the {slot.Name} curtains {state} before the property spawned; slot {slot.Index} kept for the save, not sent.");
            return;
        }
        property.ToggleableActioned(slot.Placeholder);
        Mod.Log($"Motel curtains: the {slot.Name} curtains {state}; slot {slot.Index} sent to the property.");
    }

    // The placeholder's state changed (save load, another player, or a copy through Interacted): the copy follows.
    private static void Mirror(Slot slot)
    {
        var copy = slot.Copy;
        var placeholder = slot.Placeholder;
        if (placeholder == null) return;
        if (copy == null)
        {
            Mod.Log($"Motel curtains: the {slot.Name} slot is now {(placeholder.IsActivated ? "closed" : "open")}; no copy stands yet, it takes the state when it appears.");
            return;
        }
        copy.SetState(placeholder.IsActivated);
    }

#if DEBUG
    // baseddiag curtains = every toggleable of the property and both slots; curtains toggle <annex|canal|room> = the
    // same call the player's interaction makes on that curtain; curtains saved = the states the property would save now;
    // curtains unslot = takes both slots out of the property's list on this game only, as on a peer whose slots failed,
    // so a toggle from another player shows the receiving guard. The next Main scene adds them again.
    internal static string Debug(System.Collections.Generic.List<string> args)
    {
        if (_property == null) return "curtains: no slots (the property was not found when the scene loaded)";
        if (args.Count > 1 && args[1] == "unslot")
        {
            var list = _property.Toggleables;
            int removed = 0;
            foreach (var slot in Slots)
                if (slot.Placeholder != null && list.Remove(slot.Placeholder)) removed++;
            Mod.Warn($"Motel curtains: {removed} slot(s) taken out of '{PropertyCode}' by the debug command; the list has {list.Count} entries until the next scene load.");
            return $"curtains unslot: {removed} slot(s) removed, {list.Count} entries left";
        }
        if (args.Count > 2 && args[1] == "toggle")
        {
            InteractableToggleable? target = null;
            if (args[2] == "room") target = _property.Toggleables.Count > 0 ? _property.Toggleables[0] : null;
            else foreach (var slot in Slots) if (slot.Name == args[2]) target = slot.Copy;
            if (target == null) return $"curtains toggle: no live curtain '{args[2]}'";
            target.Interacted();
            return $"curtains toggle {args[2]}: now {(target.IsActivated ? "closed" : "open")}; " + Describe();
        }
        if (args.Count > 1 && args[1] == "saved")
        {
            string json = _property.GetSaveString();
            int at = json.IndexOf("\"ToggleableStates\"", StringComparison.Ordinal);
            int end = at < 0 ? -1 : json.IndexOf(']', at);
            return "curtains saved: " + (at < 0 || end < 0 ? "no ToggleableStates in the property's save string" : json.Substring(at, end - at + 1).Replace("\n", "").Replace(" ", ""));
        }
        return Describe();
    }

    private static string Describe()
    {
        var list = _property!.Toggleables;
        var parts = new System.Collections.Generic.List<string>();
        for (int i = 0; i < list.Count; i++)
        {
            var t = list[i];
            string owner = "vanilla";
            foreach (var slot in Slots) if (slot.Index == i) owner = "slot " + slot.Name;
            parts.Add($"[{i}] {owner} {(t == null ? "null" : t.IsActivated ? "closed" : "open")}");
        }
        foreach (var slot in Slots)
            parts.Add($"{slot.Name} copy {(slot.Copy == null ? "none" : slot.Copy.IsActivated ? "closed" : "open")}");
        return "curtains: " + string.Join(", ", parts);
    }
#endif

    // A new scene destroys the property and the copies; AddSlots builds the slots again for the next Main scene.
    internal static void Reset()
    {
        foreach (var slot in Slots)
        {
            slot.Placeholder = null;
            slot.Copy = null;
            slot.CopyId = 0;
            slot.Index = -1;
        }
        _property = null;
        _next = 0;
        Listened.Clear();
    }
}

// The property applies a received toggle state with Toggleables[index] and no range check. A peer that has the curtain
// slots sends their indices; on a peer without them (the slots failed there, or a debug unslot) that index throws, and
// the exception drops the rest of the network packet. This skips such an index with a warning instead.
[HarmonyPatch(typeof(Property), nameof(Property.RpcLogic___SetToggleableState_338960014))]
internal static class ToggleStateGuard
{
    private static bool Prefix(Property __instance, int index, bool state)
    {
        try
        {
            var list = __instance.Toggleables;
            int count = list?.Count ?? 0;
            if (index >= 0 && index < count) return true;
            Mod.Warn($"Motel curtains: property '{__instance.PropertyCode}' received the state {(state ? "closed" : "open")} for toggleable " +
                     $"{index}, but has {count}; skipped. Another player has the Based curtain slots and this game has not.");
            return false;
        }
        catch (Exception error)
        {
            Mod.Error("Motel curtains: checking a received toggle state failed; the game applies it unchecked: " + error);
            return true;
        }
    }
}
