using Based.Core;
using Based.Runtime;
using UnityEngine;

namespace Based.Content.MotelRoom;

// The moments of Mr. Vance's story that hit: each one here is the camera, the particles and the sounds of one thing that
// happens. The story code calls them where the thing happens; they change nothing but this peer's own view and sound.
internal static class VanceJuiceMoments
{
    private static readonly Color Blood = new(.34f, .015f, .01f, .92f), Sludge = new(.2f, .17f, .05f, .9f);

    private static Material Nail => VanceTripKit.Mat("juice-nail", new Color(.78f, .68f, .36f), .35f);
    private static Material Earth => VanceTripKit.Mat("juice-earth", new Color(.2f, .15f, .1f), .05f);
    private static Material Paper => VanceTripKit.Mat("juice-paper", new Color(.86f, .82f, .7f), .05f);
    private static Material Sack => VanceTripKit.Mat("juice-sack", new Color(.05f, .05f, .055f), .5f);

    internal static readonly string[] Pings = { "coin_drop_01", "coin_drop_03", "Small hollow metal impact 4" };
    private static readonly string[] Knocks = { "Small hollow metal impact 1", "Small hollow metal impact 2", "Small hollow metal impact 3" };
    private static readonly string[] Splashes = { "Small_Single_Splash_01", "Water splash" };
    private static readonly string[] Punches = { "hollywood_punch_01", "hollywood_punch_11", "hollywood_punch_13" };

    // ---- the favours ----------------------------------------------------------------------------------------------

    /// <summary>A big nail tears in and holds: it bleeds, and he groans.</summary>
    internal static void NailTear(Vector3 toe, Vector3 towards, int hit)
    {
        VanceJuice.Kick(-1.4f * hit, 0f, UnityEngine.Random.value < .5f ? -1.8f : 1.8f);
        VanceJuice.Punch(-3f * hit);
        VanceJuice.Shake(.14f + .1f * hit);
        VanceJuice.Spray(toe, Vector3.up * 1.4f + towards * .5f, .5f, 3, .007f, Nail, MotelCellar.CellarFloor, 6f, .3f, Pings);
        VanceJuice.Burst(VanceJuice.Dirt.Blood, toe, .28f + .12f * hit, 2.5f, Vector3.up * .6f + towards);
        VanceJuice.Sound(toe, .8f, VanceSounds.Kind.Squelch, 1.25f);
        VanceJuice.Sound(Mouth(), .9f, VanceSounds.Kind.Gasp, hit == 1 ? .62f : .5f);
        VanceJuice.Splat(Blood, hit);
    }

    /// <summary>A toenail snaps under the trimmers; a <paramref name="deep"/> cut takes some of the toe along.</summary>
    internal static void NailCut(Vector3 toe, Vector3 towards, bool deep)
    {
        float side = UnityEngine.Random.value < .5f ? -1f : 1f;
        VanceJuice.Kick(deep ? -3.4f : -1.7f, side * .7f, side * (deep ? 4f : 2f));
        VanceJuice.Punch(deep ? -9f : -4f);
        VanceJuice.Shake(deep ? .42f : .2f);
        VanceJuice.Spray(toe, Vector3.up * 1.9f + towards * .7f, .7f, deep ? 7 : 3, .008f, Nail, MotelCellar.CellarFloor, 7f, .5f, Pings);
        VanceJuice.Sound(toe, .5f, VanceSounds.Kind.Thud, 1.6f);
        VanceJuice.Burst(VanceJuice.Dirt.Blood, toe, deep ? .7f : .2f, 3f, Vector3.up * .6f + towards);
        if (!deep) return;
        VanceJuice.Sound(Mouth(), 1f, VanceSounds.Kind.Gasp, .55f);
        VanceJuice.Sound(null, .8f, VanceSounds.Kind.Squelch);
        VanceJuice.Splat(Blood, 6);
        VanceJuice.Edge(new Color(.3f, 0f, 0f), .4f, .7f);
    }

