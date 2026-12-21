using Based.Core;
using Based.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The small noises of Mr. Vance's hangouts, built from shaped noise once and played from one source: his breathing and
// smacking, the snore, chewing, the crack of a toenail, a lick, a spit and the scrape of his spoon. No sound files ship for them.
internal static class VanceSounds
{
    internal enum Kind { Breath, Smack, Snore, Chew, Crack, Lick, Spit, Scrape }

    private const int Rate = 22050;
    private static readonly Dictionary<Kind, AudioClip?> Clips = new();
    private static AudioSource? _flat;
    private static AudioSource? _ear;
    private static AudioSource? _snore;

    /// <summary>Plays a noise flat at the camera; false when the clip could not be built or played.</summary>
    internal static bool Play(Kind kind, float volume = .7f)
    {
        try
        {
            var clip = ClipOf(kind);
            if (clip == null) return false;
            if (_flat == null)
            {
                var holder = new GameObject("Based_VanceSounds");
                Object.DontDestroyOnLoad(holder);
                _flat = holder.AddComponent<AudioSource>();
                _flat.spatialBlend = 0f;
                _flat.playOnAwake = false;
                GameSound.Adopt(_flat, 1f);
            }
            _flat.PlayOneShot(clip, volume);
            Mod.Log("Vance sounds: " + kind + " played (" + clip.length.ToString("0.00") + " s).");
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Vance sounds: " + kind + " could not be played: " + error);
            return false;
        }
    }

    /// <summary>Plays a noise at one ear (-1 left, 1 right), clear of whatever dulls the world's sound.</summary>
    internal static bool Ear(Kind kind, float side, float volume)
    {
        try
        {
            var clip = ClipOf(kind);
            if (clip == null) return false;
            if (_ear == null)
            {
                var holder = new GameObject("Based_VanceEar");
                Object.DontDestroyOnLoad(holder);
                _ear = holder.AddComponent<AudioSource>();
                _ear.spatialBlend = 0f;
                _ear.playOnAwake = false;
                _ear.bypassListenerEffects = true;
                GameSound.Adopt(_ear, 1f);
            }
            _ear.panStereo = side;
            _ear.PlayOneShot(clip, volume);
            Mod.Log("Vance sounds: " + kind + " played at the " + (side < 0f ? "left" : "right") + " ear.");
            return true;
        }
        catch (Exception error)
        {
            Mod.Error("Vance sounds: " + kind + " could not be played at the ear: " + error);
            return false;
        }
    }

    /// <summary>Starts or stops the snore loop at a place in the world; the source follows the given point.</summary>
    internal static void Snore(bool on, Vector3 at)
    {
        try
        {
            if (!on)
            {
                if (_snore != null && _snore.isPlaying) _snore.Stop();
                return;
            }
            var clip = ClipOf(Kind.Snore);
            if (clip == null) return;
            if (_snore == null)
            {
                var holder = new GameObject("Based_VanceSnore");
                Object.DontDestroyOnLoad(holder);
                _snore = holder.AddComponent<AudioSource>();
                _snore.clip = clip;
                _snore.loop = true;
                _snore.playOnAwake = false;
                _snore.spatialBlend = 1f;
                _snore.rolloffMode = AudioRolloffMode.Linear;
                _snore.minDistance = 1.5f;
                _snore.maxDistance = 14f;
                GameSound.Adopt(_snore, .8f);
            }
            _snore.transform.position = at;
            if (!_snore.isPlaying)
            {
                _snore.Play();
                Mod.Log("Vance sounds: the snore loop starts at " + at + ".");
            }
        }
        catch (Exception error) { Mod.Error("Vance sounds: the snore could not be played: " + error); }
    }

    internal static void Reset()
    {
        if (_snore != null) Object.Destroy(_snore.gameObject);
        if (_flat != null) Object.Destroy(_flat.gameObject);
        if (_ear != null) Object.Destroy(_ear.gameObject);
        _snore = null;
        _flat = null;
        _ear = null;
    }

    private static AudioClip? ClipOf(Kind kind)
    {
        if (Clips.TryGetValue(kind, out var known) && known != null) return known;
        AudioClip? built = null;
        try { built = Build(kind); }
        catch (Exception error) { Mod.Error("Vance sounds: " + kind + " could not be built: " + error); }
        Clips[kind] = built;
        return built;
    }

