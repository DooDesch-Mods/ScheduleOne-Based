using Based.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Based.Content.Barn;

// The sounds of the Barn's trips, computed once on another thread: a tone that climbs for ever, a bell, the heart as a bass,
// the drinking song, a hiccup, the drain of a bath and the ringing afterwards.
internal static class TripSounds
{
    private static readonly Dictionary<string, AudioClip?> Clips = new();
    private static readonly Dictionary<string, System.Threading.Tasks.Task<(float[] Data, int Rate)>> Waves = new();

    /// <summary>Beats a minute of the drinking song and of the heart under it; three beats make a bar.</summary>
    internal const float Tempo = 138f, Beat = 60f / Tempo;

    /// <summary>Has a trip's sounds computed beside the game, so nothing stutters when they are needed.</summary>
    internal static void Warm(params string[] names)
    {
        foreach (string name in names)
            if (!Clips.ContainsKey(name) && !Waves.ContainsKey(name)) Waves[name] = System.Threading.Tasks.Task.Run(() => Wave(name));
    }

    private static (float[] Data, int Rate) Wave(string name) => name switch
    {
        "endless" => Endless(), "bell" => Bell(), "heart" => Heart(), "song" => Song(), "hiccup" => Hiccup(), "ringing" => Ringing(), "drain" => Drain(), "chime" => Chime(),
        _ => SupperSounds.Wave(name) ?? throw new ArgumentException("no sound is called " + name)
    };

    internal static AudioClip? Clip(string name)
    {
        if (Clips.TryGetValue(name, out var known) && known != null) return known;
        AudioClip? clip = null;
        try
        {
            Warm(name);
            var (data, rate) = Waves[name].GetAwaiter().GetResult();
            clip = AudioClip.Create("Based_Barn_" + name, data.Length, 1, rate, false);
            clip.SetData(new Il2CppStructArray<float>(data), 0);
            clip.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        }
        catch (Exception error) { Mod.Error("Barn trips: the sound '" + name + "' could not be made: " + error); }
        Waves.Remove(name);
        Clips[name] = clip;
        return clip;
    }

    /// <summary>Plays one of these sounds; without a place it is in the player's own head.</summary>
    internal static AudioSource? Play(string name, Transform? parent, Vector3? local, float volume, bool loop, float pitch = 1f, float reach = 24f)
    {
        var clip = Clip(name);
        if (clip == null) return null;
        var go = new GameObject("Based_TripSound_" + name);
        if (parent != null) go.transform.SetParent(parent, false);
        if (local.HasValue) go.transform.localPosition = local.Value;
        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = loop;
        source.pitch = pitch;
        GameSound.Adopt(source, volume);
        source.spatialBlend = local.HasValue ? 1f : 0f;
        source.minDistance = 2f;
        source.maxDistance = reach;
        source.rolloffMode = AudioRolloffMode.Linear;
        source.Play();
        if (!loop) Object.Destroy(go, clip.length / Mathf.Max(.1f, pitch) + .2f);
        return source;
    }

    private const int Rate = 22050;

    private static (float[] Data, int Rate) Make(float[] data, int rate = Rate)
    {
        float most = .001f;
        foreach (float v in data) most = Math.Max(most, Math.Abs(v));
        for (int i = 0; i < data.Length; i++) data[i] *= .9f / most;
        return (data, rate);
    }

    // A tone that climbs for ever: eight octaves of it rise together, the highest fades out while a new lowest fades in. The
    // loop is one octave long, so its end is its beginning.
    private static (float[] Data, int Rate) Endless()
    {
        const int rate = 11025, seconds = 24, voices = 7;
        var data = new float[rate * seconds];
        for (int v = 0; v < voices; v++)
        {
            double phase = 0;
            for (int i = 0; i < data.Length; i++)
            {
                double place = v + i / (double)data.Length;
                double hz = 27.5 * Math.Pow(2, place);
                phase += hz / rate;
                float loud = TripMath.Exp(-TripMath.Pow(((float)place - 3f) / 1.35f, 2f));
                float p = (float)(phase % 1.0) * TripMath.PI * 2f;
                data[i] += (TripMath.Sin(p) + .3f * TripMath.Sin(p * 2f)) * loud;
            }
        }
        // The phases do not meet at the seam; a short blend hides it.
        int soft = rate / 8;
        for (int i = 0; i < soft; i++) data[data.Length - soft + i] = TripMath.Lerp(data[data.Length - soft + i], data[i], i / (float)soft);
        return Make(data, rate);
    }

