# Plan: which popular part mods to support next (todo PART-MOD-SUPPORT-PRIORITY)

Status: IN WORK. Paused by the owner 2026-12-16, resumed 2026-12-21. Built, with part parity lanes
flown green on 2026-12-22 on the install `modded-parts`: rank 1 (TweakScale Rescaled), DMagic of
rank 4, rank 5 and rank 7 (todo KPBS-BASE-MODULES). Rank 3 (RealChute) built 2026-12-20: its part
lanes flew 2026-12-21, a recorded flight flew 2026-12-25 (RCH-1). Owner's go of 2026-12-22: the rest of the list
except Textures Unlimited and the procedural parts; in work since 2026-12-23 (ranks 2, 4 Station
Science, 6, 8, 9, 10 and 11), all done 2026-12-23. Owner's go of 2026-12-23 for rank 12, all three mods, built the same day
(todo PROCEDURAL-PART-SUPPORT). Kerbal Atomics, Cryo Engines and Cryo Tanks of rank 5, with Far Future Technologies: built 2026-12-24 (todo NERTEA-PARTS-2). Textures Unlimited of rank 11, picked 2026-12-28: steps 1 and 2 built, wait for their flights (section 10). In work since the owner's go of 2026-12-28:
the mods of section 9. The ranking below is the owner's order of 2026-12-16 (13:46Z to
13:56Z); the per-mod gaps of the rows not yet built are read from Parsek's code and notes plus the mods' public pages, and are
not yet checked in the mods' source or in game. Working copy of the same list:
https://claude.ai/artifact/CzNgq5CMoBiUfzQ3iweqVF

## 1. Owner rulings (2026-12-16)

- "we will stay close to the stock systems, so KIS we will not support".
- Infernal Robotics goes lower: "stock has robotics".
- Procedural parts mods go to the bottom: "not worth the investment unless really requested
  by players". Lifted by the owner 2026-12-23 ("All three mods").
- Order: the KAS check higher, SCANsat middle towards the end, Waterfall plumes on replays in
  the middle ("we might need to do"), texture recolouring at the bottom, small and medium jobs
  at the top; DMagic and Station Science at rank 4.
- SystemHeat: does not overlap Parsek (see rank 5). The owner's Steam install may already run
  it; to check another time.

### Only mods with public source (owner, 2026-12-28)

"i only trust mods with open source code which we can review". The rule, for all three mod lists:
**Parsek supports a mod only when its source is public, so that it can be reviewed. A mod that comes
only as a closed download is not downloaded, tested or supported.** A closed mod may still run beside
Parsek; nobody has checked it.

- For a part, planet or site pack without a plugin the source is its config files. Where a mod's
  download is hosted does not matter, its source does.
- Checked 2026-12-28, by listing the files of each mod's public repository: every mod in the README's
  table and on the three lists has one, except the mods marked "no public source found" (neither CKAN's
  data nor a web search leads to one, or it holds only a readme). Those are Kerbin Side Remastered and Real Launch Sites (launch sites), Extrasolar Planets Beyond Kerbol
  and Kerbol Origins (planets). The Airplane Plus the tests use is the "/L" version, which is public.
- What that check did not do: read the code, or trace every small helper plugin that a pack ships with
  its own files. That is part of the work on each mod.

## 2. What support means for a part mod

A replay is built from the part's loaded model plus the states Parsek recorded, so a part mod
works out of the box when it uses KSP's own modules. `PartStatePoller` records engines, lights,
`ModuleAnimateGeneric` deploys, `ModuleDeployablePart` (solar panels, radiators, antennas),
wheels, cargo bays, chutes, stock robotics, and the ghost applies B9PartSwitch `TRANSFORM`
subtypes; the polls cast to the stock type, so a mod's subclass counts too. Supply routes move
any resource by name, so Community Resource Pack resources need nothing (its free intake
gases are no cargo, ~~ROUTE-COUNTS-INTAKE-ATMOSPHERE-AS-CARGO~~).

What a mod's own code changes after the part loads is not in the loaded model, so it replays as
the default. Four kinds of gap:

- Looks: size, shape or colour set at runtime (procedural parts, texture switchers; TweakScale
  sizes are read, rank 1).
- Motion: a mod's own deploy, spin or servo module (DMagic experiments, station centrifuges,
  Infernal Robotics, RealChute canopies).
- Effects: nothing left. SmokeScreen (B9 Aerospace, RealPlume) and Waterfall plumes are replayed (section 9, rank 8).
- Game state: science paid outside KSP's normal path, mod save data that a rewind brings back
  to the rewind point, and links between vessels that are not docking ports.

Already supported and tested: B9PartSwitch, ReStock and ReStock+, Waterfall with Stock
Waterfall Effects, Utility Weight, PicoPort, PersistentRotation, Community Tech Tree, TweakScale
Rescaled, Station Parts Expansion Redux, the Near Future packs, SystemHeat, DMagic Orbital
Science, Station Science, KAS, Infernal Robotics Next, SCANsat, Kerbal Planetary Base Systems, Mk2 and
Mk3 Expansion, OPT, Airplane Plus, Kerbal Aircraft Expansion (2026-12-28), Mark IV, Bluedog Design Bureau, Tantares, SpaceY, Tundra Exploration, Kerbal Reusability Expansion,
Firespitter, Interstellar Fuel Switch, the procedural part mods of rank 12, and since 2026-12-25
Kerbal Atomics, Cryo Engines, Cryo Tanks, Far Future Technologies, B9 Aerospace, SXT Continued,
Ven's Stock Revamp, HabTech2, Shuttle Orbiter Construction Kit, Planetside Exploration Technologies,
Universal Storage 2, USI Exploration Pack, Freight Transport Technologies, Karbonite and Kerbal
Foundries (the packs from TweakScale on part by part, not in a whole flight). Also
flown: RealChute canopies, in a recorded flight too (RCH-1), and Firefly's flames on ghosts (PP-73
to PP-76), and RealChute landings of abandoned stages (ASR-11). Handled in code but not flown: the
classic TweakScale, StageRecovery. Built and flown 2026-12-28 (PP-66 to PP-69, PP-78 to PP-85): the
mods of section 9 marked so, ReStock's ore converters with them. Built 2026-12-28, flown 2026-12-29 (PP-109
to PP-111): Mk2 Lobes, Moldavite Machines, Tea Kettle RCS, Impulse Party (section 11).

