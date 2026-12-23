namespace Based.Content.Barn;

// The sounds of the table's ride in the Last Supper, computed beside the game: the drinking song as a pounding ride whose bars
// fall on the moments of the flight, the wind in the ears, splitting beams, twelve mugs, a rushing ring, the tension before
// the start, the whistle of the fall and a blow that is felt.
internal static class SupperSounds
{
    private const int Rate = 32000, Low = 22050;
    /// <summary>A bar of the ride: four beats of the drinking song's tempo.</summary>
    internal const float Bar = TripSounds.Beat * 4f;
    /// <summary>After so many bars the music breaks off.</summary>
    internal const int Bars = 29;
    /// <summary>The bars of the second ride, past the player's properties; its last one breaks off in the Barn.</summary>
    internal const int HomeBars = 48;

    internal static (float[] Data, int Rate)? Wave(string name) => name switch
    {
        "ride" => Ride(), "homeride" => HomeRide(), "airflow" => Airflow(), "snap" => Snap(), "clank" => Clank(), "whoosh" => Whoosh(), "tension" => Tension(), "whistle" => Whistle(), "blow" => Blow(),
        _ => null
    };

    private static float[] Loud(float[] data, float top = .92f)
    {
        float most = .001f;
        foreach (float v in data) most = Math.Max(most, Math.Abs(v));
        for (int i = 0; i < data.Length; i++) data[i] *= top / most;
        return data;
    }

    private static float Noise(System.Random rng) => (float)rng.NextDouble() * 2f - 1f;

    // -------------------------------------------------------------------------------------------------------------------
    // The ride
    // -------------------------------------------------------------------------------------------------------------------

    // Which part of the flight a bar belongs to.
    private enum Part { Launch, Float, Build, Full, Loop, Back, Cloud, Glory }

    // What a piece is made of: its parts and the half tones each bar lies higher.
    private sealed class Score
    {
        internal int Bars, Loop = -1, Pillow = -1;
        internal Func<int, Part> Of = null!;
        internal Func<int, int> Key = _ => 0;
        // Bars over which noise opens towards the next part: first bar, how many, how loud.
        internal (int First, int Count, float Loud)[] Rises = Array.Empty<(int, int, float)>();
    }

    private static (float[] Data, int Rate) Ride() => (Loud(Compose(new Score
    {
        Bars = Bars, Loop = 16, Pillow = 23,
        Of = bar => bar switch { < 2 => Part.Launch, < 5 => Part.Float, < 8 => Part.Build, < 16 => Part.Full, 16 => Part.Loop, 17 => Part.Back, < 23 => Part.Full, < 25 => Part.Cloud, _ => Part.Glory },
        Rises = new[] { (5, 3, .42f), (16, 1, .40f), (24, 1, .45f) }
    })), Rate);

    // The same song for the drunken half: it starts like a record under a finger, climbs a step with every stretch of the way,
    // holds its breath before the last dive and sways all the time.
    private static (float[] Data, int Rate) HomeRide()
    {
        var straight = Compose(new Score
        {
            Bars = HomeBars,
            Of = bar => bar switch { < 2 => Part.Launch, < 15 => Part.Full, 15 => Part.Build, < 28 => Part.Glory, < 30 => Part.Float, < 32 => Part.Build, < 40 => Part.Full, < 42 => Part.Float, < 44 => Part.Build, _ => Part.Glory },
            Key = bar => bar < 16 ? 0 : bar < 32 ? 2 : bar < 44 ? 3 : 5,
            Rises = new[] { (15, 1, .35f), (30, 2, .40f), (42, 2, .46f) }
        });
        int bar = (int)(Rate * Bar);
        var data = new float[straight.Length];
        // Over the first two bars the record comes up to speed; it reaches the third bar exactly on its beat.
        float spin = 2f * bar;
        for (int i = 0; i < data.Length; i++)
        {
            double at = i < spin ? spin * Math.Pow(i / spin, 1.9) : i + Rate * .011f * MathF.Sin((i - spin) / (2f * bar) * 6.2831853f) * MathF.Min(1f, (i - spin) / bar);
            int place = (int)at;
            if (place < 0 || place + 1 >= straight.Length) continue;
            float part = (float)(at - place);
            data[i] = straight[place] * (1f - part) + straight[place + 1] * part;
        }
        return (Loud(data), Rate);
    }