    // A church bell: its hum, strike and the crooked tones between them.
    private static (float[] Data, int Rate) Bell()
    {
        var data = new float[Rate * 4];
        (float Tone, float Loud, float Fade)[] parts = { (.5f, .5f, .7f), (1f, .7f, 1.1f), (1.183f, .5f, 1.5f), (1.506f, .35f, 1.8f), (2f, .55f, 2f), (2.514f, .3f, 3f), (3.01f, .2f, 4f), (4.1f, .12f, 6f) };
        foreach (var (tone, loud, fade) in parts)
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)Rate;
                data[i] += TripMath.Sin(t * 294f * tone * TripMath.PI * 2f) * loud * TripMath.Exp(-t * fade) * TripMath.Min(1f, t * 400f);
            }
        for (int i = data.Length - Rate / 2; i < data.Length; i++) data[i] *= (data.Length - i) / (Rate / 2f);
        return Make(data);
    }

    // A glass struck with a wooden spoon: C, short, with its bright overtones; the brewing plays its scale on it.
    private static (float[] Data, int Rate) Chime()
    {
        var data = new float[Rate];
        (float Tone, float Loud, float Fade)[] parts = { (1f, 1f, 5f), (2.76f, .42f, 9f), (5.40f, .20f, 16f), (8.93f, .08f, 26f) };
        foreach (var (tone, loud, fade) in parts)
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)Rate;
                data[i] += TripMath.Sin(t * 523.25f * tone * TripMath.PI * 2f) * loud * TripMath.Exp(-t * fade) * TripMath.Min(1f, t * 900f);
            }
        return Make(data);
    }

    // One bar: the heart beats on the one, twice, and leaves room for the song.
    private static (float[] Data, int Rate) Heart()
    {
        var data = new float[(int)(Rate * Beat * 3f)];
        foreach (var (at, loud) in new[] { (0f, 1f), (Beat * .55f, .65f) })
        {
            int start = (int)(at * Rate);
            float phase = 0f;
            for (int i = 0; start + i < data.Length && i < Rate / 2; i++)
            {
                float t = i / (float)Rate;
                phase += (38f + 70f * TripMath.Exp(-t * 28f)) / Rate;
                data[start + i] += TripMath.Sin(phase * TripMath.PI * 2f) * TripMath.Exp(-t * 9f) * loud;
            }
        }
        for (int i = 0; i < Rate / 50; i++) data[data.Length - 1 - i] *= i / (Rate / 50f);
        return Make(data);
    }

    // The drinking song of the congregation: sixteen bars in three, a tuba on the one, an accordion on two and three, and a
    // room full of men on "oh" and "ah" who are not quite in tune, with stamping and fists on the table.
    private static (float[] Data, int Rate) Song()
    {
        const int bars = 16;
        int bar = (int)(Rate * Beat * 3f), total = bar * bars;
        var data = new float[total];
        // Roots of the bars and the tune in half notes above middle C: (note, beats).
        int[] roots = { -10, -10, -5, -10, -10, -3, -5, -10, -7, -7, -10, -10, -5, -3, -5, -10 };
        bool[] minor = { true, true, false, true, true, false, false, true, true, true, true, true, false, false, false, true };
        (int Note, float Beats)[] tune =
        {
            (2, 1f), (5, 1f), (9, 1f), (9, 2f), (7, 1f), (7, 1f), (4, 1f), (1, 1f), (5, 3f),
            (2, 1f), (5, 1f), (9, 1f), (12, 2f), (9, 1f), (7, 1f), (9, 1f), (10, 1f), (9, 3f),
            (10, 1f), (10, 1f), (7, 1f), (14, 2f), (10, 1f), (9, 1f), (9, 1f), (5, 1f), (9, 2f), (5, 1f),
            (7, 1f), (9, 1f), (7, 1f), (5, 1f), (4, 1f), (0, 1f), (1, 1f), (4, 1f), (7, 1f), (2, 3f)
        };
        double Hz(float note) => 261.63 * Math.Pow(2, note / 12.0);
        void Tone(float at, float length, float note, float loud, int kind)
        {
            int start = (int)(at * Rate), count = (int)(length * Rate);
            double phase = 0, step = Hz(note) / Rate;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)Rate;
                phase += step * (kind == 2 ? 1.0 + .006 * Math.Sin(t * 33 + note) : 1.0);
                float p = (float)(phase % 1.0);
                float wave = kind switch
                {
                    // Tuba: round. Accordion: reedy. Voice: a buzz whose middle tones are loud.
                    0 => TripMath.Sin(p * 6.2832f) + .4f * TripMath.Sin(p * 12.566f) + .15f * TripMath.Sin(p * 18.85f),
                    1 => (p < .3f ? 1f : -.43f) * .6f,
                    _ => TripMath.Sin(p * 6.2832f) + .75f * TripMath.Sin(p * 12.566f) + .62f * TripMath.Sin(p * 18.85f) + .28f * TripMath.Sin(p * 25.13f) + .1f * TripMath.Sin(p * 31.4f)
                };
                float swell = TripMath.Min(1f, t / (kind == 2 ? .05f : .012f)) * TripMath.Min(1f, (count - i) / (Rate * .05f));
                data[(start + i) % total] += wave * swell * loud;
            }
        }
        for (int b = 0; b < bars; b++)
        {
            float at = b * Beat * 3f;
            Tone(at, Beat * .85f, roots[b] - 12, .55f, 0);
            for (int k = 1; k < 3; k++)
                foreach (int up in new[] { 0, minor[b] ? 3 : 4, 7 }) Tone(at + k * Beat, Beat * .4f, roots[b] + up + (roots[b] < -6 ? 12 : 0), .085f, 1);
        }
        float when = 0f;
        foreach (var (note, beats) in tune)
        {
            // Five men, an octave apart in two groups, late and off in their own ways.
            float[] off = { 0f, .11f, -.13f, .19f, -.21f }, late = { 0f, .018f, .031f, .012f, .044f };
            for (int v = 0; v < 5; v++) Tone(when + late[v], beats * Beat * .94f, note + off[v] - (v < 3 ? 12 : 0), v < 3 ? .13f : .075f, 2);
            when += beats * Beat;
        }
        var rng = new System.Random(1971);
        for (int b = 0; b < bars * 3; b++)
        {
            int start = (int)(b * Beat * Rate);
            bool stomp = b % 3 == 0;
            float low = 0f;
            for (int i = 0; i < Rate / 6; i++)
            {
                float t = i / (float)Rate, noise = (float)rng.NextDouble() * 2f - 1f;
                low += (noise - low) * (stomp ? .05f : .5f);
                data[(start + i) % total] += stomp ? low * 2.6f * TripMath.Exp(-t * 26f) : low * .22f * TripMath.Exp(-t * 70f);
            }
        }
        // A cellar's echo.
        foreach (float delay in new[] { .043f, .071f, .113f })
        {
            int shift = (int)(Rate * delay);
            for (int i = 0; i < total; i++) data[(i + shift) % total] += data[i] * .14f;
        }
        for (int i = 0; i < total; i++) data[i] = (float)Math.Tanh(data[i] * 1.1f);
        return Make(data);
    }

    // A gulp of air that snaps shut.
    private static (float[] Data, int Rate) Hiccup()
    {
        var data = new float[(int)(Rate * .42f)];
        var rng = new System.Random(5);
        float phase = 0f, breath = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)Rate;
            float hz = t < .11f ? TripMath.Lerp(210f, 640f, t / .11f) : 190f;
            phase += hz / Rate;
            float p = phase % 1f;
            float voice = TripMath.Sin(p * 6.2832f) + .6f * TripMath.Sin(p * 12.566f) + .4f * TripMath.Sin(p * 18.85f);
            breath += ((float)rng.NextDouble() * 2f - 1f - breath) * .4f;
            float open = t < .11f ? TripMath.Sin(t / .11f * 1.6f) : t < .135f ? 0f : TripMath.Exp(-(t - .135f) * 24f) * .55f;
            data[i] = (voice * .8f + breath * .5f) * open;
        }
        return Make(data);
    }

    private static (float[] Data, int Rate) Ringing()
    {
        var data = new float[Rate * 6];
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)Rate;
            data[i] = (TripMath.Sin(t * 5150f * TripMath.PI * 2f) + .4f * TripMath.Sin(t * 5163f * TripMath.PI * 2f)) * TripMath.Min(1f, t * 3f) * TripMath.Exp(-t * .75f);
        }
        return Make(data);
    }

    // The last of the bath water: bubbles that come faster and deeper, then one long slurp.
    private static (float[] Data, int Rate) Drain()
    {
        var data = new float[(int)(Rate * 5.5f)];
        var rng = new System.Random(77);
        float at = 0f;
        while (at < 4.6f)
        {
            float pitch = TripMath.Lerp(330f, 90f, at / 4.6f) * (.7f + (float)rng.NextDouble() * .6f), length = .09f + (float)rng.NextDouble() * .1f, phase = 0f;
            int start = (int)(at * Rate);
            for (int i = 0; i < length * Rate && start + i < data.Length; i++)
            {
                float share = i / (length * Rate);
                phase += pitch * (1f + share * 1.3f) / Rate;
                data[start + i] += TripMath.Sin(phase * 6.2832f) * TripMath.Sin(share * TripMath.PI) * .8f;
            }
            at += TripMath.Lerp(.16f, .045f, at / 4.6f) * (.6f + (float)rng.NextDouble());
        }
        float low = 0f;
        for (int i = (int)(3.4f * Rate); i < data.Length; i++)
        {
            float t = i / (float)Rate - 3.4f;
            low += ((float)rng.NextDouble() * 2f - 1f - low) * (.10f + .2f * t / 2.1f);
            data[i] += low * 2.4f * TripMath.Sin(TripMath.Clamp01(t / 2.1f) * TripMath.PI) * (.6f + .4f * TripMath.Sin(t * 95f));
        }
        return Make(data);
    }
}

// Unity's own Mathf goes through the game's runtime for every call, which is slow by the million and not allowed on another
// thread.
internal static class TripMath
{
    internal const float PI = 3.14159265f;
    internal static float Sin(float v) => MathF.Sin(v);
    internal static float Exp(float v) => MathF.Exp(v);
    internal static float Pow(float a, float b) => MathF.Pow(a, b);
    internal static float Min(float a, float b) => a < b ? a : b;
    internal static float Max(float a, float b) => a > b ? a : b;
    internal static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
    internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
}
