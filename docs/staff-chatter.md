# Staff chatter and idle activities

Employees at a base now and then say a short line in a speech bubble, and smoke, drink or check their phone while
they wait for work. Other mods can add lines, facts, placeholders and idle activities through `BasedApi`.

## When a line is spoken

- Only when a player watches the employee: within 12 m, within 45° of the player's view, no wall between, for 2 s.
- A player who keeps watching gets a line or a short conversation every 15 to 30 s (see "The boss is watching").
- A player who only passes by gets at most one line per 90 s.
- One speaker per 15 m area. A line can get 1 or 2 replies from colleagues nearby, 2 to 4 s apart.
- In a conversation the speaker looks at the colleague who answers, and that colleague turns to the speaker a moment
  before its line. Only the head turns, as vanilla NPCs look at someone.
- Lines about the moment (base, product, money, wage, police, what the boss holds, colleagues) win over small talk.

## The boss is watching

A player who watches the waiting staff without a break (gaps under 3 s do not count) walks the crew through these
steps, one beat every 10 to 20 s. Head turns, emotions, dances and hands-up happen only at the wait spot, never to an
employee that walks or works.

| Step | After | What happens |
|---|---|---|
| `watch.notice` | 3 s | One employee looks back, surprised. |
| `watch.address` | 8 s | It speaks to the boss or about what the boss holds. |
| `watch.group` | 20 s | Colleagues notice; a short conversation. |
| `watch.busy` | 30 s | Phones, cigarettes and drinks go away: "Look busy!" |
| `watch.show` | 45 s | A bragger shows off with a short dance. |
| `watch.joke` | 60 s | Jokes or annoyance, by personality. |
| `watch.long` | 2 min | Running gags. The base remembers that the boss likes to stare. |
| `watch.relief` | looking away after `watch.address` | Relief or a goodbye. |
| `watch.weapon` | the boss points a weapon at them | Hands up: "Whoa, easy!" |
| `watch.duo` | two players watch at once | Lines about the two of them. |
- A line used at a base is blocked there for the next 50 lines.
- Preference `Based.StaffChatter`: `off`, `rare`, `normal` (default), `chatty`.

## Line packs

A pack is JSON. Based ships its packs as embedded resources (`Chatter/en/*.json`, translations in
`Chatter/<lang>/*.json`). Players and mods can drop more packs into `UserData/Based/Chatter/*.json`.

```json
{
  "lines": [
    {
      "key": "based.money.3",
      "on": ["look", "pair"],
      "when": ["cash.rich"],
      "not": ["police.pursuit"],
      "mood": "bragger",
      "replies": ["based.money.3.r1"],
      "text": "Boss has {cash} on hand. I can smell it."
    },
    { "key": "based.money.3.r1", "reply": true, "text": { "en": "Smells like {product} to me.", "de": "Riecht für mich nach {product}." } }
  ],
  "translations": { "de": { "based.money.3": "Der Boss hat {cash} dabei. Ich riech das." } }
}
```

| Field | Meaning |
|---|---|
| `key` | Unique, `<modId>.<topic>.<n>`. A second line with a taken key is rejected with a warning. |
| `on` | Triggers that may pick the line. Missing or empty means `look`, `linger` and `pair`. |
| `when` | Facts that must all be true. |
| `not` | Facts that must all be false. |
| `mood` | `bragger`, `grumbler`, `chiller` or `nerd`. Employees with that mood pick it twice as often; others still can. |
| `replies` | Keys of reply lines; one is picked and said by a colleague nearby. A reply can have replies (max depth 2). |
| `reply` | `true`: only said as a reply, never on its own. |
| `text` | English string, or an object `{ "en": ..., "de": ... }`. English is required and is the fallback. |

Lines stay short: 60 characters at most. A line whose placeholder has no value right now is skipped.

## Triggers

