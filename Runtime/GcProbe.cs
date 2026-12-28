#if DEBUG
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppScheduleOne.Messaging;
using Il2CppScheduleOne.NPCs;

namespace Based.Runtime;

// Checks the name string every NPC's text conversation keeps (MSGConversation._sender._name). The Messages app reads
// it when it first builds a contact's entry; a string the collector already freed reads as garbage there and the
// game dies natively. Per conversation it reports whether the pointer still holds a string with the NPC's full name,
// and whether that string survives full collections while the conversation is held.
internal static class GcProbe
{
    private static int _nameOffset = -1;
    private static readonly Dictionary<string, (IntPtr Conv, IntPtr Name, bool Ok)> Last = new();
    private static int _lastBroken;

    internal static void Run(int collections)
    {
        var registry = NPCManager.NPCRegistry;
        if (registry == null)
        {
            if (collections > 0) Mod.Warn("gc probe: no NPC registry.");
            return;
        }
        IntPtr stringClass = Il2CppClassPointerStore<string>.NativeClassPtr;
        var held = new List<(string Id, MSGConversation Conv, IntPtr Handle, IntPtr Name, string Expected)>();
        int checkedCount = 0, broken = 0;
        for (int i = 0; i < registry.Count; i++)
        {
            var npc = registry[i];
            if (npc == null) continue;
            var conv = npc.MSGConversation;
            if (conv == null) continue;
            string id = npc.ID ?? "?";
            IntPtr name = ReadName(conv.Pointer);
            string expected = DooDesch.Compat.GameCompat.NpcFullName(npc);
            checkedCount++;
            IntPtr convClass = Marshal.ReadIntPtr(conv.Pointer);
            string state = convClass != Il2CppClassPointerStore<MSGConversation>.NativeClassPtr
                ? "unread: the conversation at 0x" + conv.Pointer.ToString("x") + " is no MSGConversation (class 0x" + convClass.ToString("x") + ")"
                : Describe(name, stringClass, expected, out _);
            bool ok = state.StartsWith("'") && !state.Contains(" instead of ");
            if (!ok) broken++;
            // Each NPC is logged when first seen and whenever its conversation, name pointer or name state changes.
            bool seen = Last.TryGetValue(id, out var last);
            if (!seen || last.Conv != conv.Pointer || last.Name != name || last.Ok != ok || collections > 0 && !ok)
            {
                string line = "gc probe: " + id + " conversation 0x" + conv.Pointer.ToString("x") + ", name " + state
                    + (seen ? " (was conversation 0x" + last.Conv.ToString("x") + ", name 0x" + last.Name.ToString("x") + (last.Ok ? ", intact" : ", broken") + ")" : "") + ".";
                if (ok) Mod.Log(line); else Mod.Warn(line);
                Last[id] = (conv.Pointer, name, ok);
            }
            if (ok && collections > 0) held.Add((id, conv, IL2CPP.il2cpp_gchandle_new_weakref(name, false), name, expected));
        }
        if (collections == 0)
        {
            if (broken != _lastBroken) Mod.Log("gc probe: " + checkedCount + " conversations, " + broken + " broken names before, 0 freed by 0 collection(s).");
            _lastBroken = broken;
            return;
        }
        for (int i = 0; i < collections; i++) Il2CppSystem.GC.Collect();
        // Fill freed small blocks so a freed name is overwritten rather than read back intact.
        var filler = new List<Il2CppSystem.Object>();
        for (int i = 0; i < 20000; i++) filler.Add(new Il2CppSystem.Object());
        int freed = 0;
        foreach (var h in held)
        {
            IntPtr target = IL2CPP.il2cpp_gchandle_get_target(h.Handle);
            IL2CPP.il2cpp_gchandle_free(h.Handle);
            string after = Describe(h.Name, stringClass, h.Expected, out bool ok);
            if (target == IntPtr.Zero || !ok)
            {
                freed++;
                Mod.Warn("gc probe: " + h.Id + " lost its name in " + collections + " collection(s) while the conversation was held: weak target " + (target == IntPtr.Zero ? "cleared" : "kept") + ", name " + after + ".");
            }
        }
        GC.KeepAlive(held);
        GC.KeepAlive(filler);
        Mod.Log("gc probe: " + checkedCount + " conversations, " + broken + " broken names before, " + freed + " freed by " + collections + " collection(s).");
    }

