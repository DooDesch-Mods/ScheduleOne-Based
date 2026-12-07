using Based.Core;
using HarmonyLib;
using Il2CppScheduleOne.UI.Phone.Delivery;
using VanillaProperty = Il2CppScheduleOne.Property.Property;

namespace Based.Content.MotelRoom;

// The game's Motel Room refuses deliveries (its CanDeliverToProperty returns false), so the delivery app never lists
// it, whatever docks it has. Once the loading dock stands and the room is owned, the room joins the app's list of
// destinations. CanDeliverToProperty itself cannot be patched: IL2CPP folds every method whose body is "return false"
// into one native function, so a detour there runs for all of them. GetPotentialDestinations builds the list for both
// the dropdown and the chosen index, so one place keeps them in step. S1API has no delivery destinations yet
// (ifBars/S1API#398, PR #411); this patch stays until it does. The app asks often, so a reason is logged when it
// changes, not on every call.
[HarmonyPatch(typeof(DeliveryShop), nameof(DeliveryShop.GetPotentialDestinations))]
internal static class MotelDeliveryPatch
{
    private static string _lastReason = "";

    private static void Postfix(Il2CppSystem.Collections.Generic.List<VanillaProperty> __result)
    {
        if (!Mod.Initialized)
        {
            Report("Deliveries: Based is not initialized (see its start-up lines); the motel room is not added.", false);
            return;
        }
        try
        {
            if (__result == null)
            {
                Report("Deliveries: the delivery app built no destination list; the motel room is not added.", true);
                return;
            }
            var site = Mod.FindSite(MotelDefinition.BaseId);
            if (Mod.StageOf(site, MotelDock.UpgradeId) != UpgradeStage.Complete)
            {
                Report("Deliveries: the motel room is not listed, its loading dock is not finished.", false);
                return;
            }
            VanillaProperty? room = null;
            var owned = VanillaProperty.OwnedProperties;
            for (int i = 0; i < owned.Count; i++)
                if (owned[i] != null && owned[i].PropertyCode == site.Base.PropertyId) room = owned[i];
            if (room == null)
            {
                Report("Deliveries: the motel room is not listed, it is not owned.", false);
                return;
            }
            for (int i = 0; i < __result.Count; i++)
                if (__result[i] != null && __result[i].Pointer == room.Pointer)
                {
                    Report("Deliveries: the motel room is listed, its loading dock stands.", false);
                    return;
                }
            __result.Add(room);
            Report("Deliveries: the motel room is listed, its loading dock stands.", false);
        }
        catch (Exception error) { Report("Deliveries: adding the motel room to the delivery destinations failed: " + error, true); }
    }

    private static void Report(string reason, bool warn)
    {
        if (reason == _lastReason) return;
        _lastReason = reason;
        if (warn) Mod.Warn(reason);
        else Mod.Log(reason);
    }
}
