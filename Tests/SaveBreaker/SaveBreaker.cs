using MelonLoader;
using S1API.Internal.Abstraction;
using S1API.Saveables;

[assembly: MelonInfo(typeof(SaveBreaker.Entry), "AaaSaveBreaker", "1.0.0", "DooDesch")]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace SaveBreaker;

// Test-only mod: a BeforeBaseGame saveable that throws while S1API loads it. The assembly name sorts before Based,
// so S1API 3.3.0-beta.2 and older stop the saveable load loop here and never reach BasedSave.
public sealed class Entry : MelonMod
{
    public override void OnInitializeMelon() => LoggerInstance.Warning("AaaSaveBreaker loaded: the next save with a Modded/Saveables/AaaBreakingSave folder fails to load.");
}

public sealed class AaaBreakingSave : Saveable
{
    [SaveableField("breaker")] private string? _value = "x";
    public override SaveableLoadOrder LoadOrder => SaveableLoadOrder.BeforeBaseGame;

    protected override void OnLoaded()
    {
        MelonLogger.Warning("AaaBreakingSave.OnLoaded throws on purpose.");
        throw new System.InvalidOperationException("AaaBreakingSave test failure");
    }
}
