# Plan: planet pack, star system and interstellar mod support (todo PLANET-MOD-SUPPORT-PRIORITY)

Status: RESUMED 2026-12-21. Ranks 1 (Outer Planets Mod) and 2 (calendar mods) were flown green on
2026-12-22 in lane OPM-1 (run `2026-12-22_0139`; details in the todo entry). ResearchBodies and Minor
Planets Expansion followed by 2026-12-25; the rest waits for the owner's word.

**Only mods whose source is public (owner, 2026-12-28).** Parsek does not support, download or test a
mod that comes only as a closed download; for a planet pack the source is its config files. The rule and
what was checked: `docs/dev/plans/part-mod-support-priority.md` section 1. On this list no public source
was found for Extrasolar Planets Beyond Kerbol and Kerbol Origins.

Before that, this list was
SAVED FOR LATER ANALYSIS (owner, 2026-12-16) with nothing built: on the scope question the owner chose "Nothing now" (2026-12-16 13:38Z), then asked for this ranked list to be kept in the
repo for later analysis (14:18Z). The ranking is Claude's proposal; the owner has not reordered
it yet. Gaps are read from Parsek's code and notes plus the mods' public pages and source; of the
planet packs only Outer Planets Mod and, since 2026-12-25, Minor Planets Expansion have been flown (section 3).
Working copies of the same material:

- ranked list: https://claude.ai/artifact/XvZ9jsV7BswTHTXroYrRz3
- the longer analysis (code audit, interstellar travel methods): https://claude.ai/artifact/XAmqWPwZqYhjZyb2zn9VQU

The list was made the same way as the part mod list (`docs/dev/plans/part-mod-support-priority.md`):
start from what is already supported, gather candidates by CKAN downloads, read how each meets
Parsek, size the gaps, move replacements and overhauls to a left-out list, rank popular mods with
small or medium work first.

## 1. What support means for a planet or star mod

A planet mod changes the bodies Parsek records around, not the parts it draws, so most of it
already works. Recordings keep each body's name (the column layout maps names through a string
table, `Recording/TrajectorySidecarV2.cs`); every playback path looks the body up in the running
game and skips a missing one with a Warn line (`ParsekFlightGhostPositioner.Points.cs`,
`ParsekKSC.Playback.cs`, `GhostPlaybackEngine.ReentryFx.cs`); loop timing, warp limits and orbit
maths read sizes, atmospheres, SOIs and rotation from the game (`Missions/MissionPeriodicity.cs`
`IBodyInfo`, `Missions/MissionLoopUnitBuilder.cs` body digest, `Recording/StockWarpAltitudeLimits.cs`).
Gaps fall into four kinds:

- Game state, time (closed 2026-12-21, rank 2): Parsek's own dates, durations and route intervals
  used a fixed 6 h / 426 d or 24 h / 365 d calendar, while packs with their own calendar
  (Kronometer) change stock's clock. They now read `ParsekTimeFormat.Calendar`, which follows
  `KSPUtil.dateTimeFormatter`.