    private static float[] Compose(Score score)
    {
        int bar = (int)(Rate * Bar), total = bar * score.Bars;
        // What the kick pushes aside is kept apart from the drums.
        float[] tones = new float[total], drums = new float[total], duck = new float[total];
        Array.Fill(duck, 1f);
        var rng = new System.Random(1971);
        // The drinking song's bars, one beat longer each: roots and tune in half notes above middle C.
        int[] roots = { -10, -10, -5, -10, -10, -3, -5, -10, -7, -7, -10, -10, -5, -3, -5, -10 };
        bool[] minor = { true, true, false, true, true, false, false, true, true, true, true, true, false, false, false, true };
        (float At, int Note, float Beats)[][] tune =
        {
            new[] { (0f, 2, 1f), (1f, 5, 1f), (2f, 9, 2f) }, new[] { (0f, 9, 2f), (2f, 7, 2f) }, new[] { (0f, 7, 1f), (1f, 4, 1f), (2f, 1, 2f) }, new[] { (0f, 5, 3f), (3f, 4, 1f) },
            new[] { (0f, 2, 1f), (1f, 5, 1f), (2f, 9, 2f) }, new[] { (0f, 12, 3f), (3f, 9, 1f) }, new[] { (0f, 7, 1f), (1f, 9, 1f), (2f, 10, 2f) }, new[] { (0f, 9, 4f) },
            new[] { (0f, 10, 1f), (1f, 10, 1f), (2f, 7, 2f) }, new[] { (0f, 14, 3f), (3f, 10, 1f) }, new[] { (0f, 9, 1f), (1f, 9, 1f), (2f, 5, 2f) }, new[] { (0f, 9, 3f), (3f, 5, 1f) },
            new[] { (0f, 7, 1f), (1f, 9, 1f), (2f, 7, 1f), (3f, 5, 1f) }, new[] { (0f, 4, 2f), (2f, 0, 2f) }, new[] { (0f, 1, 1f), (1f, 4, 1f), (2f, 7, 2f) }, new[] { (0f, 2, 4f) }
        };

        // A sawtooth without a hard edge that would whistle: a handful of its overtones, less the higher it lies.
        void Saw(float at, float length, float note, float loud, float bright, float attack = .006f, float off = 0f)
        {
            int start = (int)(at * Rate), count = (int)(length * Rate);
            double hz = 261.63 * Math.Pow(2, (note + off) / 12.0), phase = rng.NextDouble();
            int most = Math.Clamp((int)(Math.Min(9000.0, 1200.0 + 9000.0 * bright) / hz), 1, 14);
            for (int i = 0; i < count && start + i < total; i++)
            {
                phase += hz / Rate;
                float p = (float)(phase % 1.0) * 6.2831853f, wave = 0f;
                for (int k = 1; k <= most; k++) wave += MathF.Sin(p * k) / k;
                float swell = MathF.Min(1f, i / (attack * Rate)) * MathF.Min(1f, (count - i) / (.02f * Rate));
                tones[start + i] += wave * loud * swell;
            }
        }
        // A man on "oh": his middle tones are loud, and his voice trembles.
        void Man(float at, float length, float note, float loud, float off)
        {
            int start = (int)(at * Rate), count = (int)(length * Rate);
            double hz = 261.63 * Math.Pow(2, (note + off) / 12.0), phase = rng.NextDouble();
            for (int i = 0; i < count && start + i < total; i++)
            {
                float t = i / (float)Rate;
                phase += hz * (1.0 + .006 * Math.Sin(t * 33f + note + off * 20f)) / Rate;
                float p = (float)(phase % 1.0) * 6.2831853f;
                float wave = MathF.Sin(p) + .75f * MathF.Sin(p * 2f) + .62f * MathF.Sin(p * 3f) + .28f * MathF.Sin(p * 4f) + .12f * MathF.Sin(p * 5f);
                tones[start + i] += wave * loud * MathF.Min(1f, t / .05f) * MathF.Min(1f, (count - i) / (.06f * Rate));
            }
        }
        void Kick(float at, float loud)
        {
            int start = (int)(at * Rate);
            float phase = 0f;
            for (int i = 0; i < Rate * 2 / 5 && start + i < total; i++)
            {
                float t = i / (float)Rate;
                phase += (46f + 210f * MathF.Exp(-t * 42f)) / Rate;
                drums[start + i] += (MathF.Tanh(MathF.Sin(phase * 6.2831853f) * 2.4f) * MathF.Exp(-t * 7.5f) + Noise(rng) * MathF.Exp(-t * 600f) * .5f) * loud;
                duck[start + i] = MathF.Min(duck[start + i], 1f - .80f * loud * MathF.Exp(-t * 9f));
            }
        }
        // Hands and boots of a whole congregation: several short bursts of noise.
        void Clap(float at, float loud)
        {
            for (int hand = 0; hand < 5; hand++)
            {
                int start = (int)((at + hand * .008f) * Rate);
                float low = 0f, body = 0f;
                for (int i = 0; i < Rate / 5 && start + i < total; i++)
                {
                    float n = Noise(rng);
                    low += (n - low) * .42f;
                    body += (low - body) * .10f;
                    drums[start + i] += (low - body) * MathF.Exp(-i / (float)Rate * (hand == 4 ? 20f : 90f)) * loud * .5f;
                }
            }
        }
        void Hat(float at, float loud, float fade)
        {
            int start = (int)(at * Rate);
            float before = 0f;
            for (int i = 0; i < Rate / 8 && start + i < total; i++)
            {
                float n = Noise(rng);
                drums[start + i] += (n - before) * .5f * MathF.Exp(-i / (float)Rate * fade) * loud;
                before = n;
            }
        }

        const float beat = TripSounds.Beat;
        for (int b = 0; b < score.Bars; b++)
        {
            var part = score.Of(b);
            if (part == Part.Back) continue;
            float at = b * Bar;
            int k = b % 16, key = score.Key(b), root = roots[k] + key, third = minor[k] ? 3 : 4;
            float build = part == Part.Build && b > 0 && score.Of(b - 1) != Part.Build ? 0f : part == Part.Build && score.Of(b + 1) == Part.Build ? 1f : 2f;
            bool drives = part is Part.Launch or Part.Full or Part.Glory;
            for (int q = 0; q < 4; q++)
            {
                if (drives) { Kick(at + q * beat, 1f); Hat(at + (q + .5f) * beat, .34f, 26f); }
                if (drives && q % 2 == 1) Clap(at + q * beat, .62f);
                if (part is Part.Full or Part.Glory) { Hat(at + (q + .25f) * beat, .12f, 60f); Hat(at + (q + .75f) * beat, .12f, 60f); }
                // The bass answers each kick.
                if (drives) foreach (float eighth in new[] { .25f, .5f, .75f }) Saw(at + (q + eighth) * beat, beat * .23f, root - 12, .30f, .05f);
                if (part == Part.Float && q == 0) Kick(at, .8f);
                if (part == Part.Build)
                {
                    // Twice, four times, eight times as fast until the dive.
                    int hits = build < 1f ? 1 : build < 2f ? 2 : 4;
                    for (int h = 0; h < hits; h++) Clap(at + (q + h / (float)hits) * beat, .20f + .10f * build + .05f * q);
                    Kick(at + q * beat, .55f);
                }
            }
            // The accordion chops between the beats; in the air it holds its chord.
            foreach (int up in new[] { 0, third, 7, 12 })
            {
                float note = root + up + (root < -6 ? 12 : 0);
                if (part is Part.Float or Part.Cloud) for (int d = -1; d <= 1; d += 2) Saw(at, Bar, note, .045f, part == Part.Cloud ? .02f : .10f, .25f, d * .09f);
                else if (part == Part.Build) for (int e = 0; e < 8; e++) Saw(at + e * beat * .5f, beat * .30f, note, .05f, .10f + .12f * build);
                else for (int q = 0; q < 4; q++) Saw(at + (q + .5f) * beat, beat * .34f, note, .075f, .40f);
            }
            if (part == Part.Loop) continue;
            bool quiet = part is Part.Float or Part.Cloud;
            foreach (var (when, plain, beats) in tune[k])
            {
                int note = plain + key;
                float start = at + when * beat, length = beats * beat * .95f;
                if (part is Part.Full or Part.Launch or Part.Glory)
                {
                    foreach (float off in new[] { -.13f, -.04f, .05f, .14f }) Saw(start, length, note + 12, .062f, .55f, .008f, off);
                    if (part == Part.Glory) foreach (float off in new[] { -.08f, .08f }) Saw(start, length, note + 24, .034f, .8f, .02f, off);
                }
                int men = quiet ? 3 : 5;
                float[] pitch = { 0f, .10f, -.12f, .17f, -.19f }, late = { 0f, .016f, .028f, .010f, .036f };
                for (int v = 0; v < men; v++) Man(start + late[v], length, note - (v < 3 ? 12 : 0), quiet ? .085f : .075f, pitch[v]);
            }
        }
        for (int i = 0; i < total; i++) tones[i] *= duck[i];
        // A nave's echo on the tones, none on the drums.
        foreach (var (delay, share) in new[] { (.061f, .20f), (.097f, .16f), (.163f, .12f), (.231f, .09f) })
        {
            int shift = (int)(Rate * delay);
            for (int i = total - 1; i >= shift; i--) tones[i] += tones[i - shift] * share;
        }
        var data = new float[total];
        for (int i = 0; i < total; i++) data[i] = MathF.Tanh((tones[i] * .62f + drums[i] * .62f) * 1.25f);
        // On the head of the loop the music runs backwards: the last bar before it, turned round, faster and faster.
        int back = (score.Loop + 1) * bar;
        double from = score.Loop * bar - 1;
        for (int i = 0; score.Loop >= 0 && i < bar; i++)
        {
            float share = i / (float)bar;
            from -= .55 + .95 * share;
            int place = Math.Max(0, (int)from);
            data[back + i] = data[place] * MathF.Min(1f, i / 400f) * MathF.Min(1f, (bar - i) / 600f) * .9f;
        }
        // The tension of the loop and before the dive: noise that opens.
        void Rise(int first, int count, float loud)
        {
            float low = 0f, lower = 0f;
            int start = first * bar, length = count * bar;
            for (int i = 0; i < length; i++)
            {
                float share = i / (float)length;
                low += (Noise(rng) - low) * (.02f + .75f * share * share);
                lower += (low - lower) * .02f;
                data[start + i] += (low - lower) * loud * share * share;
            }
        }
        foreach (var (first, count, loud) in score.Rises) Rise(first, count, loud);
        // In the clouds everything is heard as through a pillow, which is taken away at their end.
        float soft = 0f, softer = 0f;
        for (int i = score.Pillow * bar; score.Pillow >= 0 && i < (score.Pillow + 2) * bar; i++)
        {
            float share = (i - score.Pillow * bar) / (2f * bar), open = share < .82f ? .035f : .035f + .9f * MathF.Pow((share - .82f) / .18f, 2f);
            soft += (data[i] - soft) * open;
            softer += (soft - softer) * MathF.Min(1f, open * 1.4f);
            data[i] = softer * 1.5f;
        }
        // It breaks off like a pulled plug: the pitch falls away in a sixth of a second.
        int cut = (int)(Rate * .17f);
        var tail = new float[cut];
        double pos = total - cut;
        for (int i = 0; i < cut; i++)
        {
            tail[i] = data[Math.Min(total - 1, (int)pos)] * (1f - i / (float)cut * .4f);
            pos += 1.0 - i / (double)cut;
        }
        Array.Copy(tail, 0, data, total - cut, cut);
        for (int i = 0; i < 300; i++) data[total - 1 - i] *= i / 300f;
        return data;
    }