## 3. The ranked list

Downloads are CKAN lifetime totals (section 6).

| Rank | Mod or family | CKAN downloads | What a player sees wrong today | Work |
| --- | --- | --- | --- | --- |
| 1 | TweakScale (classic and Rescaled) | 1.53M + 1.09M | DONE for Rescaled, flown 2026-12-22 (size on replays, plumes per version); the classic version is built the same way and not flown | Small |
| 2 | KAS | 0.61M | DONE, checked in game 2026-12-23, nothing to fix: an attached link reads as nothing, a link in docked mode as a dock, as KSP itself sees them. The pipes and cables themselves: built 2026-12-28, lane PP-118 green | Done; routes over a docked pipe are an open idea |
| 3 | RealChute | 0.99M | DONE, flown 2026-12-21, lanes PP-16 and PP-17 (canopies replay per canopy, case size, VAB looks); an open canopy of RealChute's own parts can be up to 10% longer or shorter than the real one, which RealChute itself varies per flight | Small |
| 4 | DMagic Orbital Science, Station Science | 0.76M / 0.19M + 0.14M | DMagic DONE, flown 2026-12-22; Station Science checked 2026-12-23, nothing to fix: its parts have no deploy to replay and its science reaches the timeline | Small to medium |
| 5 | Near Future family and Nertea's other packs (Kerbal Atomics, Cryo Engines and Tanks, Station Parts Expansion Redux, SystemHeat) | 0.46M to 1.51M each | DONE for Near Future, Station Parts Expansion Redux and SystemHeat, flown 2026-12-22; Kerbal Atomics (0.94M), Cryo Engines (0.84M) and Cryo Tanks (0.72M) on the install `modded-nertea` since 2026-12-24, lanes PP-53 to PP-56 (habitats, centrifuges, curved panels, radiator glow, engine shrouds, propellers, reactor panels, cabin light); gaps in the compatibility notes | Medium |
| 6 | Spaceplane and rocket part packs (Mk2 and Mk3 Expansion, OPT, AirplanePlus, Mk IV, Bluedog Design Bureau, Tantares, SpaceY, Tundra) | 0.23M to 0.51M each | DONE, flown 2026-12-23, lanes PP-30 to PP-35 (adjustable fairings, shrouds and scuppers, nozzle extensions, propellers, legs and doors with their own modules); gaps in the compatibility notes | Medium: most packs also bring modules of their own |
| 7 | Kerbal Planetary Base Systems | 0.95M | DONE, flown 2026-12-22, lanes PP-28 and PP-29 (modules fold out and light up, garage models and doors, corridor arms) | Medium |
| 8 | Waterfall-style engine plumes on replays | Waterfall 1.36M, Stock Waterfall Effects 0.44M | DONE, flown 2026-12-23 (engines and thrusters show the Waterfall plume of the real part in flight) | Large; covers every Waterfall user |
| 9 | SCANsat | 1.45M | Built and flown green 2026-12-23 (scanners unfold on replays; after a rewind each part of a map returns on the date it was scanned) | Small for the scanners; large for the maps |
| 10 | Infernal Robotics Next | 0.52M (+0.37M legacy) | Built and flown green 2026-12-23: servos move on replays with everything they carry. ConnectionSystem, Canadarm and Kinematics: built and flown green 2026-12-28 (lanes PP-100, PP-101). The legacy version is not covered (owner, 2026-12-28) | Medium |
| 11 | Skin, mesh and recolour switchers: Textures Unlimited, Firespitter switches, Interstellar Fuel Switch meshes, B9 texture subtypes | 0.94M / 1.77M / 1.34M / - (mostly as dependencies) | DONE for B9 textures (2026-12-22), Firespitter and Interstellar Fuel Switch (flown 2026-12-23): replays draw the picked look. Textures Unlimited: skins and paint, parts built on the spot and fairing panels and paint changed in flight built 2026-12-28, not flown yet | Medium for Textures Unlimited (section 10) |
| 12 | Procedural Parts, Procedural Fairings, B9 Procedural Wings | 1.09M / 1.20M / 0.49M | DONE, flown 2026-12-23, lanes PP-49 and PP-50 (replays draw the tank, booster, fairing or wing the player built, by running the mod's own shape code on a hidden copy of the part); gaps in the compatibility notes | Medium each |

Not ranked, built 2026-12-28 on the owner's go: KerBalloons Reinflated (todo KERBALLOONS-SUPPORT).
Lanes BLN-1 and PP-105, both green.

Not ranked, built 2026-12-29 on the owner's go: Orbital Material Science (todo NEOS-PLATFORM-NOT-ON-REPLAYS),
the platform and robot arm of its MEP-825 lab. Lane PP-116, green.

Not ranked, asked for by the owner on 2026-12-28: Decoupler Shroud (todo DECOUPLER-SHROUD-SUPPORT). Built
the way of row 12: replays draw the shroud and the mod's own decoupler in the size the player gave
them. Lanes PP-93 and PP-94.

Not ranked, in work since the owner's go of 2026-12-28, not supported yet: the career mods Contract
Configurator (contracts across a rewind; `ContractConfiguratorPatches.cs` has the hooks, never flown)
and Strategia, whose version kept up for KSP 1.12.5 is ReStrategia.

## 4. What each one needs

1. TweakScale. Built 2026-12-22 (todo TWEAKSCALE-SUPPORT), flown green. The replay reads the
   size both versions save on the part and scales the part model by it
   (`Ghost/GhostPartScale.cs`; rules and assumptions in `docs/dev/mod-compatibility-notes.md`,
   "TweakScale - resized parts"). Lane PP-18 photographs resized parts beside their replays on
   the `modded-parts` install (green 2026-12-22); the other version needs its own install.
2. KAS. Checked in game 2026-12-23 (todo KAS-LINK-READS-AS-DOCK): a winch, pipe or hose that is only
   attached is a physics joint and fires no docking event. Only the player's own "docked" mode
   does, and then the ships are one ship to KSP too, so Parsek's dock and undock are right.
   Supply routes refuse such a dock. The large fix is not needed.
3. RealChute. Parsek already reads RealChute canopies for abandoned-stage landings
   (`RealChuteLiveRead`, `ParachuteProtoModuleRead`). Built 2026-12-20 (todo REALCHUTE-SUPPORT):
   both recorders poll every canopy (event `moduleIndex` = canopy index) and the ghost builds and
   opens each canopy on its own, with the case at the picked size; a second step draws the
   canopy model and textures a texture library swaps in (todo REALCHUTE-VAB-LOOKS). Flown green
   2026-12-21 (lanes PP-16 and PP-17).
4. DMagic and Station Science. Their experiments deploy through their own modules
   (`DMModuleScienceAnimate` derives from the stock science experiment, not from
   `ModuleAnimateGeneric`), so replays never unfold them. Science paid through KSP's normal
   path should already reach the timeline; a unit test per mod confirms it. DMagic built
   2026-12-22 (todo DMAGIC-SCIENCE-REPLAY): its modules are rows of `ModPartModuleTable`; its
   asteroid science correction goes with the science it corrects since 2026-12-24 (todo
   DMAGIC-ASTEROID-CORRECTION-UNTAGGED). Station Science checked 2026-12-23: its labs and
   experiments have no deploy animation, its lights are stock modules, and its science takes
   KSP's normal path (unit test `StationScienceResults_CreditWhatStockAdded`). Nothing to build.
5. Near Future family. The largest pack (Solar, Electrical, Propulsion, Spacecraft,
   Construction, Launch Vehicles, Aeronautics, Exploration) is mostly stock modules plus B9 and
   Waterfall, so most of it should already replay. Pin it, run the existing part parity sweeps,
   and fix what they flag: likely candidates are Station Parts Expansion centrifuges and
   inflatable habitats (`ModuleDeployableCentrifuge`, `ModuleDeployableHabitat`) and reactor
   glow. SystemHeat keeps its state inside the parts and runs only on the flown ship, so it does
   not overlap Parsek; its own glow module is the one likely visual gap. Supply routes carrying
   xenon, lithium, liquid hydrogen or uranium need only a check. Built 2026-12-22 (todo
   MOD-PART-MODULE-REPLAY): the packs' own moving modules record and replay through one table,
   `ModPartModuleTable`; a deploying part module of another mod is one more row there. Lanes
   PP-20 to PP-25 measured the packs on `modded-parts` (green 2026-12-22).
6. Part packs. Built and measured 2026-12-23 (todo PART-PACK-SUPPORT) on the installs
   `modded-planes`, `modded-rockets` and `modded-bluedog`. The packs' own moving modules are rows of
   `ModPartModuleTable`, adjustable fairings and Firespitter propellers have code of their own.
   What is not followed is in `docs/dev/mod-compatibility-notes.md`, "Spaceplane and rocket part
   packs".
7. Kerbal Planetary Base Systems. Inflatable and folding modules and model switches use their
   own modules. Worth doing alongside the 1.0.6 supply route depot work, since bases are where
   depots live. Built 2026-12-22 (todo KPBS-BASE-MODULES): two rows of `ModPartModuleTable`, the
   saved model choice, and the corridor arms from the attach nodes (`Ghost/GhostAttachedMeshes.cs`).
   Supply routes needed nothing.
8. Waterfall plumes on replays. Built 2026-12-23 (todo GHOST-WATERFALL-PLUMES): a replay builds
   the part's own Waterfall effects and drives them from the recorded engine and thruster power
   (`docs/dev/mod-compatibility-notes.md`, "Waterfall plumes on ghosts"). It works from the
   part's config, so it covers every pack, stock engines with Stock Waterfall Effects included.
9. SCANsat. Built 2026-12-23 (todos SCANSAT-SCANNERS-AND-MAPS, MOD-PROGRESS-RETURNS-ON-ITS-DATE).
   The scanners are one row of `ModPartModuleTable`. SCANsat keeps its maps in its own save data,
   which a rewind brings back to the rewind point; Parsek files what a scan adds as timeline rows
   and gives each back on its date (`GameActions/ScanSatProgress.cs`). The rule is the owner's
   resource scan rule of 2026-10-06 applied to maps; he confirmed it on 2026-12-23.
10. Infernal Robotics Next. Built and flown green 2026-12-23 (todo INFERNAL-ROBOTICS-REPLAY): its servos are
    recorded by the stock robotics poll (`PartStatePoller.PollRobotics`) and turn or slide on the
    ghost with the parts attached to them (`Recording/InfernalRoboticsServo.cs`). Its packs
    (ConnectionSystem, Canadarm, Kinematics; owner go 2026-12-28) are todo
    INFERNAL-ROBOTICS-CONNECTION-PACKS: walking arms, rotor mode and docks by their own ports.
11. Skin, mesh and recolour switchers. The parity sweep already tags these modules as not
    modelled (`PartParityCaseAuthoring.TextureSwitchModules`, `skin-not-modelled:b9`). One
    adapter per switcher reads the chosen skin from the recording and applies it. B9 texture
    subtypes are the cheapest; Textures Unlimited uses its own shaders and is the hardest. B9
    textures built 2026-12-22, Firespitter and Interstellar Fuel Switch 2026-12-23 (todo
    PART-PACK-SUPPORT): the snapshot's saved choice is drawn.
12. Procedural parts. Each mod builds its mesh from saved numbers (lengths, diameters, wing
    spans), so the replay must rebuild it: by calling the mod's own builder (as
    `GhostVisualBuilder.Fairings.cs` does for stock fairings; the mod code usually expects a
    live part), by redoing its maths in Parsek, or by saving the built mesh in the recording
    (bigger files and a save format addition; the old `.pcrf` ghost geometry sidecar was
    retired). Built 2026-12-23 the first way, on a hidden copy of the
    part, for all three mods (todo PROCEDURAL-PART-SUPPORT).