    /// <summary>The bucket takes an offering: it splashes over, and what lived on it goes up.</summary>
    internal static void Bucket()
    {
        var top = MotelTunnel.BucketAt + new Vector3(0f, .42f, 0f);
        VanceJuice.Kick(1.8f, 0f, -1.2f);
        VanceJuice.Shake(.16f);
        VanceJuice.Sound(top, .9f, Splashes);
        VanceJuice.Sound(top, .6f, VanceSounds.Kind.Squelch, .8f);
        VanceJuice.Burst(VanceJuice.Dirt.Sludge, top, .8f, 3f, Vector3.up);
        VanceJuice.Burst(VanceJuice.Dirt.Flies, top + Vector3.up * .15f, .8f, 6f);
        VanceJuice.After(.18f, "bucket", () => VanceJuice.Splat(Sludge, 4, .8f));
        VanceJuice.After(.55f, "bucket", () => VanceJuice.Sound(top, .5f, Knocks));
    }

    /// <summary>He bites into something held out to him; the scraps fly.</summary>
    internal static void Fed(bool trash)
    {
        var mouth = Mouth();
        var towards = (VanceJuice.Eye - mouth).normalized;
        for (int i = 0; i < 3; i++)
        {
            float power = 1f - i * .22f;
            VanceJuice.After(i * .38f, "his meal", () =>
            {
                VanceJuice.Kick(1.4f * power, 0f, (UnityEngine.Random.value - .5f) * 3f);
                VanceJuice.Shake(.15f * power);
                VanceJuice.Sound(mouth, .7f * power, VanceSounds.Kind.Squelch, trash ? .75f : 1.15f);
                if (trash) VanceJuice.Spray(mouth, towards * 1.5f + Vector3.up * .9f, .8f, 5, .045f, Sack, MotelCellar.CellarFloor, 5f);
                else VanceJuice.Sheets(mouth, towards * 1.8f + Vector3.up * 1.3f, .8f, 7, Paper, false, MotelCellar.CellarFloor);
            });
        }
        if (!trash) return;
        VanceJuice.Burst(VanceJuice.Dirt.Sludge, mouth, .8f, 3f, towards);
        VanceJuice.Burst(VanceJuice.Dirt.Flies, mouth + Vector3.down * .3f, 1f, 7f);
        VanceJuice.After(.4f, "his meal", () => VanceJuice.Splat(Sludge, 5));
    }

    private static Vector3 Mouth()
    {
        var head = MotelVanceModel.Head;
        return head != null ? head.position : MotelVance.Spot + new Vector3(0f, 1.5f, 0f);
    }

    /// <summary>The tooth comes out of the bucket with a pull.</summary>
    internal static void ToothOut()
    {
        var at = MotelTunnel.BucketAt + new Vector3(0f, .4f, 0f);
        VanceJuice.Kick(-3.2f, 0f, 2.2f);
        VanceJuice.Punch(-7f);
        VanceJuice.Shake(.3f);
        VanceJuice.Sound(at, 1f, VanceSounds.Kind.Squelch);
        VanceJuice.Sound(at, .7f, Splashes);
        VanceJuice.Burst(VanceJuice.Dirt.Blood, at, .6f, 3f, Vector3.up);
        VanceJuice.Splat(Blood, 4, .8f);
    }

    // The harvest in the west arm: he licks the wall, spits, scrapes and breaks it loose.
    internal static void Lick()
    {
        VanceJuice.Push("lick", 1.5f, t => (new Vector3(0f, 0f, Bell(t) * 1.8f), -9f * Bell(t)));
        VanceJuice.Sound(null, .35f, VanceSounds.Kind.Squelch, 1.3f);
    }

    internal static void Spit(Vector3 at, Vector3 normal, float floor)
    {
        VanceJuice.Kick(-1.8f, 0f, -1.6f);
        VanceJuice.Punch(5f);
        VanceJuice.Burst(VanceJuice.Dirt.Sludge, at + normal * .02f, .5f, 2.5f, normal);
        VanceJuice.Spray(at + normal * .02f, normal * 1.1f + Vector3.up * .3f, .8f, 6, .02f, Earth, floor, 4f);
        VanceJuice.Sound(at, .5f, "Small_Single_Splash_01");
    }

