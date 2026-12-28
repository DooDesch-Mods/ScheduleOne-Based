using Based.Core;
using Based.Runtime;
using Based.UI;
using HarmonyLib;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Economy;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.ItemFramework;
using Il2CppScheduleOne.Messaging;
using Il2CppScheduleOne.NPCs;
using Il2CppScheduleOne.Product;
using UnityEngine;
using Text = Based.UI.Text;

namespace Based.Content.MotelRoom;

// Vigil as a ware (the reward of chapter 2): a product whose recipe chain is Mr. Vance's right mix is worth twice what its
// effects give, and the customers who took it sometimes text something unsettling afterwards.
//
// The value of a product is the field ProductDefinition.MarketValue, read all over the game (the suggested price, the fair
// price of a handover, how a customer rates a price), so the field itself is doubled once, on every peer, from the product's
// recipe chain. A recipe is attached after the product exists, so the products are scanned, not patched at their creation.
// The host also lifts the player's price to the doubled value when it still sits on the old suggestion, so the first sale
// is not a bargain at half price; a price the player set is left alone.
internal static class VanceVigil
{
    internal const float PriceFactor = 2f;
    internal const string FactPriced = "vance.vigilprice";

    private const float ScanInterval = 2f, TextInterval = 5f;
    private const float TextChance = .3f;
    private const int MinDaysBetweenTexts = 3, MinDelayMinutes = 60, MaxDelayMinutes = 240;

    private sealed class Entry
    {
        public IntPtr Pointer;
        public int Recipes = -1;
        public VanceQuest.Mix Mix;
        public bool Doubled;
        public float Before;
    }

    // What a customer who took Vigil may text. Short and wrong, in the customer's own voice.
    internal static readonly string[] Lines =
    {
        "I can hear the pipes now. Is that normal?",
        "Something under my floor hums along with me. Did you sell me something that sings?",
        "My eyes won't close. The pipes say that's fine.",
        "Someone in the wall knows my name. Thanks for the stuff, I guess.",
        "It's very quiet down there tonight. They are listening.",
        "I counted my breaths until morning. There were more than mine."
    };

    private static readonly Dictionary<string, Entry> Seen = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, int> LastText = new(StringComparer.Ordinal);
    private static readonly List<(string Npc, int Due)> Pending = new();
    private static float _nextScan, _nextText;
    private static int _doubledCount;

    // ---------------------------------------------------------------------------------------------------------------
    // The price
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>Whether the product's recipe chain is the right mix.</summary>
    internal static bool IsVigil(ProductDefinition definition) => definition != null && VanceQuest.Classify(definition) == VanceQuest.Mix.Right;

    /// <summary>The value the effects alone give, before the Vigil factor.</summary>
    internal static float EffectValue(ProductDefinition definition)
    {
        if (Seen.TryGetValue(definition.ID, out var entry) && entry.Doubled && entry.Pointer == definition.Pointer) return entry.Before;
        return definition.MarketValue;
    }

    internal static void Tick()
    {
        if (Time.unscaledTime >= _nextScan)
        {
            _nextScan = Time.unscaledTime + ScanInterval;
            Scan();
        }
        if (Time.unscaledTime >= _nextText)
        {
            _nextText = Time.unscaledTime + TextInterval;
            SendDueTexts();
        }
    }

    private static void Scan()
    {
        if (!NetworkSingleton<ProductManager>.InstanceExists) return;
        var all = NetworkSingleton<ProductManager>.Instance.AllProducts;
        if (all == null) return;
        for (int i = 0; i < all.Count; i++)
        {
            var definition = all[i];
            if (definition == null) continue;
            int recipes = definition.Recipes?.Count ?? 0;
            string id = definition.ID;
            if (!Seen.TryGetValue(id, out var entry) || entry.Pointer != definition.Pointer)
            {
                entry = new Entry { Pointer = definition.Pointer };
                Seen[id] = entry;
            }
            if (entry.Recipes == recipes) continue;
            entry.Recipes = recipes;
            entry.Mix = recipes == 0 ? VanceQuest.Mix.None : VanceQuest.Classify(definition);
            if (entry.Mix == VanceQuest.Mix.Right && !entry.Doubled) Double(definition, entry);
        }
    }

