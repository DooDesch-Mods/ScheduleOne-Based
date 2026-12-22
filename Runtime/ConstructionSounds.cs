using System.Collections.Generic;
using System.Linq;
using Il2CppScheduleOne.Audio;
using Il2CppScheduleOne.Core.Audio;
using Il2CppScheduleOne.DevUtilities;
using UnityEngine;

namespace Based.Runtime;

/// <summary>What a night of work sounds like the next morning. Of two on one morning the later one in this list plays.</summary>
internal enum WorkSound
{
    /// <summary>No news to hear.</summary>
    None,
    /// <summary>A night that only held the site together, such as one lost to rain.</summary>
    Plain,
    /// <summary>The lighter trades: spray cans, hinges, the light goes on.</summary>
    Interior,
    /// <summary>Nails and beams; every phase without a sound of its own.</summary>
    Frame,
    /// <summary>A wall gives way or ground is dug out.</summary>
    Breach,
    /// <summary>The build is finished.</summary>
    Finished
}

// A short piece of site noise the morning a night moved the construction on, put together from the game's own clips. It
// plays once, for the player's ears only.
internal static class ConstructionSounds
{
    // Pan runs from -1 (left) to 1 (right), At is in seconds.
    private readonly record struct Hit(string Clip, float At, float Volume = 1f, float Pitch = 1f, float Pan = 0f);

    private const float BaseVolume = .55f, InteriorGain = 1.7f, FrameGain = 1.2f;
    // The audio thread needs the whole piece ahead of its first hit.
    private const float Lead = .1f;
    // Tools never strike twice alike.
    private const float PitchSpread = .03f;
    private const string Hammer = "Generic smooth hammer impact ", Wood = "Wood impact ", Box = "Cardboard impact ";

    private static readonly Dictionary<WorkSound, Hit[]> Pieces = new()
    {
        [WorkSound.Plain] = new Hit[]
        {
            new(Hammer + 1, 0f), new(Hammer + 2, .32f), new(Hammer + 3, .62f), new(Wood + 1, 1.15f),
            new(Hammer + 2, 1.6f), new(Hammer + 1, 1.88f), new(Wood + 2, 2.35f)
        },
        // Three swings of the big hammer, then the wall falls and rubble trickles after it.
        [WorkSound.Breach] = new Hit[]
        {
            new("punch_whoosh_11", 0f, .8f, .75f, -.2f), new(Wood + 3, .2f, .55f, .72f, -.2f),
            new("Metal impact 3", .2f, .35f, .7f), new(Box + 1, .3f, .5f, .9f, .3f),
            new("punch_whoosh_11", .62f, .8f, .75f, -.2f), new(Wood + 3, .82f, .7f, .68f, -.1f),
            new("Metal impact 3", .82f, .35f, .7f), new(Box + 2, .92f, .5f, .9f, .3f),
            new("punch_whoosh_11", 1.24f, .8f, .75f, -.2f), new(Wood + 3, 1.44f, .85f, .64f),
            new("Metal impact 3", 1.44f, .35f, .7f), new(Box + 3, 1.54f, .5f, .9f, .3f),
            new(Wood + 2, 2.05f, 1f, .5f), new(Wood + 3, 2.09f, .8f, .6f, -.4f), new(Box + 1, 2.12f, .9f, .7f, .4f),
            new(Box + 2, 2.3f, .8f, .8f, -.5f), new("Wood3", 2.45f, .9f, .8f, .5f), new(Box + 3, 2.55f, .6f, 1f, .2f),
            new("Wood1", 2.72f, .8f, 1f, -.3f), new("Wood4", 2.9f, .6f, 1.2f, .5f),
            new("Concrete1", 3.05f, 1f, 1.1f, -.5f), new("Concrete4", 3.25f, 1f, 1.2f, .3f)
        },
        // Three nails from left to right, each driven home in three harder hits, then a beam drops into place.
        [WorkSound.Frame] = Nails().Concat(new Hit[]
        {
            new("punch_whoosh_07", 2.18f, .7f * FrameGain, .8f, .2f), new(Wood + 2, 2.4f, FrameGain, .82f),
            new("Metal impact 2", 2.42f, .35f * FrameGain, .8f, .3f), new(Wood + 1, 2.62f, .4f * FrameGain, 1.1f, .3f),
            new(Hammer + 3, 2.95f, .8f * FrameGain, 1.15f, .1f)
        }).ToArray(),
        [WorkSound.Interior] = new Hit[]
        {
            new(Hammer + 1, 0f, .45f * InteriorGain, 1.2f, -.4f), new(Hammer + 2, .16f, .55f * InteriorGain, 1.25f, -.4f),
            new(Hammer + 3, .32f, .65f * InteriorGain, 1.3f, -.4f), new("Spray 1", .7f, .9f * InteriorGain, .95f, .5f),
            new("Spray 2", .95f, .9f * InteriorGain, 1f, .5f), new("Spray 3", 1.2f, InteriorGain, 1.08f, .5f),
            new(Hammer + 2, 1.6f, .5f * InteriorGain, 1.25f, .1f), new(Hammer + 3, 1.76f, .6f * InteriorGain, 1.3f, .1f),
            new("Metal Squeak", 2.05f, .6f * InteriorGain, .9f, -.3f), new(Wood + 1, 2.4f, .45f * InteriorGain, 1.25f, -.3f),
            new("Light switch on", 2.85f, InteriorGain), new("Oven ding", 2.92f, .9f * InteriorGain)
        },
        // Hammers that speed up, a breath of silence, the last blow and the good news.
        [WorkSound.Finished] = Roll().Concat(new Hit[]
        {
            new("punch_whoosh_11", 1.98f, 1f, .7f), new(Wood + 2, 2.2f, 1f, .6f), new(Hammer + 3, 2.2f, .9f, .9f),
            new("Metal impact 3", 2.21f, .6f, .7f), new("success_elegant_19", 2.42f, .75f), new("Cork pop", 2.62f, .8f, 1f, .3f),
            new(Box + 2, 2.9f, .35f, 1.2f, -.4f)
        }).ToArray()
    };