    internal static void ScrapeWall(Vector3 at, Vector3 normal, float floor)
    {
        for (int i = 0; i < 4; i++)
        {
            float side = i % 2 == 0 ? 1f : -1f;
            VanceJuice.After(i * .18f, "scrape", () =>
            {
                VanceJuice.Kick(.5f, side * .35f, side * 1.3f);
                VanceJuice.Shake(.16f);
                VanceJuice.Spray(at + normal * .02f, normal * .7f + Vector3.up * .3f, .5f, 4, .02f, Earth, floor, 5f);
            });
        }
        VanceJuice.Burst(VanceJuice.Dirt.Dust, at + normal * .02f, .35f, 2.5f, normal);
    }

    internal static void Snap(Vector3 at, Vector3 normal, float floor, float power)
    {
        VanceJuice.Kick(-1.8f * power, 0f, (UnityEngine.Random.value - .5f) * 5f * power);
        VanceJuice.Punch(-4f * power);
        VanceJuice.Shake(.22f * power);
        VanceJuice.Sound(at, .7f, VanceSounds.Kind.Thud, 1.3f);
        VanceJuice.Spray(at + normal * .02f, normal * 1.5f + Vector3.up * .9f, .9f, 7, .045f, Earth, floor, 6f);
        VanceJuice.Burst(VanceJuice.Dirt.Dust, at + normal * .02f, .3f * power, 2f, normal);
    }

    // ---- the mix --------------------------------------------------------------------------------------------------

    /// <summary>Seconds from the last swallow to the hit.</summary>
    internal const float SwallowSeconds = 2.6f;

