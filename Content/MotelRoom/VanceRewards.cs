using Based.Core;
using Based.Runtime;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.Economy;
using Il2CppScheduleOne.ItemFramework;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Product;
using UnityEngine;
using NativeStorable = Il2CppScheduleOne.ItemFramework.StorableItemDefinition;

namespace Based.Content.MotelRoom;

// The chapter rewards and Vigil as a ware.
//   Chapter 2: Vigil sells for double, and customers who took it sometimes text (VanceVigil).
//   Chapter 4: Mr. Vance's wares cost 25 % less (below).
//   Finale, "Wake them": a congregation robe to wear (VanceRobe). The game has no goblin that steals; see the note at the end.
//   Finale, "Let them sleep": the daily gift of two wares is VanceStory.GiftCount, read by the hangouts.
internal static class VanceRewards
{
    internal const float WareDiscount = .25f;
    private const float DiscountInterval = 2f;

    private sealed class Ware
    {
        public IntPtr Pointer;
        public float Base;
    }

    private static readonly Dictionary<string, Ware> Wares = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Warned = new();
    private static float _nextDiscount;

    internal static void Listen() => VanceRobe.Listen();

    internal static void Tick()
    {
        VanceVigil.Tick();
        if (Time.unscaledTime < _nextDiscount) return;
        _nextDiscount = Time.unscaledTime + DiscountInterval;
        ApplyDiscount();
    }

    internal static void SleepEnded() => ApplyDiscount();

    internal static void Reset()
    {
        VanceVigil.Reset();
        VanceRobe.Reset();
        Wares.Clear();
        Warned.Clear();
        _nextDiscount = 0f;
    }

    /// <summary>Gives this peer's player the congregation robe once (the finale's reward for waking the congregation).</summary>
    internal static void GiveRobe(Action<bool, string>? done = null) => VanceRobe.Give(done);

    // ---------------------------------------------------------------------------------------------------------------
    // Chapter 4: his wares 25 % cheaper
    // ---------------------------------------------------------------------------------------------------------------

    // The supplier's shop and the dead drop order price an item by its definition's BasePurchasePrice, read when the player
    // opens the cart, so the definition of each of his three wares carries the price. Every peer sets it from the synced
    // chapter state, so a client's cart agrees with the host's debt.
    private static void ApplyDiscount()
    {
        bool cheaper = VanceStory.Closed(4);
        foreach (string id in MotelVanceWares.Ids)
        {
            var definition = Il2CppScheduleOne.Registry.GetItem(id)?.TryCast<NativeStorable>();
            if (definition == null)
            {
                if (Warned.Add("missing-" + id)) Mod.Warn("Wares discount: Mr. Vance's ware " + id + " is not in the registry; its price stays.");
                continue;
            }
            if (!Wares.TryGetValue(id, out var ware) || ware.Pointer != definition.Pointer)
            {
                ware = new Ware { Pointer = definition.Pointer, Base = definition.BasePurchasePrice };
                Wares[id] = ware;
            }
            float target = cheaper ? ware.Base * (1f - WareDiscount) : ware.Base;
            if (Mathf.Approximately(definition.BasePurchasePrice, target)) continue;
            Mod.Log("Wares discount: " + id + " costs " + target + " now (" + (cheaper ? "chapter 4 is closed, 25 % off " : "back to ") + ware.Base + ").");
            definition.BasePurchasePrice = target;
        }
    }

