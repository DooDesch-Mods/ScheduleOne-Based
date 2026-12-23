using System.Collections.Generic;
using System.Linq;
using Il2CppScheduleOne.Audio;
using Il2CppScheduleOne.Core.Audio;
using Il2CppScheduleOne.DevUtilities;
using UnityEngine;

namespace Based.Runtime;

/// <summary>
/// Sounds of the game by name, and the game's volume for this mod's own audio sources: a bare Unity source ignores the
/// player's sound sliders, so every source is routed through the game's mixer and scaled by its effects volume.
/// </summary>
internal static class GameSound
{
    private const float Refresh = .5f;
    private static readonly Dictionary<string, AudioClip> Clips = new(System.StringComparer.Ordinal);
    private static readonly List<(AudioSource Source, float Volume)> Sources = new();
    private static float _next;

    /// <summary>A clip the loaded scene uses, by the game's own name; null (with a warning) when it is not loaded.</summary>
    internal static AudioClip? Find(string name)
    {
        if (Clips.TryGetValue(name, out var known) && known != null) return known;
        var clip = Resources.FindObjectsOfTypeAll<AudioClip>().FirstOrDefault(c => c != null && c.name == name);
        if (clip == null)
        {
            Mod.Warn("Game sound '" + name + "' is not loaded; it stays silent.");
            return null;
        }
        Clips[name] = clip;
        return clip;
    }

    /// <summary>Routes a source through the game's mixer and keeps its volume at the given share of the effects slider.</summary>
    internal static void Adopt(AudioSource source, float volume)
    {
        if (Singleton<AudioManager>.InstanceExists) source.outputAudioMixerGroup = Singleton<AudioManager>.Instance.MainGameMixer;
        else Mod.Warn("Game sound: no audio manager, '" + source.name + "' plays at its own volume.");
        source.volume = volume * Slider();
        Sources.Add((source, volume));
    }

#if DEBUG
    /// <summary>Every source of the mod that plays now: its clip, volume, distance to the listener and the peak of its signal.</summary>
    internal static string Report()
    {
        var ear = UnityEngine.Object.FindObjectOfType<AudioListener>();
        var lines = new List<string>();
        var data = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>(1024);
        foreach (var (source, _) in Sources)
        {
            if (source == null || !source.isPlaying || source.clip == null) continue;
            float peak = 0f;
            source.GetOutputData(data, 0);
            for (int i = 0; i < data.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            float away = ear != null && source.spatialBlend > 0f ? Vector3.Distance(ear.transform.position, source.transform.position) : 0f;
            lines.Add(source.clip.name + (source.loop ? " (loop)" : "") + " vol " + source.volume.ToString("0.00") + " dist " + away.ToString("0.0") + " peak " + peak.ToString("0.000"));
        }
        return "slider " + Slider().ToString("0.00") + ", playing: " + (lines.Count > 0 ? string.Join("; ", lines) : "none");
    }
#endif

    /// <summary>Gives an adopted source a new share of the slider; for a sound whose loudness follows what happens.</summary>
    internal static void Drive(AudioSource source, float volume)
    {
        source.volume = volume * Slider();
        for (int i = 0; i < Sources.Count; i++)
        {
            if (Sources[i].Source != source) continue;
            Sources[i] = (source, volume);
            return;
        }
    }

    private static float Slider() => Singleton<AudioManager>.InstanceExists ? Singleton<AudioManager>.Instance.GetVolume(EAudioType.FX) : 1f;

    internal static void Tick()
    {
        if (Sources.Count == 0 || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + Refresh;
        float slider = Slider();
        for (int i = Sources.Count - 1; i >= 0; i--)
        {
            var (source, volume) = Sources[i];
            if (source == null) Sources.RemoveAt(i);
            else source.volume = volume * slider;
        }
    }
}
