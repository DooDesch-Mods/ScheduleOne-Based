using Based.Core;
using Based.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.MotelRoom;

// The small noises of Mr. Vance's hangouts, built from shaped noise once and played from one source: his breathing and
// smacking, the snore, chewing, the crack of a toenail, a lick, a spit and the scrape of his spoon, and the heavy ones
// under the big moments (VanceJuice): a thud, a boom, a gulp, a rise, a gasp, a squelch and the note of a find. No sound
// files ship for them.
internal static class VanceSounds
{
    internal enum Kind { Breath, Smack, Snore, Chew, Crack, Lick, Spit, Scrape, Thud, Boom, Gulp, Rise, Gasp, Squelch, Find }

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

    /// <summary>The noise as a clip, built on first use; null (with an error in the log) when it could not be built.</summary>
    internal static AudioClip? ClipOf(Kind kind)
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
            case Kind.Thud:
                length = .55f;
                // A fist on a wall from the other side: a falling low note under a short dull knock.
                sample = t =>
                {
                    float body = Mathf.Sin(2f * Mathf.PI * (34f * t + 52f * (1f - Mathf.Exp(-t * 16f)) / 16f)) * Mathf.Exp(-t * 9f);
                    return body + Lp(Noise(), .12f) * Mathf.Exp(-t * 38f) * 1.6f;
                };
                break;
            case Kind.Boom:
                length = 2.4f;
                // The low note of a collapse, with rubble rolling out behind it.
                sample = t =>
                {
                    float body = Mathf.Sin(2f * Mathf.PI * (27f * t + 60f * (1f - Mathf.Exp(-t * 9f)) / 9f)) * Mathf.Exp(-t * 2.4f);
                    float front = Lp(Noise(), .35f) * Mathf.Exp(-t * 13f) * 1.3f;
                    float roll = Lp2(Noise(), .045f) * Mathf.Exp(-t * 1.9f) * (1.6f + 1.2f * Mathf.Sin(t * 31f));
                    return (float)Math.Tanh((body + front + roll) * 1.5f);
                };
                break;
            case Kind.Gulp:
                length = .42f;
                // The throat closes, then the swallow drops.
                sample = t =>
                {
                    float open = t < .07f ? Mathf.Exp(-t * 55f) : 0f;
                    float drop = t >= .09f ? Mathf.Exp(-(t - .09f) * 13f) * Mathf.Clamp01((t - .09f) * 90f) : 0f;
                    float tone = Mathf.Sin(2f * Mathf.PI * (t * 118f + 9f * Mathf.Exp(-t * 14f)));
                    return tone * drop + Lp(Noise(), .28f) * (open * 1.2f + drop * .35f);
                };
                break;
            case Kind.Rise:
                length = 2.4f;
                // Air sucked in ever faster over a climbing pair of notes that beat against each other; it ends in a hard cut.
                sample = t =>
                {
                    float k = t / 2.4f, swell = k * k * k;
                    float climb = 2f * Mathf.PI * (48f * t + 70f * t * t / 2.4f);
                    float tones = Mathf.Sin(climb) * .5f + Mathf.Sin(climb * 1.06f) * .5f;
                    return (Lp(Noise(), .04f + .5f * k * k) * 1.5f + tones * .8f) * swell * (.7f + .3f * Mathf.Sin(t * (20f + 50f * k)));
                };
                break;
            case Kind.Gasp:
                length = 1.1f;
                // The first breath after too long: a sharp pull in, then a shaking one out.
                sample = t =>
                {
                    float pull = t < .5f ? Mathf.Pow(t / .5f, 1.6f) : 0f;
                    float push = t >= .58f ? Mathf.Sin((t - .58f) / .52f * Mathf.PI) * .45f * (.7f + .3f * Mathf.Sin(t * 60f)) : 0f;
                    float throat = Mathf.Sin(2f * Mathf.PI * (260f * t + 180f * t * t)) * .16f;
                    return (Noise() - Lp(Noise(), .18f)) * pull * .5f + throat * pull + Lp2(Noise(), .2f) * push * 1.6f;
                };
                break;
            case Kind.Squelch:
                length = .5f;
                sample = t =>
                {
                    float phase = t * 11f % 1f;
                    float wet = Mathf.Exp(-phase * 7f) * Mathf.Exp(-t * 5f);
                    return (Lp(Noise(), .3f) * 1.4f + Mathf.Sin(2f * Mathf.PI * t * (210f - 260f * t)) * .5f) * wet;
                };
                break;
            case Kind.Find:
                length = 1.2f;
                // Two low struck notes a little out of tune, over the thump of something heavy put down.
                sample = t =>
                {
                    float Struck(float at, float f) => t < at ? 0f : Mathf.Exp(-(t - at) * 5f) * (Mathf.Sin(2f * Mathf.PI * f * (t - at)) + .45f * Mathf.Sin(2f * Mathf.PI * f * 2.76f * (t - at)) * Mathf.Exp(-(t - at) * 9f) + .3f * Mathf.Sin(2f * Mathf.PI * f * 1.012f * (t - at)));
                    return Struck(0f, 196f) * .7f + Struck(.11f, 293f) * .8f + Mathf.Sin(2f * Mathf.PI * 52f * t) * Mathf.Exp(-t * 16f) * 1.1f;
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