    internal static string Describe()
    {
        var prices = MotelVanceWares.Ids.Select(id => id + "=" + (Il2CppScheduleOne.Registry.GetItem(id)?.TryCast<NativeStorable>()?.BasePurchasePrice.ToString() ?? "?"));
        return "reward: wares " + string.Join(", ", prices) + " (chapter 4 closed " + VanceStory.Closed(4) + ", discount on " + Wares.Count(w => w.Value.Base > 0f) + " known), " + VanceVigil.Describe() + ", " + VanceRobe.Describe()
            + ", gift count " + VanceStory.GiftCount;
    }

#if DEBUG
    // baseddiag site=motelroom reward [status | price [productId] | text [npcId] | took <productId> [npcId] | robe [give|status] | discount]
    internal static string Debug(List<string> args)
    {
        string sub = args.Count > 2 ? args[2].ToLowerInvariant() : "status";
        switch (sub)
        {
            case "status":
                return Describe();
            case "price":
                return PriceOf(args.Count > 3 ? args[3] : null);
            case "text":
            {
                string? npc = args.Count > 3 ? args[3] : VanceVigil.AnyCustomer();
                if (npc == null) throw new InvalidOperationException("No unlocked customer to text as; pass an NPC id.");
                return "reward text: " + VanceVigil.Send(npc, null);
            }
            case "took":
            {
                // took <productId> [npcId]: a customer consumes the product as after a handover, with the chance and delay skipped.
                if (args.Count < 4) throw new ArgumentException("reward took <productId> [npcId]");
                var item = Il2CppScheduleOne.Registry.GetItem(args[3])?.GetDefaultInstance(1) ?? throw new InvalidOperationException("No product " + args[3] + ".");
                string? npcId = args.Count > 4 ? args[4] : VanceVigil.AnyCustomer();
                var customer = Customer.UnlockedCustomers.ToArray().FirstOrDefault(c => c != null && c.NPC != null && c.NPC.ID == npcId)
                    ?? throw new InvalidOperationException("No unlocked customer " + npcId + ".");
                VanceVigil.CustomerTook(customer, item, force: true);
                return "reward took: " + customer.NPC.ID + " consumed " + args[3];
            }
            case "robe":
            {
                string what = args.Count > 3 ? args[3].ToLowerInvariant() : "status";
                if (what == "status") return VanceRobe.Describe();
                if (what != "give") throw new ArgumentException("reward robe [give|status]");
                GiveRobe((ok, reason) => Mod.Log("baseddiag: reward robe: " + (ok ? "yes" : "no") + ", " + reason + "."));
                return "reward robe: asked";
            }
            case "discount":
                ApplyDiscount();
                return Describe();
            default:
                throw new ArgumentException("reward [status | price [productId] | text [npcId] | took <productId> [npcId] | robe [give|status] | discount]");
        }
    }

    // A product's chain, the value the effects give, the value the game now uses and the price set: the product with this id,
    // or the one in the hand.
    private static string PriceOf(string? productId)
    {
        ProductDefinition? definition;
        if (productId != null) definition = Il2CppScheduleOne.Registry.GetItem(productId)?.TryCast<ProductDefinition>();
        else definition = PlayerSingleton<PlayerInventory>.Instance?.equippedSlot?.ItemInstance?.TryCast<ProductItemInstance>()?.Definition?.TryCast<ProductDefinition>();
        if (definition == null) throw new InvalidOperationException(productId != null ? "No product " + productId + "." : "Hold a product first, or name one.");
        var mix = VanceQuest.Classify(definition);
        float effects = ProductManager.CalculateProductValue(definition, definition.BasePrice);
        float effectValue = VanceVigil.EffectValue(definition);
        return "reward price: " + definition.Name + " [" + definition.ID + "] chain " + mix + ", value of the effects " + effects + " (before the factor " + effectValue
            + "), market value now " + definition.MarketValue + ", price set " + definition.Price + ", recipes " + (definition.Recipes?.Count ?? 0)
            + (mix == VanceQuest.Mix.Right ? ", doubled " + Mathf.Approximately(definition.MarketValue, effects * VanceVigil.PriceFactor) : "");
    }
#endif
}

// The goblin: the game's only goblin is the Sewer Goblin (SewerGoblin). It does not steal. It deploys to a player inside the
// sewer, attacks, and takes one meth from the hand of a player who holds it up (its "pacify item"), then retreats. SchizoGoblin
// is an unused stub. "The goblin stops stealing" has nothing to stop, so no patch is made for it.