Picked outside the ranks (owner, 2026-12-28): Flexible Docking. Its tubes go out, bend and come back
on replays and count as docking ports for routes (todo FLEXIBLE-DOCKING-TUBE).

## 5. Left out or only noted

| Mod | CKAN downloads | Decision |
| --- | --- | --- |
| KIS | 0.58M | Not supported (owner, 2026-12-16): Parsek stays close to KSP's own systems, and stock inventories and EVA construction cover what KIS did. |
| Kerbalism | 0.71M | Left out (owner, 2026-12-16): replaces science, life support and background resource use with its own simulation, which overlaps the career timeline and supply routes. |
| Realism Overhaul, RP-1, Real Fuels | 0.99M / 0.58M / 0.77M | Left out (owner, 2026-12-16): whole-game overhauls with their own career. |
| KSP Interstellar Extended | 1.01M | Left out (owner, 2026-12-16): its own power, heat and resource physics; its warp engines also break on-rails replays (planet pack analysis, 2026-12-16). |
| BDArmory | 0.99M | Left out (owner, 2026-12-16): combat, outside what Parsek is for. |
| FMRS (Flight Manager for Reusable Stages) | 0.35M | Not supported: the same job as Re-Fly, done by saving and loading its own copies of the game (`FMRS_Core.save_game_pre_flight`), underneath Parsek's timeline. |
| Other multiplayer mods: Luna Multiplayer, DarkMultiPlayer | 0.22M / 0.18M | Not supported: ships and time live on a server, which a rewind cannot take back. Parsek's own mode is roadmap Phase 15. |
| Other supply mods: Routine Mission Manager, Kerbal Space Transport System, Davon Supply Mod, Auto Resupply, Resupply Network | under 0.05M each | Not supported: the same job as supply routes; the ships and cargo they bring do not follow the timeline. |
| Warp drives and burns in time warp: Alcubierre Warp Drive, Blueshift, FTL Drive, KSP WarpDrive, IXS Warpship, Background Thrust | 0.34M / 0.07M / 0.09M / 0.03M / 0.07M / 0.03M | Not supported: they move the ship or set a new orbit in ways the recorder does not follow (planet plan, rank 9). |
| Kerbal Powers Armory | 0.02M | Not supported (owner, 2026-12-28): weapons, and it needs BDArmory. |
| Kerbal Powers Interstellar | 0.02M | Not supported for now (owner, 2026-12-28): one engine, ball tanks and radiators for travel between stars. |
| Kerbal Powers Naval | 0.01M | Open: not analyzed, no go yet. Boat propellers, ballast tanks and generators, no weapons, so the owner's rule of 2026-12-28 ("if Naval is about guns, not supported") does not leave it out. |
| Life support: TAC LS, USI-LS, Snacks | 0.84M / 0.58M / 0.13M | Work with a stated limit: kerbal supply timers live in the mod's own save data, so a rewind rolls them back (the existing rewind limit; user guide, Other Mods and Rewinds). Noted only, nothing built, except that a kerbal frozen in USI's CryoTank, or with DeepFreeze, stays aboard his ship (`docs/dev/design-frozen-kerbals.md`). |
| Community Resource Pack | 2.34M | Supply routes already move its resources; the free gases its intakes scoop are no cargo (~~ROUTE-COUNTS-INTAKE-ATMOSPHERE-AS-CARGO~~, 2026-12-28). |

