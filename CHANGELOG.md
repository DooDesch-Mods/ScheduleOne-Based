# Changelog

All notable changes to Based are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/), and this
project adheres to Semantic Versioning.

## [1.12.8] - 2027-01-02

### Fixed

- The stutter once a second that came with many expansions built is gone.

## [1.12.7] - 2026-12-30

### Fixed

- With skip construction, the Bungalow sunroom's glass frames no longer stay invisible until a reload. Needs MapExpansions 1.9.9.

## [1.12.6] - 2026-12-29

### Changed

- Based now needs MapExpansions 1.9.8: items that never load no longer lock saving for good, your save is copied first.

## [1.12.5] - 2026-12-29

### Changed

- Based now needs MapExpansions 1.9.7: saving stops if items in a property expansion fail to load, so they stay in your save.

## [1.12.4] - 2026-12-29

### Fixed

- Sweatshop: the AC unit no longer sticks through the wall of the expanded upstairs.

## [1.12.3] - 2026-12-29

### Fixed

- Sewer Office: on game 0.4.9 the new hall and mushroom room are brighter while the crew is still digging them.
- Storage Unit upper floor: the blue edge on the floor is gone, and the room lamps now reach the walls and floor of its rooms.
- Needs MapExpansions 1.9.6, which stops the rain log spam on a co-op friend's game.

## [1.12.2] - 2026-12-29

### Fixed

- Since game 0.4.9 the ceiling lamps had missed new walls and floors in the Barn, Bungalow, Storage Unit, Sewer Office and Motel builds.
- You can walk back from the sewer into Mr. Vance's tunnel standing up. The hole in the bricks was too low.

## [1.12.1] - 2026-12-29

### Fixed

- The finished Sweatshop wing is lit like the old room again. Since game 0.4.9 the ceiling lamps had missed its new walls and floor.

## [1.12.0] - 2026-12-29

### Added

- Other mods can now have their properties expanded through Based: Ray sells the permit and the builds, and a crew works on them night by night.
- When a mod like that is missing, the builds you paid for pause and stay in your save. They go on once the mod is back.

### For mod authors