    // -------------------------------------------------------------------------------------------------------------------
    // Single sounds
    // -------------------------------------------------------------------------------------------------------------------

    // Wind past the ears, a loop of six seconds: a broad rush that wanders, and a flutter in it.
    private static (float[] Data, int Rate) Airflow()
    {
        int count = Low * 6, blend = Low / 2;
        var raw = new float[count + blend];
        var rng = new System.Random(31);
        float a = 0f, b = 0f, c = 0f;
        for (int i = 0; i < raw.Length; i++)
        {
            float t = i / (float)Low;
            float open = .16f + .07f * MathF.Sin(t * 1.9f) + .05f * MathF.Sin(t * 5.3f);
            a += (Noise(rng) - a) * open;
            b += (a - b) * open;
            c += (b - c) * .012f;
            raw[i] = (b - c) * (.80f + .20f * MathF.Sin(t * 71f + 2f * MathF.Sin(t * 7f)));
        }
        var data = new float[count];
        for (int i = 0; i < count; i++) data[i] = i < blend ? raw[i] * (i / (float)blend) + raw[count + i] * (1f - i / (float)blend) : raw[i];
        return (Loud(data), Low);
    }

    // A beam splits: a run of cracks closer and closer, then the break with the wood's own tone, and splinters.
    private static (float[] Data, int Rate) Snap()
    {
        var data = new float[(int)(Rate * 1.1f)];
        var rng = new System.Random(12);
        void Crack(float at, float loud, float tone, float fade)
        {
            int start = (int)(at * Rate);
            float low = 0f;
            for (int i = 0; start + i < data.Length && i < Rate / 3; i++)
            {
                float t = i / (float)Rate;
                low += (Noise(rng) - low) * .6f;
                data[start + i] += (low * MathF.Exp(-t * fade * 2.4f) + (MathF.Sin(t * tone * 6.28f) + .6f * MathF.Sin(t * tone * 14.7f)) * .5f * MathF.Exp(-t * fade)) * loud;
            }
        }
        float at = 0f;
        for (int i = 0; i < 9; i++) { Crack(at, .12f + .04f * i, 700f + 90f * i, 130f); at += .055f * MathF.Pow(.84f, i); }
        Crack(at + .02f, 1.3f, 172f, 17f);
        Crack(at + .035f, .8f, 410f, 30f);
        for (int i = 0; i < 12; i++) Crack(at + .10f + .55f * (float)rng.NextDouble(), .16f * (float)rng.NextDouble(), 900f + 1500f * (float)rng.NextDouble(), 120f);
        return (Loud(data), Rate);
    }