    /// <summary>The mix goes down: the head tips back, three gulps, and then nothing at all for a second.</summary>
    internal static void Swallow()
    {
        VanceJuice.Push("swallow", SwallowSeconds, t =>
        {
            float back = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / .16f)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - .46f) / .2f)));
            return (new Vector3(-15f * back, 0f, 0f), -7f * Mathf.SmoothStep(0f, 1f, t));
        });
        foreach (float at in new[] { .25f, .65f, 1.05f })
            VanceJuice.After(at, "a gulp", () =>
            {
                VanceJuice.Sound(null, .9f, VanceSounds.Kind.Gulp);
                VanceJuice.Kick(1.5f);
            });
        VanceJuice.After(1.5f, "the silence", () => VanceJuice.Hush(SwallowSeconds - 1.5f));
    }

    // ---- he feeds the player --------------------------------------------------------------------------------------

    /// <summary>His hand closes round the player's jaw and pulls the face up to his.</summary>
    internal static void Grab()
    {
        VanceJuice.Sound(null, 1f, Punches);
        VanceJuice.Sound(null, .8f, VanceSounds.Kind.Squelch, .8f);
        VanceJuice.Kick(-6f, 3f, -7f);
        VanceJuice.Punch(-16f);
        VanceJuice.Shake(.5f);
        VanceJuice.Edge(new Color(.1f, .02f, 0f), .6f, 1.2f);
        VanceJuice.Push("grip", GripSeconds, t => (new Vector3(-5f, 0f, -4f + 1.2f * Mathf.Sin(t * 46f)) * Mathf.Clamp01(Mathf.Min(t * 12f, (1f - t) * 8f)), -8f * Mathf.SmoothStep(0f, 1f, t)));
    }

    private const float GripSeconds = 3.2f;

    internal static void Wider()
    {
        VanceJuice.Sound(null, .8f, VanceSounds.Kind.Crack);
        VanceJuice.Kick(-7f, 0f, 3f);
        VanceJuice.Shake(.3f);
    }

    /// <summary>The mix goes in with half his hand.</summary>
    internal static void PushedIn()
    {
        VanceJuice.EndPush("grip");
        VanceJuice.Sound(null, 1f, VanceSounds.Kind.Squelch, .7f);
        VanceJuice.Sound(null, .7f, VanceSounds.Kind.Thud);
        VanceJuice.Kick(-10f);
        VanceJuice.Punch(14f);
        VanceJuice.Shake(.7f);
        VanceJuice.Splat(Sludge, 5, 1.1f);
    }

    /// <summary>One mark of the way catches; share runs from 0 at the player's feet to 1 at the end of what they hear.</summary>
    internal static void MarkLit(Vector3 at, float share) => VanceJuice.Sound(at, .55f, VanceSounds.Kind.Scrape, 1f + .5f * share);

    /// <summary>The way stands and its end lights up.</summary>
    internal static void EntranceLit(Vector3 at)
    {
        float near = VanceJuice.Closeness(at, 14f);
        VanceJuice.Sound(at, 1f, VanceSounds.Kind.Boom);
        VanceJuice.Shake(.45f * near);
        VanceJuice.Punch(8f * near);
    }

    /// <summary>The mix hits: the ground goes, the view bursts open and tips away.</summary>
    internal static void Hit()
    {
        VanceJuice.EndPush("swallow");
        VanceJuice.Sound(null, 1f, VanceSounds.Kind.Boom);
        VanceJuice.Sound(null, .5f, "horror tremolo");
        VanceJuice.Kick(-9f, 0f, 9f);
        VanceJuice.Punch(30f);
        VanceJuice.Shake(.85f);
        VanceJuice.Splat(Sludge, 13, 1.7f);
        VanceJuice.Edge(new Color(.12f, .16f, 0f), .8f, 2.2f);
        VanceJuice.Push("tip", 3.4f, t => (new Vector3(4f, 0f, 16f) * (Mathf.Sin(t * Mathf.PI * 2.5f) * (1f - t)), 12f * Mathf.Sin(t * Mathf.PI * 3f) * (1f - t)));
    }

    // ---- in and out of a trip -------------------------------------------------------------------------------------

    /// <summary>The entrance pulls the player in while the eyes close: the picture narrows into a tunnel and turns.</summary>
    internal static void Suck(float seconds)
    {
        VanceJuice.Sound(null, .9f, VanceSounds.Kind.Rise);
        float side = UnityEngine.Random.value < .5f ? -1f : 1f;
        VanceJuice.Push("suck", seconds + .2f, t => (new Vector3(5f * t * t, 0f, side * 48f * t * t * t), 14f * Bell(Mathf.Min(1f, t * 2f)) - 46f * t * t * t));
        for (float at = .3f; at < seconds; at += .3f)
        {
            float power = at / seconds;
            VanceJuice.After(at, "the pull", () => VanceJuice.Shake(.4f * power * power));
        }
    }

    /// <summary>The other side, while the screen is black: a hit, and the view falls into place as the eyes open.</summary>
    internal static void Land(float opens)
    {
        VanceJuice.EndPush("suck");
        VanceJuice.Sound(null, .8f, VanceSounds.Kind.Boom, .9f);
        VanceJuice.Push("land", opens + 1.8f, t => (new Vector3(0f, 0f, -14f * (1f - t) * (1f - t)), 26f * (1f - t) * (1f - t)));
        VanceJuice.After(opens, "the landing", () => VanceJuice.Shake(.3f));
    }

    /// <summary>Awake: the player jerks up with a gasp.</summary>
    internal static void Wake(float opens)
    {
        VanceJuice.EndPush("suck");
        VanceJuice.After(opens, "the gasp", () =>
        {
            VanceJuice.Sound(null, 1f, VanceSounds.Kind.Gasp);
            VanceJuice.Kick(-11f, 0f, 3f);
            VanceJuice.Punch(20f);
            VanceJuice.Shake(.5f);
        });
        VanceJuice.After(opens + .7f, "the heart after the gasp", () => VanceJuice.Sound(null, .6f, "heartbeat-02-225103"));
    }

    // ---- the worlds -----------------------------------------------------------------------------------------------

    /// <summary>The rent flies into the mouth and the till rings.</summary>
    internal static void Rent(Vector3 mouth)
    {
        VanceJuice.Kick(1.4f);
        VanceJuice.After(.75f, "the till", () =>
        {
            VanceJuice.Sound(null, .8f, "cash-register-kaching-sound-effect-125042");
            VanceJuice.Sound(mouth, 1f, VanceSounds.Kind.Squelch, .6f);
            VanceJuice.Kick(-3.5f, 0f, 3f);
            VanceJuice.Punch(-10f);
            VanceJuice.Shake(.45f);
            VanceJuice.Sheets(mouth, (VanceJuice.Eye - mouth).normalized * 2.4f + Vector3.up * 2.2f, 1.2f, 18, Paper, true, VanceJuice.Eye.y - 1.65f);
        });
    }

    /// <summary>The whole church looks at the player.</summary>
    internal static void Seen()
    {
        VanceJuice.Sound(null, 1f, VanceSounds.Kind.Boom, .8f);
        VanceJuice.Sound(null, .55f, "horror tremolo");
        VanceJuice.Kick(-2f);
        VanceJuice.Shake(.35f);
        VanceJuice.Edge(Color.black, .75f, 4f);
        VanceJuice.Push("seen", 4.2f, t => (Vector3.zero, -17f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / .7f)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - .8f) / .2f)))));
    }

    /// <summary>The bell is rung: the church lets go of its people.</summary>
    internal static void Risen()
    {
        VanceJuice.Sound(null, 1f, VanceSounds.Kind.Boom);
        VanceJuice.Kick(-6f, 0f, 4f);
        VanceJuice.Punch(18f);
        VanceJuice.Shake(.8f);
        for (int i = 1; i <= 6; i++) VanceJuice.After(i * .55f, "the church shakes", () => VanceJuice.Shake(.28f));
    }

    /// <summary>He hits the boards.</summary>
    internal static void Toppled(Vector3 at)
    {
        VanceJuice.Sound(at, 1f, VanceSounds.Kind.Boom, 1.3f);
        VanceJuice.Kick(3.5f, 0f, -2.5f);
        VanceJuice.Shake(.45f);
        VanceJuice.Burst(VanceJuice.Dirt.Dust, at, 1.2f, 4f);
    }

    // ---- the throne -----------------------------------------------------------------------------------------------

    /// <summary>The throne gives way under the player.</summary>
    internal static void Swallowed(Vector3 seat)
    {
        VanceJuice.Sound(null, .9f, VanceSounds.Kind.Boom, .85f);
        VanceJuice.Sound(null, .9f, VanceSounds.Kind.Squelch, .6f);
        VanceJuice.Kick(5f, 0f, 3f);
        VanceJuice.Shake(.6f);
        VanceJuice.Burst(VanceJuice.Dirt.Flies, seat, 1.2f, 6f);
        VanceJuice.Burst(VanceJuice.Dirt.Dust, seat, .8f, 3f);
        VanceJuice.Spray(seat, Vector3.up * 2.2f, 1.4f, 12, .06f, Sack, seat.y - 1f, 5f);
        VanceJuice.Splat(Sludge, 7);
    }

    /// <summary>The King's foot comes down; near him the ground jumps.</summary>
    internal static void Footfall(Vector3 at)
    {
        float near = VanceJuice.Closeness(at, 24f);
        if (near <= 0f) return;
        VanceJuice.Kick(2.6f * near * near, 0f, (UnityEngine.Random.value - .5f) * 3f * near);
        VanceJuice.Shake(.4f * near * near);
        VanceJuice.Sound(at, .5f + .5f * near, VanceSounds.Kind.Thud, .8f);
        if (near > .3f) VanceJuice.Burst(VanceJuice.Dirt.Dust, at, .6f, 2.5f);
    }

    /// <summary>While he is after the player: the heart races and the edge of the picture reddens the nearer he is.</summary>
    internal static void Hunted(Vector3 king, AudioSource? heart)
    {
        float near = VanceJuice.Closeness(king, 22f);
        if (heart != null) heart.pitch = .85f + .95f * near;
        VanceJuice.HoldEdge(.75f * near * near);
    }

    internal static void HuntOver() => VanceJuice.HoldEdge(0f);

    /// <summary>He has the player: one blow and black.</summary>
    internal static void Caught()
    {
        VanceJuice.HoldEdge(0f);
        VanceJuice.Sound(null, 1f, Punches);
        VanceJuice.Sound(null, 1f, VanceSounds.Kind.Boom);
        VanceJuice.Kick(-14f, 6f, 16f);
        VanceJuice.Punch(-22f);
        VanceJuice.Shake(1f);
        VanceJuice.Splat(Blood, 14, 1.4f);
        VanceJuice.After(.24f, "the lights go out", () => VanceTripUi.Black(true, atOnce: true));
    }

    // ---- the tunnel -----------------------------------------------------------------------------------------------

    /// <summary>He strikes behind the wall: a dull thud, dirt from the joints and the lamps dip.</summary>
    internal static void DigStrike(Vector3 face, List<(Light Light, float Intensity)> lights)
    {
        float near = VanceJuice.Closeness(face, 14f);
        if (near <= 0f) return;
        VanceJuice.Kick(1.7f * near, 0f, (UnityEngine.Random.value - .5f) * 1.6f * near);
        VanceJuice.Shake(.3f * near);
        VanceJuice.Sound(face, .9f, VanceSounds.Kind.Thud, .85f);
        if (near > .25f)
        {
            VanceJuice.Burst(VanceJuice.Dirt.Dust, face, .45f, 3f);
            var back = VanceJuice.Eye - face;
            back.y = 0f;
            VanceJuice.Spray(face, back.normalized * .8f + Vector3.up * .3f, .5f, 4, .035f, Earth, face.y - 1f, 5f);
        }
        foreach (var (light, _) in lights) if (light != null) light.intensity *= .35f;
        VanceJuice.After(.22f, "the lamps", () => { foreach (var (light, full) in lights) if (light != null) light.intensity = full; });
    }

    /// <summary>One of the three blows before the last bricks give.</summary>
    internal static void WallStrike(Vector3 at, float power)
    {
        float near = Mathf.Max(.35f, VanceJuice.Closeness(at, 9f));
        VanceJuice.Kick(2.6f * power * near, 0f, (UnityEngine.Random.value - .5f) * 3f * power);
        VanceJuice.Shake(.42f * power * near);
        VanceJuice.Punch(-4f * power);
        VanceJuice.Sound(at, 1f, VanceSounds.Kind.Thud, 1f - .12f * power);
        VanceJuice.Burst(VanceJuice.Dirt.Mortar, at, 1.1f * power, 3f);
    }

    /// <summary>The wall comes down.</summary>
    internal static void WallDown(Vector3 at)
    {
        float near = VanceJuice.Closeness(at, 18f);
        VanceJuice.Sound(at, 1f, VanceSounds.Kind.Boom);
        if (near <= 0f) return;
        VanceJuice.Kick(-7f * near, 0f, 5f * near);
        VanceJuice.Punch(18f * near);
        VanceJuice.Shake(.95f * near);
        for (int i = 0; i < 4; i++)
        {
            var spot = at + new Vector3(UnityEngine.Random.Range(-.6f, .6f), UnityEngine.Random.Range(-.8f, .6f), UnityEngine.Random.Range(-.5f, .5f));
            VanceJuice.After(i * .11f, "the dust", () =>
            {
                VanceJuice.Burst(VanceJuice.Dirt.Mortar, spot, 2.6f, 5f);
                VanceJuice.Burst(VanceJuice.Dirt.Mortar, spot, 1.6f, 5f);
            });
        }
        if (near > .4f) VanceJuice.After(.15f, "dirt on the lens", () => VanceJuice.Splat(new Color(.24f, .19f, .13f, .85f), 10));
    }

    // ---- finds ----------------------------------------------------------------------------------------------------

    private static float _lastFind = -1f;

    /// <summary>Something of his goes into the player's pocket.</summary>
    internal static void Find(string item)
    {
        // Several things at once are one find.
        if (Time.unscaledTime - _lastFind < .5f) return;
        _lastFind = Time.unscaledTime;
        VanceJuice.Sound(null, .55f, VanceSounds.Kind.Find);
        VanceJuice.Punch(-5f);
        VanceJuice.Kick(-1.3f);
        VanceJuice.Shake(.12f);
        if (item == VanceQuestItems.Tooth) VanceJuice.Sound(null, .6f, "coin_drop_02");
        else if (item == VanceQuestItems.Letters) VanceJuice.Sound(null, .6f, "Cardboard impact 1", "Cardboard impact 2");
        else if (item == VanceQuestItems.Polaroid) VanceJuice.Sound(null, .5f, "click");
        else if (Array.IndexOf(MotelVanceWares.Ids, item) >= 0) VanceJuice.Sound(null, .45f, "Glass_Bottle_Impact_Hit_And_Bounce_02", "Glass_Bottle_Impact_Hit_And_Bounce_03");
        else VanceJuice.Sound(null, .45f, "punch_whoosh_05");
    }

    private static float Bell(float t) => Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);

    internal static void Reset() => _lastFind = -1f;

