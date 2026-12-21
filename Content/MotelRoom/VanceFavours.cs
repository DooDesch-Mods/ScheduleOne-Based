using Based.Core;
using Based.Runtime;

namespace Based.Content.MotelRoom;

// The favours: his toenails, the letters from 1994, the harvest in the west arm, the trash bags and the tooth.
internal static class VanceFavours
{
    internal static void Listen() { }

    internal static void Tick() { }

    internal static void SleepEnded() { }

    internal static void Reset() { }

    internal static string Describe() => "favour: nothing yet";

#if DEBUG
    internal static string Debug(List<string> args) => Describe();
#endif
}
