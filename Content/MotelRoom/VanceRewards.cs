using Based.Core;
using Based.Runtime;

namespace Based.Content.MotelRoom;

// The chapter rewards and Vigil as a ware: the double price, the customers' texts, the cheaper wares and the choice's reward.
internal static class VanceRewards
{
    internal static void Listen() { }

    internal static void Tick() { }

    internal static void SleepEnded() { }

    internal static void Reset() { }

    internal static string Describe() => "reward: nothing yet";

#if DEBUG
    internal static string Debug(List<string> args) => Describe();
#endif
}