- `BasedApi.Properties.Register` takes a plan with permit, builds, MapExpansions world states, crew spots and employee places. `BasedApi.Version` is 3.
- `BasedApi.Properties.BuildChanged` tells your mod about every new stage, so you can open walls of your own.
- Start with the [guide](https://github.com/DooDesch-Mods/ScheduleOne-Based/blob/main/docs/property-plans.md) and the [example mod](https://github.com/DooDesch-Mods/ScheduleOne-Based/tree/main/Examples/ManorTerrace).
- Property plans are not tested in co-op yet.

## [1.11.6] - 2026-12-29

### Fixed

- The Sweatshop no longer stays locked after the crew's move, so you can place things there again. A locked save opens when you load it.
- Things you picked up in the locked room no longer come back a second time. If you had picked up all of them, they come back once.

## [1.11.5] - 2026-12-28

### Fixed

- Game 0.4.9: with a built Sewer Office loading hatch, saving was blocked and the hatch failed to load. Both work again.
- If Mr. Vance or his tunnel were gone because of this, they are back too. Your save needs no changes.

## [1.11.4] - 2026-12-28

### Fixed

- Project folders show their plan again on game 0.4.9, in the hand and on the wall. The board was blank and blue.

## [1.11.3] - 2026-12-28

### Fixed

- One expansion failing to build no longer takes Mr. Vance and the dug cellar with it. Saving and building stay off until it loads.

## [1.11.2] - 2026-12-28

### Fixed

- Dedicated servers without graphics no longer stop saving at the Sweatshop roof. Requires MapExpansions 1.9.5.
- Buying a permit no longer fails with "The paying player is not available." when the game started without Steam.
- A damaged Based save file is no longer overwritten with an empty one. Saving turns off and the log names the file.

## [1.11.1] - 2026-12-28

### Fixed

- Room One now shows the current chapter and its reward in the journal. The description could stay on the first chapter.
- Interaction prompts in the motel and other properties no longer cause errors when the world loads.
- Black rye and Daily Bread show their names and descriptions on Schedule I 0.4.9f5.

## [1.11.0] - 2026-12-23

### Added

- Expand the Barn: Ray sells a permit, then a greenhouse, a cellar, a third loading bay and a lean-to. Room for 10 more employees.
- Black rye: a sack in the Barn's cellar gives seeds every day. Grow them in pots and bake Daily Bread in the lab oven.
- Brew Last Rites beer: grind, stir and heat the mash yourself, hammer in the tap and fill the bottles.
- Bread and beer each bring their own trip. Take both in one night for a flight across the map, past your own properties.
- New story with Mr. Vance in the Barn. Finish his story in the sewer first, then harvest black rye.

### Changed

- The crew's hammer and Based's other sounds follow the game's volume sliders.
- Mr. Vance's spoken lines stay on screen long enough to read.
- New setting `ReducedTripEffects` calms the camera during trips.
- New setting `SkipBuildNights`: pay for all builds of a site in one order and get them right away. Off by default.

## [1.10.2] - 2026-12-23

### Fixed

- Something just inside the sunroom's sliding door no longer stops the build or blocks saving. Needs MapExpansions 1.9.2.

## [1.10.1] - 2026-12-23

### Fixed

- Game 0.4.8 beta: the Sewer Office mushroom room builds again. It stopped the night and blocked saving.
- Game 0.4.8 beta: the doors on the bungalow's upper floor open again, and other Based prompts show again.
- Game 0.4.8 beta: the congregation robe is back.

## [1.10.0] - 2026-12-23

### Added
- Show Mr. Vance the Vigil at night and he feeds it to you himself.
- From 8 PM a Vigil in your hotbar beats and whispers until you swallow it.

### Changed
- The green marks light up one after another and lead you to the entrance.
- The journal tells you to swallow the Vigil at night and follow the marks.

## [1.9.1] - 2026-12-23

### Fixed
- Vance's polaroid keeps your photo on the wall after you save and reload. It showed a random picture until you restarted the game.
- The game no longer freezes as long when a Vigil trip starts.
- A project folder could show up as a plain black board until you slept.
- Employees and townspeople could end up standing on the motel roof.
- Extra employees added by other mods no longer wait in rooms that are not built yet, below the motel or out of reach.

## [1.9.0] - 2026-12-22

### Added
- Blow the wall in the Sewer Office yourself: the north hall and the mushroom room come with charges and a detonator. Pressing it saves you a night, or sleep and the crew does it.
- First look: a finished room stays dark until somebody walks in, then its lamps flicker on one by one. Carports, decks and loading docks get one last hammer blow.
- Vance's papers hang on any wall of your own properties. Click to hang one, hold to take it down.
- A flyer in the Sewer Office points you to Jen. Own the office and ask her too early, and she tells you what has to happen first.

### Changed
- The build board shows every build as a photo: grey while something is missing, coloured when you can build it, stamped when it is finished.
- Click a photo for its floor plan, price and steps. The board on the wall shows the same list.
- The morning after a night of work sounds like the work: breakthrough, frame, interior, and a finale when the build is finished.

### Fixed
- The hoods in Mr. Vance's church floated metres away from their heads.
- Things can hang on the north wall and the old door of the Sewer Office again before you order the expansion.

## [1.8.0] - 2026-12-22

### Added
- Sewer Office expansion: own the office and ask Jen for the plan. The rights cost $1,000.
- North hall ($7,000, 3 nights): room for 4 employees. Mushroom room ($4,000, 2 nights): 2 more, and cool enough for mushrooms without an air conditioner.
- Loading hatch ($1,500, 1 night): deliveries park in the alley behind the restaurant, and employees take the goods at the pallet in the mushroom room.

### Mr. Vance
- His story goes on once the rent is paid: night talks, favours, a tunnel out of his cellar and an ending you choose. The journal lists every step.
- Three trips into his world. Sit under the Vigil at night and follow the marks.
- The King's throne does something at night. Whatever you lose down there waits in a bag in front of it.
- Trips show on your body, and friends in co-op see it too.
- Flashlights flicker and go out down at his place.

### Fixed
- Quest items no longer disappear when you load a save from the main menu.

## [1.7.3] - 2026-12-19

### Fixed
- Construction can be ordered again when another mod's save data fails to load. Before, every purchase stopped
  with "Payments are not ready yet".
- In that case Based no longer overwrites its saved construction: it pauses construction and saving until the
  save loads cleanly.

## [1.7.2] - 2026-12-16

### Changed
- The Motel Room's hidden cellar is easier to find: Donna's text says where and when to look, a journal entry marks
  the vent, and the vent tells you to come back on a rainy night.

## [1.7.1] - 2026-12-14

### Fixed
- Ray offers expansions and lost building plans again when another mod adds its own listing to his office menu, so permits can be bought.

## [1.7.0] - 2026-12-14

### Added
- Construction orders can include the crew's move for $2,000 more: the crew takes everything off the red walls and puts it back once the build is done, contents and settings included. Until then nothing new can be placed in that room.

## [1.6.9] - 2026-12-14

### Fixed
- Mr. Vance stays in his corner when you hit him: no more running off or calling the police, he just mutters a line.
- The "LOADING DOCK" test sign no longer shows on the motel office wall.
- The construction crew sign at the Sweatshop faces the pavement.
- Bungalow: trash and other items no longer bounce off an invisible wall above the deck railing.

## [1.6.8] - 2026-12-12

### Fixed
- Mr. Vance works again when another mod's supplier has the dead drop behind the motel: his stash moves to a free one nearby.

## [1.6.7] - 2026-12-12

### Fixed
- Bungalow: employees no longer get stuck under the outside stair or against the carport posts.

## [1.6.6] - 2026-12-11

### Fixed
- Co-op: friends no longer see white wall cladding over the Bungalow's ground-floor doors from outside; needs MapExpansions 1.8.6.

## [1.6.5] - 2026-12-11

### Fixed
- Walking in and out of the expanded Bungalow no longer toggles the rain; needs MapExpansions 1.8.3.

## [1.6.4] - 2026-12-11

### Fixed
- Bungalow: you can walk under the upper part of the outside stair and its landing; an unseen wall blocked the way.

## [1.6.3] - 2026-12-11

### Fixed
- Construction no longer gets stuck when a save's construction state is ahead of the game's sleep count; every night counts
  again.

## [1.6.2] - 2026-12-11

### Fixed
- Construction no longer stops on every site when one site is blocked by items on its marked walls; the blocked site
  keeps showing what to move.

### Changed
- Needs Personnel 2.9.4 and Sideload 1.38.1 or newer.

## [1.6.1] - 2026-12-10

### Fixed
- Mr. Vance's wares look like their icons in your hand, on shelves and in the mixing station, instead of rainbow stripes, a brown block and a plain pink donut.

## [1.6.0] - 2026-12-09

### Added
- Waiting employees smoke, drink coffee or Cuke and check their phone, each on their own timing. `IdleAnimations` turns it off.
- Employees chat in speech bubbles about your base, product, money, wage and the police, in all 8 game languages.
  - `StaffChatter`: off, rare, normal (default) or chatty
- Keep watching the waiting crew and they react: they notice you, talk to you, act busy, show off a dance and relax once you leave.
- Employees raise their hands when you watch them with a weapon out, and turn their heads to whoever they answer.
- Your own lines: drop a JSON pack into `UserData/Based/Chatter/`.

### For mod authors
- `BasedApi.RegisterPack(json)` adds lines; `RegisterFact` and `RegisterPlaceholder` add conditions and text slots.
- `BasedApi.Raise(propertyCode, trigger)` sends an event employees talk about; `RegisterIdleActivity` adds an idle animation.
## [1.5.5] - 2026-12-09

### Fixed
- Employees beyond the Bungalow's first five wait outside beside the others instead of in the middle of the first room.

## [1.5.4] - 2026-12-09

### Fixed
- The finished Storage Unit takes 8 employees again with Operations Manager, which set its limit back to 3.
- Employees waiting outside the Storage Unit no longer block the stair to the upper floor. They now wait in the yard's corner by the bus stop.

## [1.5.3] - 2026-12-09

### Fixed
- The motel cellar's last night ("Walls and stairs") no longer pauses when furniture stands in the annex. Only the north wall row has to stay clear. Needs MapExpansions 1.8.2.
- The false wall's skirting board matches the side walls again after a later construction night in the annex.

## [1.5.2] - 2026-12-08

### Fixed
- No more micro-stutter every few seconds while moving around, mostly on saves without the motel expansion.
- The temperature heatmap now covers the Bungalow storey, sunroom and deck and the Storage Unit upper floor. Needs MapExpansions 1.8.1.

## [1.5.1] - 2026-12-07

### Fixed
- The dead drop behind the motel office opens again. It did nothing until you had met Mr. Vance.

## [1.5.0] - 2026-12-07

### Added
- Ready for game update 0.4.8 (also runs on 0.4.7).
- Texts follow the game language: German, French, Spanish, Italian, Portuguese, Japanese and Chinese.

### Fixed
- Based notifications show an icon instead of an empty white square.

### Changed
- Needs MapExpansions 1.8.0, S1API 3.2.5, Personnel 2.9.2 and Sideload 1.37.0 or newer.

## [1.4.0] - 2026-12-07

### Added
- Motel Room: three new expansions, an annex, a back room on the canal side and a loading dock on the turning circle.
- A hidden cellar under the annex, found on rainy nights, and its tenant Mr. Vance with his own story, trade and wares.

### Fixed
- Rain no longer falls inside the Sweatshop's new rooms, seen from the old part of the building.
- Employees stuck on a roof or under the floor at your properties walk back on their own, and the clipboard works on them again.
- Co-op: construction sync resumes once a failed build stage applies again.
- A build stage that fails at one property no longer holds back the stages of the others.

### Changed
- Needs MapExpansions 1.7.0, S1API 3.2.5, Personnel 2.8.3 and Sideload 1.36.7 or newer.

## [1.3.4] - 2026-12-02

### Fixed
- Sweatshop and Bungalow: workers keep going into the new area when a bed or rack closes off another way in.

### Changed
- Needs MapExpansions 1.6.1 or newer.

## [1.3.3] - 2026-12-01

### Fixed
- Sweatshop: when another mod already uses the loading dock slot, the dock is left out instead of stopping construction
  and blocking saving. A notice names the other mod.
- The build plan can undo a build that stands without its dock, for a full refund.

### Changed
- Needs MapExpansions 1.6.0 or newer.

## [1.3.2] - 2026-11-27

### Fixed
- A save with a started build now says the construction is paused when a required mod is missing, and names the mod.
  The build and the money stay in the save.
- Bungalow: employees wait on the gravel beside the outside stair instead of getting stuck under it.
- Bungalow: the carport's second loading bay is marked "2" instead of a second "1".
- Sweatshop: the graffiti spot on the south wall sits on the finished wall instead of floating in front of it.

## [1.3.1] - 2026-11-23

### Fixed
- Ray's menu shows "I want to expand one of my properties." and "I lost my building plans." again when another mod
  removed them. Based names that mod in the log.
- Bungalow sunroom: wall items (lamps, shelves, signs) can be hung on the house wall inside the sunroom.
- Bungalow storey: the roof's graffiti spot sits on top of the new storey and can be sprayed again.
- Storage Unit: the construction crew reaches all its work spots in the loft, on the walkway and in the south room.

## [1.3.0] - 2026-11-23

### Added
- Bungalow expansion: Ray sells a building permit for $1,500 and four builds, one at a time.
- Second storey with a balcony and an outside stair: $6,000, built over 6 nights.
- Sunroom on the west side for $4,000 over 3 nights, a deck on stilts down the slope for $2,000 over 2 nights.
- Double carport over the drive with a second loading bay for $1,500 over 2 nights; rain stays out from under it.
- A crew you can watch builds it night by night; this site has no foreman to tip.

### Changed
- MapExpansions 1.5.0 or newer is now required.

### Fixed
- Wall items like the Modern Wall Lamp can be placed on the upstairs walls of the Storage Unit and the Bungalow storey.

## [1.2.5] - 2026-11-20

### Fixed
- Hiring into the finished Sweatshop with Actually Working Employees installed no longer throws errors or loses
  employee spots.

## [1.2.4] - 2026-11-19

### Fixed
- Mushroom beds, spawn stations and drying racks placed upstairs in the Storage Unit before 1.2.3 load again.
- A world already saved with 1.2.3 no longer holds them. Only a copy of the save from before that update brings them
  back.

## [1.2.3] - 2026-11-19

### Fixed
- The upstairs rooms of the Storage Unit count as one build area: racks and other items fit across the lines
  between them.
- Items already placed upstairs keep their spot when you load an older save.

## [1.2.2] - 2026-11-18

### Fixed
- Ray's office menu keeps the building plans and expansion entries when another mod swaps in its own copy of his
  estate agent talk.
- If Ray's entries are still missing, the log says once per load which check left them out.

## [1.2.1] - 2026-11-17

### Fixed
- Storage Unit: workers waiting for work gather at the fire barrel and the outside stair instead of standing in
  the hall.
- Sweatshop workers no longer stand still and stop working when another mod allows more employees than Based plans
  for.

## [1.2.0] - 2026-11-17

### Added
- Storage Unit expansion: Ray sells a loft with an outside stair, an east room, a south room and a second loading bay.
- Each build takes several nights, and a crew you can watch does the work.
- Tip the foreman in cash or product to cut the construction trash.

### Changed
- Construction workers take short breaks during working hours.
- MapExpansions 1.4.0 or newer is now required.

## [1.1.6] - 2026-11-11

### Fixed
- The project folder works again with S1API 3.2.1: you can take it, buy a copy from Ray and hang it on a wall.
  Ray no longer asks you to make room in your pockets when there is room.

## [1.1.5] - 2026-11-09

### Fixed

- Without S1API installed, Mrs. Ming says which mod is missing instead of Based failing silently.
- With MapExpansions older than 1.1.0, Based stays off and names the update instead of the Ming expansion failing.

## [1.1.4] - 2026-11-06

### Fixed
- The corner by the north window of the finished Sweatshop expansion can be built on when another mod removes the
  sink there.

### Changed
- Based asks for MapExpansions 1.2.0, which this fix needs. With an older one Based still runs, the corner stays
  blocked and `MelonLoader/Latest.log` warns.
- The Thunderstore page links the required mods on Nexus Mods and GitHub, for when Thunderstore can't install them.

## [1.1.3] - 2026-11-05

### Fixed
- Employees who were upstairs in the Sweatshop expansion when the save loaded no longer get stuck there, so the handler
  empties the loading dock again.
- Employees no longer end up on the Sweatshop roof while waiting. They wait in the yard by the outside stairs.

### Changed
- Based asks for MapExpansions 1.1.0, which both fixes need. With an older one Based still runs and warns in
  `MelonLoader/Latest.log`.
- Based stays off with an S1API older than 3.2.1, and Mrs. Ming says so.
## [1.1.2] - 2026-11-05

### Changed
- Based asks for MapExpansions 1.0.4, which fixes employees ignoring storage and drying racks in the new part of the Sweatshop.
- With an older MapExpansions Based still runs and warns in `MelonLoader/Latest.log`.
- When a required mod is missing, Mrs. Ming says what is wrong with it: not installed, in the wrong folder or too old.

## [1.1.1] - 2026-11-05

### Fixed
- Co-op: a friend joining your game no longer hangs on "Syncing" when a project folder hangs on one of your walls.

## [1.1.0] - 2026-11-02

### Added
- Loading dock for the Sweatshop: after the expansion the project folder offers it for $1,500, built in one night of sleep.
- The dock sits in the yard behind the restaurant. The Sweatshop now shows up in the Deliveries app and the van parks there.
- Employees can unload the van at the dock with a packager route.
- Order further stages in the project folder itself. Mrs. Ming only handles the first expansion.
- Lost the folder? Ray at Ray's Realty sells a copy of the building plans for $200 cash, for each property with a Based expansion.

## [1.0.1] - 2026-11-02

### Changed

- Thunderstore and Nexus Mods may now review the mod files: the license names their package review as an exception.

## [1.0.0] - 2026-11-02

### Added
- Expand the Sweatshop: ask Mrs. Ming for more space, $1,000 for the rights, $3,000 for construction.
- A crew builds it over four nights: breakthrough, frame, roof and interior, each one visible in the world.
- A project folder shows how far the work is: open it from your hand or hang it on a wall.
- 42 m² more on the fourth morning: place stations and storage in it, and hire 3 employees instead of 1.
- Co-op: the player who clicks pays and the host decides. Every player needs the mod and the same NPC packs.
