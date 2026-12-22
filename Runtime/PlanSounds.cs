using UnityEngine;

namespace Based.Runtime;

// What the build board sounds like: the game's own card, page and cardboard clips, at the player's effects volume.
internal static class PlanSounds
{
    private const float BaseVolume = .5f;
    private static readonly Dictionary<string, (string[] Clips, float Volume)> Sounds = new(StringComparer.Ordinal)
    {
        ["photo"] = (new[] { "Playing card deal 1", "Playing card deal 2", "Playing card deal 3", "Playing card deal 4" }, .7f),
        ["page"] = (new[] { "Page flip" }, .8f),
        ["colour"] = (new[] { "Playing card flip" }, .9f),
        ["tape"] = (new[] { "Cardboard impact 1", "Cardboard impact 2", "Cardboard impact 3" }, .8f),
        ["stamp"] = (new[] { "Single_Cardboard_Box_Hit_01" }, 1f)
    };
    private static AudioSource? _source;
    private static int _turn;

    // False for a name the board does not know. A clip that is not loaded stays silent and GameSound warns about it.
    internal static bool Play(string? name)
    {
        if (name == null || !Sounds.TryGetValue(name, out var sound))
        {
            Mod.Warn("The build board asked for an unknown sound: '" + name + "'.");
            return false;
        }
        var clip = GameSound.Find(sound.Clips[_turn++ % sound.Clips.Length]);
        if (clip == null) return true;
        var source = Source();
        source.pitch = UnityEngine.Random.Range(.95f, 1.05f);
        source.PlayOneShot(clip, sound.Volume);
        Mod.Log("Build board sound: " + name + ".");
        return true;
    }

    private static AudioSource Source()
    {
        if (_source != null) return _source;
        var holder = new GameObject("Based.PlanSounds");
        UnityEngine.Object.DontDestroyOnLoad(holder);
        _source = holder.AddComponent<AudioSource>();
        _source.playOnAwake = false;
        _source.spatialBlend = 0f;
        GameSound.Adopt(_source, BaseVolume);
        return _source;
    }
}