- Game state, home and launch sites: a home world other than Kerbin works since todo
  PLANET-PACK-HOME-WORLD-LITERAL (`Recording/HomeWorld.cs`); about 35 production lines still
  default a missing body name to "Kerbin" (that entry's residue). Launch-site safety zones follow
  every registered site on every body, and a moved KSC, since 2026-12-22 (launch site list, section 9).
- Look: replayed solar panels turn towards `Planetarium.fetch.Sun`
  (`Ghost/GhostPlaybackLogic.SynthesizedMotion.cs`), and smoke lighting reads the same star
  (`Ghost/GhostPlaybackLogic.SmokeTrailFade.cs`): wrong around another star.
- Motion: a ship you fly whose orbit changes while it is on rails replays on the old orbit, because the
  recorder stores one orbit per stretch on rails and never checks it for a change. A ship in the
  background is checked since 2026-12-27 (todo UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT).

Already supported and used: Kopernicus with the stock system (README Supported Mods), and the
body visual mods Scatterer, EVE, Parallax and Distant Object (README; flown on the `steam-mirror`
install). The `modded-compat` profile carries Kopernicus with no planet pack.

Safe by design, no fix needed: recording cuts version 4 judge "this coast meets a moon" from a
frozen stock body table, and a body whose name, radius or SOI does not match it is reached only
by a real SOI change (`Recording/SplitRuleV4.Facts.cs`, `docs/dev/design-split-rule-v4.md` 3.1).
In a modded or rescaled system that gives fewer cuts at transfer burns, never a wrong cut.
CORRECTED 2026-12-28 for rescaled systems: the code compares only the name, so a larger Kerbin is taken for the stock
one and a wrong cut is possible (section 6, step 3).
CORRECTED 2026-12-21 by running the judge on made-up flights: a body missing from the table is not
reached by its SOI change either and no burn around it is cut, and a body the pack moves (Eeloo) can
give a wrong cut. Cuts only decide how a flight is divided into rows.
CLOSED for new flights 2026-12-28 by split rule version 5, which reads the running game's bodies in any system that is not
stock's (`docs/dev/design-split-rule-v4.md` 13). Flights saved before keep their rows.
Version 3 reads the live body table and falls back to stock values only when the live read fails
(`Recording/RecordingOptimizer.BurnCuts.cs`).

## 2. The ranked list

Downloads are CKAN lifetime totals (section 5).

| Rank | Mod or family | CKAN downloads | What a player sees wrong today | Work |
| --- | --- | --- | --- | --- |
| 1 | Packs that add planets to the stock system: Outer Planets Mod, Promised Worlds, Cosmic Serenity, Minor Planets Expansion | 0.57M / 0.33M / 0.23M / 0.10M | Outer Planets Mod: replays around its planets flown green 2026-12-22; Minor Planets Expansion: pinned 2026-12-24, 46 made-up flights at its bodies computed as loops and as routes, lanes OPM-10 to OPM-13 (three loops, one supply route) flown green 2026-12-25; the other packs never flown. With Outer Planets Mod, Eeloo becomes a moon of Sarnus, so Eeloo replays made before the install follow the old Eeloo | Small, measure only |
| 2 | Calendar mods: Kronometer (used by GPP and JNSQ), RSS DateTimeFormatter | 0.08M / 0.44M | DONE, flown with Kronometer 2026-12-22: Parsek's dates, durations, route intervals and Warp to time follow the game's formatter | Done |
| - | ResearchBodies: planets hidden until found (owner go 2026-12-22, ahead of the ranks below) | 0.11M | DONE, lane RBD-1: replays find nothing, its money is counted once, and finds and research come back at their own date after a rewind | Done |
| 3 | Real Solar System on its own, with KSC Switcher | 1.33M / 0.56M | Earth as home already works; to measure: 10x distances, the moved launch site | Medium, measure first |
| 4 | Galileo's Planet Pack | 0.26M | Gael as home already works; own calendar (rank 2); to measure: launch to orbit and replays in a new system | Medium, measure first |
| 5 | Rescaled stock systems: Sigma Dimensions, JNSQ, Rescale | 0.19M / 0.09M / 0.03M | Supported since 1.0.7, section 6: flown at 2.5 times 2026-12-28 and in JNSQ 2026-12-30; a few computed loops and routes still behave worse than in stock. Launches and landings recorded there are step 5, not started | Medium, step 5 left |
| 6 | Packs with other stars: Kcalbeloh System (with Singularity), Extrasolar Planets Beyond Kerbol (no public source found, so not supported), Real Exoplanets, Grannus Expansion | 0.31M / 0.11M / 0.05M / 0.04M | Replayed solar panels face Kerbol; Kcalbeloh's wormhole crossing not checked; map drawing 29 light-years out not checked | Small for panels, medium for the rest |
| 7 | Custom Asteroids | 0.10M | Changes where asteroids and comets appear; not tried with Parsek's asteroid and comet handling | Small, measure only |
| 8 | Sigma Binary | 0.09M | Two planets orbit an unseen centre body; map lines and loop timing not tried with it | Small, measure only |
| 9 | Interstellar engines: Alcubierre Standalone (warp drive), PersistentThrust (thrust in time warp) | 0.34M / 0.16M | Replays follow the orbit from before the burn and then jump; warp drive flights not tried | Large; not worth it unless players ask |

## 3. What each one needs

1. Packs that add planets. Pin Outer Planets Mod on a copy of the `modded-compat` profile
   (`harness/provision/pins.toml`). Fly a few existing daily lanes there to show Kerbin flights
   are unchanged, and add one lane that injects synthetic recordings around Sarnus and Urlum and
   checks flight, map, Tracking Station and Rewatch drawing. (Done for Outer Planets Mod
   2026-12-22, lane OPM-1; Minor Planets Expansion below; the other packs are left.) The user guide says that adding or
   removing a planet pack mid-save is not supported, as in stock KSP.
2. Calendar mods. BUILT 2026-12-21: `ParsekTimeFormat.Calendar` reads the minute, hour, day and
   year from `KSPUtil.dateTimeFormatter`, stock values when it is stock or unusable; every Parsek
   time text, typed interval and Warp to time follow it (todo PLANET-MOD-SUPPORT-PRIORITY has the
   detail). Flown with Kronometer 2026-12-22 (OPM-1). Left: one look in game with RSS DateTimeFormatter, whose printed
   date form was not read; if it prints months, Warp to time counts Year and Day from the game's start.
   ResearchBodies (not ranked, asked for on 2026-12-22). BUILT 2026-12-23, todo RESEARCHBODIES-SUPPORT:
   what it does and the rule are in `docs/dev/mod-compatibility-notes.md` "ResearchBodies". Not tried
   with a planet pack; its telescope and Observatory finds go by body name, so a pack's planets take
   the same path.
3. Real Solar System on its own. A test install with RSS and KSC Switcher, without RP-1 or
   Principia. Check launch to orbit, a Moon flight replay, and that the launch-site safety zones
   find the moved launch site. The kRPC mission library assumes stock numbers (for example the
   70 km atmosphere in `harness/missions/*.schema.toml`, `"Kerbin"` targets in the mission
   shells), so its missions first need body numbers read from the game.
4. Galileo's Planet Pack. Its own test install: launch from Gael, Space Center replays and Space
   Center supply routes on Gael, calendar from rank 2.
5. Rescaled systems. Next in line since 2026-12-28 (owner); the steps are in section 6.
6. Packs with other stars. Replayed solar panels and smoke lighting read the nearest star, or
   the star Kopernicus marks as current (to check in Kopernicus' source), instead of
   `Planetarium.fetch.Sun`. Read how Kcalbeloh's wormholes move a ship: if they go through
   `FlightGlobals.PrepForOrbitSet` / `PostOrbitSet`, Parsek already records the jump as a seam
   (`Recording/FlightRecorder.CheatTeleport.cs`, `Patches.CheatTeleportPatch`). Then one heavy
   test install (KSPCommunityFixes, Singularity, Kopernicus Expansion, large textures; measure
   memory before flying it beside other copies) and a wormhole crossing lane from a prepared
   save. Kcalbeloh sits 271.8 Tm from Kerbol by default ([readme](https://github.com/jcyuan06/Kcalbeloh-System)).
7. Custom Asteroids. Pin it on the planet pack install and re-run the asteroid and comet lanes
   from the 2026-11-15 asteroid work.
8. Sigma Binary. Pin it with the Duna and Ike pair, record a flight to Duna, check the map lines
   and a looped replay.
9. Interstellar engines. PersistentThrust calls `vessel.orbit.Perturb` every physics frame while
   the ship is in time warp (`src/PersistentThrust/PersistentEngine.cs` line 507,
   [repository](https://github.com/sswelm/PersistentThrust)); the recorder would need to notice
   an orbit that changes while on rails and store a new orbit piece each time it moves more than
   a set amount. Background ships have that since 2026-12-27; the active ship does not. KSP Interstellar Extended's
   Alcubierre drive puts the ship on rails, adds many times light speed to its velocity with
   `Orbit.UpdateFromStateVectors` and takes it off rails in one frame, then flies in physics
   (`FNPlugin/Propulsion/AlcubierreDrive.cs` lines 460-465,
   [repository](https://github.com/sswelm/KSP-Interstellar-Extended)); it needs a test flight
   before any plan. Both need a design doc.

### Minor Planets Expansion (owner request 2026-12-24, read from release 1.1.1)

- It belongs with Outer Planets Mod: CKAN makes that a requirement, and the mod moves five of its bodies (Crokslev, Ervo,
  Havous, Mracksis, Soden) to orbits between and past the outer planets when it finds the folder `OPM`. The two change
  none of the same bodies, except that the optional part (`MPE/Bonus`) gives Eeloo new ground, so a recorded landing on
  Eeloo from before the install may stand above or in it.
- Configs and textures only, no plugin: 15 bodies, 10 planets of the Sun and 5 moons, 0.55 to 192 km in
  radius. What is unlike any planet before: paths past the lightest (Lint Mikey, Edas, Geito, Kal, Flake) whose semi-major axis is
  under a metre (todo GHOST-FAST-ESCAPE-FROM-A-TINY-MOON), Geito going round backwards (102 degrees;
  162 when the player sets the pack's own `GeitoNerf`) on an orbit
  stretched by 0.967, and Soden, whose year is 12,000 Kerbin years.
- Faults of the mod itself, not Parsek's: Vant lists seven warp limits where stock reads eight, so stock's fastest
  warp fails there; Crokslev's place on its orbit does not follow the patch for Outer Planets Mod (it edits a key the body does not
  write); KiKi's sphere of influence is written under a name Kopernicus does not read, so the game works it out.
  Release 1.1.1 names the rock textures of Flake, Havous and Kal without the ` [Diffuse]` at the end, so Kopernicus
  (release 242 and later) shows its "Missing Textures" window at the main menu. Up to Kopernicus 257 it stays open in every
  later scene and locks the controls while the pointer is over it; its Close button ends it. The authors have the
  right names since April 2026, not released yet; Kopernicus closes the window on a scene change since 2026-12-08, not
  released either. The test install carries the right names (`harness/provision/gamedata/ParsekTestMinorPlanetsTextures`).
- The mod's own page says stock's maneuver tool does not work with it.
- What still breaks in a loop or a route at its bodies has the same causes as elsewhere, each named with its owner in
  `MinorPlanetsMatrixTests`: stations at another planet, waits at a sphere's edge, rare launches, and planets on very
  oval or tilted orbits (todo LOOP-FROM-AN-OVAL-PLANET-TIME-DOES-NOT-FIT).

## 4. Left out or only noted

| Mod | CKAN downloads | Decision |
| --- | --- | --- |
| Principia | not on CKAN | Recommended unsupported: n-body gravity moves every ship off a fixed orbit, and Parsek records and replays fixed orbits. |
| Realism Overhaul, RP-1 | 0.99M / 0.58M | Left out (owner, 2026-12-16): whole-game overhaul with its own career (as in the part mod list). |
| KSP Interstellar Extended | 1.01M | Left out (owner, 2026-12-16; part mod list): its own power, heat and resource physics, plus the engines of rank 9. |
| Kerbal Konstructs | 0.68M | Supported since 2026-12-22; on the launch site list (`docs/dev/plans/launch-site-mod-support-priority.md`). |
| Kopernicus | 1.41M | Works already with the stock system (README). |
| Scatterer, EVE, Parallax, Distant Object | 2.71M / 4.47M / 2.09M / 0.89M | Works already: README and the `steam-mirror` install. |
| PlanetShine | 0.72M | Works: tested in game by the owner (2026-12-24, README). |
| Kopernicus Expansion | 0.39M | Expected to work for its looks; its wormholes are frozen on CKAN, and Kcalbeloh's wormhole is covered by rank 6. |
| Rational Resources | 0.09M | Supply routes move resources by name; the second gas it gives every intake is no cargo (~~ROUTE-COUNTS-INTAKE-ATMOSPHERE-AS-CARGO~~). |
| Small total conversions (Beyond Home, Strange New Worlds, New Horizons, Other Worlds) | under 0.06M each | Covered by the kind they belong to (ranks 1, 4 and 6). |
| Kerbol Origins | 0.04M | No public source found, so not supported (rule of 2026-12-28). |

The README's table "Not supported yet" (owner, 2026-12-28) names other star systems and planet packs (ranks 1, 3, 4 and 6, but
for the two packs that are done) and interstellar engines (rank 9) with the reason: "we may support them in the future
but not yet". The PR that adds one takes it out of that table.

## 5. Suggested first step, and how popularity was measured

First step when resumed: the calendar fix (rank 2, built 2026-12-21) plus one test install with Outer Planets Mod
(rank 1) running the existing daily lanes: one small code PR and one PC turn, which tells whether
add-on packs need anything before a larger pack is tried. Each pack then lands as its fixes, the
pack pinned on a test install, and its name in the README's Supported Mods row for planets and launch sites,
with its details in the user guide (Supported Mods in Detail), which says that other planet packs are not tested.

Popularity: CKAN's own download totals, read 2026-12-16 from
https://github.com/KSP-CKAN/CKAN-meta/blob/master/download_counts.json . They are lifetime
totals, so older mods rank higher than their current use. A mod installed as a dependency counts
every mod that needs it (RSS DateTimeFormatter, KSC Switcher and Singularity come in with their
packs), Real Solar System's count includes Realism Overhaul players, and installs from SpaceDock,
CurseForge or GitHub (Principia) are not counted.

## 6. Rescaled systems, looked into on 2026-12-28 (todo RESCALED-SYSTEMS-SUPPORT)

The owner, 2026-12-28: "we should also in parallel look into how we can support JNSQ and other rescales, seems like
a good first step before any other star systems". Read from source and computed first; what was flown since is in the steps below.

**What the mods do.** All public source.

| Mod | What it is | Size of the system |
| --- | --- | --- |
| Sigma Dimensions 0.11.7 | A Kopernicus plugin of 60 KB that scales whatever system is installed, by numbers in a config | any |
| Rescale! 1.0.2.8 | Configs for Sigma Dimensions, public domain, 2.5 to 10.6 times | stock bodies, larger |
| JNSQ 0.10.2 | Its own system of 32 bodies with stock names and new ones (Lindor, Nara, Hamek and others), its own ground, a day of 12 h and a year of 365 days with Kronometer | about 2.7 times stock. 4 GB on disk, 16 GB of memory recommended |

| MRKI 2.0.0 (KerbalHub, asked for by the owner 2026-12-28) | The stock bodies made again: configs and textures, no program of its own. Needs Kopernicus Expansion, Sigma Dimensions and NiakoUtils (public source, 477 lines, only a smoother height map) | Kerbin 1,602 km, the size of JNSQ's; 24 h days, 12 months. Stock size and 4 times larger are options. 5 GB on disk |

**MRKI**, read and computed, not flown: safe, nothing to build for it, and what is open for JNSQ is open there too. New beside JNSQ: Bop and Pol go round backwards, Minmus circles
inside the Mun's orbit, Tylo has air; the bodies keep their stock names and the Space Center its place. Of 407 made-up loops and routes, with the grown limits: 372 as in stock, 7 better,
22 worse, 6 cannot be made up. Never add it to a game under way. No lane of its own: the install of step 4 covers the size.

KSRSS and the "real date" add-on for JNSQ have no public source and stay out. Speeds grow with the square root of the size: a low orbit round
Kerbin is 1.6 times faster in JNSQ and 2.5 times larger stock, 3.2 times at 10 times.

**What works as it is** (read in the code): home world, calendar, sizes, air, warp limits, launch sites and their safety
zones, first-time records, heat effects, and every orbit and landing of a replay come from the running game. The computed loops
and routes, 406 made-up flights each as a loop and as a route, against the same flight in stock:

| System | As in stock | Better | Worse | Cannot be made up there |
| --- | --- | --- | --- | --- |
| Stock, 2.5 times larger | 384 | 8 | 10 | 4 |
| Stock, 10 times larger | 364 | 4 | 34 | 4 |
| JNSQ | 366 | 9 | 29 | 2 |

62 of these loops and routes are tests (`RescaledMatrixTests`, with the worlds in `RescaledTable` and `JnsqTable`).

**What does not, and the steps:**

| Step | What the player sees today | Work | State |
| --- | --- | --- | --- |
| 1 | A replayed ship on ground above 10 km can sink into it (in stock on Bop) | small | done 2026-12-28, stock ground in lane H43, scaled ground in PP-136 |
| 2 | Some loops and routes to a moon with a station and a base jump 3 to 16 km at the edge of the moon's space, because the limits in m/s are stock speeds | small to medium: the rule, the simulator, then the code | built 2026-12-28 (rule G9, `SpeedLimits`), on the simulator first; flown green 2026-12-29 (PP-137, PP-138) |
| 3 | Flights can be cut into rows at the wrong place when saved. Replays are right | medium: split rule version 5, which reads the bodies of the running game when a flight is saved | the owner's go 2026-12-28 ("Yes, both parts"); done the same day, proven in lane PP-136 |
| 4 | Not known until 2026-12-28: nothing had been flown in a larger system | medium: a test install with Sigma Dimensions and Rescale at 2.5 times (small in memory), one lane with injected replays and two or three with made-up loops and routes | go given 2026-12-28; install `modded-rescale` and lanes PP-135 and PP-136 flown green the same day; PP-137 (a loop) and PP-138 (a route) came with step 2, green 2026-12-29 |
| 5 | Launches and landings recorded there, not made up | medium: the mission scripts have to read the air and the sizes from the game (70 km is written into `harness/missions/*.schema.toml`), and a rocket with more fuel | after step 4 |
| 6 | JNSQ itself, on its own install | medium, slow and heavy: a 2 GB download, 3.6 GB on disk, up to 6.6 GB of memory | the owner's go 2026-12-29 ("ok, do it, but remind me to cleanup after they're done"); install `modded-jnsq` and lanes PP-165 (the pad, first and alone: it measures the memory), PP-166 (a looped landing on Edna), PP-167 (a loop to a Minmus station and base) and PP-168 (a supply route from the pad to a Minmus station), all flown green 2026-12-30 |
| 7 | README: the mods in the Supported Mods table | small | done: Sigma Dimensions with step 2, JNSQ with step 6 |

Adding or removing a rescale in a game under way stays unsupported, as for every planet pack: saved flights keep the orbits of the old sizes.

**For step 2.** Rule G5 (`docs/dev/route-and-loop-rules.md`) allows 100 m/s for aiming at a landing place, a launch site or a fixed direction. Other limits are
speeds too: 1,000 m/s for a turned way in past another planet, and 700 m/s from which a burn far from any planet stays (a number of the build,
not a ruling). The owner, 2026-12-28: one rule for the three, they grow with the speed of a low orbit round the home planet, so stock stays exactly as it is (G9).
Measured on 406 made-up flights, each as a loop and as a route, how many are worse than in stock with the stock numbers and with the grown ones: JNSQ 29 and 25,
2.5 times 10 and 4, 10 times 34 and 26. The 100 takes the jumps at Minmus away and a wait of 6.6 days at the edge before Gilly in JNSQ; the 1,000 some rare launches at 10 times;
the 700 a wait of 83 days of a flight past Eve that burns on the way to Moho. Two get worse, both at 2.5 times: a landing on Gilly then waits 5.8 days at the edge, as the same flight does in stock (4.2 days),
and a loop to orbits of Laythe and Vall jumps at an edge (1.35 radii of that space), again as in stock (1.33).
The 2 m/s from which a station counts as moved stays.