    private static IntPtr ReadName(IntPtr conversation)
    {
        if (_nameOffset < 0)
        {
            IntPtr sender = IL2CPP.il2cpp_class_get_field_from_name(IL2CPP.il2cpp_object_get_class(conversation), "_sender");
            IntPtr name = IL2CPP.il2cpp_class_get_field_from_name(Il2CppClassPointerStore<MessageContactInfo>.NativeClassPtr, "_name");
            if (sender == IntPtr.Zero || name == IntPtr.Zero) throw new MissingFieldException("MSGConversation._sender._name");
            // A value type's field offset counts the object header it would have when boxed.
            _nameOffset = (int)IL2CPP.il2cpp_field_get_offset(sender) + (int)IL2CPP.il2cpp_field_get_offset(name) - 2 * IntPtr.Size;
        }
        return Marshal.ReadIntPtr(conversation + _nameOffset);
    }

    // Light check for a watch loop: no collections, no allocations beyond the wrappers; logs only a broken name or
    // a change of Mr. Vance's conversation or name pointer.
    internal static void Watch()
    {
        if (_watching) { Mod.Log("gc probe: watch runs already."); return; }
        _watching = true;
        try
        {
            var target = HarmonyLib.AccessTools.Method(typeof(NPC), nameof(NPC.AssignConversationMessage));
            new HarmonyLib.Harmony("based.gcprobe").Patch(target, postfix: new HarmonyLib.HarmonyMethod(typeof(GcProbe), nameof(AssignedPostfix)));
        }
        catch (Exception error) { Mod.Warn("gc probe: conversation trace not patched: " + error.Message); }
        MelonLoader.MelonCoroutines.Start(WatchLoop());
        Mod.Log("gc probe: watch started, every 0.5 s.");
    }

    private static bool _watching;

    // When and from where each NPC gets its conversation, with the name pointer it starts with.
    private static void AssignedPostfix(NPC __instance, MSGConversation conversation)
    {
        try
        {
            if (conversation == null) { Mod.Log("gc probe: assigned null conversation to " + __instance?.ID + "."); return; }
            IntPtr name = ReadName(conversation.Pointer);
            string state = Describe(name, Il2CppClassPointerStore<string>.NativeClassPtr, DooDesch.Compat.GameCompat.NpcFullName(__instance), out _);
            var callers = new List<string>();
            foreach (var frame in new System.Diagnostics.StackTrace(1, false).GetFrames() ?? Array.Empty<System.Diagnostics.StackFrame>())
            {
                var method = frame.GetMethod();
                if (method?.DeclaringType == null) continue;
                string ns = method.DeclaringType.FullName ?? "";
                if (ns.StartsWith("System.") || ns.StartsWith("HarmonyLib") || ns.StartsWith("Il2CppInterop") || ns.StartsWith("MonoMod")) continue;
                callers.Add(method.DeclaringType.Name + "." + method.Name);
                if (callers.Count == 4) break;
            }
            Mod.Log("gc probe: assigned conversation 0x" + conversation.Pointer.ToString("x") + " to " + __instance.ID + " at frame " + UnityEngine.Time.frameCount
                + ", name " + state + ", managed callers [" + string.Join(" < ", callers) + "].");
        }
        catch (Exception error) { Mod.Warn("gc probe: assignment trace failed: " + error.Message); }
    }

    private static System.Collections.IEnumerator WatchLoop()
    {
        float next = 0f;
        while (_watching)
        {
            if (UnityEngine.Time.unscaledTime >= next)
            {
                next = UnityEngine.Time.unscaledTime + .5f;
                try { Run(0); }
                catch (Exception error) { Mod.Warn("gc probe: watch check failed: " + error.Message); }
            }
            yield return null;
        }
    }

    private static string Describe(IntPtr name, IntPtr stringClass, string expected, out bool ok)
    {
        ok = false;
        if (name == IntPtr.Zero) return "null";
        IntPtr klass = Marshal.ReadIntPtr(name);
        if (klass != stringClass) return "at 0x" + name.ToString("x") + " is no string (class 0x" + klass.ToString("x") + ")";
        int length = Marshal.ReadInt32(name + 2 * IntPtr.Size);
        if (length < 0 || length > 256) return "at 0x" + name.ToString("x") + " has length " + length;
        string text = Marshal.PtrToStringUni(name + 2 * IntPtr.Size + 4, length);
        ok = text == expected;
        return "'" + text + "'" + (ok ? "" : " instead of '" + expected + "'") + " at 0x" + name.ToString("x");
    }
}
#endif
