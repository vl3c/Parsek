# Mod Compatibility Notes

## Startup notices (any mod)
Parsek does not warn about which mods are installed; a mod it cannot cope with should degrade
with a log line (as RemoteTech does for ghost CommNet). The player hears about exactly two
startup EVENTS, once per process, through `StartupNotices.cs` (pure) and `ParsekHarmony.cs`
(collect + post):

- **Failed Harmony patches.** Every `[HarmonyPatch]` class maps to a player-facing feature by
  name prefix (`StartupNotices.PatchFeatureFor`; a nested class is keyed `Outer.Inner` by
  `PatchClassKey`, since inner names like `DisplayPatch` say nothing); the notice gives the failed count and up to
  three features. `StartupNoticesTests.EveryHarmonyPatchClass_MapsToAPlayerFacingFeature`
  reds when a new patch class has no rule, so add a prefix there with the patch.
- **Install location.** The loaded assembly named Parsek must sit in a folder directly under
  `GameData` (the toolbar textures load as `Parsek/Textures/...`). Nested `GameData`, a zip
  wrapper folder or a loose DLL posts a notice naming the found path. Folder-name case is not
  reported. A duplicate install is NOT detectable this way: `AssemblyLoader` keeps one entry
  per assembly name (the highest version), so only a stray copy that won the load is seen,
  and the notice wording covers that case.
- **Posting.** Stock `ScreenMessages` drops a post (returns null) from a scene-load REQUEST,
  which already sets `HighLogic.LoadedScene`, until `onLevelWasLoaded`. The poster waits for a
  playable scene to stay current 3 s, then posts through `ParsekLog.TryScreenMessage` and
  re-queues a dropped notice for the next frame.
- **Tests.** xUnit: `StartupNoticesTests` (text, feature map, install paths) and
  `StartupNoticePipelineTests` (`StartupNoticePoster` settle / scene-change / drop-retry,
  `ParsekHarmony.ApplyPatches` with real Harmony over a missing-target and a `Prepare()`-false
  class, failed patch to posted text end to end). Live: the `StartupNotices` in-game category,
  driven by `SN-1-startup-notices-clean-install` on the automation install, which also forbids
  every startup-notice line so a false alarm on a correct install reds the lane.

KSP version range and dependencies stay with `Parsek.version` and CKAN; a missing Harmony,
ClickThroughBlocker or ToolbarControl keeps `Parsek.dll` from loading at all, so Parsek cannot
report it.

## The check at startup (every supported mod)

Todo MOD-UPDATE-CHECK-AT-START. Parsek reads mods by name, with no reference to them, so a mod's update that renames a class or a field leaves nothing in the log by itself: the read finds nothing. `ModUpdateCheck.Run` (`ModUpdateCheckAddon`, once, at the first main menu) looks once at every mod in the table `Controllers/SupportedMods.cs`. Log only, no player message, and nothing is switched off by it.

- One WARN for each mod with something gone: `[Mods] <mod> <version> has another shape than the version Parsek knows, not found: <module or type>, <module>.<member>, ...`.
- One Info line always: `[Mods] Supported mods found: N, changed by an update: M [<mod> <version>, ...]`.
- A mod is found by the name of its DLL or by its `[KSPAssembly]` name (`LoadedMods`, the one lookup of a loaded mod: KSP overwrites `LoadedAssembly.name` with the second), or, when its DLL was renamed, by one of its part modules. A mod that renamed all of them reads as not installed, and so does the Info line.
- "a|b" in the table means one of the two is enough (the two TweakScale mods save other keys). "a:Boolean" also asks for the type, for a member used as it is instead of as text.
- What it cannot see: a member that is still there and means something else, and names that stand only in part configs (transforms, clips).

New support for a mod adds its line to `SupportedMods.All`. `ModUpdateCheckTests` reds on a row of `ModPartModuleTable` whose module is not in it, on a row column that is not checked, and on a name no other code reads.

## Any mod with its own saved state (rewind scope)
A rewind or Re-Fly restores stock state only, except for a mod with an adapter: SCANsat's maps come
back on their dates (`ModProgressKeeper`, `IModProgressAdapter`; design
`docs/parsek-game-actions-and-resources-recorder-design.md` 3.16). For every other mod four limits follow from that, stated for the
player in the user guide ("Other Mods and Rewinds"); none is fixable inside Parsek (replay-theory
audit 2026-11-04, tensions T3-T5, `docs/dev/done/research/replay-theory-audit-2026-11-04.md`):

- **Mod scenario modules come back at the rewind point** while Parsek keeps the committed future
  (T5). Parsek replays no third-party state, so a mod's own counters can disagree with it.
- **GameEvents already delivered to a mod are irrevocable** (T5). Nothing tells a mod that a
  rewind or Re-Fly took an event back.
- **An unannounced load** that a mod triggers without stock's load path is classified in-session
  and keeps memory's lists (T4); the stamp canary only warns. F9 and the Load menu are exact.
- **Ghosts are visible to vessel-counting contracts** (T3): a ghost keeps its recorded vessel type
  with Owned discovery, so a Contract Configurator vessel count can include it.
  Not measured by a lane yet.
- **Ghosts never announce a situation change** (todo GHOST-MAP-VESSEL-SITUATION-EVENTS): a ghost
  map vessel's `Vessel.updateSituation` is replaced by Parsek's orbit-only rule, so a mod
  listening to `GameEvents.onVesselSituationChange` (Contract Configurator's situation
  parameters, mission or achievement mods) never receives one for a ghost. A mod that POLLS
  `vessel.situation` still sees the ghost as FLYING / SUB_ORBITAL / ORBITING / ESCAPING (never
  LANDED, SPLASHED or PRELAUNCH), so a poll that counts Owned vessels can still include it (T3).

## Kerbal Konstructs and KSC Switcher (launch sites)
Supported from 1.0.6 (todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY, tested with Kerbal Konstructs 1.12.3.0
and KSC Switcher 2.2.0.0 on the `modded-sites` install, lanes KKS-1 and KSW-1; KSC Enhanced 2.0.0 since
1.0.7, lanes KSCE-1 and KSCE-2). The player rules are in
`docs/parsek-flight-recorder-design.md` 13.1 "Which launch sites" and the supply routes design,
"Launch sites".

- **Where the sites are.** Kerbal Konstructs registers each site as a `PSystemSetup.SpaceCenterFacility`
  (not in `PSystemSetup.LaunchSites`, where the Making History sites are), on any body, with one spawn
  point; the editor's launch-site list is built from both. It replaces the array when a site is
  added, so Parsek compares the array itself to notice a change (`LaunchSiteRegistry.ListVersion`).
- **Never use the position a spawn point stores.** Stock reads it off the world position, which is a
  float from the floating origin: at Duna's distance one step is 1 to 2 km. The mod registers its sites at
  the main menu, with the origin at the KSC, so a site on another planet is stored tens to hundreds of metres off
  (62 m and 138 m for the test pad on Duna in two runs, past the 50 m circle; the Mun's 0.1 m).
  Parsek adds up the transforms on the planet instead (`LiveHomeSpaceCenter.TryReadSpawnPoint`).
- **Stock's last site name is not cleared.** `FlightDriver.LaunchSiteName` keeps the last launch's site,
  so Parsek records a site's name only for a ship standing on that site's body.
- **KSC Switcher moves the scenery**, not the names: "LaunchPad" and "Runway" stay, their spawn points
  move. Parsek reads the spawn points (`LiveHomeSpaceCenter`).
- **Opening a site.** Kerbal Konstructs charges `OpenCost` with
  `Funding.AddFunds(-cost, TransactionReasons.Cheating)` right after `LaunchSiteManager.OpenLaunchSite`,
  in the same button of `BaseManager` or `BaseBossFlight`, and refunds `CloseValue` the same way. Until
  1.0.6 that was a Cheat row. Now the two windows open a `ModMoneyScope` and the money is filed as
  `Kerbal Konstructs: <site>`, counted once across a rewind (`Patches/KerbalKonstructsPatches.cs`). The
  site itself stays open through a rewind: the mod reads its scenario node only on the first load after
  the main menu (`KerbalKonstructsSettings.OnLoad` returns while `KerbalKonstructs.gameTime` is set). So
  it is paid once, and is open a little early. Cheating counts as the mod's money only inside a scope
  that says so (`takesCheatReason`), so a cheat made while the window is open stays a cheat.
- **A recovery near an open site pays twice.** `KerbalKonstructs.OnProcessRecoveryProcessing` runs after
  stock's payout and adds the difference to the open site's recovery value under `VesselRecovery` when that
  site is nearer than the KSC. Parsek files the second amount as `Kerbal Konstructs: recovery of <ship>`,
  one group per ship (the reason ends in the root part's `flightID`, which the player is not shown; a
  ship that splits off again in a Re-Fly keeps that number, while its own id is new).
- **Copies of stock buildings keep the stock ground names.** Kerbal Konstructs can place a copy of any
  stock building (KSC Enhanced's pads and runway are copies). Its colliders carry the original's tag, and
  stock writes that tag into `landedAt` on contact (`Vessel.SetLandedAt`), so a plane on "KSC Runway 2"
  reads "Runway". `FlightRecorder.ChooseStartSite`: a fresh rollout takes the site the launch went to; any
  other start takes the added site whose spawn point is within 50 m, before a stock ground name. Two stock
  rules still read the tag and are the mod's own limit: a ship left on a copied pad can count as standing
  on the stock one when the next rocket is launched there.
- **Destroyed copies.** Such a building's id is the placed object's Guid plus `_<n>`, a building of the
  mod's own the Guid alone (`AddedBuildings`); the Timeline names it by its site, else its model. Opening a
  site and the mod's "repair all" stand a destroyed building up through `DestructibleBuilding.Reset()`,
  which fires no event, so Parsek files the repair itself; without it the next recalculation knocked the
  building down again.
- **KSC Enhanced 2.0.0** (MIT, configs only) adds Launch Pad 2, Launch Pad 3, KSC Runway 2, KSC - Large
  Helipad 1 and other buildings around the stock space center, which stays where it is. In a career the
  sites start closed. Needs StockalikeStructures (GameData `OSSNTR`), OrdinaryKonstruction and
  TundraSpaceCenter: models and textures, no code.
- **Hangars are not supported** (owner ruling 2026-12-16): a stored ship leaves the world without an
  event Parsek could record.

## ResearchBodies (planets hidden until found)
Supported from 1.0.6 (todo RESEARCHBODIES-SUPPORT; read from the source of version 1.13.0). The mod
keeps, per planet, found or hidden plus a research percentage (scenario `ResearchBodies`, node
`RBGameSettings`), and shows it through stock's `CelestialBody.DiscoveryInfo` level and the map node
icons. No GameEvent announces a change.

- **Replays do not find planets.** `ResearchBodiesController.CheckVesselsSOI` walks every vessel at each
  scene start and `onVesselSOIChanged` hears every one; both end in `ProcessVesselToSOI`. A ghost map
  vessel carries its recorded type, so without the fence a replay would find the planet it orbits, be
  paid for it, and be billed for research every month it stays (`ResearchBodiesGhostDiscoveryFencePatch`,
  the watch camera's vessel included).
- **Finds and research come back at their own date.** Game rule: after a rewind a planet is hidden or
  known as it was then, and each find and research step returns when the clock reaches the date it was
  first made; finding it earlier is allowed. Built on the shared mod progress rows
  (`ModProgressKeeper`) with `ResearchBodiesProgressAdapter`: one row per change, holding the whole
  state of the planet (`found=1,percent=30`), read and raised by `ResearchBodiesLive`. The Timeline
  shows the find and the finished research, not the monthly steps. Planets found before this version
  are filed at the first load, without a Timeline line.
  - No flight owns a find: the science it paid stays when a Re-Fly replaces the flight, so the find
    stays too.
  - A stopped research plan is filed as a reset. The keeper only ever adds, so after a rewind to
    before the stop the refund returns at its date and the research stays, on the timeline too. If the
    player then stops that plan again, the second refund is taken back.
  - Replays show at a planet that is still hidden: a rewind takes the find back to its date, and the
    replay that reaches the planet gets there at the same date. Map lines are not hidden.
- **Money.** Science is paid under `TransactionReasons.None`, research bills and refunds under
  `Progression`. `ModMoneyScope` names both after the planet and they are counted once across a rewind
  (ledger design 3.15, item 9, "Money of a supported mod").
- **Never set a hidden planet above 10%.** `SetIndividualBodyDiscoveryLevel` calls itself without end
  for a body with `isResearched` false and `researchState` above 10, which kills the game
  (`ResearchBodiesProgress.Of` marks any researched planet found).
- **The Observatory has two levels**, not three (`StockFacilityLevels.LevelCountOf`). A career the mod
  is added to later gets it at the top level for free: stock does that for a facility the save does not
  name. Parsek leaves the level alone while its timeline has no upgrade of it.
- **The telescope needs no part work**: its mesh has no moving part.
- **Not Parsek's**: the mod reads `lastTimeCheckedSOIs` from another node than it writes, so its weekly
  check starts again at each load.

## Mk-33, MOLE, Pathfinder and the Wild Blue plugins (read on 2026-12-28)

Angel-125's Mk-33 1.3.2, MOLE 1.31.2 and Pathfinder 1.45.1, read from their public source after the owner's question, with the plugins they use. Psi Wedge 0.9.6 (JadeOfMaar) is sized here too, because it uses the same plugin code. Support is built in two steps (owner, 2026-12-28): the career part (lane WBI-1) and the looks on replays ("How the looks replay" below, lanes PP-152 to PP-154).

**Mk-33** (configs GPL-3, art all rights reserved)
- Safe: parts and configs only, no code of its own. The release holds the same files as the repository. It needs only ModuleManager.
- No clash found. Doors, ramps, elevators, cranes, control surfaces, thrusters, the engine in both modes, robotic arms and wheels are stock modules that replays already show.
- The landing light on the nose and main gear and the brake light shine on replays, with and without WBIResources (todo GEAR-LANDING-LIGHT-DARK-ON-REPLAYS).
- Optional extras add plugins. With Angel-125's Decals (0.5.3, source read), Mk-33's own patches give the wing and elevons several tile sets and most hull parts a decal; replays show the chosen ones (table below). With DockRotate (state not recorded; not read beyond its saved fields), the strongback's turn does not replay.

**MOLE** (needs ModuleManager, WBIResources, WBIScience, WBIProps, WBIWidgets, KerbalActuators)
- Safe by source: no network, no other programs, no Harmony; pictures for its screens are read from disk. Its plugin and the Wild Blue DLLs in the GitHub zip match builds of the source (one iterator in WBIResources is printed differently by the decompiler), and so does KerbalActuators (the copy in Pathfinder's zip). The ModuleManager in the zip was not compared. Install by CKAN: the zip brings its own, older ModuleManager.
- WBIResources changes stock parts: the Hitchhiker can also work as a laboratory, the RTG and the large fuel cell move to another tech node, fuel cells also make water, and both drills use the mod's own drill module.
- Experiments give stock science with stock subjects, so the timeline counts them once. The laboratories pay beside that, see the next two points. A rare result unlocks a tech node; Parsek files that as a free unlock (`FreeTechUnlockCapturePatch`).
- **Laboratory science is counted once after a rewind** (`WildBlueCompat`, todo WILD-BLUE-LAB-SCIENCE-TWICE): the "Science!" work (Hitchhiker and the station modules, 0.5 science every 6 hours) and the bonus science of the experiment laboratory, which WBIScience also adds to the stock Mobile Processing Lab (about 1 every 6 hours with an average result). Each laboratory counts by itself, by its part, also after Parsek put the ship back. Of what a laboratory earned before the rewind and what it earns after it, the larger counts, never the sum.
- **A Parsek time jump is working time** for laboratories, greenhouses and converters of a ship that was there before it, near or far, as in stock time warp (owner ruling 2026-12-29). Near ones work the cycles that passed off by themselves. For ships out of range the current plugin has one clock for the whole save and works it off once an hour; `ConverterJumpPolicy.RunModScenarios` runs that pass right at the jump, so a ship put back a moment later has no share in it. A ship put back has its parts' clocks moved over the jump (`ModClockKey`). Limits, the mod's own: up to an hour of the shared clock is counted for a ship that came later, and the older WildBlueTools (Psi Wedge) takes every pass for one hour of work whatever its clock says, so a jump gives its ships out of range nothing extra.
- A miner with the renamed drills goes on mining when Parsek puts it back at the end of its recording (todo RENAMED-DRILL-STOPS-AFTER-A-REPLAY, fixed).
- Converting a wet workshop in flight replays. The way back to a tank is an editor button, unless a part sets `allowTankConversionInFlight`.
- When a gold strike is found the mod writes the save named `quicksave`, so the player's own F9 save is replaced. That is the mod's doing.

**Pathfinder** (code GPL-3, art all rights reserved; the same five plugins as MOLE plus its own; Classic Stock Resources, KAS, KIS and Buffalo 2 only recommended)
- Safe by source: no network, no other programs, no Harmony. It reads and renames only its own play mode files. Its DLL matches a build of the source, and the four Wild Blue DLLs in its zip are the same files as in MOLE's. Install by CKAN, for the same reason as MOLE.
- **Bases on replays.** Unfolding is stock's own animation module, extended (`WBIManagedAnimation`, with WildBlueCore `WBIModuleAnimateGenericExtended`), so a base that is set up or packed during a recording should do so on the replay. The same holds for its solar panels and for window lights made with `ModuleColorChanger`.
- **Switching a module's role** changes tanks, converters and the cabin inside, not the outside. The ship's snapshot holds the choice.
- **Tracking dishes** (ground station, observatory) turn on replays, see `WBITrackingController` below.
- **Science:** as with MOLE, and two payments of the same kind: the geology lab's bonus for analysing a biome, counted once for each biome, and the survey satellite T.E.R.R.A.I.N. No funds or reputation are paid by any part.
- **Mass drivers** send cargo to another ship without docking, and the shipment waits in the mod's own save data. A supply route needs a dock, so it cannot be made from one. After a rewind to before the shot, the cargo is back in the save and the replay does not send it again.
- **Airpark** (KerbalActuators) holds a ship still in the air and calls it landed. What Parsek makes of a recording that ends that way was not traced.
- It also gives three stock wings switchable tanks and adds Pathfinder parts to stock's outpost contracts.

**Psi Wedge** (CC BY-NC-ND, configs only): its lights and part switches are handled already. Its laboratories run on the older copy of the same code in WildBlueTools, which the same two fixes cover (by unit tests on stand-ins, not flown). Its `ModuleTimedScienceExperiment` was not read.

**Optional WildBlueCore:** its DLL was not compared with the source. Its fuel pump can fill landed ships nearby without docking; supply routes need a dock, so such a transfer makes no route.

**How the looks replay** (todo WILD-BLUE-LOOKS-ON-REPLAYS). Rows of `ModPartModuleTable`, each read by reflection on the live part and in the snapshot; no new event type.

| Module | Recorded as | On the ghost |
| --- | --- | --- |
| `WBIMeshHelper` (variants) | `selectedObject`: ModulePoseSet with the number | only the chosen group of `objects` |
| `WBIMeshToggle` (crew tubes, a depot's dome, logo panels) | `meshesVisible`: ModulePoseSet 0 or 1 | the listed objects shown or hidden together |
| `WBIConvertibleStorage`, `WBIResourceSwitcher` | their logo panels, the same way | the same |
| `WBIWetWorkshop` | `isDeployed`: ModulePoseSet 0 or 1 | the tank's objects or the workshop's |
| `WBIModuleMirroredSolarPanel` | the mirrored choice: ModulePoseSet | the left or the right handed panel |
| `WBICoolingTower` (smoke pipe) | its unfolding, and ModulePoseSet for the smoke | the pipe rises; its own emitters smoke while the real one did |
| `WBILight`, `WBIGaslight`, `MOLEModuleLight` | `isDeployed`: LightOn / LightOff with the lamp's number | the clip `animationName` faded to its end: lights and glowing lens; colour and brightness the player picked, from the snapshot |
| `ModuleAnimateGeneric` on Mk-33's two gears | `animSwitch`: the same | the same |
| `ModuleColorChanger` on the Spyglass (cabin windows) | `animState`: the same, apart from its spotlight | the windows' glow |
| `ModuleStatusLight` on the same gears (brake light) | `IsOn`: the same | the lens in the module's on or off colour |
| `WBITextureSwitcher` | nothing | the objects it lists are left out as the mod leaves them |
| `WBITrackingController` (Pathfinder's ground station and observatory) | the angle of each of its two turning transforms, read from the model by 2.5 degrees: ModulePoseSet every 5 degrees or at rest | turns to each recorded angle in at most 4 seconds |
| `WBIMeshSwitcher` (Decals: tile sets) | nothing (chosen in the editor) | the objects of the chosen set; a second switch of the part offers the first one's list, as in the game |
| `WBIDecal` (Decals) | `isVisible`: ModulePoseSet 0 or 1 | shown or hidden, with the picture it had at the start |

- `WBIMeshHelper` and `WBIMeshToggle` take the first object of each listed name, so a second one of the same name stays as the model has it (`firstMatch`). The other modules take every one.
- A dish. The module turns each transform in every physics tick by a share of what is missing and saves no angle, so the
  value is read from the live transform: about its own Y axis, from the model's rest, or from the reference transform
  beside it when the config gives limits. 0 means the rest. The observatory's telescope rests half a turn off its
  circle: the real one jumps off its rest within a tick, and so does the replay (`TrackingDish`,
  `ModPoseGhostInfo.jumpsAtRest`). An older recording has no angles, and its dishes stand still.
  The part's unfolding clip has keys for these transforms, and stock holds that clip after a load, so the real dish of
  a station that was set up before the load is drawn at rest; the recorder reads it as at rest while the clip plays.
- A lamp's colour or brightness that changes in flight is not recorded; the replay keeps the one at the start of the recording. An older recording has no events of these modules and shows the part as it was at its start.
- Known gaps: the pictures on logo panels are the default ones; the lamps of Pathfinder's sample arm (`WBILightController`) are not followed; a decal's picture changed in flight is not recorded. DockRotate would be a job of its own.

**Status:** xUnit-proven (`WildBlueLookTests`, over stand-in modules). PP-152 (every part in every skin), PP-153 (the deployed states and the in-game cells `WildBlueParts`, 4, FLIGHT), PP-154 (Mk-33 alone) and PP-155 (the renamed drills) flew green on 2026-12-29. Dishes and Decals (2026-12-31): xUnit-proven (`TrackingDishTests`, `WildBlueMotionTests`), lanes PP-186 and PP-185 flown green the same day.

## Buffalo 2, DSEV and Airships (read on 2026-12-28)

Angel-125's Buffalo 2 1.12.1, DSEV 3.35.2 and Airships 2.22.0 (folder `Heisenberg`), read from their public source after the owner's go of 2026-12-28 (todo WILD-BLUE-MOTIONS). Code GPL-3, art all rights reserved.

- **Safe by source.** KerbalActuators 1.9.0, DSEVUtils and AirshipUtils in the zips match builds of the source. WildBlueCore 1.7.1 does too, apart from iterators the decompiler prints differently; the MoonSharp library beside it is the official 2.0.0 file. No network, no other programs; files are read only for screens and the mods' own settings. Install by CKAN: the zips bring an older ModuleManager and different versions of the same shared folders.
- **No clash found.** They run on the same shared plugins as MOLE and Pathfinder (section above), so what is said there on laboratories, time jumps and rewinds holds here.
- **Money and science:** two DSEV engines (Trinity, Hypernova) take reputation while they fire in Kerbin's air or near another crewed ship. A replay never fires an engine, so a loss is taken once, when flown. Nothing else in their own plugins pays or charges.
- **Hovering and docking magnets** (`WBIHoverController`, `WBIMagnetController`) act on the ship; a replay follows the path they gave it. Airpark: see Pathfinder above.

**How the parts replay.** Rows of `ModPartModuleTable` and rules of `GhostMeshSwitches`, read by reflection; no new event type.

| Module | Recorded as | On the ghost |
| --- | --- | --- |
| `WBIRotationController` (tilting engines, crane and arm joints) | `targetAngle`: ModulePoseSet, 10 degree steps while a button is held | turns at `rotationDegPerSec`; a joint without limits goes the way the real one went, which the event's value says (0 to 360 up, below 0 down) |
| `WBITranslationController` (booms) | `targetPosition`: ModulePoseSet | slides at `velocityMetersPerSec` along `movementAxis` |
| `WBIElevator` (cargo lift) | `travelDistance` in half metres: ModulePoseSet | the floor slides at `maxElevatorSpeed` from step to step; the railings, which the real one shows only on the way, stay hidden |
| `WBICentrifuge` | `rotationState`: ModuleSpinStarted / ModuleSpinStopped | ring and counterweight turn by their config's axis and rate |
| `WBIGasTurbine` | `turbineStateID`: the same | the fan turns at `turbineMinRPS`, the lower of its two rates |
| `WBIPropSpinner` with `mirrorBladesName` | nothing | only the blade set of its side; the disc from `minThrustRotorBlur` percent |
| `WBIModulePartSubvariants` (doors), `WBIHexTruss`, `ModuleHexPort` | nothing (chosen in the editor) | the objects of the chosen one. A part's second door selector offers the first one's list, as in the game (the end caps of a Buffalo 2 cargo bay can not be taken off) |
| `WBINameTag` (name tags, deck numbers; also on Pathfinder's and MOLE's parts) | `isVisible`: ModulePoseSet | every listed object shown or hidden, with the picture it had at the start |
| `WBIModuleDSEVAnimated`, `ModuleAnimateGenericSFX`, `WBIModuleAnimateGenericExtended` | as stock's `ModuleAnimateGeneric`, whose class they extend | the same, with the colours of the clip (the glow of DSEV's fusion reactors) |
| `WBIModuleDecal` (flags, logos) | nothing | shown or hidden, the chosen side, with the chosen picture |

- A joint or boom starts where it stood at the start of the recording, also in the middle of a turn, and goes on from there. Stopped on the way, it goes straight to where it was stopped. The ghost turns at the speed in the part's config; another joint speed set in the window is not recorded.
- A flag switched during the recording is not followed: the look at the start stays. The mod itself draws a flag with a reversed side again when the ship loads, even when it was switched off, and so does the replay.
- The propeller blur reads the recorded throttle, as on Near Future Aeronautics.
- DSEV's Homestead Mk3 inflates by itself on every load: its model plays its clip without any module. The ghost stands inflated from the start (`GhostVisualBuilder.PoseSelfPlayedClips`, for every part with such a model, except one with stock's `ModuleAnimationGroup`, which stops every clip of its part at the start).
- Known gaps: the lift's cables and its Fine Control buttons, the turbine's smoke, the scrolling pictures of Buffalo 2's fusion reactor and warp core (`WBIAnimatedTexture`, `WBIModuleGeneratorFX`), the Avatar radiator's glow and coolant spray (`WBIFixedHeatRadiator`).

- Differences the picture lanes show that are no fault of the replay: the solar trusses in the stowed sweep, where the real panels have begun to turn to the sun and a stowed ghost is not driven; the angle at which a turning dish (`SearchRadar`, `WBI.AE35Array`) is caught; the large radiator's slow tracker (1.6 degrees); the radial airlock, whose clip changes nothing that is drawn; the sag of the Mountain Goat and the Estonian landing leg (owner ruling 2026-11-22).

**Status:** xUnit-proven (`WildBlueMotionTests`, over stand-in modules). PP-159 to PP-161 flew on `modded-buffalo` on 2026-12-29 and found six faults, which are fixed (todo WILD-BLUE-MOTIONS); all three flew green the same day.

## Sunk Works Maritime (read on 2027-01-01)

Angel-125's Sunk Works Maritime 1.4.4, read from its public source after the owner's go of 2027-01-01 (todo SUNK-WORKS-MARITIME). Code GPL-3; art all rights reserved, sounds licensed to the mod alone: Parsek carries nothing of it. The zip holds its own WildBlueCore 1.7.1, byte for byte Buffalo 2's. It needs ModuleManager and, for WildBlueCore, Harmony.

- **No clash found.** Nothing of it pays, charges or saves data of its own beside the parts. Its boats and submarines are stock vessels in stock's water.
- **Under water.** A submarine is SPLASHED at any depth, so it is recorded and replayed like a boat. The real one comes back at its recorded depth, never below the sea floor. Buoyancy and tank contents are in the part's saved modules, which the mod applies itself on load.
- **Divers.** The mod adds its gear and its faster swimming to a kerbal from what he carries. Replayed kerbals follow the recorded path and clips, so the speed needs nothing.

**How the parts replay.** Rows of `ModPartModuleTable` and the classes named here, read by reflection; no new event type.

| Module | Recorded as | On the ghost |
| --- | --- | --- |
| `WBIModuleProceduralHull` (boat hull) | nothing (shaped in the editor) | the hull, deck and railings as the mod's own builders make them from the saved numbers (`ProceduralPartCopy`) |
| `WBIModulePartSubvariants` (its colours) | nothing | the chosen pictures on each named piece (`GhostMeshSwitches`) |
| `WBIAquaticEngine` | as `ModuleEnginesFX`; `isReverseThrust`: ModulePoseSet | the thrust transform turned by 180 degrees at once, the jet with it |
| `WBIAquaticRCS` | as `ModuleRCSFX` | the screw turns at `propellerRPM` and the nozzle's power, above 0.1 of it (`GhostModSpin`) |
| `WBISupercavitator` + `WBISupercavitatorFX` | `CavityScale`, in tenths: ModulePoseSet, below 0 while the bubble is hidden | `GhostSupercavity`: a bubble of the same outline in the colours of the config, foam running along it, the jets at the nose |
| `WBIBallastTank` | `ventState` VentingBallast: ModulePoseSet | the particles of `ventBallastEffect` |
| `WBIModuleWearableItem` (WildBlueCore; scuba gear, liquid breathing pack, fins) | nothing (the inventory in the snapshot) | `GhostWornGear`: each model on its bone, stock's packs but the jetpack hidden where it asks for it |
| `ModuleParafoil` (WildBlueCore) | as a stock parachute | as a stock parachute |

- Known gaps: a vent left open out of the water, or with the flow switched off, sprays on (the mod stops the spray, not the vent); foam switched in flight keeps its look from the start; the sounds of pumps, flooding, sonar and the dive computer are not replayed; gear changed during a flight shows from the next recording on.

**Status:** xUnit-proven (`SunkWorksTests`). Lanes PP-190 to PP-193 on `modded-sunkworks` are green (2027-01-01): every part stowed and deployed, all 8 hull colour choices, the bubble, reverse thrust, the vent and the screw beside real parts, every piece of diving gear on a real kerbal, and a submarine that came back at its recorded depth.

## Part mods to support next, and KIS
The owner's ranked list of popular part mods, what is done and what is left, and the per-mod
gaps are in `docs/dev/plans/part-mod-support-priority.md` (todo PART-MOD-SUPPORT-PRIORITY).

**Only mods with public source** (owner ruling 2026-12-28): a mod that comes only as a closed download is
not downloaded, tested or supported. The rule and what was checked are in section 1 of the plan above.

The README's table "Not supported yet" is the player's list of every group below and more, with reasons (owner, 2026-12-28:
"we may support them in the future but not yet"). A mod that gets support leaves it in the same PR.

**KIS: not supported** (owner ruling 2026-12-16: "we will stay close to the stock systems, so KIS
we will not support"). Stock inventories and EVA construction cover what KIS did.

**Kerbal Powers Armory: not supported** (owner, 2026-12-28; weapons, needs BDArmory), and **Kerbal Powers
Interstellar** not for now. Kerbal Powers Naval is open: section 5 of the plan above.

**Left out** (owner, 2026-12-16; not tested, nothing built): Kerbalism, Realism Overhaul / RP-1, KSP
Interstellar Extended and BDArmory. **Life support mods** (TAC LS, USI-LS, Snacks) are only noted:
nothing is built for them, and their supply timers live in the mod's own save data, so a rewind puts
those timers back to the rewind point (user guide, Other Mods and Rewinds). The reasons are in
section 5 of the plan above.

## BurstPQS (terrain built in compiled jobs)
BurstPQS (Phantomical, MIT, read at 1.0.36) replaces stock's terrain building for every planet it can handle and falls back to stock for the others (`[BurstPQS] BatchPQS enabled for surface <body>` / `not supported for surface`). It writes nothing to the save. It needs Kopernicus 252 or newer, KSPTextureLoader and KSPBurst; KSPBurst's compiler package is only recommended, and without it the jobs run uncompiled.

- **`PQS.LocalSpacePQList` is empty.** Stock keeps the ground tiles near a ship in that list and leaves them where they are when the body starts or stops turning. BurstPQS moves and turns all its tiles itself, in a postfix on `CelestialBody.CBUpdate`, once per change of the body's frame. So `FarWatchTerrainAlign` logs `kept ground checked sphere=<body> quads=0: none tilted` and has nothing to do. Code that looks for ground tiles finds them by their `PQ` component, never through that list.
- **Ground colliders come later.** They are baked on worker threads and assigned at the start of a later physics tick. Code that needs the ground under a ship waits until a ray hits it, as the far watch's hand-back does.
- **Parallax Continued.** BurstPQS takes over Parallax's patch on `PQ.SetVisible` and calls its scatter code itself. Not flown with Parsek yet.

**Status:** no Parsek code for it. Lanes BPQ-1 (the landed ship after a far watch round the same body) and BPQ-2 (ghosts on the ground) on `modded-terrain`, both on the Mun, live-proven 2026-12-28.

## Background Resource Processing (tanks of unloaded ships)
Background Resource Processing (Phantomical, MIT, read at 0.3.4; the release matches the source) runs drills, converters, labs, solar panels and the like of unloaded ships. It needs ModuleManager 4.2.3, Harmony and KSPBurst 1.7.4.11 or newer, and refuses to run beside Kerbalism.

- **Where the amounts are.** The vessel module `BackgroundResourceProcessor` holds a `ResourceProcessor`: per tank an amount and a rate, the clock `lastUpdate` they are true at, and `nextChangepoint`, when a rate changes next (a tank full or empty, sunrise). `ProtoPartResourceSnapshot.amount` is written only at such a change. So Parsek calls `UpdateState(now, true)` before it reads or writes an unloaded ship (`BackgroundResourceBridge.Settle`; a second call in the same tick does nothing).
- **Which tanks it writes.** The mod looks for a ship's tank snapshots once per scene, and on an unload it looks before stock makes the new `ProtoVessel`. A ship that unloads later in the scene would be stepped without snapshots or on old ones. Parsek links them again as soon as stock reports the unload (`BackgroundResourceBridge.NoteUnloaded`), before any step: later, the mod would read the unload's amounts back and lose what it made since, in the tanks and in a lab's data and science. Alone, the mod can lose production there; that is its own fault, seen by reading.
- **After a write** the mod must take over the new amounts (its solve reads its own, and no time passes before it), or a drill that rested on a full tank stays at rest; then the rates are solved again. `MarkDirty()` alone is not enough: the mod's dispatcher switches itself off while no ship waits and `MarkDirty` does not wake it, so Parsek also calls `OnDirtyLateUpdate()`, which queues the solve.
- **A step that fills or empties a tank** returns true and needs a new solve too: the mod only compares the tanks around its own step.
- **A time jump** is working time, as a stock warp is (owner ruling 2026-12-29): Parsek leaves the clock alone and has the changes of rates that are now overdue run at once, each at its own time, for every unloaded ship (`BackgroundResourceBridge.WorkOffDueChanges`, called by every `Settle`: at the jump, before a route or a snapshot, and before a ship changes sphere in the jump). The mod alone works off at most four a tick for all ships together, and a solve asked for before it is done (a route's write), a load or a change of sphere drops the overdue changes and runs the old rates over the whole jump: a tank fills from an input that ran out long ago. One settle runs at most 200; past that it answers `ChangeDue`, and a write then asks for no solve, because the mod's next step reads the written tanks by itself. Limit: the mod reads the sunlight at the moment a change is worked off, so an unloaded ship that lives on solar panels is counted as lit, or as dark, for the whole jump; one on RTGs or fuel cells is exact. Only a ship put back after the jump has its clock moved (`ShiftSpawnState`).
- **Snapshots.** A loaded ship's module keeps the state of the last game save. `DebugRecordVesselState()` makes a fresh one before a snapshot. A snapshot that could not get one (a ship breaking up, the periodic safety copies) loses the node, or the ship put back would get the time in between twice. Without a state the mod starts at the next visit and stock catches up as it always did.
- **Part ids.** Its nodes `INVENTORY` and `CONVERTER` name parts by flight id, so a ship put back under new ids needs them mapped.
- It ships an add-on for BonVoyage, which feeds a driving rover's power use to it.

**Status:** Supported (owner go 2026-12-28). Unit tests on stand-ins (`BackgroundResourceBridgeTests`) and lane PP-130 on `modded-background`, live-proven 2026-12-28.

## BonVoyage (rovers and boats that drive while you are away)

BonVoyage (net-lisias-ksp, GPL-3.0, read at 1.5.1.4; the release matches the source) drives an unloaded, landed or floating ship, or a kerbal, to a target the player picks. It needs ModuleManager. Parsek reads it by name (`BonVoyageBridge`) and never moves a ship itself.

- **How it drives.** `BonVoyage.Instance.BVControllers` holds one `BVController` per ship with its part module, made at the start of a flight, Space Center or Tracking Station scene and nowhere else. Once per real second it moves each unloaded ship with an order (`active`) along `path`, whose corners stand every `PathFinder.StepSize` = 1000 m, straight in between, and writes the ship's place, `distanceTravelled` and the clock `lastTimeUpdated` into the save. A loaded ship is never moved.
- **What Parsek records.** Recordings hold loaded ships only, so without help a replay stands where the player left the rover and jumps to where the player found it again. `AwayDriveLog` looks at the controllers once per real second and keeps the start, the path's corners, the stops and the end, about one point per kilometre, in the save node `AWAY_DRIVES` (additive).
- **Where the drive goes** (`AwayDriveInsert`, at the commit of the next visit; a committed recording is never changed). A visit that starts a recording of its own gets the drive as another recording before it: committed ship, drive, visit. It reaches from the end of the one to the start of the other, with the ship standing before and after the drive, because nothing else would show the ship in that time: the hold for a landed ship (todo LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT) is not for a drive. The drive has no Fly or Stash button and no crew end state, and a visit that is dropped leaves the drive in the log. A visit that flies the committed recording on, or a ship of the same flight that drove off in the background, gets the drive into the hole where nothing was sampled.
- **What it looks like.** The ship stands on the ground at its own height over the terrain, nose along the way, tilted with the slope.
- **Orders.** An order given, changed or cancelled during a visit leaves no trace in a recording, so it counts as a change of its own and the visit is kept (`SwitchSegmentNoOpClassifier`). The change is kept in the same save node until the visit is committed, so a quickload does not lose it.
- **Ships Parsek puts back.** The mod makes controllers at a scene's start only, so a ship put back with an order would stand until the next scene. Parsek makes the controller at once (`StartController`, with the mod's own `Create`).
- **Loads.** The log belongs to the loaded world: a cold load (F9 and every Load menu are cold) takes the save's copy, every other load (a revert, a rewind, a scene change) forgets the points after the loaded world's UT (`LoadStateCategory.AwayDrives`), since the ship drives that stretch again.
- **A time jump** does not stop a drive: the rover drives through the skipped time, as a ship in orbit flies on.
- **A route's depot on a drive.** The route waits while the depot stands more than 100 m from its place and goes on when it is back (`RouteBaseGate`, which reads the live ship's place, the one the mod writes; read, not flown with the mod).
- The mod's option to leave time warp when a ship arrives is its own; Parsek does not touch it.

**Status:** Supported (owner go 2026-12-28). Unit tests on stand-ins (`AwayDriveTests`) and lane PP-131 on `modded-background`, green 2026-12-28 (`2026-12-28_2159`) and, with the stand until the visit, 2026-12-29 (`2026-12-29_0528`).

## Physics range mods (PhysicsRangeExtender and the like) - ghost map vessels

A ghost map vessel (the one-part ProtoVessel behind a ghost's stock map icon) is kept unloaded
by zeroing the load range of each of its seven situations in its own `vesselRanges` (todo
GHOST-MAP-VESSEL-NEVER-LOADED; stock's `Vessel.Update` loads only when
`Distance < vesselRanges.GetSituationRanges(situation).load`). A mod that rewrites every
vessel's ranges (PhysicsRangeExtender writes larger load / unload / pack / unpack ranges into
each vessel) can undo that zero. The belt is `GhostVesselNeverLoadPatch`, a Prefix on
`Vessel.Load` that refuses a ghost map vessel whatever its ranges say, with one Verbose
`Refused Vessel.Load for ghost map vessel` line per ghost; a mod that calls `Vessel.Load`
itself is refused the same way. The refusal also zeroes the ranges again, so stock asks once per
range change and not every frame. If a load still happens, `GhostVesselLoadedInertPatch` hardens
the part, turns off its colliders and renderers.

## Physics Range Extender
Supported since 1.0.7 (jrodrigv, Unlicense; read at 1.22.0, source commit 7abbcd4; the released DLL is the one in the
repository byte for byte, which decompiles to the same code as a build of the source). Todo
PHYSICS-RANGE-EXTENDER-SUPPORT. With the mod absent none of the patches is applied and nothing below runs.

What the mod does, at its default of 100 km: it writes new `vesselRanges` on every vessel whenever one is created, loaded, unpacked or switched to; raises the
`FloatingOrigin` threshold to 1.2 times the range; moves the flight camera's near clip plane out by the distance to the active ship; and, for a landed ship that loads
more than 2.5 km away, makes that ship the active vessel for about two seconds so that KSP builds the ground under it, lifts it, lets it down and gives the focus back.

- **The focus jump is no ship switch.** Read as one, it ended the recording of the ship the player flies, voided a supply run being proven and could start a recording on the
  far ship. `Patches/PhysicsRangeExtenderPatches.cs` brackets the mod's one method that moves the focus (`TerrainExtender.FixedUpdate`), and `BorrowedFocus` says what a focus change
  means: borrowed, returned, or taken by the player (a switch he makes meanwhile is an ordinary switch, and so is a focus the mod does not give back). Every recorder and flight site that means "the ship he flies" reads `BorrowedFocus.FlownVessel()`; raw `ActiveVessel` stays where stock itself computes for the active vessel.
- **A lifted ship's recording stands still.** While the mod holds a ship for its ground, the background recorder takes no sample of it and no rails change, and catches up when the mod lets go (`BackgroundRecorder.ModHold.cs`). A supply route finds its depot by its id, not by its landed state, so a lifted depot is still the depot.
- **The long range is off while the camera is away** from the player's ship: in a far watch from its start to its return, and in a Mission Rewatch. The camera drone is far from everything, so ships would load around it and the mod would take the focus from it. The mod's own steps are skipped; its settings and its file are never written, and a mod the player switched off stays off. After a far watch the range comes back only when the hand-back is finished (ground under the ship, settle check, warp rate; `FarWatchController.HandbackIsUnfinished`), so that the mod's focus jump cannot interrupt it.
  This cannot lose a ship: the ship check counts every ship by the range in force at the start (`FarWatchShipSafety.IsExposed`), so a ship flying in air that only the long range keeps alive refuses the watch, as one near the player's ship always did. A spent stage with no crew and no control is let go, by the same rule as without the mod. Landed ships past stock's range unload and come back after the watch.
- **A far watch waits for the jump.** It is refused with `pending-borrowed-focus` while the mod has the focus (about 2 s) or still holds a ship: it lets a ship down at 0.4 m/s from one ship's size up, so a tall ship takes up to about a minute. A Warp to that moves the player's orbiting group beside a replay is refused while the focus is lent.
- **The near clip plane is Parsek's while a replay is watched.** The mod measures it from the player's ship, which cut off a watched ship close to the camera.

Nothing to change (read): replays keep their 2.3 / 2.5 km limits for a relative place, because they come from the recording and not from the load range; a loaded far ship is sampled as `parsek-flight-recorder-design.md` 7.2 says; dropped stages are still recorded for 60 s and their crash is taken from the live ship; a route writes a loaded depot through its live parts; a time jump carries every loaded ship.

Not for Parsek to fix: many ships in physics at once cost frame time, on top of what replays cost. One small far ship costs nothing measurable: 6.34 ms a frame without it, 6.36 ms with it (PP-98, 2026-12-28). The mod's window sets the range and has an off switch.

**Status:** unit tests `PhysicsRangeExtenderTests`; lanes PP-98 (recording) and PP-99 (far watch) on `modded-range`, both green 2026-12-28.

## Magico13's small mods, read on 2026-12-28
Read from their public source (`linuxgurugamer/Magico13_Modlets`, release 1.5.4) after the owner's question; none was flown with Parsek.

- **Tree Toppler 1.1.4.4.** A cheat that opens tech nodes without taking science. They are filed as free unlocks (todo MOD-FREE-TECH-UNLOCK-CHARGED). Its Lock All changes the node states without an event, so Parsek may open again the nodes its timeline holds.
- **Editor Time 1.0.7.4.** Adds the real time spent in the VAB or SPH to the game's clock (`flightState.universalTime`). Parsek reads that clock, so later flights can start or end while the player builds; what is due happens in the next scene.
- **Dated QuickSaves 1.2.5.2.** Renames quicksaves and adds its own timed saves. Parsek keeps the recording files every kept save names, and a Mission Rewatch copies the save folder first, so many kept saves cost disk space and time there.
- **NIMBY 1.1.3.4.** Refuses a recovery far from the space center or a beacon ship, then runs stock's own button action, so Parsek's checks still apply. The Recover button on a space center marker is not covered by the mod.
- **Ship Save Splicer 1.1.6.2.** An imported ship gets a new launch id and counts as a ship Parsek did not record. Kerbals it brings along appear without a hire; what a rewind does with them was not checked.
- **Sensible Screenshot 1.2.5.6, Wwwwwwwww 1.1.4.4.** Screenshot file names, and a held walk key on EVA. Nothing to build.

## CustomBarnKit
CustomBarnKit modifies facility upgrade costs and tier counts. Costs need nothing: a row carries what stock deducted. An upgrade row keeps the 1..3 tier (`toLevel`, from the normalized level) and, on a building whose number of levels is not the ledger's own, also its exact 0-based level and level count (`levelIndex`, `levelCount`). The facility patch raises the building to that exact level when it has that many levels, writes nothing when it does not and never lowers it, and two levels that share a tier are two purchases. A committed Mission Control or Administration upgrade ahead gives the contract or strategy limit of that exact level (`ContractSlotReservation.LimitAfterLevelChange`, `StrategySlotLimits`); the Career window still shows the strategy limit of the 1..3 tier. Money needs nothing else either: hires, death and recovery reputation go through the game variables it replaces.

It changes the number of levels only through a config: its own config keeps stock levels, prices and limits (since 1.1.23; 1.1.22 shipped wrong reputation and hire values). It reads the config once per game start, and a save stores a building's level as a fraction, so adding a config with other level counts to a career moves its buildings to other levels.

**Status:** Source of 1.1.23.1 read in full (2026-12-28). Unit tests only (`FacilityOwnLevelCountTests`, `ModFacilityLevelTests`, `ContractSlotReservationTests`); not run in the game.

## Strategia
Strategia (nightingale) and ReStrategia (MegaPiggy, 2.0.0 for KSP 1.12.5, namespace `ReStrategia`) replace the stock strategies. Both need Contract Configurator and CustomBarnKit and have the same effect code. Read from their source 2026-12-28 (todo STRATEGIA-SUPPORT, which lists the gaps):

- Works by construction: switching a strategy on and off is captured, and every multiplier goes through stock's currency query like a stock strategy's.
- A program (`ContractEffect`) is a Contract Configurator contract the mod accepts on its own: next section.
- Money the mod pays directly under `TransactionReasons.Strategies` is counted once after a rewind (`Patches/StrategiaPatches.cs`, design 3.15 step 9): Massive Launches' bonus for a heavy ship in orbit, To Boldly Go's rewards for a new biome or planet, Local Research's extra science, Media Circus' reputation for kerbals coming home and for a building that falls, Free Ice Cream's monthly cost and reputation, the penalty of a cancelled program.
- Its CustomBarnKit settings pay 2.5 reputation for every kerbal aboard a recovered ship, where stock pays none: on the timeline as "Income (Crew recovered)", once per kerbal and launch (`CrewRecoveryScope`).
- A price its effects change is on the ledger as what was paid: the upgrade of a strategy to its next level, a cheaper or dearer hire, tech node, repair or launch. The extra reputation Media Circus takes when a kerbal dies is in the death's own row.
- The levels I / II / III (`UpgradeableStrategy`, one family by config name), the exclusions (`IncompatibleRequirement`, `IncompatibleGroupRequirement`) and the slot the mod keeps free count in the activation block (`GameActions/StrategiaStrategies.cs`, design 11.3). A level the timeline switches on takes over the reputation the level before it gave (design 11.7).
- Astronaut Training needs nothing: the mod gives its experience from `onKerbalTypeChange`, which stock fires from the `ProtoCrewMember.type` setter (decompiled), so a hire the timeline makes again (`KerbalsModule.PromoteReachedCommittedHires`) gets it while the strategy runs.
- The mod's own fault, seen in SGA-1: Free Ice Cream does not forget the reputation it gave after taking it back, so leaving the Space Center right after switching it off throws a `NullReferenceException` in `ReputationTicker.OnUnregister`. The pools did not change.
- Limits: after a rewind the Slot Machine draws new numbers for contracts not finished yet. With more than three Administration levels (Komplexity) the Career window shows the slot number of the nearest of the three ledger levels; the activation block reads the exact one.

**Status:** Supported (owner go 2026-12-28). Lanes SGA-1 and SGA-2 on `modded-strategia` are green (2026-12-28) with ReStrategia: monthly payment, level change, slot and exclusions across a rewind. The other payments have unit tests on stand-ins (`StrategiaPatchTests`, `ModMoneyTests`, `StrategiaStrategiesTests`); the original Strategia was not flown.

## State Funding, Bureaucracy and Mission Controller 3 (money on a calendar of their own)
Read from their source 2026-12-28 (todo CALENDAR-MODS-MONEY): State Funding Continued 0.6.19.1 (linuxgurugamer, MIT), Bureaucracy 1.8.14 (R-T-B, MIT; needs FlightTracker, CustomBarnKit, KerbalChangelog) and Mission Controller 3 at tag v3.4.1 (malkuth1974, GPL-3.0; needs SpaceTuxLibrary, ToolbarController, ClickThroughBlocker). Their dates go back with a rewind, so they pay the same period again. One table names every paying method (`PayingMods.Methods`, `Patches/PayingModPatches.cs`; rule: design 3.15 step 9). A further mod that pays by date (Civilian Population, Space Age, KSPCasher, CareerManager, Play Your Way) needs rows in it, after a reading of its source.

- **State Funding** pays or charges a review at the end of each budget period, at the Space Center only; the number of the period tells two apart. A review counts the player's ships. No replay is among them, because a replay is a map vessel only in flight and in the Tracking Station.
- **Bureaucracy** pays its budget in every scene, named by its due time, and takes wages, facility costs, training, a fee for a refused hire and a quarter of the reputation for a dead kerbal. Its science held for the laboratory is named by the science subject. At every load it tries the coming budget out on the real funds, and its first budget takes the starting funds and pays them back; neither is filed. It pays under stock's contract reasons, so a strategy that takes a share of contract rewards takes one of the budget too: the rows hold what stock moved, the science such a strategy made included.
- **Bureaucracy's crew.** It retires a kerbal by marking them dead. One a flight on the timeline still needs is kept until the timeline lets them go (`BureaucracyRetirementPatch`, `KerbalsModule.IsManaged`). One who quits goes through stock's `KerbalRoster.Remove`, where the dismissal block applies. A crew status Parsek sets itself costs no reputation. Parsek never marks a kerbal dead itself, so a replayed crash costs nothing.
- **Mission Controller 3** has its own stage recovery and fires no recovery event. A stage it pays for ends recovered, as with StageRecovery, and its fee for a lost stage is a cost counted once per launch. The revert fee and the seat bonus of its station contracts are named too. What it pays while the player leaves a flight is not recorded: stock saves before that moment, so the game does not keep it either. Its contracts are stock contracts (design 3.15 step 8), and its searches for a satellite, debris or a rover leave replays out.

Limits:

- Bureaucracy's "use it or lose it" (off by default) sets the funds to 0 before a budget; that part has no name and can be taken twice. So can money of a save from before this support.
- Bureaucracy's reputation decay (off by default) comes with each budget and is counted once with it.
- The mods' own progress (training under way, science in the laboratory, State Funding's investments) goes back with the rewind and is not returned at its date.
- Mission Controller's payment for a stage that no recording holds stays without a name, as with StageRecovery.
- A period that earned money on one timeline and cost money on the other counts both, once each.

**Safety.** The release DLLs of the three mods, FlightTracker 3.0.0.3 and KerbalChangelog 1.4.2 match builds of the source at the release tags, method by method (2026-12-28; State Funding differs in its version stamp, KerbalChangelog in what the compiler adds). Each zip holds one DLL. None has network code; KerbalChangelog can open a mod's page in the browser. Only Mission Controller uses Harmony, on the pause menu and the reverts. Bureaucracy also writes its settings into the save's folder. Its zip's version file still says 1.8.13.

**Status:** Unit tests (`PayingModTests`). Lane FMP-1 on `modded-funding`, green 2026-12-29 (`2026-12-29_1428`): budgets and reviews across a rewind. It does not fly Mission Controller's stage recovery, revert fee and seat bonus, or Bureaucracy's training, retirement and penalties.

## Contract Configurator
Contract packs' contracts (`ConfiguredContract`). Read from the sources of 1.31 and of the maintained KSP-RO 2.14.0.0. Accept, completion and failure come through stock's contract events; after a rewind a contract is rebuilt from its saved node (`KspStatePatcher.PatchContractsCore`), and `Patches/ContractConfiguratorPatches.cs` marks the mod's own accept button.

The mod makes its offers itself, so stock's generation hook never sees them, and it knows only the contracts of the loaded game. Three things follow (`ContractPackLive`, all by reflection, off with one Warn when a member is missing):

- Postfixes on `ContractType.MeetBasicRequirements` and `MeetExtendedRequirements` count the contracts the timeline accepts later in the pack's own limits (design 3.15 step 8, "Contract packs"). The mod runs both checks for each new offer, for a contract it accepts itself, and again on every contract on offer.
- Its offers live in `ContractPreLoader.contracts`, not in stock's list, until accepted. The contract patch takes the offered copy of an accepted contract out of it (`Unregister`, no `Withdraw`) and withdraws the refused ones.
- It counts completed contracts once per scene (`ConfiguredContract.ClearStaticState` clears the caches), so the patch clears them too.

Known limits: what a contract does when it is accepted beyond stock's own work (kerbals or ships it creates, values its expressions store) is not done again for a contract the timeline puts back (todo CONTRACT-PACK-ACCEPT-EFFECTS). A contract that counts vessels may count a ghost (user guide, Other Mods and Rewinds).

**Status:** Unit tests on stand-in types (`ContractPackRuleTests`); lane CCR-1 on `modded-discovery`, green 2026-12-28.

## Dang It! (read on 2026-12-28)
Read from its public source (linuxgurugamer/DangIt, GPL-3.0) in 0.7.21.1 after the owner's question. The code in the GitHub release is the code in the repository (decompiled and compared with a build of the source). Not flown with Parsek. It needs ModuleManager, ToolbarController, ClickThroughBlocker and SpaceTuxLibrary.

- **What it does.** Part modules age and roll for a random failure, on the ship being flown only (`FailureModule.FixedUpdate` compares with `FlightGlobals.ActiveVessel`). A kerbal repairs a part on EVA with spare parts. Age and failure are saved with the part.
- **Nothing fails on a replay, a loop, a supply route or a ship left alone.** A ghost has no part modules, and an unloaded ship never rolls. A loop or a route repeats the flight as it was flown, its failures included.
- **After a rewind** the replayed flight keeps its failures, and the ship comes back from its snapshot with the age and the failures it had. A new flight or a Re-Fly rolls again from the state in the save it starts from.
- **On the replay:** a failed engine goes out, a burst tyre and its repair show, a part that explodes is gone. A leak, a drained battery and a dead reaction wheel have nothing to show. The red glow, the alarm and the messages belong to the moment and are not replayed. A failed lamp goes dark (todo LOST-LAMP-STAYS-LIT). A thruster that fails while it fires keeps its plume, on the real ship as on the replay: the mod only switches the module off, and stock turns the plume off in that module alone (`ModuleRCS.FixedUpdate`, decompiled; todo FAILED-THRUSTER-KEEPS-ITS-PLUME). One cosmetic gap is open: a failed antenna, which breaks off on the replay while the real one still stands (`deployState` is set to BROKEN and the model is left alone).
- **A failure drops the time warp,** as an alarm of Kerbal Alarm Clock does, which a replay and a rewatch jump already allow for.
- **Money, science and reputation** are not touched. The room for spare parts makes a part cost a little more at launch.
- **Spare parts on a supply route.** With Community Resource Pack installed stock's transfer refuses them, so no route can carry them. Without it stock moves them by hand and a route delivers them (todo ROUTE-REFUSES-CARGO-STOCK-MOVES, 1.0.7).

## Oh Scrap! and ScrapYard (read on 2026-12-28)

Oh Scrap! 2.2.0.0 needs ScrapYard and ModuleManager (both zer0Kerbal; released under MIT, the repositories are GPL-2.0 now). Read from their public source after the owner's question. The GitHub zip of Oh Scrap! has CKAN's hash, and its DLL differs from the tagged source only in translated texts and three settings nothing reads (built, decompiled and compared). CKAN takes ScrapYard 2.2.2.1 from SpaceDock only and no GitHub file of it was found; GitHub's 2.2.1.0-prerelease holds the same plugin by the mod's changelog (2.2.1.23), and that DLL equals its source. No Harmony, no network, files only in their own folders. Oh Scrap! needs nothing from Parsek; ScrapYard's store and counts have an adapter since 2026-12-29 (todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND, game actions design 3.16).

- **What they do.** Oh Scrap! gives parts a chance to fail, lower for a part type built often, higher for a used part. A solid booster of a type built for the first time has a 50% chance to go out at ignition. ScrapYard keeps recovered parts as an inventory for the editor and counts how often each type was built. Both save their lists in the game's save, and the state of each part with the part.
- **Nothing fails on a replay, a loop, a supply route or an unloaded ship.** Only the ship being flown rolls (`UPFMUtils.CheckForFailures`), and a ghost has no part modules. In a far watch or a rewatch the active vessel is Parsek's camera, which has no part that can fail. In a near watch the player's own ship still rolls, and a failure drops the time warp.
- **On the replay:** an engine or thruster that fails goes out (`Shutdown`, `rcsEnabled`), a cut chute is cut, a part that explodes is gone. Leaks, drained batteries, weak engines and stuck flaps have nothing of their own to show. A replayed relay whose antenna failed still counts at full power, because Parsek takes the power from the part type.
- **A ship put back** has the failures, the part age and the part ids of its snapshot.
- **Used parts after a rewind or a Re-Fly.** Each part returns to the store on the date it was recovered, a part a later flight or sale takes is held back until then, and the build counts rise on the dates of the launches (`ScrapYardPartsAdapter`, `ScrapYardBuildsAdapter`).
- **Parsek's own clean-up of a duplicate ship** goes through stock's recovery; `ScrapYardRecoveryPatch` keeps those parts out of the store.
- **Money.** With ScrapYard's defaults no funds move. With its setting that overrides funds (off by default) it charges recovered parts, refunds used ones and pays for sold ones. Parsek keeps such money as stock left it, with no name. A part a later flight or sale takes cannot be sold before that; a recovery keeps its row (todo MOD-CHARGE-HIDES-THE-RECOVERY, fixed). Leave the setting off, and Oh Scrap!'s "Override Stage Recovery" too.
- **Known limits.** Builds from before Parsek kept them are filed as "at least so many" at the first look, so a build made right after a rewind to before that look can be swallowed by it. ScrapYard compares a used part by id and dry cost, so a part whose cost a mod changed later may not match a craft.
- **Without Contract Configurator** leave out `ScrapYard_ContractConfigurator.dll`, which needs it.
- **Dang It! or Oh Scrap!, not both:** two mods would fail the same parts. Dang It! keeps everything with the ships, so a rewind loses nothing of it.
- **Tested:** unit tests `ScrapYardTests`, in-game category `ScrapYard`, lane PP-170 on `modded-scrapyard` (green, `2026-12-29_2358`). Oh Scrap! itself has not been flown with Parsek.

## Better Time Warp (BetterTimeWarpContinued)
Better Time Warp raises KSP's warp ceiling by swapping the `TimeWarp.fetch.warpRates` / `physicsWarpRates` rate tables and overriding every body's `timeWarpAltitudeLimits`. It uses no Harmony patches and never programmatically drives warp or time; Parsek never patches `TimeWarp` either, so there is no patch collision.

Parsek reads warp state in only two safe ways: value-threshold comparisons (one-off effects stop above 10x, ghost meshes hide above 50x or, for up to 3 near ones, above 100x, engine flames and reentry fire never stop, `WarpThresholds` in `Config/ParsekConfig.cs`; map-reseed above 1x; while watching, `WatchWarpCap` holds 100x in some stretches), which stay correct at any rate the mod unlocks; and index/`>0` checks (`CurrentRateIndex`, `SetRate(0)`, save-and-restore `SetRate(index)` in time-jump / rewind), which are unaffected because the mod preserves the 8-rails / 4-physics index structure. There are no hardcoded rate tables or "max = 100000x" assumptions in the runtime.

The one concrete interaction was benign: `FlightRecorder.ComputeApproachAltitude` uses `body.timeWarpAltitudeLimits[4]` as the airless-body recording-split threshold, and Better Time Warp zeroes that index at `MainMenu` startup, which forced Parsek's radius fallback. `StockWarpAltitudeLimits` now snapshots each body's stock array on `PSystemManager.OnPSystemReady` (during the `PSystemSpawn` phase, before the mod's `MainMenu` override) so the split altitude keeps its stock value. The snapshot is fail-safe: if it never runs, the cache is empty and behavior is identical to before (live array → radius fallback).

**Status:** Compatible. No code change is required for Parsek to coexist with Better Time Warp; the `StockWarpAltitudeLimits` snapshot is a small correctness hardening for the one altitude-limit interaction. Caveat (pre-existing, not mod-specific): the higher rates this mod unlocks amplify the known map-render-at-high-warp issues (warp-reseed lag, icon teleport) and make on-rails recording sample more coarsely — both already occur at stock 100000×. Verify in-game by grepping `KSP.log` for `[StockWarpLimits] captured stock timeWarpAltitudeLimits for N bodies` (N > 0 with the mod installed).

## RealChute - abandoned-stage chute descent
RealChute replaces stock `ModuleParachute` with its own `RealChuteModule` (one or more canopies per part). The abandoned-stage chute descent (`docs/parsek-recording-finalization-design.md`, "Chute descent") reads it on both halves with no reference to the RealChute assembly: an unloaded vessel from the persisted module node (`ParachuteProtoModuleRead`: one `PARACHUTE` child per canopy, `depState` NONE / STOWED / PREDEPLOYED / LOWDEPLOYED / DEPLOYED / CUT, `deploymentAlt`, `preDeployedDiameter`, `deployedDiameter`), and a loaded part by reflection over the module's public `parachutes` list and those same public `Parachute` fields into that node shape (`RealChuteLiveRead`; type matched by the name `RealChuteModule` on the module's type or a base). Only fields are read; no RealChute method runs. PREDEPLOYED / LOWDEPLOYED read as partly open, the most open canopy decides, a STOWED (armed) or CUT canopy does not count. For the landing-speed estimate the open canopies' area stands in for the stock drag values (one Cd assumed per canopy); stock drag and RealChute area are never summed together (a vessel with both open reads no drag and falls back). A LOWDEPLOYED or DEPLOYED canopy grows from its half open area to the full one over `deploymentSpeed` seconds (a low-deployed one `preDeploymentSpeed` more), `exp(t - T) * t / T` of the way at `time` (`Parachute.DragDeployment`), and counts the area it has reached; without those fields it counts as open.

A RealChute version whose live shape differs (no `parachutes` field, no `depState`) logs `RealChute module not readable: ... reason=<why>` (Warn, rate-limited) and its canopies read as not open, the pre-fix behaviour. Stock installs carry no `RealChuteModule`, so nothing here runs there.

**Status:** Field names read from RealChute's source (`Parachute.cs`, `RealChuteModule.cs`, github.com/StupidChris/RealChute master 5a2824c); xUnit-proven over stand-in types (`RealChuteLiveReadTests`). Flown 2026-12-25: lane ASR-11 on `modded-realchute` (`2026-12-25_2015`) reads six open canopies on a loaded stage and commits it as a predicted touchdown. Recorded canopies and their ghosts: next section.

## RealChute - recorded canopies and ghosts
A RealChute part (`RealChuteModule`, no `ModuleParachute`; RealChute's own parts and the stock chutes its patch converts) records and replays each canopy on its own. The canopy's index in the module's `parachutes` list is the part event's `moduleIndex` (a stock chute's events keep 0, so stock recordings are byte-identical and no save format changes).

Recording (todo REALCHUTE-SUPPORT). Both recorders poll every RealChute module each physics frame through `PartStatePoller.PollRealChuteCanopies`, reading each canopy's `depState` by reflection (`RealChuteLiveRead.TryReadCanopyStates`, public fields only, no RealChute reference) into a per-canopy map keyed `EncodeEngineKey(pid, canopy)` beside the stock `parachuteStates` map. `FlightRecorder.ClassifyRealChuteCanopyState` maps PREDEPLOYED to semi-deployed, LOWDEPLOYED and DEPLOYED to deployed, CUT to cut, STOWED / NONE to stowed (a CUT -> STOWED change is a repack); the stock four-state transition table then names the event (`ParachuteSemiDeployed`, `ParachuteDeployed`, `ParachuteCut`, `ParachuteRepacked`). A part's death reads `ParachuteDestroyed` when any canopy is open (stock rule first). The start seeds, the rails-span diff, the promotion's shown states, the optimizer's split seeds and the snapshot baseline all carry the canopy index. A module reflection cannot read logs `RealChute canopies unreadable` (Warn, rate-limited per reason) and records nothing for it; an unknown canopy state logs `RealChute canopy state ... not known` and leaves that canopy as it was.

Ghosts. `GhostVisualBuilder.TryBuildRealChuteInfos` reads the part config's and the snapshot's `RealChuteModule` / `ProceduralChute` nodes (`RealChuteGhostSpecReader`, pure): canopy, cap and clip names from the config (the prefab's model), the snapshot's names as fallbacks, the craft's `preDeploymentSpeed` / `deploymentSpeed` (SECONDS for the whole clip: RealChute plays a clip at `normalizedSpeed = 1 / x`), `forcedOrientation`, `reverseOrientation`, the persisted `size` / `originalSize`. Per canopy it samples both clips off the Animation that holds them, re-times them to the craft's seconds, and starts the canopy packed (hidden, cap on). `originalSize` is read as KSP saves a vector, "(x, y, z)", and without brackets. The case takes `Scale(originalSize, SIZE[size].size)` on the model root (`ProceduralChute.UpdateScale`). A snapshot whose `originalSize` is missing or zero (a part RealChute's editor never initiated, so a craft not written by the VAB) on a part with several SIZEs makes RealChute's flight `Update` scale the case to zero, and the real part draws nothing; the ghost draws the case at the size the VAB would give it instead, the prefab model root scale times `SIZE[size]` (an unread `size` is RealChute's default 0), never a zero case (`RealChuteGhostSpecReader.ResolveCaseScale`, logged once per part as `originalSize is missing` / `is zero`, Info rate-limited). A part with a `ProceduralChute` and NO texture library (ReStock's patched chutes) also takes RealChute's canopy rescale, `GetDiameter(DeployedArea / canopyCount) / referenceDiameter`, unless the clips animate the canopy root's scale. Playback keys the parachute infos by (pid, canopy) and routes each event to its canopy; a deploy from packed plays the pre-deployment clip first and the full clip after it (RealChute's LowDeploy), and a deploy while the pre clip plays waits for it to end. An open canopy aims the way `Parachute.FollowDragDirection` does: along RealChute's drag vector (against the velocity), plus `tan(forcedOrientation)` toward the canopy's anchor while more than one canopy of the part is open, reversed by `reverseOrientation`, every frame with no rate limit (RealChute's `maxRotation` limit never engages: `lastRotation` is only set inside its own branch), with the canopy's own current up as the `LookRotation` up, so the roll about the riser carries from one aim to the next; RealChute's clips animate scale only, so a stage's end pose leaves an aimed canopy's rotation alone (`GhostPlaybackLogic.StageEndPoseWritesRotation`, stock canopies unchanged).

VAB looks (todo REALCHUTE-VAB-LOOKS). A part with a texture library (RealChute's own parts, and the stock chutes RealChute patches without ReStock: with ReStock, `RC_ReStockPatches.cfg` gives the five converted chutes a `ProceduralChute` with no `textureLibrary`, so they keep ReStock's canopy, rescaled by `referenceDiameter` / `canopyCount`) takes the case texture, canopy textures and canopy models the player picked, read the way RealChute reads them in flight (`ProceduralChute.OnStart` -> `ChuteTemplate.UpdateCanopy` / `UpdateCaseTexture`): the part config's `ProceduralChute` `type` and `textureLibrary` name the `TEXTURE_LIBRARY` config node; the snapshot's `caseID` indexes the library's cases whose `types` hold the part's type, each `CHUTE` node's `chuteID` indexes all canopy textures and `modelID` all canopy models, in config order; -1 keeps the prefab look (RealChute fills defaults only in the editor). The plan is pure (`RealChuteLibraryLooks`, `RealChuteLibraryLooksTests`); `GhostVisualBuilder.RealChuteLooks.cs` instantiates the model's `GameDatabase` prefab in place of the ghost's prefab canopy (at its local position and rotation, the root's three axes `GetDiameter(DeployedArea / count) / diameter` long in the part's frame, the case size on top: RealChute scales the unparented model uniformly and reparents it with `Instantiate(model, parent, true)`, and Unity's world-stays reparent gives the root the diagonal of `inverse(parentRS * localRotation) * worldRS`, which `RealChuteLibraryLooks.TryLibraryRootLocalScale` reproduces over the prefab parent before the case size; a per-axis division by the parent's scale is wrong because the canopy, and with it the root, sits turned -90 degrees about X in a parent the MODEL node scales unevenly, todo REALCHUTE-LIBRARY-ROOT-SCALE-AND-ROLL), finds the canopy by the model's `PARAMETERS[canopy].transformName`, samples the model's own clips, and sets slot 0's `mainTexture` on the renderers of the canopy transform itself and on every case mesh renderer (not under a canopy). RealChute's quirks are copied: no `modelURL` or a missing model keeps the canopy and skips its texture; too few `PARAMETERS` or more `CHUTE` nodes than canopies stops there and skips the case texture. Logged once per ghost build (`RealChute looks '...'`, Verbose); a missing library, model or texture warns rate-limited and the prefab look stays.

Known gaps. Nyan mode is not reproduced. Live RealChute reparents a library model unturned in the Unity world, so the real root keeps a share of its parent's unevenness (up to the MODEL scale's ratio: 8% for RC.cone.double's main canopy, 15% for its drogue) that depends on how the part faces in the world at flight start; the ghost draws the even size (measured by PP-16 `2026-12-25_0135`: real canopies 5% shorter to 10% longer along their lines). A swapped library canopy rests with its up down the part (its root takes the old canopy's turn and the canopy is turned again inside it), so on an upright fall RealChute's first aim has no roll of its own and the cluster's clock position comes from the fall's angle of attack or the noise, on both sides (logged `RealChute canopy aim seed: ... roll=undefined`). RealChute's Perlin canopy noise and the smoothing of its forced tilt are not reproduced, and the forced tilt is read live from the canopy's position rather than frozen at the first deploy as RealChute's cached vector is. On a flight-scene load RealChute resets a staged canopy to STOWED until its next update re-deploys it (ABANDONED-STAGE-REALCHUTE-LOADED's known limit), so a recording running across such a load can carry a repack-and-deploy pair for an open canopy. No sound.

**Status:** Field and clip semantics read from RealChute's source (v1.4.10.1: `Parachute.cs`, `RealChuteModule.cs`, `ProceduralChute.cs`, `ChuteTemplate.cs`, `RCUtils.cs`). xUnit-proven (`RealChuteSupportTests`). xUnit-proven library looks (`RealChuteLibraryLooksTests`). In-game cells `RealChuteGhostVisual` (7, FLIGHT, every cell skips without RealChute; two of them pick non-default case, canopy and model ids and check the swapped canopy, its scale and the textures) passed 2026-12-21 (6 of 7; the patched stock chute cell skips with ReStock). The harness install `modded-realchute` (modded-restock plus RealChute 1.4.10.1 with its stock patch) carries it, with two part parity lanes, both flown 2026-12-21 (open canopies of RealChute's own parts differ a little in size and clock position, see Known gaps; PP-16 logs both sides' canopy poses; a canopy recorded in a real flight and opened again on its rewatch: lane RCH-1, green 2026-12-25): PP-16-part-parity-realchute-air runs the in-game cells and photographs every canopy at semi and full in the air beside its ghosts (the sweep presses a canopy through RealChute's own `Parachute.PreDeploy()` by reflection, with the module staged past its arming and charge wait, and a full case raises that canopy's `deploymentAlt` so RealChute's own update deploys it; `PartParityRealChute`), PP-17-part-parity-realchute-stowed photographs the parts stowed in every skin. A real case part is authored with the canopy nodes of its part config, because RealChute loads no canopy from a bare module node, and each RealChute part whose `ProceduralChute` has SIZE nodes or a texture library (RealChute's own case parts and the stock chutes its patch converts) is authored the way the VAB saves a freshly placed one (`RealChuteEditorDefaults`: `initiated`, `originalSize` = the prefab model root scale, the config's `size`, the editor's default `caseId` and `CHUTE` `chuteID` / `modelID` / `typeID`), so the pictures compare its library looks and case size; authored bare, its case was scaled to zero in flight and the real side of every picture was empty (first flights at 9920ae7). The editor fills those ids by RealChute's own rules: `caseId` is `currentCase`'s index among ALL the library's cases (flight then reads it among the cases of the part's type), `chuteID` the texture named by `currentCanopies` (else 0), `modelID` the model named by `currentCanopyModels`, else the model one of whose `PARAMETERS` names the canopy's `parachuteName` (else 0), and `typeID` an ordinal match of `currentTypes` against `MAIN` / `DROGUE` / `DRAG` (so the shipped `Main, Drogue` reads 0).

## TweakScale - resized parts
Two mods carry the name and cannot be installed together: Lisias' TweakScale (facts from 2.4.8.9)
and TweakScale Rescaled (3.3.2.1). Both save a PartModule `TweakScale`, set `part.rescaleFactor` to
the prefab's times the size f, and set the local scale of the part's direct child `model` to f times
its own, each axis keeping its sign. The part root is not scaled, and child part positions in a
snapshot already include the size. Todo TWEAKSCALE-SUPPORT.

**What each saves.** Lisias: `type`, `active`, `available`, `currentScale` (-1 when unset),
`defaultScale` (-1), `defaultTransformScale`, `DryCost`, `OriginalCrewCapacity`; the node of a part
never resized can be empty, and a duplicate module is renamed `TweakScaleRogueDuplicate`. Rescaled:
`currentScaleFactor` (already the factor), `defaultTransformScale`, `extraCost`, `extraMass`, plus
`type`, `defaultScale`, `currentScale`.

**Reading it** (`Ghost/GhostPartScale.cs`, pure). First `TweakScale` module only;
`currentScaleFactor` when above 0, else `currentScale / defaultScale` when both are, else 1. A
number that is not finite counts as absent. The fork is Rescaled when `currentScaleFactor` is there,
Lisias when one of `active`, `available`, `DryCost`, `OriginalCrewCapacity` is, else Unknown (a node
either could have written). An Unknown node still gets its size; its plumes are left alone.

**On the ghost** (`GhostVisualBuilder.PartScale.cs`). The model node's local scale is multiplied by
f, on top of variants and B9 subtypes, which act on its children. The spawn overlap box and the
splash size read the same f. Lights keep range and intensity (neither mod scales them).

| Plume | Lisias | Rescaled (only emitters with `scalingMode` Local) |
| --- | --- | --- |
| `ModelMultiParticleFX` | emitter min/max size, shape, local velocity, force x f | emitter x f |
| `ModelParticleFX` | the same | not changed |
| `PrefabParticleFX` | not changed | emitter x f squared |
| legacy `fx_*` groups | not changed | emitter x f |
| Waterfall | not changed | template scale x f, position offset kept |

**From stock's decompiled code (1.12.5), not assumptions.** `Part.Start` starts the modules before
`InitializeEffects`, whose instances keep their world scale, so an EFFECTS plume never inherits the
part's size in either fork. A servo piston writes its extension as the moving transform's local
position under the scaled model, so the travel follows the size with no correction. A wheel's
collider radius is `radius * part.rescaleFactor`. A strut or fuel line's drawn length is
`distance * part.scaleFactor` under the model. Neither mod writes `Part.scaleFactor`, so a resized
strut's own line is f times too long, live and on the ghost. `ModuleWheelBase` sizes its collider only
once the part has started and unpacked, after the resize in both forks, so the rolling radius is x f.
By default neither fork resizes the stock strut, the fuel line or any robotic part (Lisias offers the
strut and fuel line under `TweakScaleExperimental`). The wheel exponents change forces, torque and
tolerances, not the look.

**Assumptions, not seen in game.**
- A strut or fuel line fixed to a resized part: Rescaled patches `CompoundPart.UpdateWorldValues` and
  `UpdateTargetCoords` so the far end follows the target's size in the editor; Lisias does not. Stock
  saves the result as `PARTDATA pos` in the strut's own frame, which is what the ghost draws, so both
  come out right.
- Rescaled's "x f" lands on the local scale of the emitter's own transform, on the emitter stock
  drives (the first) for an EFFECTS plume and on every system of a legacy group. The f squared of
  `PrefabParticleFX` fits stock nesting the emitter itself.
- Rescaled resizes in `OnStart`, so a legacy `fx_*` group inherits the size only when the engine module
  stands before the `TweakScale` module in the part.
- Lisias leaves legacy `fx_*` groups alone (its facts name only the two EFFECTS types).
- A part with RealChute's `ProceduralChute` and case sizes shows RealChute's own size: its flight
  `Update` writes the same model scale.
- `active` and `available` say nothing about the saved size and are ignored.

**Open.** Parts held by a kerbal or stored in an inventory. Lisias' slower throttle, chute, wheel
and spool animations on large parts and its procedural fairing radii (not reproduced). SmokeScreen's
`specialScale` under Rescaled (not reproduced). Waterfall effects that scale with their parent could
come out at f squared. The ghost builder never reads the snapshot's `mirror`, with or without this mod.

**Status:** xUnit-proven (`GhostPartScaleTests`, `PartParitySkinRulesTests`). Lane PP-18
(`skins=scaled`, `modded-parts`, TweakScale Rescaled) is green since 2026-12-22 (run `2026-12-22_0403`): every part alike by eye
at half and double size. The other fork is not flown: it needs an install of its own.

## Part modules of Station Parts Expansion Redux, Near Future and SystemHeat
Parts whose motion or glow runs on the mod's own PartModule (todo MOD-PART-MODULE-REPLAY). The modules are matched by name and read by reflection, with no reference to a mod assembly; `ModPartModuleTable` (`Source/Parsek/Recording/ModPartModuleTable.cs`) holds everything that differs between them. Field names, clips and rates come from the decompiled mods (Station Parts Expansion Redux 2.0.11, Near Future Solar 1.3.3, Electrical 2.0.1, Spacecraft 1.4.6, Aeronautics 2.1.2, Launch Vehicles 2.2.2, SystemHeat 0.9.1, read 2026-12-21).

| Module | Recorded as | On the ghost |
| --- | --- | --- |
| `ModuleDeployableHabitat` | `Deployed`: DeployableExtended / DeployableRetracted | its `DeployAnimationName` clip, from time 1 (stowed) to time 0 (deployed) |
| `ModuleDeployableCentrifuge` | the same, and `Rotating`: ModuleSpinStarted / ModuleSpinStopped | the clip, and ring and counterweight turning with their ramp (rates by part name) |
| `ModuleCurvedSolarPanel` | `SavedState` EXTENDED / RETRACTED: the deploy events | clip `PanelsExtend` |
| `ModuleMultiJettison` | `isJettisoned` or not `fairingEnabled`: ShroudJettisoned | every `AeroshellPanel` hidden |
| `ModuleAdvancedColorChanger` | `animState`: LightOn / LightOff | the cabin material white or black |
| `ModuleSystemHeatColorAnimator` on a part with `ModuleSystemHeatRadiator` | its scalar, in three levels: ThermalAnimationHot / Medium / Cold | the radiator's emissive materials, white with the mod's rising alpha |
| `ModuleDeployableEngine` | nothing | the clip `EngineAnimationName` names, `ShroudOpen` when it names none, opens on the recorded ignition, closes on the shutdown |
| `ModuleMultiStateEngine` | nothing | the clip `EngineAnimationName` names, `OpenJet` / `ReverseThrust` when it names none, moves when the other engine mode starts |
| `WBIPropSpinner` | nothing | rotor and disc turn while the engine runs; the disc replaces the blades from 30% recorded power |
| `ModuleSystemHeatResourceAnimator`, `RadioactiveStorageContainer` (nuclear fuel containers) | nothing | fuel and waste lamps coloured by the amounts in the snapshot; a transfer during the recording is not followed |
| `ModuleAdjustableLeg` | nothing | each leg stands at its saved `LegExtension` |

Recording. Both recorders cache the table's modules where they cache engines (`ModPartModulePoll.Cache`) and poll them each physics frame; a vessel without one has no cache and pays one null check, so stock recordings are unchanged. A state between the two ends (EXTENDING, BROKEN) writes nothing. A family is a stock module's where the part has one. Otherwise every deploy module is recorded under its own module index, and of the other families (shroud, light, glow, and the spin) the part's first module. A habitat's own state replaces a `ModuleAnimateGeneric` on the same part. A module without the expected field logs `Mod part module <name> on '<part>' ... has no <field>` once (Warn, rate-limited) and is not recorded.

Spin. `ModuleSpinStarted` (49) and `ModuleSpinStopped` (50) are additive event types: no format bump, and an older Parsek ignores them (the centrifuge stands). Value 1 means the recorder saw the switch and the ghost ramps from it; value 0 is a start seed, a split seed or a change across a rails span, already at full rate. The angle is a function of the playback time, never recorded. The mod does not save the angle, so the ghost's is not the real ship's.

SystemHeat and stock radiators. SystemHeat renames `ModuleActiveRadiator` on stock radiators. Parsek never read that module (and decompiled stock `ModuleActiveRadiator` draws nothing), and the folding stays on stock's `ModuleDeployableRadiator`, so deploy, retract and sun tracking replay as before. Only SystemHeat's own glow was missing.

Adding a module: a mod part that deploys on its own module is one Deploy row in `ModPartModuleTable.Rows` (module name, state field, the state texts when they are not True / False, clip field or clip name, which end is deployed). The recorders, seeds and ghost builder need no change, also when a part carries several such modules.

Several clips on one part (todo SECOND-ANIMATION-OF-A-PART). A part with two or more standalone `ModuleAnimateGeneric` modules (subclasses included, `ModuleDependantAnimation` is one), or two or more Deploy rows, gets one ghost clip per module and each event moves the clip of its `moduleIndex`. `sspx-core-5-1` has two doors on separate bones. On the `sspx-extendable-tube` pair the arm clip (layer 2) and the tube clip (layer 1) both scale `Box001`. The rule for a transform two clips carry (`GhostPlaybackLogic.DeployClips.cs`), per position, rotation and scale among the clips that change it: a clip that holds its pose beats one that released it, then the higher layer, then the later start; when none holds, the one that released last. A clip holds from a load on and while it moves, and releases when its motion ends or when another clip of its layer starts. The clip of a one-shot module (StagedAnimation, the animated decouplers) is held by nothing until it is played, because those modules only set its layer and time in OnStart; one played before the recording left its pose on the part and had stopped the other clips of its layer. That much of it is the decompiled stock module (OnStart enables every clip at weight 1 on its `layer`, the toggle calls `Animation.Play`, the end never enables it again); that a higher layer covers a lower one and that a clip at its end stops writing is Unity's documented behaviour, not measured here. PP-23 measures both parts.

Propellers. `WBIPropSpinner` turns `rotorTransformName` about `rotorRotationAxis` (default 0,0,1, the rotor's own frame) at `rotorRPM` * 60 degrees per second. `mirrorRotation` and `reverseThrust` are saved per part and each turn it round. `standardBladesName` is a comma list (propfan and turboprop name eight blades each). The disc shows from `minThrustRotorBlur` percent of maximum thrust, 30 on every Near Future part, and turns itself at `blurredRotorRPM` * 60. Parsek's 30% reads the recorded throttle, so the switch can come slightly earlier or later than live.

Adjustable legs (`ModuleAdjustableLeg`, the ten `sspx-adjusting-base` parts). Only `LegExtension` (0 to 100) is saved, and the saved modules match the prefab's by order. The extender's local position is the base transform's minus Z times (`ExtenderMax` - `ExtenderMin`) * `LegExtension` / 100 + `ExtenderMin`, in the frame of their shared parent; mesh and foot are its children. Off the ground the mod turns each foot to `LookRotation(part up, foot - part)` (`CalculateFootAngle`, `FeetPointOutwards`, set on every leg), and so does the ghost; the tilt to a slope is not followed. At 0 the leg stands up to 6 cm from the model's own pose. `sspx-adjusting-base-25-1` names four legs and its model has two.

SystemHeat glow. The animator's scalar is its 0 to 1 glow: (loop temperature - 650) / (`maxTempAnimation` - 650) while the radiator cools, at most 0.1 per second, never saved. Medium and Hot fall at 950 K and 1250 K on Heat Control's radiators (1030 K and 1410 K on microchannel). The stock radiators' value runs backwards (`maxTempAnimation` 500 is below 650), but their models have no emissive material, so nothing glows live or on the ghost. The mod ramps only the alpha of a white emissive colour, and so does the ghost. In high warp a running loop overshoots every few steps and the glow swings hot and cold: Parsek then records a steady medium glow until it settles (`PartStateFlickerGate`, todo WARP-FLICKER-FLOODS-RECORDING). A SystemHeat drill can switch itself off within a second of coming off rails (MINE-19: both drills after the load and after the warp, `no ground contact`) and has to be started again by hand. Parsek has no part in it (it only ever starts a drill): stock's `ModuleResourceHarvester.PrepareRecipe` stops a drill for good on the first step of normal length whose ground ray misses, and `ModuleSystemHeatHarvester` answers that ray from its own batched raycast (0.9.1). Which of its checks fired stands in the log as `by-itself status='...'`.

Engine modes. `ModuleMultiStateEngine` (`nfa-turbofan-25-2`, `nfa-multimodal-25-1`) stands at time 0 in stock `MultiModeEngine`'s primary mode and at time 1 in the secondary, following the selected mode even with the engine off. The ghost moves on the next ignition of that mode's engine.

Known gaps. A leg moved during the recording keeps the length it started with, and its foot's tilt is not saved. A recording that starts right after another one of the same flight ends (a split, an undocking) takes every clip as holding its pose, so a transform two clips share can differ there until one of them moves. A ghost antenna whose radio waits for one animation of a part with several counts as opened or closed by any of them (`GhostCommNet`). Values that change continuously are not recorded: storage fill colours, capacitor charge, the hologram, RCS nozzle glow (`ModuleRCSEmissive`), gimbal actuators (`ModuleAdvancedLookAtConstraint`), the old reactor glow, the small lights of heat sinks and exchangers, fuel lights painted by SystemHeat, and lights linked to another module (`ModuleScalarLinkedLight`). A broken curved panel keeps its last pose. The cabin light is plain white. A propeller starts and stops at once, and a hovering rotor under 30% is not blurred. A centrifuge part not in the list of six deploys and does not turn. Ghosts drawn in the Space Center scene deploy and glow and do not turn, like running drills.

**Status:** xUnit-proven (`ModPartModuleTests`, both recorders over stand-in modules). In-game cells `ModPartModules` (8, FLIGHT, each skips without its mod) pass on the `modded-parts` install (lane PP-23, run `2026-12-22_0426`). Lanes PP-20 to PP-25 compare every part of the packs stowed and deployed with the real one, all green 2026-12-22; the end poses are compared, the motion between them is not.

## Far Future Technologies and SpaceDust (with Kerbal Atomics, Cryogenic Engines, Cryo Tanks) - engines in pulses, bells, lamps

Todo NERTEA-PARTS-2. Read from the configs and the decompiled plugins of Far Future Technologies 1.4.2 and SpaceDust 0.5.5. Kerbal Atomics, Cryogenic Engines and Cryo Tanks bring no module of their own that Parsek does not cover: their plumes are Waterfall's, their folding nozzles are Deployable Engines', their tank looks are B9PartSwitch's.

| Mod module | On the ghost | Code |
|---|---|---|
| `ModulePulseEngineAnimator` (6 engines) | Each pulse runs the mod's clip, light, lasers and Waterfall plumes, stretched and spaced by the recorded throttle; the lasers of a sequence take turns. When the engine goes out everything is dark at once and the clip runs on to its end. | `GhostPulseEngines.cs`, `GhostPlaybackLogic.PulseEngines.cs`, `GhostVisualBuilder.PulseEngines.cs` |
| `ModuleColorAnimator` | One named by an `FXModuleThrottleEffects` is a bell glow that moves to the throttle at the mod's own rate (`NozzleGlowInfo.rampsToLevel`; a stock colour changer runs to one end or the other). One a pulse engine names follows the pulses. The rest stand at their rest colour. | `GhostVisualBuilder.ColorAnimators.cs` |
| `ModuleAntimatterTank` (7 tanks; the ring tank has no lamps) | Green lamp while the tank holds fuel and its containment is on, else the red one. | same |
| `FusionReactor`, `ModuleFusionEngine` | Recorded as a light. Green lamp while it runs; else red, with one blue lamp more a step of its charge; the lamp of its fuel mode in that mode's colour. | `AppendFusionReactorLamps`, two `ModPartModuleTable` rows |
| `ModuleSpaceDustHarvester`, `...Scanner`, `...Telescope` | Recorded as deploys; the harvester's fan turns while it works and stops where it stands. | three `ModPartModuleTable` rows |

- **Waterfall's `custom` controllers.** The plumes of the pulsed engines hang on controllers Waterfall leaves to other modules. The plume reader draws them only when a pulse engine of the part names them (`WaterfallPlumeInput.Pushed`); any other custom controller still leaves its effect out.
- **High warp.** When one frame covers more than a quarter of a cycle the pulses cannot be seen apart, and the engine burns steadily at the brightest of each curve (`GhostPlaybackLogic.PulseSteadyShare`), as every steady flame does under warp.

**What a scoop gathers is mined cargo** (todo SPACEDUST-SCOOPS-NO-ROUTE, `GasScoops.cs`). `ModuleSpaceDustHarvester` is on SpaceDust's two processors and on Far Future Technologies' atmosphere and exosphere scoops. It is a plain `PartModule`, not a stock `BaseConverter`, and keeps no clock.

- While its `Enabled` is on, a harvest window is open, like a drill's (supply routes design 19.4 M2). How much a scoop gathers hangs on speed, height and heading, so while it is on its gases have no limit in the window's `PlausibleRates` (one a refinery aboard makes too only where the scoop finds it); the rate read from the mod's own map at the opening, closing and part changes stands in `UncappedRates` and serves the edge slack alone.
- Over a Parsek jump the mod's own code gathers: a loaded scoop's `DoFocusedHarvesting` once with the seconds of the jump, an unloaded ship's `SpaceDustHarvesterBackground.Process` (recorder design 15.7). Not Parsek's: for a ship far away in an atmosphere that code leaves out the gas's density, so it gathers far less than the loaded scoop.
- SpaceDustNext (commit `17050f0`) and SpaceDust Unbound (2022, its forerunner) are configs: more gases and bands for the same modules, nothing of their own. Parsek reads the gases off the part and the mod's map, so both need nothing. SpaceDustNext is on the test install (lane MINE-25); Unbound was read, not run. The regolith scoops both change are `ModuleSystemHeatHarvester`, a stock drill by inheritance.

Known gaps, all small:

- The ghost's pulses start at the recorded ignition, or where the ghost comes into view, so a replay is not flash for flash the flight.
- The Orion's five explosion puffs, which it leaves behind in space, are not drawn; its flash, cloud and glow are. Its flash sits at the mod's full distance, also near the ground.
- The lamps of an antimatter tank, and the charge and mode lamps of a reactor, are those of the last saved look of the ship: a tank that runs empty in the recording keeps its green lamp. The alert lamp, which blinks before a tank blows up, is not shown.
- The charge of a `ModuleChargeableEngine` shows nothing: the mod itself does not light it.
- Not Parsek's: the bell of the microfission engine never heats, in the game or on the replay (its colour animator names a shader colour the model's material lacks), and the pulse clip of the laser fusion engine holds one pose.
- Not Parsek's: the thin steering rods of Kerbal Atomics' smallest engine (`ntr-sc-0625-1`) stand along the part's axis, the one direction in which stock's look-at leaves the turn about the rod open. The shine on them can sit on another side than on the ship.
- The Orion's plate moves by its own stroke all the time it burns, so a picture of the ship and one of its replay show it at two heights.
- Not Parsek's: the Harrier of Cryogenic Engines draws its old particle flames and its Waterfall plume together, because the pack's patch does not remove the first (`!EFFECTS` without braces).
- Parsek's record of a scoop's work is the ship's own tanks over the time it ran. A scoop that overheats switches itself off, which is recorded as a retract like one the player switched off.
- SpaceDust's found resource bands (`SpaceDustScenario`) come back as of the rewind point like the state of any mod without an adapter ("Any mod with its own saved state").

## Station, shuttle and surface part packs (HabTech2, Shuttle Orbiter Construction Kit, Planetside Exploration Technologies, Universal Storage 2)

Todo STATION-PACKS. Read from the configs and the decompiled plugins of HabTech2 1.1.0, Planetside Exploration Technologies 1.0.2, Shuttle Orbiter Construction Kit 1.1.8 and Universal Storage 2 4.0.4. The shuttle kit has no plugin and only stock modules. HabTech2's large solar trusses and triple radiator carry three to six stock deployables each, every one recorded by its module index (SECOND-DEPLOYABLE-NOT-RECORDED).

| Mod module | Recorded as | On the ghost |
| --- | --- | --- |
| `ModulePETTurbine` (Planetside's wind turbines) | deployed, broken, and a rotor that turns while the real one's speed is above 0.01 | the unfolding clip and a turning rotor, no top once broken; the head faces the way it was saved (`PoseWindTurbineHead`) |
| `USAnimateGeneric` (Universal Storage 2's doors) | one clip per door, each to the opening limit set on the part | the clip on every shape the part shows (`everyAnimation`) |
| `USSimpleScience`, `USAdvancedScience` (its instruments) | deployed; the advanced one also a clip per sample taken | the instrument's clip and the sample clips |
| `USDecouple` | open from the moment its clip runs (the mod's own flag follows after a wait) | the clip of the opening covers |
| `USMeshSwitch`, `USSolarSwitch`, `USModuleGreeble`, the details of `USAdvancedScience` | nothing | the saved shape, solar cells and details; a detail that checks its bottom node shows while something hangs on it (`GhostMeshSwitches`) |
| `ModuleHabTechSolarPanel` (four HabTech2 parts) | nothing | the mounts of the roll-out array, only while the array is stored in that slot (`GhostMeshSwitches`) |

Known gaps:

- The wind's strength is not recorded: a rotor turns at one rate, and the head does not follow a turn of the wind.
- HabTech2's roll-out solar array stays rolled up. The mod adds its panel module while the game runs, so neither the part's config nor its prefab has it.
- A sample that was returned or thrown away stays drawn on its instrument.
- Universal Storage 2's two micro satellites have a stock antenna, which owns the part's deploy events, so their doors and instruments are not recorded beside it.
- One of a part's further solar panels that breaks is not recorded as broken.

## DMagic Orbital Science - science parts that move on the mod's own modules
Todo DMAGIC-SCIENCE-REPLAY, version 1.4.3, read 2026-12-22 from the decompiled DLL, the part configs and the models. Same table, recorders and ghost code as the section above (`ModPartModuleTable`), matched by name and read by reflection. The mod needs ModuleManager only. Its code is BSD-3-Clause, its assets CC-BY-NC-SA-4.0: nothing of it is committed here.

`IsDeployed` flips at the button press, before the clip plays, so a DMagic row is `startMarked`: the deploy event marks the clip's START, and the clip runs at the module's `animSpeed`.

| Module (parts) | Recorded as | On the ghost |
| --- | --- | --- |
| `DMModuleScienceAnimate` and `DMUniversalStorageScience` (GoreSat, imaging platform, magnetometer boom, RPWS, telescope, Universal Storage 2 parts) | `IsDeployed`: DeployableExtended / DeployableRetracted | the `animationName` clip, its colours included, and the bay clip of a Universal Storage part |
| a module with `oneWayAnimation` (`dmDAN`, `dmsurfacelaser`, `dmXRay`, `dmbioDrill` with either of its two drill clips) | ModuleClipPlayed, value -1, once at the clip's start | the clip runs once and holds its last pose |
| sample clips (`sampleAnim`, `indicatorAnim`: drill, solar collector, rover goo and materials bays) | ModuleClipPlayed, value = `experimentNumber` / `experimentLimit` | the clip goes to that level |
| `DMReconScope` | the deploy events | doors, then the scope turning; its turn ends before the doors close |
| `DMSolarCollector`, `DMUniversalStorageSolarCollector` | the deploy events | the collector and its glowing loop |
| `DMSoilMoisture`, `DMUniversalStorageSoilMoisture` | the deploy events, and ModuleSpinStarted / ModuleSpinStopped | the array opens, the arm turns at 20 deg/s and unwinds |
| `DMAnomalyScanner` | the same, and ModuleClipPlayed for `camDeployed` | the dish turns at 40 deg/s and unwinds, the camera swings out |
| `DMAsteroidScanner` | the deploy events and the spin events | the dish opens, tilts 45 degrees and searches; the yellow lamp blinks |
| `DMSIGINT` | the deploy events; `broken` is the stock deployable break | the dish opens; its objects are hidden while stowed, as the mod does on load; the shrouds are stock `ModuleJettison` |
| `DMBathymetry` | the deploy events, and `lightsOn`: LightOn / LightOff | the clip, the red and blue lamps and their lights |
| `DMSeismicHammer` | the deploy events, and ModuleClipPlayed -1 per blow | the arm, and the hammer clip once per blow |

`ModuleClipPlayed` (51) is additive: no format bump, and an older Parsek ignores it. `moduleIndex` is the clip's slot in its table row, so a new clip goes last in the row (pinned by `AModulesClipSlots_StartAsTheyWereSaved`). The event names no module, so on a part with several deploy modules only the clips of the first one that has any are recorded and shown (`ModPartModulePoll.ClipHolder`); the log names the other. A split seeds a one-shot clip as already run (value 1). A stock install has none of these modules: the recorders cache nothing and the ghost builder builds nothing.

NEVER read `IScalarModule.OnStop` on `DMSoilMoisture` or `DMUniversalStorageSoilMoisture`: the getter returns itself, and the stack overflow kills KSP. `ModPartMember.IsForbidden` refuses that member by name for every module.

**Parts of the first Universal Storage.** Their wedge model and its bay clip `Take 001` come from that mod, and the instrument sits inside. Read from the mod's code; that mod is not on this PC, so the length of the bay clip is not known and nothing here was seen.

One module, two clips (`secondClipField`: `bayAnimation`, or `USBayAnimation` on `DMAsteroidScanner`; the mod plays it only with `USScience = true`, and so does Parsek). Both clips start with the deploy at the module's speed. On the way back a door shorter than the instrument's clip waits and closes during the last part of it, so both end together; a door that is not shorter starts back at once with it. One event moves both: the ghost has one motion as long as the longer clip, and `DeployClipSpan` says which part of it each clip takes. A model without the bay clip keeps the instrument's (one log line).

| Part | Module index, type | Instrument clip (seconds at speed 1) |
| --- | --- | --- |
| `dmUSAsert` | 2, `DMAsteroidScanner` (its other two modules deploy nothing) | `dishDeploy` 5.6 |
| `dmUSAtmosSense` | 0, `DMModuleScienceAnimate` | `atmosDeploy` 6.0 |
| `dmUSGoo` | 0, `DMModuleScienceAnimate` | `RollingTop` 3.0, and the looper `RollingGoo` 4.0 at 2.5 times the speed while deployed; its last turn is finished after the retract |
| `dmUSMat` | 0, `DMModuleScienceAnimate` | `matBayDoors` 2.5 |
| `dmUSGoreSat` | 0, `DMModuleScienceAnimate` | `USshutterDeploy` 6.2 |
| `dmUSImagingPlatform` | 2, `DMModuleScienceAnimate` | `Deploy` 6.2 |
| `dmUSMagBoom` | 1, `DMModuleScienceAnimate` | `magBoom` 10.0, `animSpeed` 2 |
| `USRPWS` | 0, `DMModuleScienceAnimate` | `rpwsAnimation` 6.8, `animSpeed` 1.5 |
| `dmUSScope` | 1, `DMModuleScienceAnimate` | `scopeShutter` 6.2 |
| `dmUSSoilMoisture` | 0, `DMSoilMoisture` | `Deploy` 7.1; the arm unwinds before either clip runs back |
| `dmUSSolarParticles` | 0, `DMSolarCollector` | `collectorDeploy` 5.3, and `collectorLoop` |

Two modules, one clip. `dmUSAccGrav` (modules 2 and 3, `US_Enviro_Deploy` 1.5 with the bay) and `dmUSPresTemp` (2 and 3, both on `Take 001`) save an `IsDeployed` per sensor. Taking a reading with the second sensor deploys the first and sets the second's flag without playing anything. A retract of either sensor folds the shared clip at once and clears only its own flag: the bay does not wait for the other. On load any set flag poses the bay open. So the first module owns the clip (`TryGetOwningRow`) and stands deployed while any flag is set and the clip's playing speed, which keeps the last command, is not below 0. In a start snapshot two flags that differ give no opinion, and the start seed, read live, decides: an extend at the start of the recording shows the bay open at once (`IsDeployStartSeed`), a later one plays the motion.

Not replayed: the needles and rotors of `DMEnviroSensor` (a live sensor value); a small jump when a part whose bay clip is the longer one is reversed half way; the anomaly scanner's found lamp and its camera aim; the asteroid scanner's green lamp and its aim at the target (the ghost keeps searching under the yellow lamp); the score lamps of the seismic parts; the film canisters the recon scopes drop; the drill emptying its sample (the fill clip plays backwards instead); the reversed hammer clip on an asteroid; the 0.75 s delay before a broken signals dish hides its objects. A dish deployed through its antenna module starts late, because the mod flips `IsDeployed` near the end of that motion. One-shot clips, loops and turning parts stand still on Space Center ghosts, like centrifuges. `dmSeismicPod` has no clip.

Known conflicts, both outside Parsek: CKAN marks the mod as conflicting with ForScience; and its soil moisture sensor is reported to crash the VAB with KSPCommunityFixes 1.41.x (the getter above).

Science: ordinary DMagic results pay through stock and reach the timeline as stock science does. For recovered asteroid science the mod replaces what stock paid with its own figure (`DMRecoveryWatcher.RecoveryWatcher`, more or less science). `Patches/DMagicScienceCorrectionPatch.cs` names the subject around that call, so the correction is a row of the same flight, bound to the award: it shrinks or goes with it (todo DMAGIC-ASTEROID-CORRECTION-UNTAGGED, `ScienceAwardCorrectionTests`).

**Status:** xUnit-proven (`DMagicPartModuleTests`, both recorders over stand-in modules). In-game cells `DMagicPartModules` (5, FLIGHT, each skips without the mod) pass on the `modded-parts` install (lane PP-27, run `2026-12-22_0423`), and PP-26 (run `2026-12-22_0358`) finds no difference on the stowed parts. The mod runs there beside KSPCommunityFixes 1.41.1.

## Kerbal Planetary Base Systems - base modules, garages and corridors
Todo KPBS-BASE-MODULES, version 1.6.16 (2022-05-12, the latest), read 2026-12-22 from the decompiled DLL, the part configs and the models. Licence CC-BY-NC-4.0: nothing of it is committed here. It bundles CommunityCategoryKit and CommunityResourcePack.

| Module (parts) | What decides it | On the ghost |
| --- | --- | --- |
| `PlanetaryModule` (the science, greenhouse and MK2 habitat modules) | `nextIsReverse`, saved: where the clip was last sent, so it flips at the press. A `startMarked` row of `ModPartModuleTable`: DeployableExtended / DeployableRetracted at the clip's start | the `animationName` clip at speed 1 |
| `ModuleKPBSDependentLight` (the same three) | its own `nextIsReverse`; folding the module clears it | its clip moves nothing and fades the alpha of `_EmissiveColor` |
| `ModuleKPBSModelSwitch` (garage cover, garage adapter) | `numModel`, saved, picked in the editor | every other name of `transformNames` is left off the ghost |
| `ModuleKPBSMeshToggle` (garage decoupler) | `transformsVisible`, saved, picked in the editor | the cover is left off when it is off |
| `ModuleKPBSCorridorNodes` (corridors, crossing, drill) | nothing is saved: which of its nodes hold a part (the snapshot's `attN` rows) | `GhostAttachedMeshes`: an arm at each neighbour, a wall piece at each unused corner of the crossing |

Two start-marked modules on one part. DMagic's play one clip between them (`SharesDeployClip`), these two each play their own (`ModPartModuleRow.ownClip`), so each keeps its row, its events under its own `moduleIndex`, and its own ghost clip on the layer its config names.

The corridor rule, as the mod has it. An arm shows at a node that holds a part. A part with no neighbour at all shows every arm (the drill, with `showAllWithNoAttachment = false`, shows none). A corner wall shows while none of its two nodes holds a part and the part does not stand alone; with every node in use the mod leaves the walls as modelled, so they show. The mod looks again when the vessel changes in flight: when a neighbour is decoupled or destroyed the arm goes. On the ghost a neighbour counts while its part is still on the ghost, asked again wherever struts and fuel lines are. An undocking changes nothing, because stock leaves the attach nodes alone there.

No outside look, so nothing to record: `ModuleKPBSNuclearStorage`, `ModuleKPBSConverter`, `PlanetaryGreenhouse`, `ModuleKPBSTransparendPodHelper`. The other doors, ramps, legs and lamps use stock modules and replay as those do.

The garage side wall has two stock door animations and a stock cargo bay module that names one of them; the other is recorded as a deploy of its own (todo CARGO-BAY-SECOND-DOOR).

Known gaps. A neighbour attached with EVA construction during a recording grows no arm on that recording's ghost. With Kerbalism the greenhouse has no `PlanetaryModule`; its light alone is covered by code and was not tested.

**Status:** xUnit-proven (`PlanetaryBasePartTests`, both recorders over stand-in modules). In-game cells `PlanetaryBaseParts` (6, FLIGHT, each skips without the mod) pass on the `modded-parts` install (lane PP-29, run `2026-12-22_2150`), and PP-28 (run `2026-12-22_2154`) finds no difference on the 68 stowed parts. The flexible corridor, which loads only with KAS, was not tested.

## Feline Utility Rovers - switches, lamps, rotors, the bay docking port and trailer hitches
Todo FELINE-ROVER-PARTS, read 2026-12-28 from the source and the decompiled 1.3.6 release, which agree. Nothing of the mod is committed here (CC-BY-NC). Pin: `harness/provision/pins.toml`.

| Module (assembly `KerbetrotterTools`) | Recorded as | On the ghost |
| --- | --- | --- |
| `ModuleKerbetrotterMeshToggle` (covers, plaques) | `transformsVisible`: ModulePoseSet 0 or 1 | the listed objects shown or hidden together |
| `ModuleKerbetrotterMeshSwitch` (bay mounts, canister and leg bases), `ModuleKerbetrotterMultiLight` (the lamp looks of bumper, front, rear tank, drill and airlock) | `numModel`: ModulePoseSet with the number | only the chosen one of the listed objects |
| `ModuleKerbetrotterResourceSwitch` with `ModuleKerbetrotterTextureShift` (tank and freight labels) | `selectedSetupID`: ModulePoseSet with a number made of its text (`ModPoseRow.TextCode`) | the label's texture at the config's offset for these contents |
| `ModuleKerbetrotterDockingAdjustment` (the bay docking port's height) | `dockPosition`: ModulePoseSet with the height | the `animationName` clip at that height, at the module's rate; at `defaultposition` until the port is first taken out, and again after it was folded and taken out once more, until a new height is set (the module forgets the old one) |
| `ModuleKerbetrotterEngineAnimation` (hover rotors, boat propeller) | nothing beside the engine | turns at the engine's recorded power, with the module's run-up time |
| `ModuleKerbetrotterLight` (headlights, bay lamps; a `ModuleColorChanger`) | `animState`: LightOn / LightOff with the lamp's number (`ModPartLamps`) | its own surfaces glow, and the lights under `lightTransforms` shine at the model's strength |
| `ModuleColorChanger` on `Lynx.RearAirlock` (windows and tail lamps) | the same, for this part alone | the same; its lights are those of the chosen lamp look |
| `ModuleKerbetrotterHitch` (active hitch, bellowed joint) | `rotation1` or `rotation2`, of the end at the parent: servo events of the hitch part, module numbers 208 to 210 | the hitch part and everything below it swing about its origin; the mesh of each end stays with what hangs there (`visibleTransformNames`) |
| `ModuleKerbetrotterRotateBetween` (the bellows' rings) | nothing | each ring at its share between the two ends |
| `ModuleKerbetrotterMeshHide`, `ModuleKerbetrotterEditorMesh` | nothing | the objects are left out (`GhostMeshSwitches`) |

- All the switches can be changed in flight by an engineer on EVA beside the part. Such a change counts as something the player did, by the existing rule for every change to a part's shape (`SwitchSegmentNoOpClassifier`).
- The rotor module's `speedCurve` and `rotationAxis` are private fields. Unity does not copy them from the part's prefab to the part in flight, so the real rotor goes straight with the throttle, about its own Z. An in-game cell checks that on a real engine.
- Known gaps: a rotor that idles at zero power stands still, because the recorder takes an engine without thrust for a stopped one; the hover engines do not tilt with the steering.
- The hitch (`HitchBend`) is a free joint with a spring, on three axes at once, up to 25, 15 and 30 degrees; "Lock" only holds it where it stands. So it moves for as long as the rover drives. It is recorded as the rotation vector of the bend, one servo event a number, where a straight line would be more than 1 degree off, at most five times a second; a parked rover writes nothing. A swing is never an action of the player: a visit that did nothing else is dropped, and a recording's idle end is still trimmed. The bend is the mod's own saved number, so the snapshot and the events agree. A recording from before this has only the bend of its snapshot.
- Lamps: a part's first colour changer stays the lamp 0 of every older recording; each further one has a number of its own, so the headlights no longer light the cabin. The lamp looks (`ModuleKerbetrotterMultiLight`) take their brightness from the part's first colour changer in the Light action group. The real lamps take 1.25 s to light up; on a replay they switch at once, as all cabin lights do. Older recordings have no events of a numbered lamp, so it stays as it was at the start.
- The ramp bay's two lamps share no surface: in the game the bay lamp lights `Lamp` alone and the tail lamps all the rest (log lines `FelineRoverParts lamp`, PP-125 `2026-12-28_2301`).
- No outside look, or the look of stock modules: the intake, converter and harvester switches, the engine control and the nuclear storage.

**Status:** xUnit-proven (`FelineRoverTests`, both recorders over stand-in modules). In-game cells `FelineRoverParts` (7, FLIGHT) pass, with every lamp's glow and light equal to the real one (PP-125 `2026-12-28_2355`). A seventh cell bends real hitches, two trailers in a row among them, and compares the ghost (`HitchBendTests`; green on 2026-12-29, PP-125 `2026-12-29_0632`). PP-124 (`2026-12-28_2258`) finds the same picture on 60 of 63 parts; the other three are the hover engine's round motor housing, half a turn round, and two wheels that hang lower in free fall. PP-125 finds 29 of 33 states alike; the other four are that housing three times and a skid that hangs lower.

## Spaceplane and rocket part packs (Bluedog, Tantares, SpaceY, Tundra, Mk2 / Mk3 Expansion, Mark IV, OPT, Airplane Plus) with Firespitter and Interstellar Fuel Switch
Todo PART-PACK-SUPPORT, read 2026-12-23 from the packs' configs and the decompiled DLLs. Most parts use stock modules and B9PartSwitch and replay as those do; Mk2 and Mk3 Expansion have nothing else that shows. Nothing of the packs is committed here. Versions and archives: `harness/provision/pins.toml`.

| Module (from) | Recorded as | On the ghost |
| --- | --- | --- |
| `ModuleSimpleAdjustableFairing` (SimpleAdjustableFairings, in Bluedog and Tantares) | `deployed`: ShroudJettisoned | the fairing the module builds when the part starts: slices of base, walls and cone from the config, the shown B9 subtype's `DATA` and the saved `numSegments`; gone once opened |
| `DMModuleScienceAnimateGeneric` (Bluedog science) | as DMagic's own class: deploy events, ModuleClipPlayed for one-way and sample clips | the same clips |
| `ModuleBdbDecouplerAnimation`, `ModuleBdbMercuryLandingBag` | `animPosition` above 0: DeployableExtended | the `animationName` clip from that moment |
| `ModuleBdbAnimatedEngine` | `deployed` | the same |
| `ModuleBdbJettison`, `ModuleBdbScuppers` | `isJettisoned`: ShroudJettisoned, unless a named panel is still in sight on the part | the objects `jettisonName` names are hidden |
| `ModuleBdbSymmetricalPart` | nothing | the side saved in `isSideA` |
| `ModuleAdvancedLookAtConstraint` (Bluedog engine actuators) | nothing | each strut turns to its target, with the target's up |
| `ModuleDeployableEngine` (Bluedog nozzle extensions) | nothing | see the table above |
| `ModuleTundraDecoupler`, `ModuleTundraAnchoredDecoupler` | `deployState` | the `animationName` clip |
| `ModuleTundraSoot` (Tundra's Falcon 9 parts) | nothing | the decal texture and the soot amount of the saved choice, on its own copy of the material |
| `FSwheel`, `FSanimateGeneric` (Firespitter, Airplane Plus) | `deploymentState`; `reverseAnimation`, where the clip was last sent | the clip; a wheel's runs from time 1 (up) to 0 (down) |
| `FSengine`, `FSengineBladed` | `EngineIgnited` and not `flameout`: ModuleSpinStarted / ModuleSpinStopped | its propellers |
| `FSwing` (the F-86 wing's flap and slat), `FSairBrake`, `FSVTOLrotator` (the tilting engines of Firespitter and B9 Aerospace) | `flapTarget`, `leadingEdgeExtended`, `targetAngle`: ModulePoseSet with the new target | the transform the config names runs to the target at the module's own rate |
| `FSplanePropellerSpinner` | nothing beside a stock engine | the propeller runs up and down and shows its disc above `rotorDiscFadeInStart` |
| `FSpropellerTweak` (Firespitter's adjustable propellers and rotors) | nothing | the saved number of blades, blade length and engine length (`PropellerTweakPlan`), without the parts list's preview objects |
| `FSanimateThrottle` (nozzle petals of Retro Future's jets) | nothing | the clip follows the recorded throttle at the module's `responseSpeed`; a heat clip of the same layer stays dark, because the module stops it in the game too. A part without an engine stands still |
| `FSanimateManually` (the flipping Apache gear) | nothing | its swivels turn with the gear's clip, to the side saved in `invertMotion` |
| `FSmeshSwitch`, `FStextureSwitch`, `FStextureSwitch2`, `InterstellarMeshSwitch`, `InterstellarTextureSwitch`, `InterstellarTextureSwitch2` | nothing | the objects and textures of the saved choice (`GhostMeshSwitches`) |
| `AnimatedContainerContent`, `InflatableStorageTank` (Interstellar Fuel Switch) | nothing | the clip stands at the share the tank held in the snapshot |

Parts moved by code (todo FIRESPITTER-WINGS; `ModPartStateFamily.Pose`, `ModPartPoses`, `GhostModPose`). A module that turns or slides a transform towards a target it keeps has a row of `ModPoseRow`s; one event per new target is recorded and the ghost computes the run there. The event's `moduleIndex` is the pose's place among all poses of the part, a saved number, so a new pose goes last in its row. What the modules do, decompiled from Firespitter 7.17:
- The flap stands at `Euler(the AILERON's rest angles + controlSurfaceAxis * flap)`, so in flight it is 0.34 degrees off the way it was modelled. On the ship's left the angle turns round.
- The slat moves from its retracted to its extended marker, on the left with the lower set of transforms. With `autoDeployLeadingEdge` (the F-86 wing) the module works it by itself, out below 90 m/s or above 15 degrees of attack. A target must stand for 0.5 s before it is recorded, dated at the moment it changed, and such an event does not count as something the player did.
- The side is worked out on the first frame in flight and saved (`wingIsPointingLeft`, `positionOnVesselSet`).
- The wing steps 0.3 degrees of flap and 0.01 of the slat's way per FRAME. The replay takes 60 frames a second. The air brake and the engines step one degree a physics tick.
- After a load the real parts run to their target from the rest; a replay that starts there shows them there at once.

Propellers (`PropellerMotion`). The module moves one number each frame, the share of full speed: beside a stock engine by `share += (target - share) * engineAccelerationSpeed / spinUpTime * dt`, beside Firespitter's own engine in straight lines of `powerProduction / maxRPM` up and `engineBrake / maxRPM` down. The ghost uses the closed form of both over the playback time. Above the disc share the module stops turning the blades, hides them and turns the disc at `rotorDiscSpeed`. With no disc on the model, or a named blade missing, the module never shows the disc. Two modules on one propeller add up.

Mesh switches. Firespitter leaves out a group none of whose objects is on the model, so the saved number counts only the others; Interstellar counts by `objectDisplayNames`, sorted by `indexNames` when `orderByIndexNames` is set. Both modules leave the part prefab as modelled, so without this a replay drew every variant at once.

Several animation modules on one part. Every deploy module keeps its own events and its own ghost clip; modules that play one clip have one owner (`ModPartModuleTable.TryGetOwningRow` over the clips they name). A stock `ModuleAnimateGeneric` beside them is recorded unless one of them plays its clip (Tundra's launch towers lean with one and release with the other). A stock handler takes the part only when it moves something (`FlightRecorder.StockPosesDeploy`): the bay of `bluedog_Saturn_S4B_SLA` names the petals' decoupler, and the trackers of the Mariner cameras play a placeholder clip that turns an empty object (`IsPlaceholderClip`, by name).

Surfaces. Each `ModuleAeroSurface` / `ModuleControlSurface` of a part has its own clip, by module index (`GhostVisualBuilder.CollectSurfaceModules`). A deploy event carries stock's signed angle on every path that writes one, the start of a recording included (`PartStateSeeder.StampSurfaceDeflections`); without it a control surface keeps its config's side, because its side depends on where the ship's centre of mass is. An airbrake's side is in its config alone (`brakeDeployInvert`). Arms that aim at each other's tips (AirplanePlus `kruegerflap`, `FXModuleLookAtConstraint`) settle over a few frames on the live part, so the ghost repeats the list until nothing turns (`GhostPlaybackLogic.ApplyLookAtConstraints`, at most 16 passes); one pass left them 14 degrees off (PP-31).

Rules these packs showed, true for any part (PP-32):
- Rim light. `Part.CreateRendererLists` puts a black `_RimColor` block on every renderer of a part that is not a kerbal, so a material exported with a rim colour never glows in flight. The ghost does the same where the material has one (`GhostVisualBuilder.PartRim.cs`). Except on a shroud that stock hands to the part below it (`ModuleJettison`, `isFairing` with `decoupleEnabled`): stock then writes no block on it, so it does glow.
- Variants. A `GAMEOBJECTS` rule acts on the FIRST transform of its name (`PartVariant.FindChild`); later ones of that name keep their state.
- Clips. A transform a clip holds at one pose at both ends stands there, also when the prefab was exported at another pose. Not for landing gear, whose wheel modules write those transforms themselves (`ClipHoldsCount`), nor for the clips whose stowed end is guessed (`SampleLadderStates`: drills, robot arms), which are chosen by how much they move.
- Clips that return. A mod module's clip that ends where it began is played as it moves in between (`ClipMayReturn`; Tundra's Falcon 9 interstage). A stock module's is still read as no deploy.
- Trackers. `ModuleDeployablePart` turns to the Sun, the home planet or the planet the ship is at (`trackingMode` SUN / HOME / CURRENT) plus `TrackingAlignmentOffset`, and so does the ghost. With NONE, and VESSEL (a live ship's id), the ghost stands still.
- Pistons. The moving half stands at `axis * extension` from its parent's zero, not from where it was modelled (`ServoZeroPosition`).

Known gaps. Bluedog's three scan platforms that turn to the planet beside their science clip (`bluedog_Mariner69_ScanPlatform`, both `bluedog_Mariner3_TV_Camera`) stand still: the tracker is a stock `ModuleDeployablePart` with a stand-in clip, and only the science module's clip is recorded for the part. On a part with several stock deployables each one with a clip of its own is recorded by its module index (the second wing of `bluedog_Skylab_powerModuleSolar_double`, the antenna of the two OV1 probe cores, the second axis of the two Voyager scan platforms), but only the first one's break is; recordings made before 2026-12-24 hold the first one only (todo SECOND-DEPLOYABLE-NOT-RECORDED). The lamps of OPT's reactors light with the reactor but do not pulse while it runs (`activeAnimationName`). A part has one shroud state, so of the two heat shields of `bluedog_Pioneer_Probe` only the first leaves. On a part whose stock panel does have a clip only the panel is recorded (`bluedog_LTV`: not its drill, doors and lamps). A recording of the two Mariner 3 cameras made before this support shows the aperture open. A repaint, a mesh change or a tank that fills during a recording is not followed: the snapshot's look stays. A windmilling propeller, one driven by thrust (`thrustRPM`) and the drag of a bladed rotor on its run-down are not modelled. A part with an adjustable fairing and scuppers (`VanguardFairing_SAF`) records the fairing only. Bluedog's data-removal clip, `ModuleBdbAccelAnimation` (2 parts) and Firespitter parts that only follow the player's steering (the ailerons of its own wings, `FSrotorTrim`, `FSpartTurner`, `FSrudder`, `FSmultiAxisEngine`, `FSmimickRotation`, blade pitch and the steering of a tilted engine) are not followed. Of the parts moved by code: a wing recorded at another frame rate than 60 moves its flap in another time than its replay does; a wing damaged until it jams still moves on the replay; and an air brake or engine sent to a new angle on a ship the player does not fly moves on the replay at once, while the real one waits until the ship is flown.

**Status:** xUnit-proven (`PartPackModuleTests`, both recorders over stand-in modules). In-game cells `PartPacks` (8, FLIGHT, each over every loaded part that carries its modules) and lanes PP-30 to PP-35 on the installs `modded-planes`, `modded-rockets` and `modded-bluedog`, all green 2026-12-23. The parts moved by code: `FirespitterPoseTests`, in-game cells `ModPartPoses` (3) and lanes PP-70 (motion) and PP-71 (end poses), green 2026-12-25 with every picture read matching. No whole flight with these packs is recorded yet.

### Kerbal Aircraft Expansion
Todo KERBAL-AIRCRAFT-EXPANSION. Version 2.8.1.2 (net-lisias-ksp/KAX), read 2026-12-28 from the tagged source, the release's files and the decompiled `KAX.dll`. 16 parts: nine propeller engines, a jump jet, a helicopter's main and tail rotor, four fuselage pieces. Nothing of its own had to be added.
- Its plugin has no part module: a filter in the editor's parts list and a start-up check that Firespitter is there. The release's configs, models and sounds are the ones of the source.
- `FSplanePropellerSpinner` beside a stock engine: the table above. Every propeller, blade and disc its configs name is on the model, so every disc shows, also with two spinners on one part or on one transform (the Kuey and the tail rotor).
- `FStextureSwitch2` (the five paints of both radial engines): the table above.
- `FSswitchEngineThrustTransform` (reverse thrust) turns the thrust only. The smoke hangs on another transform, so nothing of it can be seen.
- `FSengineSounds`: sounds only, see ENGINE-SOUND-BY-PROPELLANT in the todo. `FSengineMenuCleaner`: menus only.
- The jump jet's glow and the intakes are stock modules. The mod has no tail hook.
- The jump jet cannot run in KSP 1.12.5, in any install: its config hangs a light on the `power` effect, and stock's `ModuleEngines.SetupFXGroups` throws on that (it clears the flameout lights, then counts through them with the power ones). Nothing to replay, so nothing for Parsek to do.
- Smoke: `PREFAB_PARTICLE` on `fxTransform`, which three of the four vintage models have twice. Stock uses the first (`Part.FindModelTransform`); the replay put an emitter on both until 2026-12-28 (`EngineFxBuilder.KeepStockMounts`). Neither side gives a particle at these settings, so it was never seen here.

**Status:** lane PP-127, 2026-12-28 (`2026-12-28_1938`): all 40 cases match. The 16 parts stand as the real ones do, and the propellers, rotors, blur discs and smoke emitters work as theirs do.

## B9 Aerospace, SXT Continued and Ven's Stock Revamp (with SmokeScreen and B9 Animation Modules)
Todo B9-SXT-VEN-PARTS, read 2026-12-24 from the packs' configs and the decompiled DLLs. Most parts use stock modules, B9PartSwitch and Firespitter modules and replay as those do (the section above). Nothing of the packs is committed here. Versions and archives: `harness/provision/pins.toml`.

| Module (from) | Recorded as | On the ghost |
| --- | --- | --- |
| `MODEL_MULTI_SHURIKEN_PERSIST` (SmokeScreen effect node, B9's engines; RealPlume's settings of it: "RealPlume" below) | nothing of its own; the engine's power | the effect's model, driven by the node's own curves of power, air density, Mach number and outside temperature (`GhostSmokeScreenPlume`), each particle grown by its age (`GhostSmokeScreenEmitter`) |
| `ModuleB9AnimateIntake` (the plugs and doors of four intakes) | nothing | the clip follows the module's curve of the ship's Mach number; closed, it stands at the module's closed end |
| `ModuleB9AnimateEngineMultiMode` (the F119 nozzle) | nothing | the clip follows the module's curves of the recorded power of the lit mode and of the Mach number |
| `ModuleB9AnimateThrottle` (the heat of three jets and an HX engine) | nothing | the clip follows the engine's recorded power |
| `FXModuleConstrainPosition` (STOCK: F119 nozzle plates, the S3 cockpit's visor, Ven's rover wheel; the stock gear `SmallGearBay` carries it too) | nothing | each mover takes its target's place, turn or both, as its two flags say |
| `FSanimateGeneric` whose clip loops (`SXTRotatingMk2Ring`) | the switch, as a deploy event | the ring keeps turning from the event until it is switched off |

Four facts the first pictures taught (PP-60, 2026-12-25). SmokeScreen emits in `LateUpdate` while the warp mode is the on-rails one, which is the mode in space at 1x too, so the ghost's emitter does the same (`GhostSmokeScreenEmitter.EmitsLate`). A lamp whose model holds range or intensity 0 (Ven's lamps, SXT's truck cabins) casts no light in KSP 1.12, because `ModuleLight` only stops the clip that used to raise it. A `ModuleAnimateHeat` clip that targets nothing the model has shows nothing. A plain `ModuleRCS` (SXT's MEM and X-405) puffs `Effects/<fxPrefabName>` under each thruster and reads no EFFECTS node (`BuildPlainRcsPuffs`).

A SmokeScreen plume with a temperature curve that ends in cold air goes out up high on the ghost too: B9's wet smoke of the F119 and the turbojet, and the SABRE's closed-cycle smoke, do that on the real part.

Two more from PP-59 (2026-12-25). A variant's GAMEOBJECTS names are matched with their case, as stock does (`ParseVariantGameObjectRules`): Ven's aerospike has a `fairing` beside the stock model's `Fairing`. An animation beside a control surface (SXT's folding wing, REKT's fins, PLANA's swing wings) is recorded since 2026-12-31 under its own module, and the ghost moves the fold and the surface as two clips; a flight from before then shows the fold as its snapshot has it.

Two from PP-61 (2026-12-25). SmokeScreen allows 1,000 particles over all craft (`maximumActiveParticles` in its `SmokeScreen.cfg`) and thins every plume above that; replays follow the same limit with a count of their own ("RealPlume" below). Its emitter also emits particles of zero life: the dry mode of the F119 and the turbojet flickers a grey puff at the nozzle in warm air, which the ghost leaves out.

Known gaps. A model's own animation that no module drives (the rings in B9's HX1 generator, the fan of SXT's two inline intakes) stands still. Until it is first switched on, the live SXT ring creeps backwards with lit windows, the ghost's stands still and dark. The doors of Ven's shielded and inline docking ports stand open after every load until they are first used, on the ghost too (the start of the lamp Ven's adds stops the clip that closes them, `IsClipStoppedAtStart`); a recording that starts after the player closed them again, without a load between, shows them open until they next move. The deflectors of B9's stack separator open without their small lights. The head of Ven's orbital scanner turns at another phase. A thruster fired at under a fifth of its power shows a faint puff where the real one shows next to none. The holder of B9's VS1 and VA1 engines, which the player tilts (`FSVTOLrotator`), replays as Firespitter's own do. An intake opened or closed in flight keeps the state of the snapshot, because the recording holds no intake switch. An engine that is throttled to nothing after it ran counts as idle, not as shut down, for these clips. The SXT ring turns at full speed at once and stops at once: the live one takes a few seconds to spin up and drifts slowly backwards when off. The shock cone of `SXTshockConeIntakeSize2` (`FSanimateThrottle`, moves with the ship's throttle and has no engine) stands still. `SXTAlouetteI` has four solar panels on one part; those with a clip of their own are recorded (todo SECOND-DEPLOYABLE-NOT-RECORDED), not checked on this part. SmokeScreen plumes on RCS thrusters are not read; no part of these packs has one. The landing gear of B9 Legacy exists only beside KSPWheel, and the unofficial B9 6.6.1 is not on CKAN: neither was looked at. Nothing visible to do for `FSpropellerAtmosphericNerf`, `ModuleBounce`, `FSbuoyancy` and `RetractableLiftingSurface`.

**Status:** xUnit-proven (`GhostSmokeScreenPlumeTests`, `GhostB9ClipDriveTests`, `GhostReStockConstraintTests`). In-game cells `B9AeroParts` (4, FLIGHT, each over every loaded part that carries its modules) and lanes PP-58 to PP-61 on the install `modded-b9aero`; PP-59 (`2026-12-25_0431`, `B9AeroParts` 4 of 4) and PP-60 (`2026-12-25_0450`) are green with the fixes, PP-61 (`2026-12-25_0526`: jets, propellers and parachutes in air) is green, PP-58 (`2026-12-25_1406`) is green. The docking port doors were fixed after it and match in PP-59 (`2026-12-25_1444`) and PP-58 (`2026-12-25_1504`); the first of these also shows B9's VS1 and VA1 tilted as the real ones. The photo sweeps do not press the mods' own modules; those are checked by the in-game cells.

## Stockalike Mining Extension - drills, pumps, legs and wheels (read on 2027-01-01)

Version 2.0.0.2 (SuicidalInsanity, kept up by linuxgurugamer; CC BY-NC-SA 4.0; needs only Module Manager).
39 parts and no plugin: every part runs on stock modules, which Parsek replays on any part. One fix came of it: the
2.5 m drill's model has three sibling pieces of one name (`HousingBase`), each with a flap below it, and only the first
one's flap opened. The walk along a clip's path now tries every sibling of a name (`GhostVisualBuilder.FindByPath`).

| The mod's parts | Stock module | What Parsek does |
| --- | --- | --- |
| seven surface drills, 0.625 m to 3.75 m and Mk2 | `ModuleResourceHarvester`, `ModuleAnimationGroup` | folds out with the recorded deploy, turns from the drill's start to its stop, counts the ore as mined at that place |
| three ocean pumps, two air condensers | the same, `HarvesterType` 1 and 2, no running clip | folds out; a pump counts as a drill, a condenser collects from the air, which Parsek counts as mined without checking it against a rate. Not flown |
| four refineries, four generators | `ModuleResourceConverter`; the three larger refineries also `ModuleAnimationGroup` | what a refinery makes counts as made there, as with stock's; the 3.75 m one's working clip runs while it works |
| pillar legs, landing gear, podded wheels | `ModuleWheelBase`, `ModuleWheelDeployment`, suspension, steering, motor | as stock's |
| claws, the asteroid docking port and the asteroid habitat | `ModuleGrappleNode`, `ModuleAnimateGeneric`, `ModuleDockingNode` on the port | as stock's |
| ore tanks | none that moves | as stock's |
| small engines and thrusters | `ModuleEnginesFX`, `ModuleRCSFX` | as stock's |

It has its own optional patches for TweakScale and OSE Workshop, which the test install does not carry. Lanes
PP-188 (all parts, and the drills at work) and MINE-24 (a supply route from a mining site with its small
drill), install `modded-wheels`; todo STOCKALIKE-MINING-EXTENSION.

## KIU Pack - Chinese launch vehicles, crewed ships and the booster net (read on 2026-12-28)
Read from its public source (Armo00/KIU-Pack, commit 7466cc9 of 2026-12-28; CC BY-NC-SA 4.0, so nothing of it is copied) after the owner's question. Three part packs (launch vehicles, crewed ships, deep space) with four plugins. The four DLLs in the repository are the code of its sources (built, decompiled and compared; the only differences are the compiler's). No network, file or process access.

- **No clash found.** The plugins patch nothing of stock and read loaded ships only, so they leave replays alone. The one Harmony patch goes on the old TweakScale, when that is installed. Its part patches name its own parts.
- **What it needs.** ModuleManager and B9PartSwitch; Waterfall for the engine flames; RealChute for the parachutes of Shenzhou, Mengzhou and Tianwen-1, which its CKAN entry does not say. The clone's mod folder is 2.0 GB. CKAN carries the versions of July 2026, from SpaceDock, not opened. The net, the CZ-10B and the longer tanks came to the repository in September and October, so by those dates they are in its GitHub copy only.
- **What should replay already, by reading.** Stock engines, decouplers, solar panels, hinges, wheels and lights, B9PartSwitch and stock variants, RealChute, and Waterfall plumes, with the rows below. `PusherAnimatedInterstage` plays a stock `ModuleAnimateGeneric`, which is recorded. `ModuleUnifiedGimbalController` only sets stock gimbals. `ModuleWaterfallRemapControllerFix` only repairs Waterfall's live values.

| What the player does | What a replay shows | Why |
| --- | --- | --- |
| Lengthens a tank (`ConfigurableTank`: CZ-10B and CZ-12B stages 1 and 2, CZ-8A stage 2) | The tank at its saved length | The module moves the tank's ends and copies its middle in `OnStart`; `GhostConfigurableTank` reads its saved `segments` and `BuildConfigurableTank` does the same on the ghost, for old recordings too. The CZ-10B first stage is one metre longer by default |
| Fires the Zhuque-3 nine-engine cluster | The flame of the nozzles that burn | The four plumes (1, 3, 5 and 9 engines) take their throttle from a Waterfall `custom` controller that `ModuleTQEngineModeSwitch_v3` sets: 0 for all but the chosen mode. Each mode is an engine module of its own and only the chosen one is lit, so `EngineModeClusterPlan` gives each plume its own engine's recorded throttle. With RealFuels the cluster is one engine and the mode is not told, so these plumes stay off: a stand-in flame with the default plume style, only the shutdown puff with "MangoTech Remade" |
| Picks the "MangoTech Remade" plume on the TQ-12A engine or the cluster | The whole flame | Seven of its effects read a Waterfall `VELOCITYCONTROLLER` (`speed`), which `WaterfallPlumePlan` now feeds with the recorded surface speed (its mode 0; the other two modes stay unmodelled). It counts for any mod's plume |
| Launches from the CZ-10B launch tower (`CZ10BLaunchErector`) | The tower at its chosen height, its arms opening, its back leaning away and its clamps letting go, each at the pack's own speed. A flight from before the update shows the tower as it stood at the start of each recording | The module builds the height in `OnStart` (`GhostExtensibleMast` does it on the ghost, also for old recordings) and plays five clips from four saved numbers; the recorder writes each clip's start and its end (`ModPartModuleTable`, clip rows with `runsToEnd`), and the ghost runs from one to the other. Letting go of the rocket is stock `LaunchClamp.Release`, so the split and the refund take the stock path |
| Puts markings on a Procedural Fairings fairing (`ModuleProceduralFairingDecal`) | No markings | Made at run time; cosmetic |
| Fires a motor whose Waterfall config names a template that is not installed (`lemon-srb-sep`: the separation motors and the CZ-3, CZ-7, CZ-7A and ZQ-2 upper stages) | No flame, as in the game | Waterfall logs the missing template and draws nothing; the ghost puts no stand-in there (`FindFlamelessWaterfallModules`) |
| Fires the main engine of the Shenzhou service module | Its plume is about a quarter wider than the real one, and 25 to 35% shorter at low thrust, up to 20% at full | Its nozzle is scaled unevenly, and the size Unity leaves there hangs on how the ship was turned when it loaded; the ghost takes the mean (`TryWaterfallUnevenBaseScale`, known limit) |
| Fires the 36 thrusters of the Shenzhou service module | All 36 at once | The recorder tells the nozzles of one module apart up to 24 (known limit) |
| Picks the "Matte" paint (`SurfaceGloss`) | The matte part | A `COLOR` and a `FLOAT` of a B9 subtype's `MATERIAL`, put on the ghost by `ApplyB9MaterialRules` |
| Catches a booster in the net (`KIUNetRecovery`) | The ship at its mast height with its four cables; the caught booster sinks, rebounds once and hangs 11.6 m lower with its hooks folded to 50 degrees and the cables bent through them | The mod sinks the booster's model on the cables while its parts stay put, and draws the cables at run time. `GhostRecoveryNet` holds the same curves; the cables come down 8 m, and the booster by that and the 3.56 m the mouths of its hooks rise as they fold (`SinkFor`); the recorder writes `bufferElapsed` as one clip. A booster hangs in the net when the snapshot has all four `hookRopePairs` on the parts attached to the ship. Before the catch the cables stand still where they were saved: how they follow a booster on its way down is not recorded |

**The net.** It works on loaded, unpacked ships within 180 m of the recovery ship. With four open hooks on the cables it joins the ships with stock `Part.Couple`, takes the player to the joined ship and shuts the engines down; its Release button is stock `Part.Undock`.
- Parsek records the catch as a dock of kind `Unknown`, as with a docked KAS pipe, and the release as an undock. A supply route refuses such a stop.
- The catch pays nothing. The money comes when the player recovers the ship with the booster on it, or the released booster, which are stock recoveries.
- A booster dropped and left behind is never caught, because it is not loaded; Parsek judges its fall as any stage's. Re-Fly of the booster is how a player flies both, and the Re-Fly design lets a re-flown ship dock with a real one. The save it goes back to must already have the recovery ship in place.
- `receiverId`, `hookRopePairs` and `animatedExtraHookIds` name parts by `persistentId`, and `sourceRootFlightId` by flight id. When Parsek puts a ship with a caught booster into the world at the end of its recording, the parts get new ids, and `VesselSnapshotOps.RemapNetRecoveryIds` carries these over (`netRecoveryRemapped=` in the respawn line). Without that the mod does not know its booster: Release does nothing and the joint is not locked. An id of a part that is not on the ship is kept as it is.

**Status:** owner go 2026-12-28 for everything, todo KIU-PACK-SUPPORT. Built: all of it (`KiuPackTests`, `KiuTowerAndNetTests`). Install `modded-kiu` (the pack at commit 7466cc9, RealChute, Waterfall); lanes PP-144 (stowed, and the tanks five segments longer), PP-145 (opened and moving), PP-146 (engines) and PP-156 (a real tower and a real catch beside their ghosts, and the release of a booster on a ship Parsek spawned). PP-156's first flight (2026-12-29_1134) was red: the ghost's booster hung 3.56 m too high, fixed, and its second was green. The first flights of PP-144 to PP-146 the same day found flames the game does not draw, plume sizes, a lamp, the matte paint and the left solar panels of Lanyue and Tianhe, mirrored models that turned to the wrong side; all fixed. All four lanes flew again that night on commit 96da45dd: green, and no picture that is off shows a fault of the replay (todo KIU-PACK-SUPPORT). Not read: the release zips on GitHub and SpaceDock.

## RealPlume (SmokeScreen plumes on stock and modded engines)
Todo REALPLUME-SUPPORT, install `modded-realplume`. Read 2026-12-28 from RealPlume 13.3.2 and RealPlume Stock Configs 4.0.8 (KSP-RO; configs, models and sounds, no plugin) and from SmokeScreen 2.9.1.0's public source.

RealPlume gives an engine `MODEL_MULTI_SHURIKEN_PERSIST` effect nodes and makes it a `ModuleEnginesFX`; the ghost builder takes them from the part as it takes any other EFFECTS node. It uses two of SmokeScreen's inputs only, air density and Mach number, and no RCS part.

| SmokeScreen setting | On the ghost |
| --- | --- |
| `emission`, `energy`, `speed`, `size`, `scale`, `force`, `offset`, `grow`, `logGrow`, `logGrowScale`, `linGrow`, `sizeClamp` | drawn since B9 Aerospace (above) |
| `randConeEmit` | a new particle is tilted away from the axis by a point of a disc |
| `vRandPosOffset`, `vPosOffset` | a new particle starts a random or fixed time ahead along its way |
| `initalVelocityOffsetMaxRadius` (its own spelling), `randomInitalVelocityOffsetMaxRadius` | a new particle's speed is moved sideways to a point of a disc |
| `xyForce`, `zForce` | the share of its speed a particle keeps each step, across and along the plume |
| `saturationMult`, `brightnessMult`, `alphaMult` | each particle's colour is the model's own with these multipliers |
| `decluster`, `emitOnUpdate` | the particles of one frame are spread along the way; they are emitted after Unity's step |
| `SmokeScreen` settings: `atmDensityExp`, `forceEmitOnUpdate`, `forceDecluster` | read from the running mod, else from its config. RealPlume sets the first to 0.5128, so every density curve reads that power of the density |

The multipliers are exact, not an approximation: SmokeScreen goes through hue, saturation and value, and the way back is linear in each. A plume that uses none of the per-particle settings costs what it did; the others touch each living particle once a frame.

Shrinking particles. SmokeScreen has no floor at size zero: the plume boundary of `Kerolox-Upper` at sea level (`linGrow` -5) shrinks past it and is drawn on, mirrored, as a faint dark tail past the flame (Swivel, Kodiak). Replays do the same.

Particle limit. SmokeScreen shows at most `maximumActiveParticles` particles (1,000 as shipped, 8,000 without a config) over all craft and thins every plume of more than 30 above that: a lone Mammoth at full power would show 1,910 and shows 860. Replays are thinned by the same rule (`GhostSmokeScreenThinning`), counted over the replays alone, so a replay never thins a real plume and a crowd of replays costs no more than a crowd of ships.

Known gaps. `physical` and `collide` (particles that fall and hit the ground) are not drawn; RealPlume sets them on three plumes of USI Sounding Rockets only. The disc of `initalVelocityOffsetMaxRadius` lies across the plume, where SmokeScreen lays it across the particle's whole speed, the ship's own included. A curve over `time` is read at 0. `singleEmitTimer`, `alpha`, `linAlphaDecay`, `logAlphaDecay` and size limits by camera angle or distance are not drawn; RealPlume uses none. A node that has one is named in the log line of its plume.

**Status:** xUnit-proven (`GhostSmokeScreenPlumeTests`). In-game cells `SmokeScreenPlumes` (3, FLIGHT: every curve of every plume against SmokeScreen's own classes, every engine lights its plumes, the drawn particles' colours and sizes) and lanes PP-86 (space) and PP-87 (air, by the sweep word `fx=plume-air`), both green 2026-12-29. The engines of other part packs with RealPlume configs use the same nodes and are not flown.

## Pasiphae Launch Systems and Avalanche (Ariane 6 style parts, booster flames and smoke)
Todo PASIPHAE-AVALANCHE, install `modded-avalanche`. Read 2026-12-28, flown green 2026-12-29 (PP-141). Read from Pasiphae 0.6.1 and Avalanche 1.0.7 (both by Adiri; configs, models and textures, no plugin), and from the public source of SmokeScreen 2.9.1.0 and Shabby 0.4.2. The release zips were not opened, only the repositories at their tags.

Pasiphae's 17 parts use stock modules, B9PartSwitch (mesh, texture and engine choices) and Waterfall, all replayed already. Its two boosters and its two separation motors take their flames from Avalanche. The upper stage engine takes its plume from Waterfall's own templates. The fairing halves carry a `ModuleEngines` that pushes them apart and has no effect, so there is none to replay.

Avalanche replaces the effects of solid boosters (KSP's own, Bluedog Design Bureau's, Knes's and others') by Waterfall flames and one SmokeScreen smoke, a `MODEL_MULTI_SHURIKEN_PERSIST` node named `SolidSmoke`. The node uses only settings RealPlume's section above lists as drawn, among them `alphaMult` 1.25; `collide = false` and angle and distance curves of 1 change nothing. The smoke has no particles in vacuum.

| Avalanche | On the replay |
| --- | --- |
| Flame, burnout glow of the boosters (throttle, air density, randomness and engine event controllers) | the Waterfall plume, as for any other config pack |
| Flame of the separation motors (`srb-sep-wf`): an ignition curve alone, 4 s on Pasiphae's, 8 s on KSP's Sepratron and launch escape system | the same curve, from the recorded ignition; when the stage's recording begins at the separation, from the ignition before it or from the separation (todo WATERFALL-CURVE-AT-SEPARATION) |
| Smoke, in air only | the SmokeScreen plume |
| The smoke's shader, loaded by Shabby | taken from the model, as the real part does |

Beside ReStock, Avalanche's configs for KSP's own boosters stand down. It cannot be installed beside another booster pack for Waterfall (its readme names RSMP). Avalanche raises SmokeScreen's particle limit to 20,000 over all craft, and replays follow that limit too ("RealPlume" above).

Avalanche 1.0.7 names its smoke model `Avalanche/Templates/SmokeScreen/Adiri_FX/shadowSmoke`, while its repository holds it one folder higher. If the zip does too, the real boosters have no smoke either, and replays rightly show none. The game then logs `Cannot find model Avalanche/...` (SmokeScreen) and `Engine FX model not found: 'Avalanche/...'` (Parsek).

**Status:** lane PP-141 green 2026-12-29 (`2026-12-29_0733`). One thing had to be built, the separation motors' flame (todo WATERFALL-CURVE-AT-SEPARATION).

## Procedural Parts, Procedural Fairings and B9 Procedural Wings - shapes built from saved numbers
Todo PROCEDURAL-PART-SUPPORT. Read 2026-12-23 from the mods' source: KSP-RO Procedural Parts 2.8.0, KSP-RO Procedural Fairings 6.8.1, B9-PWings-Modified 0.46.1 (not the older BrettRyland fork). Procedural Parts is CC-BY-SA: its code is called, never copied.

The part's mesh is built when the part starts, from fields saved on it, so the prefab a ghost is cloned from has the default shape. `ProceduralPartShape` (pure) names the modules that shape a part and makes the shape key of a snapshot part; `ProceduralPartCopy` (live) makes one hidden copy of the prefab per key (at most 200 kept), loads the saved fields with stock `PartModule.Load`, runs the mod's own builder by reflection and switches the copy off in the same call, so stock never starts it. The ghost builder then reads the copy in place of the prefab, and every pose cache is keyed by the copy's name.

| Module | What runs on the copy | Traps |
| --- | --- | --- |
| `ProceduralPart` with its `ProceduralShape*` | `InitializeObjects`, `InitializeShapes`, the shape's `UpdateShape` and `InitializeAttachmentNodes`, `UpdateTexture` | `InitializeShapes` drops a shape whose tech is not researched, so the saved shape's tech limits are cleared on the copy first |
| `ProceduralSRB` | its `OnLoad`: picks, sizes and tilts the bell and hides the others | the bell's size follows `thrust` and `attachedEndSize`; only in flight does the mod move the thrust transform to the bell's end, before the bell takes its size, so the copy repeats that move |
| `ProceduralHeatshield` | its `OnStart`, which builds the skirt | before the attach nodes move, as in game: the skirt ends at the config's bottom node |
| `ProceduralFairingBase`, `ProceduralFairingAdapter`, thrust plates | `UpdatePartProperties`: one uniform scale of the model | |
| `ProceduralFairingSide` | `rebuildMesh(false)` with the collider pool `OnStart` would make | the petal hinge is off by default, and the mod then sets the deploy limit to 0 in flight; with it on the petal stops at 50% |
| `WingProcedural` | `SetupMeshFilters`, `SetupMeshReferences`, `UpdateMaterials`, `UpdateGeometry(false)` | `isMirrored` is a plain field saved as `mirrorTexturing`; `OnStart` starts a coroutine that walks the vessel, so it is not run |

A part whose builder throws logs `ProceduralShape failed part='..'` once per shape and keeps the default shape. Fairing sides leave through stock `Part.decouple()`, so they are recorded as ordinary debris.

In a multiplayer game a shared flight carries every number and switch of these modules, and of their text only the names of a shape, a bell or a paint (`PublicGhostProjection.IsShape`); the same holds for Procedural Tiled Heatshield and Conformal Decals, but for the words of a text decal, which stay with their player, and for Decoupler Shroud; a rival's value that is no usable number is left out before the mod's code sees it (`RivalFlightLoader.DropBadShapes`).

The skins and paint of Textures Unlimited go on the same copy ("Textures Unlimited" below).

Known gaps. With Realism Overhaul's RealFuels the booster's bell is sized through that mod, which is not tested. Ferram Aerospace's own control surface module on the wings is not recorded.

## Procedural Tiled Heatshield - tiles laid on other parts
Todo TILED-HEAT-SHIELDS, version 2.0.0 (GameData folder `AblatorDecals`, MIT), read 2026-12-28 from its source; the released DLL is the one in the repository. It needs ModuleManager alone.

Its one part, `ablativeDecal`, is a point on a hull. When the part starts, `ModuleAblativeDecal` hides the placeholder box, reads the meshes of the part it is glued to and of the parts round it, works out the tiles on a worker thread and hangs them on the pieces they lie on, flaps and doors on their own transforms. A ghost has no such module, so it showed no tiles.

**How a replay gets them.** The mod lays them itself, on copies nobody sees.
- `GhostTilePlan` (pure) reads the saved ship: its shields, the hull below each and what is at most two joints from it, which is what the mod looks at. `GhostTiledShip` notes how the ghost shows each of those parts (poses, hidden pieces, swapped and scaled meshes) before playback moves anything.
- `GhostTileShop` makes copies of those parts, a few milliseconds a frame, joins them as saved and calls the mod's own steps through `GhostTileMod` (reflection). Every choice the player made is a saved field of the shield, so old recordings have tiles too and nothing new is recorded.
- The finished tiles go on the ghost's own pieces under the mod's object name `AblativeDecalTiles`, so they turn with flaps, open with doors and leave with a part that comes off. All ghosts of the same saved ship share one set, its meshes and its materials.

**What the mod may see.** The copies hang below an object that is active for the length of one call, so their `Start` never runs and they are drawn in no frame. They are in no vessel of the game: `part.vessel` is a `Vessel` component on an object that is never active. The mod's `OnStart` is not called, because it subscribes to game events; `GhostTileMod.Start` does the part of it that makes pictures. Of the mod's static state only `seats` (which hull a glued part sits on) takes our copies, and `ForgetSeats` takes them out again.

**Cost and caps.** One ship at a time, 4 ms of copying a frame, two of the mod's builds at once; until the tiles are there the ghost shows its bare hull. At most 200 hull copies at rest, and 12 sets or two million vertices that no ghost uses; all of it is let go when a scene has loaded. A build stops when no ghost waits for it any more. The mod's own steps run whole, one shield a frame. Measured 2026-12-29 on a ship with three shields (1223 tiles, 38000 vertices): 130 ms of main thread for the first build in a session, the worst frame 38 ms, about 55 ms and 9 ms for later ones, ready within 0.6 s; five ghosts cost less than 0.1 ms a frame, also while they glow.

**Glow and soot.** A recording holds no tile temperatures. They follow the ghost's reentry heat (`GhostTilePlan.TargetKelvin`), the colours and the soot come from the mod's own ramp and curves, and both are on the ghost alone: a property block for each submesh, and a copy of the mesh for the glow, whose strength is in the vertex colours. All ghosts together recolour at most 60000 vertices a frame. A ghost handed over at a chain seam keeps its tiles with their glow and soot; a new loop starts clean.

**Traps.** `AblativeDecalTilesMarker` deletes a cloned tile object on its first frame, so it is taken off a finished set. The mesh's last submesh is the glow and is drawn only while the renderer has a material for it. A younger shield leaves the area of an older one (lower `persistentId`) free, so the copies keep the saved ids and the older one is laid first. `Part.OnDestroy` raises `onPartDestroyed`, which is why hull copies are kept and used again within a scene.

Known limits. Tiles come a moment after the ship. Tiles the mod sheds in flight stay on for the rest of that recording; the loss is saved on the shield (`battleLoss`), so the next recording starts without them. The glow follows the replay's plasma, not the measured heat of each tile. At the Space Center the seams at a neighbour part can differ, because the mod reads no neighbours outside flight and the editor; for the same reason two shields with a limited area on one hull can overlap there (with a whole-part shield among them Parsek leaves the younger one empty, as the mod does in flight). Where a part variant moves a joint, the tiles can end at the joint of the default variant.

**Status:** xUnit-proven for what is pure (`GhostTilePlanTests`). In-game cells `TiledShields` (4 in FLIGHT, 1 at SPACECENTER, each skips without the mod); lanes PP-139 on `modded-procedural`, without Textures Unlimited, and PP-140 on `modded-usi`, with it, both green 2026-12-29 (`2026-12-29_0852`, `2026-12-29_0855`): the same 8 pieces with 1223 tiles on the ghost as on the real ship, the same picture from three sides. The glow and the soot are checked by their numbers, not against a picture of a real reentry.

## Decoupler Shroud - shrouds on any decoupler, and a decoupler of any diameter
Todo DECOUPLER-SHROUD-SUPPORT. Read 2026-12-28 from the source of linuxgurugamer's 0.9.2 (MIT); the DLL of the release decompiles to the same code as that source. It needs ModuleManager and SpaceTuxLibrary.

ModuleManager puts `ModuleDecouplerShroud` on every part with a `ModuleDecouple`, switched off, except heat shields, engine plates and cargo shrouds; the module takes itself off a part with no `top` or `InnerNode` node. The mod's own part carries `ModuleDecouplerScaler` too. Both build on part start from saved fields, so they go through the hidden copy of the section above (`ProceduralPartShape`, `ProceduralPartCopy`), with these differences:
- **A second step, not a kind of its own only.** A decoupler of Procedural Parts carries the shroud module as well, so the copy is shaped first and the shroud attached after it. A part whose only shaping module is the shroud has kind `DecouplerShroud`. The built line says `shroud=yes`.
- **No copy without need.** The key is null for a decoupler with no shroud to show and no size of its own, so a ship full of bare decouplers costs nothing.
- **What runs on the copy.** `getTextureNames`, `generateShroud` and `changeMaterial`. Not `createNewShroudGO`: in flight it renders a drag cube. The shells are built from the meshes and materials those three leave, under an object named `DecouplerShroud`, the mod's own name in English, so that the parity sweep pairs them with the real ones. The module's material list is then cleared, because its `OnDestroy` would destroy materials the ghosts share.
- **Whether it still stands** (`ShowsShroud`): switched on, not `jettisoned`, not `invisibleShroud`. In the frame of a staging the snapshot can hold a fired decoupler whose shroud the mod has not thrown yet, so with two or more shells a fired decoupler with an empty top node shows none. A shroud in "Stay" mode (one shell) never leaves its decoupler.
- **Throwing it.** The mod throws the shells when the part above changes after a decouple, or with its Jettison button; both set `jettisoned`. The table row has no `presentField`: with one, a bare decoupler would record a throw.
- **In a multiplayer game** the shroud and the decoupler's size are shared like a procedural part's shape. The mod builds as many shells, sides and rings of points as the file says (`segments`, `nSides`, `outerEdgeLoops`, `topEdgeLoops`; stock loads the last two as well, though the mod never saves them): ten million would stop the game, and with no shell the shroud cannot be built. So a rival's count that is not 1 to 100 is left out, and the part's own number stands (`RacePayloadLimits.HoldsBadShapeNumber`).
- **Parsek's other rules leave the shells alone**: the switched-off renderer filter, the texture rules of part variants (stock lists the part's materials before the shroud exists), and the splash box, which is the decoupler's.

Known gaps. Loose shells vanish at the throw; the real ones drift off for a while. They are physics objects without a vessel, so nothing records their path, and stock engine shrouds and fairing panels vanish on replays the same way. A decoupler that carries a stock `ModuleJettison` as well keeps that one's events, so its Decoupler Shroud stays until the decoupler leaves. A flight recorded before this support holds no throw event: a shroud thrown with the button, or by a decoupler that stays on the recorded ship, stays drawn there. On Procedural Parts' decoupler the live shroud can float: a save does not hold node positions (`AttachNodeSnapshot`, decompiled), so after a load in flight the shroud module's `Start` reads the top node of the part config, 0.5 m up, before Procedural Parts moves it in `OnStartFinished`; the default decoupler, 0.2 m high, then shows a 0.4 m gap. In the editor and at launch, where the craft file holds the node, it sits on the decoupler, and the replay always draws it so. A shroud on a decoupler resized with TweakScale is placed as TweakScale Rescaled's source places it; not flown.

**Status:** xUnit-proven (`ProceduralPartShapeTests`, `ModPartModuleTests` over both recorders). On `modded-procedural`: in-game cells `DecouplerShroud` (3, FLIGHT) and the picture sweep over the stock, ReStock+ and mod decouplers green in PP-93 (`2026-12-28_1754`, 54 of 54 pictures match); PP-94 (`2026-12-28_1757`) shows a staging and its replay.

## SCANsat - scanners that unfold and maps that follow the timeline
Todos SCANSAT-SCANNERS-AND-MAPS and MOD-PROGRESS-RETURNS-ON-ITS-DATE, version 22.3, read 2026-12-22 from the decompiled DLL, the part configs and the models. It needs ModuleManager and KSPTextureLoader 1.0.36 or newer; with an older one KSP does not load SCANsat at all. CKAN lists its licence as restricted and some models are all rights reserved: nothing of it is committed here.

**Scanners.** Sixteen parts carry the module `SCANsat` with a clip (13 play one named `Deploy`, three older ones their own). The row in `ModPartModuleTable` is `startMarked` and `clipSpeedIsState`: the state is the direction the clip was last sent, falling back to `scanning` before anything played. `scanning` alone is wrong, because SCANsat clears it when the power runs out, leaves the dish out and tries again 30 physics frames later. A module without a clip is skipped. The resource scanners (`ModuleSCANresourceScanner`) do not move.

**Maps.** SCANsat keeps, per body, a 360 x 180 grid with one bit per scanner type (1 to 256); scanning only sets bits, its reset button clears them. `ScanSatProgressAdapter` reads the grids by reflection and files the new cells of one type on one body as one `ModProgress` row, packed.
- A row waits until a type gained 4 % of a body, so an active scan does not write a row per poll. A save, a scene change and a rewind file what is left at once.
- Writing is add-only and marks the map for a redraw. A row can arrive one poll late, never early.
- A reset with SCANsat's own button is filed too, dated: the map stays empty after it, and a rewind to before the reset shows the map again until the clock reaches it.
- Maps a save already holds when Parsek first reads them are filed at that moment.
- Rows are never joined together. A full map of one type on one body is at most 25 rows.
- Discarding a flight at the merge question keeps its map, because the world is kept too; an undone Re-Fly that loads its rewind point loses it.
- A row belongs to no flight: a satellite scans while the player is elsewhere, and SCANsat does not say which vessel found a cell. A Re-Fly of the scanner's launch therefore keeps the map.

**A satellite Parsek spawns.** SCANsat learns of a scanner when its vessel loads. A recorded satellite that spawns at the end of its recording away from the player never does, so Parsek registers its running scanners (`RegisterRunningScanners`), and it goes on mapping. A replaying ghost never scans.

**Looks.** 27 stowed cases photographed 2026-12-23 (`2026-12-23_0116`): shapes are exact on all; the altimetry sensor (`SCANsat.Scanner`) shades its small folded arm slightly differently on the replay, as does the bottom of `SCANsat.Scanner2`. No action (owner ruling 2026-11-30: similar is enough).

If a new SCANsat version renames what Parsek reads, Parsek says so once in the log and leaves the maps alone.

**Status:** xUnit-proven (`ScanSatTests`, `ModProgressTests`). In-game cells `ScanSatParts` (3, FLIGHT) and `ScanSatMaps` (1), each skips without the mod; lanes PP-46 and SCN-1 on the `modded-parts` install (green 2026-12-23: `2026-12-23_0134`, `2026-12-23_0138`).

## Kerbal Attachment System (KAS) - pipes, winches and docking
Todo KAS-LINK-READS-AS-DOCK, version 1.12, read 2026-12-23 from its source. A link never needed a fix.

| What the player does | What KSP sees | What Parsek records |
| --- | --- | --- |
| Links a pipe, winch or hose between two ships ("attached") | a physics joint: no `Part.Couple`, no event, still two ships | nothing |
| Sets a link to "docked" (or docks a winch connector) | stock `Part.Couple`: one ship. KAS lets the higher vessel type own it, then the heavier | a dock of kind `Unknown` |
| Shoots a harpoon into an asteroid, or a grappling hook onto a ship | stock `Part.Couple` of the hook head (`KASModuleDart.WaitAndCouple`) | a dock of kind `Unknown`; read from the code, not flown |
| Sets a docked link back, or breaks it | stock `Part.Undock`: two ships | an undock, each ship in its own recording |
| Undocks one of two docked links | stock `Part.Undock`: two ships. KAS hands the coupling to the other link only on `onPartDeCoupleNewVesselComplete`, which stock fires from `Part.decouple` alone | an undock, as with one link |
| Loses one of two docked links (it breaks off) | stock `Part.decouple`, and at the end of the same frame KAS couples the ships again through the other link | a break and a dock at the same moment: one ship, still recorded |

Three link sources never dock (`allowCoupling = false`): `KAS.TB60`, `KAS.PCB1` and `KAS.CH1`.

Supply routes. A route needs a docking port or a claw, so a stop joined by a docked KAS pipe is refused (`ConnectionProducerClassifier`, kind `Unknown`). Resources pumped through an attached hose are no delivery.

Known gaps. A connector that hangs loose from its winch or lies on the ground is not drawn on replays (it has no part at its end), nor is the small ball at the ends of a hose; when the pipe or winch is on a real ship nobody recorded, its parked pipe or connector stays visible beside the drawn one. The CH-1 cable hook's model plays its own clip (`Lock`) when it appears and no module drives it, so the real hook ends with its hasp 1.6 cm further in than the replay's (todo KAS-CH1-HASP-POSE).

**Status:** in-game cells `KasLinks` (4, FLIGHT, each skips without the mod) on the `modded-parts` install, lane PP-47; the parts beside their ghosts, lane PP-48 (both green 2026-12-23). Its links on replays: built 2026-12-28, in-game cells `GhostKasLinks` (4), lane PP-118 (green 2026-12-28).

**On replays** (`docs/parsek-flight-recorder-design.md` 4.17). `KasRead` reads each link its mod draws, from the source module's `isLinked`, `linkTarget` and `linkRenderer.isStarted`; `KasLinkVisual` draws it from the prefab of the source part. A telescopic pipe is a copy of the `srcPartJoint` tree in the part's model, posed like `KASRendererTelescopicPipe.UpdateLinkLengthAndOrientation`; a cable or hose is a straight tube with a copy of the connector, posed like `KASRendererPipe` (KAS keeps those straight too, slack or not). `KASRendererBezierPipe` is in no part of KAS 1.12 and would be drawn straight.

## Flexible Docking - docking tubes that bend to the other port
Todo FLEXIBLE-DOCKING-TUBE, version 8.0.1.1 (DMagic, now linuxgurugamer, MIT, needs ModuleManager), read in full 2026-12-28 from its source. Three parts (0.625, 1.25 and 2.5 m) with one module, `FlexoTube`, a subclass of stock's `ModuleDockingNode`. Stock's docking events and Parsek's dock recording see it as a docking port.

| What the tube does | What the module does | Recorded as |
| --- | --- | --- |
| Goes out and in | plays the clip `Extend`; `IsDeployed` flips at the press on the way out, and on the way in when the clip starts | the deploy events, at the start of the clip |
| Turns its head to a port in reach | every drawn frame moves four clips (`TranslateXAxis` / `YAxis`, `RotateXAxis` / `YAxis`) at most 2 frames of 401 towards the port, both of a pair at equal weight | `ModulePoseSet` per clip, in frames from the middle: one each 10 frames, and where it comes to stand |
| Holds the port while docked | keeps the four frames | nothing new |
| Undocked, goes back to the middle | 1 frame per drawn frame | the same events |
| Told to go in while it reaches for a port | 2 frames per drawn frame to the middle, then the clip backwards | the same events, then the deploy event |

- **Where a ship starts or ends docked.** The module saves the four targets and goes back to them only when its saved docking state begins with `Docked`; else it starts in the middle. The start snapshot is read the same way. A ship put back at the end of its recording keeps its docking state, targets and partner (`VesselNameSpawn.RemapDockRecordUids`), so its tube stands bent as it was.
- **Two clips on the same bones.** The deploy clip moves what the four clips move, so the ghost writes them only while the tube stands fully out, half of each clip of a pair (`ModPoseKind.ClipPair`). The bones of the hose are in the four clips alone, so the ghost puts those back once when the tube stops standing out, on Retract and at the start of a loop's next cycle.
- **Not a player's action.** The head moves by itself, so a flight continued only to look at a docked ship is still dropped as unchanged.
- **Supply routes.** A stop through a tube is a dock at a docking port, and the docked ship's own parts are found behind it.
- **Stock's port rotation** is off on these parts.
- **Speeds.** The module moves by drawn frames, so the real tube is faster at 100 frames a second than at 50. The ghost runs at the speed of 60, or as fast as the recorded events follow each other when that is faster.

**Status:** xUnit (`FlexoTubeTests`). In-game cells `FlexoTube` (2, FLIGHT, each skips without the mod) pass in lane PP-126 on `modded-parts` (run `2026-12-28_2123`), which also photographs the parts beside their ghosts. In the picture comparison, report only, all meshes pair and `dmFlexoTubeJr` passes, `dmFlexoTubeSr` warns (`event:color-blob-px:side-b=249`) and `dmFlexoTube` fails (`start:color-blob-px:side-a=377`). On `dmFlexoTube` the length, folds and end rings look the same and the shade differs slightly; the cause was not traced.

## G3 Magnet Boots - kerbals who stand and walk on a ship's hull
G3 Magnet Boots 0.8.2 (misterblusky9, CC BY-NC-ND 4.0, on CKAN, needs Module Manager and Harmony), read 2027-01-01 from its public source and from the released DLL. Safe to install, no serious clash. The licence allows no changed copies, so nothing of it is in Parsek.

With the boots in his inventory (17 l) a kerbal holds on to a hull in space: he stands, walks, plays golf, builds and jumps off. The landing gear key switches them.

| What happens in the game | What KSP and Parsek see |
| --- | --- |
| He stands, walks or jumps on a hull | three more states of `KerbalEVA` (`Idle (On Hull)`, `Walk (On Hull)`, `Jumping (On Hull)`) with stock's own clips. Recorded as what he does (`EvaMotionRules`, recorder design 4.16) |
| The boots hold | while he stands, a Unity joint between him and the part; else forces. No `Part.Couple`, no dock event, still two vessels. His place is recorded against the ship, turning or not |
| Golf and welding | stock's own states, entered from the hull. Recorded as on the ground |
| A flag on the hull (option, off by default, "WIP" in the mod's own words) | the flag stays a vessel of its own, tied to the hull by a Unity joint, and goes round with the ship. It has no spot on the ground, so no flag event (`ParsekFlightSurfaceCapture.HasNoFixedPlace`) and no flag on the replay |
| The switch | the Gear action group of the kerbal. Parsek records no action groups, so nothing replays it |

- **Code in the mod that 0.8.2 never reaches: the flag as a part of the ship.** Its `flagPlant_OnLeave` prefix would call `flag.part.Couple(hullPart)`, but only while `_flagStartedFromHull` is set. Its own hook on `On_flagPlantComplete` clears that, and stock's `KerbalFSM.RunEvent` runs the event's hook before the state's `OnLeave` (both decompiled). A later release may mend it, so Parsek is ready: such a coupling is no dock and no flag event (`ConnectionProducerClassifier.IsFlagSetOnShip`, `FlagIsPartOfShip`).
- **Taking down a flag that is part of a ship is refused (owner, 2027-01-01).** Stock's `FlagSite.PickUp` ends in `vessel.Die()` (decompiled), which would then be the whole ship. `TakeDown` and a failed planting call `PickUp` too; knocking the flag over only shows the `Pick Up` button. `FlagPickUpCapturePatch` refuses `PickUp` when the flag's vessel has more than one part, with one message. With 0.8.2 a flag on a hull is taken down alone, as on the ground.
- **She leaves the hull while she plants a flag, in the mod and stock, not in Parsek.** Stock zeroes a planting kerbal's velocity on every physics step (`st_flagPlant`, `ZeroRBVelocity`, decompiled), which is right on the ground. The mod adds its hull hold (`flag_hull_OnFixedUpdate`) but leaves that running, and the hold wins back only a little on each step (4 m/s2 towards the hull). In orbit she and the ship part: 24 m/s at the end in EVA-33. Golf has the same hold without stock's zeroing, and she stays. The replay shows the drift as it was flown.
- **Replayed ships are left alone.** The boots look for a real `Part` under his feet, and a ghost has none.
- **Status:** xUnit (`EvaMotionRecordingTests`, `CoupleEventRecordedVesselTests`); `SurfaceCaptureUnitTests`; lane EVA-33 on `modded-parts`, PASS in `2027-01-01_2243` and, with pictures live and replayed from the same place, in `2027-01-02_0029`.

## CommNet Antennas Extension - six antennas, and the signal of a replayed ship
Todo COMMNET-ANTENNAS-EXTENSION, version 2.1.9 (yalov, GPL-3.0, configs and models only), read in full 2027-01-01. It needs RemoteTech Redev Antennas (0.1.1, GPL-3.0, parts only, folder `RemoteTechRedev`) and ModuleManager, and cannot be installed with RemoteTech. It renames and retunes five of that mod's parts, removes the sixth (`RTLongAntenna2`) and adds one of its own.

| Part | Kind | Power | Folds | Clip |
| --- | --- | --- | --- | --- |
| `caeDeployableAntenna` (HG-32) | relay | 32M | yes | `LongAntennaDeploy` |
| `RTLongAntenna3` (EXP-VR-2T) | direct | 5M | yes | `EXTantenna` |
| `RTShortDish2` (RA-7) | relay | 7G | no | |
| `RTLongDish2` (RA-25) | relay | 25G | no | |
| `RTGigaDish1` ("Tigger") | direct | 500G | yes | `Default Take` |
| `RTGigaDish2` (RelayTech One) | relay | 500G | no | |

- **Stock modules throughout.** The dishes fold on stock's `ModuleDeployableAntenna` and the signal is stock's `ModuleDataTransmitter`, both recorded and replayed like stock antennas.
- **No code of ours is needed.** One dish looked as if it did. The model of `RTGigaDish1` is built unfolded (up to 0.93 m and 158 degrees from the folded end of its clip), and stock's `ModuleDeployablePart.startFSM` stops a RETRACTED part's clip in the step that enables it, as the light does to the doors of Ven's docking ports. But the real dish stands folded from the start (PP-187 `2027-01-01_2131`, flown with a rule that showed the replay open: the real part a closed drum, the replay a whole dish). The rule is taken back: a folded deployable shows the folded end of its clip, whatever its model's own pose.
- **With Near Future Exploration** the five RemoteTech parts transmit through `ModuleDataTransmitterFeedeable` (so do that mod's own antennas and five stock ones). It hides stock's `CommPowerUnloaded` with one that answers `savedAntennaPower` from the saved part. The class names `ICommAntenna` again, so a call through the interface, which is how `GhostCommNetDerivation.DeriveSpec` asks, reaches the mod's answer. A dish fed by an extended reflector therefore relays with its raised power.
- **Known gaps.** The power is the one saved when the recording starts: a reflector unfolded later in the flight does not raise it. The tip lights of the HG-32 blink while it sends (`LongAntennaTransmitPulse`, a `ProgressFxModules` clip); a part that folds on `ModuleDeployablePart` has no other clip recorded, so they stay dark on the replay.
- **CommNet Antennas Consumptor** (3.5.8, by the same author, a plugin) is another mod and not supported. Its `ModuleAntennaToggler` gives every antenna that does not fold an on / off button, by standing in as the module the transmitter waits for (`DeployFxModules`), and `ModuleGeneratorAntenna` drains charge while the antenna can send. Parsek reads the state at the start of a recording right (stock saves `canComm`), but not a press of the button during it. To support it: record a change of `AntennaEnabled` as the deploy event of that module's index (a row of `ModPartModuleTable` with no clip), which `GhostCommNetMath.DeployGatedCanCommAt` already follows.

**Status:** install `modded-parts` (pins `commnetantennasextension` and `remotetechredevantennas`). Lane PP-187 photographs the six antennas beside their ghosts, as built, out and in motion, and runs the in-game cell `ModAntennas` (skips without the mod): each real antenna's relay and transmit power from stock's own `CommNetVessel`, the replay's and the config's are one number, folded and out, and the dish of a recording stands, folds out and folds in to where the real one does (place, turn and size). It compares Near Future Exploration's three relay dishes too. Green 2027-01-01 (`2027-01-01_2218`): 12 of 12 pictures match, every signal equal.

## KSP Tethers - EVA lines and cables between ships
KSP Tethers 1.1.0 (CritZitGaming, MIT, on CKAN, needs Module Manager), read 2026-12-28 from its public source. Safe to install, no serious clash. Its lines and cables are recorded and drawn on replays (`docs/parsek-flight-recorder-design.md` 4.17, todo KSP-TETHERS-NOT-ON-REPLAYS).

A kerbal gets a reel on the backpack. It clips to a part or another kerbal with Y (once to aim and click, twice for the nearest part), and his end can be clipped to a second ship, which leaves a cable between two parts. A cable can also be strung in the editor.

| What happens in the game | What KSP and Parsek see |
| --- | --- |
| A line or cable holds | a joint between the two bodies (a force with Principia), only when it is taut. No `Part.Couple`, no dock event, still two ships. The pull is in the recorded paths, so both ends move right on a replay |
| Its look | a rope worked out frame by frame and drawn as a tube. Nothing of it is in a part's model, so Parsek records its ends and length and draws a curve of its own between the ghosts, with the mod's materials; the mod's rope needs colliders and every frame before it |
| Its save data | a kerbal's line in his own part module (`ModuleKerbalTether`: the other part by `persistentId` and `flightID`, the clip point, the length); cables in the mod's scenario module (`TetherScenario`, one `CABLE` node each) |
| Time warp, a ship on rails | the joint is taken off and put back afterwards, starting at the distance the ends then have |

- **Replayed ships are left alone.** The mod clips to real `Part`s only. A ghost has no part and no collider, so it cannot be clipped to, pulled or draped over. The auto clip (below) listens to stock's `onCrewOnEva`, which a replay never fires.
- **Its automatic clip does nothing in KSP 1.12.5.** The mod means to clip a line by itself to a kerbal who leaves a hatch in space (on by default). `TetherFlightAddon.Start` adds a static method to `GameEvents.onCrewOnEva`, and stock's `EventData<T>.EvtDelegate` constructor reads `evt.Target.GetType()` (decompiled), which is null for a static method: a `NullReferenceException` in the log at every flight scene, and no line. Seen in the game 2026-12-28 (run `2026-12-28_1825`), not a Parsek fault. The player clips by hand.
- **Rewind and Re-Fly.** The cables are those of the save it goes back to. The mod drops a cable between ships within 5 seconds, without a message, once the part at one end exists nowhere (a ship Parsek took out of that save). A kerbal's line lets go after 20 seconds, with a message.
- **A kerbal Parsek puts back hangs on the line again** (`KspTethersSpawn`): the line is clipped to the part with the recorded `flightID`, or to the one that part became when its ship was put back too (`SpawnIdentityMap`), and with neither in the world it is let go (`tethered = False`), so it never takes a new launch of the same craft. If the kerbal is put back before that ship, the line is let go.
- **A cable between ships does not come back** with a ship Parsek puts back at the end of its recording. The parts get new ids (`VesselSpawner.RegenerateVesselIdentity`; a ship carried over a rewind, or a real ship a recording had taken over (`VesselGhoster`), keeps its ids). A cable between ships is in the mod's own save node, not with the ship. A cable strung in the editor is not strung again either (`cableMade` is saved as true).
- **Rare fault of the mod, the wrong ship.** The mod knows a part by its `persistentId`, which a new launch of the same craft can carry again. A cable, or a line the player's own save brings back, that is still looking for its old part then takes the new ship's. It comes free by itself when the two are much further apart than its length.
- **The Y key.** Both mods use Y by default. On EVA the press is the mod's and the Parsek windows stay as they are (`ModSharedKeys`); the toolbar button still opens them. Either key can be changed (stock Input settings, or the mod's Keys tab). FreeIva's Y (out of and into a seat) is kept the same way in the cabin view.
- **Supplies.** The line tops up the suit's electric charge and life support and takes waste back; a cable between ships shares supplies only when switched on. Money and the timeline are not touched. As with a KAS hose, what flows through a cable is no supply route delivery.
- **Safety.** The source has no network access, starts no program and writes one file, its own settings in `GameData/KSPTethers/PluginData`. The release zip has the SHA-256 CKAN lists, and its DLL is the one in the repository. That DLL was not compared with a build of the source; its texts and names match the source.

**Status:** built 2026-12-28, the line of a kerbal put back 2026-12-29 (`KspTethersSpawnTests`; lane PP-172, green 2026-12-29). Install `modded-parts`, in-game category `GhostCables`, lane PP-117 (green 2026-12-28). Gaps: the replayed rope goes through a hull the real one lay over, a released line does not reel in, none is drawn in the Space Center view, and a cable between ships does not come back with a ship Parsek puts back.

## Station Science - labs and long experiments
Version 2.6.2.1 (CKAN MOARStationScience, linuxgurugamer/StationScience, GPL-3; needs ModuleManager and SpaceTuxLibrary). Parts and results read 2026-12-23; the whole source, the contracts, visits and routes read 2026-12-28. The GitHub download carries the source's files, and its DLL decompiles to the same code as a build of the source. No network access, no file writes, no Harmony patches. SpaceTuxLibrary was not read.

- What it does. The Research Lab makes Eurekas, the Cyclotron Kuarqs and the Zoology Bay Bioproducts (from Kibbal). They fill an experiment pod over hours or days; a full pod gives its result.
- Looks. No part has a deploy animation. The labs' lights are stock `ModuleAnimateGeneric`, so they replay already. With SystemHeat installed the mod's own patch replaces the module that switches them on three labs (Research Lab, Cyclotron, Zoology Bay) and they stay dark in the game too.
- Progress. How full a pod is and when it was finished are saved with the ship (resources, `StationExperiment.launched` / `completed`, the converter's `lastUpdateTime`). A rewind takes them back with the ship, a station put back at a recording's end gets them from its snapshot, and stock catches the labs up when the ship loads. A Parsek time jump counts like time warp for a station that was there before it, and not for one put back in it (`ConverterJumpPolicy`). Replays run no part modules, so they make and pay nothing.
- Science. A finished experiment is a stock `ScienceData` with its own subjects and is recovered or sent the stock way, so the timeline has it (`ScienceIncrementCaptureTests.StationScienceResults_CreditWhatStockAdded`). The mod adds no science behind stock's back.
- Contracts. "Do this experiment in orbit of X and bring the pod home" (`StnSciContract`) is paid by stock's contract system, so the timeline has it. The first one per experiment and planet pays 30 times the funds. After a rewind the mod does not offer that first one again before the date the timeline accepts it (`ContractGoalKey.StationExperimentType`; todo STATION-SCIENCE-FIRST-TIME-CONTRACT-TWICE); every later one, at normal pay, is offered as the mod likes. A contract accepted before this version carries no key, so there the old gap stays.
- Experience. The labs' experience (`StnSciScenario.xp`, half of each finished contract's value) decides how hard and well paid the next offers are. A rewind takes it back, and a contract the timeline completes again does not add it (Parsek files it without `OnCompleted`), so offers stay smaller for a while. Accepted limit ("Any mod with its own saved state").
- Visits. A lab switches its own lights when it starts or stops working and each time its ship loads. Parsek records that as a part unfolding, which the replay shows, but counts it as lights: it keeps no idle visit and claims no station (`LightOnlyClips` reads the clip from the model; the four clips change only the glow color; todo ANIMATED-LIGHT-COUNTS-AS-AN-ACTION).
- Supply routes. Kibbal is ordinary cargo. Eurekas, Kuarqs and Bioproducts cannot be pumped (transfer NONE), and pods cannot be stored as cargo, so a route brings no pods and no results; the player flies those. A run that also takes a pod with Bioproducts or half its Eurekas away from the station makes no route (`FlowDoesNotClose`: the ship leaves with something it neither launched nor loaded). Fly the Kibbal run without a pod.
- The mod's own faults, by reading: the lights switch by themselves only with the game in English, and its fix that lets stock station contracts accept its labs is probably gone after the loading screen (`StnSciContractsUpdater`).

**Status:** xUnit-proven; the parts beside their ghosts, lanes PP-47 (the Spectrometron's lights) and PP-48 (both green 2026-12-23). Contracts and visits: unit tests (`StationScienceTests`); the visit flown, lane PP-108 (green 2026-12-28). Routes read, not flown.

## Impact! - crash science, a gun and spectrometers
Todo IMPACT-GUN-SHOTS. Version 1.9.2 (linuxgurugamer/kerbal-impact), read 2026-12-28 from its source. It needs ModuleManager only.

**The gun.** `KineticImpactorExperiment` loads a projectile part, calls `AddComponent<Vessel>()` and `Vessel.Initialize()` on it, clears its parent, pushes it off and moves the focus to it once the part has started. Stock fires `onVesselCreate` from `Initialize` and nothing else: no `onPartUndock`, `onVesselsUndocking`, `onPartDeCouple` or `onPartJointBreak`.
- The projectile is told by its module `KineticImpactor`. During `onVesselCreate` its part still has the ship's root part as parent, which names the ship that fired it.
- `ParsekFlightSplitBrancher` notes the shot there and records it from the flight update, or at once when the focus or the recording is about to change. It becomes a branch of the gun ship's recording, cause DECOUPLE, as a controlled child: through the live recorder, through the separation window of a background ship, or by starting the recording of a ship that is only watched. The first shot takes the focus, so the later ones of a series mostly come from a background ship.
- A shot is no Re-Fly slot. It carries a command module, but nothing that steers it.
- The mod does not save how many shots are left, so the gun is full again after each scene load. That is the mod's own behaviour.

**The spectrometers.** The large one plays the clip `animationName` when the player deploys it (`Spectrometer`, flag `deployed`, a row in `ModPartModuleTable`). The two small ones name no clip.

**Crash science.** A hard crash on a body without air writes its result into every landed ship with a seismometer and every orbiting ship with a spectrometer in view, unloaded ships too. The mod listens to stock's `onCrash` / `onCollision`, which a replay never fires, so replays make no results.

Known gap. A result not yet sent or recovered, on a ship that belongs to an earlier mission, is lost by a rewind to before the crash; the contract's crash step goes back too. Science already sent stays.

**Status:** xUnit-proven (`GunShotRecordingTests`, `PartPackModuleTests`). In-game cells `ImpactParts` (2, FLIGHT, each skips without the mod), lanes PP-91 (`2026-12-28_1730`) and PP-92 (`2026-12-28_1754`) on the `modded-parts` install, both green: every part and the unfolded spectrometer look right beside their ghosts, and both shots got a recording of their own.

## Orbit decay and station keeping mods
Read 2026-12-28 from their sources and against decompiled stock 1.12.5: Space Weather and Atmospheric Orbital Decay 3.1.0 (Aebestach), Orbital Keeper 2.3.3 (Aebestach), Orbital Decay - Next 1.0.0 (superheavybooster) and Station Keeping 0.2.3.2 (linuxgurugamer). The 3.1.0 release of the first matches its source at the tag (all 155 methods; no network access, no Harmony patch; writes only its own `Settings.cfg`; loads Kerbalism's files when that is installed). The other three downloads are not compared.

What each did to a replay's marker on the map, which is a real unloaded vessel to every mod:

- **Space Weather and Atmospheric Orbital Decay.** Lowered it (every frame in flight, the Tracking Station and the Space Center, below 10 atmosphere depths) and, once it was in the air, counted down 60 s and removed it with `Vessel.Die()`. A marker weighs almost nothing, so it fell fast. A changed orbit stayed wrong until the replay's next recorded orbit, because Parsek writes a marker's orbit only when its own recorded one changes.
- **Orbital Decay - Next.** Lowered it in flight, below 3,000 km.
- **Orbital Keeper.** Listed it among your ships and saved settings for it. It never moved it: a marker has no engine.
- **Station Keeping.** Nothing. It acts on a click in the Tracking Station, and a marker has no engine or RCS to pay with.

What Parsek does (todo ORBIT-DECAY-MODS-MOVE-REPLAYS):

- `OrbitModFence.Gates` (`Patches/GhostOrbitModFencePatch.cs`): each of the first three mods asks one method of its own whether a vessel counts. For a replay's marker and the far watch camera Parsek answers no. Another mod of the kind is one row there. A method that is gone is named in the log.
- `GhostVesselDiePatch`: `Vessel.Die()` on a marker or on the camera is refused unless Parsek itself removes it (`BeginGhostTeardown`), whichever mod asks. One log line per mod. A scene change or a load does not call `Die()`, so markers go with their scene as before.

Your real ships sink and burn up as the mods intend:

- **Station of a route or a loop.** The rule of `route-and-loop-rules.md`, "When a station counts as moved": more than about 500 m lower in low orbit holds the route until the station is back, and a loop goes on with a ghost of the station. Keep a route's station up. Orbital Keeper's default tolerance of 5% lets it sink much further than 500 m, so set a tighter one.
- **Rewind.** The orbit is the one in the save of that time, and the mod lowers it again from there. The mods keep no progress of their own that a rewind misses.
- **Recording.** A recorded ship is recorded on the orbit the mod gives it, whether you fly it (`FlightRecorder.MovedOrbit.cs`, since 2026-12-29) or not (`BackgroundRecorder.MovedOrbit.cs`): the recording takes the new orbit as soon as it puts the ship 100 m from the old one.
- **A ship put back** at the end of its recording gets its recorded orbit; nothing acts on it before that. One that then burns up at the Space Center or in the Tracking Station stays lost, also after a rewind.

**Do not install Orbital Decay - Next.** By reading, its own faults, with or without Parsek: it is about 50 times stronger in time warp (one step per second of game time, sized by the warped physics step), it adds a world velocity to an orbit velocity, which tilts the orbit, and it divides by a mass that stock has probably not set on a ship that was never loaded, after which stock removes the ship for its broken orbit.

**Status:** xUnit-proven (`OrbitModFenceTests`); in-game cells `OrbitMods` passed with Space Weather and Atmospheric Orbital Decay 3.1.0 installed (lane PP-134 green, `2026-12-28_2322`). The other two hooks are not flown.

## Kerbin Environmental Institute (KEI) - free science of the space center
Version 1.2.10.7, read 2026-12-28 from its source and against decompiled stock 1.12.5. The compared parts of the GitHub download decompile to that source, and the zip has CKAN's hash. No network, no Harmony patch, no files written.

- What it does. Only at the Space Center, in career and science games, it pays the science left in every unlocked experiment for every KSC area, through stock's `ResearchAndDevelopment.SubmitScienceData` with no vessel. Lite pays by itself 2 s after the player enters the Space Center, Medium the same for experiments already done there once, Full from its window.
- Booking. No flight records at the Space Center, so each result is one untagged science row with its subject and cap.
- Rewind and Re-Fly. After a rewind to before a payment the mod pays the same results again at the earlier date. The walk credits the earliest row up to the subject's cap and the later one then earns nothing (game actions design 3.15), so the total stays the same. A new setting of the mod only changes when it pays.
- One recalculation per payment. A dozen or more results land in one frame, and each used to recalculate the whole career, which freezes a long one for seconds. `KerbinInstituteScienceBatchPatch` opens a `LiveRecalcBatch` around the mod's two paying methods (`GainScience`, `GainCompletedScience`); a version that lacks one or both is named in the log and still pays, with a recalculation per result (todo KEI-SCIENCE-RECALC-PER-RESULT).
- Not Parsek's: its payment after a building upgrade does not happen in Lite and Medium, because `OnKSCFacilityUpgraded` first uses a button those modes never make and throws.

**Status:** xUnit-proven (`KerbinInstituteTests`), not flown.

## Orbital Material Science (NEOS) - station labs, pod and EVA experiments
Version 0.10.0 (CKAN NehemiahEngineeringOrbitalScience, mwerle/OrbitalMaterialScience, GPL-3; needs ModuleManager and KIS), read 2026-12-28 from its whole source and against decompiled stock 1.12.5. This is the maintained line; the older packages on CKAN (OrbitalMaterialScience, KerbalLifeScience) give way to it. The GitHub zip has the hash CKAN lists, and its DLL decompiles to the same code as a build of the source. No network access, no Harmony patch, no program started; it writes one file, its own `settings.cfg` in GameData.

Four parts: Kemini (experiments in the Mk1 pod), OMS (the MPL-600, MSL-1000 and MEP-825 labs with racks and experiment containers), Kerbal Life Science (kerbals as test subjects in the MPL-600) and KEES (experiments a kerbal hangs outside with KIS).

- **KIS.** KEES needs it, and Parsek does not support KIS (owner ruling above). CKAN always brings KIS along. A manual install without KIS and without the `KEES` folder keeps the other three; with the folder but no KIS its carrier shows an "Attach PEC" button that couples the ship to a part prefab (the mod's fault, by reading). The zip also carries ModuleManager 4.2.3: skip it when a newer one is installed.
- Progress. Lab time, exposure and the like are part resources, the steps of an experiment are saved in its part module (`NE_ExperimentData`), and the mod has no scenario module. A rewind or Re-Fly takes them back with the ship, and a station put back at a recording's end gets them from its snapshot.
- Away from the station. A lab notes when it last worked (`Lab.last_active`) and catches up when its ship loads, as far as the electricity aboard goes. Time warp counts, as in stock, and so does a Parsek time jump (owner ruling 2026-12-29). A lab near the player counts physics steps instead of the clock and would not notice a jump, so it gets the seconds as work it owes (`owed_time`, `ConverterJumpPolicy.OweJumpToLoadedLab`), the way its own `OnStart` does after an absence. A lab on a ship put back after a jump gets nothing of it (`ConverterJumpPolicy.ModClockKey`, todo NEOS-LAB-WORKS-THROUGH-A-JUMP).
- Science. Results are stock `ModuleScienceExperiment` data with their own subjects, sent or recovered the stock way, so the timeline has them. No configured lab pays science behind stock's back.
- Contracts. "Run this experiment in orbit of X and bring it home" (`KEESExperimentContract`, `KeminiExperimentContract`) is paid by stock's contract system. There is no first-time bonus: the same pair can be offered again at the same pay, so it needs no goal key. A Kemini contract lends its experiment part until it is bought; one the timeline puts back after a rewind does not (todo CONTRACT-PACK-ACCEPT-EFFECTS).
- Moving experiments. "Move" hands an experiment to another container of the same ship, docked ships included. It is saved with the ship and is right after a dock and undock. Nothing of it shows from outside.
- Visits. Starting, moving or finishing an experiment is no event Parsek records, except in the MEP-825, whose platform and arm move (a visit with that is kept). A visit in which the player does only the rest is dropped like one that only pumps fuel (flight recorder design, "No-op auto-discard"). The running game keeps the work; after a rewind to before the visit it has to be done again. A visit with a dock, an EVA or a burn is kept. The labs do not switch lights through an animation, so ANIMATED-LIGHT-COUNTS-AS-AN-ACTION does not touch them.
- Test subjects. The mod knows its test subject by name. When a kerbal held for a later flight is swapped for a stand-in aboard the ship the player flies (`SwapReservedCrewInFlight`), the running step stops ("Test subject left lab") and starts over with another kerbal. Accepted limit.
- Supply routes. Experiments are neither stock inventory parts nor pumped, so a route brings none; the player flies them. A delivery ship whose own lab works on the way gains lab time, which refuses the route as cargo with no recorded source. The rule for weightless, untransferable resources in PR 3945 (`EnergyResources`) covers all of the mod's resources.
- Replays. The MEP-825's exposure platform and robot arm move (todo NEOS-PLATFORM-NOT-ON-REPLAYS). `MEP_Module` plays four clips by names fixed in its code and sets its state only when a clip has ended: `Deploy` (2.0 s, the platform alone), `StartExperiment` (9.7 s, the arm out to work and, played backwards, home), `ErrorOnStart` (4.9 s) and `ErrorOnStop` (4.6 s, its start is the jammed pose). So the arm goes along one line, jammed out / at rest / at work / jammed back, and `MepLabArm` reads its goal from the clip that runs and its sign, else from the state. The ghost measures that line in seconds, so each clip runs at its own speed. `ErrorOnStop` leaves the sample rack where it is, so the ghost poses `StartExperiment` at its end first. A recording that starts while a clip runs begins with the saved state, as its snapshot does, and the first poll writes where the clip goes (`stateLagsClip`).
- Replays, what does not move: the light that turns while the arm is jammed (`MEP_Animations`), the picture on an experiment container and the lid of a KEES case. The racks are inside the ship.
- By design of the mod: the MEP-825's arm jams at random until an Engineer repairs it on EVA. A rewind rolls the dice again.

**Status:** read from the source; the time jump is xUnit-proven (`ConverterJumpPolicyTests`), the lab's motion too (`MepLabTests`). The in-game cells `MepLab` (2, FLIGHT, skip without the mod) and every part beside its ghost are lane PP-116 on `modded-parts`, green 2026-12-29. The pin leaves out `KEES` (KIS) and `Kemini` (it patches the stock Mk1 pod).

## Infernal Robotics Next - hinges, rotators and pistons
Todo INFERNAL-ROBOTICS-REPLAY, version 3.1.22, read 2026-12-23 from its source. It needs IR-ConnectionSystem and DockingFunctions (next section). All names and rules are in `Recording/InfernalRoboticsServo.cs`.

A Breaking Ground servo turns a transform inside its part. An Infernal Robotics servo (`ModuleIRServo_v3`) moves the servo PART and everything attached below it against its parent, along or about its `axis`, and draws one half of its own mesh back so that half stays with the parent.

- The joint value. The mod builds its joint straight each time it loads and moves `commandedPosition` into `correction_0` or `correction_1`. Their combination, `JointValue`, is the same before and after, so it is what is recorded: degrees for a rotator, metres for a piston, in the stock robotic events.
- `swap`. A servo attached by the half that normally moves turns its part the other way; the mod sets it in flight from the attach node.
- `ModuleIRVariant.currentFactor` is the part size picked in the editor. The ghost scales the model by it, as it does for TweakScale. TweakScale Rescaled puts its own module on every such part, so both are read and the two factors multiply (`GhostPartScale.Resolve`).
- On the ghost the servo gets a joint frame at the part's snapshot pose. The part and all parts below it follow that frame through the machinery of the stock servos (`ServoFollowerPlanner`).
- A locked, stalled or free servo needs nothing of its own: `commandedPosition` is what the mod itself places the parts by.

Rotor mode (`RoboticSpin`). A servo in rotor mode turns up to about 500 times a minute, which four angles a second cannot show. It is recorded as a speed (`RoboticSpinRate`, signed turns a minute) with the angle where it starts and where it comes to rest. Below 60 a minute the angle is written again whenever a replay would be 10 degrees off, and after a gap in the recording. The replay's angle depends on the time alone (`SpinAngleAt`), so it is the same after a jump in time, on a replay that starts in the middle, and in the second half of a cut recording.

Known gaps. A servo that tracks the sun is not recorded while the ship is on rails. A servo that is the ship's root part stands still, as in the game: it has no parent to move against. A part attached to the side of a servo that stays still is swung with it on the replay (the mod's two attach nodes make that rare). The old Infernal Robotics (`MuMechToggle`) is another module and is not covered (owner, 2026-12-28).

**Status:** xUnit-proven (`InfernalRoboticsServoTests`, `RoboticSpinTests`). In-game cell `InfernalRobotics` (1, FLIGHT, skips without the mod) on the `modded-parts` install, lane PP-47; the parts beside their ghosts, lane PP-48 (both green 2026-12-23). The two suspension legs differ slightly there while they still settle. Both flown again 2026-12-28 with the packs below installed, same results. Rotor mode: a cell of `InfernalArms`, lane PP-101, green 2026-12-28.

## Infernal Robotics Next - ConnectionSystem, Canadarm and Kinematics
Todo INFERNAL-ROBOTICS-CONNECTION-PACKS. IR-ConnectionSystem 1.0.13, DockingFunctions 1.0.11, IR-Canadarm 1.0.3 and IR-Kinematics 1.0.307, read 2026-12-28 from their source; the released DLLs were decompiled and agree on every name Parsek uses.

- **ConnectionSystem** brings the latching end of an arm (`ModuleIRLEE`), the grapple fixture it takes hold of (`ModuleIRGF`), a berthing ring (`ModuleIRBM`) and a magnet / grasper (`ModuleIRAttachment`).
- **Canadarm** is part configs and models: servos, latching ends and fixtures of the kinds above. Its licence does not allow copies, so none of its files are in this repository.
- **Kinematics** is a window that works out the joint angles for a wanted hand position and sends them through the servo API. No parts, no saved data: the joints it moves are recorded like any other. Nothing to build.

Docks. None of the three ports derives from `ModuleDockingNode`, but their dock is stock's: `Part.Couple`, a `DockedVesselInfo` on each side in `vesselInfo`, the partner in `dockedPartUId`, the same save keys. `Recording/DockingPortModules.cs` is the one place that knows the four port modules. "Captured" and "Latched" hold two ships together with a physics joint and stay two ships, as a KAS pipe does.

| Where | What it does with these ports |
|---|---|
| `ConnectionProducerClassifier` | a latching end on a fixture, and two berthing rings, are a dock of kind `DockingPort`, so a supply route accepts the stop |
| `RouteEndpointPartScope` | cuts a docked visitor off at such a seam, so cargo goes to the station's own tanks |
| `DockingPortSeparation` | a clicked Undock of two ports joined in the editor counts as an undock, not as staging; these ports let go at the end of the frame, so the note holds half a second |
| `FarWatchPathGatherer` | a far watch waits while a port of the player's ship is capturing another, as with stock ports |
| `VesselSpawner` | a port whose partner is not on the spawned ship is set free, as for stock ports |

The arm that walks. Docked at both ends, it lets go of one. `DockingHelper.UndockVessels` then keeps ONE ship: it turns the arm's part tree round and attaches it by the end that still holds. No undock event fires, but one attach joint breaks inside the call. The recorder used to read that break as a decoupling, and the arm vanished from the replay. Now:

- `Patches/DockingHelperUndockPatch.cs` marks the call, and a joint break inside it is no part event.
- It records one `DockedEndSwitched` (`Recording/DockedEndSwitch.cs`): the part that holds from now on, the part it holds on to, the part that let go, and how the first stands on the second.
- The ghost keeps the part tree of its snapshot. The links that let go cut it into bodies, and the recorded links say where each body stands: after the last joint write of a frame every body is moved as one so that its holding part stands as recorded (`GhostPlaybackLogic.DockedEnds`). The same joint angles now swing the other end, and a module the arm put down stays where it was put.

Known gaps, none worth its own code today:

- `ModuleIRAttachment` takes hold of any part, and the mod itself forgets the docked ship on the next load. A route refuses such a stop (kind `Unknown`); the replay shows the parts right.
- The status lamps on the latching parts keep the colour of the snapshot.
- A lamp or camera stuck to the side of a servo rides the servo part. After a walk the mod turns that part with its other half, so the lamp should change halves in the game and not on the replay. Read from the source, not seen in the game.
- A rewind that removes the ship an arm was latched to leaves the arm's end waiting for a partner that is gone; the mod's own menu frees it.
- HabTech2's arms get these ports from a patch of ConnectionSystem. The two are not on one test install together, so that pair is read, not flown.

**Status:** xUnit-proven (`DockingPortModulesTests`, `DockedEndSwitchTests`). In-game cells `InfernalArms` (3, FLIGHT, skip without the mods), lane PP-101; the Canadarm parts beside their ghosts, lane PP-100. Both green 2026-12-28, PP-101 on its second flight: the first one compared the hinge part of the walked arm, which the mod turns with its other half, instead of the two halves the player sees.

## Dock Rotate - docked ships and motors that turn
Todo DOCK-ROTATE-TURNS, owner go 2026-12-28, version 1.12.1.57 (github.com/peteletroll/DockRotate, MIT). Read 2026-12-28 from its source; the release DLL, decompiled, matches it. The recording and the replay are those of KSP's own port rotation: `docs/dev/dock-undock-recording-structure.md` 2.3.

The mod puts `ModuleDockRotate` on every docking port and has motor parts with `ModuleNodeRotate`, which turn what hangs on one of their attach nodes (or themselves, when they hang by that node). Both turn the real parts against each other, smoothly or in steps, without a limit.

| | |
|---|---|
| A turn from either port, smooth, stepped, endless or with counter-rotation | recorded and replayed |
| Snap and auto-snap | the same turns, so nothing of their own |
| A motor (`MotorPoint`, or any part with `ModuleNodeRotate`), also one that is turned itself | recorded and replayed |
| A motor that turns a strut's end or a part on its surface node | recorded and replayed: the node is found by the name or the partner the mod saved |
| Its struts and autostruts | nothing: it relaxes and restores them itself, and a ghost has none |
| A weld (an engineer on EVA, "WELD") | no separation and no explosion; the ports go and the gap they leave closes on the replay, at once at the end of the weld: the 4 s slide before it is not shown |
| Turning during time warp on rails | the mod stops a turn before the ship goes on rails |
| KSP's own rotation on the same port | the mod refuses to turn a port whose stock angle is not zero; both are recorded alike |

Safe to install beside Parsek: it changes no save data of ours, and a ghost carries no modules it could turn. Its weld (`JointWelder`) is patched by name (`Patches/DockRotateWeldPatches.cs`); with another version whose names differ, the main menu notice says that flight recording may miss it.

The weld is recorded as a `DockedEndSwitched` event, the one of a walking arm: the welded half (`newChildPart`) hangs on the part behind the other port (`newParentPart`) at the place stock gives it, read right after the welder has joined them (`JointWeld.Closed`). The ghost then moves that half, with all that hangs on it. A flight recorded before 2026-12-29 keeps the gap.

**Status:** xUnit-proven (`JointTurnTests`, `JointWeldTests`). In-game category `DockRotate` (4, FLIGHT, skips without the mod) on `modded-parts`, lane PP-120, green 2026-12-28 (`2026-12-28_2148`); the closed gap was added to its weld cell on 2026-12-29, green the same day (`2026-12-29_1623`, ghost and ships within a millimetre).

## KerBalloons Continued - balloons
Todo KERBALLOONS-SUPPORT, version 0.6.0.1 (linuxgurugamer/KerballoonsReinflated, MIT), read 2026-12-28 from its source; the DLL of the GitHub release decompiles to it. It needs B9PartSwitch, Toolbar Controller, ClickThroughBlocker and SpaceTuxLibrary. All names and rules are in `Recording/KerBalloonModule.cs`.

- The part `universalBalloonHP` carries `ModuleKerBalloon` and two B9PartSwitch modules (size and planet). The module scales the model's `Balloon`, turns `balloonPoint` and `Rope` upright and hides all of them with `Cap` once the balloon is let out or has burst. It fills in 4 s and empties in 2 s of game time.
- Recorded: one `ModulePoseSet` event when the balloon goes out and one when it goes, from the module's five saved flags. The value 2 carries the share of the full size it was let out from as its fraction; a plain 2 is gone at once: a burst, or a balloon let out after a load (next point).
- The mod does not save how full a balloon is (`scaleInc`). Let out after the ship was loaded, by a quickload or a scene change, the real balloon vanishes in one physics step in place of emptying over 2 s, and the replay shows the same.
- Worked out on the ghost each frame, because it follows from where the ghost is: the size, from the air pressure there between the module's saved limits (`minAtmoPressure`, `maxAtmoPressure`, `minScale`, `maxScale`), and the tilt, straight up.
- The part config names a rope the model does not have. The mod's editor code writes the right name into every craft built with it, so a ship launched from the editor works and one spawned from the bare config throws inside the mod.
- The planet colours and the folded size are B9PartSwitch subtypes, which ghosts already draw.
- The other parts (parachutes, service bays, three small instruments) run on stock modules or have nothing that moves.
- The lift is a force on the loaded part, so the recorded path has it. A balloon ship left behind in the air is taken for falling and ends as a crash, which is also what KSP does with a ship it stops simulating in thick air.
- A rewind point keeps the module's saved flags like any part's, so a payload that is flown again starts with the balloon as it was.

Known gaps. A balloon still filling at the start of a recording or at a split stands full at once. A fill in physics warp is drawn at the normal pace. The mod's sounds are not on replays.

**Status:** xUnit-proven (`KerBalloonTests`). In-game cells `KerBalloonGhost` (3, FLIGHT, skip without the mod) on the `modded-parts` install, lane BLN-1; the parts beside their ghosts, lane PP-105. Both green 2026-12-28.

## Starship Expansion Project and Starship Launch Expansion - flaps, tower arms, booster
Todo STARSHIP-EXPANSION-REPLAY. Read 2026-12-28 from both repositories (ship mod commit 6d9953f, tower mod 2ae58f0). Both are all rights reserved in their art and plugins, so nothing of them is in this repository.

| Module | Recorded | On the replay |
|---|---|---|
| `ModuleSEPControlSurface` (14 flaps) | the deploy angle while `deploy` is on, 0 otherwise | turns there at `actuatorSpeed`, between the ends of `ctrlSurfaceRange`; steers from the ghost's own turning, as stock control surfaces do |
| `ModuleSLEAnimate` (arms, trolleys, pushers, stabilizers) | `ExtensionLimit`, and `ExtensionSpeed` as a pose of its own | the clip runs to the target at the speed the module gives it; parts that aim at the arms follow |
| `ModuleEngineStartupTimer` | nothing | `engineStartup` is the seconds since the part's first recorded ignition, up to 10; over when the recording does not hold that moment |
| `ModuleSEPEngineSwitch` | nothing | `EngineMode` is half the number of the first engine of its list that runs |
| `ModuleSEPProceduralEngineGUI` | nothing | engines and covers off in the saved `State` are hidden |

- Both pose rows write at most four events a second (`ModPoseRow.spacingSeconds`), because a slider or an axis key moves the target in small steps. The last place is written a quarter second later at most, unless the recording ends before.
- A Waterfall controller of type `custom` that nothing sets is 0 in the game. Parsek reads it so only on a part with one of the mod's two controller modules; on any other part the setter is unknown and the effect stays left out.
- The booster clusters' plumes are Module Manager copies of one template (`+TEMPLATE`), which keep the first one's values and add their own behind them. KSP takes the last of a repeated value (`ConfigNode.LoadObjectFromConfig`), and so does Parsek (`WaterfallLightFxPlan.LastValue`).
- A ship caught by the arms does not dock. Stock counts it as Landed, so no supply route can end there.

- The mod leaves a piece that has just stopped up to one frame past its target (centimetres, or a fifth of a degree) until the ship is loaded again. The replay stands at the target.

Known gaps. The arms move on a replay only when the tower belongs to the recorded flight: a tower of an earlier flight is another ship. The Raptors' outward splay, a plume colour switched in flight, engines taken off in flight, each thruster nozzle's own strength (a recording holds one for the block, owner's ruling 2026-12-11), and flaps told in flight to ignore pitch, yaw or roll are not followed.

**Status:** xUnit-proven (`StarshipPoseTests`, `StarshipBoosterTests`). The in-game cells `ModPartPoses` play every flap and tower piece against the module's own formula and the game's own animation. Lanes PP-121 (ship), PP-122 (tower) and PP-163 (the ship's engines in air) on the install `modded-starship`: green 2026-12-29; two thruster cases of PP-121 fail by the limit above.

## USI Exploration Pack, Freight Transport Technologies, Karbonite and Kerbal Foundries - airbags, floats and every KSPWheel part
Todo USI-FOUNDRIES-PARTS, install `modded-usi`: the three USI packs 112.0.1 with USITools, Kerbal Foundries 2.4.8.18 with KSPWheel 0.16.14.33. Read 2026-12-24 from their part configs and the decompiled plugins. Most USI parts run on stock modules, Firespitter's animations and propellers, or stock animation groups (Karbonite's drills and scoops), which other sections cover.

| Module | Recorded | On the replay |
|---|---|---|
| `ModuleAirbag`, `FloaterModule`, `LifeBoat`, `USIAnimation` (USITools) | `isDeployed`, at the press | the clip; an airbag empties four times slower than it fills |
| `USI_PulseDrive` (the Orion and Medusa engines of USI Nuclear Rockets) | nothing of its own: the engine's throttle, and the Medusa's sail (`USIAnimation`) | a charge every 0.025 s at full throttle, up to 0.5 s apart on the Orion at less: the emitters of the part's own model for 0.03 s, and the shock clip; the Medusa only with its sail out (lane PP-67; beside the real Orion: PP-69; both green 2026-12-29) |
| `KSPWheelBase` of a part with `KSPWheelDeployment` or `KSPWheelAdjustableGear` | `persistentState`: folds and unfolds; BROKEN as a broken wheel | the fold clip, or the landing gear's own pose (doors, strut, wheel, reach) |
| `KSPWheelRotation`, `KSPWheelSteering`, `KSPWheelTracks` | nothing | wheels roll, steer and belts run by the path over the ground |
| `KSPWheelAnimation` (Critter Crawler's walking legs) | nothing | the clip runs with the mean speed of the base's wheels over the ground, the way its own wheel turns; at its start while the part is folded, folding or broken |
| `KSPWheelSuspension` | nothing | the wheel is pressed in as at rest on the ground, and hangs free above it |
| `KSPWheelAdjustableDeployment`, `KSPWheelSidedModel`, the base module's `scale` | nothing | the saved slider, mirrored model and part size |
| `KSPWheelConstraints`, `FXModuleConstrainPosition` (on a KSPWheel part) | nothing | the linkages follow the parts they hold on to |

The KSPWheel rules serve every part that carries a `KSPWheelBase`, of any mod. The module names the recorder reads are in `Recording/KspWheelModule.cs`, the config reader and the arithmetic in `Ghost/KspWheelSpec.cs` (pure), the ghost side in `Ghost/GhostKspWheel.cs` and `Ghost/GhostVisualBuilder.KspWheel.cs`.

- Driving records nothing: only a fold, an unfold, a break and a repair are events. A rover's recording is as long with these wheels as with stock ones.
- Rolling. The ground speed at a wheel is the ghost's own plus what its turning adds there, so tracks turning on the spot run against each other. Where a wheel is, is read with the part folded out (Critter Crawler's feet are drawn in under the folded model). A wheel stands still when broken, folded or off the ground.
- Steering turns a wheel the way it travels, up to the part's own angle and the player's limit; a wheel with locked steering stays straight. It is worked out from the path, not from the keys, so a wheel turned while the rover stands still is not seen.
- Pressed in at rest. The library sizes each spring to its craft (`KSPWheelBase.updateSuspension`), so mass and gravity drop out, and all wheels on one floor take the same share of their travel: 1 over the sum of `loadShare * springRating`.
- A landing gear has no clip. `KspWheelSpec.GearPoseAt` follows `KSPWheelAdjustableGear.updateAnimation` and every pose starts from the model's own, so nothing adds up over a loop.
- A belt moves the texture of its own copy of the tread's material.
- A drive clip (`KSPWheelAnimation`) runs at `animationSpeed` times the mean of its wheels' speeds over the base's `maxSpeed`, or over that of its largest wheel at 400 turns a minute without one (`KSPWheelBase.OnStart`). While the part folds, what the fold's own clip moves is left to it.
- Other packs with these wheels (todo KSPWHEEL-PACKS, install `modded-wheels`): REKT, Recycled Parts, Retro Future, PLANA and Critter Crawler. Lanes PP-181 to PP-184, flown 2026-12-31: all 18 parts with these wheels are right, at 2.3 microseconds per part and frame. What else these packs move (folding fins and wings, shuttle doors, nozzles, thruster blocks) is replayed since 2026-12-31; the small differences left are in the todo entry. A cargo bay whose `DeployModuleIndex` names a module that is no door (PLANA's shuttle) takes the part's first animation for its doors.
- Cost. 25 wheel parts driven, 23 of them with moving pieces: 2.3 microseconds per part and frame on average, 4.9 at most (`KF-TrackLong`), beside 2.0 and 6.0 for KSP's own 16 wheels and legs (PP-67, 2026-12-25). The landing gears take 3.7 to 4.6, a stock retractable gear up to 1.5, a stock rover wheel 2.0 to 6.0.

Known gaps. The head of Karbonite's detection array (`KA.DetectionArray.01`) stands still: the model's own animation turns it, with no part module behind it. One rod of the folded `KA.SolarCollector` leans in a little. Bumps are not seen (no spring motion between resting and hanging), nor dust, the repulsors' effects, the auxiliary power unit's smoke, or a KSPWheel slider moved in flight. A float only partly pumped up is drawn full, at full speed. Replays at the Space Center drive no wheels, as with stock wheels.

**Status:** xUnit-proven (`KspWheelTests`, `ModPartModuleTests`). The picture sweeps PP-66 to PP-69 cover the parts' stock, Firespitter and size cases, and PP-67 and PP-68 press the airbags, floats, life raft, landing frame, legs and landing gears beside their replays. No sweep drives over ground, so rolling, steering, belts and the pressed-in suspension are checked by the in-game cells `UsiParts` (4, FLIGHT, lane PP-67) only, with the frame time per part beside KSP's own wheels. All four are green (2026-12-25): 227 of 231 folded parts match, every folding wheel and every inflatable matches the real part, standing and in motion, and so do 87 of the 88 effects that could be compared in orbit. The engines that burn intake air or water (the ducted fans and `FTT.Engine.375.02`, Karbonite's jets and propfans, the mini-sub) were flown near the KSC and under the sea by PP-77 (2026-12-25): the air-breathing ones match; the mini-sub's bubbles left a standing ghost twice as fast, fixed, and match since. Known limit: the mini-sub pod's 25 thrusters are one more than a recording tells apart, so on a replay they all fire at their average power.

## Sterling Systems, Modular Launch Pads, the Raidernick packs and smaller part packs
Todo STERLING-AND-SMALL-PACKS, installs `modded-sterling` and `modded-raidernick`, and four packs more in `modded-usi`. Read 2026-12-28 from the packs' part configs and models and from the public source of every plugin they ship or need: Sterling Systems 0.7 (JadeOfMaar), StagedAnimation 2.0 (KSP-RO), BDAnimationModules 0.6.7.1 (Raidernick), Animated Decouplers 1.5.0 (Starwaster).

| Mod module | Recorded as | On the ghost |
| --- | --- | --- |
| `ModuleStagedAnimation` (Modular Launch Pads' swing arms, umbilicals and hold-downs) | on from the moment its clip runs; the mod never sets its own `hasPlayed` | the clip, from the staging. Nothing holds it before: the mod only sets the clip's layer and time when the craft loads, so an arm that a button of the part moves too stands where the button put it (`DeployableGhostInfo.notHeldOnLoad`) |
| `ModuleAnimateGenericExtra` (StagedAnimation) | as stock's `ModuleAnimateGeneric`, whose code and saved keys it has | as stock's |
| `BDFSanimateGeneric` (Raidernick's doors and booms) | deployed, at the press; it is Firespitter's `FSanimateGeneric` under another name | the clip |
| `BDAnimatedDec`, `BDAnimDecAnchor`, `ModuleAnimatedDecoupler`, `ModuleAnimatedAnchoredDecoupler` | open from the moment the clip runs, which can be before the part lets go | the clip, from its own start; until then as the row above |
| `AnimatedEngine` (four Raidernick engines, Critter Crawler's) | nothing of its own, the engine's events | the clip, from the ignition; beside the part's leg or other clips it is one more of them |
| `AnimatedRCS` (Retro Future's thruster blocks) | deployed while its `rcsIsOn` says so | the block rises out of its housing and goes back |
| `BDFSmeshSwitch`, `BDFStextureSwitch2` | nothing | the saved shape and paint, by the rules of Firespitter's modules (`GhostMeshSwitches`) |
| `ModuleDualAxisSolarPanel`, `ModuleDualAxisDeployableRadiator` (Sterling Systems) | deployed, as stock's panel | turns as stock's, then tilts the second pivot to the sun's height within the part's own limits (`GhostSunPitch`) |
| a stock deployable whose clip only changes colours (Sterling Systems' 34 fixed antennas) | deployed, as stock's | the dish lights up and goes dark |
| `ModuleAnimationGroup` whose running clip changes colours (Sterling Systems' fuel cells, excavators) | converter on and off, as stock's | the glow pulses at the clip's own pace |

ReStock's converters (`ModuleRestockISRUAnimation`) are in the ReStock section below.

- Heat, stored charge and the like (ThermalPower, StoredCharge, WasteHeat of the Community Resource Pack) are never supply route cargo, as electricity is not. The rule is by weight and transfer mode, not by name: `docs/parsek-logistics-supply-routes-design.md` 19.4, the transferability rule.
- Fuel Tanks Plus, Munar Industries, Rational Resources Parts, Knes, FASA, Asteroid Recycling Technologies, Malemute Rover, USI Nuclear Rockets and USI Sounding Rockets needed no code of their own beyond Animated Decouplers. HabTech Robotics 1.0.1 is the same part folder, byte for byte, that HabTech2's zip bundles, so lanes PP-62 to PP-65 cover it.

Known gaps:

- A launch tower that is loaded again after its arms swung stands with the arms at rest, in the game and on the replay alike: the mod does not save that they moved.
- Some Modular Launch Pads parts have thousands of B9PartSwitch looks (about 3600 choices in all). The rule for them is the one every B9 part uses; the lanes photograph the base look only.
- USI's Orion and Medusa pulse engines throw their charges by the recorded throttle, so a replay is not flash for flash the flight, and a pulse drive that ran out of charges with its engine still open goes on flashing (the charges it had left are not recorded). An engine started with its button and never staged throws no charge in the game (the mod works from `OnFixedUpdate`, which stock runs on a staged part alone) and does on the replay, because the staging is not recorded. A Medusa whose sail is folded in mid-burn goes dark on the replay; in the game the mod forgets to switch its emitters off, so the real one glows on. Close to the ground and at walking speed the real cloud stays where it was thrown; the replay's stays with the ship.
- FTT's 'Honeybadger' engine has thrusters that puff nothing in the game either: its config names a nozzle transform (`RCSThruster`) the model does not have.
- Sterling Systems' thermal fans tilt only when Kerbal Actuators is installed (`WBIRotationController`); the tilt is not recorded.
- The real fuel cell of Sterling Systems keeps pulsing after it stopped until it is folded; the replay stops with it.
- Not drawn: the heat glow of `ModuleSystemHeatAnimateHeat` on parts without a radiator, the strobes of Sterling's printers, and what Textures Unlimited draws (CKAN asks for it with six of the seven Raidernick packs).
- The Light action group switches a lamp and the glow of a colour changer on one part together, in the recording and on the replay; Knes' `.Knes.mrk` parts have both, and pressing only one of them in the game shows only that one there.
- Swing arms of Modular Launch Pads whose umbilical has two clips on one animation layer (the general and the Saturn tower arm): the plug at the tip starts its replayed swing up to 0.3 m from where the real one starts and ends in the same place: two resting clips of one layer blend in the game, and the replay shows the one that is out, or the later one when both are.
- `AnimatedEngine` lights its engine only once the clip has come part of the way; on the replay the clip starts with the flame.
- Raidernick's Venera 1 (`rn_venera1`) has a stock solar panel beside a `BDFSanimateGeneric` of its own, the dish. The stock panel owns the part's deploy events, so the dish stands on the replay as it was saved when the recording began, and opening it later is not shown.
- A part repainted in flight keeps the paint it was launched with, as with Firespitter.
- Overheating glow of two kinds of Sterling part. The preheaters' own glow follows their coolant loop (`ModuleSystemHeatColorAnimator`), which is not recorded, and hides the overheating glow the replay shows; the heat shields' is brighter in the game, where `ModuleRestockHeatEffects` adds to it.
- Knes' `x.knes.l3s.pap` booster burns with a flame about a quarter longer on a replay. Its nozzle is stretched unevenly in the model and tilted, and Unity turns that stretch when the game hangs the flame there (`NestToParent`); the ghost keeps it along the nozzle's own axes.
- Rational Resources' `RREngineMET` has a blue disc in its nozzle that is lit in the model itself, with no module that switches it. A replay darkens every such light, so the disc is dark.
- `rn.parom.rcs` has 32 thruster nozzles in one module, more than the 24 a recording can tell apart, so all of them puff weakly on a replay. A thruster the game barely opens (`rn.titan34d.transtage.rcs`) shows a small puff on the replay and none in the game.
- Two module names in Sterling's 0.7 configs are in no plugin of that release, so those parts do nothing in the game either: `ModuleAnimateActiveSecondary` (three parts), and `ModuleDualAxisDeployableRadiator` (one radiator), whose source is public already and which Parsek reads once a release brings it.

**Status:** xUnit-proven (`ConverterClipAndSunTiltTests`, `PartPackModuleTests`, `StationPackModuleTests`, `ResourceTransferabilityTests`). PP-79 and PP-83 (parts deployed) were flown 2026-12-28 and again with the first fixes: PASS, `SterlingParts` 7 of 7, `RaidernickParts` 4 of 4. The stowed sweeps PP-78 and PP-82, the motion sweep PP-84 and the effect sweep PP-85 passed the same day. Together these showed ten faults, all fixed at once: staged launch pad arms covered the pose of the part's own buttons, fuel cells and heaters wrote their glow on a copy nothing showed, battery bands kept the default colour, a shroud modelled at a hundredth of its size (FASA) was drawn 100 times too large, a motion marked at its start did not stop the other clip of its layer, launch tower lifts slower than 30 s were played in 30 s, the dish of Venera 1 stood open whatever was saved, the nozzle bell of the IUS second stage did not move with its bars, clips shorter than 0.25 s were played in 0.25 s, and an engine with the old `fx_*` flame on a part whose thrusters have an `EFFECTS` node burned with the thrusters' puff. The motion sweep PP-80 passed too, and the effect sweep PP-81, which showed three faults more, fixed and flown again: engines whose glow starts late (Knes, 14 s) glowed at once, an engine with its glow modules twice (Rational Resources' NERVA-R) never glowed (the second driver lights it at once, without the ramp), and a thruster whose shape shows few of the nozzles in its model (Sterling's cluster) had no flame. PP-82 to PP-85 have flown again with the fixes and show no fault of the replay. PP-66 to PP-68 were flown again 2026-12-28 for the four packs added to `modded-usi` and show nothing new; PP-69 passed again with the BNTR-50's flame fixed.

## Umbra Space Industries - the whole family, read on 2026-12-28
Owner's question of 2026-12-28 ("what would make sense to support?"). The 15 mods of the author's page were read from their public GitHub source and part configs; nothing below was flown for this, and no plugin was compared with its source. All are version 112.0.1 of May 2022, for KSP 1.8 to 1.12, with no change since. Code and configs are GPLv3 (Community Resource Pack and Community Category Kit CC-BY-NC-SA). Todo KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP and USI-KONSTRUCTION-AND-MKS.

| Mod | CKAN downloads | Verdict |
|---|---|---|
| Exploration Pack, Freight Transport Technologies, Karbonite | 0.55M / 0.54M / 0.46M | Supported, section above |
| USI Core, USI Tools, Community Resource Pack, Community Category Kit | 0.68M / 0.77M / 2.35M / 1.36M | Nothing to build; the test install `modded-usi` carries the first two. The Category Kit only adds editor categories |
| Malemute Rover, Asteroid Recycling, Sounding Rockets, Nuclear Rockets (Orion, Medusa) | 0.20M / 0.33M / 0.11M / 0.19M | In PR 3945 on `modded-usi`; the pulse engines' blasts are drawn since (USI-PULSE-ENGINES-NO-BLASTS, `USI_PulseDrive` above). Asteroid Recycling's crew tank opens its hatch at an asteroid and saves no state for it: not drawn |
| Konstruction | 0.48M, every MKS install included | Weld, arms, shipyard frames and the link of a ship to its shipyard built 2026-12-28 (lanes PP-147 to PP-149) |
| MKS (Kolonization Systems) | 0.52M | Part motions built 2026-12-28 (lane PP-148). Colony rewards and WOLF payments count once since 2026-12-30. Its hire panel, its logistics and the ships WOLF takes: limits for now |
| Life Support | 0.58M | Works with the stated limit. A kerbal frozen in its CryoTank stays aboard since 1.0.7 (`design-frozen-kerbals.md`) |
| Alcubierre warp drive | 0.34M | Advised against |

**Konstruction.**
- Welding (`ModuleWeldablePort`), supported: the replayed ship stays whole, its two ports blow and its far half moves up as it really did. Recording and ghost: `docs/dev/dock-undock-recording-structure.md` 2.3. The mod gives the far part its new parent first and then calls `PartJoint.DestroyJoint`, which fires `onPartJointBreak` at once (decompiled, 1.12.5); that used to read as a separation. The mod's method is patched by name (`Patches/KonstructionWeldPatch.cs`); with another version whose names differ, the main menu notice says that flight recording may miss it.
- `ModuleServo` (cranes, claw, gripper, forklift, stabilizer, two wheels) turns or slides named transforms inside one part and saves how far each has gone in `transformDeltas`: supported. It takes a robotic part's place in the recorder (the same events, samples and dead bands), the value being the way of the servo's first transform; the others stand in the ratio of the steps in `transformConfig` (`KonstructionServo`, `GhostKonstructionServo`). Two servos of a crane turn one transform, so each keeps its own way and the pose is put together from both. What is attached to an arm does not follow it, in the game either.
- The orbital shipyards (`USI_DeployableMeshModule`, `USI_BasicDeployableModule`) show each frame from its share of the material paid on, the saved `PartialDeployPercentage`: supported, as a `ModPoseKind.Show` row of `ModPartModuleTable`. One event a payment. A shipyard that is its ship's root part shows every frame in the game, paid or not: the mod looks a frame up before stock has filled in the rebuilt root part's fields (its log says "is missing mesh name"). The replay shows what is paid for.
- A ship built at an orbital shipyard (`OrbitalKonstructorModule`), supported: it appears 100 m away as a new vessel and takes the focus through `FlightGlobals.SetActiveVessel`, which reloads the flight scene. Its flight is recorded from the build and holds the base, so a rewind cannot give the materials back beside the ship (`Patches/ShipyardBuildPatch.cs`; rules in `docs/parsek-flight-recorder-design.md` 4.12). The mod takes the materials without checking that there are enough; that is its window's job. The yard refuses to build with any vessel within 200 m and counts `FlightGlobals.Vessels`, so a replay's map vessel close by would have blocked it: it no longer counts.
- The magnets pull and never join: two ships stay two ships.

**Extraplanetary Launchpads** (6.99.3, taniwha, GPL-3.0; not of this family, but the same work: a base that builds ships). Read and compiled from its public source, the tag v6.99.3; the finished zip is on SpaceDock alone, so the test install carries our own build of that source, with only the parts whose models are in the repository. `ELBuildControl.BuildAndLaunchCraft` assembles the ship and gives it the focus. At a survey site it is free at once. A pad or dock (`ELLaunchpad`, `capture`) then couples it, and `ReleaseVessel` undocks it later, which starts the base's flight with the ship in it. A survey site's ship is linked to its base as above (lane PP-150, for a dock in orbit; pads and survey sites on the ground are built, not flown). Its parts, stakes and workshops are not looked at. Simple Construction ships the same plugin by its CKAN description, but its public repository holds no code, so it stays unsupported.

**MKS.**
- Parts. 26 configs fold out through `USIAnimation`, drills through stock animation groups, looks through Firespitter: all replayed. The Tundra habitation ring turns once it is out (`secondaryAnimationName`, a `DeployLoop` clip) and stops where it stands on the retract. The one tank that inflates with its fill (`USIAnimatedFuelTank`) follows the share of all its resources together, recorded in twentieths: 20 events for a tank flown dry. The mod stands the clip at the fill and never plays it, so the replay takes one second to each recorded fill, not the clip's own 42 s. A tank that empties by itself is no player action to the switch classifier.
- Colony rewards and WOLF payments (`ModuleColonyRewards`, `RewardsManager`) are paid under stock's contract reward reason, and after a rewind the mod's own count is back too and pays again. Counted once since 2026-12-30 (`Patches/UsiColonyPatches.cs`, unit tests, never flown). `CheckRewards` pays the sum of every `KolonizationEntry` of the planet: a row for each, in proportion. The mod keys an entry by `Vessel.id`, which is new for a ship Parsek puts back, so the old entry stays in the save with what it was owed at the rewind; its `LastUpdate` says by when that was earned. WOLF's four `RewardsManager` methods get the scope, not their callers: the callers also make the ship vanish (`Poof.GoPoof`), and stock takes reputation for its crew.
- It replaces the Astronaut Complex hire panel. Its button calls `GetNewKerbal` and takes the money itself, never `KerbalRoster.HireApplicant`, so Parsek's checks and the hire row are skipped.
- Its planetary, local and orbital logistics move resources between ships without docking, and stock kept per planet lives in the mod's scenario. They are no Parsek supply routes. After a rewind they start again from the old state, while the recorded flights stay.
- WOLF turns ships into depots: the ship and its crew are taken out of the game, and crew flights set kerbals Missing and seat them elsewhere. To Parsek those kerbals are gone (the support for frozen kerbals does not cover them: they are aboard no ship).
- Colony figures are kept by vessel guid, so a ship Parsek puts back under a new guid starts without them.

**Life Support.** Timers are kept by kerbal name and by vessel guid in the mod's scenario. After a rewind they are the old ones, so a kerbal who comes back with a recorded ship can be homesick at once. Depending on the player's settings he then turns tourist, is sent home or dies. The user guide states the limit. `ModuleCryoFreezer` of its CryoTank takes a frozen kerbal out of the part and sets him Missing; Parsek counts him as aboard, as with DeepFreeze (`design-frozen-kerbals.md`).

**Alcubierre warp drive.** It moves the ship by shifting the world around it (`FloatingOrigin.SetOutOfFrameOffset`), faster than light (its turbo setting raises that several times more), while the orbital velocity stays the same. The recorder samples on velocity change and at least every few seconds, so at the speed of light two samples lie further apart than the size of Kerbin's sphere of influence. The path is no orbit, so loops and routes could not aim it.

## Heat Control, KARE, NRAP, Kerbonov and Lithobrake Exploration Technologies
Todo HEAT-CONTROL-AND-FOUR-PACKS, install `modded-sterling`. Read 2026-12-28 from the part configs and models of Heat Control 0.6.2 (Nertea), KARE 2.1.1 (JadeOfMaar), NRAP 1.6.1.1, Kerbonov 2.0.4 and Lithobrake Exploration Technologies 0.6.2 (linuxgurugamer), and from NRAP's public source. NRAP is the only one with a plugin of its own.

| Mod | What its parts use | On the ghost |
| --- | --- | --- |
| Heat Control | stock radiators, heat glow, two B9PartSwitch radiators. `radiator-conformal-3` has a model scaled by -0.122, with which stock's tracking settles facing away from the Sun | as stock's and as every B9 part; a tracker with a mirrored model faces away too (`StockTrackingOffset`) |
| KARE | stock air engines, two of the four with a second mode for vacuum, plumes of its own or of Waterfall, two throttle-driven colour changers per engine, intakes | as stock's. The bell heats up at the mod's own slow rate (`animRate` 0.012, over a minute). The cones of its intakes are B9 Animation Modules' clips |
| NRAP (`ModuleTestWeight`) | a width and a height set in the editor; in the editor and in flight the mod sets the part's `model` child to the plain part's scale times (diameter / 2.5, height, diameter / 2.5) | the same, from the saved `baseDiameter` and `height` (`GhostTestWeightSize`). The space check before a spawn takes the largest of the three, the splash each axis by itself. A saved number no weight can have is refused with one log line and the part keeps its plain size |
| Kerbonov | stock doors, bays, lamps, old and new engines and thrusters; folding grid fins are a stock clip plus Retractable Lifting Surface, which only changes the lift | as stock's |
| Lithobrake Exploration Technologies | stock doors, bays, legs with a tilting foot, ladders, parachutes, lamps. In the two octagonal bays and the lander cockpit a `ModuleAnimateGeneric` clip fades the lights themselves, and the bays name that clip as the bay's door (`DeployModuleIndex = 0`) | as stock's, the clip lamps too (`DeployClipLamp`): a part whose clip fades a light gets them, except a clip that also moves the part and has a deploy limit. The legs' suspension is not replayed, so the large leg stands up to 0.93 m too long. Its see-through bay doors (`ModuleSeeThroughObject`) are an editor aid: stock's module does nothing in flight |

- NRAP moves the parts attached to a weight when it is resized, in the editor. A ship is saved with every part where it stands, so the ghost moves nothing but the weight's own model.
- The weight's mass is not shown anywhere on a replay. A spawned ship gets it from the mod itself.

**Status:** xUnit-proven (`GhostTestWeightSizeTests`, `MirroredTrackerAndClipLampTests`). Lanes PP-95 to PP-97, flown 2026-12-29.

## HullcamVDS Continued - hull cameras in Watch and Rewatch
Todo HULLCAM-CAMERAS-IN-WATCH, HullcamVDS Continued 0.2.2.6 (commit 92696bb3), read 2026-12-24 from its source (GPLv3: nothing of it is copied). What the player gets is `design-far-watch.md` 7.8.

**What Parsek reads.** `HullcamBridge` finds `HullcamVDS.MuMechModuleHullCamera` and its subclasses (`MuMechModuleHullCameraZoom`, `EVACamera`) on the part prefab by reflection: `cameraName`, `cameraPosition`, `cameraForward`, `cameraUp`, `cameraTransformName` (when set, the place is a child of that model transform), `cameraFoVMax` / `cameraFoVMin`, `cameraZoomMult`, `cameraClip`, `cameraMode`. A kerbal's camera gets its place from the mod at runtime, so the bridge holds that place itself; since 2026-12-28 V shows the kerbal's own eyes instead of it (`design-far-watch.md` 7.11). The mod's ModuleManager patch gives docking ports a NavCam, which is read the same way.

**What Parsek calls.** `MovieTimeFilter.SetMode` on the main camera shows the camera's own filter (black and white, night vision, docking); it is set back when the view ends. The docking numbers the mod draws belong to the player's ship and its target, so they are hidden while a watched ship's camera is on screen. An open hull camera of the player's ship is closed through the mod's `RestoreMainCamera` when a watch starts.

**What is blocked.** The mod moves the same stock camera on the player's ship, so `CycleCamera`, `Activate` and `UpdateCamera` are skipped while a watch holds the camera (`HullcamWatchPatches`, optional: absent mod or renamed method, no patch).

**Not shown.** Zoom, filter and camera choice are the watcher's own; what the pilot looked through on the flight is not recorded. The mod's telescope science is untouched.

**Status:** xUnit-proven (`WatchMountedCameraTests`), in-game cells `HullcamCameras` (2, FLIGHT, skip without the mod); lanes HUL-1, PP-51 and PP-52 on the `modded-parts` install, green 2026-12-24.

## Camera Tools Continued - video cameras in a Rewatch and a far watch
Todo CAMERA-TOOLS-IN-WATCH, Camera Tools Continued 1.37.1 (BrettRyland), read 2026-12-24 from its source (GPLv3: nothing of it is copied). What the player gets is `design-far-watch.md` 7.10.

**The mod.** One addon per flight, `CameraTools.CamTools`, films `FlightGlobals.ActiveVessel`. `CameraActivate()` hangs stock's flight camera under an anchor of its own (`cameraParent`) and stops stock's camera; `RevertCamera()` gives it back and aims it at the active vessel, also when the mod is off. A camera whose parent it does not know makes it give up. The stationary camera moves in `Update` by `vessel.CoM - lastVesselCoM`, the chase camera in `FixedUpdate`, a path in either. Its keys are plain `Input` reads, which no KSP lock stops.

**What Parsek reads and writes.** `CameraToolsBridge` finds the members by name: the mode and the path in use, the anchor, `lastVesselCoM`, the aim part, the ship's radius, the preset place, the velocity options, the chase camera's aim point, and the three flags for the return from the map. One missing member keeps the mod off in every watch, with one warning; giving the camera back still works.

**What is patched.** `CameraActivate`, the two buttons of the path window that start the camera without it (`CreateNewKeyframe`, `ViewKeyframe(int)`), `RevertCamera` and the chase camera's step `UpdateDogfightCamera` (`CameraToolsWatchPatches`, optional: absent mod or renamed method, no patch). Outside a watch they run untouched.

**Not covered.** The mod's random mode picks its camera at each vessel switch, which a watch does not make. Its engine sounds and shake read real vessels near the camera, so a ghost makes none. In normal flight the mod cannot aim at a ghost (owner's choice). On the launch pad the mod's chase camera stands under the pad's deck, for a real ship and a ghost alike: behind an upright ship is under it, and the mod lifts the camera to 5 m over the terrain only.

**Status:** xUnit-proven (`CameraToolsWatchTests`; the member names were also checked in the 1.37.1 release DLL). Lanes on the `modded-parts` install: CAM-1 (orbit), CAM-2 (a launch) and CAM-3 (a distant watch: path, warp, next copy of a loop), all green 2026-12-25.

## Cockpit mods in the cabin (IVA) view of a Watch
Todo IVA-VIEW-IN-WATCH, `design-far-watch.md` 7.9. A cabin whose interior a mod replaces or adds is shown like a stock one, by the interior's name in the part config. Parsek removes every script of its copy, because those of RasterPropMonitor, MOARdV's Avionics Systems and Free IVA read the active vessel, so their screens stay blank and their switches do nothing. Props, offset or scale written in a part's own `INTERNAL` node (not in the interior's config) are ignored; no pack looked at uses them.

## Rescaled systems (Sigma Dimensions, Rescale!, JNSQ)

Read, computed and flown at 2.5 times on 2026-12-28 and 2026-12-29 (todo RESCALED-SYSTEMS-SUPPORT; findings and steps in
`docs/dev/plans/planet-mod-support-priority.md` section 6). Test install `modded-rescale` with Sigma Dimensions 0.11.7
at 2.5 times, lanes PP-135 to PP-138, all green: a looped landing on Duna, a flight on the pad, a loop to
a Minmus station and base, and a supply route from a Mun station to a Minmus station. JNSQ itself has its own
test install since 2026-12-29, `modded-jnsq` (0.10.2 with its terrain and textures, without its clouds, sky, loading screens and
two DLLs), lanes PP-165 to PP-168, all green 2026-12-30: the pad and a flight committed there, a looped landing on Edna, a loop
to a Minmus station and base, and a supply route from JNSQ's pad to a Minmus station. The game takes about 6.6 GB of memory with it.

- Sigma Dimensions multiplies radii by `Resize`, orbits and SOIs by `Rescale`, gravity parameters by `Resize` squared, days by
  `dayLengthMultiplier` (a locked moon keeps turning once per orbit) and the air by `Atmosphere` and `atmoTopLayer`. All of it is in the
  bodies the game shows, so what Parsek reads live is right, except the highest ground: its last terrain part multiplies the finished
  height by `Resize * landscape`, and the game's `PQS.radiusMax` does not know of it. `OrbitClearance.ResolveMaxTerrainAltitude`
  asks that part for its factor.
- Its TweakChutes part writes `deployAltitude` only inside the physics step of an armed chute and puts it back, and widens
  sliders. Recorded chutes are not touched by it.
- JNSQ moves the space center: to the equator at 91.8 degrees west, 293 m up. Parsek reads the pad and the runway from the game
  (`LiveHomeSpaceCenter`), as with KSC Switcher.
- JNSQ keeps the stock names for bodies of other sizes and on other orbits, so a name alone never says which system a
  recording was flown in.

## Trajectories - off in Watch and Rewatch
Todo TRAJECTORIES-OFF-IN-WATCH, Trajectories 2.4.5.6 (linuxgurugamer), read 2026-12-24 from its source (GPLv3: nothing of it is copied).

**Why.** The mod predicts `FlightGlobals.ActiveVessel`. In a near watch that is the player's own unattended ship, in a far watch and a Mission Rewatch the camera drone, never the ghost on screen. The owner wants it off for the watch.

**What Parsek does.** `Trajectories.Trajectories.Update()` attaches to the active vessel, reads the mod's keys with no input lock group (Left Alt + T the line, Right Alt + T the window by default), computes and draws. `TrajectoriesWatchPatch` skips it while `HoldsFlightCameraForWatch` or a rewatch is running. On every skipped step `TrajectoriesWatchOff` runs the mod's own `MapOverlay.Update` and `FlightOverlay.Update` once with `Settings.DisplayTrajectories` off, which takes the lines and crosses down, puts the setting back, and calls `MainGUI.Hide` and `NavBallOverlay.SetDisplayEnabled(false)`. It repeats because a rewatch loads a scene, where the mod spawns its window shown. The toolbar button (`AppLauncherButton.toolbarControl`) is disabled through ToolbarControl's `Enabled`, which ends in stock's `ApplicationLauncherButton.Disable`: it refuses the click, and its icon looks the same (TRJ-1's pictures). The two input locks the window can hold (`TrajectoriesGUILockout`, `TrajectoriesKeyboardLockout`) are released once.

**What is never written.** The mod saves its settings when its window is destroyed, which a scene change in a watch does, so no choice of the player's may be off at that moment. The setting above is off only inside one call. After the watch the next step shows the line and the window again as they were.

**When the mod changes.** Every member is found by name once; one that is gone is named in one warning and costs only what it served. `Update` itself gone: a warning, and the mod stays on in a watch.

**Log** (tag `Trajectories`): `Trajectories found: version=`, `Trajectories off for the watch: line= inFlight= window=` (the player's choices), `Trajectories back after the watch: ...`.

**Status:** xUnit-proven (`TrajectoriesWatchOffTests`), in-game cells `TrajectoriesTurnOn` and `TrajectoriesWatch` (1 each, FLIGHT, skip without the mod); lane TRJ-1 on the `modded-parts` install, live-proven `2026-12-25_0137`.

## Kerbal Engineer Redux - the "Switch to Target" button and the readouts in a watch
Todos KER-SWITCH-TO-TARGET-SKIPS-GATES and KER-NUMBERS-OF-THE-CAMERA, Kerbal Engineer Redux 1.1.9.5 (jrbudda), read 2026-12-24 from its source and decompiled (GPLv3: nothing of it is copied).

**What was read.** The mod has no Harmony patches and writes nothing to the save. It reads the active vessel, the target and the vessel list. In a far watch or a Mission Rewatch the active vessel is Parsek's camera; see "The readouts in a watch" below.

**The one path that skipped the switch rules.** The button of its Target Selector calls `FlightEngineerCore.SwitchToVessel(target, activeVessel)`, which stores the request in three private statics. The next `FlightEngineerCore.Update` gives the target ship the old ship as its target and calls `FlightGlobals.SetActiveVessel`.

**What Parsek does.** `KerbalEngineerSwitchPatch` reads the request at the start of that `Update` and gives it the rules of the alarm dialog's Jump: refused for a ship outside a Re-Fly, refused in a Mission Rewatch, a ghost opens the watch, else the merge / discard step and the switch intent. When Parsek refuses or switches by itself, the request is dropped. The ship left becomes the target either way, as the mod does it, except the camera of a far watch.

**The readouts in a watch** (`KerbalEngineerWatchPatches.cs`). In a near watch the active vessel is the player's own ship and the mod shows it, as stock's instruments do. In a far watch and a Mission Rewatch the mod shows the watched ship, or "--":

| Readouts | Shown | Where from |
|---|---|---|
| Orbital, Rendezvous, position, biome, Mach, pressures, attitude, gravity, impact point | the watched ship's | the camera drone, which flies the ship's path |
| Altitude, height, vertical and horizontal speed and their accelerations, situation, name | the watched ship's | lent to the drone's `Vessel` fields for the length of the mod's `Update`, `FixedUpdate` and `SectionModule.Draw` (`LentVesselFields`): the drone stays 20 m over the ground and never lands |
| Throttle | the watched ship's | the replay's engines, as the cabin view's lever |
| G-force, terminal velocity, atmospheric efficiency, every Thermal readout and every other Vessel readout (delta-v, thrust, mass, charge, intake air, RCS, suicide burn) | "--" | need the real ship's parts or forces, which a recording has not got |
| Body, clocks, separators, readouts of another mod | as ever | |

- A Vessel readout of a later version that is not on the list of path readouts shows "--".
- While the camera follows no ship (the first ticks of a watch, the seconds after its end), every line about a ship is "--".
- A ship on the ground shows its speeds over the ground between two ticks (`GroundSpeeds`), not the drone's follow velocity, which is a free fall through both points and reads `g dt / 2` downward for a parked ship (98 m/s at 1000x on Kerbin).
- On the pad in a Rewatch the mod reads the ship's altitude (74.6 m), as when you fly it there. Stock's own gauges read the same values (`FarWatchGaugePatch`, design-far-watch.md 12.1).
- Landed or splashed is read from the recorded section (`WatchedShipReadings.IsOnSurface`), with the same impact and rendezvous readouts hidden as for a real landed ship.
- In a career the mod shows itself for a ship with an Engineer or an Engineer part; the watched ship's snapshot is asked (`IsDisplayable`). The Tracking Station level counts as before.
- In the Tracking Station the mod keeps its reference vessel in a static. A replay's map vessel comes and goes, so a reference that is gone is dropped and the mod takes the ship in focus.

**Other things looked at, 2026-12-28.** Replays stand in the target list as on the stock map. In a Rewatch a real ship cannot be made the target or the focus from the mod's list either (`RewatchTargetBlockPatch`, `RewatchMapFocusPatch`). The mod sets no key by default in flight. In a Re-Fly it reads the ship flown.

**When the mod changes.** Every member is found by name at load. If one of the button's is gone: one warning, no patch, and the button skips the rules as before. If one of the readouts' is gone: one warning, and all of their patches stay off.

**Log** (tag `KerbalEngineer`): `Kerbal Engineer found: version=`, `Kerbal Engineer Switch to Target targetPid= route= modSwitches= intentArmed=`, `readouts show the watched ship rec= vessel=`, `readouts blank: the camera follows no ship`, `readouts back on the ship flown`, `watched ship lent: alt= height= vertical= horizontal= onSurface= water=` (verbose), `career access of the watched ship rec= shown= engineerCounts=`, `Tracking Station reference dropped`.

**Status:** the button: xUnit (`KerbalEngineerSwitchPatchTests`), in-game cell `KerbalEngineerSwitch`, lane KER-1 on `modded-parts`, live-proven `2026-12-25_1452` and again on `2026-12-28_1712`. The readouts: xUnit (`KerbalEngineerWatchTests`), in-game cell `KerbalEngineerWatch` (lane KER-2, far watch) and lane KER-3 (Mission Rewatch), live-proven `2026-12-28_1705` and `2026-12-28_1709`; the career rule and the Tracking Station reference by unit test and reading only.

## Easy Vessel Switch - a click on another ship
Todo EASY-VESSEL-SWITCH-SKIPS-GATES, Easy Vessel Switch 2.3 (ihsoft, public domain), read 2026-12-28 from its source; the DLL of its GitHub release decompiles to the same code.

**What was read.** The mod has no Harmony patches and writes nothing to the save. A ghost has no parts, so the mouse never finds one. After any switch the mod eases the camera over in 0.3 s; a watch puts its own camera back every frame.

**The two clicks.** With its switch key held (left Alt), a click on a part runs `Controller.HandleVesselSelection`, which calls `FlightGlobals.ForceSetActiveVessel` for the part's ship: stock's call for the `[` / `]` keys, without Parsek's rules for them. With its focus key held (O), a click runs `HandleCameraFocusSelection`, which makes the part the camera's target.

**What Parsek does.** `EasyVesselSwitchClickPatch` replaces that one call in the mod's method by `EasyVesselSwitch.Switch`, which gives it the gates of `VesselCycleReFlySwitchPatch`: refused for a ship outside a Re-Fly or while vessel switching is locked, then the merge / discard step, which switches by itself, else the mod's own switch with no intent armed. Unlike the keys, which only leave a watch, a click names a ship: in a near watch it ends the watch and then switches, as every Switch To does in a far watch (`design-far-watch.md` 8.5). A click that has a recording to decide is refused, with stock's own message, while the game cannot be saved (under acceleration, in the atmosphere, moving over the ground), as with the keys. The game's `CanSwitchVesselsNear` rule is not read, as the mod never read it. A ghost and a click during a far watch or a Mission Rewatch go to the patches of the stock method, as from any caller. `EasyVesselSwitchFocusPatch` skips the camera click while `HoldsFlightCameraForWatch`.

**When the mod changes.** Both methods are found by name at load. If one is gone, or holds no such call: one warning, and that click works as before.

**Log** (tag `EasyVesselSwitch`): `Easy Vessel Switch found: version=`, `Easy Vessel Switch click targetPid= route= preSwitch= watchEnded=`, `Easy Vessel Switch camera focus skipped`.

**Status:** xUnit-proven (`EasyVesselSwitchPatchTests`), in-game cells `EasyVesselSwitch` (2, FLIGHT, isolated, skip without the mod); lane EVS-1 on `modded-parts`, flown green 2026-12-28 (`2026-12-28_1758`).

## Seamless - camera moves in place of the loading screens
Todos REWATCH-HELD-SCENE-LOAD and SEAMLESS-HELD-SCENE-LOADS, Seamless 1.4.0.0 (S4mpsa, GPL-3.0), read 2026-12-29 from its source; the DLL of its GitHub release was compared with a build of it.

**What was read.** Its prefix on `HighLogic.LoadScene` asks `Transitions.AllowLoadScene`: nearly every load is refused, the camera flies for some seconds with the game clock stopped, and the load is repeated with the `bypass` flag set. Harmony then skips Parsek's own prefix on the refused call, so Parsek is asked on the repeat only. A switch to an unloaded ship in space goes through `Transitions.TakeOverSwitch` (a prefix on `FlightGlobals.setActiveVessel`), which loads the ship in place with no scene load. While the mod is busy it answers a second load itself.

**What Parsek does for any mod that holds a load and repeats it.** The postfix on `HighLogic.LoadScene` sees that a load did not run. A Mission Rewatch waits for the repeat (`design-mission-rewatch.md` 6.1), Quit without saving still follows the save (`NoSaveSceneExit`), and a Fly click keeps its link (`StockActionIntentLoadTie`).

**What goes through at once with Seamless** (`Patches/SeamlessPatches.cs`, a prefix on each of the two methods, asked only while the mod is idle):

| Load | Why it cannot wait |
| --- | --- |
| An exit where Parsek asks Merge / Discard, and the load after the answer | The question would stand behind the mod's picture; after the answer the recording is merged and the ship is still there |
| The flight start and the return of a Mission Rewatch | The save is put aside for the visit |
| The start of a Re-Fly | The game's lists are carried over that one load |
| A switch to a ship that is not loaded: always stock's reload | Parsek closes the recording of the ship that is left for that reload |

All other camera moves stay.

**The map while its camera flies** (todo SEAMLESS-REPLAY-LINES-STAY-ON). On the way out of the Tracking Station the mod switches every `OrbitRendererBase` to draw nothing and hides the canvases, flies the camera, then holds a still picture up while the scene loads and lets it dissolve. Rule for the player: what the game's own lines do, the lines of the replays do. `Display/MapPictureHold.cs` reads the mod's `phase` once per frame (`Seamless.HidesMapLines`):

| The mod's phase | Parsek's flight paths, the replays' orbit lines and icons |
| --- | --- |
| Idle | as ever |
| Depart, Capture, PendingLoad, Arrive, ArriveKsc | off |
| Loading (the still picture is up) | as ever, behind the picture |
| Reveal (it dissolves over the new scene) | in the Tracking Station they come in with it; in any other scene off until the mod is done |

Asked at the three places that draw: the pass in `GhostTrajectoryPolylineRenderer` before the camera renders, `GhostOrbitLinePatch` and `GhostIconPlacementPass`. The plain markers Parsek paints over the screen need nothing: the mod blanks every OnGUI repaint while it hides the interface (`HarmonyHook.BeginGuiPostfix`). The walk that decides the lines runs on, so nothing has to be put back. `PlanetariumRig.Leave` in the mod restores the draw modes it changed; Parsek never writes them while the lines are off.

**When the mod changes.** The two methods and three fields are found by name at load. If one is gone: one warning per method, and the mod works as it does alone. If reading them throws: a warning, and the mod decides, and the replays' lines stay on.

**Log** (tag `Seamless`): `Seamless found: version=`, `Scene load goes through at once, without Seamless's camera move: dest= reason=`, `Ship switch reloads the flight, as without Seamless: targetPid=`; tag `SceneExit`: `Quit without saving held`; tag `GhostMap`: `Map lines off while another mod flies the camera: by= scene= legs= arcs= bridges=`, `Map lines no longer held off: frames= stockStillShown=` (the last must be 0).

**Loads that need nothing.** Discard Re-Fly and Rewind to launch load the Space Center themselves and ask nothing on the way, so the mod may hold and repeat them. The far watch switches only to a loaded ship of its own, which the mod leaves to stock. The switch dialogs of the map open before any load; the answer then takes the reload of the table's last row.

**Status:** xUnit-proven (`SeamlessPatchTests`, `NoSaveSceneExitTests`, `StockActionIntentLoadTieTests`); SML-1 to SML-5 on `modded-seamless` (SML-4: Discard Re-Fly; SML-5: far watch, Rewind to launch) and MRW-11 on steam-mirror flown green 2026-12-29; SML-6 (the map lines) 2026-12-30.

## Loading Screen Manager - pictures and tips while the game starts
Loading Screen Manager 1.2.8.3 (linuxgurugamer, after paulprogart, CC BY-NC-SA), read 2026-12-30 from its source; the DLL of its GitHub release decompiles to the same code. No code in Parsek names it.

**What was read.** The mod is not a second Seamless. It has no Harmony patches and hooks no scene load. It runs in two places:
- **The start.** Its startup addon replaces the lists `LoadingScreen.Instance.loaders` and `Screens` with one entry per picture, between stock's `GameDatabase` and its other loaders. Stock uses `LoadingScreen` only while the game starts (`GameDatabase` starts it, `PartLoader` reads its frame time; decompiled, KSP 1.12.5). The addon removes itself at the main menu.
- **The main menu.** It turns the menu's web link into its settings entry and locks the menu's buttons while that window is open.

**Why nothing had to be built.** The mask between two scenes is another stock class (`LoadingBufferMask`), which the mod leaves alone. Parsek adds no loader and reads none of the two lists. Its line on the main menu is appended to stock's version readout (`VersionReadout`), not to a button. While the main menu is up, the mod makes the window texture of `HighLogic.Skin` opaque, and it stays so for the session; Parsek's windows are drawn from `GUI.skin`.

**With Seamless.** Seamless takes over scene loads, Loading Screen Manager the start; they share nothing.

**Status:** read; lane LSM-1 on `modded-seamless`, green 2026-12-30 (`2026-12-30_2334`). The mod finished its picture list there: its own cfg read `displayTime = 1.68908763` afterwards, which it works out from the number of pictures.

## Haystack Continued - a ship list with its own Go and Terminate
Todo HAYSTACK-LIST-SKIPS-THE-RULES, Haystack Continued 0.5.7.7 (linuxgurugamer, MIT), read 2026-12-28 from its source; the DLL of its GitHub release decompiles to the same code.

**What was read.** The mod has no Harmony patches. Its window, in flight, at the Space Center and in the Tracking Station, lists a copy of `FlightGlobals.Vessels`. In the Tracking Station its Go calls stock's `SpaceTracking.FlyVessel`, which has Parsek's rules. Its save node holds only the ships the player hid from the list.

**What Parsek does** (`HaystackPatches.cs`), each part with the rule of the stock control it stands for:
- **List** (`HaystackList`): leaves out a replay the Tracking Station's own list leaves out (`GhostListHiddenTrackingListPatch.IsListHiddenGhost`) and the far-watch camera, from the rows and from the counts beside the type filters. The game's vessel list is not touched.
- **Go in flight** (`HaystackGo`): the path of Kerbal Engineer's button (`KerbalEngineerSwitch.DecideLive`): refused for another ship in a Re-Fly and in a Mission Rewatch, a replay opens the watch, else the merge / discard step and the switch intent. In a Re-Fly the button is grey for such a ship.
- **Go at the Space Center**: the path of the alarm dialog's Jump (`AlarmJumpSwitchPatch.DecideLive`): refused in a Re-Fly and for a ship a later flight needs, else the intent is armed and the flight takes the ship over with a segment.
- **Terminate** (`HaystackTerminate`): the button is not shown, and a confirm does nothing, for a replay, in a Mission Rewatch, for the player's own ship during a far watch, for another ship in a Re-Fly and for a ship a later flight needs (`ClaimedVesselDisposalGate`).

**A terminate in flight.** Stock has none. The mod repeats the steps of `SpaceTracking.OnVesselDeleteConfirm`: `onVesselTerminated`, the crew's respawn timers, `DestroyImmediate`. A ship of a committed recording gets the `VesselTerminated` row and its recording stays as it is, as from the Tracking Station, also when the running flight continues that mission. A ship the running flight records in the background has its recording closed at that moment (`ParsekFlight.EndTerminatedVessel`, `BackgroundRecorder.EndTerminatedMember`) with the ending of a terminate before a merge: Destroyed, no snapshot, so it is not put back. A ship nobody records leaves no row, as in the Tracking Station. The mod shows no Terminate for the ship being flown.

**When the mod changes.** Every member is found by name and type once; if one is gone: one warning, and what it served works as before.

**Log** (tag `Haystack`): `Haystack found: version= rule=`, `Haystack Go targetPid= route= modSwitches= intentArmed=`, `Haystack Go scene= targetPid= decision=`, `Haystack Terminate confirmed targetPid= scene= refusal= runs=`, `Haystack list: rows= keptOut=`.

**Status:** xUnit-proven (`HaystackPatchesTests`, `TerminatedInFlightTests`), in-game cells `HaystackSpaceCenter` (1) and `Haystack` (3), which skip without the mod; lane PP-132 on `modded-parts`, green 2026-12-28 (2026-12-28_2315).

## Tracking Station Evolved - its own list in the Tracking Station
Tracking Station Evolved 1.0.9.2 (linuxgurugamer, after DMagic's Better Tracking, MIT), read 2026-12-28 from its source; the DLL of its GitHub release decompiles to the same code. No code in Parsek names it.

**Why nothing had to be built.** The mod hides stock's list and builds its own from stock's rows, two frames after `SpaceTracking.buildVesselsList`, and its clicks go through stock's row and stock's buttons. So a replay's row, its absence between two runs of a loop, the click that focuses it, and the holds on Fly, Recover and Terminate arrive in the mod's list by themselves.

**The two frames of a rebuild (the mod's own, with or without Parsek).** Stock destroys its old rows at once and the mod makes its new ones two frames later. In between the mod's rows are blank and a click on one does nothing, with no error. Parsek has the list rebuilt only when a replay enters or leaves it: measured, once in a loop run of 20 s, with one blank frame in 1239. Leaving the Tracking Station inside those two frames logs one `NullReferenceException` from the mod's `WidgetListReset`, whose list is gone; the scene is closing and the next visit makes a new list, so nothing follows from it.

**Known gap.** The mod's eye button does not hide a replay's orbit line, which Parsek sets every frame (todo TRACKING-STATION-EVOLVED-EYE-ON-REPLAYS). The map filter does hide it, with the path Parsek draws (todo MAP-FILTER-LEAVES-REPLAY-LINES).

**Status:** read, with one in-game cell (`TrackingStationEvolved`, skips without the mod); lane PP-133 on `modded-parts`, green 2026-12-28 (2026-12-28_2318).

## Kerbal Alarm Clock - the "Jump to Ship" button
Todo KAC-JUMP-TO-SHIP-SKIPS-GATES, Kerbal Alarm Clock 3.14.2.7 (linuxgurugamer, MIT), read 2026-12-28 from its source and decompiled.

**The one path that skipped the switch rules.** Its alarm window calls `JumpToVessel(ship)`. In flight that stores the ship in the private static `vesselToJumpTo`, and the next `RepeatingWorker` (ten times a second) calls `FlightGlobals.SetActiveVessel`. In any other scene it saves `KACJumpToShip`, loads it and calls `FlightDriver.StartAndFocusVessel(game, index)`, the index taken from the live `FlightGlobals.Vessels`, where each ghost before the ship moves it one place on.

**What Parsek does.** The rules of the stock alarm dialog's Jump. In flight `KerbalAlarmClockSwitchPatch` reads the stored ship at the start of the worker and decides as for Kerbal Engineer: refused for a ship outside a Re-Fly, refused in a Mission Rewatch, a ghost opens the watch, else the merge / discard step and the switch intent; a ship that may not be switched to, or was already, is dropped. Elsewhere `KerbalAlarmClockJumpPatch` refuses a ghost, a ship outside a Re-Fly and a ship held for a later flight, else takes the ghosts off the list and arms the scene's Fly intent. A refused press does nothing, as with the stock controls; the mod's button cannot be greyed.

**When the mod changes.** The static and the two methods are found by name at load. If one is gone: one warning, no patch, and the button skips the rules as before.

**Log** (tag `KerbalAlarmClock`): `Kerbal Alarm Clock found: version=`, `Kerbal Alarm Clock Jump to Ship targetPid= route= modSwitches= intentArmed=` (flight), `... targetPid= scene= decision=` (elsewhere).

**Status:** xUnit-proven (`KerbalAlarmClockSwitchPatchTests`), in-game cell `KerbalAlarmClockSwitch` (1, FLIGHT, skips without the mod); lane KAC-1 on `modded-parts`, live-proven `2026-12-28_1518`.

## Kerbal Alarm Clock - its alarms
Todo DESIGN-REVIEW-2026-12-23 (X1-G3, X1-G4), Kerbal Alarm Clock 3.14.2.7, read 2026-12-30 from its source and its release DLL. The owner's rules of 2026-12-29 for the stock alarms (flight recorder design 14.1 and 14.6.1) hold for the mod's.

**The mod's list.** One static `List<KACAlarm>` (`KerbalAlarmClock.alarms`) for every scene, saved by the scenario module `KerbalAlarmClockScenario` (`KACAlarmListStorage` / `list` / one node for each alarm). An alarm has an id of its own, names its ship by `Vessel.id` (a crew alarm keeps the kerbal's name in that field), and rings once: `Triggered`, then `Actioned`. It stops the warp or pauses the game by its `Actions.Warp`.

**What Parsek does** (`KerbalAlarmClockAlarms`, everything by name).
- A time jump reads the list beside stock's. An alarm set by the real clock (`EarthTime`) has no game time and is left out.
- The three time-travel loads have the live module save itself, and merge that into the loaded game's node: the save's alarms first, one in both as it is now, the live ones after. One whose time is ahead of the landing is armed again.
- The mod deletes a contract alarm whose contract is not in the game (`MonitorContracts`, on by default), also when the timeline brings the contract back later. The merge writes such an alarm as `Raw` with its contract id kept; once a second the hosts look, and it is a `Contract` alarm again when the contract is in the mod's own list.
- When a repeating alarm rings, the mod adds a copy at the next time (`CreateAlarmRepeats`). A copy whose original rings again after the rewind is left out, else the two would go on side by side and double at each rewind. So is the next window of a repeating transfer alarm: the mod looks for one at the window's own time, but stores it a margin earlier, so with a margin it never finds it. The Ap and Pe alarms of a ship all stay, and only the last keeps `RepeatAlarm`: the mod makes the next one only while the ship is in the world, which after a rewind may be later than the first ones ring.
- A ship Parsek put back has a new `Vessel.id`. Its alarm is pointed at it by the same once-a-second look, through `SpawnIdentityMap`.

**When the mod changes.** One warning; its alarms stop no jump, and after a rewind they are those of the save, as before.

**Log** (tag `Alarms`): `live Kerbal Alarm Clock alarms captured:`, `Kerbal Alarm Clock alarms merged: total= saveOnly= both= nowOnly= armedAgain= shipChanged= onContract= repeatsLeftOut= repeatsHandedOn=`, `Kerbal Alarm Clock alarm points at its ship again:`, `... is on its contract again:`. In `[JumpAlarm]` lines its alarms have the id `kac-<id>`.

**Status:** xUnit-proven (`KerbalAlarmClockAlarmsTests`), in-game cell `KerbalAlarmClockJump` (1, SPACECENTER, skips without the mod); lane KAC-2 on `modded-parts`, PASS on its first flight (`2026-12-30_2151`). Unit tests only: contract, repeating and replay-ship alarms, Re-Fly and Discard Re-fly.

## Flight and cockpit mods read on 2026-12-28
Read from their public source after the owner's question; none of them was flown with Parsek except where a lane is named. Nothing of them is copied.

- **Kerbal Alarm Clock 3.14.2.7.** Alarms live in the mod's own scenario module; since 2026-12-30 a rewind keeps them all, see the section above. A ringing alarm drops the time warp, which a replay and a rewatch jump already allow for. Its Jump to Ship button was a gap, see its section above.
- **Kerbal Joint Reinforcement, Continued 3.9.1.0 and Next 4.2.28.** Both add joints between the parts of loaded ships and write nothing to the save. Replays have no parts and get none. An added joint that breaks reaches stock's `PartJoint.OnJointBreak` on the same part, which takes the part off, so the break Parsek records is a real one. For the first moments after a ship loads its parts are held unbreakable. Nothing to build.
- **Docking Port Alignment Indicator 6.13.1.0.** Reads the target and the active ship's ports, never switches ships, and saves only the port's name with the part. It lists ports of loaded ships only, so a replay on the map is a target without ports. Nothing to build.
- **FreeIva 0.2.20.2, RasterPropMonitor 1.1.0.1, Avionics Systems 1.3.7, DE_IVAExtension 1.3.0, Through The Eyes 2.0.4.5.** They change the view and the cabins, not the ship. The hatches of the first two skipped the hold on a kerbal a later flight needs (todo COCKPIT-HATCH-SKIPS-THE-KERBAL-HOLD, fixed); a kerbal floating to a seat in another part is put back in his own when stock's Transfer would refuse him (`CrewFreeIvaSeatPatch`, log tag `ModCrew`: `FreeIva found: version=`; todo FREEIVA-SEAT-MOVES-A-HELD-KERBAL; in-game cell `FreeIvaSeat`, lane CRM-1 on `modded-parts`, green 2026-12-29). FreeIva's release has every name its source has at that tag, and no network, process or native calls; it was not built and compared.
- **Ferram Aerospace Research Continued 0.17.0.13.** Replays follow the recorded path, so its aerodynamics change nothing there. Its parachutes, flaps and spoilers are supported (next two sections).

## Ferram Aerospace Research - parachutes
Ferram's `RealChuteLite.cfg` renames every part's `ModuleParachute` to its own `RealChuteFAR` and keeps the stock config keys (beside RealChute only the chutes RealChute left). The module is RealChute cut down to one canopy, so Parsek reads it as canopy 0 of a RealChute part, by reflection with no reference to the mod (`FerramChuteRead`; `ParachuteProtoModuleRead.IsCanopyModuleName` and `RealChuteLiveRead.IsRealChuteModuleType` name both modules). Recorded events, seeds, the kill of a part under an open canopy, the chute button of the test seam and the save format are RealChute's.

- State. The live one is the public property `DeploymentState` (NONE, STOWED, PREDEPLOYED, DEPLOYED, CUT); its getter throws on a saved word of another language, which reads as "not readable". The saved `depState` is the word shown to the player, translated: English words are read as they are, any other through the mod's public static `stowed` / `predeployed` / `deployed` / `cut`. A word neither knows is logged (`Ferram parachute state '...'`) and left unread.
- Descent. Force is density x speed^2 x area / 2000 with a drag coefficient of 1, the same units as RealChute's areas. In `DragDeployment` the DIAMETER grows evenly, from nothing to `preDeployedDiameter` over `1 / semiDeploymentSpeed` seconds, then to `deployedDiameter` over `1 / deploymentSpeed` once the ship is at or under `deployAltitude` above the ground. Parsek takes how far a canopy has opened from `currentArea`, which is saved. The diameters and speeds are not saved: `ChuteCalculator` works the diameters out from the drag cubes at the main menu and writes them into the part prefab, where an unloaded part's are read.
- Ghosts. Names, clips and speeds come from the prefab's module, a clip taking `1 / speed` seconds whatever its length. The canopy points where RealChute's does (`FollowDragDirection`, `invertCanopy` false = RealChute's `reverseOrientation`), with no tilt, rescale or texture of its own; the wobble is not drawn, as with stock.
- kRPC 0.5.4 knows `ModuleParachute` and `RealChuteModule` only, so a test mission sees no chute on this install: its lanes press the button by the seam.

**Status:** read from the mod's source at tag v0.17.0.13_testing (GPL-3.0, nothing copied); xUnit over stand-in types (`FerramChuteTests`). Harness install `modded-ferram`: lanes FERR-1 (`2026-12-28_1652`), FERR-2 (`2026-12-28_1635`) and PP-88 (`2026-12-28_1627`) live-proven.

## Ferram Aerospace Research - flaps, spoilers, steering and cargo bays
Ferram's configs give the stock control surfaces, and any mod part that ships such a config, its own `FARControllableSurface` in the place of `ModuleControlSurface` (propeller and rotor blades keep the stock module). It is a control surface, a flap (three steps) or a spoiler (out with the brakes) as the player sets it. Read by reflection, no reference to the mod.

- Recorded. The private property `AoAdesiredFlap`, in degrees: `maxdeflectFlap * side * flapDeflectionLevel / 3` for a flap, `maxdeflectFlap * side` for a spoiler while its public `brake` is on. Ferram works the side out from the ship's reference transform and does not save it, so the target is taken and not the step. Each new target is one `ModulePoseSet` event. The value is worked out in the module's first physics tick; a recording that starts before it (`justStarted`) has the module work it out by its own two methods, which move nothing.
- Drawn. `DeflectionAnimation` turns `transformName` by `ctrlSurfFrac` of the angle about its own X, the negative way, or the positive way where that X points against the part's (`flipAxis`). The speed is even: `maxdeflectFlap` over `timeConstantFlap` (10 s) or `timeConstantSpoiler` (0.75 s), read from the mod's static properties, which its settings can change.
- Steering. Not recorded, as with stock. The ghost's surfaces turn with the ghost's own turning, within `maxdeflect * ctrlSurfFrac` and for the axes whose saved share is not 0, on top of where the flap stands.
- Cargo bays. `_FARPartModule.cfg` removes `ModuleCargoBay` from every part, so the recorder writes the bay's clip as a plain animation. The two kinds of event disagree for a bay with `closedPosition = 1` (Mk2, Mk3). `ResolveRecordedCargoBay` reads from the recorded part which kind it holds: Ferram's `GeometryPartModule` without a `ModuleCargoBay` means recorded with Ferram.
- Firespitter's `FSwing` sets its own `FARActive` with Ferram installed and moves nothing; the recorder leaves it out.

**Status:** read from the mod's source at tag v0.17.0.13_testing (GPL-3.0, nothing copied); xUnit over stand-in types (`FerramSurfaceTests`, `CargoBaySecondDoorTests`). In-game cells `ModPartPoses` (3); lane PP-90 on `modded-ferram`, live-proven `2026-12-28_1629`: all fifteen surfaces the same as the real ones, as flap and as spoiler.

## JadeOfMaar's part packs (read on 2026-12-28)
Read from the public repositories of github.com/JadeOfMaar after the owner's question on Mk2 Lobes and Moldavite Machines. All are config and model packs; only Kipard Skylon brings a plugin. The downloads of Mk2 Lobes, Moldavite Machines, Tea Kettle RCS, Impulse Party, Psi Wedge, KARE, Measurizer, Plume Party and Kipard Skylon were listed: no other program file in them. Nothing is copied. The owner said yes the same day to Mk2 Lobes, Moldavite Machines, Tea Kettle RCS and Impulse Party (part plan section 11); they are on the install `modded-sterling` with lanes PP-109 to PP-111, green 2026-12-29 after two fixes (todo ~~JADEOFMAAR-PACKS~~). The author's Sterling Systems, KARE and Rational Resources Parts have work of their own (part plan section 9).

| Pack (version, KSP) | Parts | What replays show |
| --- | --- | --- |
| Mk2 Lobes 0.9.6 (1.12.5) | 16: Mk2 fuselage halves, a strutjet, two VTOL engines | Everything: stock modules and B9PartSwitch shapes. The strutjet's intake follows the engine mode, a clip like the ones Parsek already drives. Waterfall plumes only with Stock Waterfall Effects. The thruster block has no puffs, in the game either: its effect models are missing from the zip |
| Moldavite Machines 1.5.1 (1.12.5) | 14: greenhouses, algae farms, bioreactors, supply tanks for life support mods | The parts, sizes, rim shapes, capsule colours and the lights; the grey rims, and the coloured bands that mark what a supply tank holds, whose colours are given by name (`GhostB9Subtypes.TryNamedColor`). A tank's contents can be switched in flight; a replay keeps the bands of the start of the recording. Supplies and kerbal timers belong to the life support mod and its known rewind limit |
| Tea Kettle RCS 1.4 (1.12.5) | 2 thruster blocks | Everything: stock RCS, its nozzle glow, Waterfall plumes |
| Impulse Party 0.6.1 (1.12.5) | 22, and 10 parts for warp drives that stay hidden without Blueshift | Without Wild Blue's Blueshift and Flying Saucers, everything: engines in the chosen colour, glows, opening shields, scoops with both their choices. In the game an engine also shows the colours that are not chosen, even when it is off, which is the mod's own fault; a replay shows only the effects the engine plays. The glow and pulse of a running power core or scoop are colour clips, played since PR 3945; with ReStock installed they are ReStock's converter animation, played too. With Blueshift see below; Flying Saucers swaps the engines for its own modules (`WBIGraviticEngine`), not followed |
| Measurizer 1.1 (1.12.2) | 8 rulers and compasses for the editor | Everything: stock animations with a slider and B9PartSwitch shapes |
| Psi Wedge 0.9.6 (1.12.5) | 27 wedges for Universal Storage 2 racks | The shapes, bays, panels and lamps. Its laboratory science: "Mk-33, MOLE, Pathfinder and the Wild Blue plugins" above |
| Plume Party 0.6.2 | particle plumes for other packs and stock engines | Everything: stock `MODEL_MULTI_PARTICLE` and `PREFAB_PARTICLE` effects |

- **Older packs**, last changed 2018 to 2022 for KSP 1.11 or older: Airline Kuisine, Deep Sky Core, Thor Tech, SABR3, The Spice, Kipard Skylon, Panel Party. Their looks come from stock modules, B9PartSwitch and (Deep Sky Core, Kipard Skylon) `ModuleB9AnimateIntake`, all of which Parsek follows; Thor Tech's propellers turn with Firespitter or a Wild Blue module, also followed. Not followed: the three drives of The Spice (`WBIGraviticEngine`, `USI_ModuleWarpEngine`, `FTLDriveModule`), as with Blueshift below. Not checked on KSP 1.12.5. Kipard Skylon's zip holds B9AnimationModules 1.6.0; take that plugin's own 1.7.0 release instead. B9 HX Reconfig and Endurance Reconfig only change other packs.
- **Blueshift** (Wild Blue's warp drive, optional for Impulse Party) moves the ship with `Vessel.SetPosition` instead of thrust (`WBIWarpEngine`). That is the kind of drive Parsek does not follow, as with the other warp drives; its coils and generator effects (`WBIAnimatedTexture`, `WBIModuleGeneratorFX`) are not drawn either. Not supported.
- **Rational Resources** 3.9 changes where resources are found and adds converters by config; mining and refining stay stock's modules. With Community Resource Pack it gives every intake in the game a second gas, `IntakeAtm`, which a supply route does not take for cargo (~~ROUTE-COUNTS-INTAKE-ATMOSPHERE-AS-CARGO~~). KARE does it to its own intakes, and Mk2 Expansion and Near Future Aeronautics, both supported, to every intake.
- **Looks from Shabby and Resurfaced.** Mk2 Lobes, Moldavite Machines, KARE and Rational Resources Parts carry materials for them, used only when Resurfaced is installed.
- **Space center packs** (KSC Extended, KSC Harbor, KSC NKC, Kosmodrome) hold Kerbal Konstructs sites only. KSC Extended is the site pack the launch site plan names for measuring.

## DeepFreeze - frozen kerbals
DeepFreeze Updated 1.33.0.3 (linuxgurugamer, after JPLRepo's original; CC-BY-NC-SA 4.0) adds freezer parts that take a kerbal out of his seat and keep him outside the crew lists. Read, nothing copied.

- Supported since 1.0.7: a frozen kerbal counts as aboard his ship, the ship comes back with him still frozen, and a ship Parsek removes harms nobody frozen in it. Rules, code and limits: `design-frozen-kerbals.md`; lane FRZ-1 on `modded-cryo`, flown green 2026-12-28.
- A thaw is not booked as a rescue (todo DEEPFREEZE-THAW-READS-AS-A-RESCUE).
- Replays are left alone: they carry no freezer module, and the mod knows its ships by their guid.
- It needs BackgroundResources, which CKAN lists for KSP 1.8 at most; the DLL comes with the TAC Life Support release.

**Status:** read from the public source; both plugins in the GitHub release were compared with a build of that source and are the same code. Not flown.

## Losket - scorch, soot and dust on parts (read on 2026-12-28)
Read from its public source (Wylgrif/Losket, MIT, version 1.2.4 of 2026-12-25) after the owner's question. Not every file was read in full: its windows, storms, ground, hull and heat shield tile code were only searched. The GitHub release zip is the file CKAN lists (same sha256) and holds one DLL, one shader bundle, configs and textures. The DLL is the code of the tagged source (built, decompiled and compared; only the version stamp differs) and the configs have the same text. The bundle holds the source's four shaders with the same settings and passes; their compiled code was not compared. Support was built the same day, after the owner's "Yes, all three marks".

- **What it does.** It adds three modules to every part but kerbals, asteroids and comets: reentry scorch, engine soot and dust. Each keeps its totals with the part and draws them with an extra see-through copy of the part's mesh and a shader of its own. It needs only ModuleManager.
- **No clash found.** No Harmony patches and no network use. It writes no files but its own style presets, and works on the parts of loaded ships only, so it leaves replays alone. Dust lowers what a real solar panel makes, which changes nothing Parsek writes down that was found.
- **How replays show the marks.** Nothing new is recorded. A recording keeps each part's `MODULE` nodes in the ships it saves: at its start, at its end, and at the start of every piece that came off or docked on the way. Those are the fixed points (`GhostMarkPlan`), so flights recorded earlier with the mod show marks too. In between, `GhostMarkPath` reads when they were laid down off the recorded flight: scorch by the mod's own heating formula, soot by the time the engines burned, dust by the time they burned under 100 m above the ground, without the stand on the pad. All pieces of one row are read as one flight. A mark hangs on the replay's time alone, so a loop, a jump and a rewatch start clean again.
- **The mod draws them.** `LosketBinding` calls the installed version's own overlay (`LosketOverlayRig`) by name on the ghost's meshes, so nothing of it is copied. When a version lacks a member, ghosts stay clean with one warning. The marks are children of the hull meshes and go with their stage. `GhostMarks` sets the shader's flow direction and rest pose in the part's own axes, so a turning ghost costs nothing.
- **The limits.** Nothing is drawn beyond 2.5 km, at the Space Center or in the Tracking Station; real ships show no marks there either. A ship that was destroyed or not kept has no end ship: its scorch comes from the formula at the mod's normal rate, soot and dust stay as last known. Marks an engineer or the weather took off go at the next saved ship, not at their real moment. A start ship that is a copy of the end ship (old recordings) is told by the heat and burn time of the flight between and starts clean. On a moving mesh (a door, a flap) the marks keep the place they had when they were last set, and a fairing built in flight has none. On a looped flight to another planet whose arrival is moved in time, marks laid down at the arrival come that much late.
- **Career, by reading.** Rewind and Re-Fly load a save, and the marks are in it. A ship Parsek puts back at the end of a recording comes from the end snapshot, with its marks. The mod itself cleans a ship on the pad (except scorch painted in the editor), and says recovery cleans too.
- **Recordings get bigger with the mod installed, supported or not.** Estimated with made-up values in the snapshots of two test ships: about 40 bytes for a clean part and 300 for a part with all three marks. A snapshot of 68 parts went from 17 KB to 20 KB clean and 38 KB fully marked.

**Status:** built 2026-12-28 on version 1.2.4, unit tests (`GhostMarkTests`); LIVE-PROVEN 2026-12-29 by lane PP-151 (`modded-realchute`, `2026-12-29_1215`): ship and ghost have the same marks to the pixel, and 300 growing marks on five ghosts cost under 0.4 ms a frame.

## Contrails - vapour trails behind jets (read on 2026-12-29)
Read whole from its public source (AMAYORI-git/Contrails, MIT, commit fe279f1 of the plugin that calls itself 1.5). Built on the owner's go of 2026-12-29.

- **What it does.** Its part patch adds `ModuleContrail` to every part with an engine. In flight the module decides which engines burn air (an intake-air propellant, or an Advanced Jet Engine module that uses oxygen) and measures the width of each nozzle. Between 8 and 13 km (its settings) each running nozzle leaves a trail that lives 50 s (the look `arcade`) or 120 s (`realistic`). One manager in the flight scene rebuilds the mesh of all trails once in every drawn frame. A rocket engine leaves none, on the real ship and on the replay.
- **No clash found.** No Harmony patches, no network use, and the only file it writes is its own `settings.cfg`. It looks at real parts only, so it leaves replays alone, and a replay had no trail.
- **How replays get trails.** Nothing new is recorded, so flights recorded earlier have them too. `ContrailsBinding` calls the installed version by name: it reads the mod's settings, makes the mod's own trail objects and adds points to them. The mod draws them, with its look, life and shadow. Parsek decides which replays have one and when a trail ends: design `design-part-ghost-parity.md` G.7 "Contrails behind replayed jets". When a version lacks a member, replays leave no trails, with one warning.
- **The limits.** The replay watched first, with all of its nozzles, then the nearest others while places are left: 4 nozzles in all in the look `arcade`, 1 in `realistic`, whose trails have more points. The reason is the mod's own drawing: every frame it rebuilds every trail, which took about 1 ms for each full `arcade` trail and 3 ms for each `realistic` one on the owner's PC (2026-12-30), and a frame at 60 fps has 16.7 ms. A real plane costs the same. In flight only, as the mod itself, and only where the replay is drawn with its effects. After a jump or a loop's restart the old trail fades by itself and a new one starts. The height band and the look are today's settings of the mod, not those of the day of the flight.
- **The mod's toolbar window** (ContrailsUI) needs two more mods and is not on the test install.

**Status:** built 2026-12-30, unit tests (`GhostContrailsTests`); LIVE-PROVEN 2026-12-30 by lane PP-164 (`modded-planes`, `2026-12-30_1401`).

## Crew Light (read on 2026-12-28)
Read from its public source (linuxgurugamer/CrewLight, MIT) in 1.20.1.2 after the owner's question. The code in the GitHub release is the code in the repository (decompiled and compared with a build of the source). Not flown with Parsek. Nothing to build for the mod itself.

- **What it does.** It switches lights by itself: a crewed part's when a kerbal moves in or out, lamps outside the light action group at sunset and sunrise, a lamp with its motion detector on when a kerbal comes near, the helmet lamp when a kerbal steps out in the dark. A ship met at 200 m blinks a Morse greeting. It uses the stock switches (`ModuleLight.LightsOn` / `LightsOff`, `ModuleColorChanger.ToggleEvent`, `ModuleAnimateGeneric.Toggle` for a mod part's lamp clip), so Parsek records the result as if the player had done it.
- **Replays** show lamps, helmet lamps and cabin lights as they were, on the ship being flown and on another ship nearby (its cabin lights since 2026-12-29, todo CABIN-LIGHTS-OF-THE-OTHER-SHIP).
- **Replayed ships are left alone.** The mod acts on loaded ships and their parts. A ghost has neither, and Parsek never loads a map marker's vessel. Its motion detector looks for real kerbals only.
- **Parsek does not take a light for an action** on stock parts: a light starts no recording after a switch, does not keep an idle visit and claims no ship. The same holds for a part whose light is an animation (`ModuleAnimateGeneric`), of any mod: `LightOnlyClips` plays the clip on a copy of the model, and one that moves nothing and changes a glow or a lamp is a light (Station Science's four lab parts, Lithobrake's lander cockpit and its two octagonal bays among them). A screen whose clip only slides a texture still counts as an action (todo ANIMATED-LIGHT-COUNTS-AS-AN-ACTION).
- **What a player can notice.** The greeting is ten flashes in about 35 seconds. If the ship greeting belongs to the flight being recorded, that is about 22 events for each lamp and about 20 rows in the Log. A light that goes on late in a quiet stretch keeps that stretch on the replay, as a light switched by hand does. After a far watch the player's own ship can blink the greeting once: it loads again 300 m from the camera's vessel, which the mod takes for the player's ship (read from the code). The Morse setting turns it off.

## KRASH (practice flights, read on 2026-12-28)
Read from its public source (github.com/linuxgurugamer/KRASH e208075, version 0.5.34.2, for KSP 1.12, MIT with GPL parts; needs ToolbarController and ClickThroughBlocker) after the owner's question. The DLL in the GitHub release, decompiled, holds the names and texts of that source and nothing more, and the zip has the checksum CKAN lists. No Harmony, no network, no writes outside its own settings, the save folder and `Ships/krash_temp.craft`.

**Supported since 1.0.7** (owner go 2026-12-28; todo KRASH-PRACTICE-JOINS-THE-TIMELINE; rules in `design-teleport-test-mode.md` section 14; lane KRASH-1). Parsek is off from the practice's launch to its end, the timeline then is as it was, and only KRASH's price stays.

- **What it does.** Simulate in the VAB or SPH saves the game as `KRASHRevert`, sets `shelterSimulationActive` in its scenario module `KRASHPersistent`, pays the ship's price in, and launches as stock does (`FlightDriver.StartWithNewLaunch`). A few frames later it can put the ship in an orbit or above a landing place (`SetShipOrbit`). Its own pause menu ends the practice: Terminate loads `KRASHRevert`, writes it over `persistent` and starts it in the editor. A Restart is stock's revert to launch.
- **How Parsek knows.** It reads `shelterSimulationActive` in the loaded game's `KRASHPersistent` node, by name. The mark goes into every save made in the practice. The load that ends it is an unmarked save of the same folder, read cold. Before 1.0.7 that load was one Parsek did not know ("An unannounced load" above), so the practice stayed on the timeline.
- **Money.** The ship's price that KRASH pays in (`TransactionReasons.Any`) goes with the practice. KRASH takes its own price only when the funds after the return equal the funds before it to the last digit, so Parsek applies nothing in between; the price is filed as `KRASH: practice flight`, one cost for each practice.
- **A quit or a crash in the middle.** KRASH puts its save back at the next Space Center it sees and has lost its price by then, so the practice is free. That is the mod's own way.
- **When KRASH's own save is gone** (`KRASHRevert.sfs` deleted, or the mod removed in the middle of a practice), nothing ends the practice. Parsek stays off in that save and says to load one from before the practice.
- **Not together with a Re-Fly or a Rewatch.** A practice starts from the editor only, where neither is open.

## Kaboom! (read on 2027-01-01)
Read from its public source (github.com/zer0Kerbal/Kaboom, tag 1.4.2.0-release of December 2022, GPL-2.0 with GPL-3.0 welding code) after the owner's question. CKAN lists 1.4.0.1, whose welding code is the same but for one null check. The finished zips are on SpaceDock and CurseForge alone, so the test install carries our own build of the source. No Harmony, no network, no files of its own.

**Supported since 1.0.7** (owner go 2027-01-01; todo KABOOM-GLUE-HIDES-HALF-THE-SHIP; lane PP-195, green 2027-01-01).

- **What it does.** `ModuleKaboom` sits on every part: a button and an action group blow the part up, at once or after up to 30 s. It saves only the delay and whether its glue is on.
- **Without glue** it calls stock's `Part.explode`. Recorded and replayed like any part that explodes; nothing was needed.
- **With glue** the parts on both sides are joined and the gap closes (`Welding.PerformWeld`, a copy of Konstruction's weld). Recording and replay: `docs/dev/dock-undock-recording-structure.md` 2.3. The mod's method is patched by name (`Patches/KaboomWeldPatch.cs`); with another version whose names differ, the main menu notice says that flight recording may miss it. The mod refuses the root part, and a part that is not held between exactly two others.
- **As the only act of a visit.** A part blown up on a parked ship of a saved flight is a change, so the visit is kept (`SwitchSegmentNoOpClassifier`).
- **Limit.** Pressed from outside, by a kerbal or a ship close by, on a parked ship that is not being recorded, the glue leaves no note on that ship's own timeline, as with Konstruction (`RecordedShipDamage.SkipReason`).

## Kerbal OverEngineering (read on 2026-12-28)
Read in version 0.18.5 (rockmeowstar/KSP_koe, MIT with a GPL-3.0 part) after the owner's question. A performance mod for KSP 1.12.5: faster loading, less memory, faster flight physics. The source was read, the shipped DLLs were decompiled and compared with it, and nothing of it was run or flown with Parsek. **Not recommended for now, not supported; its one clash with replays is fixed on Parsek's side.**

- **Source.** The release zip is the repository's `GameData`, file for file (796 files), but the DLLs in it are the author's own builds and the release script only packs them. Several hold code that is nowhere in the repository, on any branch or in its history: `SOE.FlightPasses.dll` (the replacement of the flight physics: drag, lift, heat, mass), `KOE.ResourceCompatibility.dll`, `SoeFarTextureAdmission.dll`, `KOE.PotatoFxaa.dll` with the native `KoeEpicFxaa.dll`, the native `SoeParticleBatch.dll`, and parts of others. They can only be read by decompiling, the native ones hardly at all.
- **Safety.** No sign of harm in what could be read: no network use, no registry writes, saves are not rewritten. It hooks Direct3D and the Unity player in memory. It writes to its own folder and to `KOE-cache` in the KSP folder; deleting both undoes it. The separate launcher starts a second, slimmed copy of KSP (`KOE-cache/player`, hard links to the game's files and links to the save folders) and refuses to start with any other mod installed, so it never runs with Parsek.
- **Everything is on by default.** Most patches check the exact stock method first and stay off when another mod patches it.
- **The clash, fixed 2026-12-29: replayed ships lost their paint** (todo KOE-STRIPS-GHOST-PART-TEXTURES). Five seconds into a flight it unloads the textures of stock parts that are on no ship in the game. It puts them back when stock loads a part, but a ghost is built straight from the part's prefab, so nothing put them back. The option menu has no switch for it. Parsek now notes at the first main menu which texture belongs in which slot of every part (`Ghost/EmptiedPartTextures.cs`, only with the mod loaded), and asks the game database for the missing ones by name before a ghost takes a part's materials; that request is what KOE listens to. Proven with a stand-in (lane PP-169, green 2026-12-29), never with the mod itself.
- **It turns BurstPQS off** for the session when both are installed.
- **No clash found by reading** in the rest. The floating origin is the only stock method both patch: Parsek's postfix makes that KOE feature stay off. Its fast save reader takes `.sfs` files only and hands what it does not know to stock; it was not compared with stock's on Parsek saves. Ghosts have no flight physics; a recording holds the flight as KOE's physics flew it. Its Waterfall, Firefly and Parallax parts act on those mods' own objects.

What full support would take: an install with KOE and flights on it, in flight and at the Space Center. To look at again if the author publishes the missing source.

## Kerbal Memorial (read on 2026-12-28)

Kerbal Memorial 0.1.0.100 (linuxgurugamer, CC BY-NC-SA 4.0; needs ClickThroughBlocker, ToolbarController and SpaceTuxLibrary; CKAN also names ModuleManager). Read from its source, which compiles against KSP 1.12.5; the published download was not compared with it. Not flown with Parsek. No support is built.

- It keeps a list of dead and missing kerbals in the save, from stock's crew events and a look at the roster every second. Its wall, statistics and accident signs read that list.
- **Replays:** a replayed crash fires no stock death or explosion event, so it adds no name.
- **Rewind:** a rewind to before a death takes the entry away with the save. Parsek changes no kerbal's roster status when the clock passes the death again (`KerbalsModule.ApplyToRoster`, owner ruling S8), so the name does not come back: the wall and the days since the last accident miss it. Parsek's own Kerbals window still has the death.
- **"Keep deaths across reverts"** (off by default) copies entries to a file outside the save, which no rewind touches. A death undone by a rewind or a Re-Fly stays there, and dying again adds a second entry. Leave it off.
- **Re-Fly:** undoing a death removes its entry. A Re-Fly beside a crewed ship no longer lists that ship's kerbals as missing (REFLY-STRANDED-CREW-CAN-DIE, fixed 2026-12-28).
- **Windows:** its plaques hold stock's Flight Results back until they are closed. Parsek's merge dialog comes after Flight Results, at the scene change.
- **Space Center signs and walls** are solid in flight. A ship whose recording ends on the same spot could come back inside one (rare; the spawn check looks only for ships).
- **What support would take:** an `IModProgressAdapter` (as for SCANsat and ResearchBodies) that puts each entry back on its date, filed under its flight so that a Re-Fly that replaces the flight takes it along.

## Resurfaced and Technicolor (read on 2026-12-28)
Read from the public source (Tantares/Resurfaced, GPL-3.0, release v1.3 of 2025-05-25) after the owner's question. Technicolor's paint is supported on replays (todo TECHNICOLOR-PAINT-ON-REPLAYS), flown in lanes PP-113 and PP-114 on 2026-12-29.

- **Two mods in one zip.** Resurfaced is two shader bundles and one config: metal and paint materials other mods can ask for. Technicolor is a paint tool for the editor. It needs Shabby (so Harmony), which Deferred needs too.
- **What was checked.** The GitHub zip is the file CKAN lists (same sha256). The shipped `Technicolor.dll` is the one in the repository's v1.3 tag; it was decompiled, its method list compared with the source and its paint code read beside it: no difference found, and no network use or file writes. The compiled shader bundles cannot be compared with their source.
- **CKAN installs the shaders only**, not Technicolor. By hand, leave out `Technicolor/Plugins/0Harmony.dll`: it is a second copy of Harmony, and HarmonyKSP then warns about multiple installations at every start. Take the release, not the repository's `GameData`: the newer DLL there calls code that Shabby 0.4.2 does not have.
- **Alone it changes nothing the player sees.** Only parts whose mod names its shaders use them, for example MirrorShields, Boring Crew Services, Big Blue Refilled, and newer builds of Tantares and Bluedog Design Bureau. Stock and ReStock parts get them, and the paint tool, from ReStockPBR (next section).
- **Replays: the materials are right.** They sit on the part's model, and a ghost takes the prefab's materials. The shaders keep stock's names for tint and glow (`_Color`, `_EmissiveColor`).
- **Replays: the chosen paint** is drawn since 1.0.7, below. Technicolor puts the colours on the real part's renderers from its part module (a property block, every frame), which a ghost does not have.
- **Real ships keep their paint**, also ones Parsek spawns: it is saved with the part, and so in every recording made with the mod.
- **Deferred** is recommended by the author, and required by ReStockPBR. Textures Unlimited can be installed beside it as long as no part gets both.

**How a ghost gets the paint** (`TechnicolorPaint`, `GhostPaintStore.SharedCopy`). Everything is read from the part's saved `ModuleTechnicolor` and the install's configs; no call goes into the mod. Painting is editor only, so nothing is recorded, and older recordings made with the mod gain their paint. Each mesh of a zone gets the zone's ten `_TC1*` / `_TC2*` values on its material: on a copy shared by every ghost with that material and look, or, where a B9PartSwitch or variant rule made a material for this ghost, on that one. It goes on after those rules and before lamps, heat glow, reentry and Losket's marks, each of which copies the painted material. A painted ghost costs nothing per frame.

**Which colours**, as the mod reads them (source of 1.3: `ModuleTechnicolor`, `ColorZone`, `ZoneLibrary`, `SwatchLibrary`, `ParsedMultiColor`):

- A saved zone wears its saved pair; a colour the install does not have is the plain white one (named `default`).
- A zone without saved data (a flight from before the mod) wears the pair of the part's config. A name the install does not have there gives the zone's default, and that is plain white too: the mod reads the keys `DefaultPrimarySwatchName` / `DefaultSecondarySwatchName`, its own `TechnicolorZones.cfg` writes them without `Name`. ReStockPBR's `porkjetwhite`, `basicMetal` and `parachuteBlue` are such names, so those parts are white on real ships and on replays.
- A zone name the install does not define is left out; a part left without any has one zone over all its meshes.
- Where two zones name one mesh (only the dish of one ReStockPBR antenna) the later one shows.
- A `#hex` colour comes out magenta, since the mod drops what it read. No shipped colour is written so.

**Fairing panels.** The mod replaces the panels' materials when the flight starts, with its own fairing shader, the pictures of the part's `FAIRING_TEXTURES` and the colours of the zone `shrouds`. The ghost makes the same material (`TechnicolorPaint.NewPanelMaterial`), one per look. Without the shader the panels keep the stock look and `TechnicolorPaint failed` is logged.

**Status:** xUnit (`TechnicolorPaintTests`): which zone, colour and mesh, and the sweep's painted case. In the game: lanes PP-113 (pictures beside real parts) and PP-114 (a painted ship that stages twice, and its Mission Rewatch) on the install `modded-pbr`, both green on 2026-12-29 (2026-12-29_1857, 2026-12-29_1854).

## ReStockPBR (read on 2026-12-28)
ReStockPBR (Nertea and Kavaeric, github.com/PorktoberRevolution/ReStockPBR) gives most stock and ReStock parts new metal-and-paint surfaces and lets the player paint them with Technicolor. Newest release 0.0.6 of 2025-06-26, called an alpha by its authors, the repository quiet since 2025-07-06. Not on CKAN. The owner asked for support on 2026-12-28 (todo TECHNICOLOR-PAINT-ON-REPLAYS); it is supported, and tested against 0.0.6 only (PP-113 and PP-114, 2026-12-29).

- **No code of its own.** Configs (MIT), models and pictures (all rights reserved; Parsek ships none of them). The part configs in the 0.0.6 zip are those of its tag, text for text. The download is 341 MB, about 1.1 GB on disk, and ReStock's own pictures stay loaded beside it, so the game needs more memory.
- **Needs** ReStock 1.5.1, ModuleManager, Shabby 0.4.1, Deferred 1.2.6 and Resurfaced with Technicolor 1.3, or newer. It goes on top of ReStock and replaces nothing of its files. ReStockPlus is optional.
- **Its zip also carries test builds of Shabby (0.4.3) and Technicolor, and a second `0Harmony.dll`.** Their method names match the public source (Shabby's `mpb` branch, Resurfaced at b1ade18). Shabby's test build changes how stock parts are highlighted and tinted by heat. The mod's issue 99 reports that StageRecovery fails to start with it and works with the released Shabby.
- **Use the released ones instead:** from the zip take only `ReStockPBR` and `ReStockPlusPBR`, with Shabby 0.4.2 from CKAN and Technicolor from Resurfaced v1.3 (without its `0Harmony.dll`). This is enough: its readme asks for no more, and every paint zone and colour name its configs use is the same in both Technicolor versions. The test install `modded-pbr` is made this way, and the game runs with it.
- **Open reports of the mod itself:** radiators lose their paint in flight (96), lamp glow does not work with painted parts (15; seen in PP-113, below), Ferram (85), decouplers that do not decouple (101; its text could not be read; a radial and a stack decoupler of PP-114 both parted). These are about real ships and not for Parsek to fix.
- **What it changes on parts:** 475 configs that change a part and 19 new parts. A paint module on 477; new models; 233 of the changes remove a part's stock variant module and most add one with other variant names. A ship saved before the mod was installed can show another variant, as the authors warn, and so can its replay: a ghost then takes the variant stock's own load takes (`MatchVariantNode`). Cargo bay animations have new names, which ghosts read from the installed part. Fuel lines and struts stretch two more pictures, by the key ghosts already read (`stretchTextures`).
- **Replays:** new models and surfaces come with the installed part, the paint as in the section above.

**What PP-113 showed** (2026-12-29_1857, 1,400 cases, real part beside its ghost). 1,358 look alike. The paint is right on all the others too; they differ for these reasons:

- **Lamps are lit on the replay and dark on the real part** (batteries, fuel cell, science boxes, the radial APU, HECS2; the glowing core in the nozzle of the RE-I2 likewise). Technicolor 1.3 and 1.3.1 rewrite the property block of every painted mesh each frame, put `_EmissiveColor` there as black when nothing else set it, and drop every other value, such as the core's `_TintColor` (`ModuleTechnicolor.RefreshMPB`, `PartZoneData.Apply`). The newer Technicolor in the repository and in ReStockPBR's own zip does not do that. So the replay shows what the mod means to show, and Parsek does not copy the fault.
- **Two surfaces of the mod's model in the same place**: the rings under the stock fairings, the white 5 m adapters, the yellow and white 1.875 m separator. Which one shows is up to the order the game draws them in, and can differ between any two copies of the part.
- **Wheels and landing gear** stand a little differently on their springs, as without the mod (PP-142).
- **Four adapters** (the three 2.5 m multi-adapters, the slanted Mk3 one) read `skin-mismatch`: the variant they come in hides every painted mesh, so there is no paint to find. The pictures are the same.
- **Not judged:** the Twitch (ReStock asks for a mask that ReStockPBR's model does not have; the pictures are the same), a fairing in another colour variant (the mod removes them), and an interstage fairing, where the game's own `Part.decouple` threw on the real part before there was anything to compare. The same case works on stock and ReStock; the cause was not traced.

## MirrorShields (read on 2026-12-28)
MirrorShields 1.3 (Lonelykermit, GPL-3.0) is one part: a mirror in five shapes with a choice of pattern, frame and tint. Read from its public repository after the owner's question. Not flown with Parsek.

- **No code.** One config, one model, three pictures. It needs Resurfaced (with Shabby), B9PartSwitch and ModuleManager. CKAN downloads it from SpaceDock; that zip was not opened, but its unpacked size on CKAN is that of the repository's files to the byte. The folder `GameData/MirrorShields` of the GitHub tag 1.3 is the whole mod.
- **Replays, by reading: nothing to build.** The mirror is the model's own material, which a ghost takes over. Shape, pattern, frame and tint are B9PartSwitch choices made with `transform` lists and `scaleOffset`, both of which ghosts already follow (`GhostB9Subtypes`).
- **Reflections** come from the game's reflection box, 500 m wide in stock (`FlightReflectionProbe`, decompiled). It hangs on the camera's pivot (`FlightCamera`), so it goes along to a watched replay. A mirror more than about 250 m from what the camera follows can lose them, a real one as well as a replayed one.

## StageRecovery - recovered stages end Recovered
StageRecovery (linuxgurugamer, assembly `StageRecovery`) listens on `onVesselWillDestroy`. When KSP deletes an unloaded stage in the home body's atmosphere (or StageRecovery pre-recovers a crewed one and then calls `Vessel.Die`), it pays the stage's value with `Funding.AddFunds(..., TransactionReasons.VesselRecovery)`, returns its crew to the roster and fires `onVesselRecovered(protoVessel, false)`, all before the vessel is gone.

Parsek detects the mod by loaded assembly name only (`StageRecoveryCompat.IsStageRecoveryLoaded`, no reference). With it loaded, a FLIGHT recovery of a vessel this flight's tree records in the background is noted, and the deferred destruction check that follows ends that recording Recovered at the recovery UT (crew recovered, no predicted fall, no spawn, no Re-Fly offer). StageRecovery empties the stage's crew before it fires the event, so the recovered crew are read from the recording's end snapshot, else its start snapshot (`StageRecoveryCompat.ResolveRecoveredCrew`). The commit pairs StageRecovery's own payment with that ending as the stage's recovery row, so the stage is paid once. Without the mod nothing is noted and the deletion path is unchanged (todo ABANDONED-STAGE-STAGERECOVERY-DOUBLE-PAY).

Log lines: `[StageRecoveryCompat] StageRecovery recovered background vessel '<name>' pid=<pid> ... noted for its destruction check`, `Stage recovered by StageRecovery: rec=<id> ... terminal <old> -> Recovered`, and `recovery note not applied: ... reason=<why>` when the destruction check does not use a note.

Mission Controller 3's own stage recovery ends a stage the same way, through its own hook (section on State Funding, Bureaucracy and Mission Controller 3).

**Status:** Read from StageRecovery's source (github.com/linuxgurugamer/StageRecovery e271e44, 2026-03-30: `StageRecovery.VesselDestroyEvent`, `RecoveryItem.Process` / `FireEvent`); xUnit-proven (`StageRecoveryCompatTests`). Not flown: StageRecovery is not in a harness profile (owner rule: mod-only fixes get unit tests). Not covered: a stage already committed with a confirmed Destroyed ending that StageRecovery recovers in a later flight, and other recovery mods (FMRS). Two stages recovered in the same frame (symmetric radial boosters) both pair the latest unnamed payment at commit, so per-stage attribution can be wrong; the totals stay right (a leak adjustment covers any difference).

## Crew Manifest - its crew windows follow the kerbal holds
Crew Manifest 6.5.2 (linuxgurugamer, MIT) fills, empties and moves the crew of the active ship and edits the crew roster, in flight only. It saves nothing in the game save and touches only the active ship's parts, so replays are left alone. A kerbal it moves during a flight is recorded in the new seat.

It does not use the stock crew transfer, so Parsek stands on the mod's own methods, found by name (`Patches/CrewModPatches.cs`, `Crew/ModCrewScope.cs`; todo CREW-MANIFEST-SKIPS-THE-KERBAL-RULES):

- Add and Transfer refuse a kerbal a later flight needs, with the dialog the crew dialog and stock's Transfer show. Fill Vessel and Add a Kerbal take the next free one.
- Apply in the roster editor refuses a new name or type for a kerbal of the timeline, in the mod's own red line.
- A kerbal the mod makes gets a free hire row under the mod's name, so he is still there after a rewind.
- A kerbal it takes out of a ship that is being recorded is free from then on, and its crew changes on the pad start no recording.

**Log** (tag `ModCrew`): `Crew Manifest found: crew scope on 6 of 6 method(s)`, `Crew Manifest made kerbal ...: filed as a free hire`, `Blocked a roster edit by Crew Manifest: ...`; a warning `has another shape than the version read` when a method is not found.

**Status:** read from the public source; the plugin in the GitHub release 6.5.2 was compared with a build of that source and is the same code. xUnit-proven (`CrewModPatchTests`); in-game cell `CrewManifest` (FLIGHT, skips without the mod), lane CRM-1 on `modded-parts`, green 2026-12-29 (2026-12-29_0858).

## Ship Manifest, TRP-Hire, Crew R&R - crew mods
Nothing read in the three touches replays.

- **Ship Manifest 6.0.8.0** (PapaJoesSoup): supported like Crew Manifest above: its Add, Fill, transfers and roster editor refuse or pass over a held kerbal, and a kerbal it makes gets a free hire row. One made in its editor gets the name the player typed: the mod renames him before he is in the roster, which stock refuses, and with his hire row he can't be renamed later. Its Hire keeps off reserved money. A kerbal it takes out of a ship in orbit is free from then on. Cargo it pumps between docked ships counts for supply routes as stock's transfer does.
- **TRP-Hire 0.6.11.1** (linuxgurugamer): supported: its Hire keeps off reserved money, its price is one row on the timeline under its name, and each kerbal has a hire row, so after a rewind both come back on their date.
- **Crew R&R 1.1.11.5** (linuxgurugamer): works with Parsek as it is. Held kerbals are swapped for their stand-ins in the crew dialog, and rest times go back with a rewind.

What was built is in the todo CREW-MODS-SKIP-THE-KERBAL-RULES.

**Status:** read from the public source; lanes CRM-2 (Ship Manifest, run 2026-12-29_1242) and CRM-3 (the hires of both mods, run 2026-12-29_1329) are green, 2026-12-29. The GitHub releases have the hashes CKAN lists; decompiled, they make the same crew, hire and money calls as the source. The rest of their code was not compared.

## KerbalFX BlastFX - separators it removes
BlastFX 0.8.1 (assembly `KerbalFX.BlastFX`, config `DespawnDetachedRingVessel = true`) takes a lone stack separator out of the game about a second after it comes off: parts named `Separator_*`, `restock-separator-*` or with the `TS-` prefix. It calls `Vessel.Die` directly, so nothing explodes. Parsek names no mod here: any loaded vessel that goes with no part of it dying first ends quietly in the replay (`BackgroundRecorder.IsRemovalWithoutExplosion`, key `quietEnd`), and an older recording of such a separator is told by its part name and its length (`RemovedPieceEnding.IsRemovedSeparatorEnd`). BlastFX's own pyro ring and vacuum explosion are not drawn on ghosts.

**Status:** read from the owner's flight log of 2026-12-26 and the mod's config; xUnit-proven (`RemovedPieceQuietEndTests`). Not flown: the mod is in no harness profile (todo REMOVED-SEPARATOR-EXPLODES-IN-REPLAY).

## Firefly - ghosts burn with Firefly's own flames
Firefly 1.0.6 turns stock's reentry flames off (`GameSettings.AERO_FX_QUALITY` = 0 at startup) and draws its own on real vessels only: it hooks vessels, and a ghost is none. Owner ruling 2026-12-24 ("Flames, sparks and smoke"): a ghost draws Firefly's own effect, from the player's installed copy. Parsek ships nothing of Firefly (its code is GPL 3, its textures all rights reserved): it reads the loaded assembly by reflection (`FireflyCompat.cs`), copies the loaded material per burning ghost and instantiates the loaded particle prefabs. Design: `design-part-ghost-parity.md` G.7 "Firefly's flames on ghosts".

What the player's Firefly settings do on a ghost: effects off, bow shock off, particles off, the length multiplier, the strength base, planet packs' body configs and per-part colours all apply, read again each second.

Fallback. When Firefly is loaded but cannot be bound (another version with other members, no shader for this graphics API), one warning per scene names the missing piece (`Firefly is installed but its flames cannot be drawn on ghosts (...)`) and ghosts draw the stock-style flames of the owner ruling of 2026-12-02: with a stock aero FX replacement mod loaded (`GhostAeroFx.StockAeroFxReplacementAssemblies`, today `Firefly`; FireflyAPI and FireflyInstallChecker do not count) and stock's detail at 0, stock's sheath at detail 3 (`GhostAeroFx.GhostDetailLevel`, log line `Ghost aero FX detail raised: ...`). Stock's own setting stays 0, so Firefly keeps drawing the player's ship. A player who turned aero FX off with no such mod sees no ghost flames, as stock.

Flame shapes. Firefly's patches and some part mods (Space Shuttle System, the Shuttle Orbiter Construction Kit, Bluedog's Apollo) add `atmofx_envelope` meshes to parts: shapes for the flames to wrap round, which Firefly hides on a real vessel. A ghost hides them too, with or without a usable Firefly, and its Firefly flames use them.

**Status:** xUnit (`GhostFireflyFxTests`, `GhostAeroFxTests`); lane H52-reentry-fx covers the fallback with the replacement forced on (todo GHOST-REENTRY-FIRE-OFF-WITH-FIREFLY). Firefly 1.0.6 with FireflyAPI 1.0.0.0 is on the `modded-bluedog` install since 2026-12-24; lanes PP-73 to PP-76 are green, 2026-12-25 (todo FIREFLY-ON-GHOSTS).

## Waterfall (incl. Stock Waterfall Effects) and ReStock / ReStock+ - ghost FX recovery

Fully compatible; player-facing behavior is described in the user guide. The implementation contract
below was moved here from `.claude/CLAUDE.md` on 2026-09-01; it is the authority for anyone touching
`WaterfallCompat.cs`, `PristinePartFxResolver.cs`, `ReStockPatchFxIndex.cs`, `EngineFxBuilder`, or
`GhostVisualBuilder`'s RCS FX path.

- `WaterfallCompat.cs` is the per-part gate for the pristine-config ghost FX fallback (name check, no
  compile-time Waterfall reference). Gate closed = stock installs are behavior-identical.
- `PristinePartFxResolver.cs` recovers a part's pre-ModuleManager EFFECTS node, per-ordinal engine/RCS
  effect names, and legacy `fx_*` keys from the pristine on-disk .cfg (MM patches GameDatabase in
  memory only; disk PART names are matched via `diskName.Replace('_','.')`). Consumed by
  `EngineFxBuilder.TryApplyPristineEngineFxFallback` and `GhostVisualBuilder.TryApplyPristineRcsFxFallback`
  when Waterfall config packs (SWE) delete the stock particle definitions.
- Legacy `fx_*` names resolve through KSP's builtin `Effects/{name}` Resources path so exact
  size-variant flames win. NEVER add `Effects/` to the shared `TryResolveFxPrefabExact` probes: stock
  paths rely on the deliberate `fxPrefabFallbacks` substitutions. A wanted flame that never resolves
  gets the white-flame fallback. One part-specific exact lookup exists: the RAPIER's own trail
  (`EngineFxBuilder.IsRapierOwnTrail` -> `GhostVisualBuilder.FindBuiltinEffectsPrefab`,
  `Effects/fx_smokeTrail_aeroSpike`), which never falls back to `fx_smokeTrail_large`.
- Stock Swivel / Poodle / Mainsail are LEGACY parts (plain ModuleEngines + top-level `fx_*` keys, NO
  EFFECTS node); Spark / RAPIER have real pristine EFFECTS particles.
- `ReStockPatchFxIndex.cs` is a lazy per-session index of the EFFECTS definitions ReStock authors for
  stock parts, parsed from ReStock's MM patch FILES on disk (all three roots: Patches + PatchesMH +
  PatchesLegacy; MM strips patch nodes from GameDatabase post-patch). Patch node names are matched by
  prefix; the part target is the token between the FIRST `[` and `]`, and the wildcard skip checks
  THAT TOKEN ONLY. Fresh `EFFECTS` is matched by EXACT name (never `!EFFECTS`); per-ordinal names are
  read through MM value prefixes (`%` / `@` / `&` accepted, `!` / `-` / `#` skipped). An absent
  directory = a permanently empty index = stock-install no-op.
- Consumers of the index: `EngineFxBuilder.TryScanReStockEffectsEntries`,
  `GhostVisualBuilder.TryApplyPristineRcsFxFallback`, and `HasAuthoredEffectsFor`, which stands down the
  hardcoded stock per-part FX tuning (the RAPIER's white core) whenever ReStock authored the part's
  EFFECTS (ReStock-presence gated, NOT Waterfall-gated).
- Parity instruments: `GhostFxFingerprint.cs` emits canonical per-part `[FxFingerprint]` Verbose lines
  after every engine/RCS FX build (stock AND Waterfall installs) for mechanical A/B diffs, paired with
  the in-game `AllEnginesPristineFxResolveExactly` sweep (WaterfallCompat category).
  `GhostFxEmissionProbe.cs` logs the MEASURED mean particle velocity direction of every cloned ghost
  engine FX instance (`[FxEmissionProbe] measured:`) - transform-axis assumptions were proven unreliable
  for smokeTrail prefabs; showroom fixtures stand upright, so angleFromDown ~0 = correct, ~180 = inverted.
- Light effects (GHOST-WATERFALL-LIGHT-FX-MISSING): Waterfall builds a part's effects only in a
  FLIGHT part's Start, so a prefab has none. `GhostVisualBuilder.WaterfallLightFx.cs` rebuilds the
  LIGHT-driven ones (a lamp's flare and beam) on a ghost lamp from the part's ModuleWaterfallFX config
  and the `EFFECTTEMPLATE` library, behind `PartHasWaterfallModule`; the pure parse / integrator is
  `WaterfallLightFxPlan.cs`. Only light and atmosphere-density controllers are modelled: an effect that
  needs another controller, randomness, particles or a non-float modifier is left out with a logged
  reason (engine and thruster plumes have their own path, next section). The shader comes through reflection on
  `Waterfall.ShaderLoader.GetShader`, no compile-time reference. The effects are written only when the
  lamp's level or, for a beam, the ghost's air density moves; reentry FX and ghost length skip
  `Waterfall_FX_` subtrees.
  Waterfall shares each template's EFFECT node (the game database's own node) between every part
  using the template, and a part whose TEMPLATE sets `overrideParentTransform` writes that name into
  the shared node when it starts. A part with no override attaches under whatever name the last such
  part wrote: the ground lights write `spotlight` into `waterfall-floodlight-1`, so the legacy
  Illuminator Mk2 (`spotLight2`, model transform `Spot`) builds nothing until an Illuminator Mk2 v2
  writes `Spot` back. The ghost reads that shared node at its build
  (`WaterfallLightFxPlan.ResolveLiveParentName`), as a real part starting then would
  (GHOST-WATERFALL-LEGACY-SPOTLIGHT2-UNBUILT).

## Waterfall plumes on ghosts

A replayed engine or thruster shows the Waterfall plume the real part shows (owner go 2026-12-22, which
reverses the 2026-11-21 ruling "no Waterfall on ghosts"; todo GHOST-WATERFALL-PLUMES). Rules transcribed
from the decompiled Waterfall 0.11:

- Files: `Ghost/WaterfallPlumePlan.cs` reads the config (pure), `Ghost/GhostVisualBuilder.WaterfallPlumeFx.cs`
  builds, `Ghost/GhostWaterfallPlumes.cs` holds the runtime types and the per-frame evaluation
  (`WaterfallPlumeEval`, pure but for the writes), `Ghost/GhostPlaybackLogic.WaterfallPlumeFx.cs` runs a frame.
- Built in FLIGHT only, as Waterfall itself. A module that gets a plume needs no recovered particles: it
  skips the pristine and white-flame stand-ins, but keeps the patched part's own EFFECTS and legacy
  children (smoke a config pack left in). A heat shimmer or glow alone is no plume, so such a module
  keeps the stand-in. A missing model or shader leaves that effect out.
- Controllers: throttle, thrust, engine on, engine event (ignition, flameout), RCS per nozzle, air
  density, Mach, random, Perlin, remap and light. Throttle and thrust are the recorded engine power;
  "on" is a power above 0. Gimbal reads 0. The response rates, legacy config upgrades, B9 `MODULE` rules
  and part variants apply as on the real part.
- An ignition or flameout curve is read at the recorded seconds since the engine last started or stopped
  (`GhostEngineEdge`; todo WATERFALL-CURVE-AT-SEPARATION), to its end, as Waterfall plays it, whether the
  engine still burns or not. A recording that begins at a separation takes
  that time from the pieces before it and the ship it came off, else from the separation. It is unknown,
  and no curve plays, for an engine already burning where a launch, a dock or a Re-Fly attempt begins.
- A `velocity` controller reads the recorded surface speed (its mode 0, `speed`, only). An effect with a
  particle asset, `UVOFFSETMODIFIER`, another mode of `velocity`, or a `custom` or unknown controller that
  Parsek has no source for is left out and named in the log.
- Cost: a dark plume at rest costs one compare per controller, a value that did not move is not written,
  effects that Waterfall shows only close up (shimmer) stop past 1 km, and a ghost hidden by zone or warp
  has its plumes off. `Waterfall plume cost:` logs the measured time per ghost every 10 s; the in-game
  test `ManyLitGhostsCostStaysUnderTheLimit` measures 100 lit engines.
- The model object keeps Unity's `(Clone)` name: the configs address the model's root by it
  (`Waterfall/FX/fx-cylinder(Clone)`), for the size, position, material and brightness of 1,134 nodes in
  `modded-compat`. `missingTargets` in the `plumes built` line counts a config transform the model lacks.
- An engine whose Waterfall config names a parent the model lacks (`restock-engine-schnauzer-1`) shows no flame
  at all when real; its ghost keeps the recovered particles.
- A mesh of the plume model the config pack turned off with a brightness of 0 (`CylinderMesh` in about half
  the packs' core effects) is not drawn: Waterfall draws it black every frame.
- A ghost's plume moves with it at a chain seam (a spool up or a flame that dies down runs on, checked by the
  `GhostSeamHandover` cells), starts at the engine's power after a loop or a hidden
  stretch, and is skipped by the distance fidelity pass (`Waterfall_FX_` subtrees).

## ReStock - engine glow, lamp patterns (and KSPCommunityFixes)

- Engine glow: ReStock drives `ModuleColorChanger` (`heatColor`, `throttleColor`) through stock's
  `FXModuleThrottleEffects`; `GhostVisualBuilder.BuildThrottleGlows` plays it from the recorded power.
  Stock shows the module's own ramp (`animRate` per second, on from half throttle). The setter reaches
  that half after its own delay: at once on ReStock's parts, after 14 s on Knes' (`responseSpeed`
  0.002; `GhostPlaybackLogic.NozzleGlowSwitchDelay`). With
  KSPCommunityFixes' ModuleColorChangerOptimization the module writes only while the ramp moves, so a
  ramp that stands shows the throttle itself; read from the Harmony owners of
  `ModuleColorChanger.Update` (`KSPCommunityFixes`), once per process.
- Lamp patterns: `ModuleRestockEnhancedLight.cookiePath` is applied to the Lights the part's
  ModuleLight drives, as its `OnStart` does. Read by module and field name, no compile-time reference.
- Ore converters (todo STERLING-AND-SMALL-PACKS): ReStock moves both by its own
  `ModuleRestockISRUAnimation`, which unfolds the part when a converter starts, runs a loop, and folds it
  when the last one stops, first ending the loop's turn where the part says so. Converter on and off was
  always recorded, so flights recorded before 1.0.7 show it too. The pose is a closed form of the time
  and the last two edges (`GhostConverterClips.ConverterClipAt`). Not shown: ReStock also folds a
  converter while the ship has no electricity, which nothing records, and the heat glow of
  `ModuleRestockHeatEffects`, which begins at 798 K.

## Aviation Lights and Surface Mounted Lights

Todo MOD-LIGHTS-ON-REPLAYS, read 2026-12-28 from the public source and the decompiled releases (Aviation Lights /L 4.2.1.2, Surface Mounted Lights 1.19), which agree. Both only add parts and light modules: nothing in either touches a save, a ship's state or the timeline.

| Module | Recorded | Drawn |
| --- | --- | --- |
| `ModuleNavLight` (Aviation Lights) | `navLightSwitch`, one event per switch | a light made at `LightOffset`, with the colour, `Intensity`, `Range` and rhythm the ship saved; the lenses of `LensTransform`; the flashes from the playback time (`NavLampLit`) |
| `ModuleLightEva` (Surface Mounted Lights, and by its patch every stock lamp) | as a stock lamp, lamp 0 | as a stock lamp, with the saved `lightRangeOverride` and `spotAngleOverride` when above 0 |
| `ModuleMultiPointSurfaceLight` (its 4-way lamp, four of them) | `isOn` of each side | each side's own light; the shared lens shows the side switched last, as the real one does |

- `ModuleNavLight` starts every pattern with its dark time. Double flash is dark, lit, dark for the lit time, lit; interval is dark and lit for the same `Interval`. The lens is black when dark and is tinted with the light's colour.
- A lamp's number is its module's place on the part plus 1 (`ModPartLamps`), as the live part, the snapshot and the prefab list them alike. Adding a module of the table above to `ModPartModuleTable` later moves no number.
- Known gaps: an Aviation Lights lamp out of electricity goes dark on the real ship, with its switch still on, and burns on in the replay. The range and the beam a kerbal changes during the flight are not recorded.

**Status:** xUnit-proven (`ModPartLampTests`, both recorders over stand-in modules); every lamp right beside the real one in PP-123 (2026-12-28).

## Engine Lighting Relit

Todo MOD-LIGHTS-ON-REPLAYS, read 2026-12-28 from the public source and the decompiled release 1.6.4.1, which agree. A ModuleManager patch adds `EngineLightEffect` to every engine part and `tjs_DecouplerLight` to every decoupler. Neither saves anything or changes the ship.

- **Engine light (`GhostEngineLights`):** one point light per engine part, made from the module on the part's prefab. Its strength, range, colour and place are the mod's formulas (`FixedUpdate`, `setIntensityFromExhaust`, `setIntensityFromEmissive`) over the power playback has given the ghost's engines and over the ghost's own nozzle glow (`FXModuleAnimateThrottle`). The mod's difficulty settings for power and range are read when the ghost is built.
- The keys its configs write as `lightPower` and `lightRange` are read by nothing: the fields are `_lightPower` and `_lightRange`. A replay follows the mod, so they do nothing there either.
- **Decoupler flash:** where the ghost's own decoupler burst plays, for `lightDuration` seconds, as bright as the ejection force over 30.
- **How many:** at most 8 per ghost (the strongest) and 24 over all ghosts, nearest ghosts first, none beyond 1 km. The mod itself has no such limit.
- Stock's own flame light stays out: older stock engines (Terrier, Swivel, Nerv and others with an `fx_exhaustLight_*` key) carry a second, weaker light in `FXGroup.lights`. The mod adds its light and leaves that one on. A replay has never drawn it, with or without the mod (GHOST-ENGINE-EXHAUST-LIGHT-MISSING, owner ruling 2026-11-24).
- Not replayed: the random flicker (its mean is drawn), the fade of an eighth of a second at cut-off, and the dimming in the inside view. The Space Center has no engine lights, on real ships or on ghosts.

**Status:** xUnit-proven (`EngineLightTests`), flown in PP-123 (2026-12-28): decoupler flashes as bright and wide as the mod's, and the light of five burning engines (Terrier, Swivel, Nerv, Dawn, Hammer) within 2% of its strength and range, in the same place and colour.

## IndicatorLights lamps on ghosts

IndicatorLights (read in 1.8.3) adds small lamp models to stock parts. Each model's material carries a
pure green placeholder; a `ModuleControllableEmissive` recolours it every frame from the controller
module that names its `emissiveName`. A ghost runs no modules, so every lamp stayed green (todo
GHOST-INDICATORLIGHTS-LED-NOT-MODELLED). `GhostVisualBuilder.AppendIndicatorLamps` writes the colour
`IndicatorLampColors` reads from the part's config and its saved modules when the ghost is built.

| Lamp | Colour on the ghost |
| --- | --- |
| Battery, resource level | full, medium, low or empty by the saved amount, with the mod's thresholds |
| Resource flow | the level's colour; switched off, the longer half of the mod's blink |
| Reaction wheel | by its mode, off when switched off, half as bright (the mod's look with SAS off) |
| Docking port | crossfeed on or off |
| Crew seats | by profession, dark for an empty seat or with the lamps switched off |
| Science experiment or container | lit when it held data, in the colour of full value |
| Lamps the player switches or colours | as saved |
| Dish sending, converter, drill, SAS, scanners, science still to be had, anything unknown | off |

- The colour is that of the ghost's snapshot: a battery that drains during the recording keeps its lamp.
- Nothing blinks or pulses: a blinking lamp holds the colour it shows longer, a pulsing one its mean.
- A lamp sits where it sits on the real part, so with ReStock some stand off the model there too.
- The colours are the mod's defaults; a player's own in its config file are not read.
- In the VAB a part held by the mouse shows the green placeholder: stock's highlight overwrites the
  mod's colour. That is not Parsek's.

## Textures Unlimited - skins and paint on ghosts
Todo TEXTURES-UNLIMITED-SUPPORT, version 1.6.4.30 (KSPModStewards), read 2026-12-28 from its source. By itself the mod changes nothing; packs such as ReStock Recolour and Kerbal Foundries give parts texture sets, some of them paintable in three colours.

**Where the look is.** On the part, so also in the recording's snapshot:

| Module | Set | Colours |
| --- | --- | --- |
| `KSPTextureSwitch` | the saved `currentTextureSet`; without saved data the one the part loads with | `persistentData`, one `r,g,b,specular,metallic,detail` per zone |
| `TUPartVariant` | the set (`textureSet`, `textureSet<n>` or `modelShader`) in the EXTRA_INFO of the SELECTED stock variant, never the saved name | `persistentData`, only while the saved `variantName` is that variant |

**How a ghost gets it** (`TexturesUnlimitedPaint`, `GhostPaintStore`). The mod's own `TextureSet.enable` runs by reflection on a throwaway copy of the part's transforms: names, on / off states and materials, no mesh and no script. The new materials are kept per look (part, sets, colours, variant) and shared by every ghost with it, so a painted ghost costs nothing per frame. Past 500 looks a ghost owns its materials and frees them with itself. A look that throws logs `GhostPaint failed part='..'`, is not tried again and leaves the default look.

**Order, as on a live part.** The mod paints in `OnLoad`, so the paint goes on first; B9PartSwitch, which starts in `OnStart`, then finds the painted material's textures. Stock's variant module takes hold of the part's materials when it wakes up, before the paint, so a variant's TEXTURE rules no longer reach a mesh whose material the mod replaced (sets of mode `create`); the ghost skips them there too. On every other mesh stock puts the variant's own materials back, also where the mod had painted the prefab but not the part (a set name the pack misspells, as on the ring under ReStock Recolour's Boar): the copy takes them after the skins (`GhostPaintCopy.WearVariantMaterials`), so the stock variant is part of such a look's key. Lamps, heat glow, colour changers and reentry come after, each on its own copy.

**Parts built on the spot** (Procedural Parts, B9 Procedural Wings, Procedural Fairings, Decoupler Shroud, Kerbal Foundries' mirrored wheels) are drawn from a hidden copy, and the copy loads the saved `KSPTextureSwitch` modules itself (`ProceduralPartCopy.LoadPaint`), before the steps that shape it, as a live part loads before it starts; a mirrored wheel after its model is swapped. The built line then says `paint=<look>`, and the saved set and colours are part of the shape's key. With this mod installed Procedural Parts and B9 Procedural Wings put paintable sets on all their parts, so without it their replays had the wrong surface even unpainted. Procedural Parts' "Legacy Textures" switch, on for every part saved without it, draws the mod's own textures over the paint, live and on the replay. A Decoupler Shroud whose texture is a recolour (`turdRecolor`) reads its colours from the switch of section `Shroud`; the ring is an ordinary set. The bases and sides of Procedural Fairings take their set from the stock variant (`TUPartVariant`): the ghost gets that one on top of the copy's skins, by the same rules as any other part (`TexturesUnlimitedPaint.ForShapedCopy`).

**Stock fairing panels** (`TexturesUnlimitedPaint.ForFairing`). A `TUPartVariant` with `stockFairing` writes the first MATERIAL of its set on the panels, cones included. In flight the mod does so only when the stock variant is applied, so only on a part whose `ModuleProceduralFairing` stands before its `ModulePartVariants`; on the others the live panels stay plain, and so do the replay's. One painted copy of the panel material is kept per look. Only the TURD pack uses this, and not with ReStock.

**Paint changed in flight** (Lazy Painter, or a set a pack lets the player switch in flight). Lazy Painter paints through this mod's own `enableTextureSet` and `setSectionColors`, which write the set and colours into the fields above, so the recorder reads those fields and knows no painter. One event for each finished repaint; how it is recorded and shown: `docs/parsek-flight-recorder-design.md` 4.17. New recordings only. Lazy Painter itself is not on a test install (its release is on SpaceDock alone); lane PP-158 calls the same methods. Known limit: after a repaint to a set with another base tint (`_Color`; in the packs read only the dark and gold solar panel sets), a part that glows from heat cools back to the old tint.

**A glow that brings another glow along.** All colour changers of a part write one shared property block, and each writes all of it to its own meshes. Where the paint gives a mesh a colour the block holds from another changer, that mesh shows what the block held at the last write, not that changer's own curve: the core in the nozzle of the Ant and the Spider (ReStock's heat glow leaves it out, its throttle glow does not) glows at once. The ghost does the same (`throttleGlowCarriers`, `NozzleGlowInfo.carriers`).

Known gaps. Parachute canopies show the default colours. On a part with `TUPartVariant`, a variant that names no set shows the part's plain look, and a set of mode `update` (every pack read uses `create`) goes on before the variant's own TEXTURE rules, on a live part after them.

A switch that lists a set the install does not have stops with an error in the mod before it paints, so the part keeps its plain look, live and on the ghost. ReStock Recolour does that on two pylons, and names no existing set for the Making History panels, unless the TURD pack is installed too.

**Status:** xUnit-proven (`TexturesUnlimitedPaintTests`: which set and colours, the look's key). Picture sweeps PP-142, PP-143 and PP-157 (`skins=painted`, install `modded-paint`): the first flight of PP-142 (2026-12-29) showed the loud paint right on nearly every part and found the fairing bases and sides above unpainted, fixed since; its second and the first of PP-157 (same day) had no failed case. PP-143 (same day, parts at work) was right but for two small faults, both fixed and flown again the same day: the core inside the painted Ant and Spider nozzles (todo PAINTED-ENGINE-CORE-GLOW-SLOW) and the ring under the painted Boar (todo PAINTED-BOAR-SHROUD-DARKER). An opened Procedural Fairings petal in paint is not compared. In flight: xUnit (`PartRepaintTests`), in-game categories `RepaintGhost` and `RepaintRecording` and a rewatch in lane PP-158, green 2026-12-29: the replay changes colour like the real ship. Paint shows only on the meshes the pack names: ReStock Recolour paints the black and white variant of the Mk1 capsule and leaves the dark one bare, on the real part and the replay alike.

## B9PartSwitch subtypes on ghosts (Station Parts Expansion Redux, Utility Weight, PicoPort)

The ghost builder clones a part's prefab, which B9PartSwitch never switches (its `OnLoadPrefab`
only validates; subtypes are applied in `OnStart`; decompiled B9PartSwitch 2.21.0.4). So the
ghost applies each `ModuleB9PartSwitch` module's shown subtype itself (`Ghost/GhostB9Subtypes.cs`,
`GhostVisualBuilder.B9Subtypes.cs`): the snapshot's `currentSubtype` (routed by `moduleID`; no
value: the first subtype with the highest `defaultSubtypePriority`), its `TRANSFORM` offsets
(position added, rotation multiplied in, scale multiplied per axis) and the `transform` enable
lists (a transform is shown when, for every B9 module, the shown subtype lists it or no other
subtype does). Its `TEXTURE` nodes and its `MATERIAL` nodes' `FLOAT`, `COLOR` and `TEXTURE` go on the first
material of the renderers they pick (`transform` = on the transform, `baseTransform` = on and below
it, neither = the whole model); `currentTexture` is compared with the prefab's texture, and a property
belongs to the first module that changes it. Station Parts' default surface (Insulated) and its white,
metal and foil surfaces are such textures. `ModuleB9DisableTransform` switches the transforms it names
off when the prefab loads, and only a shown subtype that lists one switches it back on; the ghost hides
the same ones (cargo decals, spare end caps). B9 reads no compile-time reference: everything comes from
the part config and the snapshot. A colour is read as B9 writes it, `#RGB` to `#RRGGBBAA`, three to four
numbers from 0 to 1 (Sterling Systems' battery bands, SimpleRepaint's paints), or a name of B9's own
resource colours, stock's `XKCDColors` or Unity's `Color` (Moldavite Machines' supply tanks). Not
modelled: most `MODULE` rules; the parity sweep flags a subtype carrying one, or a colour B9 refuses,
`skin-not-modelled:b9`. A `MODULE` rule is matched to a module by every value of its `IDENTIFIER`
(`GhostB9Subtypes.ModuleRulesFor`) and followed for adjustable fairings (`DATA`),
`ModuleDeployableEngine` (`moduleActive`) and `ModuleWaterfallFX`, whose plume the ghost draws; a rule on an engine, a gimbal, a converter and the like that
names no effect and no transform changes nothing visible and is not flagged. On `modded-parts` the `MODULE` rules are Near Future Solar's panels (charge rate
only, nothing to see; lane PP-25 photographed 16 of them, all alike) and Near Future Launch Vehicles'
RCS and engines, where a rule can name another particle plume (`ModuleRCSFX` `runningEffectName`): a
ghost of such a subtype keeps the part's default particles. Also not modelled:
B9's tank / resource switching, which changes nothing visible.

Two B9 modules with one `moduleID` on a part: `CustomPartModule.Start` logs an error and removes the
second, so its choice is in no later save or snapshot. Near Future has two such parts,
`orbital-engine-375` (`meshSwitch`: mount and tanks) and `nflv-cluster-mount-upper-5-2` (`shroudLength`:
length and colour). The real part keeps the second choice until it is next loaded, the ghost shows its
default: lane PP-21 photographed `orbital-engine-375` with its tanks on the real part and none on the
ghost, and its four `skin-not-applied` cases are these two parts. A mod defect, left alone.

A stacked engine shroud: stock parents it to the part below, and a switch that recalculates drag cubes
then leaves a copy there (`<name>(Clone)`) and switches the engine's own object off with `isJettisoned`
still false (`PartExtensions.FixModuleJettison`, 2.21.0.4). `PartStatePoller.PollJettisons` looks for that
copy before it reads a switched-off shroud as thrown.

- **Utility Weight 2.0.0** (`UtilityWeight.OsmiumTank`): a probe-cored mass dummy with two NO_FLOW,
  non-transferable resources (`Tons`, `Kilograms`) setting its mass, and, with B9 installed, mass,
  size and cost switches; the seven size subtypes scale the model 0.25x to 4x. Without B9 the mass
  choice is a mass-only `ModulePartVariants` (no visual change). Because it carries ModuleCommand,
  a weight dropped through a decoupler is a controlled child with its own recording, not debris.
- **PicoPort 0.1.6.4** (`PicoPortBasic`, `PicoPortPlus`, `PicoPortM`, `PicoPortF`): stock
  `ModuleDockingNode` ports with tight capture ranges (1 to 2 cm) and no animation. Parsek's dock
  and undock handling is generic over `ModuleDockingNode` and reads none of the port parameters,
  so these dock and undock like stock ports. With IndicatorLights installed the ports get a lamp
  ("IndicatorLights lamps on ghosts" below).

**Status:** both mods are pinned optional mods of `modded-compat` and `modded-restock`
(`harness/provision/pins.toml`); lane `PP-11-part-parity-mod-parts` photographs their parts beside
their ghosts (todo GHOST-B9-SUBTYPE-TRANSFORMS).
