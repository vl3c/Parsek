## Parsek 1.0.4

You can now rewatch a whole mission from the Space Center, and Watch follows a ghost anywhere in the system, at any distance and warp, while your own ship stays safe. Ghosts look closer to the real craft, the Mission Profile reads missions the way you flew them, and rewinds keep more of your career. Saves from 1.0.0 to 1.0.3 load unchanged.

### Mission Rewatch

- **Rewatch a mission from the Space Center.** The Missions window's Rewatch button replays it from the launch pad. At the end, or on [ or ], a 5 s countdown takes you back to your save as it was.
- **The rewatch stays on its mission.** W and Watch reach only its vessels, nothing switches vessel, and Rewind, Warp to and spawn controls are greyed.
- **Jump to any part of the mission.** F opens the mission's Profile; a row's >>> button warps there and stops just before it. Warp slows down one step at a time so the scenery keeps up.
- **Leave any time.** The pause menu's Space Center and Main Menu ask first, then restore your save; closing the game restores it too.

### Ghost Watch

- **Watch a ghost far from your ship.** Watch follows a ghost to any body and distance, in map view and under time warp; [ or ] brings you back.
- **A far watch follows the whole flight,** across recordings and moon crossings, keeping your warp, camera angle and zoom. A ghost that ends in orbit or landed stays in view.
- **Your ship comes back as you left it,** with your camera view.
- **Click a ghost's map marker to watch it,** and drag the Watching box where you like.
- **Watch ends cleanly.** Warp drops to 1x, a 5 s countdown shows at a recording's end, and a ghost that turns real no longer switches you to it.
- **Watch fixes:** Scatterer and EVE clouds no longer flash, the map stays on the watched ghost, the pause menu works, and watches of loops and dockings keep following.

### Ghosts Look Like the Real Craft

- **Engine flames, smoke, RCS jets and reentry fire show at any time warp.**
- **Reentry fire, crashes, splashes and launch dust look like stock's,** and they stay where they were made instead of following your ship. Firefly users get ghost reentry flames again.
- **Parts move like the real ones:** bays, panels, legs, chutes, hinges, servos, pistons and control surfaces, at the real speed.
- **Staging drops the right shrouds and fairings,** and decouplers puff when they fire.
- **RCS puffs only from the nozzles that fire** (new flights).

### Mission Profile and Log

- **The Profile reads missions the way you flew them:** burns close together are one maneuver, legs run orbit to orbit, descents read back from the landing, and rendezvous starts at the burn up to the partner.
- **One row per engine burn** in the Mission Log and Profile, and the Recordings table groups rows under Profile sections.
- **A vessel's Log lists what you did to its parts** and where its science data went.

### Rewinds, Re-Fly and Saves

- **After a rewind and fast-forward, milestones, records, flight counts and orbiting debris come back as they were.**
- **Rescues, ground science, placed parts and grabbed asteroids** wait as ghosts until the later flight that uses them.
- **A ship a later mission uses can't be flown or re-flown out from under it;** Fly and Switch To say why.
- **Saving is faster** in careers with many recordings, and F9 loads onto the vessel you saved on.
- **Re-Fly fixes:** a recovered stage stays recovered, its crew comes home, and leaving right after a separation keeps its Re-Fly point.

### Map and Loops

- **A ghost's map line shows only where it is now,** no longer drops out, and no longer draws a flight before it starts.
- **Looped missions show their boosters and the first launch,** and each copy in an overlapping loop ends on time.

### How It Was Checked

- 44,645 automated tests pass on Windows in Debug and Release (+5,387 since 1.0.3).
- The nightly tier (321 lanes) was flown on the 1.0.4 code. The one regression it found is fixed and its lanes were re-flown green. The Mission Rewatch lanes pass on the final build.
- A Mission Rewatch of a Minmus landing mission was played on a modded install (Scatterer, EVE, Parallax) with no Parsek errors in the log.

**Requires:** KSP 1.12.x with HarmonyKSP, ClickThroughBlocker and ToolbarControl (CKAN installs them for you).

**Install:** with CKAN, or download `Parsek-v1.0.4.zip` and copy the `Parsek` folder from it into `GameData/`, so the DLL ends up at `GameData/Parsek/Plugins/Parsek.dll`. The separate `Parsek.version` file is for version checkers; you do not need to download it. **Uninstall:** delete `GameData/Parsek`. Your saves are not touched.