#if DEBUG
    // Every particle and clip the moments ask the game for, so a missing one shows before a player reaches it.
    private static string Sources()
    {
        var missing = new List<string>();
        foreach (string clip in new[] { "Small_Single_Splash_01", "Water splash", "horror tremolo", "heartbeat-02-225103", "cash-register-kaching-sound-effect-125042", "coin_drop_02",
                     "Cardboard impact 1", "Cardboard impact 2", "click", "Glass_Bottle_Impact_Hit_And_Bounce_02", "Glass_Bottle_Impact_Hit_And_Bounce_03", "punch_whoosh_05" }.Concat(Pings).Concat(Knocks).Concat(Punches))
            if (VanceTripKit.Clip(clip) == null) missing.Add("clip " + clip);
        foreach (VanceSounds.Kind kind in Enum.GetValues(typeof(VanceSounds.Kind)))
            if (VanceSounds.ClipOf(kind) == null) missing.Add("noise " + kind);
        var before = VanceJuice.Bursts;
        foreach (VanceJuice.Dirt dirt in Enum.GetValues(typeof(VanceJuice.Dirt)))
            if (!VanceJuice.Burst(dirt, VanceJuice.Eye + VanceJuice.Ahead * 3f)) missing.Add("particles " + dirt);
        return "juice sources: " + (VanceJuice.Bursts - before) + " particle kind(s) go off, missing " + (missing.Count == 0 ? "none" : string.Join(", ", missing)) + ".";
    }

    // baseddiag site=motelroom trip juice [status | sources | <moment>]
    internal static string Debug(string[] args)
    {
        string which = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
        var ahead = VanceJuice.Eye + VanceJuice.Ahead * 2.2f + Vector3.down * .4f;
        switch (which)
        {
            case "status": return VanceJuice.Describe() + " " + VanceBreach.Describe();
            case "sources": return Sources();
            case "nail": NailCut(ahead + Vector3.down * 1.2f, -VanceJuice.Ahead, false); break;
            case "lastnail": NailCut(ahead + Vector3.down * 1.2f, -VanceJuice.Ahead, true); break;
            case "bucket": Bucket(); break;
            case "letters": Fed(false); break;
            case "trash": Fed(true); break;
            case "tooth": ToothOut(); break;
            case "lick": Lick(); break;
            case "spit": Spit(ahead, -VanceJuice.Ahead, ahead.y - 1.6f); break;
            case "scrape": ScrapeWall(ahead, -VanceJuice.Ahead, ahead.y - 1.6f); break;
            case "snap": Snap(ahead, -VanceJuice.Ahead, ahead.y - 1.6f, 1f); break;
            case "swallow": Swallow(); break;
            case "hit": Hit(); break;
            case "in": Suck(2.2f); break;
            case "land": Land(.2f); break;
            case "wake": Wake(.1f); break;
            case "rent": Rent(ahead); break;
            case "seen": Seen(); break;
            case "risen": Risen(); break;
            case "toppled": Toppled(ahead); break;
            case "swallowed": Swallowed(ahead); break;
            case "step": Footfall(ahead + Vector3.down * 1.2f); break;
            case "caught": Caught(); VanceJuice.After(1.5f, "light again", () => VanceTripUi.Black(false)); break;
            case "dig": DigStrike(ahead, new List<(Light, float)>()); break;
            case "strike": WallStrike(ahead, 1f); break;
            case "down": WallDown(ahead); break;
            case "find": Find(args.Length > 1 ? args[1] : VanceQuestItems.Tooth); break;
            case "breach": return VanceBreach.Debug(args.Length > 1 ? args[1] : "status");
            default: throw new ArgumentException("trip juice <status|sources|nail|lastnail|bucket|letters|trash|tooth|lick|spit|scrape|snap|swallow|hit|in|land|wake|rent|seen|risen|toppled|swallowed|step|caught|dig|strike|down|find [item]|breach [status|now|again]>");
        }
        Mod.Log("Vance juice: the moment '" + which + "' plays.");
        return "juice " + which + ": " + VanceJuice.Describe();
    }
#endif
}