Since 2026-12-28 the README has a table "Not supported yet" with the reason for each group, on the owner's word: "make sure we
mention somewhere in the readme in a table why we don't support these and also the interstellar package, other star
systems, the building spawning / construction mods - we may support them in the future but not yet". So "not supported"
and "left out" above mean not now, not never; each still waits for his word. A mod that gets support leaves that
table in the same PR. The rows added with it were read in the mods' source, not flown.
Kerbal Powers Core, which the other Kerbal Powers mods need, holds only agencies and logos.

## 6. How a part mod is measured

This is the first step suggested on 2026-12-16; it was built 2026-12-22 as the `modded-parts` install.
Measure before building: one test install with TweakScale, the Near Future family,
SystemHeat, Station Parts Expansion and two or three part packs, then the existing part parity
sweeps (stowed, deployed, effects, motion; `harness/partparity/README.md`) photograph every part
beside its replay. That turns ranks 5 and 6 from guesses into a list of real gaps per mod with
no code written, at the cost of one PC turn. Each mod then lands as: the fix, the mod pinned on
a test install with a parity baseline (`harness/provision/pins.toml`), and its name in the
README's Supported Mods table (owner, 2026-12-30: one row per general category and short notes, so a mod
joins a row and gets none of its own; what it does with Parsek goes in the user guide, Supported Mods in Detail).