    // Twelve pewter mugs meet over the table: not quite at once, each with its own ring.
    private static (float[] Data, int Rate) Clank()
    {
        var data = new float[(int)(Rate * 2.2f)];
        var rng = new System.Random(12);
        for (int mug = 0; mug < 12; mug++)
        {
            int start = (int)(Rate * (mug == 0 ? 0f : .055f * (float)rng.NextDouble()));
            float tone = 620f + 900f * (float)rng.NextDouble();
            foreach (var (over, loud, fade) in new[] { (1f, 1f, 6.5f), (1.58f, .7f, 8f), (2.41f, .6f, 10f), (3.87f, .4f, 15f), (5.2f, .28f, 22f) })
                for (int i = 0; start + i < data.Length; i++)
                {
                    float t = i / (float)Rate;
                    data[start + i] += MathF.Sin(t * tone * over * 6.2831853f) * loud * MathF.Exp(-t * fade);
                }
            for (int i = 0; i < Rate / 60; i++) data[start + i] += Noise(rng) * 2.2f * MathF.Exp(-i / (float)Rate * 260f);
        }
        float phase = 0f;
        for (int i = 0; i < Rate / 2; i++)
        {
            float t = i / (float)Rate;
            phase += (62f + 80f * MathF.Exp(-t * 30f)) / Rate;
            data[i] += MathF.Sin(phase * 6.2831853f) * 6f * MathF.Exp(-t * 8f);
        }
        return (Loud(data), Rate);
    }