    private static void Double(ProductDefinition definition, Entry entry)
    {
        float before = definition.MarketValue;
        entry.Before = before;
        entry.Doubled = true;
        definition.MarketValue = before * PriceFactor;
        _doubledCount++;
        Mod.Log("Vigil: " + definition.Name + " [" + definition.ID + "] is the right mix; its value " + before + " -> " + definition.MarketValue + ".");
        if (!NativeBus.IsHost) return;
        LiftPrice(definition, before);
    }

    // Host: the price the player sells at moves with the value while it still equals the old suggestion. One try per product.
    private static void LiftPrice(ProductDefinition definition, float before)
    {
        string id = definition.ID;
        if (Mod.Engine.GetFact(FactPriced).Players.Contains(id))
        {
            Mod.Log("Vigil: the price of " + id + " was lifted or left to the player before; not touched.");
            return;
        }
        var manager = NetworkSingleton<ProductManager>.Instance;
        float price = definition.Price;
        if (Mathf.Abs(price - before) < .5f)
        {
            float target = Mathf.Clamp(Mathf.Round(before * PriceFactor), 1f, 999f);
            manager.SendPrice(id, target);
            Mod.Log("Vigil: the price of " + id + " was the old suggestion (" + price + "); lifted to " + target + ".");
        }
        else Mod.Log("Vigil: the player's price of " + id + " (" + price + ") is not the old suggestion (" + before + "); kept.");
        var mark = Mod.Engine.MarkFact(FactPriced, id);
        if (mark.Applied) Mod.Changed();
        else Mod.Warn("Vigil: the price of " + id + " could not be marked as lifted: " + mark.Reason + ".");
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The customers' texts (host)
    // ---------------------------------------------------------------------------------------------------------------

    // Force skips the chance, the pause between texts and the delay (the console's test of the whole path).
    internal static void CustomerTook(Customer customer, ItemInstance? item, bool force = false)
    {
        if (!NativeBus.IsHost)
        {
            Mod.Log("Vigil: a customer consumed on a peer that is not the host; no text from here.");
            return;
        }
        var definition = item?.TryCast<ProductItemInstance>()?.Definition?.TryCast<ProductDefinition>();
        if (definition == null || customer == null || customer.NPC == null) return;
        if (!IsVigil(definition)) return;
        string npc = customer.NPC.ID;
        Mod.Log("Vigil: " + npc + " took " + definition.Name + ".");
        if (Pending.Exists(p => p.Npc == npc))
        {
            Mod.Log("Vigil: " + npc + " has a text waiting already.");
            return;
        }
        if (!force && LastText.TryGetValue(npc, out int last) && VanceStory.Day - last < MinDaysBetweenTexts)
        {
            Mod.Log("Vigil: " + npc + " texted on day " + last + "; no new text before " + MinDaysBetweenTexts + " days passed.");
            return;
        }
        if (!force && UnityEngine.Random.value >= TextChance)
        {
            Mod.Log("Vigil: " + npc + " will not text this time.");
            return;
        }
        int due = NowMinutes() + (force ? 0 : UnityEngine.Random.Range(MinDelayMinutes, MaxDelayMinutes + 1));
        Pending.Add((npc, due));
        Mod.Log("Vigil: " + npc + " will text in " + (due - NowMinutes()) + " game minutes.");
    }

    private static int NowMinutes()
    {
        if (!NetworkSingleton<TimeManager>.InstanceExists) return 0;
        var time = NetworkSingleton<TimeManager>.Instance;
        return time.ElapsedDays * 1440 + time.CurrentTime / 100 * 60 + time.CurrentTime % 100;
    }

    private static void SendDueTexts()
    {
        if (!NativeBus.IsHost || Pending.Count == 0) return;
        int now = NowMinutes();
        for (int i = Pending.Count - 1; i >= 0; i--)
        {
            if (now < Pending[i].Due) continue;
            string npc = Pending[i].Npc;
            Pending.RemoveAt(i);
            Send(npc, null);
        }
    }

    /// <summary>Host: texts the player as this customer. A null line picks one of the lines at random.</summary>
    internal static string Send(string npcId, string? line)
    {
        if (!NativeBus.IsHost) throw new InvalidOperationException("Only the host sends the customers' texts.");
        var npc = NPCManager.GetNPC(npcId);
        if (npc == null)
        {
            Mod.Warn("Vigil: no text, the customer " + npcId + " is not in this save.");
            return "no such customer";
        }
        var conversation = npc.MSGConversation;
        if (conversation == null)
        {
            Mod.Warn("Vigil: no text, " + npcId + " has no message conversation yet.");
            return "no conversation";
        }
        line ??= Text.T(Lines[UnityEngine.Random.Range(0, Lines.Length)]);
        try
        {
            // 0.4.8 changed both the constructor and conversation method. Use their exact signatures
            // so the same DLL works with and without Polyfill's old API aliases.
            var legacy = typeof(Message).GetConstructor(new[] { typeof(string), typeof(Message.ESenderType), typeof(bool), typeof(int) });
            var current = typeof(Message).GetConstructor(new[] { typeof(string), typeof(Message.ESenderType), typeof(bool) });
            Message message = current != null
                ? (Message)current.Invoke(new object[] { line, Message.ESenderType.Other, true })
                : legacy != null
                    ? (Message)legacy.Invoke(new object[] { line, Message.ESenderType.Other, true, UnityEngine.Random.Range(int.MinValue, int.MaxValue) })
                    : throw new MissingMethodException("Message constructor");
            var send = conversation.GetType().GetMethod("SendMessage", new[] { typeof(Message), typeof(float), typeof(bool), typeof(bool) });
            if (send != null) send.Invoke(conversation, new object[] { message, 0f, true, true });
            else
            {
                send = conversation.GetType().GetMethod("SendMessage", new[] { typeof(Message), typeof(bool), typeof(bool) });
                if (send == null) throw new MissingMethodException("MSGConversation.SendMessage");
                send.Invoke(conversation, new object[] { message, true, true });
            }
        }
        catch (Exception error)
        {
            Mod.Error("Vigil: the text of " + npcId + " could not be sent: " + error);
            return "send failed";
        }
        LastText[npcId] = VanceStory.Day;
        Mod.Log("Vigil: " + npcId + " texted: " + line);
        return "sent: " + line;
    }

    /// <summary>A customer to test with: the first one unlocked.</summary>
    internal static string? AnyCustomer() => Customer.UnlockedCustomers != null && Customer.UnlockedCustomers.Count > 0 ? Customer.UnlockedCustomers[0]?.NPC?.ID : null;

    internal static void Reset()
    {
        Seen.Clear();
        LastText.Clear();
        Pending.Clear();
        _nextScan = _nextText = 0f;
        _doubledCount = 0;
    }

    internal static string Describe() => "Vigil: " + _doubledCount + " product(s) doubled, " + Pending.Count + " text(s) waiting, " + LastText.Count + " customer(s) texted";
}

// S1API has no event for a customer taking a product. The game's own call runs on the host only, after a handover.
[HarmonyPatch(typeof(Customer), nameof(Customer.ConsumeProduct))]
internal static class VanceVigilCustomerPatch
{
    private static void Postfix(Customer __instance, ItemInstance __0)
    {
        try { VanceVigil.CustomerTook(__instance, __0); }
        catch (Exception error) { Mod.Error("Vigil: the customer check failed: " + error); }
    }
}