## 7. How popularity was measured

CKAN's own download totals for 3,902 mods, read 2026-12-16 from
https://github.com/KSP-CKAN/CKAN-meta/blob/master/download_counts.json . They are lifetime
totals, so older mods rank higher than their current use. A library installed as a dependency
(Firespitter, Interstellar Fuel Switch, Community Resource Pack) counts every mod that needs
it, and manual installs from SpaceDock or CurseForge are not counted.

## 8. Popular mods on none of the three lists (2026-12-24)

Found while checking the README against CKAN's download totals of 2026-12-24. Except where a row says
built, done or in work, none was tried, and the last column is a guess from what the mod does, not a
reading of its code. Not ranked. Far Future Technologies has its own section below.

Owner, 2026-12-24: start work on the two rows of part packs and parts with modules of their own, and on
Far Future Technologies, Kerbal Atomics, Cryo Engines and Cryo Tanks. Trajectories, Chatterer, PlanetShine
and Lonapse are supported: the owner plays with them and tested them in game (README). Everything else on
the three lists waits for a later version, except Minor Planets Expansion (planet plan, rank 1), which was
started the same day and is done (2026-12-25). Trajectories is off while a replay is watched (TRJ-1).
Firespitter's own flaps, slats, air brake and tilting engines move on replays (todo FIRESPITTER-WINGS).

| Mods | CKAN downloads | Guess |
| --- | --- | --- |
| Kerbal Engineer Redux | 1.94M | DONE 2026-12-25, see below the table |
| Kerbal Alarm Clock, Docking Port Alignment Indicator, RasterPropMonitor, FreeIva | 0.68M to 2.08M | READ 2026-12-28 (compatibility notes, "Flight and cockpit mods read on 2026-12-28"). Alarm Clock's Jump to Ship button takes the switch rules since 2026-12-28 (todo KAC-JUMP-TO-SHIP-SKIPS-GATES, install `modded-parts`, lane KAC-1), and its alarms follow the rules of the stock ones since 2026-12-30 (lane KAC-2); the cockpit hatches are fixed; nothing else to build. In the cabin view of a watched ship the screens of RasterPropMonitor and FreeIva stay blank |
| Engine Lighting Relit, Aviation Lights, Surface Mounted Lights | not looked up | BUILT 2026-12-28 on the owner's go (todo MOD-LIGHTS-ON-REPLAYS, install `modded-lights`, lane PP-123; what replays and the gaps: compatibility notes, "Aviation Lights and Surface Mounted Lights" and "Engine Lighting Relit") |
| Crew Light | not looked up | READ 2026-12-28 (compatibility notes, "Crew Light"). It switches stock lights, which Parsek records; nothing to build for the mod |
| Pathfinder, Mk-33, MOLE, Psi Wedge | 0.02M to 0.08M | READ 2026-12-28 (compatibility notes, "Mk-33, MOLE, Pathfinder and the Wild Blue plugins"). Owner's go of 2026-12-28: everything, the career part first. Both parts BUILT 2026-12-28: laboratory science counted once after a rewind and none for a time jump (lane WBI-1), and the looks (todo WILD-BLUE-LOOKS-ON-REPLAYS, installs `modded-wildblue` and `modded-lights`, lanes PP-152 to PP-155); dishes and Mk-33 with Decals 2026-12-31 (lanes PP-185, PP-186). Psi Wedge is not on a test install |
| Dang It! | not looked up | READ 2026-12-28 (compatibility notes, "Dang It!"). Parts fail on the flown ship only; a failed lamp goes dark on replays since (todo LOST-LAMP-STAYS-LIT); two cosmetic gaps open; not flown with Parsek |
| Oh Scrap! (with ScrapYard) | not looked up | READ 2026-12-28 (compatibility notes, "Oh Scrap! and ScrapYard"). Failures replay like any other change of the ship; ScrapYard's used parts and build counts follow the timeline since 2026-12-29 (todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND); Oh Scrap! itself needs nothing |
| B9 Aerospace, SXT Continued, Ven's Stock Revamp | 0.53M to 1.19M | BUILT 2026-12-24 (todo B9-SXT-VEN-PARTS, install `modded-b9aero`, lanes PP-58 to PP-61; what replays and the gaps: compatibility notes, "B9 Aerospace, SXT Continued and Ven's Stock Revamp") |
| KIU Pack | not added up (seven packages, 29k to 40k each) | DONE 2026-12-30 (PR 4020), owner go 2026-12-28 for all of it (compatibility notes, "KIU Pack"; todo KIU-PACK-SUPPORT). No clash found. Built and flown green on 2026-12-29: longer tanks, the engine cluster, plumes that follow the speed, ids of a caught booster (lanes PP-144 to PP-146 on `modded-kiu`), the launch tower and the look of a catch (lane PP-156) |
| HabTech2, Shuttle Orbiter Construction Kit, Planetside Exploration Technologies, Universal Storage 2 | 0.15M to 0.23M | BUILT 2026-12-24 (todo STATION-PACKS, install `modded-stations`, lanes PP-62 to PP-65; what replays and the gaps: compatibility notes, "Station, shuttle and surface part packs") |
| USI Exploration Pack, Freight Transport Technologies, Karbonite; Kerbal Foundries with KSPWheel | 0.38M to 0.55M | Built 2026-12-24 (todo USI-FOUNDRIES-PARTS): rows of `ModPartModuleTable`, and the KSPWheel parts of any mod roll, steer and fold, at the frame cost of stock wheels |
| Ferram Aerospace Research, Kerbal Joint Reinforcement | 1.05M / 1.46M | READ 2026-12-28 (same section). Joint Reinforcement: nothing to build. Ferram replaces every stock parachute, flap and spoiler module with its own. Owner go 2026-12-28: parachutes, the descent of dropped stages, flaps, spoilers and cargo bays built 2026-12-28 (install `modded-ferram`, lanes FERR-1, FERR-2, PP-88, PP-90; todo FERRAM-CHUTES-AND-FLAPS) |
| The rest of Umbra Space Industries: Konstruction, MKS, Life Support, Alcubierre warp drive | 0.34M to 0.58M | READ 2026-12-28 (compatibility notes, "Umbra Space Industries"). BUILT and flown green 2026-12-29 on the owner's go: Konstruction (welds, arms, shipyard frames), the MKS habitat ring and tank, and ships built by Konstruction or Extraplanetary Launchpads (todos KONSTRUCTION-WELD-HIDES-HALF-THE-SHIP and USI-KONSTRUCTION-AND-MKS, install `modded-usi`, lanes PP-147 to PP-150). MKS colonies are not covered; the warp drive advised against |
| Contrails (jet trails, no parts) | not looked up | DONE 2026-12-30 on the owner's go of 2026-12-29 (todo CONTRAILS-ON-REPLAYS, install `modded-planes`, lane PP-164 green; how, and the limits: compatibility notes, "Contrails"). |
| Losket (marks, no parts) | not looked up | DONE 2026-12-29 (todo LOSKET-MARKS-ON-REPLAYS, install `modded-realchute`, lane PP-151; how, and the limits: compatibility notes, "Losket"). |
| RealPlume | 1.10M | BUILT 2026-12-28 (section 9) |
| Resurfaced with Technicolor (shaders and a paint tool); ReStockPBR (alpha, not on CKAN); MirrorShields (one mirror part) | 0.24M / none / 0.09M | READ 2026-12-28 (compatibility notes, same names). No clash found. MirrorShields needs nothing. Technicolor paint, which ReStockPBR puts on most stock and ReStock parts, shows on replays: owner's go 2026-12-28, DONE 2026-12-29, flown green in PP-113 and PP-114 (todo TECHNICOLOR-PAINT-ON-REPLAYS) |
| CommNet Antennas Extension | not looked up | BUILT 2027-01-01 on the owner's go (todo COMMNET-ANTENNAS-EXTENSION, install `modded-parts`, lane PP-187; compatibility notes, same name). No code needed |
| RemoteTech | 0.69M | Replayed relays stand down (built in, not tried in game) |