    // A burning ring that flies past.
    private static (float[] Data, int Rate) Whoosh()
    {
        var data = new float[(int)(Rate * .8f)];
        var rng = new System.Random(8);
        float low = 0f, lower = 0f, crackle = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)data.Length, near = MathF.Exp(-MathF.Pow((t - .34f) / (t < .34f ? .16f : .24f), 2f));
            low += (Noise(rng) - low) * (.05f + .42f * near * (1f - .5f * t));
            lower += (low - lower) * .015f;
            if (rng.NextDouble() < .0022) crackle = 1f;
            crackle *= .985f;
            data[i] = (low - lower) * near + Noise(rng) * crackle * .22f * near;
        }
        return (Loud(data), Rate);
    }

    // The air is sucked in before the table leaves the ground: a tone and a rush that climb for 2.45 seconds and stop dead.
    private static (float[] Data, int Rate) Tension()
    {
        var data = new float[(int)(Rate * 2.45f)];
        var rng = new System.Random(3);
        float low = 0f;
        double phase = 0, second = 0;
        for (int i = 0; i < data.Length; i++)
        {
            float share = i / (float)data.Length;
            double hz = 55 * Math.Pow(2, share * share * 4.2);
            phase += hz / Rate;
            second += hz * 1.011 / Rate;
            low += (Noise(rng) - low) * (.02f + .6f * share * share);
            float p = (float)(phase % 1.0) * 2f - 1f, q = (float)(second % 1.0) * 2f - 1f;
            // It trembles faster and faster.
            float shiver = .6f + .4f * MathF.Sin(6.28f * (4f * share + 14f * share * share) * 2.45f);
            data[i] = ((p + q) * .26f * shiver + low * .8f) * share * share * MathF.Min(1f, (data.Length - i) / 200f);
        }
        return (Loud(data), Rate);
    }

    // A thing that falls from very high: the whistle sinks while the rush under it grows. 3.6 seconds.
    private static (float[] Data, int Rate) Whistle()
    {
        var data = new float[(int)(Rate * 3.6f)];
        var rng = new System.Random(4);
        double phase = 0;
        float low = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)Rate, share = i / (float)data.Length;
            phase += (2300f * MathF.Pow(.16f, share) + 14f * MathF.Sin(t * 38f)) / Rate;
            float p = (float)(phase % 1.0) * 6.2831853f;
            low += (Noise(rng) - low) * (.05f + .35f * share);
            data[i] = ((MathF.Sin(p) + .25f * MathF.Sin(p * 2f)) * (.25f + .55f * share) + low * 1.5f * share * share) * MathF.Min(1f, t * 6f) * MathF.Min(1f, (data.Length - i) / 150f);
        }
        return (Loud(data), Rate);
    }

    // A blow from below: a hard front, a falling bass and rubble.
    private static (float[] Data, int Rate) Blow()
    {
        var data = new float[Rate * 3];
        var rng = new System.Random(6);
        float phase = 0f, low = 0f, dirt = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)Rate;
            phase += (30f + 120f * MathF.Exp(-t * 14f)) / Rate;
            low += (Noise(rng) - low) * (.03f + .5f * MathF.Exp(-t * 9f));
            if (rng.NextDouble() < .004 * Math.Exp(-t * 1.6)) dirt = 1f;
            dirt *= .97f;
            data[i] = MathF.Tanh((MathF.Sin(phase * 6.2831853f) * 1.6f * MathF.Exp(-t * 2.3f) + low * 1.6f * MathF.Exp(-t * 3.2f) + Noise(rng) * dirt * .10f) * 1.5f) * MathF.Min(1f, (data.Length - i) / 4000f);
        }
        return (Loud(data), Rate);
    }
}
