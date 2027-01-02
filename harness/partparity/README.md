# Part ghost parity: the module page

Part ghost parity compares, part by part, the ghost Parsek draws with the real part KSP
draws: the stowed model, every deployed state, the engine / RCS / heat effects, motion,
and (P9) the bursts and the launch dust. A lane flies the `PartParitySweep` seam verb,
which writes one `<case>.part.json` sidecar and its pictures per case; the harness
harvests the sweep, the `partParity` verifier row gates the armed lanes against the
committed baseline, and the viewer turns a sweep into a browsable site. Design and
history: `docs/dev/design-part-ghost-parity.md`. The contracts of the two tools below:
`harness/README.md` -> "The part parity baseline" and "The part parity viewer".

## Lanes

| Lane | Install | Labels | Armed |
| --- | --- | --- | --- |
| PP-1 | stock-minimal | `pp1` (stowed, every skin) | bands |
| PP-3 | stock-minimal | `pp3` (deployed states) | bands |
| PP-5 | stock-minimal | `pp5`, `pp5fx`, `pp5mo` (in the air over KSC) | no |
| PP-7 | stock-minimal | `pp7` (effects) | bands |
| PP-12 | stock-minimal | `pp12burst` (P9 bursts; the dust half dropped, see the spec) | no |
| PP-14 | stock-minimal | `pp14` (motion) | bands |
| PP-2 | modded-compat | `pp2` (stowed, every skin) | bands |
| PP-4 | modded-compat | `pp4` (deployed states) | bands |
| PP-6 | modded-compat | `pp6`, `pp6fx`, `pp6mo` (in the air over KSC) | no |
| PP-8 | modded-compat | `pp8` (effects) | no |
| PP-11 | modded-compat | `pp11` (mod parts) | no |
| PP-15 | modded-compat | `pp15` (motion) | bands |
| PP-9 | modded-restock | `pp9` (effects) | no |
| PP-10 | modded-restock | `pp10` (effects in the air) | no |
| PP-16 | modded-realchute | `pp16` (RealChute canopies in the air over KSC) | no |
| PP-17 | modded-realchute | `pp17`, `pp17st`, `pp17rd` (RealChute parts stowed, every skin) | read list |
| PP-18 | modded-parts | `pp18tank`, `pp18rad`, `pp18lit0`, `pp18lit`, `pp18sol0`, `pp18sol`, `pp18whl0`, `pp18whl`, `pp18eng` (parts resized with TweakScale) | read list |
| PP-20 | modded-parts | `pp20` (Station Parts Expansion Redux, stowed, every skin) | read list |
| PP-21 | modded-parts | `pp21` (Near Future Construction, Launch Vehicles and Spacecraft, stowed, every skin) | read list |
| PP-22 | modded-parts | `pp22` (Near Future Solar, Electrical, Propulsion, Aeronautics, Exploration and SystemHeat, stowed, every skin) | read list |
| PP-23 | modded-parts | `pp23` (Station Parts Expansion Redux, deployed states) | read list |
| PP-24 | modded-parts | `pp24` (Near Future Construction, Launch Vehicles and Spacecraft, deployed states) | read list |
| PP-25 | modded-parts | `pp25` (Near Future Solar, Electrical, Propulsion, Aeronautics, Exploration and SystemHeat, deployed states) | read list |
| PP-26 | modded-parts | `pp26` (DMagic Orbital Science, stowed, every skin) | read list |
| PP-27 | modded-parts | `pp27` (DMagic Orbital Science, deployed states) | read list |
| PP-28 | modded-parts | `pp28` (Kerbal Planetary Base Systems, stowed, every skin) | read list |
| PP-29 | modded-parts | `pp29` (Kerbal Planetary Base Systems, deployed states) | read list |
| PP-30 | modded-planes | `pp30` (Mk2 / Mk3 Expansion, Mark IV, Airplane Plus, Firespitter, Interstellar Fuel Switch, stowed, every skin), `pp30opt` (OPT, stowed, base skin) | read list |
| PP-31 | modded-planes | `pp31` (all of PP-30's packs, deployed states) | read list |
| PP-32 | modded-rockets | `pp32` (Tantares, TantaresLV / SP / SAF, SpaceY, Tundra, Kerbal Reusability Expansion, stowed, every skin) | read list |
| PP-33 | modded-rockets | `pp33` (PP-32's packs, deployed states) | read list |
| PP-34 | modded-bluedog | `pp34saf`, `pp34psm`, `pp34sat`, `pp34gem`, `pp34sky`, `pp34cen`, `pp34pkm`, `pp34mer` (Bluedog Design Bureau parts with special modules, stowed, base skin), `pp34all` (every twentieth case of the mod, every skin) | read list |
| PP-35 | modded-bluedog | `pp35` (every sixth orbit state case of Bluedog Design Bureau), `pp35two` (its Skylab solar wings, one part with two panel clips) | read list |
| PP-46 | modded-parts | `pp46` (SCANsat, stowed, every skin) | read list |
| PP-47 | modded-parts | `pp47` (KAS, Station Science, Infernal Robotics Next, deployed states) | read list |
| PP-48 | modded-parts | `pp48` (the same three mods, stowed, every skin) | read list |
| PP-100 | modded-parts | `pp100` (IR-Canadarm, stowed, every skin) | read list |
| PP-101 | modded-parts | `pp101` (IR-Canadarm, lit lamps, then the InfernalArms in-game cells) | read list |
| PP-91 | modded-parts | `pp91` (Impact!, stowed, every skin) | read list |
| PP-92 | modded-parts | `pp92` (Impact!, deployed states) | read list |
| PP-49 | modded-procedural | `pp49` (Procedural Parts, Procedural Fairings, B9 Procedural Wings as placed), `pp49s` (the same parts reshaped, `skins=shaped`; since 2026-12-28 also their decoupler with a Decoupler Shroud) | read list |
| PP-50 | modded-procedural | `pp50fx` (reshaped boosters' plumes), `pp50st` (deployed states, reshaped), `pp50mo` (turning control surfaces, reshaped) | read list |
| PP-93 | modded-procedural | `pp93` (Decoupler Shroud's own decoupler as placed), `pp93s` (every stock, ReStock+ and mod decoupler with a top node in each shroud shape, `skins=shaped`) | read list |
| PP-66 | modded-usi | `pp66` (USI Exploration Pack, Freight Transport Technologies, Karbonite, Kerbal Foundries, since 2026-12-28 also Asteroid Recycling, Malemute, Nuclear and Sounding Rockets, stowed, every skin) | read list |
| PP-67 | modded-usi | `pp67` (PP-66's mods, deployed states) | read list |
| PP-68 | modded-usi | `pp68` (PP-66's mods, motion) | read list |
| PP-69 | modded-usi | `pp69` (PP-66's mods, effects) | read list |
| PP-77 | modded-usi | `pp77` (the engines of PP-66's mods that need air or water, over the KSC and in the sea off it) | read list |
| PP-78 | modded-sterling | `pp78` (Sterling Systems, Fuel Tanks Plus, Munar Industries, Rational Resources Parts, Knes, stowed, every skin), `pp78pad` (Modular Launch Pads, stowed, base skin) | read list |
| PP-79 | modded-sterling | `pp79`, `pp79pad` (PP-78's mods, deployed states) | read list |
| PP-80 | modded-sterling | `pp80`, `pp80pad` (PP-78's mods, motion) | read list |
| PP-81 | modded-sterling | `pp81`, `pp81pad` (PP-78's mods, effects) | read list |
| PP-109 | modded-sterling | `pp109` (Mk2 Lobes, Moldavite Machines, Tea Kettle RCS, Impulse Party, stowed, every skin), `pp109st` (deployed states), `pp109mo` (motion), then the SterlingParts in-game cells | read list |
| PP-110 | modded-sterling | `pp110` (PP-109's mods, effects) | read list |
| PP-111 | modded-sterling | `pp111` (the turbofan of Mk2 Lobes, which needs air, over the KSC) | read list |
| PP-95 | modded-sterling | `pp95`, `pp95w`, `pp95d` (Heat Control, KARE, NRAP, Kerbonov, Lithobrake, stowed) | read list |
| PP-96 | modded-sterling | `pp96`, `pp96fx` (PP-95's mods, motion and effects) | read list |
| PP-97 | modded-sterling | `pp97`, `pp97fx`, `pp97mo` (PP-95's mods, in the air) | read list |
| PP-82 | modded-raidernick | `pp82` (the seven Raidernick packs and FASA, stowed, every skin) | read list |
| PP-83 | modded-raidernick | `pp83` (PP-82's mods, deployed states) | read list |
| PP-84 | modded-raidernick | `pp84` (PP-82's mods, motion) | read list |
| PP-85 | modded-raidernick | `pp85` (PP-82's mods, effects) | read list |
| PP-86 | modded-realplume | `pp86` (the rocket engines of KSP and Making History with RealPlume's plumes, in orbit) | read list |
| PP-87 | modded-realplume | `pp87` (PP-86's engines in air, `fx=plume-air`), `pp87jet` (the engines that need air) | read list |
| PP-141 | modded-avalanche | `pp141` (Pasiphae's engines burning in air, `fx=plume-air`), `pp141sq` (KSP's boosters with Avalanche's flame and smoke), `pp141st` (Pasiphae stowed, every skin) | read list |
| PP-51 | modded-parts | `pp51` (HullcamVDS Continued, stowed, every skin) | read list |
| PP-105 | modded-parts | `pp105` (KerBalloons Continued, stowed, every skin) | read list |
| PP-52 | modded-parts | `pp52` (HullcamVDS Continued, deployed states) | read list |
| PP-124 | modded-parts | `pp124` (Feline Utility Rovers, stowed, every skin) | read list |
| PP-125 | modded-parts | `pp125` (Feline Utility Rovers, deployed states) | read list |
| PP-116 | modded-parts | `pp116` (Orbital Material Science, stowed, every skin) | no |
| PP-126 | modded-parts | `pp126` (Flexible Docking, three docking tubes out) | read list |
| PP-187 | modded-parts | `pp187` (CommNet Antennas Extension, six antennas as built), `pp187s` (the three that fold, out), `pp187m` (in motion) | no |
| PP-142 | modded-paint | `pp142` (every part Textures Unlimited can paint, in loud colours, `skins=painted`), `pp142v` (Making History panels, every variant), `pp142d` (pods as they come) | read list |
| PP-143 | modded-paint | `pp143st` (painted parts, deployed states), `pp143fx` (painted parts, plumes and glow) | read list |
| PP-157 | modded-paint | `pp157` (Procedural Parts, B9 Procedural Wings, Decoupler Shroud, in loud colours), `pp157s` (the same and Procedural Fairings, reshaped), `pp157f` (stock fairings with a test set, closed and open) | read list |
| PP-144 | modded-kiu | `pp144` (KIU Pack, stowed, every skin), `pp144s` (its five adjustable tanks five segments longer, `skins=shaped`) | no |
| PP-145 | modded-kiu | `pp145` (KIU Pack, deployed states), `pp145m` (motion) | no |
| PP-146 | modded-kiu | `pp146` (KIU Pack, effects) | no |
| PP-159 | modded-buffalo | `pp159` (Buffalo 2, DSEV, Airships, stowed, every skin) | no |
| PP-160 | modded-buffalo | `pp160` (the same packs, deployed states) | no |
| PP-190 | modded-sunkworks | `pp190` (Sunk Works Maritime, stowed, every skin) | no |
| PP-191 | modded-sunkworks | `pp191` (the same pack, deployed states) | no |
| PP-181 | modded-wheels | `pp181` (REKT, Recycled Parts, Retro Future, PLANA, Critter Crawler, stowed, every skin) | no |
| PP-182 | modded-wheels | `pp182` (the same packs, deployed states) | no |
| PP-183 | modded-wheels | `pp183` (the same packs, motion) | no |
| PP-184 | modded-wheels | `pp184` (the same packs, effects) | no |
| PP-188 | modded-wheels | `pp188` (Stockalike Mining Extension, stowed, every skin), `pp188s` (deployed states), `pp188m` (motion), `pp188f` (effects) | no |
| PP-113 | modded-pbr | `pp113` (every part Technicolor paints, in loud colours, `skins=painted`), `pp113v` (ReStockPBR's parts, every variant), `pp113f` (stock fairings in their config's paint, closed and open), `pp113fx` (painted engines at work) | no |
| PP-152 | modded-wildblue | `pp152` (MOLE, Pathfinder, Mk-33, stowed, every skin) | no |
| PP-153 | modded-wildblue | `pp153` (the same packs, deployed states) | no |
| PP-185 | modded-wildblue | `pp185` (Mk-33's parts and the decals of the mod Decals, stowed, every skin) | read list |
| PP-154 | modded-lights | `pp154` (Mk-33 without the Wild Blue plugins, stowed, every skin), `pp154st` (its deployed states) | no |
| PP-53 | modded-nertea | `pp53` (Kerbal Atomics, Cryogenic Engines, Cryo Tanks, Far Future Technologies, SpaceDust, stowed, every skin) | read list |
| PP-54 | modded-nertea | `pp54` (the same mods, deployed states) | read list |
| PP-55 | modded-nertea | `pp55` (the same mods, visual effects) | no |
| PP-56 | modded-nertea | `pp56` (the same mods, motion) | read list |
| PP-58 | modded-b9aero | `pp58` (B9 Aerospace, HX, Legacy, stowed, every skin), `pp58sxt` (SXT Continued), `pp58sq` (the SXT parts built from a Squad model), `pp58ven` (Ven's Stock Revamp and the stock parts it re-models) | read list |
| PP-59 | modded-b9aero | `pp59` (PP-58's packs, deployed states), `pp59mo` (the same, live through their motion) | read list |
| PP-60 | modded-b9aero | `pp60` (PP-58's packs: plumes, RCS, glow, lamps in orbit) | read list |
| PP-61 | modded-b9aero | `pp61` (jets and propellers in air), `pp61st` (parachutes, semi and full), `pp61mo` (parachutes through their motion) | read list |
| PP-62 | modded-stations | `pp62` (HabTech2, Planetside Exploration Technologies, Shuttle Orbiter Construction Kit, Universal Storage 2, stowed, every skin) | read list |
| PP-63 | modded-stations | `pp63` (PP-62's packs, deployed states) | read list |
| PP-64 | modded-stations | `pp64` (PP-62's packs, motion) | read list |
| PP-65 | modded-stations | `pp65` (PP-62's packs, plumes, thrusters, heat glow, lamps) | read list |
| PP-70 | modded-planes | `pp70` (Firespitter, motion: flap, slat, air brake, tilting engines, control surfaces) | read list |
| PP-71 | modded-planes | `pp71` (Firespitter, deployed states of the same parts) | read list |
| PP-127 | modded-planes | `pp127` (Kerbal Aircraft Expansion: propellers and rotors in air), `pp127st` (the whole mod, stowed, every skin), `pp127fx` (its electric propeller and heat glow in orbit) | read list |
| PP-90 | modded-ferram | `pp90` (Ferram Aerospace Research, every stock control surface as a flap and as a spoiler, motion) | read list |
| PP-88 | modded-ferram | `pp88` (Ferram Aerospace Research, every stock chute, in the air) | no |
| PP-73 | modded-bluedog | screenshots only (Firefly's flames, a real ship beside its ghost) | yes, 2026-12-25 |
| PP-74 | modded-bluedog | screenshots only (FXC-1's reentry with Firefly) | yes, 2026-12-25 |
| PP-75 | modded-bluedog | `pp75` (Bluedog's Apollo parts with Firefly installed, stowed, base skin) | read list |
| PP-121 | modded-starship | `pp121mo` (Starship Expansion Project, motion), `pp121st` (end poses, bays, lamps), `pp121fx` (engines, thrusters, lamps) | read list |
| PP-122 | modded-starship | `pp122mo` (Starship Launch Expansion's tower, motion), `pp122st` (the same, end poses and lamps) | read list |
| PP-163 | modded-starship | `pp163` (PP-121's engines in air, `fx=plume-air`) | read list |
| PP-123 | modded-lights | `pp123`, `pp123li`, `pp123en` (Aviation Lights, Surface Mounted Lights, Engine Lighting Relit) | read list |
| FXC-1 | stock-minimal | screenshots only (reentry, splash) | no |
| SPL-1 | stock-minimal | screenshots only (splash) | no |

`python tools/parity_regen.py plan` prints this table from the committed specs, so it
is the authority when the two disagree. Armed = the spec's `[expectations.partParity]`
declares `gating = true`, against one of two gates:

- **bands** (`baseline-<profile>.json` + `accepted.toml`, design Appendix F; the lanes are pinned in
  `lib/test_hlib.py`, `PARTPARITY_ARMED_SPECS`): the stock install and ReStock. A band for every
  view of every case, from two or more flights.
- **read list** (`read-<profile>.json`, design Appendix I): the mod packs. The fails of a flight
  somebody looked at, each with its size and the reason it stays. A fail that is not on the list, a
  listed one three times its size, or a case that is gone reds the lane; a case that could be
  measured then and not now, or a flame that was judged and is dark on both sides now, makes it
  INVALID.

## Arming a mod pack's lane, and moving its list

A new pack's lane starts with `gating = false`. Once its flight was looked at:

```bash
python tools/part_parity_baseline.py read --label pp81 --why 'hermes--*=nozzle fan of 16, todo X' <sweep dir>
```

The command names every failing case without a reason and writes nothing until each has one; the
reasons of the last list are kept. "Not looked at" is not a reason: fix the ghost, or name the todo
or the note that says why the difference stays. Then set `gating = true`, and commit both. A fix
that takes a fail away leaves a `read-fail-gone` note; pin the list again after its flight, so
that the fault cannot come back unseen. A label is on a list exactly when its lane is armed
(`lib/test_hlib.py`, `lib/test_partparityread.py`).

**A pull request that changes what an armed lane shows** (a new part, a new skin, a moved ghost)
flies that lane, looks at each new fail, and accepts one in the same commit: run `read` on the new
sweep directory with a `--why` for it; no other label is touched. A pull request with a new lane
leaves it at `gating = false` until it has flown; nothing else in this folder has to change for it. A
fail whose fault is fixed after the flight, or that was chance, is taken out of the written list by
hand, so that it reds if it comes back (PP-20's foot pads and PP-78's green mouse-over highlight,
2026-12-29).

A lane whose failing cases change with every flight cannot have a list: leave it report-only until the
sweep can compare the two at the same moment (PP-55). One known measure that moves by itself, such as a
billow of smoke, may stand on a list, with the values of the flights that show it.

Not armed on 2026-12-29:

- PP-5, PP-6, PP-12: in the air or a burst, by design (below). PP-16 and PP-88: canopies move with
  the air. PP-8, PP-9, PP-10: the owner armed PP-7 alone of the effects lanes (2026-11-24).
- PP-11: has bands and its newest flight passes them; the owner arms it.
- PP-55: eleven of its engines fire in pulses, and ship and replay flash alike but not at the same
  moment; which cases fail changes with every flight (read 2026-12-29).

Why the first lanes stay report-only (2026-12-11):

- The FX labels in the air and on the modded installs (`pp5fx`, `pp6fx`, `pp8`, `pp9`,
  `pp10`) have no baseline. Two flights of the same build differ by thousands of colour
  pixels on the sparse flames and smoke, so no band would hold; their verdicts are read,
  not gated.
- On a Waterfall install (modded-compat) a ghost engine or thruster draws the Waterfall plume
  the real one does, since 2026-12-23, so those cases are judged like any other. In a sweep
  from before that they read `reference` (the ghost drew particles) and are never judged.
- `pp5mo` / `pp6mo` (motion in the air) stay report-only by design; PP-14 / PP-15 gate motion.

## Commands (from `harness/`)

- `python tools/parity_regen.py plan [--profile P] [--ids PP-1,PP-12] [--armed-only]` -
  the lanes, their labels and the estimated wall time; flies nothing.
- `python tools/parity_regen.py run [--slots 2] [--provision] [--window] [--dry-run]` -
  provisions (with `--provision`) and flies the selected lanes through
  `tools/parallel_runner.py`, one install profile after another, building that profile's
  site right after its flights. `--slots` is capped at each profile's own lane count, so
  no unused copy is provisioned. Needs the PC turn (the machine lock, no live copy lease).
- `python tools/parity_regen.py view [--all-worktrees] [--pinned]` - rebuilds one viewer
  site per profile from the newest complete harvested sweep of each label and runs
  `tools/part_parity_baseline.py check` on each armed label. run.py keeps only the newest
  few `_partparity` dirs whole (6, at most 8 GiB; an older one keeps only the pictures of
  red and yellow parts, and `view` does not use it), so a long regen can prune an earlier
  profile's sweep; a site records its labels in `parity-labels.json`, and `view` leaves a
  site as it is when a rebuild would drop one of them (`--rebuild` forces it).
- `python tools/parity_regen.py media [--verbose]` - read-only inventory: bytes per
  location, which lane regenerates each, what is NOT regenerable. It deletes nothing;
  no command of this module does.
- `python tools/part_parity_view.py NAME=<sweep dir> ... --out DIR` - one viewer site
  by hand; `python tools/part_parity_baseline.py check --label L DIR` - one gate by hand;
  `... write` re-pins a baseline (README "The part parity baseline").
- `python tools/archive_results.py --from results` - back-fills the archive.

Regenerating everything: `python tools/parity_regen.py run --provision`, about 767
minutes on one copy (stock-minimal about 171, modded-compat about 71, modded-restock
about 29, from each lane's last measured wall; modded-realchute about 80, modded-parts
about 416 and PP-12 are estimated from their budgets, PP-12's rig measured about 8 minutes), about half with
`--slots 2`. Lanes PP-30 to PP-35 add about 100 minutes (measured).

## Where outputs live

| What | Where | Safe to delete? |
| --- | --- | --- |
| Harvested sweeps | `<worktree>/harness/results/<runId>_partparity/<label>/` | yes once archived; `run` regenerates them |
| Picture lane shots | `<worktree>/harness/results/<runId>_shots/` | yes; the lane regenerates them |
| Viewer sites | `<umbrella>/logs/partparity/current/<profile>/` | yes; `view` rebuilds them |
| Left in installs | `<install>/parsek-partparity/<label>/` | yes; the next sweep resets it |
| Results archive | `<umbrella>/automation/results-archive/<runId>/partparity/` | NO: manifests and sidecars only, small, the history the baselines were taken from |
| Baselines, accepted list | `harness/partparity/baseline-<profile>.json`, `accepted.toml` | NO: committed, the gate reads them |
| P9 picture store | git branch `p9-y-flights`, `docs/dev/research/p9-y-flights/` | NO |

A viewer site keeps pictures of a case a newer sweep dropped (the tool only adds); delete
the site folder to start clean.

## The P9 picture store

The P9 bursts, dust, reentry and splash readings were flown with throwaway rigs, and
their pictures live only on branch `p9-y-flights` (about 90 MB; page:
https://claude.ai/artifact/GqmBVdnHRTodk4jAMtXUjb). PP-12 reflies the burst half of the burst / dust rig (no lane photographs the dust),
FXC-1 the reentry and splash marks and SPL-1 the splash, but only on today's build: the
before / after pictures of the Y fixes cannot be made again from `main`. The sea crash
(SCR-1), decoupler force (DCF-1), shroud (P9-shroud-wl1) and fire cap (PPS-20c-fire-cap)
rigs have no committed lane and no seam verb, and FXC-2 (pad launch, crash) is not
built, so those folders are the only copy. Keep the branch.