| Trigger | When |
|---|---|
| `enter` | A player comes into the base area (40 m), once per visit. |
| `return` | A player comes back after more than 10 game minutes away (60 m). Up to 3 employees speak in turn. |
| `arrive` | A player arrives by vehicle from another of their bases. |
| `look` | A player watches a waiting employee. Plain small talk. |
| `stare` | A player looks at the same employee for more than 4 s from up to 6 m. |
| `linger` | A player has been at the base for more than 5 minutes. |
| `pair` | Two waiting employees stand next to each other; every 5 to 10 minutes per base. |
| `work` | A player watches an employee at work or on the way. The employee never stops, turns or slows down. A walking employee says one line without replies and does not answer others. |
| `pay` | An employee was paid. Valid 10 minutes. |
| `delivery` | A delivery arrived at the base. Valid 10 minutes. |
| `build` | A Based construction stage finished at the base. Valid 10 minutes. |
| `harvest` | A plant at the base was harvested. Valid 10 minutes. |
| `rankup` | A player ranked up. Valid one game day. |
| `newmix` | A new product was created. Valid one game day. |
| `arrested` | A player was arrested. Valid one game day. |
| `watch.*` | Steps of "The boss is watching" above. |

## Facts

Facts are true or false for the speaking employee, its base and the watching player.

| Fact | True when |
|---|---|
| `cash.broke`, `cash.low`, `cash.high`, `cash.rich` | Player cash under $100, under $1,000, over $10,000, over $100,000 |
| `bank.high` | Online balance over $50,000 |
| `lifetime.huge` | Lifetime earnings over $1,000,000 |
| `rank.low`, `rank.mid`, `rank.high` | Rank in the first, middle or last third of the ranks |
| `police.pursuit` | A player is wanted right now |
| `police.recentarrest` | A player was arrested in the last game day |
| `curfew` | Curfew is active |
| `cartel.hostile`, `cartel.truce`, `cartel.defeated` | Cartel status |
| `customers.few`, `customers.many` | Under 10, over 40 unlocked customers |
| `dealers.none`, `dealers.some` | No dealer, at least one dealer recruited |
| `product.weed`, `product.meth`, `product.cocaine`, `product.shrooms` | Type of the product the base stores most |
| `product.none` | The base stores no product |
| `quality.high`, `quality.low` | Quality of that product |
| `mix.new` | A new product was created in the last game day |
| `base.motel`, `base.sweatshop`, `base.bungalow`, `base.barn`, `base.docks`, `base.storage`, `base.other` | Which property the base is |
| `base.built` | A Based construction stage finished here in the last 2 game days |
| `base.crowded`, `base.alone` | 6 or more employees here, only one |
| `base.stations.many` | 10 or more stations here |
| `role.botanist`, `role.chemist`, `role.packager`, `role.cleaner`, `role.handler` | The speaker's job |
| `paid`, `unpaid` | The speaker was or was not paid today |
| `work.issue` | The speaker reported a reason it cannot work |
| `waiting`, `working` | The speaker waits for work or works |
| `time.morning`, `time.day`, `time.evening`, `time.night` | 6-11, 11-18, 18-22, 22-6 |
| `day.weekend`, `day.monday`, `day.friday` | Day of the week |
| `rain` | It rains (game 0.4.8 and newer) |
| `region.northtown`, `region.westville`, `region.downtown`, `region.docks`, `region.suburbia`, `region.uptown` | Region of the base |
| `player.weapon`, `player.product`, `player.item`, `player.empty` | What the watching player holds |
| `player.vehicle` | The watching player came by vehicle |
| `boss.starer` | Players watched the crew of this base for minutes before (kept in the save) |
| `watchers.two` | Two or more players watch the crew right now |

Based ships facts and lines about the game only. Other mods add their own through the API.

## Placeholders

| Placeholder | Value |
|---|---|
| `{name}` | Speaker's first name |
| `{colleague}` | First name of a colleague nearby |
| `{boss}` | Watching player's name |
| `{base}` | Base name |
| `{otherbase}` | Another property the player owns |
| `{region}` | Region of the base |
| `{product}` | Name of the product the base stores most |
| `{wage}` | Speaker's daily wage, `$350` |
| `{cash}` | Player cash, rounded, `$12k` |
| `{rank}` | Player rank name |
| `{item}` | Name of the item the watching player holds |

