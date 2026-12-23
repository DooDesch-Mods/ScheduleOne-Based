using Based.Content.MotelRoom;
using UnityEngine;

namespace Based.Content.Barn;

// Which recordings the single sounds of the Last Supper's flight are made of. Each is one row: the game's own recordings carry
// it, a computed layer ("own:") lies quietly under them where the game has none that fits. To change a sound, change its row.
internal static class SupperFx
{
    // Clip, volume, pitch, delay in seconds. Several clips with | between them: one of them by chance.
    private static readonly Dictionary<string, (string Clip, float Volume, float Pitch, float Late)[]> Rows = new()
    {
        ["blow"] = new[] { ("hq-explosion-6288", .75f, .85f, 0f), ("Explosion_Small_Blast_07", .45f, .7f, .03f), ("own:blow", .40f, 1f, 0f) },
        ["land"] = new[] { ("Wood impact 1|Wood impact 2|Wood impact 3", .9f, .55f, 0f), ("Medium_Metal_And_Glass_Crash_01", .30f, 1.15f, .04f), ("own:blow", .35f, 1.2f, 0f) },
        ["snap"] = new[] { ("Wood impact 1|Wood impact 2|Wood impact 3", .9f, .62f, .05f), ("Door_Wood_Closet_Heavy_Open_01", .7f, .8f, 0f), ("own:snap", .22f, .9f, 0f) },
        ["clank"] = new[]
        {
            ("Metal impact 1|Metal impact 2|Metal impact 3", .55f, 1.5f, 0f), ("Glass_Bottle_Impact_Hit_And_Bounce_02", .9f, .85f, .01f), ("Glass_Bottle_Impact_Hit_And_Bounce_03", .8f, .72f, .05f),
            ("Glass_Bottle_Impact_Hit_And_Bounce_04", .8f, .95f, .08f), ("Wood impact 2", .6f, .8f, 0f), ("own:clank", .16f, .8f, 0f)
        },
        ["whoosh"] = new[] { ("punch_whoosh_11", .9f, .55f, 0f), ("punch_whoosh_05|punch_whoosh_07|punch_whoosh_13", .6f, .7f, .06f), ("own:whoosh", .30f, .9f, 0f) },
        ["creak"] = new[] { ("Door_Wood_Closet_Heavy_Open_01", .9f, .5f, 0f), ("Wood impact 1|Wood impact 2|Wood impact 3", .4f, .5f, .1f) },
        ["slam"] = new[] { ("Wood impact 1|Wood impact 2|Wood impact 3", 1f, .7f, 0f), ("Generic smooth hammer impact 1|Generic smooth hammer impact 2|Generic smooth hammer impact 3", .9f, .8f, 0f), ("own:blow", .22f, 1.5f, 0f) },
        ["burst"] = new[] { ("Explosion_Small_Blast_07", .8f, 1.1f, 0f), ("Medium_Metal_And_Glass_Crash_01", .4f, .9f, .05f), ("own:blow", .35f, 1f, 0f) },
        ["tension"] = new[] { ("own:tension", .55f, 1f, 0f), ("Low rumble", .8f, 1.2f, 0f) },
        ["fall"] = new[] { ("own:whistle", .22f, .62f, 0f), ("Low rumble", 1f, 1.5f, 0f) }
    };

    /// <summary>Has the computed layers made beside the game.</summary>
    internal static void Warm() => TripSounds.Warm(Rows.Values.SelectMany(r => r).Where(l => l.Clip.StartsWith("own:", StringComparison.Ordinal)).Select(l => l.Clip[4..]).Distinct().ToArray());

    internal static void Play(string name, Vector3? at, float volume, float pitch = 1f, float reach = 26f)
    {
        if (!Rows.TryGetValue(name, out var layers))
        {
            VanceTripKit.WarnOnce("supper-fx-" + name, "Last supper: there is no sound '" + name + "'.");
            return;
        }
        foreach (var (clips, loud, high, late) in layers)
        {
            var one = clips.Split('|');
            string pick = one[UnityEngine.Random.Range(0, one.Length)];
            void Go() => VanceJuice.Hit(at, volume * loud, pitch * high, pick.StartsWith("own:", StringComparison.Ordinal) ? TripSounds.Clip(pick[4..]) : VanceTripKit.Clip(pick), reach);
            if (late <= 0f) Go();
            else VanceJuice.After(late, "the sound " + name, Go);
        }
    }
}
