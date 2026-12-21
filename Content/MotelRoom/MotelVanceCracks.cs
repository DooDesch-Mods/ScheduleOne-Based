using Based.Core;
using Based.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// Mr. Vance's bones crack while he stands up and kneels down. The cracks fall on the moments his joints turn fastest in
// the baked clip (spine, neck, legs, shoulders), so they land on the jerks of the motion; kneeling down plays the same
// clip backwards, and so do its cracks. The sounds are single cracks cut from one CC0 take (Secret D bundle,
// Assets/SecretD/audio/vance_crack_<n>, see SOURCES.md there), each played with its own pitch and loudness.
internal static class MotelVanceCracks
{
    private static readonly string[] Joints = { "Spine", "Neck", "Leg", "Shoulder", "Arm", "Hips" };
    private const int MaxCracks = 5, MaxBundleSounds = 8;
    private const float MinGap = .22f;

    private static readonly List<AudioClip> Sounds = new();
    private static bool _soundsTried;
    private static AudioSource? _source;
    private static float[] _moments = Array.Empty<float>();
    private static string _motion = "";
    private static int _next, _played;
    private static bool _running;

    /// <summary>The crack times of a clip: its fastest joint moments, at least <see cref="MinGap"/> apart, in order.</summary>
    internal static float[] Moments(string[] bones, Quaternion[] rotations, int frames, float fps)
    {
        int stride = bones.Length;
        var joints = Enumerable.Range(0, stride).Where(b => Joints.Any(j => bones[b].Contains(j))).ToArray();
        if (frames < 3 || joints.Length == 0) return Array.Empty<float>();
        var speed = new float[frames];
        for (int f = 1; f < frames; f++)
            foreach (int b in joints) speed[f] += Quaternion.Angle(rotations[(f - 1) * stride + b], rotations[f * stride + b]);
        var peaks = new List<(int Frame, float Speed)>();
        for (int f = 1; f < frames - 1; f++)
            if (speed[f] > 0f && speed[f] >= speed[f - 1] && speed[f] > speed[f + 1]) peaks.Add((f, speed[f]));
        var chosen = new List<float>();
        foreach (var peak in peaks.OrderByDescending(p => p.Speed))
        {
            float at = peak.Frame / fps;
            if (chosen.All(c => Mathf.Abs(c - at) >= MinGap)) chosen.Add(at);
            if (chosen.Count == MaxCracks) break;
        }
        chosen.Sort();
        return chosen.ToArray();
    }

    /// <summary>Starts the cracks of one motion; <paramref name="moments"/> are seconds from its start.</summary>
    internal static void Begin(string motion, float[] moments, Transform at)
    {
        if (_running) End(true);
        LoadSounds();
        if (Sounds.Count == 0)
        {
            Mod.Warn("Vance bone cracks: no sound to play, " + motion + " stays silent.");
            return;
        }
        if (_source == null)
        {
            var holder = new GameObject("Based_VanceCracks");
            _source = holder.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 1f;
            _source.minDistance = 1f;
            _source.maxDistance = 12f;
            _source.rolloffMode = AudioRolloffMode.Logarithmic;
            GameSound.Adopt(_source, .8f);
        }
        _source.transform.SetParent(at, false);
        _source.transform.localPosition = Vector3.zero;
        _motion = motion;
        _moments = moments;
        _next = _played = 0;
        _running = true;
        Mod.Log("Vance bone cracks: " + moments.Length + " timed for " + motion + " at " + string.Join(", ", moments.Select(m => m.ToString("0.00")))
            + " s (" + Sounds.Count + " crack sounds).");
    }

    /// <summary>Plays the cracks that are due at <paramref name="time"/> seconds into the motion.</summary>
    internal static void Tick(float time)
    {
        if (!_running || _source == null) return;
        while (_next < _moments.Length && _moments[_next] <= time)
        {
            var clip = Sounds[UnityEngine.Random.Range(0, Sounds.Count)];
            _source.pitch = UnityEngine.Random.Range(.88f, 1.12f);
            _source.PlayOneShot(clip, UnityEngine.Random.Range(.75f, 1f));
            _next++;
            _played++;
        }
    }

    /// <summary>Ends the motion's cracks and logs how many played.</summary>
    internal static void End(bool interrupted = false)
    {
        if (!_running) return;
        _running = false;
        Mod.Log("Vance bone cracks: " + _played + " played during " + _motion + (interrupted ? " (cut short by the next motion)" : "") + ".");
    }

    internal static void Reset()
    {
        _running = false;
        if (_source != null) Object.Destroy(_source.gameObject);
        _source = null;
    }

    private static void LoadSounds()
    {
        if (_soundsTried) return;
        _soundsTried = true;
        for (int i = 1; i <= MaxBundleSounds; i++)
        {
            var clip = SecretDAssets.Audio("vance_crack_" + i);
            if (clip == null) break;
            Sounds.Add(clip);
        }
        Mod.Log("Vance bone cracks: " + Sounds.Count + " crack sound(s) from the bundle.");
    }
}