    private static AudioClip Build(Kind kind)
    {
        var rng = new System.Random(1994 + (int)kind);
        float Noise() => (float)(rng.NextDouble() * 2.0 - 1.0);
        float low = 0f, low2 = 0f;
        float Lp(float x, float k) { low += (x - low) * k; return low; }
        float Lp2(float x, float k) { low2 += (x - low2) * k; return low2; }
        float length;
        Func<float, float> sample;
        switch (kind)
        {
            case Kind.Breath:
                length = 2.6f;
                // A wet in-breath and a longer rasp out.
                sample = t =>
                {
                    float inhale = t < 1f ? Mathf.Sin(t * Mathf.PI) : 0f;
                    float exhale = t >= 1.1f && t < 2.5f ? Mathf.Sin((t - 1.1f) / 1.4f * Mathf.PI) * .8f : 0f;
                    float rattle = .75f + .25f * Mathf.Sin(t * 41f);
                    return Lp(Noise(), .22f) * (inhale + exhale) * rattle * 1.4f;
                };
                break;
            case Kind.Smack:
                length = .34f;
                sample = t =>
                {
                    float pop1 = t < .07f ? Mathf.Exp(-t * 70f) : 0f;
                    float pop2 = t >= .16f && t < .3f ? Mathf.Exp(-(t - .16f) * 60f) : 0f;
                    float click = Mathf.Sin(t * 2f * Mathf.PI * (380f - t * 600f)) * (pop1 + pop2);
                    return (Lp(Noise(), .5f) * .5f + click) * (pop1 + pop2) * 1.2f;
                };
                break;
            case Kind.Snore:
                length = 3.6f;
                // A buzzing rasp on the way in, a soft huff on the way out, repeated every 3.6 s.
                sample = t =>
                {
                    float inhale = t < 1.5f ? Mathf.Sin(t / 1.5f * Mathf.PI) : 0f;
                    float exhale = t >= 1.9f && t < 3.2f ? Mathf.Sin((t - 1.9f) / 1.3f * Mathf.PI) * .55f : 0f;
                    float saw = (t * 74f) % 1f * 2f - 1f;
                    float flutter = .55f + .45f * Mathf.Sin(t * 2f * Mathf.PI * 27f);
                    return (saw * .45f + Lp(Noise(), .15f) * .7f) * flutter * inhale + Lp2(Noise(), .1f) * exhale;
                };
                break;
            case Kind.Chew:
                length = 1.6f;
                sample = t =>
                {
                    float phase = t * 3.2f % 1f;
                    float bite = phase < .35f ? Mathf.Exp(-phase * 12f) : 0f;
                    float grind = .5f + .5f * Mathf.Sin(t * 90f);
                    return (Lp(Noise(), .35f) * grind + Noise() * .25f * Mathf.Exp(-phase * 30f)) * bite * 1.5f;
                };
                break;
            case Kind.Crack:
                length = .16f;
                sample = t =>
                {
                    float env = Mathf.Exp(-t * 55f);
                    return (Noise() * .7f + Mathf.Sin(t * 2f * Mathf.PI * 1700f) * .5f) * env;
                };
                break;
            case Kind.Lick:
                length = 1.1f;
                sample = t =>
                {
                    float env = Mathf.Sin(Mathf.Clamp01(t / 1.1f) * Mathf.PI);
                    float wet = .55f + .45f * Mathf.Sin(t * 2f * Mathf.PI * 9f);
                    return Lp(Noise(), .3f) * env * wet * 1.3f;
                };
                break;
            case Kind.Spit:
                length = .32f;
                sample = t =>
                {
                    float burst = t < .12f ? 1f : 0f;
                    float plop = t >= .15f ? Mathf.Exp(-(t - .15f) * 45f) * Mathf.Sin(t * 2f * Mathf.PI * (260f - (t - .15f) * 400f)) : 0f;
                    return Noise() * burst * Mathf.Exp(-t * 20f) * .6f + plop * .9f;
                };
                break;
            default:
                length = .9f;
                // A spoon dragged over stone: a rough band with a thin ring on top, in three strokes.
                sample = t =>
                {
                    float stroke = t * 3.3f % 1f;
                    float env = Mathf.Sin(stroke * Mathf.PI) * (t < .9f ? 1f : 0f);
                    float rough = Noise() - Lp(Noise(), .6f);
                    return (rough * .5f + Mathf.Sin(t * 2f * Mathf.PI * 2300f) * .08f) * env;
                };
                break;
        }
        int count = (int)(Rate * length);
        var data = new float[count];
        float peak = .0001f;
        for (int i = 0; i < count; i++)
        {
            data[i] = sample(i / (float)Rate);
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }
        float gain = .8f / peak;
        for (int i = 0; i < count; i++) data[i] *= gain;
        var clip = AudioClip.Create("Based_Vance" + kind, count, 1, Rate, false);
        clip.SetData(new Il2CppStructArray<float>(data), 0);
        clip.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        return clip;
    }
}