## API

`BasedApi` (namespace `Based`) is a static class in `Based.dll`. `IdleActivity` and `ChatterContext` live in
`Based.Runtime`. `BasedApi.Version` rises with each change; version 1 has everything below.

| Call | Does |
|---|---|
| `Chatter.RegisterPack(json)` | Adds lines and translations; returns the number of lines taken. A taken key is rejected with a warning. |
| `Chatter.RegisterFact(id, Func<bool>)` / `(id, Func<ChatterContext, bool>)` | A fact for `when` and `not`. |
| `Chatter.RegisterPlaceholder(id, Func<string?>)` / `(id, Func<ChatterContext, string?>)` | A `{id}` value; null or empty skips the line. |
| `Chatter.Raise(propertyCode, trigger, seconds)` | Queues a trigger at a base, also one of your own names. |
| `Chatter.OnLineSpoken` | Host event: key, English text, employee. |
| `Staff.RegisterIdleActivity(activity)` / `UnregisterIdleActivity(id)` | Something waiting employees can do. |
| `Staff.OnIdleActivityStarted` | Host event: activity id, employee. |

Facts, placeholders and idle activities run on the host. `ctx` holds the speaking `Employee`, the property code,
the watching `Player` (may be null for a reply) and the trigger. One that throws is turned off for the session with a
warning in the log.

### Example: a yo-yo mod that works with and without Based

The mod keeps every Based call in one class. The runtime loads a class only when a method of it runs, so without
Based nothing of it is touched.

```csharp
public override void OnInitializeMelon()
{
    if (MelonBase.FindMelon("Based", "DooDesch") != null) YoyoForBased.Register();
    else LoggerInstance.Msg("Based is not loaded; employees do not know the yo-yo.");
}

internal static class YoyoForBased
{
    internal static void Register()
    {
        if (Based.BasedApi.Version < 1) { MelonLogger.Warning("Based is too old for the yo-yo lines."); return; }

        // Facts and placeholders the lines below use.
        Based.BasedApi.Chatter.RegisterFact("yoyo.held", ctx => Yoyo.IsHeldBy(ctx.Watcher));
        Based.BasedApi.Chatter.RegisterPlaceholder("trick", ctx => Yoyo.LastTrickOf(ctx.Watcher));

        // Lines, English plus any languages you have; missing languages fall back to English.
        int taken = Based.BasedApi.Chatter.RegisterPack(@"{
          ""lines"": [
            { ""key"": ""yoyo.held.1"", ""on"": [""look"", ""stare""], ""when"": [""yoyo.held""], ""mood"": ""grumbler"",
              ""replies"": [""yoyo.held.1.r1""],
              ""text"": { ""en"": ""Boss brought a yo-yo to work. Great."", ""de"": ""Der Boss hat ein Jojo dabei. Super."" } },
            { ""key"": ""yoyo.held.1.r1"", ""reply"": true,
              ""text"": { ""en"": ""Bet he can't even do {trick}."", ""de"": ""Wetten, er kann nicht mal {trick}."" } }
          ]
        }");
        MelonLogger.Msg("Based took " + taken + " yo-yo lines.");

        // Waiting employees sometimes play with a yo-yo too.
        Based.BasedApi.Staff.RegisterIdleActivity(new Based.Runtime.IdleActivity("yoyo.play")
        {
            EquippableAssetPath = "Yoyo/Equippables/Yoyo_TP",   // or Equippable = () => Yoyo.EquippableData
            AnimationBool = "Yoyo",                              // an animator bool the avatar knows, or null
            Weight = 0.5f,
            MinSeconds = 20f,
            MaxSeconds = 60f,
            Condition = employee => Yoyo.Unlocked,
        });
    }
}
```

Add Based to the MelonLoader dependencies only as optional (`MelonOptionalDependencies`), and reference
`Based.dll` with `Private=false`.
