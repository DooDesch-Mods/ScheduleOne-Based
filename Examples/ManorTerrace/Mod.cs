using Based;
using MapExpansions;
using MelonLoader;

[assembly: MelonInfo(typeof(ManorTerrace.Mod), "Manor Terrace", "1.0.0", "DooDesch")]
[assembly: MelonGame("TVGS", "Schedule I")]
[assembly: MelonAdditionalDependencies("Based", "MapExpansions")]

namespace ManorTerrace;

public sealed class Mod : MelonMod
{
    public override void OnInitializeMelon()
    {
        // First the world, then the plan that sells it.
        if (!MapExpansionsApi.Register(TerraceWorld.Create()))
        {
            LoggerInstance.Error("MapExpansions refused the terrace; its log lines name the reason.");
            return;
        }
        BasedApi.Properties.Register(TerracePlan.Create());

        // Based switches the world by itself. This is the place for whatever only your mod can do, such as opening a wall
        // or a navigation barrier you put up yourself.
        BasedApi.Properties.BuildChanged += build =>
        {
            if (build.PlanId == TerracePlan.Id) LoggerInstance.Msg($"{build.BuildId}: {build.Stage}, phase {build.Phase}, night {build.NightsDone} of {build.Nights}.");
        };
    }
}
