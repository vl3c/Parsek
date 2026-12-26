# Firespitter's flaps, slats, air brake and tilting engines: lanes PP-70 and PP-71

PP-70 and PP-71 were authored 2026-12-24 and are green on their first flights, 2026-12-25 (PR 3708, todo FIRESPITTER-WINGS). The parity sweep gained a thirteenth family, `module-pose` (`design-part-ghost-parity.md` D.13), read from the recorder's own table: it presses each pose through the mod's own action. PP-70 photographs the motion, PP-71 the end poses, on `modded-planes`, source-filtered, report-only. The family is in `states=all` and `motion=all`: PP-31 plans seven more Firespitter cases, no count pin and no armed baseline moves. PP-30 and PP-31 flew again as a regression check (below). A wing's duration follows the frame rate, so a duration difference there is read beside its `pose-frame-rate:` flag.

2026-12-25: PP-70, 18 cases: 17 pass, no warn, no fail; five frames of each film looked at for all seven poses and three control surfaces, real part and ghost match. The wing ran at 55 to 57 frames a second and the ghost took 0.93 to 0.95 of its time, as the flag predicts (0.92 to 0.95); air brake and engines agree to the tick. The one setup error is `fsbomberwingextender`: a `ModuleControlSurface` on a model without a surface, so the real part does not move either. PP-71: 8 of 8 pass, all pictures looked at.

2026-12-25, the regression check, each case that is not a pass judged by the same rules on the flight of 2026-12-23 too:

- PP-30 (run `2026-12-25_1355` at `bf8734a180`, with PR 3708 in, 623 s): 1026 cases, 1008 pass, 5 warn, 5 fail, 8 setup faults. The F-86 wing's slat, a fail on 2026-12-23, passes: the replay sets it now. The other fails and the setup faults are the old ones, sorted below. One warn is new, `fscopterrotortail`, 120 pixels on its hub.
- PP-31 (run `2026-12-25_0548` at `43bccd45`, the branch before its merge, 596 s): 242 cases, 216 pass, 14 warn, 12 fail; the seven new Firespitter cases pass, `PartPacks` 4 of 8 with 4 skipped as pinned. One fail is new, `m2x.mattockv2` stowed: 275 pixels of specks on the real engine's shroud, the ghost is clean.

The red parts of PP-30, none of them a fault of the replay (todo PP-30-RED-PARTS):

- `fsbomberlandinggear`, `fsfighterlandinggear`, `fslancasterenginegear` (fail): the real wheel hangs 3.8, 2.9 and 6.3 cm lower. Free-fall suspension droop, not modelled by the owner's ruling of 2026-11-22. The distance is the collider's suspension distance times the part's size, to the millimetre. The sweep did not know Firespitter's own wheel module, `FSwheel`; it does now, so they read `warn` as every other gear.
- `fs.biplanewheel`, `biplanegear`, `blackhawkgear`, `miggear` (warn): the same, 0.8 to 2 cm. The same droop, KSP's own wheel modules.
- `fscopterrotortail` (warn): 120 pixels on the hub. Two faces in one place, as below.
- `a.8m.cockpit` (fail): `Ladder` missing on the ghost. The model has a renderer there and no mesh: nothing to draw on either side, 0 pixels differ. The sweep now marks such a renderer `no-mesh`.
- `opt.vtol.hc1` (fail): a plume on the real part, 46.7 % of the picture. The real part shows the plume of its unlit second engine mode at rest, a fault of the pack; the replay shows none.
- `m2x.chinelong`, `m2x.chineshort` (5 setup faults): skin not applied. Mk2 Expansion ships two parts under each name, so the real part never takes the skin.
- `opt.vtol.egg`, `opt.vtol.heli1`, `opt.vtol.rudder1` (3 setup faults): `depth-mask-unrepaired`. The pack names a depth mask its model does not have.

The two changes to the sweep are proven by the repeat of PP-30 (run `2026-12-25_2017` at `2ab201134d`, 615 s): 1026 cases, 1010 pass, 7 warn (the seven gears), 1 fail (`opt.vtol.hc1`) and the same 8 setup faults. `fscopterrotortail` passes in it with nothing changed on the part, as a flicker would.

Both new differences look like two faces in one place that flicker, as on the two linear aerospikes, whose numbers change from flight to flight; neither part has a module of this family. Read from the pictures, not proven.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| PP-70-part-parity-firespitter-motion | operator (modded-planes, `eva2-lko-crewed`; tag `flown`) | **LIVE-PROVEN 2026-12-25** (run `2026-12-25_0459` at `43bccd45`, 195 s; `ModPartPoses` 3 of 3) (todo FIRESPITTER-WINGS). PP-15's shape: Firespitter's flap and slat (right and left wing), air brake, two tilting engines and stock control surfaces photographed through their motion beside their ghosts, one step. Requires a flap and an air brake case that reached its pose and wrote its event. Instrument gates gate, part verdicts report-only | D14 kerbin, sandbox, scene-flight |
| PP-71-part-parity-firespitter-states | operator (modded-planes, `eva2-lko-crewed`; tag `flown`) | **LIVE-PROVEN 2026-12-25** (run `2026-12-25_0502` at `43bccd45`, 135 s) (todo FIRESPITTER-WINGS). PP-31's shape: the end poses of PP-70's flap, slat, air brake and engines beside their ghosts, one step, the same two requirements. Instrument gates gate, part verdicts report-only | D14 kerbin, sandbox, scene-flight |
