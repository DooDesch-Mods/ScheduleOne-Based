#if DEBUG
using System.Globalization;
using Based.Content.MotelRoom;
using Il2CppScheduleOne.Building;
using UnityEngine;
using Object = UnityEngine.Object;
using NativeRegistry = Il2CppScheduleOne.Registry;

namespace Based.Content.Barn;

// "baseddiag offering ...": the offering and its decor without waiting for a harvest and a night.
internal static class OfferingDebug
{
    internal static string Run(List<string> args)
    {
        string what = args.Count > 1 ? args[1] : "status";
        bool on = args.Count > 2 && args[^1] is "on" or "1";
        switch (what)
        {
            case "status":
                break;
            case "come":
                BarnOffering.Force = on;
                break;
            case "talk":
                BarnOffering.DebugTalk();
                break;
            case "break":
                BarnOffering.DebugBreak();
                break;
            case "go":
                return "begun " + VanceTrips.BeginOffering("debug", args.Count > 2 && args[2] == "again") + ", " + BarnOfferingTrip.Describe();
            case "hold":
                BarnOfferingTrip.Hold(args.Count > 2 && args[2] != "off" ? F(args[2]) : -1f);
                return BarnOfferingTrip.Describe();
            case "fact":
                if (args.Count < 4) throw new ArgumentException("baseddiag offering fact <harvest|day> <value>");
                VanceStory.HostSet(args[2] == "harvest" ? BarnOffering.HarvestFact : BarnOffering.OfferDayFact, int.Parse(args[3], CultureInfo.InvariantCulture), "debug");
                break;
            case "hang":
                if (args.Count < 8) throw new ArgumentException("baseddiag offering hang <x> <y> <z> <towards x> <y> <z>");
                return Hang(new Vector3(F(args[2]), F(args[3]), F(args[4])), new Vector3(F(args[5]), F(args[6]), F(args[7])));
            case "light":
                int count = 0;
                foreach (var stand in Object.FindObjectsOfType<Il2CppScheduleOne.EntityFramework.ToggleableItem>())
                {
                    if (stand.ItemInstance == null || stand.ItemInstance.ID != BarnDecor.StandId) continue;
                    if (on) stand.TurnOn(); else stand.TurnOff();
                    count++;
                }
                return count + " stand(s) switched, " + BarnDecor.Describe();
            case "lying":
                VanceTripSleepwalkers.Preview = VanceTripSleepwalkers.PreviewLying = on;
                return "a lying body is shown: " + on;
            default:
                throw new ArgumentException("baseddiag offering [status|come on/off|talk|break|go [again]|hold <second>/off|fact <harvest|day> <value>|hang <from> <towards>|light on/off|lying on/off]");
        }
        return BarnOffering.Describe() + " | " + BarnOfferingTrip.Describe() + " | " + BarnDecor.Describe() + " | " + BarnBreadJournal.Describe();
    }

    private static float F(string text) => float.Parse(text, CultureInfo.InvariantCulture);

    // Hangs a cross on the first wall of a property that a ray meets.
    private static string Hang(Vector3 from, Vector3 towards)
    {
        foreach (var hit in Physics.RaycastAll(from, (towards - from).normalized, 20f, ~0, QueryTriggerInteraction.Collide).OrderBy(h => h.distance))
        {
            var surface = hit.collider.GetComponentInParent<Surface>();
            if (surface == null) continue;
            var turn = Quaternion.LookRotation(hit.normal, Vector3.up);
            var placed = BuildManager.Instance.CreateSurfaceItem(NativeRegistry.GetItem(BarnDecor.CrossId).GetDefaultInstance(1), surface,
                surface.transform.InverseTransformPoint(hit.point), Quaternion.Inverse(surface.transform.rotation) * turn, Il2Cpp.GUIDManager.GenerateUniqueGUID().ToString());
            return "cross placed at " + (placed != null ? BreadDebug.At(placed.transform.position) + " facing " + BreadDebug.At(placed.transform.forward) : "nowhere");
        }
        return "no wall for a cross from " + from + " towards " + towards;
    }
}
#endif