Kerbal Engineer Redux: its source was read on 2026-12-24 (owner's question). It works beside Parsek by
that reading; its "Switch to Target" button skipped Parsek's switch rules and takes them since 2026-12-25
(todo KER-SWITCH-TO-TARGET-SKIPS-GATES, install `modded-parts`, lane KER-1, green). In a far watch and a
Mission Rewatch it shows the ship on screen since 2026-12-28 (todo KER-NUMBERS-OF-THE-CAMERA, lanes KER-2
and KER-3).

Easy Vessel Switch, on no list, was read on 2026-12-28 (owner's link): it works beside Parsek by that
reading, and its click takes the switch rules since that day (todo EASY-VESSEL-SWITCH-SKIPS-GATES,
install `modded-parts`, lane EVS-1).

Haystack Continued and Tracking Station Evolved (owner's go 2026-12-28): Haystack's list, Go and
Terminate follow the Tracking Station's rules since that day (todo HAYSTACK-LIST-SKIPS-THE-RULES, lane
PP-132); Tracking Station Evolved needed no code (lane PP-133). Both on `modded-parts`, green
2026-12-28.

Loading Screen Manager (owner's go 2026-12-30), on no list: its source was read that day, it needed no
code (install `modded-seamless`, lane LSM-1).

### Far Future Technologies (Nertea)

Added 2026-12-24 after the owner asked about Nertea's mods; built the same day with Kerbal Atomics, Cryo
Engines and Cryo Tanks (todo NERTEA-PARTS-2, install `modded-nertea`, lanes PP-53 to PP-56). 0.36M CKAN
downloads (its companion SpaceDust 0.38M).

- **What it is.** Engines for travel between planets: exotic fission, thermal and pulsed fusion,
  antimatter-catalysed and torch drives, with their tanks and reactors.
- **What replays.** Its own modules, SpaceDust's, and the known gaps are in the compatibility notes, "Far
  Future Technologies and SpaceDust". The other three packs bring no module Parsek did not cover.
- **Beyond looks, not read.** Long burns: thrust during time warp is not recorded while a ship is on rails
  (planet plan, rank 9), if the mod or a companion adds it. Antimatter tanks that leak or explode.

Not approved by the owner: one whole recorded and replayed mission with a Near Future ship, which no lane
has flown.

### Picked on 2026-12-28 from the whole CKAN list, not built yet

All 2,422 CKAN entries for KSP 1.12 were sorted that day, by an automatic scan of their public source and a short read of the
likely ones; nothing was flown. The owner picked these ("yes to all, separate PRs", "yes to all, each one separate"), one PR
per row:

| Mods | What to look into |
| --- | --- |
| Dock Rotate | Turning docking ports on replays, and whether a stock port's own rotation is recorded correctly |
| Starship Expansion Project, Starship Launch Expansion | DONE 2026-12-29 (todo STARSHIP-EXPANSION-REPLAY, PP-121, PP-122, PP-163): flaps, tower arms, the booster's plumes |
| Engine Lighting Relit, Surface Mounted Lights, Aviation Lights | Their own light modules |
| Feline Utility Rovers | Its own part motions |
| Buffalo 2, DSEV, Airships (Wild Blue) | DONE 2026-12-29, flown green (todo WILD-BLUE-MOTIONS, install `modded-buffalo`, lanes PP-159 to PP-161) |
| Flexible Docking | The tube that extends |
| Sunk Works Maritime (asked 2027-01-01) | Boat hulls, the supercavitation bubble, divers' gear. Built 2027-01-01 (todo SUNK-WORKS-MARITIME, install `modded-sunkworks`, lanes PP-190 to PP-193 green) |
| REKT, Recycled Parts, Retro Future, PLANA, Critter Crawler (picked 2026-12-31) | The KSPWheel wheels beside Kerbal Foundries. Built 2026-12-31 (todo KSPWHEEL-PACKS, install `modded-wheels`, lanes PP-181 to PP-184 green); the small differences left are in the todo entry |
| Stockalike Mining Extension (asked for 2027-01-01) | Stock modules alone, no code of its own; one fix, for a model whose pieces share a name (the 2.5 m drill's flaps). Short test on the install `modded-wheels`, lanes PP-188 and MINE-24 (todo STOCKALIKE-MINING-EXTENSION) |
| Kerbal Aircraft Expansion | Done 2026-12-28 (PP-127): only Firespitter modules, nothing of its own needed |
| State Funding, Bureaucracy, Mission Controller 3 | Money paid on the mod's own calendar, which a rewind may count twice |
| Tracking Station Evolved, Haystack | Their own ship lists and switch buttons |
| Ship Manifest, Crew R&R, TRP-Hire | Crew moved, resting or hired outside stock's screens. Built 2026-12-28 (lanes CRM-2, CRM-3); Crew R&R needs nothing |
| Station Keeping, Orbital Decay | Orbits changed in the background, replays' map icons included |
| BonVoyage, Background Resource Processing | Rovers and tanks that change while the ship is not loaded. Both are done (lanes PP-130, PP-131) |

## 9. In work since 2026-12-28

Owner's go of 2026-12-28 ("The small ones plus RealPlume"). What replays and what does not: compatibility notes, "Sterling Systems, Modular Launch Pads, the Raidernick
packs and smaller part packs". The code is read and unit tested; the lanes are not flown yet. Each PR that finishes one updates its row.

| Mod | CKAN downloads | What a player saw wrong | State |
| --- | --- | --- | --- |
| Feline Utility Rovers | 0.26M | Covers, tank labels, mounts and lamps in the wrong choice, hover rotors and the boat's propeller still, the bay docking port at the wrong height, a hitch that does not bend | DONE 2026-12-28, the hitch 2026-12-29 (todos FELINE-ROVER-PARTS, FELINE-ROVER-HITCH; PP-124 and PP-125 green) |
| Sterling Systems | 0.60M, all its packages counted together | Its heat resource counted as supply route cargo, some glows did not change, and four solar dishes turned but did not tilt | BUILT 2026-12-28 (todo STERLING-AND-SMALL-PACKS, install `modded-sterling`, lanes PP-78 to PP-81, flown 2026-12-28) |
| ReStock, already supported | 1.96M | Its two ore converters did not open on replays | BUILT 2026-12-28 (same todo); unfold, run and fold, also in older recordings |
| Modular Launch Pads | 0.48M | Swing arms, umbilicals and hold-downs did not move at launch | BUILT 2026-12-28 (same todo, install and lanes) |
| Raidernick's packs (Soviet Rockets, US Probes, Salyut Stations, Soviet Probes, US Rockets, Soviet Spacecraft, Skylab) | 0.13M to 0.25M | Picked looks, mesh choices and part animations of the packs' own modules were not replayed | BUILT 2026-12-28 (same todo, install `modded-raidernick`, lanes PP-82 to PP-85, flown 2026-12-28) |
| Packs that probably work already: Fuel Tanks Plus, Knes, FASA, Munar Industries, Malemute, Asteroid Recycling and others | 0.09M to 0.33M | Nothing found in their files; Sounding Rockets' two payload fairings open with Animated Decouplers | READ 2026-12-28, with Rational Resources Parts, USI Nuclear Rockets and Sounding Rockets (same todo; pictures by PP-66 to PP-69, PP-78 to PP-85, flown 2026-12-28). HabTech Robotics is the part folder HabTech2 bundles, already covered |
| RealPlume | 1.10M | Its plumes were drawn without their spread, colours and transparency, and read the air wrongly | BUILT 2026-12-28 (todo REALPLUME-SUPPORT, install `modded-realplume`, lanes PP-86 and PP-87, green 2026-12-29; gaps: compatibility notes, "RealPlume") |
| Pasiphae Launch Systems, with Avalanche | not counted | Avalanche's smoke needs what RealPlume needed; the first flight found the flame of separation motors missing on replays | FIXED 2026-12-29 (todos PASIPHAE-AVALANCHE, WATERFALL-CURVE-AT-SEPARATION, install `modded-avalanche`, lane PP-141 green) |
| Heat Control, KARE, NRAP, Kerbonov, Lithobrake Exploration Technologies | 0.66M, 0.02M, not counted, 0.03M, 0.17M | An NRAP test weight stood at the plain part's size; Heat Control's largest folding radiator faced the wrong way, and the lamps of three Lithobrake parts stayed dark | BUILT 2026-12-28 on the owner's requests of that day (todo HEAT-CONTROL-AND-FOUR-PACKS, install `modded-sterling`, lanes PP-95 to PP-97, flown 2026-12-29; compatibility notes, same names) |
| KSP Tethers | not looked up | Its safety lines and ship cables were missing (todo KSP-TETHERS-NOT-ON-REPLAYS; owner go 2026-12-28, "The same, plus KAS pipes and cables") | Built 2026-12-28, lane PP-117 green |
| KAS, already supported | 0.61M | Its pipes and cables were not drawn | Built 2026-12-28, lane PP-118 green |
| Impact! (owner, 2026-12-28: "sure, even if i don't use it, its good to have it for other players") | not looked up | The shots of its gun are missing and its large spectrometer stays folded | Done 2026-12-28 (todo IMPACT-GUN-SHOTS), lanes PP-91 and PP-92 green |
| Procedural Tiled Heatshield (owner, 2026-12-28: "we need to support this also") | not looked up | No tiles at all on a replayed ship | Done 2026-12-29 (todo TILED-HEAT-SHIELDS), lanes PP-139 and PP-140 green |

## 10. Textures Unlimited (rank 11), picked 2026-12-28

Owner, 2026-12-28, on a decision card: "Yes, plus paint changed in flight". All three steps are built
(lanes PP-142, PP-143, PP-157 and PP-158, flown green 2026-12-29). Read from the source of Textures Unlimited 1.6.4.30 (KSPModStewards).
todo TEXTURES-UNLIMITED-SUPPORT.

**Rule: a replay shows the skin and the paint the ship had at that moment of the flight.** A
recording made before in-flight paint was recorded shows the paint saved with it.

The set and the colours are saved on the part, so recordings made with the mod installed gain them. Looks
a pack puts on the model itself (`KSP_MODEL_SHADER`) were right already, and a real ship that Parsek
spawns keeps its paint.

1. **Skins and paint (built 2026-12-28).** `KSPTextureSwitch` and `TUPartVariant`. How it works, and in
   which order the skins go on, is in the compatibility notes, "Textures Unlimited". For the next mod:
   - **One store, a reader per mod** (`GhostPaintStore`, `IGhostPaintReader`). A reader names the look and
     paints it on a throwaway copy of the part, once per look; the store keeps the materials and every
     ghost with that look shares them. The store knows no mod.
   - This mod's reader (`TexturesUnlimitedPaint`) goes BEFORE the B9PartSwitch and variant rules, because
     the mod paints as the part loads. Technicolor's (`TechnicolorPaint`, `SharedCopy`) reads config only
     and goes AFTER them; a mesh on which those rules made a material for one ghost gets its values
     written there and stays out of the store. Losket's marks go on last.
   - The rules copy a shared material before they change it, so a stored one is never written on.
   - The sweep's `skins=painted` (`PartParityPaintRules`) is where another paint mod's cases go.
2. **Parts built on the spot, and fairing panels (built 2026-12-28).** Procedural Parts, B9 Procedural
   Wings, Decoupler Shroud and mirrored wheels: the mod's own module loads the paint on the hidden copy the
   replay is made from. Stock fairing panels: a painted material, where the mod paints the real ones.
   Compatibility notes, same section.
3. **Paint changed in flight (built 2026-12-28).** The Lazy Painter mod can repaint a flying ship, and a
   pack may let a set be switched in flight (`canChangeInFlight`; no config read so far does). The
   recorder stores one event per finished repaint of a part, never a sample per frame, and the
   replay swaps to that look at that time, forwards and backwards. New recordings only. The event
   (`PartRepainted`, 56) names the mod whose paint it is; another painter that saves its paint in fields of
   its module is one more row in `PartPaint.Rows`. Recorder design 4.17.

## 11. JadeOfMaar's other packs, read 2026-12-28

Asked by the owner with Mk2 Lobes ("check what other parts JadeOfMaar has that we should support") and
Moldavite Machines. His answer the same day, on a card: the first row, "All four, plus the rim
colours". Nothing else here has a go. Verdict per pack: compatibility notes, "JadeOfMaar's
part packs". In order of use:

| Mods | CKAN downloads | Work |
| --- | --- | --- |
| Mk2 Lobes, Moldavite Machines, Tea Kettle RCS, Impulse Party (without Blueshift) | 0.004M / 0.04M / 0.01M / 0.004M | DONE 2026-12-29, flown again after two fixes (todo ~~JADEOFMAAR-PACKS~~, install `modded-sterling`, lanes PP-109 to PP-111). The rim colours of Moldavite Machines came with PR 3945, the bands of its supply tanks with these packs (todo GHOST-B9-COLOUR-BY-NAME) |
| Rational Resources | 0.10M | Its parts: section 9. The intake air fault, which supported mods met too, is fixed (~~ROUTE-COUNTS-INTAKE-ATMOSPHERE-AS-CARGO~~) |
| Psi Wedge | 0.02M | With the Wild Blue packs (row "Pathfinder, Mk-33, MOLE, Psi Wedge" above); no go yet |
| Airline Kuisine, Deep Sky Core, Thor Tech, SABR3, The Spice, Kipard Skylon, Panel Party, Measurizer, Plume Party | up to 0.08M | Nothing to build by reading; no lane suggested, most are for KSP 1.11 or older. The warp drives of The Spice are not supported |
| Impulse Party with Blueshift | not looked up | Advised against: a warp drive |
