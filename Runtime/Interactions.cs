using Il2CppScheduleOne.Core.Localization;
using Il2CppScheduleOne.Interaction;
using UnityEngine;

namespace Based.Runtime;

internal static class Interactions
{
    // Awake reads the serialized message before the caller can set the prompt.
    // Leave inactive parents and objects inactive, including prompts enabled later by the story.
    internal static InteractableObject AddInteraction(this GameObject target)
    {
        bool suspend = target.activeInHierarchy;
        if (suspend) target.SetActive(false);
        InteractableObject interaction;
        try
        {
            interaction = target.AddComponent<InteractableObject>();
            interaction._defaultMessage = new LocalizableString();
            interaction._defaultMessage.SetNonLocalizedString(string.Empty);
        }
        finally
        {
            if (suspend) target.SetActive(true);
        }
        if (!interaction.enabled) Mod.Warn("Interaction on '" + target.name + "' is disabled after setup.");
        return interaction;
    }
}
