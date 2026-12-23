using Il2CppScheduleOne.Interaction;
using UnityEngine;

namespace Based.Runtime;

internal static class Interactions
{
    // Adds the game's interaction prompt to an object. From game 0.4.8 on, its Awake reads a text that only objects
    // authored in the editor carry and throws on one added at runtime, which leaves the component switched off and the
    // prompt dead. Switching it on again runs the rest of its setup; the caller sets the text with SetMessage.
    internal static InteractableObject AddInteraction(this GameObject target)
    {
        var interaction = target.AddComponent<InteractableObject>();
        if (!interaction.enabled)
        {
            interaction.enabled = true;
            Mod.Log("Interaction on '" + target.name + "' switched back on after its Awake failed.");
        }
        return interaction;
    }
}