    // Every hit has its own source, because pitch and pan belong to the source and hits overlap.
    private static readonly List<AudioSource> Sources = new();
    private static readonly Dictionary<string, AudioClip> Clips = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Missing = new(StringComparer.Ordinal);
    private static GameObject? _holder;
    private static float _ends;

    internal static bool Playing => Time.unscaledTime < _ends;

    private static IEnumerable<Hit> Nails()
    {
        float[] starts = { 0f, .78f, 1.5f }, volumes = { .5f, .75f, 1f }, pitches = { .94f, 1f, 1.08f };
        for (int nail = 0; nail < starts.Length; nail++)
            for (int hit = 0; hit < volumes.Length; hit++)
                yield return new Hit(Hammer + ((nail + hit) % 3 + 1), starts[nail] + .2f * hit, volumes[hit] * FrameGain, pitches[hit] + .03f * nail, -.6f + .6f * nail);
    }

    private static IEnumerable<Hit> Roll()
    {
        const float Length = 1.75f;
        float at = 0f, gap = .3f;
        for (int i = 0; at < Length; i++)
        {
            yield return new Hit(Hammer + (i % 3 + 1), at, .35f + .35f * at / Length, .92f + .28f * at / Length, i % 2 == 0 ? -.5f : .5f);
            at += gap;
            gap = Mathf.Max(.075f, gap * .84f);
        }
    }

    internal static void Reset()
    {
        foreach (var source in Sources)
            if (source != null) source.Stop();
        _ends = 0f;
    }

    internal static void Play(WorkSound sound)
    {
        if (sound == WorkSound.None) return;
        var piece = Pieces[sound];
        Load(piece);
        Reset();
        float volume = BaseVolume * Singleton<AudioManager>.Instance.GetVolume(EAudioType.FX);
        double start = UnityEngine.AudioSettings.dspTime + Lead;
        _ends = Time.unscaledTime + Lead + piece.Max(h => h.At) + .8f;
        int played = 0;
        foreach (var hit in piece)
        {
            if (!Clips.TryGetValue(hit.Clip, out var clip)) continue;
            var source = Source(played++);
            source.clip = clip;
            source.volume = volume * hit.Volume;
            source.pitch = hit.Pitch * (hit.Clip.Contains("impact") ? UnityEngine.Random.Range(1f - PitchSpread, 1f + PitchSpread) : 1f);
            source.panStereo = hit.Pan;
            source.PlayScheduled(start + hit.At);
        }
        Mod.Log("Morning construction sound " + sound + " started with " + played + " of " + piece.Length + " hits.");
    }

#if DEBUG
    /// <summary>The strongest signal the piece puts out right now, and how many of its hits are playing or still to come.</summary>
    internal static string Report()
    {
        float peak = 0f;
        var data = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>(1024);
        foreach (var source in Sources)
        {
            if (source == null || !source.isPlaying) continue;
            source.GetOutputData(data, 0);
            for (int i = 0; i < data.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }
        return "morning sound peak " + peak.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + ", " + Sources.Count(s => s != null && s.isPlaying) + " hits playing or due";
    }
#endif

    // One pass over the loaded clips finds all that are not known yet.
    private static void Load(Hit[] piece)
    {
        var wanted = piece.Select(h => h.Clip).Where(n => !Clips.TryGetValue(n, out var known) || known == null).ToHashSet();
        if (wanted.Count == 0) return;
        foreach (string name in wanted) Clips.Remove(name);
        foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
            if (clip != null && wanted.Contains(clip.name)) Clips[clip.name] = clip;
        var missing = wanted.Where(n => !Clips.ContainsKey(n) && Missing.Add(n)).ToArray();
        if (missing.Length > 0) Mod.Warn("Morning construction sound plays without: " + string.Join(", ", missing));
    }

    private static AudioSource Source(int index)
    {
        if (_holder == null)
        {
            _holder = new GameObject("Based.MorningWork");
            UnityEngine.Object.DontDestroyOnLoad(_holder);
            Sources.Clear();
        }
        while (Sources.Count <= index)
        {
            var source = _holder.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.outputAudioMixerGroup = Singleton<AudioManager>.Instance.MainGameMixer;
            Sources.Add(source);
        }
        return Sources[index];
    }
}
