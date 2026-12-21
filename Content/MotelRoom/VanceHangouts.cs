using Based.Core;
using Based.Runtime;

namespace Based.Content.MotelRoom;

// The night talks on Mr. Vance's mattress ("Sit with him"), his daily gift and the escalating hints of a due talk.
internal static class VanceHangouts
{
    internal static void Listen() { }

    internal static void Tick() { }

    internal static void SleepEnded() { }

    internal static void Reset() { }

    internal static string Describe() => "hangout: nothing yet";

#if DEBUG
    internal static string Debug(List<string> args) => Describe();
#endif
}
