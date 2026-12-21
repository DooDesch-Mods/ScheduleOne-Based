using Based.Core;
using Based.Runtime;

namespace Based.Content.MotelRoom;

// The Vigil trips: the tally path to the entrance, the Vance world (trips 1 to 3 and the choice) and the waking up.
internal static class VanceTrips
{
    internal static void Listen() { }

    internal static void Tick() { }

    internal static void SleepEnded() { }

    internal static void Reset() { }

    internal static string Describe() => "trip: nothing yet";

#if DEBUG
    internal static string Debug(List<string> args) => Describe();
#endif
}
