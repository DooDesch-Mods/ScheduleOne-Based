using Based.Content.MotelRoom;
using Based.Core;

namespace Based.Content.Sewer;

// The weight of an order for the sewer office on the buyer's screen: the stamp comes down on the paper, and a build
// answers with a rumble from below.
internal static class SewerOrder
{
    internal static void Listen() => Runtime.Payments.PurchaseApplied += Stamp;

    private static void Stamp(PurchaseCommand command)
    {
        if (command.BaseId != SewerDefinition.BaseId) return;
        Mod.Log("Sewer order: the stamp lands on " + command.UpgradeId + " (" + command.Kind + ").");
        VanceJuice.Sound(null, 1f, VanceSounds.Kind.Thud, 1.15f);
        VanceJuice.Kick(2.2f);
        VanceJuice.Punch(-2.5f);
        if (command.Kind != PurchaseKind.Construction) return;
        VanceJuice.After(.55f, "the rumble after an order", () =>
        {
            VanceJuice.Sound(null, .55f, VanceSounds.Kind.Boom, .6f);
            VanceJuice.Shake(.35f);
        });
    }
}
