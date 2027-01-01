# Design: part ghost parity (`PartParitySweep`, the parity viewer)

Working with the tool (lanes, regenerating and viewing the pictures, what is safe to delete): `harness/partparity/README.md`.

Status: BUILT and in use since 2026-11-22. Phases P0 to P8 have flown; the lanes for stowed parts
(PP-1, PP-2), states (PP-3, PP-4), stock plumes (PP-7) and motion (PP-14, PP-15) are armed. Of P9,
reentry and splash have flown (FXC-1, SPL-1); the burst lane PP-12 is green (its dust half was dropped, G.7 X7) and FXC-2
was not made. `docs/dev/autotest-status.md` holds the state of every lane. The sections and appendices
below keep the plan text they were built from. Rev 1 was reviewed by two clean-context reviewers
(Opus 5.5 high, Fable 5.2 high); rev 2 folds their findings in (disposition table in Appendix A).
Third picture system, beside the GUI census (`design-gui-tree-dump.md`, `design-gui-mirror.md`) and
the map pictures (`design-map-geometry-dump.md`, `design-map-mirror.md`).

## 1. The problem

Parsek's ghost is not a clone of the part prefab. `GhostVisualBuilder.AddPartVisuals` builds new
GameObjects that mirror the transform chain of each renderer under the prefab's `model` subtree and
attach the prefab's `sharedMesh` / `sharedMaterials`. No PartModule ever runs on a ghost, so every
visual change a module makes at OnStart or at runtime (variant switch, shroud pick, node-set toggle,
fairing build, mesh hider, material swap, deploy pose) is either re-implemented by Parsek from config
plus the snapshot, or missing on the ghost. Things the mirror does not copy at all: the source
`activeSelf`, `renderer.enabled`, MeshRenderer shadow flags, the layer, MaterialPropertyBlocks. Each
new mod adds modules Parsek has never seen (ReStock alone ships ten runtime `ModuleRestock*` modules
on about 50 parts). Today these differences are found one at a time, in play (the ReStock LV-T45
skirt, the small Mk16-XL canopy, the engine-plate skirts of T25).

`FairingGhostVisualInGameTests` (lane FGV-1, about 130 s wall per run) proved the method for six
hand-built configurations: spawn the real vessel co-orbital with an orbiting host, take its
production snapshot (`FlightRecorder.TryBackupSnapshot`), build the ghost from it
(`GhostVisualBuilder.BuildTimelineGhostFromSnapshot`), photograph both. This design turns that into
a sweep over EVERY part of an install, in every skin, from fixed part-local views, with measured
numbers per image, a structural diff per renderer, and a web page to read it.

Goals, in order:

1. For each part x skin of an install, two pictures per view (real part, ghost) from the same
   camera and pose, so any difference is the ghost's.
2. Views fixed in the PART's own frame (two sides, top, bottom), so a wrong orientation reads as a
   different picture, not a different camera.
3. Numbers per view and a renderer-level structural diff, so 1500 cases sort worst-first, a missing
   or extra mesh is named, and a later run compares with an earlier one.
4. A static offline web page: grid of every case, filters, and a detail view with real / ghost /
   difference side by side.
5. Room to grow without a new system: deploy states, attach-node context, animation strips (GIF),
   then plumes and other FX.

Non-goals: trajectories, ghost placement in playback, LOD / soft caps, map rendering.

## 2. Decisions (summary)

| # | Decision | Why |
| --- | --- | --- |
| D1 | Real side = a one-part vessel authored from the prefab (FGV's `AuthorPartNode` path), skin set in BOTH places KSP reads (module `selectedVariant` and PART `moduleVariantName`), spawned co-orbital with the host in FLIGHT. | Only a vessel part in FLIGHT has run its modules' OnStart, which is where the real look is made. A bare `Instantiate(partPrefab)` NREs without a vessel; the editor runs editor-only logic. |
| D2 | Ghost side = ONE engine-owned "build and initialise" seam extracted from `GhostPlaybackEngine`'s load path (today `PopulateGhostInfoDictionaries`, `InitializeInventoryPlacementVisibility`, `RefreshCompoundPartVisibility`, `RecalculateCameraPivot`, then activation), called by both the engine and the sweep; the throwaway recording carries the real vessel's start seed events (`PartStateSeeder.SeedPartStates` / `EmitSeedEvents`) replayed at t0. | The tool must not drift from what playback shows. FGV calls only part of that sequence and has no seed events. |
| D3 | Ghost CO-LOCATED with the real part (parented to `rootPart.transform`, zero offset, identity rotation). Each side is rendered with the other side's renderers `forceRenderingOff`. | Same pixels, same light, same perspective: directly differenceable. `forceRenderingOff` hides without touching module-owned `enabled` flags and without re-firing OnEnable on particle emitters (no `SetActive` toggling). |
| D4 | A dedicated capture `Camera` rendering into a `RenderTexture` with `Camera.Render()`. One view's hide / render / read / restore runs synchronously in one call. | No frame passes between the sides; fixed resolution; no UI, sky or other vessels. Known-working in KSP (stock part thumbnails, Kronal Vessel Viewer). |
| D5 | A neutral light rig: every enabled scene `Light` (sun, Kopernicus stars, host part lights) is switched off for the render and restored; a camera-relative key light and a fixed fill light (no shadows) plus a fixed ambient replace them; `QualitySettings.pixelLightCount` pinned for the capture. | The bottom of a part in orbit is otherwise black and the sun moves per case. Both sides get the same light. |
| D6 | Coverage by double clear: each side is rendered on black and on white; the per-pixel difference gives alpha. | Exact silhouette with no replacement shader and no trust in KSP shaders' alpha output; RGBA output on any backdrop. |
| D7 | The sidecar carries RAW measurements (masks summarised, blobs, colour statistics, per-renderer structure); verdicts are computed in Python (`harness/lib/partparity.py`). | Thresholds re-pin with no flight; the C# side stays a measuring instrument. |
| D8 | Per case: one atlas PNG (rows real / ghost, columns views, RGBA), one small thumbnail PNG, one `.part.json`. No diff image stored: the viewer differences with CSS `mix-blend-mode: difference`. | About 1500 cases per install: three files per case; CSS blend works on `file://`, where canvas pixel reads are blocked. |
| D9 | A CHUNKED, RESUMABLE seam verb `PartParitySweep` (each step bounded to 480 s, well under the 540 s deferred-step cap), writing to `<instance>/parsek-partparity/<label>/`, moved into `results/<runId>_partparity/` by its own harvest leg. | `hlib.MAX_DEFERRED_STEP_BUDGET_SECONDS = 540` (S8); the `Screenshots/` harvest is top-level only with a 1024-file cap. |
| D10 | Report-only first; regression gating later against a committed per-profile metrics baseline plus an accepted-differences list. | House rule: arm a gate only after a reading run. Images are never committed. |

## 3. Cases

A CASE is one (install profile, part, skin, state, context) tuple. Phase 1 has state = `stowed` (the
spawn default, reached when no real-part `Animation` is still playing) and context = `alone`.

### 3.1 Part enumeration

`PartLoader.LoadedPartsList`, every `AvailablePart` with a `partPrefab`. Excluded, each with a
reason recorded in the manifest (never silently dropped): `kerbalEVA*` (`eva-kerbal`), `flag`,
space objects (`PotatoRoid`, `PotatoComet`: `space-object`), and a part whose prefab carries a
GROUND-ONLY module (`PartParityCaseRules.GroundOnlyModules`, today `LaunchClamp`: reason
`ground-only`). A launch clamp only exists anchored to the ground: spawned in orbit it packs and
unloads about 0.2 s after it unpacks (P3 flight, `launchclamp1`), so the orbital sweep could only
ever record it `died-settling`. It needs a ground context, a later axis (9.1).

Hidden parts (`TechHidden`, `category = none`, ReStock's deprecated parts) are captured and tagged
`hidden` (an old craft can still fly them). Ground-anchored parts other than the clamps, wheels and
landing legs (which extend or settle in free fall) exist in orbit, so they are captured and tagged
`context-dependent`; the ground-only modules are a subset of `ContextDependentModules`. Firespitter's own wheel module, `FSwheel`, is in that list too: it hangs the wheel the full suspension distance down in the air. The prefab's module list includes each module's base types up to `PartModule`, so a mod's subclass of a ground-only module (ReStock's `ModuleRestockLaunchClamp : LaunchClamp`) is excluded too.

Per part the manifest records: `name`, `title`, `partUrl`, `modelUrls` (every MODEL node's `model` /
`mesh` from `partConfig`), `source` (first path segment of the first model url: `Squad`,
`SquadExpansion`, `ReStock`, `ReStockPlus`, ...; ReStock keeps stock part names but swaps models, so
the cfg url alone would attribute a ReStock model to Squad), `category`, the prefab's module names,
and tags:

- `restock-module:<name>` for the ten `ModuleRestock*` modules (the ghost runs none of them).
- `b9partswitch`, `texture-switch:<module>` for known switchers.
- `fx-module:<name>` for `ModuleWaterfallFX` and other FX-only modules (relevant from phase 7).
- `unknown-module:<name>` for any module outside stock, the lists above, and a committed list of
  visually inert modules (`MechJebCore`, kRPC modules, ...), so pods and engines are not all tagged.

### 3.2 Skins

Under `skins=all` every skin a part offers is its own case (P3, `PartParitySkinRules`, pure over
the part's `partConfig`; `skins=default` is the base case of each part only, exactly as P2):

- **Base case** (skin ordinal 0): the P2 default case unchanged, same key and case id
  (`PartParityCaseRules.DefaultCaseKey`): a part with a live `ModulePartVariants` names its base
  variant (`prefab.baseVariant.Name`), any other part `default`. It authors the base variant in
  both keys and no B9 subtype.
- **Stock `ModulePartVariants`**: then every other `VARIANT` of the part's first
  `ModulePartVariants` MODULE node, in config order (the base matched case-insensitively and
  skipped; empty and duplicate names dropped; none when the prefab has no live variant module).
  Authored on the real side in both places KSP reads: the module node's `selectedVariant` (what
  `ModulePartVariants.OnLoad` reads at a flight load) and the PART-level `moduleVariantName` (what
  `ProtoPartSnapshot` parses and what Parsek's own resolver falls back to,
  `GhostVisualBuilder.Variants.cs` `ResolveVariantNameFromSnapshot`). FGV config 4 already sets both
  (`FairingGhostVisualInGameTests.cs` 975, 1040-1041). Case skin: the variant name.
  A part with several variant modules (Impulse Party's scoops) gets, per further module, one case for
  every choice its base case does not show, named `variant2=<name>`, written into that module's own
  `selectedVariant` and proven against that module.
- **`ModuleB9PartSwitch`**: then, per B9 MODULE node in prefab order, EVERY one of its `SUBTYPE`s,
  the default included (the base case authors no subtype, so the default's own case is the one
  that proves the authoring), with every other module of the part at its base: one module at a
  time, never the cross product. Case skin: `<moduleID>=<subtype>` (`b9=<subtype>` for an unnamed
  module; B9 removes every unnamed module of a part that has several, so only a lone module is
  unnamed). The case id maps `=` to `-` (`liquidenginelv-t91--plumeswitch-hypergoliccheetah--<hash>`);
  the hash keeps the unmapped tuple apart. Authored into the k-th `ModuleB9PartSwitch` MODULE
  node of the authored PART (the module nodes are in prefab order): `moduleID = <id>` (B9's
  `CustomPartModule.OnLoad` routes a node by it) and `currentSubtype = <subtype>`. The persisted key
  is `currentSubtype`, NOT `currentSubtypeName`: decompiled B9PartSwitch 2.21.0.4,
  `[NodeData(name = "currentSubtype", persistent = true)] public string CurrentSubtypeName`, so the
  key its `OnLoad` reads and its `OnSave` writes is `currentSubtype`, and `CurrentSubtypeName` is the
  C# property. The live subtype is read by reflection, no compile-time reference: a field or
  property named `currentSubtypeName` ignoring case (the installed DLL: property
  `CurrentSubtypeName`), else `CurrentSubtype`'s `Name`; the member read is logged. In the
  modded-compat install B9 is used only by the Waterfall engine configs (Bobcat, Cheetah, Vernier,
  Vector), each one `plumeSwitch` module whose subtypes switch plumes: those cases are kept but
  carry little in the stowed state, and become real in phase 7.
- **A part a resize mod can scale** (its config carries `GhostPartScaleFields.ModuleName`, tag
  `part-scale`): two cases, `scale=0.5` and `scale=2`, every other module at its base, selected ONLY
  by `skins=scaled` (never by `skins=all`: a resize mod patches nearly every part, so that sweep
  would triple). The size is written by `GhostPartScaleFields.TryAuthor` and read back by
  `GhostPartScaleFields.ReadSaved`, the one place that knows the mod's saved fields. Its proof
  compares numbers of three decimals: `real` is MEASURED (the live `model` child's local scale over
  the prefab's, so it does not trust the mod's own fields), `snapshot` is the factor the builder
  reads and `ghost` the factor it applied (`GhostAppliedSkin.partScale`). The two TweakScale mods
  save different fields, so the case asks the installed module's own fields which one it is and
  authors the size that mod's way (`PartParityCaseAuthoring.AuthorScale`, one Verbose
  `authored size factor=` line). A `skins=scaled` run with `states=`, `fx=` or `motion=` plans those
  cases once per size (`PartParitySkinRules.AtSelectedSkins`) instead of at the base skin; burst, dust
  and fairing configurations author their own vessels and get none. Lane PP-18 (`modded-parts`),
  green 2026-12-22 (run `2026-12-22_0403`).
- **A procedural part** (Procedural Parts, Procedural Fairings, B9 Procedural Wings): one case per
  shape of `PartParityShapeRules.All` its config's modules allow (`shape=cone`, `shape=swept`, ...),
  selected ONLY by `skins=shaped`, with `states=` / `fx=` / `motion=` as for `skins=scaled`. No shape
  is a part's default, so a ghost built from the plain prefab cannot match. The shape's fields are
  written into the authored MODULE nodes and read back from the live modules (`real`) and the
  snapshot; `ghost` is the label when the builder used a hidden copy (`GhostAppliedSkin.proceduralShape`).
- **An NRAP test weight** (`ModuleTestWeight`): two shapes in the same list, `shape=wide-low` (5 m wide,
  0.5 high) and `shape=narrow-tall` (1.25 m, 2.5), also by `skins=shaped`. The ghost has no hidden copy:
  the builder scales the model node by axis (`GhostTestWeightSize`), so `ghost` is the label whose size it
  applied (`GhostAppliedSkin.testWeightSize`). Lane PP-95.
- **A part Textures Unlimited paints** (`KSPTextureSwitch`, `TUPartVariant`): one case, `paint=loud`,
  selected ONLY by `skins=painted`, with `states=` / `fx=` / `motion=` as for `skins=scaled`
  (`PartParityPaintRules`). Every texture switch stands on the last set its config lists, in packs the
  paintable one, and a variant-driven part on its last variant that names a set, all in magenta, yellow
  and cyan, so a ghost without the set or without the colours cannot match. Sets the install does not
  define are left out. `ghost` reads `loud` only when the look the builder put on at least one mesh
  (`GhostAppliedSkin.paint`) holds every authored set and colour, else that look's key. A part built on
  the spot wears the paint of its hidden copy. A painted tank is
  authored with its "Legacy Textures" off. Its shapes come unpainted, but for `painted-cone` and `painted-shroud`.
- **A part Technicolor paints** (`ModuleTechnicolor`, install `modded-pbr`): the same one case, `paint=loud`. Its
  zones take three pairs of the palette's strong colours in turn (`PartParityPaintRules.ZoneColours`), no two
  neighbours alike, so two swapped zones show. `ghost` reads `loud` when the look on at least one mesh
  (`GhostAppliedSkin.technicolor`) holds every authored pair. Lane PP-113.
- Other switchers: enumerated only through a known adapter; otherwise tagged and captured in the
  default skin.
- **A tank the player lengthens** (the KIU Pack's `ConfigurableTank`): one case, `shape=longer-tank`,
  also only under `skins=shaped`: five segments, so both ends of the model moved.

Skin proof per case, the sidecar's `skin` block, all recorded (`PartParitySkinProof`):
`module` / `moduleId` (the option's; a base case of a variant part names `ModulePartVariants`, of a
B9-only part its first B9 module with no request, of any other part nothing), `requested` (the
authored value), `real` (the live module after OnStart: `ModulePartVariants.SelectedVariant.Name`,
or the B9 module whose `moduleID` is the proof's by reflection, by its order among the part's B9
modules when two carry one id), `snapshot` (what
`TryBackupSnapshot` wrote: the PART's `moduleVariantName`, or that B9 MODULE node's
`currentSubtype`), `ghost` (what the builder applied, through the mandatory read accessor
`GhostBuildResult.TryGetAppliedSkin(persistentId, out GhostAppliedSkin)`, keyed by the snapshot
PART's persistentId; the builder's `LogPartVariantResolution` line is rate-limited per part name and
fires only for GAMEOBJECTS rules, so it cannot serve). `AddPartVisuals` records, for every part with
a `ModulePartVariants` whose visuals it built, the `variantName` and `variantResolutionPath` it
resolved (`snapshot` / `runtime` / `base` / `first-fallback` / `snapshot-unknown-first` /
`base-implicit`; a snapshot name the install does not know resolves on a part with a `baseVariant`
key the way stock's flight load does, to VARIANT[0], whether the name was PART-level or a module
`selectedVariant`, todo GHOST-SHROUD-KEPT-AFTER-STAGING),
a read-only record
nothing in the build or playback reads (IL proof: insertions only, 12.P3 row). From 2026-11-26
(todo GHOST-B9-SUBTYPE-TRANSFORMS) the builder also applies each B9 module's shown subtype
(`Ghost/GhostB9Subtypes.cs`: the snapshot's `currentSubtype` routed by `moduleID`, its `TRANSFORM`
offsets and the `transform` enable lists) and records it in `GhostAppliedSkin.b9Subtypes`; a B9
proof's `ghost` is that subtype, matched by the proof's `moduleId` (none: the part's first B9
module). A subtype that also carries `TEXTURE`, `MATERIAL` or `MODULE` rules, which the builder
does not apply (the Waterfall plume switches), records `ghost` null, so the case keeps
`skin-not-modelled:b9`: a finding (the ghost shows that subtype only in part), not a setup fault.

requested != real (exact) is the SETUP fault `skin-not-applied`, reported apart. real != ghost
(case-insensitive, the way the builder matches a VARIANT node) is the ghost-defect flag
`skin-mismatch`, raised even when the pictures look alike; the flags are computed only for a case
that built a ghost. Every case writes one Verbose `skin proof` line (5.2).

Case-count estimate (measured on the first run): stock-minimal about 400 parts / 900 cases;
modded-compat about 700 parts / 1500 cases. Each step logs the counts it planned (`skin cases:`
line, 7).

### 3.3 Later axes (designed in, built later)

`state` (deployed, chute semi / full, jettisoned, retracted, broken), `context` (attach-node
dependent looks), `anim` (animation strips), `fx` (plumes, RCS, lights, heat). Section 9.

## 4. In-game capture

### 4.1 Host and waves

FLIGHT, active vessel in a stable orbit: fixture `eva2-lko-crewed` (FGV's, the Kerbal X Probe at
about 100 km), with FGV's `LoadGame` / `WarpToUT` setup and `verboseLogging = true`. Auto-record
settings off (`SetSetting autoRecordOnLaunch=false` and siblings) so no spawned vessel is recorded.
Nothing is staged on the host, nothing is saved.

Stock orbit vessel ranges unpack at 200 m and pack at 350 m (decompiled `VesselRanges`: orbit
`Situation(2250, 2500, 350, 200)`), so every case of a wave sits inside +-180 m along-track of the
host: slots alternate both signs (+-60, +-100, +-140, +-180 m; FGV uses +-70 / +-140), a large part
takes two slots, and the wave size adapts to part bounds (up to 8). No vessel-range override.
Spawns use `TrajectoryMath.TryComputeCoOrbitalMeanAnomalyShift` (FGV `SpawnCoOrbital`), flight ids
from `ShipConstruction.GetUniqueFlightID`, and vessel names `PartParity <caseId>` (never the
`Part Showcase -` prefix, which switches on showcase-only ghost tweaks in `GhostVisualBuilder`).

Per wave: spawn all; wait until each is `loaded && !packed` (20 s per case, else `spawn-timeout`);
settle until no playing `Animation` can move the real part and 0.5 s has passed (cap 5 s, else
`still-animating`, captured anyway and tagged; the held-animation rule is below); capture each case; destroy every ghost and its
cloned materials; `Die()` every spawned vessel and wait until gone. Every K = 10 waves,
`Resources.UnloadUnusedAssets()`, and one memory line in the wave log.

Held animations (`PartParityAnimationHold`, 2026-12-24). `Animation.isPlaying` is true while any
state is enabled, also one held at speed 0: stock's `ModuleAnimateGeneric`, `ModuleAnimateHeat`,
`FXModuleAnimateThrottle` and `FXModuleAnimateRCS` keep theirs enabled at speed 0 for good and pose
it by writing `normalizedTime`. Unity's pose is a function of the enabled states' clip, time, weight,
layer, blend and wrap mode, so a playing animation counts as still when every enabled state has speed
0 (or is a `ClampForever` one past the end it runs to) and all those inputs stayed identical for
0.5 s and more than 5 frames. Speed 0 alone is not enough, because a module may still be moving the
time. Anything else that plays keeps the 5 s cap. The state cases' settle after a press uses the same
rule; the light, sun tracker and airbrake waits keep their own minimums. A release logs
`settled on a held animation wait= ... states[...]` (Verbose), and the wave line counts
`heldReleases=`.

The settle probe (`settleProbe=true`, off by default, report-only) measures whether the cap could
also end early for an animation that does move. For each case still moving it reads the part's local
poses and material colours at 0.5 s and 0.7 s, photographs it at 0.7 s and again when the wait ends,
and logs `settle probe <caseId>: ... sameLook= coverage=a/b maxShapeBlob=a/b ...` and per step
`settle probe step label= cases= released= wrong= max...Delta= rendererDiffers=`. `released` counts
the cases a "look unchanged for 0.2 s" rule would photograph at 0.7 s, `wrong` those whose look
changed after it. It writes no file and changes no sidecar. Read on 2026-12-25 (PP-1 `_1958`, PP-3
`_0436`, PP-7 `_0447`): 9 cases still moving at 0.7 s, 5 would be released, none wrong, no renderer
difference; those 5 settle by themselves at 2 s, so the rule would save about 6 s over three lanes. It
is not built and the 5 s cap stays.

A case vessel can die after it settled, while the cases before it in the wave capture (the
mirrored `largepropeller` variant exploded on unpack in P3, a negative-scale collider). The capture
rechecks the real vessel and its root part right before `Prepare` (pure
`PartParityHostIntegrity.IsCaseVesselLost`, the same rule the settle wait and the per-view check
read): a lost vessel is `died-settling` (detail `vessel lost before prepare`, one Verbose line),
never a prepare exception recorded `crashed`.

Host integrity (`PartParityHostIntegrity`, pure; built after the P3 flights, where a broken host
let PP-1 run on until its next step was refused `host-not-orbiting` with 125 cases never run, and
PP-2's exploded pod froze the clock so 496 later cases recorded `spawn-timeout` across three
steps). The label's first `op=run` step records the host in `host.txt` (persistent id, part count,
situation; Info `host baseline:`), and every later step compares against that FIRST host, so a host
damaged between two steps still trips. The guard checks at a step's start (later steps), before
each wave, every frame of the spawn and settle waits, and after each case's sidecar. Damage, in
decision order: `gone` (no live vessel with the baseline pid, or it is not the active vessel),
`parts` (fewer parts than the baseline), `situation` (no longer `ORBITING`). On the first trip the
sweep stops at once: `hostdamage.txt` (reason, detail) is written to the label directory, one Warn
`PartParity host damaged label= reason= detail=<what changed and where>: the sweep stops; <n>
case(s) left unrun ...`, the live wave's uncaptured cases are left UNRUN (no sidecar, not a setup
fault: their spawn or settle read the broken host), its `inflight.txt` is deleted (no process
died), the wave is torn down, and the step answers OK with `done=false hostDamaged=true
hostDamage=<reason>` (7). Every later `op=run` step of the label reads `hostdamage.txt` BEFORE the
host admission and answers the same at once (Info `host damage recorded by an earlier step`), so a
broken host never turns into a refused step or a run of setup faults. The manifest carries it as
`progress.hostDamaged` / `hostDamage` / `hostDamageDetail`; `op=reset` clears both files.

### 4.2 One case, in order

0. Depth masks on the real part (`PartParityDepthMaskRepair`, todo
   PARITY-RESTOCK-MASK-ROOT-PART). Every case vessel is one part, so the case part is its vessel's
   ROOT part, and stock `ProtoPartSnapshot.Load(loadAsRootPart: true)` (decompiled, KSP 1.12.5)
   does not keep the instantiated clone: it moves the clone's children under the vessel's
   GameObject, adds a fresh `Part` and fresh modules there, copies every public field across by
   reflection, and `ConfigurePart` then `DestroyImmediate`s the clone. ReStock's
   `ModuleRestockDepthMask` resolves `bodyTransformObject` (the part's own transform when
   `bodyTransform` is empty, which is every ReStock patch) only at part compilation, so the copied
   reference names the destroyed clone root: its `OnStart` throws a NullReferenceException and the
   mask mesh keeps its authored placeholder material, an opaque cyan disc. Before anything reads the
   real renderers, every module whose name contains `DepthMask` is checked by reflection (no
   compile-time reference to any mod): when its body or a mask transform is not a live transform
   under the part, or its shader is dead, the transforms are resolved on the live part exactly as
   the module's own prefab-time `OnLoad` does and its `UpdateAllMaterials` re-runs, so the mask is
   depth-only at queue 1999 and the body renderers draw ahead of it, the look a player sees on a
   non-root part. A module is `repaired` when the re-run returns (the update sets the shader on
   every mask renderer or throws, so no separate check follows), and unrepaired when it lacks a
   member of that shape (`unsupported`), the live part has no mask transform or no shader
   (`unresolved`), or the re-run throws (`threw`). One `[PartParity]` line per case with such a
   module names each module's live and prefab reference states and the outcome: Warn when a
   module stayed unrepaired, Info when one was repaired, Verbose when every module was intact. The
   sidecar carries a count per kind, `depth-mask-repaired:<count>` and
   `depth-mask-unrepaired:<count>`. A case with an unrepaired module gets the setup status
   `depth-mask-unrepaired` (a setup fault, so the case is an `error`, never a ghost `fail`), and
   its setup detail names each such module. A part with no such module (every stock part) is not
   touched. The ghost still skips masks (owner ruling 2026-11-22). The module's own
   `onVariantApplied` / `onPartRepaired` handlers would re-run the update over every renderer
   under the part, the ghost's included once step 3 parents it there, but they cannot fire during
   capture: a module repaired for a dead transform threw in `OnStart` before subscribing them, the repair subscribes
   nothing, and `PartParityDepthMaskEventGateTests` reds on any capture-path file (the sweep, its
   rig, the ghost builder; comments stripped) that names either event, `SetVariant` or
   `ApplyVariant`.
   Konstruction's orbital shipyards get the same help for the same reason (`RepairRootFrames`): their
   modules look a frame up in `OnAwake`, before stock has copied the root part's fields across, so a root
   shipyard shows every frame. The lookup and the shipyard's `SetMeshVisibility` run once more.
1. Collect the REAL renderer records (4.6) BEFORE any ghost exists, each with its part-local
   bounds (a `MeshRenderer`'s mesh bounds corners into part space; a `SkinnedMeshRenderer` from its
   world `bounds`, since its local bounds are often stale). Only rendered `MeshRenderer` /
   `SkinnedMeshRenderer` records frame. The real box is NOT the union of every real renderer: on the
   modded install a ReStock LV-T45 carries 18 extra mesh renderers (most likely Waterfall plume
   meshes, invisible at zero throttle) that blew the real box to 10 m against a 2 m part
   (Appendix B). Rule (`PartParityFramingRule`, applied once the ghost records exist, step 4):
   pair the two sides' records first (`PartParityStructure.Diff`); the reference box is the union
   of the rendered PAIRED real renderers (when none paired, the ghost box; when that is empty too,
   no real renderer is dropped); an UNPAIRED real renderer joins the real box only when its bounds
   lie inside the reference box grown to twice its extent about its centre (each half-extent at
   least the reference's largest, so a flat plate does not drop everything off its plane). Every
   other unpaired real renderer is dropped from framing only: it stays in the structural diff,
   the case's Verbose line names it with its size, and the sidecar carries one flag
   `framing-dropped:<key>=<sx>x<sy>x<sz>` (metres) per dropped renderer.
2. Snapshot: `TryBackupSnapshot(real)`; seed events: `PartStateSeeder.SeedPartStates` on the real
   vessel (the recorder's arguments: its engine / RCS caches, colour-changer lights seeded) and
   `EmitSeedEvents` at t0 into the throwaway recording's `PartEvents` before the build (D2; the
   rig's `TryBuildGhostFromLiveVessel` overload takes them).
3. Build the ghost through the D2 seam, replay the t0 prefix of the seed events the way the
   engine primes a loaded ghost (`PrimeLoadedGhostForPlaybackUT`, whose `ApplyFrameVisuals` runs
   under `HiddenPrimeVisualPolicy`): `GhostCoOrbitalRig.ApplySeedPrefix` calls the engine-owned
   `GhostPlaybackEngine.PrimeHiddenPartStateAtUT`, which resets `partEventIndex` and runs the two
   blocks `ApplyFrameVisuals` itself calls, extracted as statics: `ApplyPartStateForFrame`
   (`ApplyPartEvents`, `UpdateActiveRobotics`, `UpdateActiveDeployables`,
   `UpdateSynthesizedMotion`) and, under the policy's FX suppression, `StopVisualFxForFrame`
   (engine / RCS FX and emissions stopped, reentry FX reset, launch dust to zero, audio muted),
   then `UpdateAudioAtmosphere`. So no transient FX start, and no part state differs from a
   playback ghost's first frame. The engine path is unchanged: inlining both statics back at
   their call sites in `ApplyFrameVisuals` gives its old IL body exactly (ILSpy dumps, the
   multi-seam inline fold of P1's proof; every other `GhostPlaybackEngine` method byte-equal after
   normalization). A ghost whose recording carries no part events (FGV's overload passes none) is
   left exactly as built. Then disable ghost colliders, freeze rigidbodies (FGV). The emitted and
   applied counts are the sidecar flags `seed-events:<n>` / `seed-applied:<n>`. Parent the ghost root to `real.rootPart.transform` with zero
   offset / identity rotation / unit scale. Record the world offset between `ghost_part_<pid>` and
   the real part transform (expected 0; else `ghost-root-offset`).
4. Ghost framing box from the ghost's own rendered renderers; the real box by the rule of step 1;
   the SHARED box is the union of the two (one box for both sides, nothing re-centred).
   `ghost-outside-real-bounds` when the ghost box exceeds the real one by more than 2 % of the
   real box's largest dimension.
5. For each view (4.3): capture (4.4).
6. Write the thumbnail, the atlas, and LAST the sidecar, atomically (`FileIOUtils.SafeWriteBytes`):
   a case with a complete sidecar is complete (resume rule, 7). One `[PartParity]` Verbose line per
   case.

### 4.3 Views

Fixed in the part's local frame (KSP part space: +Y is the stack axis).

| View | Camera position (part local) | Camera up |
| --- | --- | --- |
| `side-a` | -Z | +Y |
| `side-b` | +X | +Y |
| `top` | +Y | +Z |
| `bottom` | -Y | -Z |
| `side-c`, `side-d` (opt-in, `views=all`) | +Z, -X | +Y |
| `hero` (opt-in) | (+1, +0.6, -1) normalised | +Y |

The four required views are orthographic (`orthographicSize` from the shared box plus a 10 %
margin) so silhouettes compare pixel for pixel; `hero` is perspective 30 deg. Clip planes come from
the SHARED box with a margin, so neither a ghost-only mesh nor anything outside the cases can be cut
or enter. Coverage touching the tile border is flagged `clipped-at-border`.

Limits stated in the viewer: `side-a` / `side-b` are 90 deg apart, so the +Z and -X faces are only
seen with `views=all`; a rotationally symmetric part cannot prove its yaw from any view.

### 4.4 The capture primitive

One synchronous method per (case, view), run in a coroutine step after `WaitForEndOfFrame`:

```
pose capture camera (pos, rot, ortho size, clip planes, culling mask)
light rig on (scene lights off, saved; key + fill on; ambient and pixelLightCount pinned)
for side in (real, ghost):
    forceRenderingOff = true on the OTHER side's renderers
    for clear in (black, white):
        camera.backgroundColor = clear; camera.Render() into the MSAA target
        Graphics.Blit to a non-MSAA target (forces the resolve); ReadPixels; GetPixels32 (rows flipped top-down)
    forceRenderingOff restored
light rig off (every saved light restored), camera disabled
compose RGBA per side (D6); measure (6); blit into the atlas
```

Culling mask: the union of the layers of both sides' renderers (logged), never "everything". The
ghost does not copy source layers; a ghost layer set that differs from the real one is recorded
`ghost-layer-differs`.

Render target `RenderTexture(tile, tile, 24, ARGB32)`, MSAA 4, `tile` default 512; one target pair
reused for the whole sweep; every temporary `Texture2D` destroyed after use.

Textures: the profiles pin `TEXTURE_QUALITY = 3` and `QUALITY_PRESET = 0`. Both sides share the
textures, so parity is unaffected, but the pictures are blurry. The sweep sets
`QualitySettings.masterTextureLimit = 0` in process for its duration and restores it (no
`settings.cfg` key: the closed `kspSettings` set keeps render keys out of reach on purpose,
`hlib.py` near 9474). P0 measured that the runtime change does NOT take effect: both installs run
`masterTextureLimit = 3`, and setting 0 left `Texture.currentTextureMemory` unchanged and the
pictures at 1/8 resolution (Appendix B). Parity is unaffected (both sides share the textures), so
the gated sweep runs at the pinned quality; full-resolution pictures for the owner's eyes need an
install-level `TEXTURE_QUALITY = 0`, which is a P2 decision (a lane-scoped key in the closed set, or
a parity-only profile). Full-resolution ReStock textures raise VRAM above the measured ~1 GB per
copy, so such a lane runs on one slot until measured.

### 4.5 Control cases (self-test)

Every sweep starts with controls, recorded in the manifest and shown first in the viewer. Each has a
required outcome; a run whose controls do not behave is `INVALID(parity-controls)`, the mechanical
proof that the instrument sees what it claims to.

| Control | Subject | Required |
| --- | --- | --- |
| `ctl-empty` | both sides hidden | zero coverage in every view (nothing else is in frame) |
| `ctl-ghost-absent` | ghost not built | ghost side zero coverage (the hide of the real side works) |
| `ctl-real-vs-real` | `fuelTankSmallFlat`, real captured as both sides | identical masks, and per view no patch over the colour threshold larger than 8 px and at most 64 such pixels in all (determinism; `RealVsRealColorOk`; P5: two renders of one part read 1 px apart in 1 of 216 archived views, todo PARTPARITY-REAL-VS-REAL-ONE-PIXEL; the label of a Ven part read 18 single pixels) |
| `ctl-ghost-scale90` | same tank, ghost scaled 0.9 | fails every view on shape |
| `ctl-ghost-rot90` | `mk1pod.v2` (hatch and ladder: no rotational symmetry), ghost rotated 90 deg about +Y | fails `side-a` / `side-b` on shape |
| `ctl-ghost-flip` | `mk1pod.v2`, ghost rotated 180 deg about +X | fails every view |
| `ctl-ghost-missing-mesh` | `fuelTankSmallFlat` with a small cube planted on the REAL part's +X face (the ghost lacks it) | fails on the local-defect measures (6) while whole-image IoU stays above 0.99, and the structure lists a rendered mesh missing on the ghost |
| `ctl-wrong-skin` | a stock part with a colour-only variant (chosen at run time, FGV's `ChooseColourVariant`; the first of `WrongSkinCandidates` whose two skins show the same objects, as Ven's Stock Revamp ships skins with another model), ghost built from a snapshot naming another variant. Where every candidate has a Textures Unlimited switch, which paints one skin over all variants, or none has a colour variant left (ReStockPBR takes them away), the ghost wears the colours of the `skins=painted` case (`WrongPaint`) and the real part stays as built | fails on colour with IoU near 1 |

The missing-mesh control plants a DETERMINISTIC defect. Four flights on 2026-11-21 tried to hide a
small mesh of a stock part's ghost and showed that stock still parts carry no separable small
mesh: hiding the LV-T45's bell read IoU 0.68; an estimate over the shared box chose the animated
telescopic ladder, whose real and ghost already differed; the Mk1 pod's only other mesh is its flag
decal, which lies on the hull (0 / 331 / 283 / 0 px drawn alone, contribution 0); and measured
silhouette contributions over eight still parts found nothing between 100 px and 0.6 %: mk1pod body
147k / flag 0, landerCabinSmall base 144k / flag 0, probeCoreHex and probeCoreSphere one mesh each,
probeCoreOcto body 112k / tapas 8.7k, ladder1 three rungs at about 13.5k each, mk1-3pod flag 0 /
74 px, cupola flag 0. So the control adds the mesh to the REAL side instead:

- Subject `fuelTankSmallFlat` (the tank controls' part). After the spawn and settle, BEFORE the real
  renderer records and box are read, `PartParityCaseCapture.PlantCube` parents a
  `GameObject.CreatePrimitive(PrimitiveType.Cube)` named `PartParityPlantedCube` to the real part:
  its collider destroyed at once (`DestroyImmediate`, so it never joins the part's physics), its
  `sharedMaterial` the part's own first rendered material (it lights like the part, and nothing is
  cloned), the layer of that renderer, centred on the +X face of the real renderer box at the box
  centre, wholly outside the face (centre x = box max x + edge / 2).
- The edge (`PartParitySweepPlan.PlantedCubeEdge`, pure): the cube's `side-a` face covers 0.3 % of
  the real box's `side-a` projection (size x times size y), and is at least 12 px across at the
  ortho scale of the box grown by the cube (`PartParityCaptureMath.OrthoSize`).
- The ghost is built from the unchanged snapshot, so it lacks the cube: the real side has a small
  rendered mesh the ghost does not, exactly a ghost missing a mesh. The required outcome is
  unchanged (a view fails on a local measure, every covered view keeps IoU >= 0.99), and the judge
  also needs the structure to list at least one RENDERED real renderer missing on the ghost
  (`PartParitySweepPlan.MissingRendered`).
- The cube dies with the case: `DestroyCase` destroys it first, in the wave teardown and in the
  step's `Cleanup`, so no exit path leaves it behind.

Log lines: Info `case ctl-ghost-missing-mesh: planted cube edge=<m>m local=(<x>,<y>,<z>) box=<sx>x
<sy>x<sz> material=<name> layer=<n> tile=<px>` (or Warn `planted cube not made (...)`), Verbose
`case ctl-ghost-missing-mesh: planted cube destroyed`, and the control line `control
ctl-ghost-missing-mesh: outcome= subject=fuelTankSmallFlat setup= detail=`. The sidecar carries the
flag `control-planted:edge=<m>;local=<x>,<y>,<z>` and lists `PartParityPlantedCube` under
`structure.missingOnGhost`.

`still-animating` is never a setup fault for the judge (`TestCommandPartParitySweep.IsSetupFault`):
the views (and, for the missing-mesh control, its structure) decide every control's outcome, with
or without it.

### 4.6 Structural diff

Per side, per renderer: transform path relative to the part (with `(Clone)` stripped and the
ghost's mirror prefix mapped back), mesh name, vertex count, material / shader / main-texture names,
rendered or not, and the part-local matrix. The sidecar pairs them by path (records sharing a
path pair first on mesh and rendered state, then on mesh, then in hierarchy order) and lists: missing on
the ghost, extra on the ghost, transform differs (position > 1 mm, rotation > 0.5 deg, scale > 1 %),
material / shader / texture differs. This names the missing or extra mesh directly, is independent
of lighting, and sees differences the four views cannot (an inner mesh, a mesh behind another).

## 5. Files and contract

### 5.1 Location, harvest, archive

`<KSP root>/parsek-partparity/<label>/`. The lane's first step clears the label directory
(`op=reset`), so no earlier run's files mix in; later steps only resume.

Per sweep directory:

- `manifest.json` - schema `parsek-part-parity/1`: header (profile, `GameData` mod list, DLL hash,
  tile, views, settings), controls, every case with its raw summary, exclusions with reasons,
  progress (`complete`, `cases`, `completeCases`, `setupFaults`, `controls`, `crashed`, and the
  host guard's `hostDamaged`, `hostDamage` (`gone|parts|situation` or null), `hostDamageDetail`).
- `<caseId>.png` - the atlas; `<caseId>.thumb.png` - 2 x 128 px `side-a` pair for the grid;
  `<caseId>.part.json` - the sidecar.
- `inflight.txt` - the case(s) in flight, one id per line, plus a `#solo` line on a solo rerun
  (5.3).
- `isolate.txt` - the cases still owed a solo run, one id per line (5.3); absent when none.
- `host.txt` - the label's host baseline (`pid=`, `parts=`, `situation=`), written by its first
  `op=run` step (4.1).
- `hostdamage.txt` - the host damage record (`reason=`, `detail=`); once present every later run
  step stops at once (4.1). A torn record still stops the sweep (it reads as `gone`).

Harvest (built in P3, `run.py` `_harvest_part_parity`, pure decisions in `hlib`): right after the
drive returns (the lane's KSP has exited) and while the instance lock is still held, before the
pipelined post-quit copy or the serial verifier chain, the leg MOVES
`<instance>/parsek-partparity/<label>/` for every label the spec's `PartParitySweep` steps name
(`partparity.sweep_labels`: literal labels in the label alphabet, first-use order) into
`results/<runId>_partparity/<label>/`, instead of copying up to 1 GB into the verifier's private
copy; the verifier reads it in place.

- The move is `os.rename`; a rename that fails only because the two paths are on different volumes
  (`hlib.partparity_move_needs_copy`: errno EXDEV, Windows ERROR_NOT_SAME_DEVICE) falls back to
  copy then delete. Any other failure is recorded on its label (`result=failed`, the exception) and
  never retried by a copy; a label the instance does not hold is recorded `absent`
  (`hlib.plan_part_parity_harvest`). Either way the row reads the label as not harvested, so the
  lane reds INVALID(parity-incomplete). The record rides the result JSON at
  `verifiers.partParity.harvest`; the log line is Info `[PartParity] harvest run= label= result=
  files= bytes= wall=`.
- Its own retention pass (`hlib.select_partparity_dirs_to_prune`: the `_shots` rule, newest first,
  stop on the first budget trip, the current run's dir always kept, over `PARTPARITY_KEEP_DIRS = 6`
  and `PARTPARITY_MAX_TOTAL_BYTES = 8 GiB`) runs after every harvest, skipped in a `--slot` child
  like the shots pass, and once in `run.py --sweep-results`. Past the budget only the pictures of
  green parts go (owner rule: every picture of a red or yellow part stays): a part is green when no
  judged sweep in the results dir has it fail, warn, give a reason, or carry a page state, an
  owner flag or a gate finding (`partparity.read_sweep_pictures`, `select_green_pictures`). A sweep with nothing to keep
  goes whole; one with pictures and no readable verdicts, or an invalid one, keeps its pictures.
  A thinned label holds `green-pictures-removed.txt`, and `parity_regen.py view` skips it.
  Kept pictures lie outside the budget: measured 2026-12-27 over 71 sweep dirs, 2.3 of 13.0 GB, about 32 MB each.
- Only `manifest.json` and the `*.part.json` sidecars go to the results archive
  (`hlib.select_partparity_archive_files` into `plan_results_archive`), under
  `<runId>/partparity/<label>/` (the archive already owns `<runId>/manifest.json`); the atlases,
  thumbnails and `partparity-verdicts.json` stay in `results/` (the verdicts are also summarised in
  the archived result JSON).

### 5.2 Case sidecar (`parsek-part-parity-case/1`)

```
{
  "schema": "parsek-part-parity-case/1",
  "caseId": "...", "part": "...", "title": "...", "source": "ReStock",
  "partUrl": "...", "modelUrls": ["..."], "category": "...", "tags": ["..."],
  "skin": {"module": "ModulePartVariants", "moduleId": "...", "requested": "...", "real": "...", "snapshot": "...", "ghost": "..."},
  "state": "stowed", "context": "alone",
  "atlas": {"file": "...", "thumb": "...", "tile": 512, "rows": ["real", "ghost"], "cols": ["side-a", "side-b", "top", "bottom"]},
  "framing": {"real": {"center": [..], "extents": [..]}, "ghost": {..}, "shared": {..}, "orthoSize": ..},
  "ghostRootOffsetM": .., "layers": {"real": [..], "ghost": [..]}, "flags": ["..."],
  "views": [ {"view": "side-a",
              "realPx": .., "ghostPx": .., "andPx": .., "orPx": ..,
              "realOnlyTolPx": .., "ghostOnlyTolPx": ..,          // mismatch with no other-side pixel within 1 px
              "realOnlyBlobPx": .., "ghostOnlyBlobPx": ..,        // largest connected component, tolerance applied
              "bbox": {"real": [x,y,w,h], "ghost": [..]}, "centroid": {"real": [x,y], "ghost": [..]},
              "touchesBorder": {"real": false, "ghost": false},
              "colorOverPx": .., "colorBlobPx": .., "colorP99": .., "colorBlockMax": ..   // over the overlap; T and the 16x16 block grid in "measure"
            } ],
  "structure": {"pairs": .., "missingOnGhost": [..], "extraOnGhost": [..], "transformDiffers": [..], "materialDiffers": [..], "meshDiffers": [..], "renderedDiffers": [..]},
  "setup": {"status": "ok|skin-not-applied|spawn-timeout|still-animating|died-settling|crashed|depth-mask-unrepaired", "detail": "..."},
  "log": ["the Parsek lines emitted while this case was built, via ParsekLog.TestObserverForTesting"]
}
```

The P1 writer (`PartParityJson`) is the exact key set: its key tables list every key in
order, and every key is always written (an unmeasured value is `null`, a NaN or infinity too).
Beyond the sketch above it adds a `measure` block (coverage alpha, tolerance, connectivity,
colour metric, T, grid), per view `width` / `height`, the raw `realOnlyPx` / `ghostOnlyPx`,
`realOnlyBlobPct` / `ghostOnlyBlobPct`, `colorOverlapPx` and the per-side `matte` counts, and in
`structure` the renderer counts plus `meshDiffers` (kind, mesh, vertex count) and
`renderedDiffers` (a renderer both sides have that draws on one side only: the P0 shroud
finding). Diff entries are objects keyed by part path (`#k` for the k-th further renderer of a
shared path); missing / extra entries carry `mesh` and `rendered`, and they and the
`renderedDiffers` entries carry `nonVisual` (why the renderer shows nothing). An effect mesh (`fx`,
a Waterfall plume) the real part draws and the ghost switches off frames as an unpaired one.

The `skin` block (3.2) has the same six keys under every skin kind; a B9 case names
`ModuleB9PartSwitch`, its `moduleID` and the subtype in `requested` / `real` / `snapshot` /
`ghost` (`ghost` null for a subtype the builder models only in part, 3.2). Its flags join
`flags`: `skin-mismatch` (real != ghost) and `skin-not-modelled:b9` (a null ghost); `skin-not-applied` is the `setup.status`. A crash record
(5.3) of a skin case carries the option's `module`, `moduleId` and `requested`. The manifest's
`settings.skinsNote` says what the step's `skins=` covered.

Setup statuses: `spawn-timeout` (no vessel, or never loaded and unpacked in 20 s),
`still-animating` (captured anyway), `died-settling` (the vessel died or lost its root part while
settling, before `Prepare`, or between two views), `crashed` (a prepare that threw, or the stale
inflight rule of 5.3), `skin-not-applied` (3.2), `depth-mask-unrepaired` (4.2 step 0). A case a damaged host left unrun has NO sidecar
and no status (4.1).

Per case the KSP.log carries, under `[PartParity]`: for a B9 case one Verbose `case <id>: authored
B9 currentSubtype=<subtype> moduleID=<id> b9Index=<k> written=true|false` at spawn; for every case
that built a ghost one Verbose `case <id>: skin proof module= moduleId= requested= real= snapshot=
ghost= realMember= ghostPid= ghostRecord= ghostPath= flags=` (`realMember` names the live member
read, `ModulePartVariants.SelectedVariant` or `property CurrentSubtypeName`); the per-case
Verbose summary line (`skin=<requested>/<real> snapshotSkin= ghostSkin= skinModule=`); and a Warn
`setup fault skin-not-applied` when the request did not take.

Additive keys only after the first flight; a renamed key bumps the schema. As in the other two
systems, the C# `SchemaId` / key table and hlib's reader keys are pinned by a source-sync cell, and
`.part.json` is NOT added to `ARTIFACT_SHOTS_SUFFIXES` (it never lands in `Screenshots/`).

`caseId`: the `CaptureScreenshot` label rule (`[A-Za-z0-9._-]`, max 96), as
`<part>--<skin>[--<state>][--<context>]` with any other character mapped to `-`, lower-cased, plus an
8-hex hash of the unmapped tuple, so two skins never collide (Windows is case-insensitive). The full
names live in the sidecar.

### 5.3 Resume and crashes

A step processes cases in the stable order until its 480 s time box ends, then answers OK with
`done=false next=<index>`. The next step skips every case with a complete sidecar. So a retried
attempt never restarts from zero, and one bad part cannot stop a sweep.

`inflight.txt` (written atomically) names what is in flight. During a wave's spawn, unpack and
settle, when a bad modded part is most likely to kill KSP and every case of the wave is live, it
names EVERY case of the wave, one per line. During a capture it names only the case being
captured, and it is deleted after that case's sidecar is written. A wave that is a solo rerun adds
a `#solo` line (outside the case-id alphabet). A one-line file of the first format reads as
before. One found at step start means a previous process died with those cases in flight; the
rule (pure: `TestCommandPartParitySweep.DecideInflight` / `MergeIsolate`):

- Exactly one name: that case is recorded `crashed` (a crashed sidecar) and skipped. This covers a
  capture, a single-case wave and the solo rerun of an isolated case, so a second crash of a solo
  rerun blames the culprit.
- Several names: no case is recorded crashed. Each is owed a solo run: it joins `isolate.txt` and
  the queue runs every case owed a solo run first, one per wave (a solo case never joins a normal
  wave, `PartParitySweepPlan.WaveCandidateCount`), so the next crash names one case. A case leaves
  `isolate.txt` when its sidecar is written (including its crash record). The list lives in the
  label directory, so the isolation survives any number of further KSP restarts and time-box ends.
- A named case with a complete sidecar wins over both: the process died between its sidecar write
  and the inflight delete, so it finished.

The rule runs over the WHOLE install's case ids, not only the step's selection: the crash record
and the isolation list are written BEFORE `inflight.txt` is deleted, so a stale case outside the
next step's limit, filter, shard or `controls=false` keeps its record (a write that throws fails
the step and leaves `inflight.txt` for the next one). Lines: Warn `case <id>: setup fault crashed
(recorded from the stale inflight.txt, solo=<bool>, skipped)`, Warn `stale inflight.txt names <n>
cases (...): ... re-queued to run alone`, Info `stale inflight.txt resolved: names= solo= crashed=
isolated= alreadyComplete=`, the step-start line's `staleInflight=` and `isolate=<n>`, Info `queue:
<n> case(s) owed a solo run go first`, the wave line's `solo=`, Info `case <id>: solo rerun
finished`.

A step stopped by the seam's 540 s timeout (7) is the in-process cousin of a crash: its cleanup
runs, but `inflight.txt` stays, so the next step reads the case(s) it names under the same rule.

## 6. Measures and verdicts

The C# `PartParityMetrics` (pure, `internal static`, over `byte[]`) measures; Python decides.

Shape, per view: coverage masks at alpha >= 0.5; a real-only pixel counts only when no ghost pixel
lies within 1 px (and the mirror for ghost-only), so a 1 px MSAA edge on a thin antenna is not a
defect; the largest connected real-only and ghost-only blob (4-connected) in px and as % of the
shared box's projected area; bboxes, centroids, border touch. Whole-image IoU is kept for sorting
only: a missing skirt of 400 px on a 150 000 px tank is IoU 0.997.

Colour, over the overlap after alpha premultiply: per-pixel RGB distance; the count over T (default
24), its largest blob, the p99, and the max mean over a 16 x 16 block grid, so a wrong decal or a
dark patch is not diluted by the rest of the part. As built (P1): the distance is Euclidean over
premultiplied 0..255 RGB (one channel off by d reads d); the p99 is nearest-rank; the grid is 16 x
16 CELLS whatever the tile, and a cell counts only when the overlap fills a quarter of it; the
blob of over-T pixels is 4-connected like the shape blobs. Every colour measure reads the overlap
INTERIOR only (a pixel covered on both sides across its whole 8-neighbourhood): antialiased edge
pixels blend with the clear colour, so a sub-pixel silhouette offset would otherwise read as a
full-edge colour blob (review of P1); the shape measures own the edge, and a part thinner than 3 px
has no colour measure. The colour blob counts only a component that is more than 2 px thick somewhere
(`PartParityMetrics.LargestThickBlob`: it holds a pixel whose whole 8-neighbourhood is over T, so it
survives one 3 x 3 erosion), and counts it whole. A thinner one is a line along a model edge or seam
where the real side's own two renders disagree (its matte's `inverted` count often equals the line's
length) and a coverage tie flips run to run: 27 such warns on the 2026-11-30 view, tanks, tubes,
nosecones, decouplers, service bays, docking ports, the stowed chutes, all 1 to 2 px thick
(2026-11-30, todo PARTPARITY-EDGE-LINE-COLOUR; it retired the two per-case entries
PARTPARITY-ROTOR01-GRAY-EDGE-LINE and PARTPARITY-TRUSSPIECE-BLANKETS-EDGE-LINE). A missing thin piece
still shows as a shape blob; a colour difference over an area still reads its full size.

Verdicts (`harness/lib/partparity.py`, built in P3; every threshold is a constant at the top of
the module, starting guesses re-pinned after the first reading run against the controls and a
hand-checked sample, a re-pin needs no flight):

| Level | Rule |
| --- | --- |
| view `fail` | either largest shape blob (real-only or ghost-only, tolerance applied) exceeds 0.2 % of the projected box area (`SHAPE_BLOB_FAIL_PCT`) or 64 px (`SHAPE_BLOB_FAIL_PX`), or the largest colour blob exceeds 256 px (`COLOR_BLOB_FAIL_PX`, re-pinned from 64 after the 2026-11-21 reading runs: one-pixel texture-seam lines on identical parts reach 68-200 px, every diagnosed colour defect was 2000 px or more); "exceeds" is strict, and a percentage the C# side wrote as null is not judged |
| view `warn` | the same lines at a quarter (`WARN_FRACTION`) |
| case `fail` | the worst view, raised to `fail` by a RENDERED entry in `structure.missingOnGhost` / `extraOnGhost` that is not non-visual (each entry's `nonVisual`: `depth-mask` for a depth-only shader, `fx` for a `Waterfall/` shader, both left out of the ghost by design, and `no-mesh` for a renderer whose model gives it no mesh, which draws nothing; a sidecar without the key falls back to its path: a `Waterfall` segment or a leaf name containing `mask`), A case tagged `context-dependent` (wheels, suspension, legs, ground parts) caps a picture `fail` at `warn` with `context-pose`, since its orbital pose (suspension at full droop) is not the landed pose the ghost keeps by design (owner ruling 2026-11-22: no suspension modelling, and ReStock depth masks stay skipped on the ghost); a part whose real side carries a depth mask the ghost skips is judged like any other part, since the capture repairs the real mask to its depth-only look first (4.2 step 0; the `depth-mask` cap of 2026-11-22 was dropped once the repair flew, Appendix C); a structural or skin failure still fails. or by the skin proof's `skin-mismatch` (`partparity.skin_flags`, the exact rule of `PartParitySkinRules.GhostFlags`: a skin module with real != ghost case-insensitively, a null on one side only counting as a difference); a B9 case's unread ghost is `skin-not-modelled:b9`, a `warn`. The row also re-derives every part case's skin flags and reds `INVALID(parity-instrument)` when they differ from the sidecar's own `flags` |
| case `error` | a setup fault (`TestCommandPartParitySweep.IsSetupFault`: any status but `ok` and `still-animating`), the skin proof's `requested != real` (`skin-not-applied`), a real depth mask the capture could not repair (`depth-mask-unrepaired`, 4.2 step 0), or a non-fault case with no measured view; `still-animating` is judged on its measures |

The control cases are not judged as parts: the C# judge's recorded outcomes are the controls'
verdicts (below). Four INSTRUMENT gates run on every sweeping lane from the start, armed or not:

- Host: `progress.hostDamaged = true` (the C# guard of 4.1 stopped the sweep) is
  INVALID(parity-host-damaged), ahead of every other gate: the controls still pending and the
  sweep left incomplete are its symptoms (they stay listed among the problems), and nothing the
  sweep did not run is a part finding.

- Controls: every id of 4.5 recorded with outcome `ok`, and `progress.controls = ok` (a sweep run
  with `controls=false` proves nothing and fails this too). Else INVALID(parity-controls).
- Completeness: `progress.complete = true`; every planned case (the manifest's `cases[]`, which
  leaves the exclusions out) and every control has a complete sidecar (schema, matching `caseId`, a
  known `setup.status`, at least one view unless the status is a setup fault, and a case with views
  names an `atlas.file` that was harvested) or a recorded setup fault; `isolate.txt` owes nothing and no `inflight.txt` is left. Else INVALID(parity-incomplete).
- Python recompute: every control with an atlas plus `ceil(2 %)` of the part cases with an atlas
  (at least one), drawn by `random.Random(<runId>)` from the sorted ids, so a run's sample is
  reproducible from its id. The atlas is decoded with `harness/tools/gui_mirror.py`'s `read_png`;
  per view the two tiles (row 0 real, row 1 ghost, column = the view's index in `atlas.cols`) give
  coverage at alpha byte >= 128, the tolerant mismatch (a real-only pixel counts only with no
  ghost-covered pixel in its 8-neighbourhood, and the mirror), the largest 4-connected blob of each,
  the bboxes, the centroids at pixel centres, the border touch and IoU (1 when both sides are
  empty), exactly `PartParityMetrics.Measure`'s definitions. Every count, bbox and border flag must
  equal the sidecar's; centroids and IoU agree within 1e-9. Rows are Python integers, so the
  dilation and the counts are whole-row bit operations and the blobs are found over row runs
  (about 0.02 s per 4-view 512 px case). Any difference, an unreadable atlas or an atlas whose
  layout disagrees with the sidecar is INVALID(parity-instrument). Measured on the green P2 flight's
  `pp1` directory: all 28 sidecars (8 controls, 20 parts) recompute with zero differences.

The row's status: INVALID when any gate fails (the host first, then the controls, then the
recompute, then completeness; across labels the same order); else REPORT, or, armed, FAIL on any `fail` case and PASS otherwise. An `error` case
never fails an armed lane (it is a setup fault, not a ghost finding). The row logs one Info line
`verify partParity status= gating= subkind= label= status= cases= pass= warn= fail= error=
controls= complete= recompute= mismatches= worst=[<id>(<verdict>:<first reason>),...]` (the five
worst cases), one Warn per problem, and writes `partparity-verdicts.json`
(`parsek-part-parity-verdicts/1`: thresholds, counts, the three gates, the recompute sample and
mismatches, every part case's verdict and reasons) beside each sweep.

## 7. The seam verb

`PartParitySweep label=<label> [op=reset|run] [filter=<csv of globs>] [source=<csv>] [skins=default|all|scaled|shaped|painted]
[views=required|all|<csv>] [tile=256..1024] [shard=<k>/<n>] [limit=<n>] [controls=true|false]
[maxSeconds=<60..480>] [settleProbe=true|false]`

- Scene `RequiresFlight` with an orbiting active vessel (refusals for a landed or suborbital host).
- In `DEFERRED_SEAM_VERBS`; the spec's step budget is at most 540 s (S8). A step answers OK
  `label done=true|false next= cases= complete= crashed= setupFaults= controls=ok|bad|pending wall=
  hostDamaged=true|false hostDamage=none|gone|parts|situation`. The two host keys are last, so a
  pin written for the first nine keys still matches; a step the host guard stopped (4.1), and every
  later step of that label, answers OK with `done=false hostDamaged=true`, never a refusal.
- Timeout: the applier keeps the runner's step iterator and, on the 540 s timeout, DISPOSES it
  before `StopCoroutine` (which only abandons an iterator, so no `finally` would run). `RunStep`
  releases everything in a `finally` (`StepContext.Cleanup`: idempotent, safe between waves,
  mid-spawn / settle, between two views of a case and in teardown; it kills the spawned vessels,
  destroys the ghosts with their cloned materials, releases the capture camera, render targets and
  readback texture, and restores the case-log observer that held the tile arrays), after disposing
  the nested iterators: every iterator the runner drives by hand is disposed in its own `finally`,
  so the dispose reaches the innermost one (the case's observer `finally` included). A stopped step
  logs Warn `PartParity step abandoned label= op=: stopped before its end, cleanup ran
  (observerRestored= casesDestroyed= captureReleased= faults=) ...`; a step that ends normally logs
  the same tokens on a Verbose `step cleanup:` line. The in-game cell disposes the steps it drives
  the same way.
  A spec lists enough `op=run` steps for the measured case count; a step after completion answers
  `done=true` at once. `skins=all` is how a lane covers every skin of the full part list on an
  install (3.2); each `op=run` step logs one Info `skin cases: skins=<all|default|scaled>
  install=<n> (base= variant= b9=[ scaled=]) planned=<n> (...)` line after enumeration, the
  install's cases by kind and the ones its selection planned, so the chunk size can be re-read
  from a flight.
- `shard=k/n` takes every case whose stable index mod n == k-1. The parallel runner dispatches
  distinct lanes, so a shard is its own committed spec (`PP-1a`, `PP-1b`, ...), added only after the
  single-slot runtime is measured.
- Role: not inert (it spawns and removes vessels); the lane runs on a staged throwaway save and
  quits without saving.
- Wiring: the standard additive-verb list (`TestCommandVerbs.ImplementedVerbs`, the dispatcher
  scene table, the executor method, the addon case and completion routing, hlib
  `IMPLEMENTED_SEAM_VERBS` / `SEAM_VERB_TAIL_ROLE` / validate hook / reason tables, their source-sync
  cells). Pure half `TestCommandPartParitySweep.cs`; applier `ParsekTestCommandAddon.PartParitySweep.cs`.

A Ctrl+Shift+T in-game category `PartParity` (single-run, `AllowBatchExecution = false`) drives the
same engine with a small default filter for dev-install runs; adding it re-runs
`harness/tools/lane_catalog.py` in the same commit.

## 8. The viewer (web app)

Built in P4: `harness/tools/part_parity_view.py <dir> [<dir> ...] [--baseline <dir>] [--out <dir>]
[--images auto|copy|in-place]`, stdlib only, tests in `harness/lib/test_part_parity_view.py` (CI
discovers `lib/` only). Inputs are sweep directories (shards, or two profiles such as stock and
ReStock); a `NAME=<dir>` argument names a sweep's profile. Output is a static site: `index.html`
(vanilla JS and CSS inline, no CDN, offline from `file://`) and `data.js`, every manifest and
sidecar as one JS literal (`window.PARITY_DATA = {...};`), because `file://` cannot `fetch` JSON.
Images are never re-encoded: they are referenced in place by relative path (the default, output
`<first dir>/viewer/`), or copied under `<out>/img/<k>/` (the default when `--out` is given, and
the automatic fallback for a sweep on another drive, where no relative path exists). The tool
refuses to write into the repository tree, except the gitignored `harness/results/`.

Layout: a pure core (`build_site_data` and its helpers: case rows, trigger lines, part and skin
grouping, filter values, regression diff, cross-profile links, the `data.js` literal) and a thin
I/O shell (`load_sweep`, `plan_images`, `main`). Every verdict comes from `partparity.py`
(`judge_case` / `judge_view`), and the sweep header's gates are its `check_controls` /
`check_completeness`. Nothing on the page records or overrides a verdict: the tool detects, the
owner verifies.

The page is ONE continuous scroll, with no click per part (owner rulings, 2026-11-21):

- **Sticky header**: the counter of part cases by verdict (fail / warn / error / pass) and the
  controls ok count; three filters, verdict (with "flagged": fail, warn, error), source and a
  search box; sort flagged-first or by name; a toggle for the difference tile. In regression
  mode a fourth filter, baseline (moved / new / same). Filters hide whole part groups.
- **Legend**: the two identity colours, blue `REAL part (stock KSP)` and magenta `GHOST (Parsek
  reconstruction)`, chosen apart from the verdict colours (green pass, amber warn, red fail,
  grey error). Every tile carries its side's caption bar and frame in its identity colour.
- **Sweeps** (collapsed unless a sweep is incomplete or its manifest is bad): profile, label,
  directory, DLL hash, GameData mods, tile and views, settings, completeness, exclusions, the
  verifier row's recompute when `partparity-verdicts.json` sits in the directory, the view
  limits of 4.3, and the verdict lines.
- **Controls**: their own section, collapsed when all are ok, open with a red border when any
  is not. Each control shows its views like a skin, with its subject and required outcome. A
  control's chip is its recorded outcome, never a part verdict (6).
- **Parts**: one block per (profile, part), its border the part's worst verdict, ordered fail,
  warn, error, then pass (an error is a setup fault, not a ghost finding, so it ranks below
  warn). The header holds the title, name, source, the skin count and the trigger line: what
  fired, in plain words from `partparity.py`'s reasons ("ghost missing mesh X", "shape blob 312
  px in side-b", "skin mismatch: real=Gold ghost=Bare", "colour blob 98 px in top"; a part with
  several skins names the skin). It also links to the same part in another loaded profile.
  Inside the block, one sub-block per skin in the order base, `ModulePartVariants` variants, B9
  subtypes (the C# sorts a part's cases by skin ordinal, so manifest index order is that order),
  each with its own thinner border in its own verdict colour and its own trigger line. Inside a
  skin, one row per view: REAL | GHOST | DIFFERENCE, at the same size and crop, then the view's
  verdict chip, its shape blob, colour blob and IoU, and its trigger. A collapsed "details"
  disclosure under each skin holds the per-view measure table, the structural diff, the skin
  proof (mismatched names highlighted), tags, flags, part and model urls, modules (when a
  sidecar carries them), setup detail, the baseline changes and the captured log lines.
- **Tiles** are CSS crops of the atlas (`background-size` of cols x 100 % by rows x 100 %,
  `background-position` at the view's column and row). The difference tile stacks the two crops
  on black with `mix-blend-mode: difference` inside `isolation: isolate`, so an identical pair
  reads black. No canvas (pixel reads are blocked on `file://`). Clicking a tile opens that view
  at 1:1 in a dialog. Per-tile PNG crops were not used: they would need a stdlib PNG decode and
  re-encode of every atlas (minutes over a sweep) and multiply the files on disk, while one
  atlas per case is one request for all of its tiles.
- **Scale**: each part block has `content-visibility: auto` and a `contain-intrinsic-size`
  estimate. An `IntersectionObserver` builds its body and sets its atlas as the tiles'
  `background-image` 1500 px ahead of the viewport, and drops the images again when the block
  scrolls away, so 1500 atlases never decode at once. Measured on a synthetic 1508-case sweep
  cloned from the P2 directory: `data.js` 9.5 MB (about 6.3 KB per case, mostly the captured
  log lines), written in 6 s; at load the page builds 3 of 500 part bodies (4573 DOM nodes) and
  sets 48 tile layers.
- **Navigation**: `#case=<profile>/<caseId>` scrolls to that skin (to the part header when it
  is the part's first skin), clearing any filter that would hide it; `j` / `k` step part to
  part through the visible groups and update the anchor; `/` focuses the search. Light and dark
  follow `prefers-color-scheme`.
- **Regression mode** (`--baseline <dir>`, repeatable): cases pair by case id within paired
  profiles (same name, else the one unmatched profile on each side; two against one stays
  unpaired, so nothing is compared by guess). A case is `moved` when its verdict, setup status,
  rendered missing / extra counts or live skin names changed, or its worst shape blob or colour
  blob moved by more than 8 px, or its minimum IoU by more than 0.002; else `same`; `new` when
  the baseline lacks it. Baseline-only cases are listed as gone in the sweeps box.
- **Pinned regression mode** (`--pinned [<dir>]`, P5; default `harness/partparity`): the same
  filter and chips, but each sweep is compared with the COMMITTED baseline section of its
  manifest's profile and label and the accepted list, through `partparity.gate_sweep` itself: a
  case is `moved` when the armed gate would red on it, `new` when the baseline lacks it, else
  `same`; its baseline row lists every gate finding (accepted fails, near-line fails and moves to
  the better side as notes). `--pinned` and `--baseline` are exclusive.
- **Profile name**: the manifest's `profile` when it is a plain name, else the sweep's `label`,
  else the directory name, with a note. Finding (P4): the P2 / P3 writer records `..` on the
  harness installs (`PartParityCaseCapture.ProfileName` takes the last segment of
  `KSPUtil.ApplicationRootPath`, which ends in `KSP_x64_Data/../`), so today every sweep is
  named after its label.
- GIF / APNG strips (9.2): built by P7 M5 for motion cases (`--gif`, Appendix H.5); a case row's
  `strips` slot carries the motion atlas and the animation, None on every other case.

Images are not published as an Artifact (a sweep is hundreds of MB; 16 MB page limit).

## 9. Extensions

### 9.1 States and contexts

A state case drives the stock action on the real part (the module's own KSPEvent / KSPAction, as
the `PartAction` seam presses one), waits for the module's done signal, then builds the ghost two
ways a real recording plays it: from the stowed snapshot plus the transition events the recorder's
own pollers emit for the action (a deploy during a recording), and from the deployed snapshot plus
its start seeds (a recording that starts deployed), so the event path, the seed path and the
snapshot baseline (`SnapshotPartBaseline` / `ApplySnapshotBaselines`) are all tested. The Mk16-XL
canopy (semi, full) lives here, deployed by stock in the air near KSC (owner ruling 2026-11-22). Context cases author small assemblies on named attach nodes (FGV's
`AuthorPartNode`) and frame on the subject part; FGV's six configurations become context cases.
The concrete P6 plan (families, actions, routes, case ids, verdicts, viewer, budget, work
breakdown) is Appendix D.

### 9.2 Animation strips and GIFs

For parts that move (antennas, solar panels, radiators, gear, cargo bays, ladders, robotics): K
frames (default 12) at the same NORMALISED time t in [0, 1] on both sides instead of racing two
real-time animations. Real side: the module's `AnimationState.normalizedTime = t`, `speed = 0`,
`Animation.Sample()`. Ghost side: the same t through the ghost's own deploy-pose application, so an
animation the ghost cannot follow shows as frames that drift apart. Robotics: the servo target swept
over its range in K steps, the ghost driven through its robotic playback with the same values.
The atlas gains a frame axis; per-frame measures give a curve. The viewer plays real and ghost in
lock-step with a scrubber. GIF / APNG files are written by `part_parity_view.py --gif` (stdlib, the
`gui_mirror.py` PNG codec plus a small LZW / palette writer), not in the browser, where `file://`
blocks the pixel reads an encoder needs. The concrete P7 plan is Appendix H: it keeps the real
side's clip live (a sampled real side cannot show a ghost that starts late or snaps) and poses the
ghost afterwards at each real frame's exact UT.

### 9.3 Plumes and other FX

Real engine: activated on its independent throttle, `CheatOptions.InfinitePropellant` for the
step, held on a test stand so thrust never moves it. Ghost: built through the D2 seam, primed
hidden, then brought onto the screen exactly as production's first visible frame restores its
engine and RCS effects. Particles are stochastic: each effect is compared as coverage and colour
accumulated over many frames on every side after its warm-up, plus the live particle statistics
and a deterministic FX inventory, never single frames. On Waterfall installs the real plume is
`ModuleWaterfallFX` and the ghost falls back to pristine stock / ReStock particles, so those cases
are `reference` (shown, measured, never gated; owner ruling 2026-11-21), and a Waterfall-free
ReStock profile judges ReStock's own plumes (owner ruling 2026-11-22). Heat glow
(`ModuleAnimateHeat`) and the light a lamp casts are deterministic state cases; stock reentry and
blackbody glow have no real side the capture camera can see and get a later flight-camera
reference lane. The concrete P8 plan is Appendix E.

## 10. Harness lanes

- `PP-1-part-parity-stock` on `stock-minimal`, `PP-2-part-parity-modded` on `modded-compat`, tier
  `operator`, one slot. Fixture `eva2-lko-crewed`. Steps: FGV's setup, settings off,
  `PartParitySweep op=reset`, N x `op=run skins=all controls=true`, quit without saving.
- Phase-1 gating: every step answered OK, the controls behaved, the sweep reached `done=true`, every
  non-excluded case has a complete sidecar or a recorded setup fault. Parity verdicts are report-only.
- As built (P3): PP-1 sweeps `skins=all` in TWO `op=run maxSeconds=480` steps (budget 540 each,
  `runtime.budgetSeconds = 1800`), sized from Appendix C (about 0.7 s per case, 468 parts after the
  11 exclusions, about 940 cases with every skin: about 660 s against 960 s of steps). PP-2 is the
  same shape with label `pp2` and THREE run steps (`budgetSeconds = 2400`; about 1500 cases, about
  1050 s against 1440 s). Both declare `[expectations.partParity] gating = false` and keep the P2
  log pins (the run-step line with `crashed=0 controls=ok`, the applier's OK line) as a second
  guard; `[retry] policy = "none"` (a retry's `op=reset` would discard the sweep). A last step that
  still answers `done=false` reads INVALID(parity-incomplete): add a step. A sweep the host guard
  stopped (4.1) reads INVALID(parity-host-damaged): re-fly it, nothing about the unrun parts is
  known. The verdict classes are terminal INVALID(`parity-controls` / `parity-instrument` /
  `parity-incomplete` / `parity-host-damaged`), placed after the
  analyzer and ahead of the contract verifiers in `hlib.classify_verdict` (a bad control also
  misses the step-line pin, and must not read as a log-contract red), and PARSEK-FAIL(`part-parity`)
  for an armed failing case. The armed set is pinned by `PARTPARITY_ARMED_SPECS` in
  `harness/lib/test_hlib.py`: empty as shipped, PP-1 to PP-4 from P5 (Appendix F).
- `[Parsek][ERROR]` stays forbidden by the log validator; an ERROR a modded part provokes is a finding
  to file, never a suppression.
- Verifier row `partParity` (`harness/lib/partparity.py`, pure): controls, completeness, verdicts,
  the Python recompute sample, and from P5 the baseline compare against
  `harness/partparity/baseline-<profile>.json` (raw measures only) and
  `harness/partparity/accepted.toml` (case / view / measure, reason, todo id). Once armed
  (`gating = true`, the saveparse arming rule), a newly failing case or a measure moved past its
  tolerance reds `PARSEK-FAIL(part-parity)`.
- Each ghost-visual defect the sweep finds is filed in `docs/dev/todo-and-known-bugs.md` with its
  case id; the fix removes the accepted entry and re-pins the baseline in the same commit.
- As built (P5, 2026-11-23). The baseline is `harness/partparity/baseline-<profile>.json`, one
  section per sweep label (`pp1` / `pp3` / `pp5` on stock-minimal, `pp2` / `pp4` / `pp6` on
  modded-compat). A section names its reading runs and their DLL hashes and holds, per planned part
  case, the setup statuses seen and, per judged view (a state case's routes as `event:<view>` /
  `start:<view>`), the band `[lo, hi]` over those runs of four raw measures: `realOnlyBlobPx`,
  `ghostOnlyBlobPx`, `colorBlobPx`, `iou` (a band equal to the identical-sides value, 0 px or
  IoU 1, is left out). No verdict is stored: verdicts are recomputed from the sidecars, so a
  threshold re-pin needs no new baseline. Controls are not baselined (their recorded outcomes are
  the instrument gate). `harness/partparity/accepted.toml` (`schema = 1`, `[[accepted]]` rows:
  `case`, optional `profile`, `view` (`*`, a view, or `event:` / `start:` + view), `measure`
  (`shape-blob`, `color-blob`, `iou`, `structure`, `skin`, `hidden`, `drawn`, `flag:<flag>` with an optional
  trailing `*`, or `*` for every picture measure and nothing else), `reason`, `todo`, optional `noisy` and `kind`) names every known difference; a
  placeholder reason or todo is refused, and a cell checks every todo id against the todo headers.
  The gate (`partparity.gate_sweep`, run by the row on every sweep, gating only when armed) reds
  `PARSEK-FAIL(part-parity)` on: a measure that left its band past its tolerance on the WORSE side
  (`drift`; more blob pixels, a lower IoU), unless a `noisy` entry covers it; a fail reason no
  entry covers when the reason is qualitative (a missing / extra rendered mesh, a skin mismatch,
  a fail-floor state flag) or the case has no baseline (`unaccepted-fail`); a baselined case the
  sweep no longer plans (`gone`); no section for the label or an unreadable file (`no-baseline`).
  A numeric fail on a baselined case inside its band's tolerance is a `near-line-fail` note: a
  case that sits near a fail line in every run is judged by the drift rule, so colour noise near
  the 256 px line cannot flake the gate. A non-noisy entry waives only the fail verdict, so an
  accepted difference that grows still reds. Hidden renderers, unbuilt ghosts and `state-not-*` flags red whatever the verdict, and a
  baselined case that could not be measured makes the armed row INVALID(parity-incomplete)
  (Appendix F). Moves to the better side,
  new passing cases and entries that matched nothing are notes, written to
  `partparity-verdicts.json` (`gate`) and the summary line (`gate=ok|red reds= drift= ...`).
  Tolerances and their measured basis: Appendix F. The writer and checker is
  `harness/tools/part_parity_baseline.py` (`write` refuses while a reading run holds an unaccepted
  fail, printing a TOML block per reason with the reason and todo left empty; `check`, `spread`,
  `accepted`).
- FX cases (2026-11-24, "PP-7 armed" in Appendix F). A plate case owes its one view, `plate`. A case
  entry may hold `fx`: per judged FX entry (`<route>:<view>:<layer>`) and compare key, the band of
  the raw values over the runs, kept when some run read half the measure's fail line or more. A
  standing numeric FX fail of a baselined case is a `near-line-fail` note inside that band's
  tolerance and a `drift` red past it; presence, smoke and a missing or extra asset red unless an
  entry names them. `fxUnmeasured` holds what the runs could not judge (a skipped or empty layer, a
  null value, an extra effect held at `warn`); anything else of that kind is `unmeasured`. A
  waiver stretches an FX limit by `FX_FAR`, it lifts none.
- `PP-11-part-parity-mod-parts` (authored 2026-11-26, todo GHOST-B9-SUBTYPE-TRANSFORMS): PP-2's
  shape on modded-compat narrowed with `source=UtilityWeight,SHED` to the two pinned part mods
  the owner asked for (Utility Weight 2.0.0, PicoPort 0.1.6.4; `harness/provision/pins.toml`).
  It is the live proof that a B9 size subtype (`TRANSFORM scaleOffset`) reaches the ghost: about
  33 cases, report-only; its `pp11` baseline was pinned from `2026-11-27_1808` / `_1810`. The same parts also
  enter PP-2, whose `pp2` section was re-pinned from `2026-11-27_1813` / `_1829`.
- Re-pin 2026-11-30 (merged main 274ba0fd8 with the part parity fix round #2910 to #2919): `pp2`
  from `2026-11-30_1923` / `_1941` and `pp4` from `2026-11-30_1858` / `_1910`, all PASS armed with
  `gate=ok` against the sections they replaced (PP-2 improved 33 / 34, PP-4 26 / 24). `pp1` and `pp3`
  were flown once each (`_2009` / `_2019`, `gate=ok`, improved 0 / 2 on noisy cases only) and kept.
  The accepted list is unchanged: the entries that matched nothing are noisy ones (sun trackers,
  wheel droop, KE-1, seam rows), which two runs cannot retire.
- `PP-70-part-parity-firespitter-motion` and `PP-71-part-parity-firespitter-states` (green
  2026-12-25 on their first flights; todo FIRESPITTER-WINGS) on `modded-planes`, `source=Firespitter`: the
  `module-pose` family (D.13) in motion (`motion=all`, 18 cases) and at its end poses
  (`states=deployed`, 8 cases). Report-only. Both also pin one flap and one air brake case line with
  `poseEvents=` above 0, so a green run cannot have pressed none.

## 11. Code layout

| File | Role |
| --- | --- |
| `Source/Parsek/TestCommands/TestCommandPartParitySweep.cs` | Pure: args, refusals, case order, sharding, case ids, resume decision (the inflight / isolation rule of 5.3), payload. |
| `Source/Parsek/TestCommands/PartParityMetrics.cs` | Pure: mask from two clears, tolerance mismatch, blobs, bbox, centroid, colour statistics. |
| `Source/Parsek/TestCommands/PartParityStructure.cs` | Pure: renderer record pairing and the structural diff. |
| `Source/Parsek/TestCommands/PartParityJson.cs` | Pure: manifest and sidecar model + invariant writer (`MapGeometryJson` pattern), `SchemaId`s. |
| `Source/Parsek/TestCommands/PartParityFramingRule.cs` | Pure: the framing rule of 4.2 (paired box, the 2x reach for unpaired real renderers, dropped list, `ghost-outside-real-bounds`). |
| `Source/Parsek/TestCommands/PartParityImaging.cs` | Pure: the PNG encoder (`PartParityPng`), atlas and thumbnail (`PartParityImage`). |
| `Source/Parsek/TestCommands/PartParityJsonReader.cs` | Pure: a minimal JSON reader, so each step rebuilds the manifest from the sidecars on disk. |
| `Source/Parsek/TestCommands/PartParitySweepPlan.cs` | Pure: wave slots and the solo-wave cut, the settle rule, the controls' required outcomes and their judge, manifest summaries, the cleanup tokens. |
| `Source/Parsek/TestCommands/PartParityAnimationHold.cs` | Pure: whether the animations a part still plays can move it (4.1). |
| `Source/Parsek/TestCommands/PartParitySettleProbe.cs` | The report-only settle probe of 4.1 (`settleProbe=true`): pure timing, totals and lines + the live reading. |
| `Source/Parsek/TestCommands/PartParityCaseAuthoring.cs` | Pure rules (`PartParityCaseRules`: exclusions, model urls, source, tags) + live enumeration, part node authoring (the variant in both keys, a B9 option's subtype) and the live skin read (`LiveSkinName`). |
| `Source/Parsek/TestCommands/PartParitySkinRules.cs` | Pure (P3): the `skins=all` enumeration over ConfigNode part configs (`EnumerateSkinOptions`, `CaseKeys`), B9 authoring into the PART node, the snapshot read-back, the skin proof's request and flags (`skin-mismatch`, `skin-not-modelled:b9`, `skin-not-applied`), the reflection read of a B9 module's subtype, the per-step counts. |
| `Source/Parsek/TestCommands/PartParityModulePose.cs` | The `module-pose` family (D.13). Pure: the press table, the enumeration from `ModPartModuleTable`, the authored rest, the done rule, the frame rate line. Live: the press, the recorder's poll, the active vessel tick, the ghost reads. |
| `Source/Parsek/TestCommands/PartParityCapture.cs` | Live: camera, light rig, hide / render / read / restore (`PartParityCaptureMath` is its pure camera math). |
| `Source/Parsek/TestCommands/PartParityCaseCapture.cs` | Live: one case in the order of 4.2 (records, seeds, ghost, framing, views, files) and the manifest writer. |
| `Source/Parsek/TestCommands/PartParityDepthMaskRepair.cs` | Pure decisions (module rule, reference states, needs-repair, the prefab-time body rule, outcome, flag, summary line) + the live reflection repair of 4.2 step 0. |
| `Source/Parsek/TestCommands/PartParityHostIntegrity.cs` | Pure: the host-integrity guard of 4.1 (the damage decision, its detail and Warn line, `host.txt` / `hostdamage.txt`) and the case-vessel-lost rule. |
| `Source/Parsek/TestCommands/PartParitySweepRunner.cs` | Live: the step and wave coroutine (`RunStep(args, onDone)`), shared by the seam verb and the in-game cell. |
| `Source/Parsek/TestCommands/ParsekTestCommandAddon.PartParitySweep.cs` | Thin applier: starts `PartParitySweepRunner.RunStep` and answers the seam. |
| `Source/Parsek/Ghost/GhostPlaybackEngine.*` | The extracted build-and-initialise seam (D2), `GhostPlaybackEngine.InitializeBuiltGhostVisuals(state, buildResult, traj)`, the engine's own load path (`TryPopulateGhostVisuals`) rewired through it. Proof of no behaviour change: `il_compare.py` before / after reports only the new method and the caller's body, and inlining the seam's body back at the call site gives the caller's old body exactly (`--fold` models moves between types, not an extract-method). The loop-reuse re-init (`SpawnDestroy`) and the KSC spawn run other subsets (no pivot; KSC passes no trajectory) and stay as they are. Activation stays the engine's deferred `ActivateGhostVisualsIfNeeded`. P2 adds the seed-prefix prime (4.2 step 3): `ApplyPartStateForFrame` and `StopVisualFxForFrame` extracted from `ApplyFrameVisuals` (proved the same way: the multi-seam inline fold of both gives the old body), composed by `PrimeHiddenPartStateAtUT`. |
| `Source/Parsek/Ghost/GhostVisualBuilder*`, `GhostTypes.cs` | The applied-skin record (P3): `AddPartVisuals` hands out a `GhostAppliedSkin` (variant name + resolution path) for each part with a `ModulePartVariants`, `AdvanceTimelineGhostBuild` keys it by persistentId on the pending build, `CompleteTimelineGhostBuild` moves it onto `GhostBuildResult.appliedSkins`, read through `TryGetAppliedSkin`. Read-only: nothing in the build or playback reads it. Proof of no behaviour change: `il_compare.py` before / after reports only the new type, the two fields, the accessor and the bodies of `AddPartVisuals`, `AdvanceTimelineGhostBuild`, `CompleteTimelineGhostBuild` and the pending build's constructor, and each of those bodies is the old one with instructions INSERTED only (locals mapped back, every branch target checked through the instruction map; the one substitution is the call's new `out` parameter). |
| `Source/Parsek/InGameTests/GhostCoOrbitalRig.cs` | `SpawnCoOrbital` (log tag passed in), `UniqueFlightIds`, `AuthorPartNode` (writes `moduleVariantName` and the `ModulePartVariants` `selectedVariant`), `TryBuildGhostFromLiveVessel` (snapshot, throwaway recording, timeline build, the D2 seam) and `NeutralisePhysics`: moved out of `FairingGhostVisualInGameTests`, used by both, FGV's nodes and log lines unchanged. |
| `Source/Parsek/InGameTests/PartParityInGameTests.cs` | Ctrl+Shift+T entry. |
| `harness/lib/partparity.py` + tests | Pure manifest reader, verdicts, recompute, verifier row, baseline compare. |
| `harness/tools/part_parity_view.py` + `harness/lib/test_part_parity_view.py` | The viewer (8); the GIF / APNG writer later (9.2). |
| `harness/partparity/baseline-<profile>.json`, `harness/partparity/accepted.toml` | P5: the committed baseline and accepted list (10, Appendix F). |
| `harness/tools/part_parity_baseline.py` + `harness/lib/test_partparity_gate.py` | P5: the baseline writer / checker / spread tool; the gate's tests and the committed-file cells. |

`Parsek.csproj` gains NO Unity module reference: PNGs are written by the P0 spike's own encoder
(`PartParityPng`, zlib over `System.IO.Compression.DeflateStream`, filter 0, colour type 6; xUnit
round-trips it against a spec decode), so `UnityEngine.ImageConversionModule` and `EncodeToPNG` are
not used. No new mutable statics (sweep state lives on the
coroutine and in the label directory). Everything is automation-only and inert unless the seam is
armed or the in-game test is launched: no player-facing surface.

Logging: one `[PartParity]` Info line per wave (cases, setup faults, wall, memory) and one per step
summary; per-case Verbose lines; Warn for a setup fault.

## 12. Plan

| Phase | Content | Done when |
| --- | --- | --- |
| P0 (DONE 2026-11-21, Appendix B) | Capture spike on both harness installs, stock and ReStock / ReStock+ parts: `Camera.Render` into an MSAA target, resolve, double clear, ortho with KSP shaders, light rig, `pixelLightCount`, `masterTextureLimit`, `forceRenderingOff`. | Pictures read by eye; every unknown in 4.4 answered and written into this doc. |
| P1 | Pure halves + xUnit (measures on synthetic masks incl. shifted / rotated / missing-blob shapes, structural diff, sharding, case ids, resume decision, JSON writer, args); `GhostCoOrbitalRig` extraction; D2 seam extraction with the IL fold proof. | `dotnet test` green; FGV-1 flown green on the refactor. |
| P2 (DONE 2026-11-21, Appendix C) | Capture engine + verb + in-game test + files; controls; default skins; a 20-part dev run. | Controls behave; per-wave wall time measured; chunk size set from it. |
| P3 (DONE 2026-11-22, Appendix C) | All skins, tags, skin proof, structural diff; harvest leg; `partparity.py` row; lanes PP-1 / PP-2 report-only. C# half BUILT (not flown): `skins=all` enumerates every `ModulePartVariants` VARIANT and every `ModuleB9PartSwitch` SUBTYPE one module at a time (3.2), B9 authored as `moduleID` + `currentSubtype`, the full skin proof (`requested` / `real` / `snapshot` / `ghost`) through the new `GhostBuildResult.TryGetAppliedSkin` record (IL proof: insertions only, 11), flags `skin-mismatch` / `skin-not-modelled:b9`, per-step `skin cases:` counts. Finding: the ghost builder applies no B9 subtype, so every B9 case reads `skin-not-modelled:b9`. Harness half (verifier row, lanes) separate. Harness half BUILT 2026-11-21 (5.1, 6, 10: the harvest leg, the row with its three instrument gates and the Python recompute, PP-1 widened and PP-2 authored); status in `autotest-status.md`. Flown 2026-11-22: PP-1 `2026-11-22_0033` and PP-2 `2026-11-22_0045` PASS attempt 1 after two reading pairs; 16 ghost defects fixed (PRs #2745, #2749), the detector re-ruled, 4 report-only fails left (todo GHOST-PARITY-RESIDUALS-2026-11-22). | First full reading run on both installs; thresholds re-pinned; findings filed. |
| P4 | Viewer (8). BUILT 2026-11-21, not yet read by the owner on a full sweep: one continuous page grouped part > skin > view, REAL / GHOST / DIFFERENCE per view with fixed identity colours, verdicts and trigger lines from `partparity.py` only, flagged parts first, filters verdict / source / search, controls in their own section, the sweep header with partparity's gates, regression mode, cross-profile links, a lazy build for about 1500 cases; run on the P2 directory `pp1-2026-11-21-p2`. Finding: the manifest's `profile` reads `..` (8). The full sweeps it is meant for exist since 2026-11-22 (`2026-11-22_0033` / `_0045`, Appendix C). | Owner reads the full stock + ReStock site. |
| P5 (DONE 2026-11-23, Appendix F) | Baseline + accepted list; gate armed after a second matching reading run. BUILT: `partparity.gate_sweep` (10), `harness/partparity/baseline-<profile>.json` for all six labels, `accepted.toml` (72 entries), `part_parity_baseline.py`, the viewer's `--pinned` mode (8), the real-vs-real control's noise allowance (4.5). PP-1 to PP-4 armed; PP-5 / PP-6 report-only (canopy airflow). | A deliberately broken ghost (mutation) reds the armed lane. |
| P6 | States and contexts (9.1); FGV configurations migrated. DONE (PP-3 / PP-4 armed, PP-5 / PP-6 report-only; Appendix D): 12 transformation families, two ghost routes per state case, the jettison node contexts, chutes deployed for real in the air near KSC, the FGV fairing contexts, new report-only lanes PP-3 / PP-4 (orbit) and PP-5 / PP-6 (air). | Chute and deployables covered: every in-scope state case on both installs has a sidecar or a recorded setup fault, the state controls behave, the press gate holds, the owner reads stowed and deployed side by side. |
| P7 | Animation strips + GIF / APNG (9.2). DONE (PP-14 / PP-15 armed 2026-12-04; Appendix H): motion cases for the P6 families reached by motion plus servos and control surfaces; the real clip live, frames every T / 8 from the press, the ghost primed afterwards at each real frame's UT (same time) and at the same progress; timing measures (lag, duration ratio, curve shape, snap, steps) judged, per-frame pictures report-only; timing controls (real-vs-real, slowed and late ghosts); new report-only lanes PP-14 / PP-15 and an air label in PP-5 / PP-6; four motion defects read from the code (H.6). | Antennas, panels, robotics scrubbed in lock-step. |
| P8 | Plumes and FX (9.3). DONE (PP-7 armed 2026-11-27, PP-8 to PP-10 report-only; Appendix E): engine plumes and smoke, RCS puffs (the ghost's all-nozzle firing a known difference, owner ruling R4), engine and RCS glow (body atlas), `ModuleAnimateHeat` glow, the light a lamp casts on a plate; stochastic effects compared as accumulated coverage and colour from 8-bit tiles with split-half convergence and broken-plume controls; Waterfall cases reference-only; a Waterfall-free `modded-restock` profile; new report-only lanes PP-7 / PP-8 / PP-9 (orbit), PP-10 and a jet label in PP-5 / PP-6 (air); a later flight-camera reentry reference lane (R1). | Engine plumes compared on stock and on ReStock without Waterfall; reference-only on Waterfall: every in-scope FX case on every install has a sidecar or a recorded setup fault, the FX controls behave, the owner reads real and ghost plumes side by side. |
| P9 | Effects Parsek builds itself. PARTLY DONE (FXC-1, SPL-1 and PP-12 flown, FXC-2 not made; Appendix G): explosions (stock FXMonger on both sides and Parsek's stand-ins), the decouple / joint-break puff, launch dust against stock `ModuleSurfaceFX`, reentry fire, glow and char against stock `AerodynamicsFX` and blackbody; bursts sampled in time bins over repeated trials; rig lanes PP-11 / PP-12, flight lanes FXC-1 (reentry, splash) and FXC-2 (pad launch, crash), all report-only. | Every in-scope burst and dust case on stock-minimal and modded-restock has a sidecar or a recorded setup fault, the burst and dust controls behave, the owner reads the FXC reference pages. |

## 13. Open questions

- Is a one-part vessel a fair reference for parts whose look depends on neighbours (shrouds,
  node-set plates, fairings)? Phase 1 compares what a lone part looks like on both sides; the context
  axis covers the rest. P0 shows the lone case is itself a real flight state: a bottom engine with
  nothing below hides its shroud in stock and the ghost draws it (Appendix B, finding 1).
- Does every variant apply at a flight spawn when authored in both keys, or do some apply only in the
  editor (`onEditorVariantApplied`)? The skin proof measures it; a part that fails needs another
  route.
- ~~Does `masterTextureLimit` take effect at runtime for already-loaded part textures (P0)?~~ No
  (Appendix B); the install-level route is the P2 decision in 4.4.

## Appendix A. Review disposition (rev 1 -> rev 2)

Two clean-context reviews of rev 1. "Both" = raised independently by both reviewers.

| Finding | By | Disposition |
| --- | --- | --- |
| 60 min deferred verb breaks the 540 s S8 cap (`hlib.py` 1154-1155, 8258) | Both | Fixed: chunked, resumable 480 s steps (D9, 5.3, 7). Verified in `hlib.py`. |
| Waves out to 2 km stay packed (orbit unpack 200 m, pack 350 m) | Both | Fixed: every case within +-180 m, both signs, adaptive wave size (4.1). |
| Framing from the real part clips ghost-only meshes; ghost renderers leak into the real list | Both | Fixed: real list and box taken before the ghost exists; shared union box; border flag (4.2, 4.3). |
| `ctl-ghost-rot90` on an axisymmetric tank cannot fail | Both | Fixed: asymmetric `mk1pod.v2`, plus flip, missing-mesh, wrong-skin, empty, ghost-absent controls (4.5). |
| D2 is not the production path (missing visibility initialisers, no seed events; the activation seam is a bare `SetActive`) | Both | Fixed: extracted engine-owned seam + seed events (D2, 4.2). Verified in `GhostPlaybackEngine.GhostVisuals.cs` 205-208, 574-589. |
| Whole-image IoU and mean colour dilute local defects; thin parts false-fail | Both | Fixed: 1 px tolerance, largest blobs, colour blob / p99 / block max; verdicts in Python (6, D7). |
| "Scoped ParsekLog sink" would empty KSP.log | Both | Fixed: `TestObserverForTesting` (5.2). Verified. |
| Variant key: author both module `selectedVariant` and PART `moduleVariantName` | Both | Fixed (3.2). The Opus claim that FGV config 4 set only the PART key is refuted: `FairingGhostVisualInGameTests.cs` 975 sets the module key too. |
| B9 field is `currentSubtypeName`, select by `moduleID`; B9 here only switches plumes | Opus | Fixed (3.2). Verified in the installed DLL. P3 correction: `CurrentSubtypeName` is the C# property; the key it persists under is `currentSubtype` (3.2). |
| Builder variant log line is rate-limited and incomplete | Opus | Fixed: mandatory `GhostBuildResult` accessor (3.2). |
| `textureQuality` settings key fights the closed `kspSettings` set; VRAM | Both | Fixed: in-process `masterTextureLimit`, P0 spike, one slot (4.4). |
| Lights: Kopernicus stars and host lights; `pixelLightCount` at preset 0; rig shadows | Both | Fixed: all scene lights off and restored, pinned count, no rig shadows (D5). |
| MSAA readback needs a resolve | Opus | Fixed: blit to a non-MSAA target (4.4). |
| `SetActive` toggling re-fires OnEnable | Both | Fixed: `forceRenderingOff` both sides (D3). |
| Sharding via parallel runner needs per-shard specs | Fable | Fixed: one committed spec per shard, later (7). |
| Resume undefined; crash on a bad part restarts from zero | Fable | Fixed: sidecar-last atomic write, `inflight.txt`, `crashed` (5.3). |
| Harvest: archive `manifest.json` collision, run scoping, 1.5 GB private copy, `_shots`-only retention | Both | Fixed: `op=reset`, same-volume move, own retention, archive subfolder (5.1). |
| In-browser GIF export impossible on `file://` | Opus | Fixed: GIF / APNG written by the viewer tool (9.2). |
| Case id `~`, collisions, case-insensitivity, 96 chars | Opus | Fixed (5.2). |
| Memory / material leaks over 1500 builds | Both | Fixed: destroy cloned materials and textures, `UnloadUnusedAssets` every 10 waves (4.1). |
| `unknown-module` noise (MechJeb, Waterfall, kRPC) | Opus | Fixed: inert-module list, `fx-module` tag (3.1). |
| Fixed settle catches start-up animations | Opus | Fixed: settle until no real `Animation` plays (4.1). |
| Lane omits FGV setup / `verboseLogging`; ERROR policy | Opus | Fixed (10). |
| Untested faces (+Z, -X), symmetric yaw | Fable | Fixed: opt-in `side-c` / `side-d`; limits stated in the viewer (4.3). |
| Structural per-renderer diff (suggestion) | Fable | Adopted (4.6). |
| Thumbnails for the grid (suggestion) | Opus | Adopted (D8). |
| Python recompute of C# measures (suggestion) | Both | Adopted for controls + 2 % sample (6). |
| Capture spike before pure code (suggestion) | Fable | Adopted as P0 (12). |
| csproj count, lane catalog, rig module folder | Both | Fixed (7, 11). |

## Appendix B. P0 capture spike results (2026-11-21)

Throwaway branch `part-parity-spike` (commit c403783d4, never merged): one in-game cell
(`PartParitySpikeInGameTests`) and two operator lanes on `eva2-lko-crewed`, provisioned from that
branch. Both PASS attempt 1: `PPS-0a-capture-spike-stock` on stock-minimal (`2026-11-21_1242`, 68 s
wall, 6 cases, 48 images) and `PPS-0b-capture-spike-modded` on modded-compat (`2026-11-21_1244`,
10 cases, 80 images; ReStock, ReStock+, Waterfall, B9PartSwitch installed). Per case: a one-part
vessel spawned 60 m along-track, the ghost built from its own `TryBackupSnapshot` and parented to
the real root at zero offset (no seed events), then four ortho views x two sides x two clears into a
512 px tile. Images and KSP.log in the runs' `_shots` folders.

What 4.4 assumed, and what was measured:

| Unknown | Result |
| --- | --- |
| `Camera.Render` inside KSP's camera stack | Works. A disabled camera of our own, `RenderingPath.Forward`, rendered on demand after `WaitForEndOfFrame`; the flight cameras are untouched. |
| MSAA target + resolve | Works on Direct3D11 (`supportsMultisampledTextures=1`): MSAA 4 target, `Graphics.Blit` to a non-MSAA target, `ReadPixels`. |
| Ortho with KSP shaders | Works: stock and ReStock part shaders render lit and textured in orthographic projection. |
| Double-clear matte | Clean: about 500-900 edge pixels per 512 px view, 0 inverted pixels in every view except 9 on one real-side Mk1 pod view (white variant), so the measures need a small noise floor. |
| Light rig | Works: 22-26 scene lights disabled and restored per view, key + fill directional, flat ambient pinned, `pixelLightCount` pinned. No exception in the capture window (the only exceptions are stock's `KnowledgeBase` shutdown noise after the summary). |
| `forceRenderingOff` hiding | Works: co-located sides separate cleanly, and the one real difference (finding 1) shows on one side only. |
| Determinism | Identical sides measure iou 1.0000 and mean colour delta 0.00-0.04 on every matching view, so the measures are not noise-bound. |
| Culling mask from renderer layers | Layers 0 and 1 (Default, TransparentFX); mask 0x1 or 0x3. Nothing outside the box entered a frame. |
| `masterTextureLimit = 0` at runtime | Not effective (4.4). |
| Throughput | About 2 s per case (spawn + 1.5 s settle); the 4 views x 2 sides x 2 clears take about 0.15 s. Settle, not capture, sizes the waves. |
| Skins | Every requested variant reached the snapshot (`moduleVariantName`) and the ghost: stock FL-T400 BlackAndWhite, Mk1 pod White; ReStock FL-T400 Dark, OKTO Gold, LV-T45 Boattail, ReStock+ nosecone Metal. All match pixel for pixel. |

Findings:

1. **Ghost draws the shroud of an engine with nothing on its bottom node.** Stock LV-T45 and ReStock
   LV-T45 (Size1): real side shows the bare engine, ghost side a solid shroud (side views iou
   0.40-0.54). Stock `ModuleJettison.SetupJettisonState` (decompiled, KSP 1.12.5) deactivates the
   jettison transform when the bottom node has no attached part, without setting `isJettisoned`;
   `GhostVisualBuilder` forces every jettison transform visible and relies on `ShroudJettisoned`
   events, and `PartStateSeeder.SeedJettisons` seeds only `isJettisoned = True`. So any recorded
   vessel whose bottom engine has nothing below plays back with a shroud the real craft never had.
   The ReStock Boattail variant carries no shroud and matches. Filed as todo
   GHOST-SHROUD-EMPTY-BOTTOM-NODE; fixed and live-proven on the spike lanes in PR #2737.
2. **Extra real-side renderers (most likely Waterfall plume meshes) inflate the real framing box.** ReStock LV-T45: 28 real mesh renderers
   against 10 on the ghost; the real box was 10 m, so the part filled a corner of the tile. Fixed in
   4.2 step 1 (frame from the part's model renderers only); P2 logs which renderers it dropped.
3. **Installs run at 1/8 texture resolution** (finding behind 4.4).

## Appendix C. Flights: P2 (2026-11-21), P3 / P4 (2026-11-21 to 2026-11-22)

Lane `PP-1-part-parity-stock` on stock-minimal, branch `part-parity-p2`. Five flights, the fifth
green (`2026-11-21_1739`, PASS attempt 1, 134 s run wall, automation DLL sha256 prefix a46e8133):

| Measure | Value |
| --- | --- |
| Install | 479 loaded parts, 11 excluded (3.1), 20 planned (`limit=20`), default skins |
| Sweep wall | 19.0 s for 8 controls plus 20 parts in 4 waves (5.3 / 7.8 / 3.6 / 2.2 s); flights 1-4 read 18.5 to 23.9 s |
| Per case | about 0.7 s; settle and spawn dominate, the 4 views x 2 sides x 2 clears take about 0.15 s (Appendix B) |
| Setup | 0 setup faults, 0 crashed; 1 to 3 cases per run `still-animating` (CircularIntake, Clydesdale, LV-T45), captured anyway |
| Controls | all 8 ok on the fifth flight |
| Parts | every part case iou 1.0000, colour blobs at most 44 px (deployed science parts), structure diffs empty |

Chunk size: the full stock list (about 470 cases with default skins) runs in about 330 s, under one
480 s step; `skins=all` roughly doubles it, so P3 plans two `op=run` steps per install and measures.

The missing-mesh control took four flights to get right, and each failure was the instrument
telling the truth:

1. Flight 1: "smallest renderer whose diagonal is >= 4 % of the box" hid the LV-T45's whole engine
   bell (IoU 0.68).
2. Flight 2: a projected-box-area pick chose an animated telescopic ladder whose real and ghost
   sides already differed (real retracted, ghost extended). That difference is a real ghost defect,
   later confirmed by the owner from play and fixed separately (PR #2743).
3. Flight 3: a measured solo-coverage pick chose the Mk1 pod's flag decal, which lies flat on the
   hull: removing it changes nothing visible (shape blob 0, colour blob 35 px).
4. Flight 4: a silhouette-contribution pick over 8 still stock parts found none in the window
   (bodies of 100k+ px, flag decals of 0 px, ladder rungs of about 13.5k px each).

The control now plants a small cube (0.3 % of the `side-a` box projection, at least 12 px) on the
real `fuelTankSmallFlat` only (4.5). On flight 5 it failed a local measure, kept IoU >= 0.99 and
listed the cube as missing on the ghost, as required.

### P3 / P4 flights (2026-11-21 to 2026-11-22)

PP-1 (stock-minimal, 2 run steps) and PP-2 (modded-compat, 3 run steps), `skins=all`, branches
`part-parity-p3` then `part-parity-p4`, flown as pairs:

| Pair | PP-1 | PP-2 |
| --- | --- | --- |
| `2026-11-21_2011` / `_2021` | INVALID(parity-incomplete), 668 cases | INVALID(parity-incomplete), 671 of 1511, 496 `spawn-timeout` |
| `2026-11-21_2111` / `_2123` | PASS, 792 cases, fail 116 | PASS, 1511 cases, fail 422, error 1 |
| `2026-11-21_2306` / `_2317` | PASS, fail 19 | PASS, fail 218, error 1 |
| `2026-11-22_0004` / `_0015` | PASS, fail 10 | PASS, fail 146, error 1 |
| `2026-11-22_0033` / `_0045` | PASS, 792 cases: pass 766, warn 25, fail 1, error 0 | PASS, 1510 cases: pass 1392, warn 115, fail 3, error 0 |
| - / `2026-11-22_1157_PP-2-part-parity-modded_run2` | not flown (no stock part has a depth-mask module) | PASS, 1510 cases: pass 1458, warn 50, fail 2, error 0 (depth-mask repair) |

The first pair broke its host: the clone the ghost builder instantiates to sample a part's heat
animation kept its collider into the next physics step and pushed the host apart (fixed, PR #2744;
the host guard of 4.1 followed). The reading pair `_2111` / `_2123` traced to 10 ghost defects
(PR #2745), the later pairs to 6 more (PR #2749), plus the detector rulings: depth masks and
Waterfall plumes are non-visual, parts whose look depends on context and (until the repair below)
depth-mask parts cap at warn, and the colour line threshold is re-pinned 64 -> 256 px. The one `error` (`launchclamp1`,
`died-settling`) went when the `ground-only` exclusion learned to match a mod's subclass of the
launch clamp module.

Both final runs: PASS attempt 1 (660 s / 963 s run wall), automation DLL sha256 prefix 0da811c9,
controls ok, complete, recompute 24 / 39 with 0 mismatches. Every pair from `_2111` on read controls
ok and complete.

The 4 fails left are colour-only differences, accepted as cosmetic by owner ruling 2026-11-22
(todo GHOST-PARITY-RESIDUALS-2026-11-22, closed); they are the first entries of P5's accepted list:

- `grapplingdevice--basic` (stock): colour blob 477 px `side-a` (479 `side-b`), thin outline lines.
- `heatshield3--red` (modded): colour blob 158017 px `top`, a uniform tint offset over the whole top
  face, though it looks the same to the eye; its black and classic variants pass.
- `mediumdishantenna--default` (modded): colour blob 756 px `top`, seam lines.
- `rotor.01--gray` (modded): colour blob 329 px `side-b`, one line.

Known non-defects: the ghost skipping masks stays (owner ruling 2026-11-22); suspension droop is left
by ruling.

The depth-mask repair (4.2 step 0, todo PARITY-RESTOCK-MASK-ROOT-PART), PP-2 `2026-11-22_1157_PP-2-part-parity-modded_run2`
(PASS attempt 1, automation DLL sha256 prefix 5b83e100 on both installs). ReStock's
`ModuleRestockDepthMask` still throws in `OnStart` on every one-part case vessel (86 modules on 74
cases, the same count as `_0045`): stock's root-part rebuild hands it a destroyed body transform.
The repair line fired for every one of the 74 cases, each module reading `live: body=destroyed`
with its masks and shader live and the prefab module intact (`prefab: body=in-part`), and the
re-run gave every mask its shader (the flown build re-checked the mask shader by NAME, so `airScoop`,
whose patch names it `Depth Mask`, logged `not-depth-shaded` and flagged `depth-mask-unrepaired:1`
although its pictures pass; that post-run check is gone, see 4.2 step 0). Of the 59 cases `_0045` capped at warn with `depth-mask`, all 59
now pass on their pictures alone (the colour blobs of up to 82624 px and the real-only shape blobs
of up to 11394 px were the opaque cyan masks); with the 15 that already passed, 72 of the 74 pass
and 2 warn (`vernierengine`, `skin-not-modelled:b9`). So the `depth-mask` cap is dropped from
`partparity.py`: a mask the repair cannot fix makes the case the setup fault
`depth-mask-unrepaired`, an `error`. The review follow-ups (the outcome set, the setup fault,
both flag counts, the Warn line, the event gate) are unflown: they change no verdict of this run's
74 repaired cases. Run to run, the non-mask cases moved inside the colour-line noise (`heatshield3--red` and
`rotor.01--gray` fail -> pass, `roverbody.v2--white` warn -> fail at 289 px `top`); the 2 fails are
`mediumdishantenna--default` (1018 px `top`, GHOST-PARITY-RESIDUALS-2026-11-22) and that rover body.

## Appendix D. P6 plan: deployed state cases (rev 2, 2026-11-22)

Status: BUILT, PP-3 / PP-4 armed. The text is the plan. Rev 1 was reviewed by one clean-context reviewer; rev 2 folds in its ten
merge-blocking findings and three omissions (D.11) and the owner rulings below. P6 adds the
`state` axis of 3.3: every part that transforms is compared with its ghost in the transformed state
(deployed, open, lit, semi / full canopy, jettisoned), beside the existing stowed case. Stowed stays
the existing rest case, unchanged: same case ids, same lanes, same order. Counts were measured on
2026-11-22 from the post-patch part configs of both harness installs
(`<umbrella>/automation/<profile>/GameData/ModuleManager.ConfigCache`: stock-minimal 478 parts,
modded-compat 602, after the 3.1 exclusions).

Owner rulings, 2026-11-22:

- R1. Parachutes are NOT posed in vacuum. Chute cases spawn in the air near KSC, the way Parsek's
  KSC showcase places its parts, and stock deploys semi and full for real (D.4).
- R2. State cases run at the base skin only.
- R3. State cases run in new report-only lanes (PP-3 / PP-4 in orbit, PP-5 / PP-6 for the chutes
  in the air), never in PP-1 / PP-2.

### D.1 Transformations in P6

One state case per (part, family, module). A part with two families (the LY-35 gear also carries a
light) gets one case per family, never the cross product (the B9 rule of 3.2). Detection is pure,
in `PartParityStateRules` (BUILT, S1), over the prefab's module list (each module's `moduleName`
and its type chain up to `PartModule`) and its `partConfig` MODULE nodes. Each family matches with
the SAME predicate its recorder poller uses, so the sweep never finds a family the recorder would
not poll, and a subclass lands in one family only. The xUnit cell
`EveryFamilyPredicate_IsTheRecordersOwn` pins each predicate inside its own poller's body
(comments stripped), with the first-per-part `break` where a family depends on it;
`TheLightFamilies_AreTheRecordersLightCheck` does the same for the light check, and
`TheDedicatedHandlerMirror_IsTheRecordersList` compares the types and names
`FlightRecorder.HasDedicatedAnimateHandler` reads with the rules' mirror of it. Family ids, in
this order: `deployable`, `gear`, `ladder`, `animation-group`, `cargo-bay`, `animate-generic`,
`airbrake`, `light`, `cabin-light`, `parachute`, `jettison`, `fairing`, `module-pose` (a mod module
that moves a transform by code; no row of the table below, D.13 has its own).

| Family | Predicate (the poller's own) | State word | Stock action pressed | Done signal (the stock field the recorder classifies) | Recorder event (poller) | Stock / modded cases |
| --- | --- | --- | --- | --- | --- | --- |
| Deployable panel, antenna, radiator | `FindModuleImplementing<ModuleDeployablePart>` and `DeployableHasNoPoseAnimation` false (`PollDeployables`) | `deployed` | KSPEvent `Extend` | `deployState == EXTENDED`; sun trackers also settle (D.3) | `DeployableExtended` | 19 / 22 |
| Each further deployable of the part (solar trusses) | every later `ModuleDeployablePart` with a clip of its own (`PartStateSeeder.IsFurtherDeployable`) | `deployed-m<index>` | KSPEvent `Extend` of that module | as above, for that module | `DeployableExtended` midx | none / the HabTech2 trusses, 5 Bluedog parts |
| Landing gear, legs, deploying wheels | `as ModuleWheels.ModuleWheelDeployment`, first per part (`PollGear`) | `deployed` | KSPEvent `EventToggle` (when retracted) | `FlightRecorder.ClassifyGearState(stateString)` deployed | `GearDeployed` | 8 / 9 |
| Ladder | `moduleName == "RetractableLadder"`, first per part (`PollLadders`) | `deployed` | KSPEvent `Extend` | `TryClassifyRetractableLadderState` deployed | `DeployableExtended` midx | 2 / 2 |
| Animation group, in-orbit parts | `moduleName == "ModuleAnimationGroup"`, every module (`PollAnimationGroups`), not on a `ModuleGroundPart` part, not `autoDeploy` | `deployed` | KSPEvent `DeployModule` | `TryClassifyAnimationGroupState` deployed AND the module's own deploy clip finished (D.3) | `DeployableExtended` midx | 4 / 4 |
| Cargo and service bay | `FindModuleImplementing<ModuleCargoBay>` whose `DeployModuleIndex` (default 0) is a `ModuleAnimateGeneric` (`PollCargoBays`) | `open` | the linked module's KSPEvent `Toggle` | `ClassifyCargoBayState` open | `CargoBayOpened` | 8 / 9 |
| Standalone animate generic (doors, inflatables, port shields, Klaw, science doors) | `as ModuleAnimateGeneric` with an `animationName` (default `default`), on a part where `FlightRecorder.HasDedicatedAnimateHandler` is false, or beside the one a cargo bay names when the bay is the only handler (`SkipsStandaloneAnimateGeneric`, `PollAnimateGeneric`) | `deployed` | KSPEvent `Toggle` (a hidden event too; the proof records `eventVisible`) | `TryClassifyAnimateGenericState` deployed | `DeployableExtended` midx | 12 / 17 |
| Airbrake | `moduleName == "ModuleAeroSurface"`, every module (`PollAeroSurfaces`) | `deployed` | KSPAction `ActionToggleBrakes` (Activate) | `TryClassifyAeroSurfaceState` deployed, then the surface transform still for 0.5 s (D.3) | `DeployableExtended` midx | 1 / 1 |
| Light | `FindModuleImplementing<ModuleLight>` (the recorder's light check, D.10 S2) | `lit` | KSPEvent `LightsOn`, with electric charge authored (D.3) | `isOn`, then the lens fade: `lightBrightenSpeed` + 0.5 s in game time (3 s at stock's 2.5 s; at least 1 s, cap 5 s) | `LightOn` | 15 / 18 |
| Cabin light (colour changer) | `as ModuleColorChanger` with `toggleInFlight` (default true), the first on a part with no `ModuleLight` (same check) | `lit` | KSPEvent `ToggleEvent` | `animState` true, then `1 / animRate` s plus 0.5 s (cap 5 s) | `LightOn` | 26 / 37 |
| Parachute | `FindModuleImplementing<ModuleParachute>` (`PollParachutes`) | `semi`, `full`, context `air` | KSPEvent `Deploy` in the air, then the in-flight `deployAltitude` tweak for `full` (D.4) | `deploymentState` SEMIDEPLOYED / DEPLOYED (`ClassifyParachuteState`) and the deploy animation finished | `ParachuteSemiDeployed`, then `ParachuteDeployed` | 10 / 10 |
| Engine shroud and other jettisons | every `as ModuleJettison` module (`PollJettisons`), one case set per part | `jettisoned`, context by node rule (D.3) | KSPEvent `Jettison` on every jettison module of the part | `isJettisoned` on every module | `ShroudJettisoned` | 37 / 60 parts, 66 / 108 cases |
| Procedural fairing | `FindModuleImplementing<ModuleProceduralFairing>` (`PollFairings`) | FGV's states (`stowed` = intact, `deployed`, `separated`) in the four FGV fairing contexts | KSPEvent `DeployFairing`; FGV's own separation | `GetScalar >= 0.5`; the separated part off the vessel | `FairingJettisoned` | 9 / 9 (S8) |

The thirteenth family, `mod-deploy` (2026-12-24, todo NERTEA-PARTS-2), covers the mods' own deploying
modules: every Deploy row of `ModPartModuleTable` that names its button in `pressEvent`. The state is
`deployed`, the press that KSPEvent with electric charge authored, the done signal the row's own state
reading (`ModPartModuleEntry.ReadState`) AND the deploy clip at its end, and the events come from
`ModPartModulePoll.Poll`, the recorders' own poll, which every state and motion case now runs. A row
whose button sits on another module names both (`pressModules`), one that folds without a clip names
the state text that ends its motion (`pressDoneValue`), and one that a lone part starts deployed names
the saved values that stow it (`pressStowedValues`): the KSPWheel legs and landing gears, and a
`USIAnimation` whose price is saved as paid. An `animate-generic` module whose own deploy limit keeps its
button from moving anything (`DeployLimitHoldsShut`: MKS's cradle legs) is saved at a limit of 50%. Neither
committed part list has such a part, so the counts below stay.

The counts were measured by S1 (2026-11-22) and are pinned by xUnit
(`StockMinimal_EnumeratesTheD1Counts`, `ModdedCompat_EnumeratesTheD1Counts`) over committed
fixtures (`Source/Parsek.Tests/Fixtures/PartParity/state-parts-<profile>.txt`: every part of the
archived PP-1 / PP-2 manifests that carries a module the rules read, with its modules in prefab
order, their reflected type chains and the config keys the rules read, derived once from each
install's ConfigCache). Rev 2's planning estimate differed in three rows: the deployable row adds
the Magnetometer Boom (its module is `ModuleDeployablePart` itself, 18 / 21 -> 19 / 22); the cargo
row loses the three / five service modules, whose `ModuleCargoBay` deploys a `ModuleServiceModule`
the poller skips (their shells are the jettison family's ignore-nodes cases; 11 / 14 -> 8 / 9); the
standalone animate generic row lost the two thrust reversers (`JetEngine`, `turboFanSize2`), whose
parts carry `ModuleAnimateHeat`, which `HasDedicatedAnimateHandler` then counted as a dedicated
handler, so the recorder never polled them (12 / 17 -> 10 / 15). Todo THRUST-REVERSER-NOT-RECORDED
took `ModuleAnimateHeat` out of that list (it drives only its own heat clip and owns no
`ModuleAnimateGeneric`), so the reversers are cases again (10 / 15 -> 12 / 17). The fairing row's cases arrived with
the FGV context table (D.10 S8, below); the plan's "18" was FGV's six configurations times three
states, but FGV photographs only 16 phases and three of them pair up as the two routes of one
case, so the migration is 13 cases.

FGV contexts (BUILT, S8, 2026-11-22). FGV-1's six configurations are the contexts
`fgv-<n>-<name>` (`PartParityStateRules.FairingContexts`, mirrored as `partparity.FAIRING_CONTEXTS`;
the per-context table is `FgvContextTable`), each bound to the one part it is the subject of, with
FGV's phases as state words: `stowed` (FGV's intact: no press, two atlas rows), `deployed` (FGV's
jettisoned: KSPEvent `DeployFairing`) and the new word `separated` (FGV's separation: the engine
plate's own `ModuleDecouple.Decouple`, else the leaving part's `Part.decouple`, exactly FGV's
calls; the interstage deploys its fairing first, as FGV does). A separated case's two ghost routes
are FGV's two separation images: the event route (the stowed snapshot plus the polled events) is
`fgv-n-separated`, the start route (the post-separation snapshot) `fgv-n-separated-branch`. Done
for `separated` is the leaving part no longer on the case vessel; the new vessel is killed then
(and at teardown).

| Context | Subject | Family | States | FGV images covered |
| --- | --- | --- | --- | --- |
| `fgv-1-plain-capped` | `fairingSize1` | fairing | stowed, deployed | intact, jettisoned |
| `fgv-2-interstage-truss` | `fairingSize2` | fairing | stowed, deployed, separated | intact, jettisoned, separated, separated-branch |
| `fgv-3-open-top` | `fairingSize2` | fairing | stowed, deployed | intact, jettisoned |
| `fgv-4-colour-variant` | `fairingSize1` | fairing | stowed, deployed | intact, jettisoned |
| `fgv-5-engine-plate` | `EnginePlate2` | jettison | stowed, separated | intact, separated, separated-branch |
| `fgv-6-engine-shroud` | `liquidEngine2.v2` | jettison | stowed, separated | intact, separated, separated-branch |

The two skirts are jettison-family cases (their state is the shroud leaving with the part below),
so the fairing row counts 9 and the jettison row 66 + 4 / 108 + 4. The craft are FGV's own
(`Parsek.InGameTests.FairingGhostAuthoring`, moved out of the FGV test file, which now calls it):
the subject is the vessel's root (the engine shroud configuration is authored engine-rooted, the
same craft), every other part is the context, hidden on every side like a stacked filler, and the
colour-variant configuration's chosen variant becomes the case's real variant (the skin proof
requests it; the id keeps the base skin, ruling R2). A deployed fairing's panels join the jettison
transforms (hidden once thrown, destroyed at teardown). `contexts=fgv` selects all six
(`PartParityStateRules.ContextClass`), and an orbit run with `contexts=none` plans them. A fairing
part no context names (`fairingSize1p5`, `fairingSize3`, `fairingSize4`, the three ReStock bases)
is excluded `fairing-no-context`; its stowed case still runs in PP-1 / PP-2. The structural diff
drops the ghost's `fairing_panels` container from a ghost path (`PartParityStructure.NormalizePath`),
so an intact fairing's stock panels pair with the live ones, which sit directly under the model.

Live (S8, 2026-11-22, stock-minimal, one automation DLL, sha256 prefix 4282a6db, on both installs):
two reading runs of a local `contexts=fgv states=all controls=true` spec copied from PP-1
(`2026-11-22_1758` and `_1806`, both PASS, partParity REPORT, controls ok, complete, recompute 10 / 0
mismatches, press ok) read the 13 cases 12 `pass` and 1 `warn` each, identically: every deployed
and separated case reached its state with its recorder event (`FairingJettisoned`,
`ShroudJettisoned`) and both ghost routes `applied`; the warn is
`fairingsize2--white--stowed--fgv-3-open-top` (a 140 px colour seam on side-a, todo
GHOST-FAIRING-OPEN-TOP-SEAM). FGV-1 on the same DLL (`2026-11-22_1800`, PASS, `total=2 passed=2`)
matched every one of its 16 phases. FGV-1 is retired in its own PR (D.10 S8).

Same-word tiebreak (general, in the id rule, D.2): when two or more of one part's cases share a
state word and a context (two standalone animate generics, two animation groups, or any future
pair), EVERY one of them writes `<word>-m<moduleIndex>`, so no id depends on which module was found
first. No part of either install hits it today.

Totals (each step logs the exact ones, D.2):

| Lane | Single-part states | Shroud cases | FGV contexts | Chute cases (air) | Controls | Cases |
| --- | --- | --- | --- | --- | --- | --- |
| PP-3 (stock, orbit) | 95 | 66 | 13 (S8) | - | 9 | 183 |
| PP-4 (modded, orbit) | 119 | 108 | 13 (S8) | - | 9 | 249 |
| PP-5 (stock, air) | - | - | - | 10 | 4 | 14 |
| PP-6 (modded, air) | - | - | - | 10 | 4 | 14 |

Excluded, each named in the manifest's exclusions with a reason (never silently dropped; reasons
in `PartParityStateRules.ExclusionReasons`, mirrored as `partparity.STATE_EXCLUSION_REASONS`):

- `ground-deploy`: the animation group of a part carrying a `ModuleGroundPart` (the Breaking Ground
  deployed science parts, `DeployedCentralStation` and its seven siblings, and `groundAnchor`: 9
  modules on both installs), which deploys only when placed on a surface. Their other families
  (lights) keep their cases.
- `no-pose`: fixed solar panels (`solarPanels5`, `LgRadialSolarPanel`); the recorder emits nothing
  for them by design.
- `fairing-bay`: a `ModuleCargoBay` whose deploy module is a `ModuleProceduralFairing` (every
  fairing base); the fairing family owns it.
- `bay-deploy-not-animated`: a `ModuleCargoBay` whose deploy module is not a `ModuleAnimateGeneric`
  (the service modules' `ModuleServiceModule`): `PollCargoBays` skips it. A bay that names a module
  stock does not take for a door takes the part's first animation (`FlightRecorder.BayDoorIndex`).
- `cs-deploy-sign`: control-surface deploy (`moduleName == "ModuleControlSurface"`, 24 parts,
  blades included). Its deflection has no Animation: it moves by `Mathf.MoveTowards` at
  `actuatorSpeed`, and on a lone part its direction is `deflectionDirection`, the sign of the
  surface's offset from the vessel's centre of mass (decompiled `ModuleControlSurface`), a float
  accident on a one-part vessel. Left to P7, with an authored mirror context that pins the sign.
  The airbrake keeps its case: its deploy angle sign comes from `brakeDeployInvert` in config.
- `jettison-blocked-by-node`: the jettisoned state of a part whose jettison modules include one
  with `checkBottomNode = true`, in the stacked context (stock's `Jettison` refuses while a part is
  on that node; the stacked stowed case still runs). 5 / 7 parts.
- `jettison-node-missing`: a jettison node the prefab lacks; no part of either install.
- `not-polled`: a `ModuleAnimateGeneric` on a part with a dedicated animate handler that is not the
  cargo bay's own deploy module (no part of either install since todo THRUST-REVERSER-NOT-RECORDED,
  which made the two thrust reversers cases).
- `no-pose` and `no-control` of `module-pose`: D.13.
- `no-animation`: a `ModuleAnimateGeneric` whose config sets an empty `animationName`, or a
  `mod-deploy` module that names no clip and no `pressDoneValue`.
- `no-press`: a mod's deploying module whose table row names no `pressEvent` yet, or whose button's module the part lacks; the in-game cells of
  its mod check it instead.
- `no-control`: a `ModuleAnimateGeneric` with `allowManualControl = false` on a part with no module
  the sweep can press instead (stock's `Toggle` returns at once). Three Station Science labs where
  the mod's SystemHeat patch is active.
- `p7-robotics`: servos, rotors, pistons (`BaseServo`, 22 parts) and `ModuleRobotArmScanner` (3; a
  `ModuleDeployablePart` that extends only while scanning a surface feature): continuous positions,
  the P7 strips (9.2).
- `p8-heat`: `ModuleAnimateHeat` glow (16 / 13) and `ModuleAblator` char: temperature-driven
  material properties, P8 (9.3). `p8-fx`: engine plumes and RCS (each `ModuleEngines` /
  `ModuleRCS` module); light blink is part of the light case.
- `fairing-no-context`: a fairing part no FGV context names (3 stock, 6 modded; S8 replaced the
  interim `fairing-contexts-pending`).
- `auto-deploy`: an animation group with `autoDeploy = true` (the stock ISRU, 1 / 0: ReStock's ISRU
  carries no `ModuleAnimationGroup`). Stock deploys it itself and hides both events and the three
  actions (decompiled `ModuleAnimationGroup.OnLoad`: `isDeployed = true`), so the player never
  sees it stowed and there is nothing to press; its stowed case judges the only pose it has
  (todo PARTPARITY-ANIMATION-GROUP-PRESS; the first flight read it `action-failed`).
- Not module exclusions, named here only: `broken` (a broken solar panel or wheel: stock breaks a
  panel into free debris and a wheel only under load; not a pose the part keeps) and decouple (a
  decoupler looks the same after it fires; the split is a recording-tree matter).

### D.2 Case identity and what a state run plans

- The case key gains a `StateOption` beside `SkinOption` (family, module name, module index, every
  module index the press acts on, state word, action and whether it is a KSPAction, node names):
  not part of the identity; the id reads `State` and `Context`.
- The id rule (5.2) is unchanged for every existing case: `<part>--<skin>--<state>[--<context>]--
  <hash>`, the state written because it is not `stowed`, plus the same-word tiebreak of D.1.
  Examples: `longantenna--default--deployed--<hash>`,
  `parachutesingle--default--semi--air--<hash>`,
  `liquidengine2--default--jettisoned--stacked--<hash>`,
  `liquidengine2--default--stowed--stacked--<hash>`. State cases run at the part's base skin (R2).
- Stowed case ids cannot move: `stowed` and `alone` are the defaults and are already in the hashed
  tuple (`CaseTuple`). The xUnit pin is a COMMITTED literal: 19 ids copied into
  `PartParityStateContractTests.StowedIds` (base, variant and B9 cases of both installs, among them
  `advancedcanard--default--9301994f` and a variant name with a space), each recomputed from its
  key; the archived manifests stay outside the repo and CI never reads them.
- The args (`TestCommandPartParitySweep.TryParseArgs`, mirrored by hlib's
  `validate_part_parity_sweep_step`): `states=none|all|<csv of stowed, deployed, open, lit, semi,
  full, jettisoned, separated>` (refused `states-arg-invalid`) and `contexts=none|<csv of alone,
  stacked, air, fgv>` (refused `contexts-arg-invalid`; `air` stands alone, since the air cases need
  a host at the pad and the orbit cases an orbiting one; `fgv` selects every FGV context, D.1,
  added by S8 with the word `separated`). Both default to `none`. An air run (`contexts=air`) is
  admitted only with a host PRELAUNCH or LANDED within 500 m of the pad, else REJECTED
  `host-not-at-pad`; every other run keeps `host-not-orbiting`. S1's interim `state-runs-not-built`
  refusal was dropped with its hlib mirror when S3 built the live orbit engine, and the interim
  `air-runs-not-built` refusal (`AirRunsBuilt`, hlib `PARTPARITY_AIR_RUNS_BUILT`) when S7 built the
  air context: a well-formed `contexts=air` step parses like any other and meets the pad rule at
  the admission, so no chute is pressed in orbit; the pure planning rules read `TryParseGrammar`.
- What a run plans (pure, `TestCommandPartParitySweep.PlanCases(stowedKeys, stateKeys, args)`):
  - Without `states=` and `contexts=` (both `none`): exactly `SelectCases` over the stowed keys,
    today's list in today's order, so PP-1 / PP-2, their shards, resume `next=` and recompute sample
    are untouched.
  - With either: ONLY the state and context keys whose state matches `states=` (any when `none`;
    the tiebreak is ignored, `deployed` selects `deployed-m3`) and whose context matches
    `contexts=` (`alone` and `stacked` when `none`, so an orbit run never plans the air chutes),
    then the same filter / source / shard / limit selection. A state run plans no `stowed` /
    `alone` case at all, so it never re-runs the stowed sweep (the stacked stowed shroud case is a
    context case and does run).
  - `skins=` governs stowed cases only.
- The control set is a function of the args, the same rule on both sides
  (`TestCommandPartParitySweep.ControlSetFor(args)`, mirrored by `partparity.control_set(settings)`):
  no `states=` / `contexts=` (or `controls=true` with neither): the existing eight, unchanged, so
  PP-1 / PP-2 stay exactly as they are; an orbit state run: the eight plus `ctl-state-events-dropped`;
  an air run: `ctl-empty`, `ctl-ghost-absent`, `ctl-real-vs-real` (subject `parachuteSingle`,
  armed, falling) and `ctl-state-events-dropped-air`. `ControlsState(enabled, outcomes,
  controlSet)`, the judge (`PartParitySweepPlan.JudgeStateControl` for the two state controls) and
  the manifest read that set instead of the fixed `ControlIds` array; the manifest writes it as
  `settings.controlSet` (`TestCommandPartParitySweep.StateSettings`: `states`, `contexts`,
  `controlSet`; a manifest without them reads as `none`), and `check_controls` requires every id of
  the set it recomputes from the manifest's `settings` (a manifest whose written set differs from
  the recomputed one is INVALID(parity-instrument)).
- Sidecar (`parsek-part-parity-case/1`, additive keys only, every key always written, null when
  not measured, stowed cases included; tables in `PartParityJson`, mirrored in `partparity.py`):
  - `stateProof` (`StateProofKeys`): `family`, `module`, `moduleIndex`, `state`, `action`,
    `eventVisible`, `actionResult` (`invoked|missing|threw|refused`), `reached`, `waitS`, `endpoint`
    (`field`, `value`: the stock field and value read), `events` (the event route's recorded events:
    `type`, `ut`, `pid`, `midx`), `ghostEvent` / `ghostStart` (`applied|no-info|pose-not-sampled|
    not-reached`, D.5), `startFirstFrame` (`atTarget`, `trackerDeg`: the start route at its first
    frame, D.5), `sunTracker` (`targetDeg`, `eventDeg`, `startFirstFrameDeg`), `canopy` (`tiltDeg`,
    `wobbleDeg`: air cases, airflow tilt and wobble at capture, D.4; `transform`: the module's
    `canopyName`, added by S7), `nodes` (`node`, `part`: the
    context's filler parts by node).
  - `atlas.rows`: `["real", "ghost", "ghost-start", "ghost-stowed"]` for a state case (any state
    but `stowed`), `["real", "ghost"]` for a stowed case as today, the stacked stowed shroud
    included. The row table lives in ONE pure literal (`PartParityJson.AtlasRowsFor(isStateCase)`,
    BUILT), moved there from `PartParityCaseCapture` in S1, so the live capture code holds no
    literal the Python mirror reads.
  - Per view, `start` (real vs ghost-start, the full measure key set of a view, `StartKeys`) and
    `stowedRef` (real vs ghost-stowed, only the shape keys, `StowedRefKeys`: `realPx`, `ghostPx`,
    `realOnlyPx`, `ghostOnlyPx`, `realOnlyTolPx`, `ghostOnlyTolPx`, `realOnlyBlobPx`,
    `ghostOnlyBlobPx`, `realOnlyBlobPct`, `ghostOnlyBlobPct`). `structureStart`: the structural diff
    of the start-route ghost. `stowedCaseId`: the id of the same part / skin at `stowed` / `alone`.
- Manifest: each case row adds `family`, `actionResult` and `reached` (the setup summary; null for
  a stowed case); `settings` records `states=`, `contexts=` and `controlSet`; one Info
  `state cases: states=<...> contexts=<...> install=<n> (<family>=<n> ...) planned=<n>
  excluded=<n> (<reason>=<n> ...)` per step (`PartParityStateRules.FormatCounts`), the
  `skin cases:` pattern of 7. An air run's `host.txt` adds `mode=air`, and the host guard then
  reads PRELAUNCH / LANDED as intact (an orbit baseline writes no `mode=` and is unchanged).
- New setup statuses `action-failed` and `state-timeout` (both setup faults, the press gate's two,
  D.6) join `SetupStatuses` and `partparity.SETUP_STATUSES`.
- Regression keys (P5 baseline, viewer regression mode): `<caseId>/<view>` for the event route, as
  today, plus `<caseId>/<view>/start`; `accepted.toml` entries name the route.

### D.3 The real side in orbit: reaching the state

One case, in order (the 4.2 steps keep their order; new steps marked):

1. Spawn and settle as today (4.1), with the context's extra parts (below) authored by
   `GhostCoOrbitalRig.AuthorPartNode`. A light case's part carries an authored `RESOURCE` node
   `ElectricCharge` (amount = maxAmount = 50): stock `ModuleLight` with `useResources` draws charge
   every `FixedUpdate` and switches itself off when the draw returns under 0.99 of the demand
   (decompiled), and a lone light part holds none. The cheat flag `CheatOptions.InfiniteElectricity`
   was rejected: it is global and would also feed the host. The resource has no visual.
2. NEW: stowed inputs, before any press: `TryBackupSnapshot` (the stowed snapshot),
   `PartStateSeeder.SeedPartStates` into the case's own `PartTrackingSets`, the stowed seed events
   at `t0`.
3. NEW: press. The module's own `BaseEvent.Invoke()` or `BaseAction.Invoke(new KSPActionParam(
   KSPActionGroup.None, KSPActionType.Activate))`, what a PAW click or an action group does (the
   `PartAction` seam's mechanism; that seam's file is not touched). Missing event: `action-failed`
   (`missing`); exception: `action-failed` (`threw`); module state unchanged two frames later:
   `action-failed` (`refused`).
4. NEW: wait for done, in real time. Every frame the case runs the recorder's shared pollers over the
   case vessel into a `PartParityPollSink : PartPollSink` (the case's own event list, tag
   `PartParity`) with the tracking sets of step 2, at the live UT, so the events are the ones
   `FlightRecorder` would append. Done = the family's done signal (D.1), then the existing settle
   rule (no `Animation` on the part playing, 0.5 s). Timeout = `min(20 s, 2 x clip / |speed| + 2 s)`
   from the part's own Animation, a clip longer than that its own length + 2 s up to 55 s (7 s for the airbrake, 5 s for the lights), then `state-timeout`. A done
   signal that reached the target while the poll emitted no event is the flag `state-not-recorded`.
5. Records, ghosts (D.5), framing and views as 4.2, records read AFTER the state is reached.
6. NEW: teardown destroys everything the press threw off (below), in the wave teardown and in
   `StepContext.Cleanup` alike.

Per family:

- Sun trackers (the ghost's own rule, `GhostVisualBuilder.TryBuildSunTrackingInfo`: any
  `ModuleDeployablePart` with `isTracking` whose `pivotName` transform resolves, which is also when
  stock tracks, `hasPivot`; the 9 tracking solar panels and the 3 folding radiators per install,
  whose `isTracking` is the `ModuleDeployablePart` default): the done rule adds "pivot rotation
  changed by less than the tracker's still threshold over 0.5 s", with a cap from the part's
  slowest tracker's own `trackingSpeed`. The threshold is the turn the slew makes in 0.5 s with
  0.85 deg still to go, `0.85 (1 - exp(-0.5 trackingSpeed))` (`SunTrackerStillDegFor`): 0.1 deg
  at 0.25, 0.04 deg at 0.1, so every tracker is captured within 0.85 deg of its aim. The window
  angle is computed exactly (`PreciseAngleDeg`, `2 atan2(|v|, |w|)` in double): Unity's
  `Quaternion.Angle` reads 0 below about 0.16 deg (its `IsEqualUsingDot`), which let a radiator
  read still while 3 deg short of its aim (PP-3 `2026-11-22_1946`: real 104.6 deg, ghost 107.9). Stock slews by `Lerp(current, aim, deltaTime * trackingSpeed)` (decompiled
  `CalculateTracking`), an exponential approach with time constant `1 / trackingSpeed`, so the
  cap is `25 s x 0.25 / trackingSpeed` (`SunTrackerCapSecondsFor`, at most 90 s): 25 s for a
  solar panel at 0.25 (re-pinned from 10 s by S6: the worst 180 deg needs about 21.4 s to meet the
  still rule; at 10 s every tracking panel of PP-3's first full flight was 1 to 14 deg short),
  62.5 s for a radiator at 0.1 (todo PARTPARITY-RADIATOR-TRACKING: before, only
  `ModuleDeployableSolarPanel` counted, so a radiator was captured about 1.3 s after its done
  signal with the real pivot mid-slew). A tracker still moving at the cap is captured and tagged
  `still-tracking` (judged, like `still-animating`). Both sides see the same Sun. The ghost side is
  D.5 (the stepped primes cover two joints of 180 deg, one on the other, at the ghost's 20 deg/s, so a radiator's event route ends
  at the aim too).
- Animation groups: the classifier reads `isDeployed`, which `DeployModule` sets before its clip
  plays, so the done signal also waits for the module's own deploy clip (`DeployAnimation`, not
  playing or at its end; `PartParityStateObservation.DeployClipDone`), and the timeout reads that
  clip at speed 1 (the part's longest clip was parked at the snap speed -1000 on the drills, which
  gave a 2 s timeout). ReStock's radial drill (10.7 s clip) was captured half out before (todo
  PARTPARITY-ANIMATION-GROUP-PRESS). An `autoDeploy` group is excluded (D.1).
- Airbrake: no Animation (`Mathf.MoveTowards` at `actuatorSpeed`), so done = the classifier reads
  deployed AND the surface transform's local rotation moved less than 0.05 deg over 0.5 s, cap 5 s.
- Jettison context, by each module's own config (decompiled `ModuleJettison.SetupJettisonState`
  and `Jettison`): a module with `ignoreNodes = true` shows its shroud alone, so its `jettisoned`
  case runs in context `alone` (3 / 5 parts). Every other module shows it only with a part on ITS
  `bottomNodeName` (default `bottom`; `top` on `turboFanSize2` and `InflatableHeatShield`,
  `bottom02` on ReStock's `HeatShield0`), so the context `stacked` puts a filler part (`fuelTankSmallFlat`)
  on that node, one filler per distinct node name a part's jettison modules name. A node the
  prefab lacks excludes the case (`jettison-node-missing`). With `checkBottomNode = true` (5 / 7
  parts) stock refuses to jettison while that node is occupied: those run only the stacked stowed
  case (D.1 exclusion). The filler is hidden on both sides (`forceRenderingOff`) and left out of the
  records and framing (flag `context-hidden:<n>`).
- Thrown parts: `Jettison` and `DeployFairing` turn the shroud or panels into free physical objects
  with live colliders (`physicalObject`, which destroys itself only beyond `maxDistance = 1000 m`),
  so they would pile up at the slots. The case keeps the jettison transforms (and the fairing's
  panel roots) read before the press, sets their renderers `forceRenderingOff` for the capture
  (flag `jettison-debris-hidden:<n>`), and destroys their GameObjects at teardown; `Cleanup` does
  the same for any case it tears down mid-wave. A Verbose `debris destroyed n=` line per case.
- Gear and legs: deployed in free fall at full suspension droop, already `context-dependent`, so
  the 6 cap at `warn` (`context-pose`) applies unchanged.
- Lights: the light rig (D5) switches every scene light off, the part's own `Light` included, so
  a `lit` case compares the lens and window emission, not the beam. Stock fades the lens in over
  `lightBrightenSpeed` GAME seconds (decompiled `ModuleLight.FixedUpdate`: `_EmissiveColor =
  Lerp(black, lightColor, currentTime / lightBrightenSpeed)`; 2.5 on every stock and ReStock light
  cfg), so a light settles for its own `lightBrightenSpeed` + 0.5 s, at least 1 s and at most 5 s
  (`LightSettleFor`), measured in game time as well as real time. The old 1 s settle photographed
  the real lens mid-fade (PP-3 `_1656`: the ghost / real lens ratio 1.87 on `spotlight1` captured
  1.34 s after the press, 2.35 on `spotlight2`, 1.0 on lights captured 5 to 7 s after).
- Colour-changer leak on the real part (`PartParityColorChangerLeakRepair`, todo
  PARTPARITY-STACKED-SHROUD-TOP-COLOR): stock `ModuleColorChanger.UpdateColor` writes its colour
  into the part's shared `Part.mpb` and applies it to its own renderer list only (the one its
  `excludedRenderer` / `includedRenderer` keys filter), but `Part.SetOpacity` and the part
  highlight apply that same block to EVERY renderer of the part (decompiled), so an excluded
  renderer shows the colour once one of those writes runs after the colour changer's, and not
  before, and which came last differs run to run. ReStock's heat shields exclude their jettison
  fairing from the ablation char; the stacked stowed case (the fairing shown) photographed the
  real fairing at the full-ablator char (0.85 of its texture, the top face 153k to 161k px) in some
  runs and plain in others, while the ghost honours the exclusion every time. Before the real
  renderers are read (both preparation branches), every real mesh renderer (the set the capture
  records) whose property block holds exactly the colour `Part.mpb` holds gets the colour it is
  due when that is another: its material's own when no colour changer lists it, the listing
  module's own last colour when one does (`Due`). A renderer two modules list is left
  alone, and so are the module's own when the part has no other. The
  owner matters on a part with two lamps: with KSPCommunityFixes a module writes only while its
  ramp moves, so `Part.mpb` holds the lamp switched last, and the first version, which asked each
  module about every renderer outside its own list, took the lit cabin windows of a Feline rover
  for a leak of its headlights and blacked out the real side (PP-125 `2026-12-28_2301`). The case carries `colorchanger-leak-repaired:<n>`
  (report-only) and one Info line names the renderers.
- Slots: a deployed part reaches past its stowed bounds and the slot plan reads stowed bounds, so
  an orbit state wave uses every other slot (up to 4 cases, 80 m apart, 60 m or more from the host).
- Step time box: a wave starts only when `elapsed + worstCase(bucket) <= maxSeconds` (480, under the
  540 s seam cap), where `worstCase` is the wave's bound, not the last wave's wall: spawn cap 20 s +
  the bucket's state timeout (20 s long, 5 s quick) + the longest settle cap of the wave's families
  (0.5 s, an airbrake 7 s, a light or a cabin light 5 s) + the slowest tracker's cap of the wave (25 s
  for a solar panel, 62.5 s for a radiator, none without a tracker) + capture (4 rows x 4 views x 2
  clears, about 0.3 s per case, x 4) + teardown (5 s). Long bucket about 47 s (about 72 s with a
  solar panel, about 109 s with a radiator), quick about 32 s (about 38 s with an airbrake, 36 s with a light
  or a cabin light), air (D.4) about 60 s (spawn 20 s, settle 0.5 s, semi 10 s and full 15 s each
  followed by the 4 s canopy window, capture, teardown). Pure,
  `PartParitySweepPlan.WaveWorstCaseSeconds`.

BUILT (S3, 2026-11-22): `Source/Parsek/TestCommands/PartParityStateDriver.cs` (live) and
`PartParityStateWave.cs` (pure, xUnit `PartParityStateWaveTests`). A state run's waves hold one
bucket each: `PartParityStateWave.PickWave` takes the case at the cursor and the next cases of the
same `state:<bucket>` kind further down the queue (stable partition, `BringToCursor`), a stowed wave
is today's leading run unchanged; slots `PlanStateWave` (+60, -60, +140, -140); admission
`AdmitWave` (a stowed wave keeps `ShouldStartWave`; the first state wave of a step always
starts, since the elapsed time already counts the planning). The phase runs after the stowed settle, per
case under the runner's guard: stowed inputs (snapshot, `PartTrackingSets` seeded, seeds at `t0`,
the part's `ModuleJettison.jettisonTransform`s, the pressed modules' KSPField signature), the press
(`BaseEvent.Invoke` / `BaseAction.Invoke(None, Activate)`, every jettison module; `eventVisible` is
the event's `guiActive && active`), then every frame the pollers (every `PartStatePoller` family
into `PartParityPollSink`), the done signal, refused (signature unchanged and no Animation playing
two frames on), the timeout, the settle (no Animation playing for the family's minimum, capped at
the 5 s stowed cap and tagged still-animating; a sun tracker's `panelRotationTransform` and an
airbrake's `transformName` transform sampled each frame for the stillness window). A throw in any
of these stages is the case's `action-failed` (`actionResult = threw`). The stacked context authors
the subject as the root and `fuelTankSmallFlat` on each node by its opposite stack node
(`FillerAttachNode`: a node above the origin meets the filler's `bottom`). Stock reparents an
`isFairing` shroud under the part on its bottom node (decompiled `SetupJettisonState`), and its
`Jettison` sets `isJettisoned` with no visual change (the shroud leaves with the stage below), so
the real side is the subject part's own renderers plus its jettison transforms wherever they live,
shown before the jettison and hidden after; every filler renderer is hidden on every side. Teardown
(`DestroyStateParts`, from `DestroyCase`, so both the wave teardown and `StepContext.Cleanup`)
destroys the start and stowed ghosts and every jettison object no longer under a `Part`, one Verbose
`debris destroyed n=` line per case. A crashed state case's sidecar (stale `inflight.txt`) carries
`stateProof` with its family, state and `reached = false` (`CrashedStateProof`).
The manifest's `profile` is now the install directory's name (`ProfileNameOf` resolves the
`KSP_x64_Data/../` root with `Path.GetFullPath` first; it read `..` before, section 8), its
`settings` gain `states`, `contexts` and `controlSet` on every run, and a state run's exclusions
join `exclusions[]` with their D.1 reasons.

Stowed pose and the pre-press check (found on the first live run): a lone part authored with no
persistent module values starts at each field's initial value, so a `ModuleWheelDeployment`
starts Deployed and a bay whose `closedPosition` is 1 (Mk2, Mk3) starts open, and the toggle the
sweep presses would leave the target. The state authoring writes the stowed pose into the
subject's MODULE node (`stateString = Retracted`; `animTime = closedPosition` with the
`animSwitch` that matches it, decompiled `UpdateAnimSwitch`), and a case whose done signal already
reads reached before the press is not pressed: `action-failed`, `actionResult = refused`, the
detail naming the field (todo PARTPARITY-STOWED-POSE-NOT-STOWED covers the stowed cases). A
reparented shroud's real records are read at the transform's prefab path
(`RehomeJettisonPaths`), so the structural diff pairs a stacked shroud with its ghost.
A state case gets the ReStock depth-mask repair (`PartParityDepthMaskRepair`, PR #2760) at the
top of its preparation, before the state branch reads the real renderers, with the stowed case's
summary line, flags and `depth-mask-unrepaired` setup fault (source gate
`PartParityStateDepthMaskGateTests`).

Live (2026-11-22, stock-minimal, harness runs `2026-11-22_1411`, `_1419` and `_1428` of a local
uncommitted spec: one `states=all` step per acceptance part plus a 60 s stowed step): on the last
build every acceptance case reached its state and wrote its rows (four rows for a state case, two
for the stacked stowed shroud; `turboFanSize2`'s jettisoned case is excluded
`jettison-blocked-by-node`), the nine controls read ok, the S4 judge's Python recompute of every
captured state atlas matched its sidecar, no debris or case vessel was left, no `[ERROR]`. The
stowed step planned the same 792 case ids in the same order as the P3 run `2026-11-22_0033`, the
same eight controls and exclusions, its sidecars within that run's run-to-run noise (max IoU
delta 0.0029 against 0.0028 between `_0004` and `_0033`). Findings: todo
GHOST-AIRBRAKE-START-NOT-DEPLOYED, GHOST-LIT-SPOTLIGHT-LENS, PARTPARITY-SUN-TRACKER-CAP.

### D.4 Parachutes in the air (owner ruling R1)

Where: in the FLIGHT scene with the host vessel sitting on the KSC launch pad (a pad fixture, the
`b1-pad-craft` kind; the step refuses a host that is not PRELAUNCH or LANDED within 500 m of the pad
with `host-not-at-pad`). The chute vessels spawn over the showcase band, the KSC strip Parsek's
synthetic showcase recordings use (`SyntheticRecordingTests.ShowcasePosition`: latitude -0.0972 +
row offset, about 200 m east of the pad), but 1600 m above sea level instead of the showcase's
116 m, through `VesselSpawner.SpawnAtPosition` (position, velocity, upright surface-relative
rotation). A wave is the 5 chutes of one state, 40 m apart along the band.

Why it unpacks: stock's flying vessel ranges are load 2250 m / unpack 2000 m (decompiled
`VesselRanges.flying`), and 1600 m up over a point 200 m from the pad is about 1.6 km from the host,
so no range override. The chutes never come near the host (they end the case over 1 km up).

Deterministic semi then full, with stock doing both:

1. Spawn at 1600 m ASL moving 10 m/s down (stock needs more than 1 m/s, `IsMovingFastEnoughToDeploy`),
   the module node authored with `deployAltitude = 500` (a persistent field the player sets in the
   editor; the stock range is 50 to 5000; S7 lowered it from the planned 1000 because stock also
   opens fully once a raycast of `deployAltitude` metres down meets the terrain,
   `ModuleParachute.ShouldDeploy`, and a semi case must keep its margin while it falls). Settle 0.5 s.
2. Press `Deploy`. Stock arms the chute; at 1600 m the pressure (about 0.8 atm) passes
   `minAirPressureToOpen`, and the altitude is above `deployAltitude`, so stock goes SEMIDEPLOYED at
   once and plays `semiDeployedAnimation`. Done for `semi`: SEMIDEPLOYED and the animation finished
   (`Animation.isPlaying` false), then the canopy rule below; timeout 10 s.
3. For `full` only (its own case and spawn): after step 2's done, set `deployAltitude = 5000`, the
   same slider a player drags in flight (`guiActive = true`); the next `FixedUpdate` finds the part
   under it and stock goes DEPLOYED and plays `fullyDeployedAnimation`. Done: DEPLOYED, the animation
   finished, the canopy rule; timeout 15 s. The fall over a case is a few hundred metres.

The recorder's poll emits `ParachuteSemiDeployed` (and `ParachuteDeployed`) from the live
`deploymentState`, so the event route carries what a real descent records.

Ghost placement and camera: as in orbit (D3), the ghosts are parented to the falling real part's
root at zero offset and every capture is synchronous inside one frame, so the fall moves both sides
together. The capture camera uses the same part-local views (4.3) from the shared box of the real
part, its canopy and the ghosts; the culling mask is the parts' layers only, so the terrain, KSC
buildings and sky never enter a view (the backdrop stays the double clear). The light rig (D5) is
the same.

Wind and wobble: stock has no wind. The canopy follows the airflow and wobbles: each `FixedUpdate`
stock aims it at `LookRotation(+-dragVectorDir, upwards)`, rotates it by Perlin noise of
`Time.time` (up to +-5 deg on each axis) and slews toward that at `rotationSpeedDPS` (decompiled
`ModuleParachute.FixedUpdate`). The ghost aims its open canopy by the same rule from its own
surface velocity, or straight against gravity when it has none (the static parity ghosts), without
the noise (todo GHOST-CHUTE-CANOPY-AIM). The comparison handles the noise in two steps:

- Capture timing: after done, the case measures each frame the real canopy's airflow tilt (the
  angle between the part's +Y and the drag direction) and its wobble (the whole rotation between
  the canopy and stock's un-wobbled pose `LookRotation(aim, up)`, its roll about the aim included),
  and captures at the first frame where their sum is
  under 3 deg, within 4 s; otherwise at 4 s, tagged `canopy-wobble:<deg>`. Both angles go into
  `stateProof.canopy`.
- Verdict tolerance: on an air case the structural diff reports the canopy renderers' rotation
  difference; when it is within the measured tilt plus wobble plus 1 deg, and the canopy's position,
  scale, mesh and rendered state match, the case's picture fails are capped at `warn`
  (`canopy-airflow`). A larger rotation, a wrong scale (the Mk16-XL's small canopy), a missing or
  extra canopy or cap still fail.

Own lanes: PP-5 (stock-minimal, label `pp5`) and PP-6 (modded-compat, label `pp6`), tier
`operator`, report-only, one `op=run contexts=air states=all` step each (about 1 minute of sweep).
They cannot share PP-3 / PP-4's flight: the orbit sweep needs an orbiting host, the air cases a
host at the pad, and a lane stages one fixture.

BUILT (S7, 2026-11-22): `Source/Parsek/TestCommands/PartParityAirContext.cs`, the pure rules in
`PartParityAirPlan` (xUnit `PartParityAirContextTests`) and the live half in
`PartParityAirContext`.

- Admission. The runner and the seam applier both call `PartParityAirContext.DecideAdmission`,
  which reads the active vessel's situation and its surface distance to the pad (on the home body
  only) into `TestCommandPartParitySweep.DecideHostAdmission(args, ...)`; one Info `air
  admission:` line per air step. The applier admits EVERY step by its run kind, the reset
  included, so an air lane's reset carries `contexts=air`. The first run step writes the host
  baseline with `Air = true` (`host.txt` `mode=air`).
- Dispatch. One hook in `PartParitySweepRunner.RunWaves`: every wave of an air run, its stowed
  controls included, runs `PartParityAirContext.RunWave`; an air state wave holds up to
  `MaxAirWaveCases` (5). The air run's `ctl-real-vs-real` photographs the Mk16, armed by stock's
  Deploy in the capture frame; `ctl-empty` / `ctl-ghost-absent` keep the small tank.
- Spawn. `GhostCoOrbitalRig.SpawnInAir` (beside `SpawnCoOrbital`, so the production materializer
  pin is unchanged) through `VesselSpawner.SpawnAtPosition`: 1600 m above sea level, slots 40 m
  apart along the band 200 m east of the pad, upright (+Y up, +Z north), the inertial velocity
  the surface's 10 m/s down plus `body.getRFrmVel`. Every `ModuleParachute` MODULE node gets
  `deployAltitude = 500` (see step 1 above).
- Chute sequence. The state driver's press and wait, unchanged; a full case's wait calls
  `PartParityAirContext.StepFull` once the chute is SEMIDEPLOYED and still: `deployAltitude`
  -> 5000 and the timeout restarted at the 15 s full wait. Both air states start with the 10 s
  semi timeout.
- Capture. Once done (after the settle), each frame at its end the case measures the canopy
  (`tilt` = angle between the part's +Y and `(invertCanopy ? -1 : 1) * dragVectorDir`, `wobble`
  = the whole rotation between the canopy and `LookRotation(aim, up)`, `up` stock's: the part's
  +Z, or `vessel.CurrentCoM - part.transform.localPosition` in a symmetry group) and captures at the first frame under 3 deg, or
  at 4 s tagged `canopy-wobble:<deg>` (a state flag), recording `stateProof.canopy` (`tiltDeg`,
  `wobbleDeg`, `transform` = `canopyName`). The prepare (depth-mask repair included) and every
  view run in that ONE frame, so the structural records, the pictures and the measured angles
  are of one pose; the sidecar is written and the case destroyed at once, so no chute falls
  longer than it must. Before the capture the state is re-read: a chute that left its state
  (a semi stock opened fully) is `state-timeout`.
- Guards. A case under 300 m above the terrain is ended `died-settling` and destroyed; a wave
  running past 120 s ends its remaining cases `state-timeout`. Neither fired in the first flights.
- Live (2026-11-22, harness runs `2026-11-22_1713_PP-5-part-parity-chutes-stock` and
  `_1715_PP-6-part-parity-chutes-modded`, PASS attempt 1, about 30 s of sweep each): all five
  chutes of each install reached semi (1.7 to 3.5 s after the press) and full (4.9 to 13 s) for
  real with `ParachuteSemiDeployed` / `ParachuteDeployed` recorded, every capture inside the
  canopy window (tilt + wobble 0.5 to 2.2 deg, none timed out, 1205 m or more above the
  terrain), the four air controls ok, no case vessel left. Every air case reads `fail`
  (report-only) because the ghost canopy keeps the model's pose while stock re-aims the live
  one (stock: a 90 or 180 deg turn about the canopy axis; ReStock: the Mk16's canopy upside
  down), far beyond the canopy cap: todo GHOST-CHUTE-CANOPY-AIM; the ReStock semi read-back:
  todo PARTPARITY-RESTOCK-SEMI-READBACK. The 3 deg window caught every case at its first done
  frame, so it needs no re-pin (D.12).
- RealChute (2026-12-20, todo REALCHUTE-SUPPORT; install `modded-realchute`, lane PP-16,
  never flown). A part whose first RealChute module (`RealChuteModule`, no `ModuleParachute`)
  has canopies gets a semi and a full case PER CANOPY (`PartParityStateOption.Canopy`, case
  tiebreak `-m<module>c<canopy>`; a stock chute's options and words are unchanged). The spawn
  authors the target canopy's `deploymentAlt` at the deploy altitude and `cutAlt = -1`, and
  holds every other canopy of the part stowed (`minIsPressure`, `minPressure = 1e9`, and
  `cutAlt = -1` too: under ANY canopy's `cutAlt` RealChute's `CanDeploy` lets every canopy of
  a secondary-chute part deploy, so RC.cone.double's drogue `cutAlt = 1000` would open both;
  `PartParityAirPlan.AuthorRealChuteCanopies`). Every RealChute case part (its `ProceduralChute`
  declares SIZE nodes: RealChute's own four parts) is authored, in the air and the stowed
  sweeps alike, the way the VAB saves a freshly placed part (`GhostCoOrbitalRig.AuthorPartNode`
  over the pure `RealChuteEditorDefaults`): `initiated = True`, `originalSize` = the prefab's
  model root scale, the config's `size`, the editor's default `caseId` and one `CHUTE` per
  canopy with its default `chuteID` / `modelID` / `typeID`. Bare, such a part's flight
  `UpdateScale` scales its case to `originalSize * SIZE = 0` and the real side of every picture
  is empty (PP-16 / PP-17 at 9920ae7: `realBox=0x0x0`); the ghost is built from the same
  snapshot, so the pictures compare the library case and canopy looks and the case size. The
  stock chutes RealChute's patch converts get their library ids the same way, as a VAB-built
  converted chute carries them, where they have a library: `RC_StockPatches.cfg` (library
  `StockReplacement`, no SIZE) applies only without ReStock, and on `modded-realchute`
  `RC_ReStockPatches.cfg` names none, so there they stay bare and keep ReStock's canopy. The press calls the canopy's own
  `Parachute.PreDeploy()` by reflection and sets the module `staged` (and clears `armed` /
  `wait`), so RealChute's FixedUpdate runs the canopy without its arming or charge wait
  (`PartParityRealChute.PressPreDeploy`); a full case raises the canopy's `deploymentAlt` to
  5000 once it reads PREDEPLOYED and RealChute deploys it itself. The canopy window measures
  the canopy transform (`parachuteName`) against RealChute's aim, minus the part's drag
  direction (flipped by `reverseOrientation`), with the canopy's own up as the `LookRotation`
  up (RealChute's roll rule; the ghost carries that roll from aim to aim and through a clip's
  end). A swapped-in library canopy rests with its up down the part, so on these upright falls
  its first aim has no roll of its own: the cluster's clock position about the riser is the
  fall's angle of attack or RealChute's noise on both sides, not a parity verdict (todo
  REALCHUTE-LIBRARY-ROOT-SCALE-AND-ROLL). The air controls keep the Mk16: on this install
  it is a one-canopy RealChute part, so `ctl-state-events-dropped-air` is its canopy 0 at semi
  and `ctl-real-vs-real` photographs it stowed (the arm press drives `ModuleParachute` only).
- Ferram Aerospace Research (2026-12-28, todo FERRAM-CHUTES-AND-FLAPS; install `modded-ferram`,
  lane PP-88). A `RealChuteFAR` part is cased like a RealChute part with one canopy (`-m<module>c0`
  where a tiebreak is needed). The module is its own canopy: its `deployAltitude`, `PreDeploy()`,
  `staged` / `armed` (it has no `wait`), `canopyName` and `invertCanopy` stand for RealChute's
  fields (`PartParityRealChute`).

### D.5 The ghost side: three ghosts per state case

All three are built through the D2 seam (`GhostCoOrbitalRig`, `GhostPlaybackEngine.
InitializeBuiltGhostVisuals`) and primed through `GhostPlaybackEngine.PrimeHiddenPartStateAtUT`,
so no shortcut sets a pose:

| Row | Route | Snapshot | Part events | Primed | Plays like |
| --- | --- | --- | --- | --- | --- |
| `ghost` | event (judged) | stowed (step 2) | the stowed seeds at `t0` + the polled transition events at their UTs | at `tE` = the last event's UT + the clamped clip (`GhostPlaybackLogic.ClampDeployableClipSeconds`) + 1 s, so the animated deploy path (`UpdateActiveDeployables`) completes; then, for a part with a sun tracker, 20 more primes at `tE + 1 s, tE + 2 s, ... tE + 20 s` | a deploy recorded during a flight, at the end of its clip |
| `ghost-start` | start (judged) | deployed (after step 4) | the deployed vessel's start seeds at `t1` | at `t1` (the first frame a player sees); for a sun tracker, then 20 primes 1 s apart | a recording that starts deployed (a station, a split TIP, a Re-Fly) |
| `ghost-stowed` | reference (not judged) | stowed | stowed seeds only | at `t0` | the stowed ghost: whether the state is visible at all |

- Sun tracking: `GhostPlaybackLogic.UpdateSynthesizedMotion` seeds `prevSynthUT` on its first call
  and re-seeds and skips any step longer than `MaxSynthSampleSeconds` (1.0 s), so one late prime
  never tracks and a first-frame prime never does either. The primes therefore step 1 s at a time
  (9 steps turn one joint 180 deg at the 20 deg/s slew; 20, up from 10 on 2026-12-29, also finish a
  joint that sits on another one, whose aim holds only once that one is there); each repeat re-applies the already-applied events,
  which answer `AlreadyInState`. The start route is judged on the picture after its steps, and its
  first frame is recorded separately: `stateProof.startFirstFrame` reads, before any step, whether
  every deploy family is already at its target (the snapshot baseline applied) and the tracker's
  first-frame angle. A start route not at its pose at the first frame is the flag
  `start-pose-not-first-frame` (a recording that starts deployed would show its panels unfolding),
  a finding at `fail`; a tracker that starts away from its target is report-only
  (`sun-tracker-first-frame:<deg>`), since playback slews it in the first seconds by design.
- The rig gains `TryBuildGhostFromSnapshot(snapshot, recId, name, events)` beside
  `TryBuildGhostFromLiveVessel` (which becomes a thin wrapper), so the event route builds from the
  saved stowed snapshot after the real part has moved.
- A ghost that cannot represent the state is read from its own playback state after the prime,
  read-only (`PartParityStateRules.GhostStateReached` over the engine's info dictionaries:
  deployable fraction 1 and `currentDeployed`, parachute semi / deployed pose sampled and applied,
  cargo bay open, ladder extended, light on, jettison transforms hidden): `applied`, `no-info`,
  `pose-not-sampled`, `not-reached`. Anything but `applied` on a route is the flag
  `state-not-modelled:<route>:<outcome>`. The engine's per-family tally line
  (`GhostPartEventApplyTally.Flush`) is captured in the case log for the detail.
- The capture primitive (4.4) renders N sides instead of two, each with every other side's
  renderers `forceRenderingOff`, two clears each: about 0.3 s per case instead of 0.15 s.

BUILT (S3, 2026-11-22): `GhostCoOrbitalRig.TryBuildGhostFromSnapshot(snapshot, recId, name, events,
vesselName, pid, startUT)`, with `TryBuildGhostFromLiveVessel` a wrapper that backs up the live
snapshot and calls it (the stowed path builds exactly as before). The three ghosts are built in
the state branch of the case preparation (`PartParityStateDriver.Prepare`), each parented at zero
offset under the real part and read back through `GhostStateReached` over the engine's own info
(deployable infos by part pid for every deploy family, `lightInfos` / cabin-light colour changers
with `lightPlaybackStates.isOn`, `jettisonInfos` with each transform's `activeSelf`, the
parachute canopy scale against its sampled poses). The prime schedules are pure
(`PartParityStateWave.EventRoutePrimeUTs` / `StartRoutePrimeUTs`, one prime, or eleven 1 s apart
for a sun tracker); the event route's clip is its own deployable info's clamped clip (3 s when it
has none). `startFirstFrame.atTarget` is the start route's outcome right after its first prime;
the sun angles are each pivot's angle from the stowed reference's neutral rotation. The capture
is `PartParityCapture.CaptureSides` (the two-side `CaptureView` calls it with the same two sides
in the same order); `start` measures real against side 3, `stowedRef` real against side 4, and
the atlas composes rows from `wc.RealTiles`, `wc.GhostTiles`, `wc.GhostStartTiles`,
`wc.GhostStowedTiles` (the S1 guard `TheAtlasTileOrder_IsTheAtlasRowLabelOrder` reads that
composition). The stacked stowed context case builds only its event-route ghost (two rows).

### D.6 Verdicts, flags, setup faults, controls, gates

- Thresholds: the 6 thresholds, unchanged. Each judged route is judged like a stowed case (the
  view rules, the structural raise, the context cap (no depth-mask cap: 4.2 step 0), plus the air case's canopy
  cap of D.4 and the sun tracker and spin rules below); the case verdict is the worse of the two
  routes, each reason naming its route.
- Flags: `state-not-modelled:<route>:<outcome>` and `state-not-recorded` raise the case to at
  least `warn` (the B9 rule; the pictures still fail it when they differ).
  `start-pose-not-first-frame` raises to `fail`. `state-invisible` (real vs `ghost-stowed` has no
  view blob at the warn level: the state does not change the picture) is report-only. Tags:
  `still-tracking`, `canopy-wobble:<deg>`, `context-hidden:<n>`, `jettison-debris-hidden:<n>`.
- Setup faults (case `error`, never a ghost finding, complete for the completeness gate):
  `action-failed`, `state-timeout`, plus the existing ones; they join
  `TestCommandPartParitySweep.SetupStatuses` / `IsSetupFault` and the Python mirror in the same
  commit (S1).
- State controls. `ctl-state-events-dropped` (orbit; subject `longAntenna`, the Communotron 16): the
  full state case with the event-route ghost built from the stowed snapshot WITHOUT the polled
  events. Required: the press reached `deployed`, at least one event was recorded, the event-route
  views fail on shape, `stowedRef` fails too. `ctl-state-events-dropped-air`: the same on
  `parachuteSingle` at `semi` in the air. A misbehaving control is INVALID(parity-controls).
- Press gate (fail-open guard, new): per family with planned cases, when more than half of its
  cases (or its only case) end `action-failed` or `state-timeout`, the row is
  INVALID(parity-state-press), naming the family and its first detail. So a broken press, wait or
  poll path for one family can never read as a sweep of `error` cases; the state controls prove
  only the deployable and chute paths, the gate covers the rest. Ordered after the controls gate
  and before the recompute in `hlib.classify_verdict`.
- Recompute: the sample decodes rows 1 and 2 of a state case's atlas against row 0 with the full
  key set, and row 3 against row 0 for exactly the keys `stowedRef` carries (shape counts, the
  tolerant mismatch counts, the blobs and their percentages); nothing `stowedRef` does not carry
  is checked, and a missing `stowedRef` key is INVALID(parity-instrument).
- The other gates (host, completeness) are unchanged; the host guard reads the run's host baseline,
  ORBITING for an orbit run, PRELAUNCH / LANDED for an air run (`PartParityHostIntegrity`, S1).

BUILT (S4, `harness/lib/partparity.py`; Python only, no flight). What the judge reads and how:

- Routes. A case is a state case when its sidecar `state` is not `stowed` (`is_state_case`; a
  sidecar with no `state` reads as stowed). `judge_route` judges one route: the event route is
  the view measures plus `structure`, the start route each view's `start` block (named after its
  view) plus `structureStart`. Caps per route, in this order: `context-dependent` tag, a skipped
  depth mask in that route's `missingOnGhost`, then the canopy cap, then the sun tracker and spin
  rules. The case takes the worse
  route, the event route on a tie; `worstView` reads `<route>:<view>`, every reason
  `<route>:<reason>`, and `maxShapeBlobPx` / `maxShapeBlobPct` / `maxColorBlobPx` are the max
  over both routes. A state case with views but a view whose `start` is not an object is
  `error` (`start:no-views`). The skin proof and the setup-fault rule stay case-level. A stowed
  case's verdict and its verdicts-file entry are byte-identical to before P6.
- Canopy cap (D.4): only for an air case (sidecar `context == "air"`) whose capture found its
  window: numeric `stateProof.canopy.tiltDeg` and `wobbleDeg` with `|tilt| + |wobble| < 3`
  (`CanopyWindowDeg`, source-synced) and no `canopy-wobble:<deg>` marker in `tags` or `flags` (both mark the 4 s
  timeout capture, which is never capped), and a non-empty `stateProof.canopy.transform`, the
  module's `canopyName` (an ADDITIVE key S7 writes, listed in `CanopyKeys` / `CANOPY_KEYS`; a
  null or empty value is never capped). A canopy renderer is a structure key one of whose `/`
  segments (the `#k` suffix dropped) equals that name: the canopy transform or a renderer under
  it. With the bound `b = min(|tilt| + |wobble| + 1, 4)`, a route's picture fail caps at `warn`
  (`canopy-airflow`) when its structure has no `materialDiffers` / `meshDiffers` /
  `renderedDiffers` entry and no rendered missing or extra renderer, and either (1) every
  `transformDiffers` entry is a canopy renderer with `|rotationDeltaDeg| <= b`, `scaleDeltaPct <=
  1.0` and `positionDeltaM <= 0.001 + 2 d sin(t / 2)`, with `t = min(|rotationDeltaDeg| + 0.5, b)`
  (the entry's own turn plus the structure's rotation tolerance: the records are part-relative,
  so a rigid turn shows on every canopy renderer as that rotation, and a canopy moved without
  turning gets no arc) and `d` the entry's
  `canopyPivotDistanceM` (the real renderer's distance from the canopy transform's pivot, an
  ADDITIVE `TransformDiffKeys` key the air context writes on canopy renderers only,
  `PartParityStructure.StampCanopyPivotDistances`; null elsewhere and on older sidecars, which
  leaves the 1 mm tolerance alone): a rigid turn of the canopy subtree about its pivot
  moves a renderer at distance `d` by at most the chord of its turn, and ReStock's canopy renderers sit metres
  from the pivot (0.1 to 0.6 m of travel at 0.6 to 3 deg, todo PARTPARITY-CANOPY-CAP-LEVER-ARM);
  or (2) the route's structure was measured (`transformDiffers` is a list; a route whose ghost was
  not built writes null and is never capped) and no transform differs at all, so every canopy
  renderer turned under the structure's own
  0.5 deg rotation tolerance, and the measured turn `|tilt| + |wobble|` is at least 0.1 deg
  (`CANOPY_MIN_TURN_DEG`: below it even a 5 m lever arm sweeps under 1 cm, under a pixel at the
  air tiles' scale, so a canopy that did not turn explains no picture difference). The diff
  compares LOCAL transforms, so S7 must make the airflow rotation visible as a `transformDiffers`
  entry keyed at or under the canopy transform (a wobble on an ancestor only shows in the
  pictures and is never capped). The C# tolerances, the key table and the key test are
  source-synced (`test_the_structure_tolerances_are_the_csharp_ones`, the JSON key table cell).
- Noise rules (owner decision 2026-12-11: the page goes green where the difference comes from
  the instrument). With the canopy cap's structural proof, each leaves a route's PICTURE warn or
  fail unjudged (the route reads `pass`, the rule's reason kept for the page) only when the
  route's structure has no material, mesh or rendered difference and no rendered missing or extra
  renderer, and every `transformDiffers` entry is of the kind the noise makes; a missing or extra
  rendered mesh still raises the route to fail afterwards, and the regression gate's bands still
  read the raw measures (a noisy accepted entry keeps waiving their drift). Both reasons are in
  the gate's capped set. The canopy cap stays a warn: the airflow pose is real, the ghost only
  approximates it.
  - Sun tracker rule (`sun-tracker-residual`, todo PARTPARITY-SUN-TRACKER-RESIDUAL). The still
    rule (D.3) captures a tracker up to `SunTrackerRemainingDeg` (0.85, source-synced) short of
    its aim, where the event ghost has reached it. A state case with numeric
    `stateProof.sunTracker.targetDeg` and `eventDeg`, residual `r = |target - event| <= 0.85` and
    no `still-tracking` marker (tags or flags) gets the bound `b = r + 0.5` (the rotation
    tolerance). The rule applies to a route when every transform entry has `|rotationDeltaDeg| <= b`, all within
    0.5 deg of each other (one rigid turn of the pivot subtree), `scaleDeltaPct <= 1.0` and
    `positionDeltaM <= 0.001 + 2 x 10 m x sin(min(|rot| + 0.5, b) / 2)`, or when no transform
    differs and `r >= 0.1` (`CANOPY_MIN_TURN_DEG`'s reasoning). The sidecar names no pivot and no
    lever arm, so the 10 m arm (`SUN_TRACKER_MAX_ARM_M`) is an assumed reach of the largest
    panel or radiator, not a measure. The start ghost's last angle is not recorded; its primes
    reach the event ghost's aim (D.5), and a start route that did not is refused by its larger
    rotations.
  - Spin rule (`spin-phase`, todo PARTPARITY-SPIN-PHASE). A running loop is not phase-locked to
    the live one, so a still catches the two at different angles. For a state or FX case of a
    part in `SPIN_TRANSFORMS` (by the sidecar's `part`, lower case: `orbitalscanner` ->
    `Scanner_Body` (ReStock) and `scanner/scanner` (stock), `turbofansize2` -> `FanCone`, `FanBlades`; B9's two jet pods -> `fan_holder`; `sxtvtolturbofan` ->
    `spinJETVTOL3`; `sxtnk12m` -> `propHub`, `propHub1`; the USI and Karbonite fans and
    propellers, 15 parts, Karbonite's scanner, the MKS habitat ring and Kerbal Aircraft Expansion's
    eleven, in the table itself), on a route whose ghost outcome is
    `applied` (the ghost runs the loop; `no-info` is the flag's finding) or that an engine without
    exhaust names (below), the rule applies when the route
    has at least one transform entry and every entry is a renderer under a spinning transform
    (a `/` segment of its key, as the canopy's), `scaleDeltaPct <= 1.0`, and an entry that moved
    over 1 mm also turned over 0.5 deg. The turn and the move are not bounded (the spin carries a
    renderer anywhere on its circle); the rest of the part is judged by its structure, so a
    renderer outside the spin that moved or turned keeps the fail.
- Lights stock does not show (`light-not-shown:<route>`, todo
  PARTPARITY-STOCK-INVISIBLE-LIGHT-READBACK). A P6 `light` or `cabin-light` case (no `fx` block)
  that is `state-invisible`, whose route reads `no-info`, and none of whose route's views is at
  the fail line (a light stock draws shows as a colour fail against a ghost without one), is not
  applicable on that route: its `state-not-modelled:<route>:no-info` (and on the start route
  `start-pose-not-first-frame`, the same no-info read on its first frame) is dropped from the
  case's flags and from the gate's qualitative differences, and the report-only
  `light-not-shown:<route>` is added in its place (the viewer's state-flag filter lists it). The
  KV pods (the ablator char owns the window), the `NoTunnel` service modules (the variant hides
  every emissive material) and the modded `telescopicLadderBay` (no `Light`) are the cases seen.
- Engines without exhaust (`no-exhaust:<route>`, todo B9-SXT-VEN-PARTS). A propeller has no flame
  or smoke, so its ghost carries no exhaust info and its route reads `no-info` while its blades and
  disc turn. A `plume` case where neither side drew anything at a reached state (the
  `fx-no-real-effect` stand-down's rule), whose real part emitted no particle, and whose FX
  structure lists nothing missing on the ghost but hidden assets no running engine plays
  (`fx_exhaustSparks_flameout`: shown when an engine dies; `fx_gasBurst_white` on the part root: the
  decoupler's puff, held by KIU Pack's fairings; and, for a `ModuleEnginesFX`, any part-level `fx_*`
  child, since stock's class plays EFFECTS only), is not applicable on such a route: the same two
  flags are dropped and the report-only `no-exhaust:<route>` is added. An effect the real part
  holds and does not show here (a plume that needs vacuum) is listed as missing, so its flag stands.
- Press proof (a writer contradiction, design decision of S4): on a case whose setup is not a
  fault (`ok`, `still-animating`), a state case must carry a `stateProof` with a non-null
  `action`, and any proof with a non-null `action` must read `actionResult == "invoked"` and
  `reached == true` (a failed press is `action-failed`, a run-out wait `state-timeout`, by the
  C# contract). A contradiction makes the case `error` (reason `press-proof:...` first) AND is a
  recompute mismatch, INVALID(parity-instrument), checked over every part case. A proof with a
  null `action` on a stowed-state case is the stacked stowed context case (no press required:
  `actionResult` null, `reached` true, endpoint `context` / `stowed`, two atlas rows, no `start` /
  `stowedRef`): it is judged as a stowed case; any other stowed-state proof with a null `action`
  (context not `stacked`, or `reached` not true) is the contradiction above.
- Writer cross-checks, each INVALID(parity-instrument): for every planned row that is a state or
  context case on either side (state not `stowed`, or context not `alone`), the row's and the
  sidecar's `state` and `context` must be equal (null on one side included); a sidecar whose
  `stateProof.action` is non-null while its `state` is stowed or null; a `stateProof.state` that
  differs from the sidecar's `state`; a run that holds any such
  case while its `settings` recompute the stowed control set (`states` / `contexts` absent or
  `none`). A stowed sweep compares nothing.
- Flags. The judge reads the union of the sidecar's `flags` and the flags it derives from
  `stateProof`, so a flag the writer drops cannot hide: `ghostEvent` / `ghostStart` a string
  other than `applied` -> `state-not-modelled:event|start:<outcome>`; `reached == true` with
  `events == []` -> `state-not-recorded`; `startFirstFrame.atTarget == false` ->
  `start-pose-not-first-frame`. A null value derives nothing. `state-invisible` is derived when
  every view has a `stowedRef` and none reaches a warn line on its shape keys. Each raising flag
  adds the reason `flag:<flag>`. `sun-tracker-first-frame:<deg>` passes through as a report-only
  flag; tags never become flags.
- Recompute of a state case: `atlas.rows` must be the four state rows and the atlas `4 x tile`
  high. Row 1 is compared with the view, row 2 with its `start` block (diffs named
  `<view>/start.<key>`), both with today's recomputed key set; row 3 with the `stowedRef` counts
  exactly, and its two blob percentages are null exactly when the view's are, 0 for a zero blob,
  else equal to `100 x blob / area` for the box area the view's other non-zero blobs imply (the
  sidecar carries no area, so a view whose only non-zero blob is the `stowedRef` one checks only
  that the percentage is a number). Block shape (`start` with every `StartKeys` key, `stowedRef`
  with every `StowedRefKeys` key) is checked on EVERY state case with views, sampled or not.
- Press gate: every planned state case counts (row or sidecar `state` not `stowed`; the
  stacked stowed case and the controls do not). Its family is the manifest row's `family`, else
  the sidecar's `stateProof.family`, else `unknown` (a crashed case's sidecar may carry no
  proof); its status the sidecar's `setup.status`, else the row's `setupStatus`. `failed x 2 > cases` trips it; the problem
  reads `family=<f> <k>/<n> case(s) action-failed|state-timeout: first <caseId> <status>:
  <detail>`. A run with no planned state case has no press check.
- Controls. `check_controls` requires the set `control_set(settings)` recomputes, and with the
  sidecars re-judges each state control the manifest records `ok` (`judge_state_control`, the
  mirror of `PartParitySweepPlan.JudgeStateControl` over the sidecar's `setup.status`,
  `stateProof.reached`, `len(stateProof.events)`, the view shape lines and each `stowedRef`); a
  disagreement is INVALID(parity-controls). A written `settings.controlSet` (comma-joined ids)
  that differs from the recomputed set is a recompute mismatch, INVALID(parity-instrument); a
  manifest without the key is not compared.
- Order: host-damaged > controls > state-press > instrument > incomplete
  (`partparity._SUBKIND_ORDER`, mirrored as `hlib.PARTPARITY_INVALID_SUBKIND_ORDER`);
  `parity-state-press` is terminal and not flake-exempt like the other four.
- Verdicts file: a state case adds `state`, `family`, `context`, `routes` (`event` / `start`, each
  `verdict`, `reasons`, `worstView`, the three max measures) and `stateFlags`; a sweep with a press
  check adds `statePress` (`ok`, `families: {<f>: {cases, pressFailed}}`, `problems`) and
  `stateFlags` (cases per flag kind). The summary line gains ` press=ok|bad` only then.
- Proof that stowed sweeps judge as before: the archived PP-1 `2026-11-22_0033` and PP-2
  `2026-11-22_1157_run2` sweeps (manifests and sidecars from the results archive, and the same two
  harvested label dirs with their atlases) re-judged with this code and with `origin/main`'s and
  S1's `partparity.py`: per-case verdicts, verdicts document, summary line, detail record,
  controls and completeness are byte-identical (800 / 1518 sidecars; recompute 24 / 39 cases, 0
  mismatches).

### D.7 Viewer

- Grouping part > skin > state > view. Inside a skin, one sub-block per state in the order stowed,
  then the D.1 table order, each with its own verdict border and trigger line.
- Stowed and deployed side by side: each state row shows REAL | GHOST | GHOST-START | DIFFERENCE per
  view; the stowed column beside it comes from the paired stowed case (`stowedCaseId`) when its
  sweep is loaded, else from the case's own `ghost-stowed` row (labelled as a reference).
- Sweeps of one profile merge (`stock=<pp1 dir> stock=<pp3 dir> stock=<pp5 dir>`, or by the
  manifest's own profile once S3 fixes the `..` name, 8): a stowed sweep and its state sweeps join
  into one part list. Controls are exempt from the merge: each sweep's controls stay in that
  sweep's controls section, and no control id is ever a duplicate. A part case id present in two
  merged sweeps is an error line in the sweeps box; by D.2 a state sweep holds no stowed / alone
  case, so a correct pair never raises it.
- Filters: state (stowed / each state word), family, and "state flags" (`state-not-modelled`,
  `state-not-recorded`, `start-pose-not-first-frame`, `state-invisible`), beside verdict, source and
  search. Regression mode pairs by case id and route.

BUILT (S5, `harness/tools/part_parity_view.py`; Python only, no flight). Every verdict, route,
flag and gate on the page is partparity's (`judge_case`, `judge_view`, `start_views`,
`check_controls` with the sidecars, `check_state_press`, `case_row_problems`,
`run_shape_problem`, `control_set_disagreement`, `state_flag_counts`); the viewer derives none.

- Rows. A case row carries `isState` / `isRest` (`stowed` / `alone`), `stateLabel` (the state,
  with the context when it is not `alone`), `family`, `routes` (`event` / `start`: each
  `RouteJudgement` plus its trigger line and minimum IoU), `stateFlags`, `stateProof`,
  `stowedCaseId`, and per view the `start` block and the `stowedRef` counts, each with its
  `judge_view` verdict. A reason `<route>:<reason>` reads `<route> route: <phrase>`, a flag
  reason in words; a shape blob's px and % collapse per view and per route.
- Grouping. A part's skins are its stowed (`stowed` / `alone`) cases, ordered as before; a
  state or context case joins the skin of its paired stowed case, else the skin of the same
  name, else a skin of its own (a state sweep loaded alone). Inside a skin the stowed case
  comes first, then the context cases, then the families in the D.1 order, each family's
  states in the `KNOWN_STATES` order. A skin holding only its stowed case renders exactly as
  before P6, so a stowed sweep's page is unchanged.
- The view row of a state case: STOWED | REAL | GHOST event route | GHOST start route |
  DIFFERENCE (real vs the event ghost), each caption naming its row. STOWED is the paired
  stowed case's REAL tile (`stowedPair`, same profile) when its sweep is loaded, else the
  case's own `ghost-stowed` row with a dashed border and the caption "reference, not judged".
  The 1:1 dialog adds the start-route difference and, when paired, the stowed ghost too.
- Merge. Sweeps of one profile merge into one part list. Each loaded sweep has a key (its
  label, `-<n>` on a repeat); a control's row id is `<profile>/<sweep>/<control>`, so the
  controls of a stowed sweep and its state sweeps never collide, and the controls section
  lists them per sweep with the set kind (`stowed`, `orbit`, `air`). A part case id loaded
  twice in one profile keeps the first and is the sweep box's duplicates line (bad). Until
  S3's profile fix (8) every manifest records the profile `..`, which the viewer replaces by
  the sweep's label (pp1, pp3, ...), so a stowed sweep and its state sweeps merge only when
  passed as `NAME=DIR` with one name (`stock=<pp1> stock=<pp3> stock=<pp5>`); the sweep box
  and the console say so for every sweep named after its label.
- Header per sweep: the control set and its gate (state controls re-judged from their
  sidecars), the press gate per family, the state flag counts, the writer cross-checks. A
  state control recorded `ok` that `judge_state_control` judges bad reads `control BAD`
  (chip, counter, controls box) with the judged detail as its trigger, and a failed controls
  gate marks the sweep box bad.
- Filters: State (the word, the tiebreak dropped), Family and State flags (the four kinds),
  shown only when a state case is loaded.
- Regression: rows pair by profile and key (the case id; for a control the set kind and
  id); a state case adds `event.` / `start.` changes (verdict, shape and colour blob, IoU)
  and the state flags added or dropped.
- Proof: the PP-1 `2026-11-22_0033` and PP-2 `2026-11-22_1157_run2` stowed sites rebuilt
  with this viewer equal the S4-branch viewer's on every verdict count, the part list, each
  group's verdict, trigger and case order, and each case's verdict, reasons, trigger,
  measures and view verdicts (2318 cases, 1080 parts, 16 controls); only the control row ids
  gain the sweep key. A synthetic stowed + orbit state + air state set (the S4 test helpers)
  shows each part's states side by side with no duplicate line (`test_part_parity_view`).

### D.8 Wall-time budget

Per case today: about 0.7 s at waves of up to 8 (spawn and settle dominate, Appendix C). Orbit state
waves hold 4, wait for the longest clip in the wave, and capture four rows:

| Lane | Waves and wait | Sweep estimate | Steps (480 s, worst-case wave admission) | `budgetSeconds` |
| --- | --- | --- | --- | --- |
| PP-3 stock | 57 animated cases in 15 long waves (about 9.5 s each); 41 lights in 11 quick waves (about 5 s); 66 shroud cases in 17 waves (about 4.5 s); 18 fairing cases (about 3 s each); 9 controls (about 25 s) | about 350 s | 2 | 1500 |
| PP-4 modded | 68 animated in 17 long waves; 55 lights in 14 quick waves; 108 shroud cases in 27 waves; 18 fairing; 9 controls | about 430 s | 3 (two hold it even at +50 %; the third answers `done=true` at once when not needed) | 2100 |
| PP-5 / PP-6 air | 2 waves of 5 chutes (semi about 12 s, full about 22 s); 4 controls (about 15 s) | about 50 s | 1 | 600 |

No state run re-plans a stowed case (D.2), so nothing of PP-1 / PP-2's 660 s / 963 s is repeated.
Uncertainty about +-50 % (clip lengths not measured): each lane's first flight is a `limit=20`
reading flight, and the step count is set from its `wall=`, as P2 did. The ids PP-3 to PP-6 are free
on `origin/main` and on every open PR branch (checked 2026-11-22). The four lanes need no parallel
slot: they run on the installs PP-1 / PP-2 use, one slot each, and two installs can fly at once.

As flown (S6, 2026-11-22, branch `part-parity-p6-s6`): PP-3 plans 160 orbit cases (94
single-part states plus 66 shroud cases; the 10 chute cases are air, the 5 fairing parts are
excluded `fairing-contexts-pending`) and PP-4 225 (117 plus 108), each plus the 9 controls. A
`limit=20` reading flight per lane (`2026-11-22_1627`, `_1631`: about 65 s for 20 cases and the
controls) and then the full lanes: PP-3 `2026-11-22_1634` (426 s + 86 s of sweep, 622 s wall) and,
after the sun-tracker cap re-pin (D.3), `2026-11-22_1656` (414 s + 123 s, 638 s wall); PP-4
`2026-11-22_1644` (449 s + 87 s + 0.2 s, 649 s wall) and `2026-11-22_1718` at the 25 s cap (452 s +
106 s + 0.2 s, 652 s wall). About 3.3 s per case, against the planning
estimate of about 2.2 s (350 s for PP-3), so the sweeps run about 50 % over the estimate and still
fit: PP-3 keeps its 2 steps (960 s against about 540 s), PP-4 its 3 (the third answers
`done=true` at once). `budgetSeconds` is 1800 / 2400, PP-1's and PP-2's, not the table's 1500 /
2100: the run budget must cover every step budget, LoadGame's 300 s included (1620 / 2160 s). All four full flights PASS attempt 1:
controls ok, press ok, complete, recompute 0 mismatches. Findings: `docs/dev/todo-and-known-bugs.md`
(PARTPARITY-STATE-SWEEP-FINDINGS-2026-11-22 and the entries it names). S8 (D.1 "FGV contexts")
adds the 13 FGV cases to both orbit lanes' plans (`contexts=none` includes the `fgv` class), about
45 s more per lane at the measured rate.

Instrument round (2026-11-22, branch `parity-instrument-fixes`: the tracker cap and still rule per
`trackingSpeed`, the animation-group clip wait and `auto-deploy`, the light fade settle, the canopy
lever arm, the colour-changer leak repair): PP-3 plans 172 cases (93 single-part states, 66
shrouds, 13 FGV; the ISRU is excluded) and PP-4 238 (117, 108, 13), each plus the 9 controls. The
final flights `2026-11-22_2014` (PP-3, 457 s + 176 s of sweep, 727 s wall; the radiators'
tracking settle adds about 80 s) and `_2026` (PP-4, 444 s + 246 s + 0.2 s, 784 s wall), PP-5 `_2039` and
PP-6 `_2041`, all PASS attempt 1, controls ok, complete: PP-3 139 pass / 21 warn / 12 fail / 0
error, PP-4 193 / 24 / 21 / 0, PP-5 and PP-6 10 warn each. The first FGV flight in the orbit lanes
reads 12 pass and 1 warn on each install (`fairingsize2--white--stowed--fgv-3-open-top`, colour
blobs of 140 px). Per-fix readings: the todo entries the findings entry names.

### D.9 What P6 leaves ready for P7

The P7 strips (9.2) reuse D.1's table (family, module, done signal as t = 1), the event route's
stepped prime (a strip frame is a prime at a fraction of the clip), and the air context for the
canopy strip; the atlas keeps `rows` as a list and gains its frame axis as columns.

### D.10 Work breakdown

Rule for parallel work: two pieces in flight at once never touch the same file, and each one's
suites are green on its own. The Python suite mirrors C# literals (`harness/lib/test_partparity.py`
`PartParitySourceSyncTests` reads `PartParityJson.cs`, `TestCommandPartParitySweep.cs`,
`PartParityHostIntegrity.cs`, `PartParityMetrics.cs` and, today, `PartParityCaseCapture.cs` for the
atlas rows), so every mirrored literal and its Python mirror change together in S1, and no later
piece edits a mirrored file. Docs: each piece edits only its own D subsection (S1 D.1 / D.2, S3 D.3
to D.5, S4 D.6, S5 D.7, S6 D.8), so concurrent PRs never touch neighbouring lines.

| # | PR | Files | Runs alongside | Acceptance |
| --- | --- | --- | --- | --- |
| S1 | The contract, both sides: `PartParityStateRules` (D.1 families with the pollers' predicates, exclusions, words, the tiebreak, actions, done-signal readers over plain values, timeouts, `WaveWorstCaseSeconds`, `GhostStateReached` over plain inputs), the `states=` / `contexts=` args and refusals, `PlanCases`, `ControlSetFor`, the air host rule, the key tables, `AtlasRowsFor`, the setup statuses; AND the Python mirror of every one of them: `partparity.py` constants and readers (`control_set`, setup statuses, keys, rows, the press gate's family table), the source-sync cells pointed at the moved literal, hlib's arg tables and refusal reasons; the committed stowed-id literal pin | `Source/Parsek/TestCommands/PartParityStateRules.cs` (new), `TestCommandPartParitySweep.cs`, `PartParityJson.cs`, `PartParitySweepPlan.cs`, `PartParityHostIntegrity.cs`, `PartParityCaseCapture.cs` (the literal moves out), xUnit, `harness/lib/partparity.py` (constants and readers only), `harness/lib/test_partparity.py`, `harness/lib/hlib.py` (arg / reason tables) | S2 | `dotnet test` and the harness lib suite green; the id pin and a no-arg plan equal to today's; enumeration counts on fixture part configs match D.1 |
| S2 | Light poll extraction: the active recorder's per-part light body (ModuleLight and the toggle colour changer) moved to `PartStatePoller.PollLights`, called by `FlightRecorder.CheckLightState`; the background recorder untouched | `Source/Parsek/Recording/PartStatePoller.cs`, `FlightRecorder.PartModuleStates.cs` | S1 | `scripts/refactor/il_compare.py --fold` shows the moved body only; recorder tests green |
| S3 | Live orbit engine: `PartParityStateDriver` (press, poll into `PartParityPollSink`, done / timeout, sun-tracking settle, airbrake settle, EC authoring, debris hide and destroy), the three ghosts with the stepped primes, the N-side capture, `GhostCoOrbitalRig.TryBuildGhostFromSnapshot`, the jettison node contexts, the slot rule, worst-case wave admission, the manifest profile fix (8), the in-game `PartParity` cell's state filter | `Source/Parsek/TestCommands/PartParityStateDriver.cs` (new), `PartParityCaseCapture.cs`, `PartParityCapture.cs`, `PartParitySweepRunner.cs`, `Source/Parsek/InGameTests/GhostCoOrbitalRig.cs`, `PartParityInGameTests.cs`; no mirrored file | S4, then S5 | a dev-install Ctrl+Shift+T run over `longAntenna`, `solarPanels4`, `GearSmall`, `mk2CargoBayS`, `telescopicLadder`, `spotLight1`, `mk1pod.v2`, `airbrake1`, `liquidEngine2` (stacked) and `turboFanSize2` (top node): every case reaches its state, both routes write rows, no debris left after teardown, sidecars parse; FGV-1 still green |
| S4 | Harness row logic: route-aware `judge_case`, the D.6 flags and caps, the 4-row recompute with the `stowedRef` key subset, the press gate, the state controls' outcomes, verdicts JSON; the new INVALID class in `hlib.classify_verdict` | `harness/lib/partparity.py` (logic only), `harness/lib/test_partparity.py` (new cells, not the sync class), `harness/lib/hlib.py` (classify order) | S3 | lib suite green on synthetic sidecars: worse route, each flag, the recompute of rows 1 to 3, a mutated row reds INVALID(parity-instrument), a family of all `action-failed` reds INVALID(parity-state-press) |
| S5 | Viewer: D.7 grouping, merge by profile with controls exempt, the stowed column, filters, route-aware regression | `harness/tools/part_parity_view.py`, `harness/lib/test_part_parity_view.py` | S3 (after S4 merges: it calls S4's judge) | viewer tests green; a site from a synthetic stowed + orbit state + air state sweep set shows each part's states side by side with no duplicate-id line |
| S6 | Orbit lanes PP-3 / PP-4: specs, registry, lane catalog regen, hlib wiring cells, `autotest-status.md` rows | `harness/scenarios/PP-3-*.toml`, `PP-4-*.toml`, `harness/coverage/registry.toml`, `docs/dev/flight-profiles.md`, `docs/dev/autotest-status.md` | S7 | harness suites green; first flights on request (`limit=20`, then full), findings filed in the todo list |
| S7 | Air context: the pad host admission, the showcase-band spawn through `SpawnAtPosition`, the chute sequence, the canopy capture timing and its proof keys; lanes PP-5 / PP-6 | `Source/Parsek/TestCommands/PartParityAirContext.cs` (new), `PartParitySweepRunner.cs` (one dispatch hook), `harness/scenarios/PP-5-*.toml`, `PP-6-*.toml` and the S6 doc / registry rows after S6 merges | S6 (C# half); lane half after S6 | a dev-install run of `parachuteSingle` and `parachuteLarge` at semi and full: stock reaches each state, `ParachuteSemiDeployed` / `ParachuteDeployed` recorded, captured within the canopy window |
| S8 | FGV migration: FGV's six configurations as `fgv-<n>-<name>` contexts of the fairing family (and the engine plate / shroud skirts), with FGV's states; FGV-1 retired in its own PR after the sweep's fairing cases have flown green twice | `PartParityStateRules.cs` (context table: mirrored, so with its Python mirror), `PartParityCaseAuthoring.cs`, the FGV test file | after S3 | the 18 fairing cases match FGV-1's verdicts on the same DLL. BUILT 2026-11-22: 13 cases (D.1 "FGV contexts"), read twice against FGV-1 on one DLL; with the stowed pose of the stowed cases (todo PARTPARITY-STOWED-POSE-NOT-STOWED) |

Order: S1 and S2 together; then S3 and S4 together; S5 once S4 merges (S3 may still run); S6 after
S3 and S4; S7 after S3 (its lane half after S6); S8 after S3. The C# PRs get the end-of-task
review; S2 carries its IL fold proof as its review evidence.

### D.11 Review disposition (rev 1 -> rev 2)

One clean-context review of rev 1; each finding was checked against the code or the decompile
before it was accepted.

| Finding | Check | Disposition |
| --- | --- | --- |
| A lone light switches itself off: `useResources`, no charge | decompiled `ModuleLight.FixedUpdate` (`SetLightState(false)` under 0.99) | Fixed: authored `ElectricCharge` on light cases (D.3) |
| Sun tracking never converges: first call seeds, steps over 1 s re-seed | `GhostPlaybackLogic.SynthesizedMotion.cs` (`MaxSynthSampleSeconds = 1.0`, the seed branch) | Fixed: 1 s stepped primes on both routes; the start route's first frame recorded apart (D.5) |
| A state run would re-plan every stowed case; the merge would flag every stowed id and control | the plan of rev 1 had no such rule | Fixed: a state run plans no stowed / alone case; the merge exempts controls; D.8 redone (D.2, D.7, D.8) |
| A new control breaks PP-1 / PP-2 (`ControlIds` fixed, `check_controls` needs every id) | `TestCommandPartParitySweep.cs` `ControlIds`, `ControlsState`; `partparity.py` `CONTROL_IDS`, `check_controls` | Fixed: the control set is a function of the args on both sides (D.2) |
| The parallel split was not disjoint (the Python sync mirrors C# literals; S5 needs S4) | `test_partparity.py` `PartParitySourceSyncTests` | Fixed: S1 carries every mirrored literal and its mirror, the rows literal moves to a pure file, S5 after S4 (D.10) |
| Thrown shrouds / panels stay as physical objects with colliders | decompiled `ModuleJettison.Jettison`, `physicalObject.maxDistance = 1000` | Fixed: hidden for the capture, destroyed at teardown and in `Cleanup` (D.3) |
| `ModuleAeroSurface : ModuleControlSurface` puts the airbrake in two families with one id | decompiled class header; `PartStatePoller` matches exact `moduleName` | Fixed: each family uses its poller's predicate; general same-word tiebreak (D.1, D.2) |
| Control surfaces: no Animation, sign from the CoM on a lone part | decompiled `ModuleControlSurface` (`MoveTowards`, `deflectionDirection`) | Dropped with reason `cs-deploy-sign`, left to P7 with an authored mirror context; airbrake kept with a settle rule (D.1, D.3) |
| The stacked context must use each module's `bottomNodeName` | decompiled `ModuleJettison` (`bottomNodeName`, `ignoreNodes`, `checkBottomNode`); configs: `top` on `turboFanSize2` / `InflatableHeatShield`, `bottom02` on ReStock's `HeatShield0` | Fixed, plus the `ignoreNodes` (alone) and `checkBottomNode` (no jettison when stacked) rules (D.3) |
| `ShouldStartWave` estimates from the last wave | `TestCommandPartParitySweep.ShouldStartWave` | Fixed: worst-case bucket admission (D.3) |
| Omission: the id pin must be a committed literal | CI has no archive | Fixed (D.2) |
| Omission: no fail-open guard on the press path | - | Fixed: the press gate INVALID(parity-state-press) (D.6) |
| Omission: what the recompute checks for `stowedRef` | - | Fixed: exactly the keys it carries (D.6) |

### D.12 Open questions for the owner

None blocking. The three questions of rev 1 are ruled (R1 to R3). One choice is left to the first
flights, not the owner: if the chute canopy window of D.4 (3 deg, 4 s) captures most cases tagged
`canopy-wobble`, the threshold is re-pinned from that reading run, like every other threshold.

### D.13 Mod modules that move a transform by code (`module-pose`, 2026-12-24)

The recorder keeps a pose family for modules with no animation clip: `ModPartStateFamily.Pose` of
`ModPartModuleTable` (event `ModulePoseSet`, value = the target, moduleIndex = the pose's ordinal on
the part). The sweep presses them in the state sweep (`states=`, state word `deployed`) and in the
motion sweep (`motion=module-pose`, kind `pose`). Code: `PartParityModulePose.cs`.

Cases (`PartParityPoseRules.Enumerate`) are read from that table, never from part names: one per
pose the config names a transform for, plus one with the part on the ship's LEFT where the pose has
a `leftFlag` and the part's `leftGate` is on. A part with one pose reads `deployed`; several read
`deployed-m<module>p<ordinal>`, with `l` for the left one (`deployed-m0p1l`: the slat of a left
wing). Exclusions: `no-pose` (the model lacks a named transform), `no-control` (no press for the
pose, or the config's end target is 0). `EveryPoseTheRecorderKeeps_HasAPress` reds when the table
gains a pose the sweep cannot press. The family is part of `states=all`, `states=deployed` and
`motion=all`: the two installs that have Firespitter, `modded-planes` and `modded-rockets`, carry no
armed baseline, and no lane pins a planned count. PP-31 plans seven more Firespitter cases for it;
PP-33 names other sources and plans none.

| Pose | Action pressed | Ends at | Moves in | Needs |
| --- | --- | --- | --- | --- |
| `FSwing` flap (`flapTarget`) | `extendFlapAction`, again until the target stands still (4 presses to 40 on the F-86 wing) | `flapMax` | `OnUpdate`, 0.3 deg a frame | the side authored |
| `FSwing` slat (`leadingEdgeExtended`) | `toggleLeadingEdgeAction` | 1 | `OnUpdate`, 0.01 of the way a frame | the side authored, `autoDeployLeadingEdge` off |
| `FSairBrake` (`targetAngle`) | `toggleAirBrakeAction` | `deployedAngle` (45) | `FixedUpdate`, 1 deg a tick | the active vessel |
| `FSVTOLrotator` (`targetAngle`) | `toggleVTOLAction` | `deployedAngle` (90) | `FixedUpdate`, 1 deg a tick | the active vessel, the inversion authored |
| `FARControllableSurface` flap (`AoAdesiredFlap`, Ferram) | `IncreaseDeflect`, again until the target stands still (3 presses) | `maxdeflectFlap` | `FixedUpdate`, 10 s to the full angle | a ship that can be controlled, `isFlap` authored at step 0 |
| `FARControllableSurface` spoiler (the same pose, word `spoiler`) | `ActivateSpoiler` | minus `maxdeflectFlap` | `FixedUpdate`, 0.75 s to the full angle | a ship that can be controlled, `isSpoiler` authored |
| `ModuleSEPControlSurface` flap (`deployAngle`, Starship Expansion) | `ToggleDeployAction` | 50, authored | `FixedUpdate`, `actuatorSpeed` | nothing |
| `ModuleSLEAnimate` clip (`ExtensionLimit`, Starship Launch Expansion) | its slider, written | half of `MaxExtension` | the clip, at its speed slider | the tower's controllers held (below) |

The launch tower (2026-12-28, todo STARSHIP-EXPANSION-REPLAY, lane PP-122) needs two things its first
flight showed. `ModuleSLEController` turns its pair of arms, or of pushers, to the middle on a tower that
was never saved (56.75 of 113.5 degrees, 5.9 of 12.5 m), because the opening it holds reads 0; the case
part is written with an opening, so every piece starts at 0. And the module saves a stopped clip at its
target but leaves the model at the last frame drawn, up to a frame past it (seen: 4 cm of the trolley's
32.5 m, 0.2 degrees of an arm), until the next load. The replay stands at the target, so once the piece
has stopped the sweep calls the module's own `OnLoad`, which puts the model where a reload would.

Ferram (2026-12-28, todo FERRAM-CHUTES-AND-FLAPS, lane PP-90) works its target out only in
`FixedUpdate`, so the press then calls the module's own method for it, which moves nothing. A pose can
have more than one press: each makes a case, the second with its word after the ordinal
(`deployed-m0p0spoiler`).

The press is the module's own KSPAction, never a write to its target field, except where the player has
only a slider for it: what is proven is what a player's key or slider does.

Where the part starts (`AuthoredValues`, written into its saved MODULE node): every pose of the
module at rest; the side worked out (`positionOnVesselSet` True, `wingIsPointingLeft` True or False,
because the mod's default is True and a lone wing has no side); the slat's speed rule off. The rule
reads 90 m/s of surface speed or 15 degrees of angle of attack every frame and would undo the press
on the next one. Its field is not a saved one, but stock loads every KSPField a MODULE node names
(decompiled `BaseFieldList.Load`), so False holds. The tilting engine works its inversion out on its
first frame from its place relative to the scene origin, which is the sweep's slot, so `invertSet`
True and `invertRotation` False are authored.

The active vessel. The air brake and the tilting engine return from `FixedUpdate` unless
`vessel.isActiveVessel`, and a case vessel is not the active one. The sweep switches no vessel:
`PartParityActiveVesselTick`, a component on the part, calls the module's own `FixedUpdate` once a
physics tick with `FlightGlobals.fetch.activeVessel` set to the case vessel for that one call and put
back in a `finally` (decompiled: `Vessel.isActiveVessel` compares `FlightGlobals.ActiveVessel`, which
returns that field). Ferram's surface asks for `Part.isControllable` instead, and the same component
sets the vessel's private `isControllable` for the call. No event fires. One Info line per case says so, and a throw stops the ticks
with a Warn. Unity's own call of the same method goes on and moves nothing. `OnUpdate` needs none of
this: stock's `Part.Update` runs it for every started part of a loaded vessel.

The recorder. From the stowed inputs on, the case runs `ModPartModulePoll` over its vessel every
frame, restricted to the pose rows of the case part, into the case's sink beside the shared pollers
(D.3 step 4), so the event, its value and its UT are what a recording holds. Other mod-module rows
are not polled by any case.

Done: the moved transform left its rest and then moved less than 0.05 deg and 0.1 mm over 0.5 s of
game time, and the module's own clock (`flapCurrent`, `leadingEdgeCurrent`, `currentAngle`) reads its
target. The mod saves the target and not the clock, so a real part LOADED with a deployed target
runs there from its rest while the ghost stands there at once; the sweep always photographs a part
that has arrived, so the snapshot ghost compares with a settled one. The flap stands 0.34 deg off its
model at rest, by the mod's own sum, on both sides.

Timing. The wing steps once a rendered frame, and the replay takes 60 frames a second
(`ModPartModuleTable.WingFramesPerSecond`): a flap to 40 is 134 frames, 2.2 s at 60, and a slat 101
frames, 1.7 s. A sweep that renders at another rate gives the real wing another duration, and
`durationRatio` (ghost over real) is then frames per second over 60 by nature:

| Frames per game second | `durationRatio` | Verdict on the duration |
| --- | --- | --- |
| 48 to 75 | 0.8 to 1.25 | pass |
| 36 to 48, 75 to 100 | 0.6 to 0.8, 1.25 to 1.67 | warn |
| under 36, over 100 | under 0.6, over 1.67 | fail |

`lagS` goes the same way (half the difference of the two durations): at 30 frames the real flap
passes its middle 1.1 s late, at the fail line. The thresholds are NOT widened for it: the case
fails and says why. When the real part has arrived it logs `pose FSwing.flapTarget moved for ...s at
... frames a game second, steps=frame replay=60 expectedDurationRatio=... poseEvents=...` and carries
the flag `pose-frame-rate:<fps>`; a measured `durationRatio` near `expectedDurationRatio` is the
frame rate, any other is a finding. `curveShapeDev` and the same-progress row do not depend on the
rate. The air brake (45 ticks, 0.9 s) and the tilt (90 ticks, 1.8 s) step at stock's 50 ticks a game
second at any frame rate, log `steps=tick`, carry no flag, and must agree.

## Appendix E. P8 plan: visual effects (rev 2, 2026-11-22)

Status: BUILT and flown, PP-7 armed. The text is the plan. Rev 1 was reviewed by one clean-context reviewer; rev 2 folds in its
nine blocking findings and four omissions (E.11) and the owner rulings below. The E0 spike
(E.12, flown 2026-11-22) answered U1 to U10; the plan text below already carries the changes it
forced, each marked "(E0 Un)". P8 compares the
visual effects a part shows while it works (engine plumes and smoke, RCS puffs, engine throttle
glow, thermal glow, the light a lamp casts) on the real part and on its ghosts, the way P6
compares a deployed pose. Every stock claim below was read from the decompiled KSP 1.12.5
`Assembly-CSharp.dll` of the harness install (dumps in `<umbrella>/logs/decompile/p8-plan/`); every
Parsek claim from the code on `origin/main`; every count from the post-patch part configs of both
harness installs (`<umbrella>/automation/<profile>/GameData/ModuleManager.ConfigCache`, read
2026-11-22, after the 3.1 exclusions: stock-minimal 478 parts, modded-compat 602) and, for the
Waterfall split, from the `@PART[...]` patches of the four Waterfall folders of modded-compat.

Owner rulings, 2026-11-22:

- R4 (RCS). The ghost firing every nozzle of an RCS module at the module's mean power is a KNOWN
  DIFFERENCE for now: reported, never failed. Per-nozzle RCS recording is a separate improvement
  (todo RCS-PER-NOZZLE-RECORDING). The RCS input is chosen so the judged comparison is not decided
  by that gap (E.2), and the difference is shown apart (E.7).
  Update 2026-11-30 (owner go, todo RCS-PER-NOZZLE-RECORDING): recordings made from 1.0.4 on carry
  which nozzles fired (part event `RCSNozzles`, a lit-nozzle mask per module of 2 to 24 nozzles),
  and a ghost draws only those nozzles, each at the recorded mean spread over them, when every FX
  transform is a stock nozzle's emitter (FX transform i under the model plays nozzle i, whatever
  it is called: RCSBlock.v2's `RCSjet` puffs over its `RCSthruster` nozzles). Older recordings, and a module whose FX do not map, keep
  the all-nozzle look. The rig's reported-only RCS measures can become judged; that switch is left
  to the part parity work.
  Update 2026-12-11 (owner ruling, todo RCS-PER-NOZZLE-RECORDING closed): the per-nozzle glow of a
  multi-nozzle block is ignored (won't build); its body colour stays a known difference. Lit
  nozzles still share one power, where stock fires each at its own force; the angled blocks'
  direction gap is todo GHOST-RCS-ANGLED-PUFF-DIRECTION, and every rcs case now logs, per ghost
  route, `case <id>: RCS ghost route=<event|start> mask= usable= mapped= drawn= lit= recorded=
  nozzlePower= fired= firedNotDrawn= drawnNotFired=` (`PartParityFxRules.FormatRcsGhostNozzles`)
  after the visible prime, beside the real side's `RCS fired=[..] forces=[..]`.
  Owner ruling 2026-12-11 (decision card): accept the angled direction gap; no per-nozzle
  strength is recorded, and the RCS accepted entries are `ruled`.
- R5 (reentry). Yes to a vessel-scale reentry reference lane photographed from the flight
  camera, AFTER the P8 core (E.9 piece R1).
- R6 (Waterfall-free profile). Yes to a modded profile without Waterfall and its config packs,
  so ReStock's own plumes are judged (E.6). The Waterfall install's cases were reference-only
  until 2026-12-23.

Three facts shape the plan:

- Particles are stochastic. `KSPParticleEmitter.Update` / `EmitParticle` draw every count,
  position, velocity, size and lifetime from `UnityEngine.Random`, shared by every emitter in the
  scene, and the real and ghost emitter sets differ in count, so no seed makes two frames match.
  A plume is compared as a DISTRIBUTION over time (E.4), never frame against frame.
- A working engine moves its vessel. A lone LV-T45 accelerates at about 140 m/s2 and leaves the
  +-180 m wave band (4.1) in under 2 s. The real side is held on a test stand (E.2).
- Stock reentry and Mach effects cannot be seen by the sweep's camera. `AerodynamicsFX` reads
  `FlightGlobals.ActiveVessel`'s surface velocity and Mach number in its `Update` and draws through
  its own `FXCamera`, parented to `FlightCamera.fetch.mainCamera`, with replacement shaders. A
  case vessel is never the active vessel and the capture camera (D4) is not the flight camera, so
  the part sweep has no real side to compare; R1 photographs them from the flight camera instead.

### E.1 Effects in P8, and how each is found per part

P8 adds four families, all defined in a new pure `PartParityFxRules` and planned only by the new
`fx=` argument (E.5). Two are stochastic (`plume`, `rcs`: the E.4 instrument); two are
deterministic state cases (`heat`, and lamps in the new context `plate`) captured and judged by
P6's machinery. Each family matches with the SAME predicate as its recorder poller (the P6 rule),
over the prefab's module list (type chain to `PartModule`) and its `partConfig` MODULE / EFFECTS
nodes.

| Family | Predicate (the recorder's own) | State words | What is compared | stock-minimal / modded-compat / modded-restock cases |
| --- | --- | --- | --- | --- |
| `plume` | every `as ModuleEngines` module, engine index = the `EncodeEngineKey` module index (`FlightRecorder.CheckEngineState`) | `burn-full`; `burn-low` (30 %) unless throttle-locked; `main-full` / `main-low` (E.2, not in the counts here) | flame and smoke particles (E.4); the body atlas carries the throttle glow (`FXModuleAnimateThrottle` on 33 / 13 parts, ReStock's `heatColor` / `throttleColor` `ModuleColorChanger`s on 52 modded parts) and the exhaust `Light`s (structural) | orbit 43 + 31 / 60 + 42 / 60 + 42; air 7 + 7 on each |
| `rcs` | every `as ModuleRCS` module (`FlightRecorder` RCS cache) | `rcs-fire` | puffs of the nozzles stock fires (E.2); the body atlas carries `FXModuleAnimateRCS` glow | 7 / 19 / 19 |
| `heat` | `ModuleAnimateHeat` (`PartStatePoller.PollAnimateHeat`) | `heat-medium`, `heat-hot` | the heat clip's colour and pose on the body, P6 rows and judge | 32 / 26 / 26 |
| `light` in context `plate` | the recorder's light check (P6 S2, `PartStatePoller.PollLights`) | `lit` | the light the lamp casts on a matte plate (E.2), plus the part's `Light` components structurally | 15 / 18 / 18 |

modded-restock (E.6) is provisioned (PR #2783, 2026-11-22; ModuleManager cache has no
`ModuleWaterfallFX`, ReStock's own `restock-fx-*` particle FX are live on both sides); its counts
are modded-compat's with the Waterfall patches gone, and its first step logs the exact ones.

Engines by type, stock (modded): 28 (39) liquid, 12 (18) solid (throttle-locked, no `burn-low`),
7 (7) air-breathing modules on 6 parts (`JetEngine`, `RAPIER`, `miniJetEngine`, `turboFanEngine`,
`turboFanSize2`, `turboJet`), 1 nuclear, 1 ion, 1 monopropellant; 2 multi-mode parts (`RAPIER`,
`turboJet`). EFFECTS on stock parts: `MODEL_MULTI_PARTICLE` (21 parts), `PREFAB_PARTICLE` (19) or
legacy `fx_*` keys (27 engine / RCS parts: `fx_exhaustFlame_*`, `fx_smokeTrail_*`,
`fx_exhaustSparks_*`, and `fx_exhaustLight_*`, a Unity `Light`). On modded-compat the Waterfall
packs patch every liquid, nuclear, ion and monopropellant engine, every jet and every RCS part
checked (46 engine and 13 RCS parts carry `ModuleWaterfallFX`), and 7 lamps (`spotLight1..3`,
`spotLight1.v2`, `spotLight2.v2`, `groundLight1`, `groundLight2`); the solid boosters
(`solidBooster.sm.v2`, `solidBooster.v2`, `Shrimp`, `Mite`, `sepMotor1`, `LaunchEscapeSystem`)
and the nav, dome and strip lights are not patched. `LaunchEscapeSystem`'s stock ghost skipped its
particles until GHOST-LES-NO-PLUME; it is judged like any other case.

Out of P8, each an exclusion reason (`PartParityFxRules.ExclusionReasons`, mirrored as
`partparity.FX_EXCLUSION_REASONS`):

- `fx-reentry-camera`: stock reentry fire and Mach effects (above; R1 covers them).
- `fx-blackbody`: stock's blackbody glow of every hot part (`Part` updates a
  `MaterialColorUpdater` on `_TemperatureColor` from `PhysicsGlobals.GetBlackBodyRadiation(
  skinTemperature)` above 798 K). The ghost carries no part temperature by design (3-state heat
  levels, never temperatures; its reentry glow is a trajectory effect), and nothing in
  `Source/Parsek/Ghost/` writes `_TemperatureColor`. P8 SUPPRESSES it on every real FX case
  (`part.blackBodyRadiationAlphaMult = 0`, the public field its alpha is multiplied by) so it can
  never leak into a heat or plume picture; R1 shows it at vessel scale.
- `fx-ablator-char`: `ModuleAblator`'s char (8 / 12 parts), driven by reentry heating (R1).
- `fx-needs-air` (orbit runs): an air-breathing module; its cases run in the air context (E.2).
- `fx-needs-water` (orbit runs): an engine or RCS that burns sea water (`IntakeLqd`); its cases run
  in the air run too, held under the sea ("Sea water" in E.2).
- `fx-throttle-locked`: `burn-low` of a throttle-locked engine (every solid booster).
- `fx-no-light`: the plate case of a `ModuleLight` part whose prefab has no `Light` component
  (ReStock's `telescopicLadderBay`, since 2026-11-23); read live, so the config part lists keep it.
- `fx-engine-cannot-start`: a plain `ModuleEngines` whose part has a light on its `power` effect
  (Kerbal Aircraft Expansion's jump jet, since 2026-12-28; read live). Stock's `SetupFXGroups` clears
  the flameout group's lights and then indexes that list once per power light, so the engine's
  `OnStart` throws in KSP 1.12.5 with any mods, and it never runs.

P6 does not change. The FX families and the `plate` context live in `PartParityFxRules`, not in
`PartParityStateRules`: `Families`, `OrbitContexts` (`alone`, `stacked`, `fgv`) and the D.1
exclusions `p8-heat` / `p8-fx` stay as they are, so `states=all` (with or without `contexts=`)
plans exactly what PP-3 to PP-6 plan today. Pinned by the existing D.1 count cells
(`StockMinimal_EnumeratesTheD1Counts`, `ModdedCompat_EnumeratesTheD1Counts`), the committed
stowed-id literal, Python's `FAMILIES` sync cell, and two new cells in F1: a `states=all` plan
holds no FX key, and with `fx=none` every plan, control set and manifest `settings` equals
today's for the PP-1 to PP-6 arguments.

Not separate cases: a lit lamp's lens and flare (P6's `lit` case, with the `lightBrightenSpeed`
settle handed to the state driver by todo GHOST-LIT-SPOTLIGHT-LENS), engine and RCS glow (the
plume / rcs case's body atlas), the exhaust `Light` of legacy engines (the case's structural
`Light` diff). ReStock's engine glow is a `ModuleColorChanger` an `FXModuleThrottleEffects` sets by
name, ramping at `animRate`; the ghost plays it from the recorded power (todo
GHOST-RESTOCK-NOZZLE-GLOW), which the sweep brings to the capture's UT with the clip glows
(`AdvanceNozzleGlows`). The start route cannot match a bell mid-ramp: stock does not persist where
the ramp stood and starts it at `animState`'s end when it loads the part, so the start-route ghost
shows what a load would and the real part, which was not loaded, does not. Since 2026-11-24 the start
route is compared with the real part as a load leaves it (E.4, "Start-route reload").

### E.2 Producing each effect on the real side, and the same state on the ghost

Every working case runs P6's sequence (D.3: spawn, settle, stowed inputs, press, wait for done
while the recorder's own pollers run into the case's `PartParityPollSink`, records, ghosts,
capture, teardown) with the additions below.

Recorder side. The engine and RCS pieces of the recorder the sweep needs are already
`internal static` and already reused outside `FlightRecorder`: `CheckEngineTransition`,
`ShouldRecordEngineAsIgnited`, `ComputeRecordedEnginePower`, `ProcessRcsDebounce`,
`ComputeRcsPower` are called by `ParsekFlightPostSwitchAutoRecord` today. So no extraction: the
sweep calls them with the recorder's own live reads (`ShouldRecordEngineAsIgnited(
engine.EngineIgnited, engine.isOperational, engine.finalThrust)`,
`ComputeRecordedEnginePower(engine.currentThrottle, engine.finalThrust, engine.maxThrust)`,
`active = rcs.rcs_active && rcs.rcsEnabled`, `RcsDebounceFrameThreshold = 8` frames), and an
xUnit source cell pins those three expressions in the sweep's poll AND in
`FlightRecorder.EngineAndRcs.cs` (comments stripped), the P6 `EveryFamilyPredicate_IsTheRecordersOwn`
pattern, so the two cannot drift.

Engines (orbit, the PP-1 host `eva2-lko-crewed`):

- Authoring, into the subject's MODULE node: `independentThrottle = True`,
  `independentThrottlePercentage = 100` (30 for `burn-low`), `thrustPercentage = 100`. A lone
  engine has no command part, and `ModuleEngines.UpdateThrottle` reads
  `vessel.ctrlState.mainThrottle` only when `part.isControllable`; the independent throttle branch
  (and `throttleLocked` for a solid booster) needs no control. `exhaustDamage = False` (no visual,
  no raycast heating of a neighbour). A `MultiModeEngine` part gets `autoSwitch = False` and the
  `runningPrimary` of the module under test (the RAPIER's closed cycle in orbit, its air mode in
  the air context).
- Propellant: `CheatOptions.InfinitePropellant` for the step, restored in `StepContext.Cleanup`,
  one Info line each way. In `ModuleEngines` the cheat sets the fuel fraction to 1 before
  `RequestPropellant` is reached, so a lone engine with no tank (and the ion engine's charge)
  burns. Global, but the host fires nothing.
- SmokeScreen's particle limit: lifted to 1,000,000 for the step (`PartParitySmokeScreenLimit`),
  restored in `StepContext.Cleanup`, one Info line each way. SmokeScreen thins every plume above
  1,000 particles over all craft, and a wave burns several engines at once, so real plumes were
  photographed thinner than one ship in play shows them. Ghosts built meanwhile read the lifted
  value. The mod saves changed settings to its folder; the write is marked as saved, so the test
  value stays out of it. The limit itself is checked by `PlumesAreThinnedOverTheLimit`.
- Engines that need the player first (`PartParityFxEngineCharge`, nine of Far Future
  Technologies): its two engine modules shut the engine down in the tick it ignites unless the
  capacitor is full (`ModuleChargeableEngine`) or the reactor runs (`ModuleFusionEngine`). The
  first is authored charged, the second running with its fuels aboard (the cheat covers only what
  `ModuleEngines` asks for), and the heat limits of a part without radiators are lifted. A USITools
  pulse engine (`USI_PulseDrive`) burns without charges but blasts none: it carries the first of its list and is staged (the mod throws them on a staged part alone).
- Press: KSPEvent `Activate` (P6's `BaseEvent.Invoke`). Real done: the recorder's ignition
  predicate holds, `currentThrottle` is within 0.01 of the request (jets spool,
  `useEngineResponseTime`), and the event route has recorded `EngineIgnited`. After it, an engine
  case holds (inside the press timeout) while the recorder still owes the settled-throttle event
  (`IsEngineSettlePending`), so a jet is read at rest and not on the last 0.05 step. Timeout 10 s (45 s or more, "F7 as built",
  for a module with `useEngineResponseTime`: a jet's spool has a time constant of about 8 s, so
  it reaches 0.99 of the request after about 38 s, E0 U1) -> `state-timeout`.
- Stock FX inputs, for the record: `ModuleEnginesFX.FXUpdate` drives `running` with
  `currentThrottle`, `power` with `finalThrust / maxThrust`, `spool` with a lerp of the throttle;
  the legacy `ModuleEngines.FXUpdate` drives its `power` group at
  `Lerp(0.45, 1.2, currentThrottle)` and `running` at `Clamp(finalThrust / (0.5 maxThrust), 0.5,
  1.75)`. Every stock EFFECTS curve keys on power alone (`ModelMultiParticleFX.OnEvent(float
  power, ...)`), so a vacuum burn shows a rocket's whole stock look; only Waterfall reads
  atmosphere depth.
- Test-stand hold: every physics step, after the simulation (a `WaitForFixedUpdate` loop, which
  resumes after the physics step), the case vessel's root position, rotation, velocity and
  angular velocity are written back to its slot pose relative to the host (the VesselMover
  pattern), so thrust and torque never move it. The look compared is the held engine's, the look
  a player sees on the pad under the clamps. Proof: `fx.hold.maxDriftM`, the drift at RENDER
  time (read in `LateUpdate`, after the write), under 0.001 m, and one Verbose `hold drift` line
  per case. The displacement the simulation makes inside one step, before the write, is a dt^2
  (0.057 m for a lone LV-T45, 0.077 m for an LV-T30) and is logged as `fx.hold.stepM`, never
  gated: nothing renders between the step and the write (E0 U3).
- Determinism guards: the part's internal and skin temperatures are written back to their spawn
  values every step (engines heat their own part; `ModuleAnimateHeat` on the jets and the
  nuclear engine would drift hot during a burn), and blackbody is suppressed (E.1).
- Orientation: each plume case spawns with its thrust axis along the orbit normal, so no plume
  points along the slot line at a neighbour or the host.

Air-breathing engines: in the air context of D.4 (pad host `b1-pad-craft`, `host-not-at-pad`,
the showcase band 1600 m above sea level) through `PartParityAirContext`'s admission and spawn,
but HELD (the hold above, against the surface frame) instead of falling: a static jet at 1600 m.
With the cheat the intake air is met; the thrust is the static thrust (`velCurve` at Mach 0),
spike U1. Waves of 4.

RCS (orbit):

- Control: a lone RCS part is not controllable, but `ModuleRCS.Update` builds its input from
  `vessel.ctrlState` (X / Y / Z, pitch / roll / yaw) with no control check in the decompiled body,
  and `FixedUpdate` fires only with the vessel's `RCS` action group on. So the press turns the
  group on (`vessel.ActionGroups.SetGroup(KSPActionGroup.RCS, true)`) and feeds the input
  through the case vessel's own `OnPreAutopilotUpdate` callback, which `Vessel.FeedInputFeed`
  runs on its `ctrlState` every physics step; the callback is removed at teardown. A value written
  into a non-active vessel's `ctrlState` from a MonoBehaviour is reset to zero before every
  `FixedUpdate`, so it fires only when the writer happens to run after the reset (E0 U2).
- The input, chosen so R4's gap does not decide the verdict. Stock fires nozzle i at
  `Max(Dot(axis_i, inputLin), 0)` (decompiled `ModuleRCS.FixedUpdate`; `axis_i` the thruster's
  `up`, or `forward` with `useZaxis`). No input fires every nozzle (opposed nozzles cancel), so the
  input is the one that fires the most nozzles EVENLY: a pure rule over the prefab's thruster axes
  in part space (`PartParityFxRules.ChooseRcsInput`) scores the 26 directions of the unit cube
  (6 faces, 12 edges, 8 corners, normalised) by, in order, the number of nozzles firing at 0.5 of
  the strongest or more, then the smallest spread between the fired nozzles' forces, then the
  largest mean; ties go to the earlier direction in a fixed order. It runs on the prefab, before
  the spawn, so the search fires NOTHING: no `RCSActivated` / `RCSThrottle` from a trial input can
  reach the event route (a trial input that fires 8 frames would be booked by the debounce; the
  group alone at zero input books nothing, since the recorder books firing thrusters, not the
  group: todo GHOST-RCS-FIRES-CONTINUOUSLY-AFTER-ACTIVATION). The press sets the chosen input with the group; the stowed
  inputs (snapshot, seeds) are taken before it, the poll sink runs from it. The rule transcribes
  stock exactly (E0 U2): it skips the thruster transforms stock skips (inactive, or at the world
  origin: 5 of the 9 on `RCSBlock.v2`), maps the direction through the vessel's
  `ReferenceTransform` as `ModuleRCS.Update` does (`inputLin` = (X, Z, Y) of `ctrlState`), and
  the press compares the nozzles stock fired with the prediction; a difference is the setup
  status `rcs-input-mismatch` (an `error`). The spike's rule matched stock on 3 of 4 parts and
  predicted 3 fired nozzles on stock `RCSblock.01.small` where stock fired none.
- What is judged and what is shown. The recording keeps one power per module (`ComputeRcsPower`:
  the sum of the forces over `thrusterPower` x the nozzle count) and the ghost fires every nozzle
  of the info at it (`SetRcsEmissionWithOutcome` plays every particle system). So the judged
  comparison is the fired nozzles only: the ghost's particle renderers of the other nozzles are
  hidden for the judged capture (by thruster index, a read-only record F2 adds), and of the fired
  nozzles' puffs the judged measures are presence, origin, lateral offset, direction and colour
  (E.4). Length, width and brightness depend on the power, which R4's gap sets on the ghost, so for
  RCS they are reported, never judged, beside the expected ratio `rcsPowerRatio` = the recorded
  mean power / the mean fired-nozzle force. The known difference itself is a flag
  `rcs-known-difference:nozzles=<fired>/<total>,power=<ratio>` and a third FX row group,
  `ghost-all` (the event-route ghost with every nozzle shown), captured and measured, never judged.
  The viewer shows it apart (E.7).
- Done: `RCSActivated` recorded (after the debounce), then the plateau below. Held as above.

Heat (orbit, deterministic): the press writes the part's temperature every physics step after the
simulation (the hold's step order), so `ModuleAnimateHeat.Update` (which reads
`part.temperature`, or `skinTemperature` with `useSkinTemp`) sees it in the same frame. Stock's
scalar is `(T + lerpOffset) * lerpDivRecip`, clamped, with the defaults `lerpOffset =
-draperPoint`, `lerpMin = 0`, `lerpMax = maxTemp`, so `(T - draperPoint) / (maxTemp -
draperPoint)` (decompiled `HeatEffectStartup` / `UpdateHeatEffect`); the driver inverts the
module's LIVE lerp fields, never the defaults. The ghost samples its heat clip at t = 0.5 (medium)
and t = 1.0 (hot) (`SampleHeatAnimation3State`), so `heat-medium` writes the T of scalar 0.5 and
`heat-hot` the T of scalar 0.999 (T = maxTemp overheats the part). Blackbody suppressed. Done: the
recorder's heat reader (`NormalizeAnimateHeatScalar`) reads the target within 0.01 and
`PollAnimateHeat` emitted the level's event; then P6's settle. The ghost routes are P6's three
(D.5).

Light on a plate (orbit, deterministic): P6's `lit` press, settled for the module's
`lightBrightenSpeed` + 0.5 s. A plate (a `CreatePrimitive` quad, collider destroyed, a neutral
lit material, the planted cube's lifetime rules of 4.5) faces the light: 3 m along a spot light's
forward, 1 m along a point light's lens axis (the light transform's forward), on the layer of the
part's first rendered renderer. The plate layer is rendered per side with the rig lights and
every scene light off EXCEPT that side's own `Light` components (the other side's disabled for the
render and restored, inside the one synchronous capture call). The picture is the footprint on the
plate: P2's shape and colour measures, deterministic. A floor makes a dark plate unmeasurable
rather than a pass: when the REAL side lights fewer than `PlateLitMinPct` (2 %) of the plate's
pixels above `PlateLitMinLum`, the case is the setup status `plate-not-lit` (an `error`, with the
light's type, range, spot angle and `cullingMask` in the detail), never judged. Spike U9 proves a
part `Light`'s `cullingMask` reaches the plate's layer. The part's `Light` components are also
diffed structurally (type, colour, intensity, range, spot angle, part-local pose:
`lightsDiffer`).

The ghost side of a plume or rcs case is built through the D2 seam on P6's two judged routes
(D.5): the event route (the snapshot before the press plus the polled `EngineIgnited` /
`EngineThrottle` or `RCSActivated` events) and the start route (the snapshot while burning plus
its seeds: a recording that starts mid-burn, a chain split, a Re-Fly). The stowed reference ghost
stays (engine off: it proves the glow is visible at all). Each ghost is primed EXACTLY as
production brings a ghost onto the screen:

1. `GhostPlaybackEngine.PrimeHiddenPartStateAtUT` as today (the part-event cursor reset, the
   events, robotics, deployables, synthesized motion, then `StopVisualFxForFrame` under the
   hidden-prime policy, which stops every engine and RCS effect, then `UpdateAudioAtmosphere`).
2. Activation as in production's watch-sync path: `ActivateGhostVisualsIfNeeded`, and when it
   activated a deferred state, `ShouldRestoreDeferredRuntimeFxState` ->
   `GhostPlaybackLogic.RestoreDeferredRuntimeFxState`.
3. The first unsuppressed frame of `ApplyFrameVisuals`, without its two instance calls
   (`UpdateReentryFx`, which can call `TryPerformLazyReentryBuild`, and `UpdateLaunchDust`: both
   read the engine's body and trajectory state, and a part case has neither): the rest of that
   branch, in its order, is `UpdateEvaJetpackPlumeForFrame`, `RestoreAllRcsEmissions`,
   `UnmuteAllAudio` (or `MuteAllAudio` for a boundary-overlap secondary),
   `RestoreActiveEngineFx` when `ShouldRestartEngineFxAfterSuppression(false, priorSuppressed)`
   (true after step 1, so the engine restarts from the last recorded power), then
   `UpdateEngineSmokeTrailFades` (stock's `SmokeTrailControl` air-density fade, which reads
   `state.lastInterpolatedBodyName` / `lastInterpolatedAltitude`: a part case sets both from the
   real vessel, or its smoke is left as built), then `UpdateAudioAtmosphere`. F2 extracts that tail up
   to and including the smoke fade as an engine-owned static,
   `GhostPlaybackEngine.ApplyUnsuppressedFxRestore(state, priorVisualFxSuppressed)`, called by
   `ApplyFrameVisuals` after `UpdateLaunchDust`; inlining it back gives the old body (P2's inline
   fold proof). The audio update stays outside it, because `ApplyFrameVisuals` runs it after BOTH
   branches; the part case calls it after the static. `state.visualFxSuppressed` is set false
   first, as `ApplyFrameVisuals` does.

So the ghost's effects start as on a playing ghost's first visible frame, and its particles then
simulate in real time beside the real ones (the ghost is active, so `ParticleSystem.Play` is not a
no-op, 9.3). The ghost's reach is read back read-only per route (`fx.ghostEvent` /
`fx.ghostStart`: the engine / RCS info holds the power, at least one emitter emits, the
`GhostPartEventApplyTally` outcome for the `EngineFx` surface), anything else being
`state-not-modelled:<route>:<outcome>` as in P6. E0 U2 found this priming left every RCS ghost
dark (todo GHOST-RCS-DARK-AFTER-FX-SUPPRESSION); since that fix `RestoreAllRcsEmissions`
re-lights every module with recorded power, so an rcs case reaches its ghost on both routes.

Warm-up and plateau, on EVERY side. The event-route ghost can only be built once the real side
has recorded its events, so its particles start from nothing seconds after the real ones. After
the last ghost of a case is primed, the case waits until every side (real, ghost event, ghost
start) has (a) run for at least the longest particle lifetime among its own systems
(`ParticleSystem.main.startLifetime` maximum, or `KSPParticleEmitter.maxEnergy`) since its prime,
and (b) a stable signal over the last 0.5 s (change under 10 %); cap 8 s, or 1 s past the longest
lifetime when that is later, at most 20 s ("FX instrument fixes" in E.4), then captured and
tagged `fx-not-plateaued:<side>`. The signal is the live particle count only for a side whose
systems report their particles; it is the side's `flame` coverage (one 128 px render per 0.25 s)
for a side with no particle system (every Waterfall side: the real LV-T45 on modded-compat has
none) or whose flame systems read 0 particles while they draw (the stock legacy
`fx_exhaustFlame_*` systems, E0 U5). Measured (E0): the real side plateaus 5.1 to 7.3 s after the
press (the 7 s smoke lifetime dominates), the event-route ghost 4.1 to 7.7 s after its prime. Each side's time is recorded (`fx.warmupS.real` /
`.ghost` / `.ghostStart`). A wave builds and primes all its ghosts first, so the warm-ups overlap,
then accumulates case by case.

A plume that only an ignition curve draws (2026-12-29, PP-141: Avalanche's separation motors, 4 s) has
no steady state to wait for. `WaterfallPlumePlan.IgnitionPlumeSeconds` finds it from the part's config.
Such a case runs alone in its wave, skips the 0.5 s settle and the plateau, and is captured at once; it
carries `fx-not-plateaued`, so two dark sides read warn, not pass. `case <id>: ignition plume: curveS=
lastSampleS= inside=` tells whether the last sample fell inside the curve, and a lane can require
`inside=true`.


After a stop (2026-12-29, todo GHOST-FLAME-GONE-AT-ENGINE-STOP). When a recorded engine or thruster
stops, or a thruster block goes on with other nozzles, the particles in the air live out their time, as
stock's do (decompiled `ModelMultiParticleFX.OnEvent`, `PrefabParticleFX.OnEvent`, `FXGroup.setActive`:
power 0 only stops emitting). They are cleared in the same frame when the replay is no longer where they
hang or the part is no longer there: the clock jumps (back, or more than 1 s in one step), the stop is
more than 1 s old when it is applied, a loop starts again, the effects are hidden or too far away, the part
is decoupled or destroyed, or the next recording of the ship takes the ghost over. The puffs of a nozzle left
out while its block fires on end by their own lifetime even over a jump, like those of the nozzles that
still fire. A Waterfall plume dies down by its own rule. Not covered by a pair capture, which measures a burning part; lane PP-173 counts the
particles of both sides after the stop.

F2 as built (2026-11-23, no behaviour change, IL proofs in `<umbrella>/logs/refactor/p8-f2/`):

- `GhostPlaybackEngine.ApplyUnsuppressedFxRestore(state, priorVisualFxSuppressed)`
  (`GhostPlaybackEngine.InRangeRender.cs`, `internal static`): `UpdateEvaJetpackPlumeForFrame`,
  `RestoreAllRcsEmissions`, `MuteAllAudio` for a boundary-overlap secondary else
  `UnmuteAllAudio`, `RestoreActiveEngineFx` when `ShouldRestartEngineFxAfterSuppression(false,
  prior)`, then `UpdateEngineThrustFractions` (ghost-fx-3, 2026-11-23),
  `UpdateEngineSmokeTrailFades` and `UpdateWaterfallLightFxAir` (a lit lamp's Waterfall beam air
  input, from the same ghost air and density cache; 2026-12-08). The smoke fade belongs IN it: it is part of the
  same unsuppressed branch, it runs after every emission write of the frame (the restore
  re-enables smoke renderers, and the fade re-hides a vacuum trail), and leaving it out would
  give a part case a smoke look production never shows. It reads the ghost's
  `lastInterpolatedBodyName` / `lastInterpolatedAltitude`, so F3 sets both from the held real
  vessel before the call (absent, the fade returns without a write and the smoke stays as built).
  So F3's step 3 is: `state.visualFxSuppressed = false`, `ApplyUnsuppressedFxRestore(state,
  true)`, `GhostPlaybackLogic.UpdateAudioAtmosphere(state)`. Proof: the inline fold of the
  static back into `ApplyFrameVisuals` equals the old body instruction for instruction and local
  for local, with one documented operand change (the restart predicate's first argument,
  `ldarg suppressVisualFx` -> `ldc.i4.0`, which is false on that branch).
- `GhostFxFingerprint.BuildEntries(EngineGhostInfo)` / `BuildEntries(RcsGhostInfo)`: one
  `FormatEntry` line per live particle system, in build order, read straight from the info and
  never rate-limited. `LogInfo` reads its lines through the same loop
  (`BuildEntries(list, reader, out nullSystems)`, the Unity reads in a `NoInlining`
  `ReadSystem`). Proof: every operand of the old `LogInfo` body is in the new three bodies; the
  rest is the reading struct and the cached delegate.
- `RcsGhostInfo.particleThrusters` (`RcsParticleThruster { transformName, thrusterIndex }`),
  index-parallel to `particleSystems` as built, read through `TryGetParticleThruster` (false once
  teardown clears the systems). `thrusterIndex` is the transform's position among every
  transform of that name under the part prefab, depth-first pre-order, BEFORE the variant
  filter: stock's `ModuleRCS.thrusterTransforms` walk (`Part.FindHeirarchyTransforms` from the
  part's `model` child), so it is stock's nozzle index when the EFFECTS transform name equals
  the module's `thrusterTransformName` and every match sits under `model`. F3 is to check both
  per case (a mismatch is a setup fault, not a hide). Since RCS-PER-NOZZLE-RECORDING playback
  reads it through `TryGetParticleThruster` to draw only a recorded mask's nozzles.
  Proof: `TryBuildRcsFX` and the `RcsGhostInfo` constructor are their old bodies with
  instructions inserted only (P3's check).
- The recorder source pin, `PartParityFxRecorderPinTests`: at every call site of
  `ShouldRecordEngineAsIgnited`, `ComputeRecordedEnginePower`, `CheckEngineTransition` and
  `ProcessRcsDebounce` in `FlightRecorder.EngineAndRcs.cs`, `BackgroundRecorder.PartEventPolling.cs`
  and every `*PartParity*.cs` under `TestCommands/` and `InGameTests/`, the arguments are the
  recorder's live reads (receiver name free), and `RcsDebounceFrameThreshold` is 8. No sweep file
  polls yet, so the sweep half binds when F3's driver lands. Correction to the paragraph above:
  `ParsekFlightPostSwitchAutoRecord` calls only `CheckEngineTransition` and `ProcessRcsDebounce`,
  and feeds the first `EngineIgnited && isOperational` and the raw throttle (an activity
  detector), so it is not the sweep's reference; the recorders are.

F3 as built (2026-11-23). The FX half of the sweep: `PartParityFxDriver` (three partials: the
press and the poll, the capture, the plate), `PartParityFxRun` (one case's state),
`PartParityFxHold` (the test stand), and the pure `PartParityFxFraming`, `PartParityFxControls`
(evidence flag, judge) and `PartParityFxStructure` (inventory diff). An FX case is a P6 wave case
with `WaveCase.Fx` laid over `WaveCase.State`: `TryPress` / `TryStep` hook P6's press and step, its
ghosts are P6's three routes, and an `fx:<bucket>` wave kind admits up to 4 of them. The
air run waited for F7 ("F7 as built" below). Decisions:

- Prime. `PrimeVisible` sets `lastInterpolatedBodyName` / `lastInterpolatedAltitude` from the held
  vessel, then E.2 step 3. Since ghost-fx-3 (2026-11-23) it also sets
  `lastInterpolatedSurfaceVelocity` (the held vessel's `srf_velocity`, source `Positions`), as
  playback's `SetInterpolated` does for a playing ghost: a jet's thrust share follows mach, and a
  ghost whose ground speed is unknown keeps its share. `ctl-fx-smoke-dropped` leaves the body name unset on both ghosts, so
  their smoke draws as built (F4 noted the control could not be met otherwise), and since 2026-11-24
  switches `GhostWorldSpaceEmitter` off on them, or the smoke is left behind in orbit as a real
  part's is and there is none to drop (PP-9 `2026-11-24_2040` read the control bad). A start ghost's
  "first frame at the target" is read again after the visible prime, which is the frame that lights
  its engine.
- A renderer counts as drawn only when its system plays or has particles: stock leaves idle systems
  enabled (the Hammer's `fx_exhaustSparks_yellow`). An undrawn entry is `{key, rendered: false}` in
  `fx.structure`. Particle reads and the plateau use drawn systems only, so a vacuum-hidden smoke
  trail's lifetime no longer sets the wait (LV-T45 real side: 1.3 s, where E0 measured 5.1 to 7.3 s).
- Controls write the `event` route only: 8 entries, real-vs-real with 8 samples a side (16 split).
  `warmupS` and `plateau` are written for a plume or rcs case only (a heat or lamp case waits for no
  plateau, so none reads as missed). `n/a` controls write no sidecar. `fx.plate.litPct` is a
  fraction; the plate atlas is P6's four rows with one view, `plate`; the ghost-all route is `all`.
- `ctl-fx-plume-short` shrinks the ghost's FX roots to 0.4 with
  `ParticleSystemScalingMode.Hierarchy`. E.5's recipe (start speed, lifetime and energy scaled) does
  not shorten a stock legacy flame, which has no start speed and is a stretched billboard whose
  length is its size and its velocity over lifetime: scaled by 0.5 the LV-T45 flame measured 0.77 of
  the intact one, by 0.35 0.73 with a hue failure on the saturated bottom view; shrunk, it measures
  0.42 with the colour intact.
- `ctl-fx-plume-shift` moves the roots, across and along, by the larger of 10 % of the body and 12 %
  of the near box (0.594 m each on the LV-T45). 10 % of the body (0.13 m across, 0.17 m along, about
  12 and 16 px) is under both lines (5 % and 10 % of a 359 px plume); as built it measures 56 px
  lateral and 59 px origin.
- `ctl-heat-events-dropped` skips a subject whose model lacks the clip its `ModuleAnimateHeat` names
  (`HasHeatClip`, `Part.FindModelAnimators`). Stock's two listed nose cones name `Cone_Heat` and
  neither carries it, so the real part never glows there. Subject on stock: `noseConeAdapter`
  (`HeatControlParts` gained it and `avionicsNoseCone`).
- The nozzle hide maps by index, not by name. Stock plays nozzle i's puff on emitter i of the
  EFFECTS node (`ModuleRCSFX.UpdatePowerFX(running, idx, power)` -> `Part.Effect(name, power, idx)` ->
  `ModelMultiParticleFX.OnEvent(power, idx)` over `FindModelTransforms(transformName)`, decompiled),
  so F2's `thrusterIndex` is the nozzle index whatever the transforms are called. Checked per case:
  every transform of that name sits under the prefab's model and the module has a nozzle of that
  index, else `rcs-input-mismatch`. This replaces F2's equal-names condition: on `RCSBlock.v2` the
  EFFECTS transform is `RCSjet` and the module's `RCSthruster` (9 and 9; 2 fired, 2 hidden), so a
  name check would fault the case, and a 0.1 m position match faulted it (the jet sits 0.22 m out,
  the nozzle near the block).
- A case that throws in warm-up, sample or measure is `crashed`; a control that captured no view
  writes no evidence flag and is judged `bad`. Strip and coverage tiles are made opaque before the
  alpha-weighted downsample. `LogHeat` writes a heat case's scalar, animation states and emissive
  colours at the capture (`states=0` on a part with no clip).

Acceptance (2026-11-23, stock-minimal, throwaway spec, fourth flight `2026-11-23_0728`, a DLL from
before #2792; evidence `<umbrella>/logs/flights/p8-f3/`). The 11 orbit controls are `ok` and the
merged F4 judge reads the label REPORT with no problem: every control and the sampled cases
recompute bit-identical. 0 setup faults, every case complete: `liquidEngine2.v2`, `ionEngine`
and `RAPIER` (closed cycle) at burn-full and burn-low, `solidBooster.sm.v2` burn-full, `RCSBlock.v2`,
`vernierEngine`, `standardNoseCone` and `noseConeAdapter` heat-medium and heat-hot, and `spotLight1`
on the plate (a point light by the optional control: `telescopicLadderBay`). Hold drift at render
time at most 0.00003 m. Per-side warm-up lines are logged for every plume and rcs case; one side
(ion burn-low, start route) missed the plateau at the 8 s cap and carries its tag. Teardown:
`step cleanup` reads `casesDestroyed=0 faults=0` on all 18 steps and the propellant cheat reads
`restored -> False` after each. Wall: 92 s for the LV-T45 with its 11 controls, 26 s for a pair of
engine cases, 3 to 20 s elsewhere. U9 re-measured after the light settle: the intensity and colour
gap is real (todo GHOST-LAMP-LIGHT-INTENSITY). The first readings of the ghosts are todo
PARTPARITY-FX-FIRST-READINGS-2026-11-23.

Follow-up (2026-11-23, branch `ghost-fx-2`, flight `2026-11-23_1007`): the lamp light, the engine
and one-nozzle RCS glow and the nose cones without their heat clip now read 0 colour px against the
real part on both routes (at most 3 px on a view; todo PARTPARITY-FX-FIRST-READINGS-2026-11-23).
`CaptureCase` brings the ghosts' nozzle glow to the current UT before every body view
(`AdvanceNozzleGlows`), as a playback frame does: the real nozzle keeps heating through the warm-up
while a primed ghost stands still. A lamp's `lightBrightenSpeed` is a rate, so a lamp at 0.3 (the
ladder's) has not settled after the case's `lightBrightenSpeed` + 0.5 s wait; its real intensity
reads low for about 10 s.

F7 as built, C# half (2026-11-23). An `fx=` run with `contexts=air` is an ordinary air run: its
reset and run steps are admitted by `host-not-at-pad`, and its FX waves keep F3's flow. The
`fx-runs-not-built` refusal, its token and its mirrors are gone. Any label works, so the second
label of PP-5 / PP-6 needs spec steps only (F7's lane half, after F6). Decisions:

- Spawn. `PartParityAirContext.SpawnHeld`: the chutes' band slots (up to 4, 40 m apart), 1600 m
  above sea level, at rest (0 m/s, `HeldDescentMps`) and not falling at 10 m/s, the exhaust axis
  straight down, so no plume points along the band.
- Hold. `HoldReadyCases` attaches the hold on each frame of the spawn wait, so a case never falls
  while the wave's others load; the first physics step snaps it to its slot. The air hold is a
  place of the SURFACE frame (`PartParityHeldSlot`: latitude, longitude, altitude and the
  surface-relative rotation, read through `GetWorldSurfacePosition` in doubles), not a pose
  relative to the host: a host on its gear sways, and 1.6 km away a 0.01 deg turn is 0.28 m.
- Air controls. Their subject, the Flea, breathes no air, so its only plume key is an orbit one
  and F3's `ControlKey` found none in an air run. `PartParityFxRules.ControlPlumeKey` takes that
  key into the air context.
- Spool timeout. `SpoolPressTimeoutSeconds`: 45 s, or 1.1 times the time stock's own spool needs to
  come within 0.01 of the request when that is longer, capped at 120 s. Stock closes on the request
  at `engineAccelerationSpeed` (decompiled `ModuleEngines.UpdateThrottle`): 0.12 /s is 38 s, but the
  Goliath's 0.06 /s is 77 s full and 57 s low, so 45 s would always end its two cases
  `state-timeout`. Every stock orbit engine keeps the 45 s floor.

Sea water (2026-12-25, lane PP-77, todo USI-FOUNDRIES-PARTS). An engine or RCS with a `PROPELLANT`
named `IntakeLqd` (Community Resource Pack; the USI mini-sub) plans in the `air` context as well, so
it shares the pad host and the air controls, but `SpawnHeld` puts it in the sea: at the first point
east of the pad whose sea floor is deeper than 10 m plus 300 m (`FindWaterEastM`, the dust run's
search), 40 m apart, held 5 m under (`SeaHoldAltitudeM`). USITools' `ModuleAquaticEngine` shuts such
an engine down on every physics step its vessel does not touch water (decompiled), so neither the
orbit nor the band can light it. The case spawns 30 m over the water, because a spawn below sea level
takes the splashed path, and its load ranges are widened like a dust slot's (stock packs a splashed
vessel 350 m from the active one). A part's own state decides nothing here: the propellant does.

Propeller discs (2026-12-25, PP-77). A Firespitter propeller with `useRotorDiscSwap = 1` hides its
blades and shows a disc once its share of full speed passes `rotorDiscFadeInStart`, which is
`-ln(1 - fadeInStart) * spinUpTime / engineAccelerationSpeed` after ignition (10.5 s for FTT's
ducted fans). The burn settled at 5.6 to 6.6 s, so the real structure was read on the blades, its
pictures were taken on the ring, and the event ghost, posed at its last event plus 4 s, fell on
either side. Such a case burns until 2 s past the swap (`DiscSwapSeconds`, in `MinBurnSeconds`; a
swap over 30 s is not waited for), and its event ghost is posed no earlier than the real part's own
time. A disc on one side and blades on the other stays a fail.

Slow Waterfall plumes (2026-12-29, PP-141). Waterfall moves its throttle by a rate of its own, 17 s from
dark to full on Pasiphae's upper stage engine, while the ghosts are built at the engine's full plume. Such
a case burns until 1 s past that climb (`PlumeGrowthSeconds`, in `MinBurnSeconds`), 31 s at most.

Acceptance (2026-11-23, stock-minimal, throwaway spec, one flight
`2026-11-23_1014_PPS-10a-fx-f7-air-stock`, PASS attempt 1, DLL sha256 prefix 5059a943; evidence
`<umbrella>/logs/flights/p8-f7/`). Label `f7chute` (the Mk16 at semi and full, the P6 air controls)
ran first and label `f7fx` second on the same host, the PP-5 shape: both controls=ok. `f7fx`: all 14
jet cases reached, 0 setup faults, both ghost routes `applied` on every case, every side of every
part case plateaued inside the 8 s cap, and the four air controls `ok` in C# and in F4's judge
(recompute 10 cases, 0 mismatches, problems none). Spool to within 0.01 of the request: JetEngine
39.4 s full and 29.0 s low, RAPIER in air mode 23.5 and 17.5 s, Juno 38.8 and 28.8 s, Whiplash 23.5
and 17.5 s, Panther dry 9.2 and 6.8 s and wet 5.7 and 4.2 s, Goliath 77.0 and 56.9 s (both past 45 s).
Render-time drift 0.00000 m and 0.000 deg on all 18 cases, controls included; `stepM` at most 0.041 m
(the Flea). A case fell 1.0 to 3.7 m before its hold took it. The RAPIER's own trail is in the flame
layer on both sides: `burn-full` smoke core and envelope are 0 on the real, event and start sides in
all four views, flame core real / event 39344 / 37148 px on `fx-side-a` and 19447 / 27515 on `fx-far`
(todo GHOST-RAPIER-TRAIL-EXTENT). Teardown: cheat `restored -> False`, `casesDestroyed=0 faults=0`,
no Parsek ERROR, and the produced save holds the fixture's two vessels with the host's RCS group off,
as before. Wall: `f7fx` 336 s (waves 29, 84, 77, 114 and 32 s: the slowest spool of a wave sets it),
over E.8's 210 s estimate, inside one 480 s step. First readings: todo
PARTPARITY-FX-AIR-FIRST-READINGS-2026-11-23.

Main-throttle cases as built (2026-11-24, owner's choice of the same day, todo
PARTPARITY-VESSEL-THROTTLE-NOT-DRIVEN). Every plume case above burns on the independent throttle
with the vessel's at 0, so what stock drives by the vessel's throttle stays cold on the real side.
Two new state words, `main-full` and `main-low` (30 %), burn the same engine on the vessel's main
throttle, as ordinary play does. The independent-throttle cases and their ids do not change.

- What depends on it: `FXModuleAnimateThrottle` and `FXModuleThrottleEffects` (decompiled) aim at
  their engine's output or throttle under `dependOnEngineState` with `dependOnOutput` /
  `dependOnThrottle`, and at `vessel.ctrlState.mainThrottle` otherwise
  (`PartParityFxRules.GlowReadsMainThrottle`). Over the three installs that is two clips: the
  Whiplash's `TRJ_Heat` and the wet Panther's `TurboJetHeat`. All 109 `FXModuleThrottleEffects` of
  ReStock and ReStock+ name `dependOnThrottle`, and neither touches the two jets' clips. No plume
  reads it: stock's engine FX read the engine's own `currentThrottle`, `requestedThrottle` and
  thrust. (A `ModuleRCS` with `useThrottle`, a tweakable no part sets, would.)
- Planning: every engine that plans a `burn-low` plans the two, in the same context. `fx=plume`
  (so `fx=all`) selects them only where a glow reads the main throttle, four air cases per install;
  `fx=plume-main`, which `all` does not stand for, selects every engine's, for the controls.
- Drive: `independentThrottle = False`, and from the press the case vessel's own
  `OnPreAutopilotUpdate` writes `mainThrottle` into that vessel's `ctrlState` every physics step
  (stock zeroes the stick and the RCS axes of a non-active vessel there, not its throttle). A lone
  engine has no command module, so stock's `UpdateThrottle` would not hand the throttle on
  (`part.isControllable`) and would keep the engine's last `requestedThrottle`; the same callback
  writes stock's own value there, `mainThrottle * thrustPercentage * 0.01`. Done: E.2's signal, and
  the vessel holds the throttle and the engine does not ignore it.
- Burn time: both clips close on the throttle by 1/80 a second (`responseSpeed` 0.0005), so a case
  whose glow reads it burns 60 s from its press before its ghosts are built (the bell is at 0.53 of
  the throttle); the other main-throttle cases wait for their spool only. The wave bound reads it.
- Isolation: a main-throttle case shares no wave with an independent-throttle one
  (`fx:<bucket>:main`), so those waves keep their cases and their burn times. The throttle written
  is the case vessel's alone, pinned in source
  (`TheMainThrottle_IsWrittenOnTheCaseVesselOnly_AndReleasedToZero`): the host's and the player's
  input are only read, before the step's first such case and after its teardown, and the step's
  `main throttle: cases=<n> stillArmed=0 releasedAt=0.000 host=<a>-><b> input=<a>-><b>` line carries
  them. `Release` takes the callback off and puts the vessel's throttle back to 0 before the vessel
  dies. `fx.drive` gains `mainThrottle` and `independentThrottle`, written by every plume case, and
  the judge errors a case whose state word they contradict (`fx_throttle_problem`), so a throttle
  that reached an independent-throttle case could not pass.
- What the ghost should read. The snapshot's engine module says `independentThrottle = False`, so
  the glow's source is the recorded engine power over the thrust limiter
  (`ResolveVesselThrottleSource`), and at a limiter of 100 % that is the main throttle once the
  engine has spooled up to it. Event route: the stowed snapshot's persisted `animState` (0), then
  the recorded power events. Start route: the snapshot at the capture carries the clip's
  `animState` and its UT, and the seed carries the power. `CTRLSTATE mainThrottle` is read for
  neither: it stands in only when every engine of the glow is independent or throttle-locked
  (#2806), the one case whose main throttle no recorded power tells.
- What the ghost cannot know, because the recording holds the engine's power and not the vessel's
  throttle: while a jet spools, the real bell already follows the full throttle and the ghost's the
  engine's (the Whiplash and the Panther spool at 0.2 /s and faster, so the ghost's bell trails by
  up to 5 s of its 80 s climb); a limiter, a throttle mode or a vessel throttle changed in flight on
  an engine that ignores the main throttle; an idling main throttle over a running independent
  engine. The recorder does not gain the vessel's throttle for this.
- Flown 2026-11-24 (throwaway lanes, todo PARTPARITY-VESSEL-THROTTLE-NOT-DRIVEN): both hot bells
  read 0 px on both routes at full throttle (1 px on the Panther's bottom view), the start route
  exactly at the real level (0.557) and the event route 0.02 to 0.04 of the clip below it.

### E.3 Capture changes

- Layers. Each side's renderers are split by kind (pure `PartParityFxRules.ClassifyFxRenderer`
  over renderer type and shader name, the classification logged per case): `body` (mesh and
  skinned mesh renderers, the P2 / P6 capture unchanged, effects hidden), `flame` (particle
  renderers with an additive shader, and `Waterfall/` mesh renderers except the
  `Waterfall/Distortion` ones, which refract the frame behind them and emit nothing: 1 or 2 per
  Waterfall engine, E0 U7), `smoke` (particle renderers with an alpha-blended shader; a trail with
  an additive shader, the RAPIER's `fx_smokeTrail_aeroSpike`, is in `flame`, so a smoke core of 0
  does not mean no trail). A renderer
  that is disabled (`enabled` false) stays in its layer and draws nothing, as stock's vacuum
  smoke does (E0 U8). Each FX layer is rendered alone, so a body difference (judged by
  P2 / P6) never moves an effect measure; the body does not occlude the plume (stated in the
  viewer).
- Background and glow. Additive light is measured over black only: `flame` renders once over
  black and its RGB is the emitted light; `smoke` renders over black and white (D6) for coverage.
  The target stays `ARGB32`: every FX measure is computed in C# from the 8-bit atlas bytes it
  writes (E.4), so Python recomputes it exactly; additive overlaps that clip at 255 are counted
  per tile (`saturatedPx`), and a half-float target is not used (its values could not be
  recomputed from the file). Clipping is common (E0 U4): 25 % of the real LV-T45's core pixels
  and 64 % of the real Hammer's have a channel at 255, so colour and brightness are measured over
  the core's unsaturated pixels only (E.4). An additive render leaves alpha at 0, so flame
  coverage comes from RGB alone and the strip PNG writes its alpha as 255.
- Culling mask. P6 builds it from the layers of the mesh records (`PartParityCaseCapture`); an FX
  capture's mask is the union of the layers of every renderer that capture shows (body, FX
  layers, the plate), logged, so an effect object on its own layer (`TransparentFX` and others)
  is never culled.
- Time accumulation. After the plateau, N samples (default 16) per FX view, taken round robin
  over the views (one view per frame), each sample rendering every side's FX layers: about 9
  renders per sample frame for 3 sides (12 for an rcs case, with `ghost-all`). Per side, view and
  layer the case counts, per pixel, the samples in which it was covered (alpha byte 128 or more;
  for `flame`, the max channel at `FlameValueMin` or more) and sums their colour.
  One frame is left unsampled after every second round (`PartParityFxRules.IdleFramesAfterRound`,
  2026-11-30, todo GHOST-RAPIER-AIR-LOW-PARTICLE-PHASE), so the shots of a view fall on both frame
  parities. A stock `KSPParticleEmitter` under one particle a frame emits on a fixed frame cycle
  (two particles every second frame at the capture's 0.03 s frame cap); a view shot every fourth
  frame photographed one phase of it only, and a nozzle one frame out of step read as a flame 35 px
  further out. The rounds start on frames 0, 4, 9, 13, 18, 22, ...: the frame parities are
  even over all rounds, over the even rounds and over the odd ones, so both sides of a real-vs-real
  control see both. The sample count, the views and every measure are unchanged.
  Each sample round also reads every side's lit stock emitters (`fx.emission`, 2026-11-30:
  `emitters`, `minPerFrame`, `maxPerFrame`; an optional key, absent from older sidecars).
  Each sample also reads every side's live particles (`ParticleSystem.GetParticles`): count,
  speed, direction, size and the 95th percentile distance along and across the exhaust axis in
  part space. Odd and even samples are also kept apart (split halves, E.4).
- Framing. The FX box is NOT built from renderer bounds (E0 U8: in orbit the real side's
  world-space systems hold particles kilometres from the part, so their renderer bounds were
  centred 6 to 9 km away and an 80 m clamp along the axis still framed empty space). It is the
  body box stretched along the exhaust axis to the 95th percentile along-axis distance, over the
  plateau wait of every side, of the particles within 200 m of the nozzle, clamped to 80 m (flag
  `fx-framing-clamped`), and widened to the same percentile across the axis, at least the body's
  width. Views: `fx-side-a`, `fx-side-b` framed on the body box stretched along the exhaust axis
  to three body lengths (the flame at the nozzle), `fx-bottom` on that box twice as wide (the
  flame's cross-section is wider than the body), and `fx-far` (the `side-a` direction) on the FX
  box (the smoke trail). Ortho; clip planes from the box used.
- Hide everything else. A 50 m smoke trail can reach a neighbour slot and the host, and the
  culling mask is layers only. The FX capture's hide set is every renderer of every loaded vessel
  and every live ghost (gathered at the wave start, refreshed per case), not only the case's
  sides. `ctl-empty` runs inside a burning wave to prove it.
- Strips. For the viewer, K = 12 frames of `fx-side-a` per side (body and effects together, as a
  player sees them, over dark grey), one frame every second sample frame, in one PNG per case.

### E.4 Comparing stochastic effects

C# measures and Python decides (D7). Every FX measure is computed in C# from the 8-bit FX atlas
tile it writes, never from the float accumulators, so Python recomputes it to the same value:

- The tile: alpha = `floor(255 k / N + 0.5)` (k = covered samples), RGB = the covered samples'
  mean colour, rounded the same way; the sidecar stores N, so Python recovers k exactly
  (`round(alpha N / 255)`, a bijection for N up to 255).
- CORE = pixels with k at least N / 2 (`FxCoreFraction` 0.5); ENVELOPE = k at least 1.
- Luminance uses the Rec. 709 weights (0.2126, 0.7152, 0.0722); hue is the HSV hue of the
  8-bit mean colour in 12 bins (`FxHueBins`) weighted by luminance; chromaticity is (r, g) over
  r + g + b.
- Every constant (`FxCoreFraction`, `FlameValueMin`, `FxAlphaCovered = 128`, `FxHueBins`, the
  weights, the thresholds below as defaults) is declared in `PartParityFxRules` and mirrored in
  `partparity.py` by F1, so the measure code (F1b) adds no mirrored literal.

The sidecar carries each view's projected nozzle point and exhaust axis (`axis.originPx`,
`axis.dirPx`), so every derived measure is recomputable from the atlas and the sidecar alone.
Per route (event, start), FX view and layer:

| Measure | Definition | Views | Fail (starting guess) | Warn |
| --- | --- | --- | --- | --- |
| presence | core px on each side; `fx-missing` / `fx-extra` when one side has at least `FxPresenceMinPx` = 64 and the other 0 | all | either | - |
| origin | where the envelope starts along the axis, minus the nozzle point | side, far | more than max(4 px, 10 % of the real length) | three quarters of that |
| lateral offset | distance of the core centroid from the axis line, ghost minus real | side, far | more than max(4 px, 5 % of the real length) | three quarters of that |
| length | envelope extent along the axis from its origin | side, far | differs by more than 25 % of the real | 18.75 % |
| width | largest envelope extent across the axis | side, far | 30 % | 22.5 % |
| direction | angle between the axis and the line through the centroids of the core's upstream and downstream halves, ghost minus real (F1b as built; the rev 2 wording was the origin-to-core-centroid line) | side, far | 10 deg | 7.5 deg |
| cross-section | core area ratio ghost / real, and the core centroid's offset from the nozzle point over the nozzle box diameter | bottom (the axis view: the axis projects to a point, so length, width and direction are not defined there) | area outside [0.6, 1.6]; offset over 0.1 | area outside [0.7, 1.4] |
| colour | chromaticity distance of the core's mean colour; L1 distance of the hue histograms over the envelope; both over unsaturated pixels only (no channel at 255, E0 U4) | all | 0.06; 0.5 | half of each |
| brightness | mean luminance ratio ghost / real over the core's unsaturated pixels, beside each side's saturated share | all | - | outside [0.5, 2.0] |
| smoke | `smoke` layer core px on each side (`smoke-missing` / `smoke-extra` at `SmokeMinPx` = 256); an additive trail is judged in the flame layer | all | either | - |
| core IoU | of the two cores | all | - | under 0.35 (sorting) |

Warn lines (owner ruling 2026-11-28). The Warn column's geometric lines sat at half their fail
lines, colour at a quarter and core IoU at 0.5, which held about 22 of PP-7's 128 cases yellow on
differences the owner judged minor. They now sit at three quarters (origin, lateral, length, width,
direction), [0.7, 1.4] for area, half for colour (bursts too) and 0.35 for IoU. The fail lines,
the bands and the gate do not move. Re-judged offline, clean runs `2026-11-27_2025` / `_2042` go
from 23 / 22 warn to 10 / 10, every remaining one a split-half-capped fail or a value at 0.5 to
0.99 of its fail line, and mutation run `2026-11-27_2100` keeps its 12 reds.

Weak cores (F6, 2026-11-23). Where neither side's core reaches `PresenceMinPx` (64), on either
layer, only presence is judged: origin, length and width read the envelope, and the envelope of a
layer with no core is stray particles. Found by PP-8's first reading flight (`2026-11-23_1112`):
`ctl-fx-real-vs-real` compared the ReStock Flea's smoke with itself, cores 0 and 0, envelopes 1570
and 3680 px, and failed origin (-29 px) and length (1.37). One weak core is not enough: there every
measure stays judged and presence keeps its rule above. Nor do the split halves of such an entry
tag `fx-unsettled` (its stray particles would cap a fail elsewhere at `warn`). A weak core never
passes silently: the
Python flag `fx-weak-core:<route>:<view>:<layer>:real=<n>,ghost=<n>` raises the case to at least
`warn` on every entry where both cores are weak and anything is drawn (an envelope pixel on either
side), and on every entry where exactly one is weak and presence does not decide (the weak core is
1 to 63 px, or a smoke core is under `SmokeMinPx`). `PartParityFxMetrics.BothCoresWeak` is the C#
half (the control judges read `FailingMeasures`, so they follow the same rule), mirrored by
`fx_both_cores_weak`. Re-judged offline: PP-7 (`2026-11-23_1027`) carries no such entry and moved no
verdict; PP-9 (`2026-11-23_1050`) carries it on 18 of 165 cases and moved three from `warn` to `fail`
(`liquidengine--size1--burn-low`, `liquidengine.v2--trussmount--burn-low`,
`radialliquidengine1-2--shrouded--burn-full`: only weak smoke halves had capped them).

FX instrument fixes (2026-11-23, todo PARTPARITY-FX-INSTRUMENT-2026-11-23), decided offline on the
archived F6 sweeps; no fail line and no threshold moved.

- The unsettled cap. The whole-case cap hid 17 fails on PP-7, 67 on PP-9 and 17 judged (53 would-be)
  on PP-8, and not one of those 154 cases had its only fail in an entry that did not settle: 121
  failed on the body routes or a missing / extra asset, where no sample is read (PP-9: 54 of 67, the
  ReStock nozzle glow), the other 33 on entries that had settled. So the cap is per entry. In a case
  with an unsettled entry a fail stands only if its own entry settled, both sample halves fail on the
  same side of the same line (`FxFinding.side`), and neither side fails that measure against itself,
  even against odd samples (`fx_self_failing`); otherwise it counts as `warn` and its finding says
  `capped`. The smoke of a route is one world-space trail, so smoke unsettled in one view is
  unsettled in all (PP-9's three boosters whose only fail is the orbit smoke noise stay capped). Body
  routes, structure and settled cases are judged exactly as before. `REASON_FX_UNSETTLED` is written
  when only capped fails keep a case from `fail`.
- Its noise. One thing captured twice (the event ghost against the start ghost at full thrust; the
  real side, and the ghost, of a reading flight against the full one; PP-8's real side against
  PP-9's on the parts without Waterfall) must not fail. Cases failing: plumes, 237 pairs: 12 with no
  cap, 4 under the old cap, 5 under this one; rcs and cross-install, 71 pairs: 24, 8, 11. What is
  left is the cross-section offset of small RCS puffs and `liquidEngineLV-T91`'s orbit smoke, at
  fail lines that the old cap let settled cases fail on too.
- More samples were rejected. A case's 64 sample frames take 5.0 s (PP-7) and 5.3 s (PP-8, PP-9), so
  32 samples add 442, 694 and 691 s (44 to 52 % of the lane), and two independent captures of the
  same ghost still disagree past 10 % at 16 against 16 samples on 2.6, 5.3 and 3.7 % of the entries
  (8 against 8: 2.8, 7.8 and 6.2 %): 4, 16 and 9 cases. Length and width are envelope extents, an
  extreme of sparse particles, which samples settle slowly.
- Re-judged: PP-7 (`2026-11-23_1027`) 34 pass / 33 warn / 60 fail / 1 error to 34 / 16 / 77 / 1, PP-9
  (`_1050`) 28 / 71 / 64 / 2 to 28 / 7 / 128 / 2, PP-8 (`_1232`) 27 / 21 / 20 / 2 to 27 / 7 / 34 / 2,
  its 95 references from would-be 42 fail / 53 warn to 95 fail. Every move is `warn` to `fail`; no
  control outcome moved on any archived run.
- The real-vs-real controls take 32 samples, 16 a side (`SampleRounds`, 5 s more per sweep). They
  compared 8 against 8 at lines set for sides of 16, and the air one is a coin toss there: the Flea's
  `fx-far` flame width against itself read 1.264 (`2026-11-23_1014`, ok) and 1.345 (`_1201`, bad,
  INVALID(parity-controls)), line 1.30, both entries unsettled. Not flown.
- A skipped entry (weak cores, above) reads `skipped`, not `pass`. It ranks as `pass`; the
  `fx-weak-core` flag still raises the case. An entry nothing is drawn in on either side (core and
  envelope 0) reads `empty` since 2026-11-24 and ranks as `pass` too; what the gate makes of it:
  Appendix F.
- `fx.layers`, the inventories and `fxDiffers` are read when the case is captured, after the
  warm-up (`DescribeLayers`): in the frame the ghosts are primed their KSPParticleEmitters have no
  material and no power's size or speed yet. Report-only. `fxMissingOnGhost` / `fxExtraOnGhost`,
  which are judged, keep their read beside the prime (`ReadStructure`).
- The plateau cap follows the longest particle lifetime (`PlateauCapFor`: 1 s past it, 8 s at least,
  20 s at most). Rule (a) of E.2 waits for that lifetime, which a flat 8 s could not meet: 17.5 s on
  stock's Clydesdale, Pollux and Thoroughbred, 15 s on the Twin-Boar family and the Mammoth, 10 s on
  ReStock's Pollux and Thoroughbred; 7.5 s left one window. Cost, from the logged waits: 45 s on
  PP-7 (6 of 23 waves), 4 s on PP-9 (3 of 33), 6 s on PP-8 (7 of 33). The wave bound
  (`WaveWorstCaseSeconds`) counts the 20 s. The other `fx-not-plateaued` cases (13 to 50 particles,
  lifetimes of 5 s or less) never hold 10 % for a second: no cap fixes those, and their tag stays.
- The plate is the light's own footprint (`PlateSizeM`): the smaller of the cone's radius and the
  range sphere's, not the cone's alone. `stripLight1` (170 degrees, range 15 m stock, 10 m ReStock)
  goes from an 89 m plate to 38 m and 25 m, so its lit share goes from 1.1 and 0.5 % to 6.0 and
  6.8 %, over the 2 % floor; ReStock's `domeLight1` from 26.3 to 24.8 m; every other lamp's plate on
  the three installs is unchanged.

For an rcs case, length, width and brightness are reported only (R4, E.2). Particle statistics
(count, speed, direction, length and width percentiles; the two-sided form of the existing
ghost-only `[FxEmissionProbe] measured:` line) are written and shown, report-only in P8: they are
not recomputable from the files, and become judged only after a reading run shows them as tight
as the picture measures.

Split halves in every case (2026-11-24, branch `pp7-arm`, Appendix F). The rule above (a fail
stands only if both sample halves fail on the same side of the same line and neither side fails
it against itself) was applied only in a case that had an unsettled entry; a settled case's fail
stood unexamined. It now holds in every case, and three details of it changed:

- Self-noise is matched by compare value, not by measure. A puff whose centre jitters against
  itself (offset) says nothing about its area, nor a hue that does about the chromaticity. By
  measure, an rcs ghost with 6 % of the real area passed.
- A MISSING effect is not held by an unsettled entry: both halves show it on the real side and
  neither on the ghost, whatever the length and width do. `Size1p5.Tank.05` draws smoke alone, and
  its real far width (79 / 88 px between the halves) capped the loss of all of it. An extra
  effect stays held (the orbit smoke noise); the gate asks the baseline about it (Appendix F).
- An entry nothing is drawn in on either side reads `empty`, not `pass`.

Why in every case: the only settled fails of PP-7 that came and went between two runs of one ghost
are ones their own halves deny, all three hue L1 of a near-red flame on the bottom view. The 12
hue bins have an edge at 0 degrees and a red flame straddles it, so a small shift moves much of
its light between bins 11 and 0: the bare RK-7 at full 0.59 (halves 0.24 / 0.43) and 0.21 in the
next run, at 30 % 0.33 and then 0.54 (0.56 / 0.30), the separation motor 0.38 and then 0.66
(0.64 / 0.33, and the real side failed its own halves). Merging neighbouring bins instead was
tried and rejected: it also lost five real hue defects of `2026-11-23_1027` (0.53 to 0.56), four of
which both halves repeat. Re-judged on every archived FX sweep, eight verdicts move and no control
outcome does. Six go `fail` to `warn`: four such flips (PP-7 `2026-11-23_1732` and
`2026-11-24_0735`, PP-9 `2026-11-23_1749`'s memLander puff at 10.55 of 10 degrees) and two near-line
readings of ghosts that did have defects (PP-7 `_1027` `radialLiquidEngine1-2` bottom hue 0.553,
PP-9 `_1050`'s tower 10.31 degrees); the other 60 of 61 failing PP-7 cases of `_1027` still fail.
Two go `warn` to `fail` (PP-9's Spark at 30 %, `_1749` and `2026-11-24_0735`).

Start-route reload (2026-11-24, branch `parity-noise`, todo PARTPARITY-START-ROUTE-RAMP-NOT-RELOADED;
flown 2026-11-26 on throwaway lanes, start-route `color-blob-px` 0 on ReStock, stock unchanged). The start-route ghost is built from a snapshot of the burning part, so it shows what
stock shows after a load; a ReStock bell on the stand is mid-ramp. 46 PP-9 and 8 PP-8 plume cases of
`2026-11-24_0735` failed on the start route's `color-blob-px`, the event route right. The real side of
the start route is now the part as a load leaves it.

- What a load changes, from the decompile (KSP 1.12.5): `ModuleColorChanger.animState` and
  `FXModuleThrottleEffects.state` are the persisted fields; `currentRateState`, the ramp, is a
  protected field that `Start()` sets to `animState ? 1 : 0`, and nothing else of the two modules is
  lost (`PartParityStartReloadTests` reads the KSPField attributes of the game's own types). What
  shows each frame is written by the modules' own `Update` (`SetScalar` from the setter, then the
  ramp; KSPCommunityFixes' replacement writes only while the ramp moves).
- So (`PartParityRampHold`, `PartParityFxDriver.StartReload.cs`): after a case's body views, on an
  engine part case with a start ghost, each colour changer whose ramp a load would move
  (`useRate`, more than 0.001 from its end) gets `currentRateState` set to that end and shown once (KSPCF's `Start` postfix), the game runs its
  own frame (so the module order, a KSPCF install and a bare one all show what they show), and each
  view's start pair, real and start ghost, is photographed again. The ramp is put back where it would
  stand by then (in a `finally`), and one whole frame runs before the light and FX reads. No ramp to
  move: the case is captured as before.
- Only a switch the ghost's own snapshot already held is loaded (2026-12-28, PP-81): the snapshot is
  from the ignition, and Knes' slow setter turns `animState` on 14 s later. A load at the snapshot
  would have begun cold and run on as the live part did, so such a ramp is left alone.
- The files: a FIFTH body atlas row `real-start`, the flag `start-route-reloaded:<ramps>`, and the
  views' `start` blocks measured from that row; event route, stowed reference and FX atlas unchanged.
  Flag and row go together or the sweep is INVALID(parity-instrument) (`start_reload_problem`, every
  case), and the recompute reads row 2 against row 5. About 0.2 s a case. An unload and reload of the
  vessel was the alternative: it destroys the parts the ghosts are parented to and needs the engine
  to spool again (4 to 6 s a case, about 4 min on PP-9) and shows no more.
- What it measures. A player who keeps flying sees the bell mid-ramp; a load (F9, a scene change, a
  switch) jumps it to the hot end at once, which is stock's own jump. The start route judges the ghost
  against that. A recording that starts at a split loads nothing and takes its ramp from the recorded
  events (GHOST-NOZZLE-GLOW-SPLIT-RAMP), which this rig does not fly.

What the judge leaves to the picture's own noise (2026-11-30, Python only, over the recorded
measures, so an archived sweep re-judges without a flight; no measure and no baseline band changes;
todo PARTPARITY-JUDGE-NOISE). Each rule names the noise it explains and keeps the difference of the
same kind that is real:

- Hue (`fx_noise_skipped_keys`, `fx_hue_l1_smoothed`). Not judged where both mean core colours are
  under 0.15 saturation ((max - min) / max: a grey or dim flame's hue histogram is 8-bit noise; the
  PP-9 OMS at 30 % reads (26, 26, 25)); one coloured side keeps it judged. Before the L1 each
  histogram is spread over its two neighbour bins (1/4, 1/2, 1/4, circular), so a hue on a bin edge
  does not jump: a whole bin of shift (30 deg) still reads 1.0, twice the fail line, and the hue
  control still reads about 2. Chroma is unchanged.
- Direction. Not judged where the REAL plume is shorter than 40 px of a 512 px tile (the same
  fraction of any tile) or shorter than it is wide: one line through a short, wide puff turns with its
  brightest pixels (PP-9 LV-T91 smoke, 35 px by 119 px, read 9 to 31 deg on both routes). A ghost
  turned so far that ITS plume is short and wide is still judged.
- A fan of puffs (`FX_MULTI_PUFF_SKIPPED_KEYS`). On an rcs block firing more than one nozzle
  (`fx.rcs.fired`), direction, lateral and the cross-section offset are not judged: one line and one
  centroid fitted to 2 to 4 puffs turn 20 to 60 deg with their brightness. Presence, origin, area,
  colour and the structure still are.
- The cross-section offset line grows with the plume (`fx_cross_section_offset_line`): 0.10 plus
  0.02 per nozzle diameter of the route's longest real side-view length (an end-on centroid moving
  with a tilt of about 2.3 deg over half the plume). PP-9 Shrimp read 0.146 at 2.4 diameters (line
  0.148); the shift control reads 0.93 at 2.9 (line 0.158).
- Sparse emitter phase (`fx_sparse_emitter_route`, `fx_hold_sparse_emitter_phase`, flag
  `sparse-emitter-phase`; 2026-11-30, todo GHOST-RAPIER-AIR-LOW-PARTICLE-PHASE, owner: "we should
  also not really fail if the differences are so small"). An emitter under one particle a frame
  emits on a frame cycle, and which frame each nozzle's newest particle belongs to is chance on both
  sides: the flame starts up to one frame of particle travel further out and the colour mix follows
  the particles' age. The rule reads the capture's own measure, `fx.emission` (per side: the lit
  stock emitters and the least and most particles a frame any of them could emit at a sample
  frame, `maxEmission * dt`; stock rolls its rate below `maxEmission`). On a plume route where the
  real side and the route's ghost hold the same number of lit emitters, every one under one
  particle a frame (`maxPerFrame` above zero and under 1.0) and the two sides within 10 %, a flame
  entry whose standing fails are all origin or colour, each no further out than 1.25 fail lines,
  reads warn, and the case carries the flag. The 1.25 is a margin over the one failing reading
  seen (origin 1.07 and hue 1.05 fail lines, PP-5 `2026-11-30_1354`), not derived from particle
  travel. The live particle count is never the key: it is rate times lifetime, and a dense flame
  of short-lived particles holds few (the Swivel at full thrust about 43). Any other failing
  measure in the entry, a larger offset, a ghost that emits a different amount, a sidecar written
  before `fx.emission` existed and a flame whose emitters emit every frame keep every fail.
- Few particle start (`fx_hold_few_particle_start`, flag `few-particle-start`; 2026-12-29, todo
  PARTPARITY-FLAME-START-OF-SIX-PARTICLES). A flame of about six live particles starts at whichever
  is newest. PP-7 `2026-12-29_1451` failed RV-1 at 30 % on `start:fx-side-a:flame:origin=-16.00px`,
  1.36 fail lines: the real flame's two sample halves lie 3 px apart in that view and 16 px in the
  other side view of the same flame, and over 15 flights the real start itself moved by 23 px. Its
  emitters are KSP's old kind, which `fx.emission` does not count, so the sparse emitter rule never
  saw them. An origin fail that is a flame entry's only fail reads warn when it is within both the
  real side's largest half-to-half start difference in a side view of the route (plus 1 px, scaled
  by the view) and the mean gap between two live particles (the real length over the fuller side's
  count). Over 3,645 archived effects cases it changes this one reading.
- Orbit smoke (`fx_orbit_smoke_unjudged`, owner decision 2026-12-11). In an orbit case (context
  not `air`) where both sides draw smoke (any envelope or core pixel) in some smoke view of a
  route, that route's smoke entries are measured and reported but not judged: each keeps its
  would-be verdict and findings, marked `unjudged` (the viewer draws it dashed, like a reference
  entry), and neither its route, its case nor the gate's fail reasons read it; no flag and no new
  unmeasured token is added, so a baseline's `fxUnmeasured` set still matches. In vacuum the
  world-space trail's puffs land in whichever view the samples catch, on either side (todos
  PARTPARITY-ORBIT-SMOKE-PUFF-NOISE, PARTPARITY-ORBIT-SRB-SMOKE-NOISE); the sidecar has no
  simulation-space key, so "both sides draw smoke in orbit" stands for "both sides draw
  world-space smoke". A side with smoke in no view of the route keeps the route judged, so it
  still reads `smoke-missing` or `smoke-extra` and fails (the smoke-dropped control, a ghost that
  drops its trail, a real trail the ghost adds). The air cases judge smoke as before. A side whose
  halves' cores differ by more than 4x, or whose whole-set core is under half a half's
  (`fx_split_half_core_unsettled`, the puffs of each half lie in different places), is unsettled,
  as a length jump is (PP-8 Shrimp: 5521 and 566 px).
- Extents (`fx_hold_noise_findings`). A warn on origin, length or width that a side gives against
  itself (even samples against odd) is dropped: one stray particle moves the envelope's extremes
  (todo PARTPARITY-SPARK-FLAME-ORIGIN). The split-half rule already held such fails.
- `fx-weak-core` stands down where the two weak cores agree within max(4 px, 20 %) and their
  envelopes within 2x, and for orbit smoke with no core on either side.
- `fx-no-real-effect` stands down where the engine ignited, both plateaus settled and neither side
  drew anything (jets at 30 % in the air).

Drawn systems pair first (2026-11-24, `PartParityFxStructure.Diff`, C#, not flown). The inventory
diff paired a real system with the first unpaired ghost one of its key. A part with variants keeps
the hidden variants' systems (ReStock `RCSBlock.v2`: 36 on the real side, 8 of them drawn, 8 on the
ghost), so ten hidden ones used the ghost's up and the 8 drawn ones read `missing-fx`, a fail, on
`RCSBlock.v2`, `RCSblock.01.small` and the two ReStock+ multi blocks of PP-9. Drawn real systems now
pair first, each with a drawn ghost system before a hidden one; a drawn system the ghost really
lacks still reads missing, and one it draws too many extra.

The owner's mark (2026-11-24). A finding the owner wants kept in sight until its todo is settled
(`OWNER_FLAGGED_REASONS`, a reason and its OPEN todo; empty since the ghost smoke fix: the
`smoke-extra` it held was GHOST-SMOKE-RIDES-ACTIVE-VESSEL, its rest is PARTPARITY-ORBIT-SMOKE-PUFF-NOISE) puts
`owner-flagged:<reason>` on its case, capped or not, judged cases only; it moves no verdict, no cap and
no rule, and `test_the_todo_that_owns_the_flag_is_open` reds once that todo is closed.

How the instrument proves itself:

- Noise floor. `ctl-fx-real-vs-real` compares the real plume with ITSELF in alternate samples
  (even samples one side, odd the other) and must pass every FX measure; the starting thresholds
  are re-pinned from it and the controls after the first reading run, with no flight.
- Broken plumes, against an INTACT GHOST. Each broken-plume control builds two event-route ghosts
  of one case, breaks one after the visible prime, and compares the intact ghost with the broken
  one, so a control's outcome never depends on whether that part's ghost matches its real part
  (E.5).
- Convergence per case. Every measure is also computed on each half of the samples (from tiles
  of the same 8-bit rule, numbers only, block shape checked by Python). When the halves disagree
  on presence, or by more than `FxSplitHalfPct` (10 %) on length or width, the case is tagged
  `fx-unsettled` and the ENTRY (route, view, layer) is capped at `warn`: a measure that did not
  converge never fails ("FX instrument fixes" below; until then the whole case was capped).
- Python recompute (6): the sample of FX cases is recomputed from the FX atlas to exact equality
  of every count, extent, origin, offset and histogram bin count (centroids, ratios and
  distances within 1e-9, as P1's centroids).
- Structure, deterministic. Each side's FX inventory formatted by the existing pure
  `GhostFxFingerprint.FormatEntry` (canonical asset name, parent, local placement, emission
  direction, size and speed multipliers): the real side from its live particle systems, every
  ghost from its own `state.engineInfos` / `state.rcsInfos` directly (F2 adds the pure
  `GhostFxFingerprint.BuildEntries(info)` the builder's `LogInfo` then calls; the
  `[FxFingerprint]` log line is `VerboseRateLimited` on `fp-<kind>-<part>-<midx>` for 5 s, so the
  second and third ghost of a case, and the `burn-low` case of the same part, would be swallowed).
  Paired by canonical name and parent: `fxMissingOnGhost` / `fxExtraOnGhost` / `fxDiffers`. A
  missing asset is named even when the picture hides it.

A case's verdict is the worst of its body routes judged by the P6 judge (D.6: the throttle glow,
the stowed reference and every P6 flag apply), its FX measures per route, and a rendered FX
asset missing or extra on the ghost (the structural raise of 6). Each reason names its route,
view and layer (`event:fx-far:smoke:smoke-missing`).

F1b as built (2026-11-23). The pure measures live in `PartParityFxMetrics.cs`
(`Source/Parsek/TestCommands/`); they hold no constant of their own (every one is
`PartParityFxRules`'). The only contract change is one key, `nozzleDiameterPx`, added to the
existing `axis` table (`PartParityJson.FxAxisKeys`, mirrored by `partparity.FX_AXIS_KEYS`):
the cross-section offset needs the nozzle box diameter in the view's pixels and nothing else in
the sidecar carried it. Definitions, which a Python recompute transcribes:

- Accumulation (E.3). `PartParityFxAccumulator` per side, view and layer: a sample is RGBA8,
  rows top-down, the tile's size (a flame sample the render over black, a smoke sample the
  straight-alpha matte of its two renders); `SampleCovered` decides each pixel; covered samples'
  channels are summed as integers; `ToTile` writes `TileChannel` RGB and `TileAlpha(k, N)`,
  (0, 0, 0, 0) where k = 0. More than `MaxSamples` refuses. `PartParityFxSampleSet` keeps the
  whole set and the 0-based even (0, 2, ...) and odd samples, so 16 samples split 8 / 8.
- Coordinates. x is the column, y the row, a pixel's centre (x + 0.5, y + 0.5). With
  u = dirPx / |dirPx| and o = originPx: `t = (cx - ox) * ux + (cy - oy) * uy` (along the axis
  from the nozzle), `s = (cy - oy) * ux - (cx - ox) * uy` (across it). The axis view
  (`fx-bottom`), a null origin or a zero direction has no axis.
- One side (`MeasureTile`, every key of `FxSideMeasureKeys`), k = `CoveredSamples(alpha, N)`:
  `corePx` (`IsCore`), `envelopePx` (k at least 1), `saturatedPx` (core pixels whose TILE colour
  has a channel at 255: the mean of the covered samples, the only colour the file holds);
  `originPx` = min t, `lengthPx` = max t - min t, `widthPx` = max s - min s, all over the
  envelope (null with no axis or no envelope); `coreCentroid` = `((Sx + 0.5 n) / n, (Sy + 0.5 n) / n)`
  over the core's integer index sums; `meanColor`, `luminance` (`Luminance` of the integer channel
  sums, divided by the count) and `chromaticity` (`[R, G] / (R + G + B)` of the sums) over the
  core's unsaturated pixels; `hueHistogram`: 12 bins over the envelope's unsaturated, non-grey
  pixels, each bin `Luminance(sum r, sum g, sum b)` of its pixels. The hue bin is integer
  arithmetic (`HueBin`): with d = max - min, `hn = g - b` (plus 6d when negative) when r is the
  max, `b - r + 2d` when g is, else `r - g + 4d`; bin = `12 hn / (6d)` (floor), a grey pixel has
  none.
- Compare (`Compare`, every key of `FxCompareKeys`, ghost minus real; null where undefined): on
  a side view `originDeltaPx`, `lateralOffsetPx` (s of the ghost core centroid minus s of the
  real one), `lengthRatio`, `widthRatio` (null when the real extent is 0), and `directionDeg`:
  each core is split at its centroid's t (upstream t < tc, downstream the rest), each half's
  centroid is taken from its integer index sums, the side's direction is
  `atan2(s_down - s_up, t_down - t_up)`, and `directionDeg` is ghost minus real wrapped into
  (-180, 180] (null when a half is empty). That replaces the E.4 table's
  "origin-to-core-centroid line": a line drawn from a point on the axis moves with a lateral
  shift (a shifted plume would also fail direction), a line from the plume's first pixels
  starts at a corner when the plume turns, and the core's principal axis (tried first, rejected
  in review) is ill-conditioned for a near-round core (a perfect 11 x 10 px puff read up to
  90 deg between its own sample halves). The half-centroid line is unchanged by a translation or
  a length change, moved by a turn, and stays well conditioned (worst 6.5 deg, under the 10 deg
  fail line, for a 9 x 8 px core against itself over 40 seeds; `ARoundCore_AgainstItself_*`),
  so a compact core can still warn on direction from noise alone, which the reading runs
  re-pin. On the axis view: `crossSectionAreaRatio` (ghost core / real core) and
  `crossSectionOffset` (the distance between the two core centroids, which is the difference of
  their offsets from the nozzle point, over `axis.nozzleDiameterPx`). On every view:
  `chromaDistance` (Euclidean, chromaticity), `hueL1` (the histograms each normalized to sum 1,
  0 to 2; null when either sums to 0), `brightnessRatio` (luminance) and `coreIou` (1 when both
  cores are empty).
- Fail lines (`FailingMeasures`), for the C# FX control judges only (case verdicts stay
  Python's, F4): the flame layer judges `presence` and the smoke layer `smoke`
  (`PresenceReason`: one side's core at `PresenceMinPx` / `SmokeMinPx` or more and the other's
  0, giving `fx-missing` / `fx-extra` / `smoke-missing` / `smoke-extra`); both layers judge
  origin, lateral offset, length, width, direction, cross-section and colour at the E.4 fail
  defaults; brightness and core IoU are warn-only and never listed; an rcs case drops
  `RcsReportOnlyMeasures`; a null measure never fails.
- Split halves. `PartParityFxViewResult.Measure` measures the whole set, and each half (the real
  half against the ghost half), from tiles of the same 8-bit rule; the halves are written as
  numbers only (`splitHalf.even` / `odd`, `FxHalfKeys`). `SplitHalfDisagreement`: the halves of
  one side disagree on presence (the presence rule above between the halves) or their lengths or
  widths differ by more than `SplitHalfPct` of the larger.
- Particles (`ReduceParticles`, report-only): `count` = mean particles per sample, every
  particle; over the particles within the near distance of the nozzle (all samples): mean speed,
  mean velocity angle from the axis (moving particles), mean size, and the nearest-rank
  `FramingPercentile` of the along-axis position and the across-axis distance. F3's framing can
  call it with `FramingNearParticleM`.
- RCS (R4): `FormatRcsReportedOnly` writes the reported-only length, width and brightness ratios
  beside `rcsPowerRatio`; `AtlasRowFor(side, layer)` names a side's FX atlas row.
- Exact recompute. Counts and bin sums are integers; t and s (so origin, length and width) are
  whole or half pixels only along an axis-aligned `dirPx` and otherwise floats; every value is
  computed from the written tile alone, in one order of operations, so a Python transcription
  reproduces it (exactly where integral, within 1e-9 otherwise). The committed fixture
  `Source/Parsek.Tests/Fixtures/PartParity/fx/` (`fxfixtureplume--default--burn-full--aae6c591`:
  `.fx.png`, 6 rows x 4 views of 64 px, 16 samples, and its `.part.json`, whose `fx.views[]`
  hold 16 entries) is rebuilt by `PARSEK_WRITE_PART_PARITY_FX_FIXTURE=1 dotnet test --filter
  WriteFxFixture` and pinned by pixels and by numbers (`Fixture_CommittedFilesMatchTheBuilder`;
  the PNG's deflate bytes are not the contract); its event ghost is short, its start ghost
  hue-rotated, shifted and smoke-less, its real core clips. A stdlib transcription of the
  definitions above reproduced all 528 side and compare values of the fixture bit for bit
  (2026-11-23); F4's recompute cells are that transcription.

### E.5 Case identity, controls, sidecar, gates

- Ids: the D.2 rule, `<part>--<skin>--<state>[--<context>]--<hash>`, base skin only (ruling R2
  carried over; a B9 `plumeSwitch` subtype only switches Waterfall templates, which the ghost does
  not apply). `liquidengine2.v2--default--burn-full--<hash>`,
  `turbojet--default--burn-low-m1--air--<hash>` (the D.1 same-word tiebreak),
  `spotlight1--default--lit--plate--<hash>`. Stowed, P6 state and P6 context ids cannot move.
- Args: `fx=none|all|<csv of plume, rcs, heat, plate, plume-main, plume-air>` (refused `fx-arg-invalid`;
  `all` is the first four, `plume-main` is E.2's main-throttle cases of every engine; `plume-air`,
  2026-12-28, stands alone with `contexts=air` and holds every rocket engine's two orbit burns in the
  air, for plumes that read the density: RealPlume, B9), mirrored in
  hlib's `validate_part_parity_sweep_step`. With `fx=none` (the default) every run plans exactly
  what it plans today. A run with `fx=` plans ONLY the FX keys of its families (no stowed, no P6
  state case), filtered by `contexts=` (`air` plans the air-breathing plume cases, `none` the
  orbit ones), then filter / source / shard / limit.
- Every site that asks "is this a state run" learns `fx=`: `TestCommandPartParitySweep.IsStateRun`
  (read by `ControlSetFor`, `PlanCases` and `PartParitySweepRunner`'s key enumeration) gains
  `IsFxRun`; `StateSettings` writes `settings.fx` (`FormatFx`); Python's `control_set` reads it
  (a manifest without the key reads `none`), the writer cross-check (an FX case planned while the
  settings recompute a non-FX control set is INVALID(parity-instrument)) and the viewer's
  `control_set_kind` (`fx-orbit` / `fx-air`). F1 changes the C# and Python sides together.
- Controls (`ControlSetFor(args)`, mirrored by `partparity.control_set`). Every subject is picked
  by a pure, logged rule (`PartParityFxRules.ChooseControlSubject`): the first part of a
  preference list present on the install whose prefab carries no `ModuleWaterfallFX` and, for a
  plate control, whose prefab `Light` has the wanted type; a control with no eligible subject is
  recorded `bad` (INVALID(parity-controls)). Orbit FX run:

  | Control | Subject (preference) | Required |
  | --- | --- | --- |
  | `ctl-empty` | inside a burning wave, both sides hidden | zero coverage on every layer |
  | `ctl-ghost-absent` | ghost not built | ghost layers zero |
  | `ctl-fx-real-vs-real` | `liquidEngine2.v2`, `liquidEngine`, `sepMotor1`, `solidBooster.sm.v2` (stock-minimal and modded-restock: the LV-T45; modded-compat: the separation motor, "F6 as built" in E.8) | passes every FX measure (the noise floor) |
  | `ctl-fx-plume-off` | the same | real vs an event-route ghost built without the polled events: fails presence, while the real core is present and `EngineIgnited` was recorded |
  | `ctl-fx-plume-short` | the same | intact ghost vs a ghost whose FX roots are scaled to 0.4 with Hierarchy particle scaling AFTER the visible prime ("F3 as built" in E.2 says why not the particle fields): fails length, passes presence and colour |
  | `ctl-fx-plume-hue` | the same | intact ghost vs a ghost whose rendered `flame` pixels have their channels rotated (r, g, b) -> (b, r, g) in the readback, before accumulation. That leaves max-channel coverage exactly unchanged, so it fails colour and passes presence and length exactly. A material edit cannot do this (E0 U10): every stock flame tint is grey (0.537, 0.779, 1.0 or 0.5 in all channels), so rotating its channels changes nothing, and a (0, max, 0) tint changes coverage (by 46 % on the ion engine, whose colour comes from its particles) |
  | `ctl-fx-plume-shift` | the same | intact ghost vs a ghost whose FX roots are moved across and along the axis by the larger of 10 % of the body and 12 % of the near box: fails origin and lateral offset, passes length and colour |
  | `ctl-fx-smoke-dropped` | `solidBooster.sm.v2` | intact ghost vs a ghost with its smoke renderers hidden: fails smoke, passes the flame |
  | `ctl-heat-events-dropped` | `standardNoseCone`, `pointyNoseConeA`, `noseConeAdapter`, `avionicsNoseCone` (the first whose model carries the heat clip) | P6's state control at `heat-hot` without the polled event, with a COLOUR requirement instead of shape |
  | `ctl-plate-light-off` | a spot light: `spotLight1`, `spotLight2`, ... | the ghost's `Light`s disabled: fails on the plate, and the real side passes the plate floor. |
  | `ctl-plate-light-off-point` | a part whose prefab `Light` is a point light | the same for a point light; recorded `n/a`, never `bad`, when no part on the install has one: the seven light parts E0 U9 checked on both installs (`spotLight1`, `spotLight3`, `domeLight1`, `navLight1`, `stripLight1`, `groundLight1`, `groundLight2`) are all spot lights |

  Air FX run: `ctl-empty`, `ctl-ghost-absent`, `ctl-fx-real-vs-real-air` and
  `ctl-fx-plume-off-air`, subject `solidBooster.sm.v2` held in the air (every jet carries
  Waterfall on modded-compat, and the air controls only need to prove the instrument there), then
  `liquidEngine2.v2` and `liquidEngine` where the booster carries Waterfall itself (modded-avalanche).
  An orbit FX run has no smoke control there: `ctl-fx-smoke-dropped` finds no booster and reads bad.
- Sidecar (`parsek-part-parity-case/1`, additive, every key always written, null when not
  measured, key tables in `PartParityJson`, mirrored): an `fx` block with `family`, `module`,
  `moduleIndex`, `engineMode`, `throttle`, `drive` (`ignited`, `finalThrust`, `currentThrottle`,
  `recordedPower`, `cheat`), `warmupS` (`real`, `ghost`, `ghostStart`), `plateau` per side, `hold`
  (`maxDriftM`, `steps`), `rcs` (`input`, `fired`, `nozzles`, `ghostHidden`, `powerRatio`),
  `samples`, `framing` (`near`, `far`, `clamped`), `layers` (renderer keys per layer per side),
  `cullingMask`, per FX view and route the `flame` / `smoke` measure blocks with `axis` and
  `splitHalf`, `particles` per side, `structure` (the FX inventory diff and `lightsDiffer`),
  `inventory` (each side's `FormatEntry` lines), `plate` (`litPct`, the light's type, range, spot
  angle, `cullingMask`), `reference` (`waterfall` or null). `fxAtlas` (`file`, `rows`, `cols`,
  `tile`) and `strip` (`file`, `frames`). `stateProof` (D.2) holds the press, done signal, events
  and ghost reach, with `family` in {`plume`, `rcs`, `heat`, `light`}.
- Files per FX case: the body atlas (P6's four state rows), `<caseId>.fx.png` (rows from ONE pure
  literal, `PartParityJson.FxAtlasRows`: `real-flame`, `ghost-flame`, `ghost-start-flame`,
  `real-smoke`, `ghost-smoke`, `ghost-start-smoke`, plus `ghost-all-flame` / `ghost-all-smoke` for
  an rcs case; columns the four FX views), `<caseId>.strip.png` (rows real, ghost event; K
  columns). The harvest moves the label directory whole (5.1); only sidecars and the manifest go
  to the archive.
- Setup statuses: P6's `action-failed` and `state-timeout`, and the new `plate-not-lit` and
  `rcs-input-mismatch` (both `error`s, joining `SetupStatuses` / `partparity.SETUP_STATUSES` in
  F1); `fx-not-plateaued` is a
  tag (judged), `fx-unsettled` a cap.
- Gates: the press gate (D.6) counts the four families, so an engine that never ignites, an RCS
  that never fires, a heat write that never reaches its level or a lamp that never lights reads
  INVALID(parity-state-press) when more than half a family fails. No new INVALID class.
- F1 as built (2026-11-23). The contract lives in `PartParityFxRules.cs` (families and
  predicates, words, the `plate` context, exclusions, the RCS input rule, the control subjects,
  the renderer layer rule, the timeouts and the wave bound, every E.4 constant and threshold
  default, the 8-bit tile helpers, the FX control judges), the FX control ids and sets, setup
  statuses, `fx=` parse and `settings.fx` in `TestCommandPartParitySweep.cs`, and the FX key
  tables and `FxAtlasRows` in `PartParityJson.cs`; every literal is mirrored in
  `harness/lib/partparity.py` and hlib's arg table, pinned by `PartParitySourceSyncTests`'
  `test_the_fx_*` cells and `PartParitySweepSourceSyncTests.test_the_fx_arg_mirrors_the_c_sharp`.
  Decisions it took:
  - `fx=` names no `states=` and at most `contexts=air` beside it, else `fx-arg-invalid`
    (`FxCombinationValid`: a P6 state word or an orbit context would be silently ignored).
  - Until F3, a well-formed FX run was REJECTED `fx-runs-not-built` (`FxRunsBuilt`, hlib
    `PARTPARITY_FX_RUNS_BUILT`), the S1 pattern; F3 built the orbit run and F7 the air one, and
    F7 removed the refusal, its token and its mirrors.
  - `settings.fx` is written by an FX run only, so every PP-1 to PP-6 manifest keeps its
    settings byte for byte; `partparity.control_set` reads a missing `fx` as `none`.
  - The orbit FX run plans the `alone` and `plate` cases, the air FX run the `air` plume cases
    (`PartParityFxRules.KeySelected`). An air-breathing engine is detected by a `PROPELLANT`
    named `IntakeAir` or `IntakeAtm` (`AirPropellants`; the second is Community Resource Pack's);
    `fx-needs-air` is listed by an orbit run only (`ExclusionApplies`).
    `fx-reentry-camera` and `fx-blackbody` are in the reason table but no part writes them.
  - Each FX option carries two indices: `ModuleIndex`, the prefab index the same-word
    tiebreak and the case id read (`turbojet--default--burn-low-m2--air`), and
    `RecorderKeyIndex`, the index the recorder keys the case's events by: a plume or rcs
    module's position among the part's `as ModuleEngines` / `as ModuleRCS` modules (the
    recorder's engine and RCS caches, `EncodeEngineKey`'s `midx`; `RCSBlock.v2` is prefab 1,
    key 0), the prefab index for heat and lamps. F3 matches recorded events and builds keys
    from `RecorderKeyIndex`, never from `ModuleIndex`.
  - `ChooseRcsInput` ranks by the nozzles at half the strongest or more, then the smallest
    spread and the largest mean over EVERY nozzle that fires (above stock's deadband, 0.05 of the input:
    `ModuleRCS.CalculateThrust`), so a weak extra
    nozzle counts against a direction. E0 U2 saw the spike's rule predict 3 nozzles on stock
    `RCSblock.01.small` where stock fired none; the rule does not explain that case, so F3's
    press check (`rcs-input-mismatch`) stays the authority.
  - A Waterfall part's plume and rcs cases carry `reference = waterfall`; its heat and plate
    cases do not (the plate case's flame layer is F4's to treat as reference).
  - The point-light control is optional: no eligible subject records `n/a`, which
    `ControlsState` counts as met (`OptionalControlIds`, `ControlsNotApplicable`). The Python
    controls check learns `n/a` in F4.
  - The sidecar gains `fx`, `fxAtlas` and `strip` (null on every non-FX case), written through
    `PartParityJson.KeyedBlock` from per-key JSON fragments, so F3 fills them without editing a
    mirrored table.
  - Committed part lists `Source/Parsek.Tests/Fixtures/PartParity/fx-parts-<profile>.txt`
    (derived from the state-parts fixtures and each install's ConfigCache) pin the E.1 counts:
    stock-minimal 43 + 31 orbit plume, 14 air plume, 7 rcs, 32 heat, 15 plate, 12
    throttle-locked, 7 needs-air, 8 ablator; modded-compat 60 + 42, 14, 19, 26, 18, 18, 7, 12,
    with 109 reference cases.
- F4 as built (2026-11-23). The judge is one block of `harness/lib/partparity.py` ("P8 F4: the
  FX judge"), called from the shared functions by name; `run.py` did not change.
  - Measures and recompute. `fx_measure_tile` / `fx_compare` transcribe "F1b as built"
    (stdlib); `FxMeasureTests` recomputes the committed fixture: all 528 values are
    bit-identical, and every tampered one reds. `recompute_fx_case` holds `corePx`,
    `envelopePx` and `saturatedPx` to exact equality and every other value to 1e-9, checks
    the atlas layout against `FxAtlasRowsFor` / `Views`, and refuses a pixel the tile rule
    cannot write (an alpha that is no sample count, a colour on an uncovered pixel). It runs on
    every control with an FX atlas and on its own seeded 2 % sample of the part cases with one
    (a run's mixed sample could draw only heat cases); the ids are listed as `<caseId>.fx`. The
    block shape is checked on EVERY captured FX case, halves included: every key, each
    expected entry exactly once at the atlas's tile size, a usable axis on every side and far
    view of a plume or rcs case (without one five measures are undefined, so unjudged), each
    value null exactly where the C# side defines it null, and every compare value the side
    blocks determine (all but `coreIou` and `directionDeg`) recomputed from them. So are
    `fx.family` against the state word, `stateProof.family` and the row family (it decides
    what is judged), an `ok` rcs case that did not fire exactly the predicted nozzles, an `ok`
    light case under the plate floor (both also `error`), and an rcs family whose every
    captured case drew nothing on its real side (no control has an rcs subject). Any of it is
    INVALID(parity-instrument).
  - Entries a stochastic case must write, else the case is `error` (`fx-no-entries:`) and the
    sweep INVALID: the `event` and `start` routes x 4 views x 2 layers (a control: `event`
    only), and on an rcs part case the route `all` (the `ghost-all` rows, never judged).
    `fx.samples` is one side's sample count (16 for a real-vs-real control too, which splits 32
    since 2026-11-23; 8 before).
  - Verdict. `judge_fx` gives each `event` / `start` entry its E.4 measures at warn and fail,
    the worst per route, reasons `<route>:<view>:<layer>:<measure>=<value>`; a layer one side
    lacks is named by its presence reason alone. A null measure never moves a verdict. The case
    is the worse of its body routes and its FX half; a rendered FX asset in
    `fxMissingOnGhost` / `fxExtraOnGhost` (a key string, or `{key, rendered}` unless `rendered`
    is false) raises it to fail. `fxDiffers` and `lightsDiffer` are counted, report-only.
  - `fx-unsettled` capped the WHOLE case at `warn`, its body routes included; since 2026-11-23 it
    caps its own entry ("FX instrument fixes" in E.4). Only judged entries of plume and rcs cases
    can unsettle.
  - Reference (E.6). A plume or rcs case with `fx.reference = waterfall` reads the verdict
    `reference` with its `wouldBe` beside it, body routes included, unless it is an `error`; it
    is counted under `counts.reference`, printed as ` reference=<n>` and never gates. Any other
    value, or a reference on a heat or light case, is INVALID(parity-instrument) and the case
    stays judged. The FX entries of a light case (a lamp's `flame` layer) are always reference.
  - RCS (R4). Length, width and brightness leave the verdict and land in
    `fx.rcs.reportedOnly` beside `powerRatio`; the flag `rcs-known-difference:*` is the written
    one, else derived from `fx.rcs`. Flags (`fx.flags`, none moves a verdict but the cap):
    that one, `fx-not-plateaued:<side>`, `fx-framing-clamped`, `fx-unsettled`, and four that
    raise to at least `warn` because a check did not run: `fx-structure-not-measured` (a null
    `fxMissingOnGhost` or `fxExtraOnGhost`), `fx-nozzle-not-measured` (no `nozzleDiameterPx`
    on the bottom view), `fx-no-real-effect` (an empty real side, as the static `JetEngine`
    draws) and, since F6, `fx-weak-core:*` (E.4, weak cores).
  - Controls. In an FX run every control recorded `ok` is re-judged from its sidecar
    (`judge_fx_control`): evidence = the `event` entries, a measure fails when any entry fails
    it. Stricter than `JudgeFxControl` in two ways: a plume control whose intact side has no
    flame core is `bad` (real-vs-real would pass on two empty pictures), and
    `ctl-fx-plume-off` needs an event of type `EngineIgnited`. `n/a` is met, and owes no
    sidecar, only for `ctl-plate-light-off-point`.
  - Press gate. The four families count as P6's do (family from the row, `stateProof`, else
    `fx.family`). An rcs press that fired NOTHING is `rcs-input-mismatch`, not a timeout (the
    RCS group books `RCSActivated` at zero input), so that status with an empty `fired` counts
    too (other fired nozzles than predicted do not), and so does `plate-not-lit` (a lamp that
    never lights).
  - Verdicts JSON: each FX case's `fx` block (family, reference, wouldBe, routes, entries,
    unsettled, flags, structure, rcs) and the document's `fx` (cases per family, reference and
    would-be counts, flag counts, thresholds). A sweep with no FX case writes what it wrote
    before.
  - Open for the first flights: `directionDeg` is noisy on a flat or compact core (2 to 4 px
    across: the halves' centroids differ by fractions of a pixel); measures on cores below the
    presence minimum got their guard in F6 (E.4, weak cores). Two
    orbit controls look unmeetable as E.5 states them: `ctl-fx-smoke-dropped`, because since
    GHOST-SMOKE-IN-VACUUM the intact ghost draws no smoke in vacuum, unless its two ghosts
    leave `lastInterpolatedBodyName` unset (smoke as built); and `ctl-fx-plume-shift`, whose
    shift (10 % of the body) stays under the fail lines (10 % / 5 % of the real PLUME's length)
    whenever the plume is longer than the body.

### E.6 Waterfall installs and the Waterfall-free profile

SUPERSEDED 2026-12-23 for the engine and RCS cases (owner go 2026-12-22, todo GHOST-WATERFALL-PLUMES):
a ghost now draws the part's own Waterfall plume, so the sweep writes `fx.reference = null` and those
cases are judged like any other. The analyzer still reads `reference` in older sweeps. During the
warm-up and the samples the driver runs the plume pass on the case's ghosts every frame
(`PartParityFxDriver.AdvanceWaterfallPlumes`), as playback does; since 2026-12-29 also while the wave's
other cases are pictured, or a pulse engine's ghost stands still and runs out of particles. The profile and the rest of this
section stand. What follows is the rule as it was:

Owner ruling 2026-11-21 (todo RESTOCK-GHOST-SKIRT-AND-CHUTE): no Waterfall on ghosts. On
modded-compat the real plume of every Waterfall-patched engine and RCS part is Waterfall meshes,
and the ghost shows the particles `WaterfallCompat` / `PristinePartFxResolver` /
`ReStockPatchFxIndex` recover from the pristine configs. Those cases are REFERENCE-ONLY: captured,
measured and shown exactly like a judged case, the would-be verdict computed and displayed, but
the verdict class is `reference`: never `fail`, never gated, counted apart (` reference=<n>` on
the row's summary line, a viewer badge "Waterfall reference, not judged"). On modded-compat that is
nearly every liquid, ion, nuclear and monopropellant engine, every jet, every RCS part and the 7
Waterfall lamps' `flame` layer; the solid boosters, the heat cases and the plate pictures of the
other lamps stay judged. Comparing against Waterfall (it fails by construction) and building
Waterfall on ghosts (it reverses the ruling) were rejected in rev 1.

GHOST-WATERFALL-LIGHT-FX-MISSING (open, filed 2026-11-22 on branch `ghost-light-airbrake`: a lit
lamp's Waterfall flare billboard and beam cylinder are not drawn on its ghost) folds in here: the 7
Waterfall lamps' `plate` cases carry the Waterfall renderers in their `flame` layer as reference,
so P8 measures the missing flare and beam on every such lamp without judging it; if that ghost
feature is ever built, those cases are its acceptance test.

The Waterfall-free profile (R6), so ReStock's own particle plumes are judged on ReStock parts:

- `harness/provision/profiles/modded-restock.toml`: modded-compat's profile with the four
  Waterfall folders removed from `devSourcedMods` (`Waterfall`, `WaterfallRestock`,
  `RestockWaterfallExpansion`, `StockWaterfallEffects`); everything else identical: ReStock,
  ReStockPlus, B9PartSwitch, Kopernicus, ModularFlightIntegrator, KSPCommunityFixes, the other
  dev-sourced mods, the same stack components, the same pinned optional mods
  (`PersistentRotation`, `SpaceTuxLibrary`), the same `[settings]`. `instanceDir =
  "automation/modded-restock"`. No new pin: every folder comes from the dev install or the
  existing pins.
- Wiring: `harness/lib/slots.py` `PROFILE_PORT_BASE["modded-restock"] = 50060` (the next free
  20-port block); `hlib.INSTANCE_PROFILES` and `FULL_RUN_PROFILE_ORDER` (after modded-compat);
  `harness/tools/tier_runner.py`'s profile lists; the provisioner's profile cells
  (`test_provlib.RealProfileFileTests` and the unattended-settings / vessel-budget cells read
  every profile file, so the new file is checked by them at once) plus one new cell: the profile
  equals modded-compat's except the four Waterfall folders and `name` / `instanceDir`, so the two
  can only drift on purpose. The D17 registry dimension stays modded-compat's.
- What it does NOT change: the Waterfall pristine fallback stays closed on it (`WaterfallCompat`
  finds no Waterfall assembly), so its ghosts take the stock / ReStock EFFECTS path, the same one
  the stock install takes. It also serves the `[FxFingerprint]` A/B of `MC-1-waterfall-compat`
  ("config pack disabled vs enabled") as a standing pair, a side benefit.
- Provisioning (`provision.py --profile modded-restock`; done 2026-11-22 on owner ruling R6) is about one
  more modded-size install (about 4.3 GB RAM and 1 GB VRAM per running copy, D.8's measure).
- Lanes on it (E.8): PP-9 (orbit FX) and PP-10 (air jets). Nothing else is required there: a
  ReStock part's models do not change without Waterfall (Waterfall adds only its FX meshes, which
  P3 already treats as non-visual), so the PP-2 / PP-4 / PP-6 sweeps are not repeated on it.

### E.7 Viewer

- An FX case joins its part's skin like a P6 state case (D.7), its family after the P6 families.
  Its body rows are P6's (STOWED | REAL | GHOST event | GHOST start | DIFFERENCE). A profile
  name `modded-restock` is a profile like any other (cross-profile links reach the same part on
  modded-compat and stock).
- FX rows: per FX view and layer, REAL | GHOST event | GHOST start | DIFFERENCE of the accumulated
  tiles (mean colour, coverage frequency as alpha, over black for `flame`, over the page's matte
  for `smoke`), at the same crop, with the view's chips and trigger.
- Plumes side by side in motion: the strip PNG's rows play as a CSS `steps(K)` animation over
  `background-position` (no canvas, so it works on `file://`), REAL and GHOST in lock step from
  one shared animation start, with a play / pause toggle and `prefers-reduced-motion` honoured.
  GIF / APNG stay with P7 (9.2).
- The RCS known difference (R4) has its own row under the judged ones, captioned "known
  difference (owner ruling 2026-11-22): the ghost fires all <total> nozzles at the module's mean
  power <p>; stock fired <fired>", showing REAL | GHOST all nozzles with a dashed border, its
  measures greyed and never coloured as a verdict, and the reported-only length / width /
  brightness of the judged row with `rcsPowerRatio` beside them. The trigger line of a case never
  names it as a failure; a filter chip "known difference" lists every such case.
- Details: the FX measure table per route, view and layer (with the split halves), the particle
  statistics (report-only), the FX inventory diff, `lightsDiffer`, the plate floor, the drive,
  hold and warm-up proof.
- Filters: Family gains `plume`, `rcs`, `heat`; a Reference filter (`judged` / `reference`); FX
  flags (`fx-unsettled`, `fx-not-plateaued`, `rcs-known-difference`). Regression keys
  `<caseId>/fx/<view>/<layer>[/start]`.

F5 as built (2026-11-23, `harness/tools/part_parity_view.py`; Python only, no flight). Every FX
verdict, reason, flag and reported-only value on the page is `cv.fx`'s; the viewer decides none.

- Case rows. A row's `fx` (null on every other case) is `fx_row`: the judgement, every captured
  entry with both halves (the hue histogram left out, its comparison is `hueL1`; values at six
  significant digits), the FX atlas and strip, the proof, the inventory diff and the `rcs` block.
  An FX case joins its skin in `FAMILY_ORDER` / `STATE_ORDER` / `CONTEXT_ORDER`: P6's, then `plume`,
  `rcs`, `heat`; a lamp keeps P6's family `light`, context `plate`.
- Rows. Under the body rows: the strip, then one row per layer and FX view. A layer nothing draws on
  any side (the smoke of most orbit plumes) has no row; one line names those. A control's rows are
  its `event` pair with the measures that fail, no verdict chip (an altered side is meant to fail).
  Every FX crop paints its own opaque ground under the picture (black for flame, the matte for
  smoke), so the difference of two equal, partly covered tiles is black.
- Strips. The two rows are two layers of one image with the same `steps(K)` keyframes, duration and
  step count, inserted together and run by one class on `<body>`, so they start, pause and resume in
  one style change. The Play / Pause button is in the header; with `prefers-reduced-motion` the
  strips start paused. A click opens a strip enlarged, any FX picture at 1:1 (an rcs case adds
  its `ghost-all` tile).
- RCS. The dashed block reads `rcs-known-difference` with E.7's caption, per layer and view REAL |
  GHOST all nozzles, the `all` entry's measures and the judged routes' reported-only values beside
  `rcsPowerRatio`, all greyed; the chip and the caption hang on the case's flag. A module whose every nozzle fired at the recorded power (the
  vernier, whose written flag is `nozzles=1/1,power=1.000`) says so and stays in the filter, which
  lists every case that carries the flag.
- Verdicts outside the judged four. `reference` has its own counter and filter entry, a dashed
  border, and ranks below every judged verdict (a part reads `reference` only when all its cases do;
  "flagged" leaves it out); its trigger reads `reference, would be <verdict>: ...`. An optional
  control's `n/a` is `control-na`: neither ok nor bad, no sidecar expected. A required control's
  `n/a` stays bad, and a control recorded `ok` in an FX run follows `judge_fx_control`.
- A trigger names what decided: fail-level FX reasons before warn-level ones, the FX half first only
  when it is worse than everything else that judged the case (`judge_case` without the `fx` block:
  routes, skin, state flags, setup).
- A damaged sidecar never costs the page: odd types read as absent, a NaN or an infinity as null, and
  a writer check that cannot read a value is listed as a problem. A 52k-mutation fuzz of seven real
  sidecars raises nowhere the pre-F5 viewer did not.
- Header. The Family and State filters gain the FX words, `Reference` and `FX flags` appear with an
  FX case; the writer checks include `fx_run_problems` and `fx_block_problems`; the sweep box counts
  the effect cases and prints the FX lines. `control_set_kind` knows `fx-orbit` and `fx-air`.
- Regression. Per case: the FX verdict and would-be verdict, the FX flags, the rendered effects the
  ghost lacks or adds. Per entry key: the verdict, a layer that came or went on either side, and each measure
  that moved by more than its own warn line (`REG_FX_MOVES`; a smaller step is re-run noise). The
  `all` route has no key.
- Tests run the page's own script under node against a small DOM (`FxPageTests`, skipped without
  node) and read back the strips, rows, crops, chips, block, details, filters and 1:1 dialogs.
- Seen on F3's acceptance evidence (`2026-11-23_0728`, nine labels as one profile, 25 cases): plumes
  and puffs on every engine and RCS row, both strip rows at one frame in every reading (equal start
  times and background positions), the `RCSBlock.v2` block (9 nozzles at 0.157, stock fired 2,
  ratio 0.222), controls 11/11 ok with each broken plume failing its own measure. The labels after
  the first ran with `controls=false`, so the sweep box is red for them. Screenshots in
  `<umbrella>/logs/flights/p8-f5/`.
- Page states (2026-11-24, `parity-noise`). The page always reads the committed accepted list (and,
  where the label has one, its baseline). A `fail` case shows `known` or `accepted` instead
  (`partparity.page_state`) when every fail reason and qualitative difference of it is covered by an
  entry whose `kind` says so: `known` when the owner ruled on each by name, else `accepted` (Appendix F).
  Nothing else bounds how big a covered difference may be, so only a case the label's baseline
  measured, on its own profile, and the gate judged can read so: every FX lane and every ad-hoc label
  shows its fails.
  It keeps the judged verdict beside it (`judged fail: <todos>`), its red chips are drawn unfilled, it
  is counted and filtered apart, and it ranks under warn. It stays red when a reason is structural
  (missing, extra or hidden mesh, skin, a missing or extra effect, an unexplained fail), when the gate
  reds or could not measure it, or when it carries an `owner-flagged:*` mark, which has its own chip,
  counter, filter and button. A reloaded start route shows one more
  picture, "REAL as a load leaves it", and its DIFF st is against that. Verdicts, counts and
  `partparity-verdicts.json`'s cases are unchanged; the file adds `pageStates` and `ownerFlagged`, the
  summary line `pageKnown=` / `pageAccepted=` / `ownerFlagged=` when not 0.
- Open (the writer's, report-only): `fx.layers` lists some ghosts' drawn flame emitters under
  `smoke` (`ionEngine`, `RAPIER`, `RCSBlock.v2`, `vernierEngine`: flame 0), while the atlas draws
  them in the flame rows and leaves the smoke rows empty. Nothing is judged from `fx.layers`.
  (Read after the warm-up since 2026-11-23, "FX instrument fixes" in E.4.)

### E.8 Lanes and wall time

Measured basis: P6 orbit state cases ran about 3.3 s per case (D.8); P0 measured about 9.4 ms per
render. Measured by E0 (U6, 512 px tiles): one layer render costs 0.16 to 0.20 ms and its
readback (resolve blit, `ReadPixels`, `GetPixels32`) 1.7 to 2.5 ms, so a sample frame of 6 to
9 renders takes 25 to 35 ms and 64 sample frames about 2 s. The warm-up dominates: the real side
plateaus 5 to 7 s after the press and the event-route ghost 4 to 8 s after its prime (E.2), and a
lone orbit plume case took 11.5 to 12.2 s from spawn to teardown in the spike. Four held cases
share one spawn, settle, plateau wait and teardown, then capture one after another: about 18 s
per wave of 4, about 5 s per case, under the 10 s per plume or rcs case the table keeps as its
margin. Jets wait for their spool (up to 45 s, E.2), about 15 s per case in a wave of 4. Heat
and plate cases run at the P6 rate.

| Lane | Install | Cases (stochastic + deterministic + controls) | Sweep estimate | Steps (480 s, +50 %) | `budgetSeconds` |
| --- | --- | --- | --- | --- | --- |
| PP-7 (new, label `pp7`), orbit | stock-minimal | 74 plume + 7 rcs; 32 heat + 15 plate; 11 | about 1080 s | 4 | 2700 |
| PP-8 (new, `pp8`), orbit, mostly reference | modded-compat | 102 plume + 19 rcs; 26 heat + 18 plate; 11 | about 1470 s | 5 | 3300 |
| PP-9 (new, `pp9`), orbit, all judged | modded-restock | about 102 plume + 19 rcs; 26 heat + 18 plate; 11 | about 1470 s | 5 | 3300 |
| PP-5 / PP-6 (one more label, `pp5fx` / `pp6fx`), air | stock-minimal / modded-compat | 14 jet cases (all reference on modded-compat); 4 | about 210 s | 1 | 1800 (from 1020) |
| PP-10 (new, `pp10`), air | modded-restock | 14 jet cases; 4 | about 210 s | 1 | 1200 |

Orbit FX gets its own lanes, not a third label in PP-3 / PP-4: the cheat, the holds and the
burning waves are a new risk to a host the state sweep shares, and PP-3 / PP-4 would pass 2000 s
of wall. The jets join PP-5 / PP-6 as a second label (its own reset and run step, manifest and
control set), since a 210 s sweep does not earn its own boot and `LoadGame` (fast-lane rule);
modded-restock has no air lane to host one, hence PP-10. Each lane's first flight is a `limit=20`
reading flight, the step count set from its `wall=` (D.8). The ids PP-7 to PP-10 are free on
`origin/main` and every remote branch (checked 2026-11-22). Tier `operator`, report-only,
`[retry] policy = "none"`, one slot each; modded-restock flies on its own slot (port block 50060),
so it can fly beside the other two installs.

F6 as built (2026-11-23). The three orbit lanes, specs `PP-7-part-parity-fx-stock`,
`PP-8-part-parity-fx-modded` and `PP-9-part-parity-fx-restock`, and the hlib wiring cells
(`PartParityFxLaneShapeTests`). No registry value: like PP-3 / PP-4 they claim D14 only.

- As flown: PP-7 `2026-11-23_1027` (1002 s wall, 906 s of sweep: 451.8 + 404.6 + 49.8 + 0.3), PP-9
  `2026-11-23_1050` (1338 s, 1243 s: 445.5 + 443.5 + 353.1 + 0.8) and PP-8 `2026-11-23_1232` (1350 s,
  1254 s: 453.7 + 443.4 + 355.8 + 1.2), each PASS attempt 1 after its `limit=20` reading flight (192,
  203 and 216 s). About 6.5 s per case plus 80 to 90 s of controls, under the table's 1080 / 1470 s.
  Every lane needs three steps; the step counts of the table stay as margin, at no cost.
- Verdicts (report-only): PP-7 34 pass / 33 warn / 60 fail / 1 error of 128; PP-9 28 / 74 / 61 / 2 of
  165 (28 / 71 / 64 / 2 under the weak-core rule); PP-8 27 / 21 / 20 / 2 and 95 reference (would be 42
  fail, 53 warn) of 165. Triage: todo PARTPARITY-FX-ORBIT-FINDINGS-2026-11-23.
- Two instrument changes the reading flights forced: weak cores (E.4), and the plume controls'
  subject on modded-compat. The Flea's smoke is noise there against itself: a ReStock booster's
  world-space puffs are sheared 130 to 160 m away in orbit and land in the near box now and then
  (E.12 U8). `ctl-fx-real-vs-real` on it read 0 / 0 px smoke cores (`2026-11-23_1112`, failing origin
  and length) and then 0 / 754 px (`_1217`, failing smoke). Measured over PP-9's own split halves
  (real even samples against real odd ones): `solidBooster.sm.v2`, `solidBooster.v2` and `Shrimp`
  jump (519 / 0, 53 / 542 and 3976 / 0 px); `sepMotor1`, both escape towers, `restock-srb-anvil-1`,
  `restock-srb-castor-1`, `Pollux`, `Mite`, `Clydesdale`, `MassiveBooster`, `solidBooster1-1` and
  the two separation-motor tanks fail nothing measured there. So `PlumeControlParts`
  is `liquidEngine2.v2`, `liquidEngine`, `sepMotor1`, `solidBooster.sm.v2`, in that order, each
  unmeetable one skipped; stock-minimal and modded-restock keep the LV-T45. All 11 controls (the
  point-light one `n/a` on both modded installs) read ok on all three full flights. The real side was
  right: stock leaves that smoke behind, and the ghost's `smoke-extra` was a defect (todo
  GHOST-SMOKE-RIDES-ACTIVE-VESSEL, fixed 2026-11-24). What is left is a puff or two of the newest
  frame on either side, which is why the Flea's smoke stays a poor real-vs-real control.

F7 lanes as authored (2026-11-23): the second labels `pp5fx` /
`pp6fx` of PP-5 / PP-6 after their chute step (reset and runs carry `contexts=air fx=all`) and
`PP-10-part-parity-fx-air-restock`, wiring cells `PartParityAirFxLaneShapeTests`. Two steps and not
the table's one: F7's acceptance sweep took 336 s on stock (the Goliath's 77 s spool sets its wave),
so 480 s is under D.8's 50 % margin. `budgetSeconds` 2400 for PP-5 / PP-6 and 1800 for PP-10 (the
step budgets sum to 2160 and 1500). No registry value, as the orbit lanes.

Reading runs after the ghost FX fixes (2026-11-23, main with #2804, DLL 8b67133f; all report-only,
every control ok, recompute 0 mismatches, no `[Parsek][ERROR]`; evidence `<umbrella>/logs/flights/fx-fly/`):

| Lane | Run | Wall | Sweep steps (s) | Cases: pass / warn / fail / error / reference |
| --- | --- | --- | --- | --- |
| PP-7 | `2026-11-23_1732` | 1007 s | 452 + 399 + 46 + 0.3 | 128: 105 / 17 / 6 / 0 |
| PP-9 | `2026-11-23_1749` | 1317 s | 454 + 421 + 322 + 0.4 + 0.4 | 164: 68 / 31 / 65 / 0 |
| PP-8 | `2026-11-23_1811` | 1332 s | 453 + 422 + 342 + 0.4 + 0.6 | 164: 46 / 10 / 13 / 0, 95 reference |
| PP-5 | `2026-11-23_1718` | 409 s | `pp5` 29.4; `pp5fx` 312.4 + 0.1 | `pp5fx` 14: 2 / 2 / 10 / 0 |
| PP-6 | `2026-11-23_1725` | 423 s | `pp6` 32.6; `pp6fx` 312.8 + 0.1 | `pp6fx` 14 reference |
| PP-10 | `2026-11-23_1712` | 397 s | 315.8 + 0.2 | 14: 0 / 4 / 10 / 0 |

One air step does the work on every install (about 313 s of the 480 s box), so the second stays as
margin; the orbit lanes still use three. One case fewer on the modded installs (164) since
`telescopicLadderBay` is excluded (`fx-no-light`). PP-9 read 128 fails before the ghost fixes and 65
after; what they are: todo PARTPARITY-FX-ORBIT-FINDINGS-2026-11-23.

Since 2026-11-24 an air FX label plans 18 cases, the 14 and the four main-throttle ones of the
Whiplash and the wet Panther ("Main-throttle cases as built" in E.2), one more wave of about 100 s;
the orbit lanes plan what they did.

### E.9 Work breakdown

Rule (D.10): two pieces in flight never touch one file, each is green on its own, and every C#
literal a Python cell mirrors changes in ONE piece together with its mirror. Mirrored today:
`PartParityJson.cs`, `TestCommandPartParitySweep.cs`, `PartParityHostIntegrity.cs`,
`PartParityMetrics.cs`, `PartParityStateRules.cs` (`PartParitySourceSyncTests`), plus
`PartParityCaseCapture.cs`, whose cell requires that it reads its rows through
`PartParityJson.AtlasRowsFor(` and holds no row literal, and `test_hlib`'s cell that reads
`PartParityAirContext.DecideAdmission(args, active,` in the applier. F1 adds
`PartParityFxRules.cs`, holding every FX constant, so F1b's new measure file holds none. Docs:
each piece edits only its own E subsection.

| # | PR | Files | Runs alongside | Acceptance |
| --- | --- | --- | --- | --- |
| E0 | Spike (throwaway branch, never merged, the P0 pattern): one in-game cell, two operator lanes. U1 a lone held engine ignites on the independent throttle with no command part, and a held jet at 1600 m makes static thrust; U2 `ctrlState` writes and the RCS group fire a non-active lone RCS part, and nothing overwrites them; U3 the hold keeps drift under 0.05 m at full thrust; U4 particle renderers draw in the capture camera, and how often additive overlaps clip at 255; U5 `GetParticles` reads `KSPParticleEmitter`-driven systems on both sides; U6 render cost per FX layer; U7 Waterfall renderers draw in the capture camera; U8 a world-space smoke trail looks the same on the real and the ghost emitter of a held engine (no Krakensbane shear between them); U9 a part `Light`'s `cullingMask` reaches the plate's layer, for a spot and a point light; U10 how far the hue rotation moves max-channel coverage | spike branch only | before everything | every unknown answered in E.2 / E.3 |
| F1 | The contract, both sides: `PartParityFxRules` (families, predicates, exclusions, words, the plate context, `ChooseRcsInput`, `ChooseControlSubject`, the renderer layer rule, timeouts, every E.4 constant and threshold default), the `fx=` arg and refusal, `IsFxRun` at every state-run site, `settings.fx`, `PlanCases`, `ControlSetFor`, the FX key tables and `FxAtlasRows`, `plate-not-lit`, the FX control judges and wave bucket; AND every Python mirror (`partparity.py` constants, readers, `control_set`, the writer cross-check, the sync cells, hlib's arg table); committed fixture part lists `Source/Parsek.Tests/Fixtures/PartParity/fx-parts-<profile>.txt` with xUnit count pins equal to E.1; the two no-change cells of E.1 | `PartParityFxRules.cs` (new), `TestCommandPartParitySweep.cs`, `PartParityJson.cs`, `PartParitySweepPlan.cs`, xUnit, `harness/lib/partparity.py` (constants, readers), `test_partparity.py` (sync class), `hlib.py` (arg table) | F2, P1 | `dotnet test` and the lib suite green; with `fx=none` every plan, control set and `settings` equals today's for PP-1 to PP-6 |
| F2 | Ghost seams, no behaviour change: `GhostPlaybackEngine.ApplyUnsuppressedFxRestore` (the tail of `ApplyFrameVisuals`'s unsuppressed branch, inline fold proof); `GhostFxFingerprint.BuildEntries(info)`, called by `LogInfo`; the read-only thruster index per RCS particle system on `RcsGhostInfo` (insertions only, the P3 applied-skin proof); the recorder source-pin cell of E.2 (test only) | `Source/Parsek/Ghost/GhostPlaybackEngine.InRangeRender.cs`, `GhostFxFingerprint.cs`, `GhostVisualBuilder.RcsFx.cs`, `GhostTypes.cs`, xUnit | F1, P1 | IL proofs; ghost and recorder tests green |
| P1 | The modded-restock profile (E.6): profile file, slots, hlib profile tuples, tier runner, provisioner cells | `harness/provision/profiles/modded-restock.toml`, `harness/lib/slots.py`, `harness/lib/hlib.py` (profile tuples only), `harness/tools/tier_runner.py`, provision and lib tests | F2 (and F1 only when F1's `hlib.py` edits are elsewhere in the file; else after F1) | harness suites green; provisioning on request |
| F1b | Pure FX measures from 8-bit tiles: the accumulation to tiles, core / envelope, origin, lateral offset, length, width, direction, cross-section, chromaticity, hue histogram, saturation, split halves, particle statistic reduction; a committed synthetic FX atlas and sidecar fixture for the Python recompute | `Source/Parsek/TestCommands/PartParityFxMetrics.cs` (new), xUnit, the fixture | F4's start (after F1) | xUnit on synthetic plumes: shifted, shortened, rotated-hue, smoke-less shapes each move exactly their own measure |
| F3 | Live FX engine: `PartParityFxDriver` (authoring, cheat scope, hold, temperature and blackbody writes, the RCS input from `ChooseRcsInput` and the nozzle hide, warm-up and plateau on every side, accumulation, particle reads, FX framing, hide-all, culling mask, strips, the plate and its floor, instanced materials for the hue control), the layered and plate capture, the FX branch of the case capture, the FX wave dispatch and the state-run key enumeration, the heat press kind and the plate context in the state driver, the spawn orientation, the in-game cell's `fx=` filter (no new `[InGameTest]`) | `PartParityFxDriver.cs` (new), `PartParityCapture.cs`, `PartParityCaseCapture.cs` (keeps `AtlasRowsFor`), `PartParitySweepRunner.cs`, `PartParityStateDriver.cs`, `GhostCoOrbitalRig.cs`, `PartParityInGameTests.cs`; no mirrored file | F4 | a dev-install run over `liquidEngine2.v2`, `solidBooster.sm.v2`, `ionEngine`, `RAPIER` (closed cycle), `RCSBlock.v2`, `vernierEngine`, `standardNoseCone` (heat), `spotLight1` and a point light (plate): every case reaches its state, every row written, controls ok, warm-up and hold logged, nothing left after teardown |
| F4 | Harness judge: FX verdicts per route, view and layer, the RCS reported-only measures and the known-difference flag, the reference class, the split-half cap, the FX recompute from the FX atlas, the FX control judges, the press gate's four families, verdicts JSON | `harness/lib/partparity.py` (logic), `test_partparity.py` (new cells, not the sync class) | F3 (its recompute cells after F1b's fixture) | lib suite green: each broken plume fixture fails its own measure, a mutated FX atlas reds INVALID(parity-instrument), a reference case never fails, an rcs case never fails on length |
| F5 | Viewer (E.7) | `harness/tools/part_parity_view.py`, `harness/lib/test_part_parity_view.py` | F3 (after F4) | viewer tests green; a synthetic FX sweep shows real and ghost strips in lock step and the RCS known-difference row |
| F6 | Orbit lanes PP-7 / PP-8 / PP-9: specs, registry, lane catalog regen, hlib wiring cells, status rows | `harness/scenarios/PP-7-*.toml`, `PP-8-*.toml`, `PP-9-*.toml`, `harness/coverage/registry.toml`, `docs/dev/flight-profiles.md`, `docs/dev/autotest-status.md` | F7 (C# half) | harness suites green; first flights (`limit=20`, then full), findings filed |
| F7 | Air jets: the held air spawn in `PartParityAirContext` (keeps the `DecideAdmission(args, active,` call the hlib cell reads), the second label in PP-5 / PP-6, PP-10 | `PartParityAirContext.cs`, then the three specs and the F6 doc rows after F6 | F6 (C# half) | a dev-install run of `JetEngine` and `RAPIER` (air mode) held at 1600 m: ignited, plateaued, captured |
| R1 | Later, after F6: the vessel-scale reentry reference lane (R5) | a new spec, a small mission shell, the viewer's reference page | - | see below |

E0 was flown 2026-11-22 (E.12). Order: F1, F2 and P1 together; then F1b and F4's start; F3 once F1b and F2 merge,
with F4; F5 after F4; F6 after F3, F4 and P1; F7 after F3 (its lanes after F6); R1 after F6. The C#
pieces get the end-of-task review; F2 carries its IL proofs as review evidence. Versus rev 1, F2a
(an engine / RCS poll extraction) is gone: the recorder statics are already shared (E.2).

R1, the reentry reference lane (later piece, R5). A probe with a heat shield (the `B4-reentry-
splashdown` craft's pod) is flown through a steep Kerbin reentry from a fixture parked just
above the atmosphere, recorded by Parsek, with `CaptureScreenshot` from the FLIGHT camera at fixed
UT marks (Mach 2.5 to 3.75, the `aeroFXStartThermalFX` / `aeroFXFullThermalFX` range of
`Physics.cfg`, and peak heating)
and a fixed camera pose relative to the vessel. Then the save is rewound and the committed
recording replayed with the camera in watch mode on the ghost, photographed at the same UT marks
and pose. The page shows the pairs (real: stock `AerodynamicsFX`, blackbody and ablator char;
ghost: Parsek's reentry fire, glow and char) side by side, reference-only: real and ghost are not
co-located and the flight is not a part case, so nothing is judged until a reading run shows which
measures are stable. Its own plan when P8's core has flown.

### E.10 Owner questions

None open. R4 to R6 answer rev 1's three. One choice is left to the first flights, not the owner:
every FX threshold (E.4) and N are starting guesses, re-pinned from the reading runs against the
controls.

### E.11 Review disposition (rev 1 -> rev 2)

One clean-context review of rev 1; each finding was checked against the code or the decompile.

| Finding | Check | Disposition |
| --- | --- | --- |
| The ghost plume is never warmed up: plateau and framing read only the real side | E.2 rev 1: the plateau read the real side before the event-route ghost exists | Fixed: plateau and framing on every side after the last prime, at least the longest particle lifetime, `warmupS` per side (E.2, E.3) |
| PP-8 control subjects carry Waterfall | the `@PART[...]` patches of the four Waterfall folders: `liquidEngine2_v2`, `nuclearEngine`, `spotLight1`, `JetEngine`, `RCSBlock_v2` patched; `solidBooster_sm_v2`, `standardNoseCone`, nav / dome / strip lights not | Fixed: `ChooseControlSubject`, per-install preference lists with no Waterfall module (E.5) |
| `PrimeVisiblePartStateAtUT` cannot be static and engine-free | `GhostPlaybackEngine.InRangeRender.cs` `ApplyFrameVisuals`: `UpdateReentryFx` / `UpdateLaunchDust` are instance; `RestoreActiveEngineFx` on the suppressed -> unsuppressed edge, `RestoreAllRcsEmissions` every unsuppressed frame | Fixed: hidden prime, activation with the deferred restore, then the extracted `ApplyUnsuppressedFxRestore` tail, no reentry or dust (E.2, F2) |
| The (0.2, 1, 0.2) tint also cuts luminance, so it fails length | luminance-threshold coverage | Fixed: flame coverage on the max channel, the control rotates the tint channels (E.4, E.5) |
| Exact recompute needs C# to measure from the 8-bit bytes; constants must not land in F1b | the half-float option; F1b and F4 in flight together | Fixed: ARGB32 only, measures from the written tiles, every constant in F1's `PartParityFxRules` (E.3, E.4, E.9) |
| The ghost inventory from the log loses lines | `GhostFxFingerprint.LogInfo`: `VerboseRateLimited("FxFingerprint", "fp-<kind>-<part>-<midx>", ..., 5 s)` | Fixed: `FormatEntry` over `state.engineInfos` / `rcsInfos` through `BuildEntries` (E.4, F2) |
| A dark plate cannot fail | no floor in rev 1 | Fixed: `PlateLitMinPct` floor -> `plate-not-lit`, U9, a point-light control (E.2, E.5) |
| A misplaced plume can pass; `fx-bottom` undefined | no origin / offset measure | Fixed: origin and lateral offset gate, the axis view judges the cross-section (E.4), `ctl-fx-plume-shift` |
| RCS input and the search's events | `ModuleRCS.FixedUpdate`: `rcs_active` follows the RCS group; the recorder reads `rcs.rcs_active && rcs.rcsEnabled` with an 8-frame debounce (`RcsDebounceFrameThreshold`), and since GHOST-RCS-FIRES-CONTINUOUSLY-AFTER-ACTIVATION books only frames whose thrusters fire (`FlightRecorder.IsRcsFiring`) | Fixed: the input is chosen on the prefab before the spawn (no trial firing), the most nozzles evenly (R4, E.2) |
| `fx=` must reach every state-run site | `IsStateRun` (`ControlSetFor`, `PlanCases`, `PartParitySweepRunner`), `StateSettings`; Python `control_set`, the writer cross-check, the viewer's `control_set_kind` | Fixed: `IsFxRun`, `settings.fx` on both sides in F1 (E.5) |
| `plate` and heat must not change PP-3 / PP-4 | `PartParityStateRules.OrbitContexts`, the D.1 `p8-heat` exclusion | Fixed: both live in `PartParityFxRules`; P6's tables untouched; pins named (E.1) |
| The culling mask must include FX layers | `PartParityCaseCapture` builds it from mesh record layers | Fixed (E.3) |
| The tint control must instance the material | ghost particle materials are the prefab's | Fixed: `renderer.material` on the broken ghost only, destroyed at teardown (E.5) |
| F2a may be unnecessary | `ParsekFlightPostSwitchAutoRecord` already calls the five statics | Adopted: F2a dropped, a source-pin cell instead (E.2) |

### E.12 E0 findings (2026-11-22)

Throwaway branch `part-parity-p8-e0` (commits 992df1a52 and 0c5c89de9, never merged): one file,
`Source/Parsek/InGameTests/PartParityFxSpikeInGameTests.cs`, with two in-game cells, categories
`PartParityFxSpike` (orbit, host `eva2-lko-crewed`) and `PartParityFxSpikeAir` (pad host
`b1-pad-craft`, cases held 1600 m over the showcase band). Four uncommitted operator specs, PPS-8a
to PPS-8d (kept in `<umbrella>/logs/partparity/p8-e0/specs/`), flown one at a time. Both installs
were provisioned from the spike's Debug DLL (sha256 prefix 6bd0e11e; the first PPS-8a flight ran
the first commit, ea062665). Every flight is PASS attempt 1:

| Flight | Install | Run id | Wall | Cases |
| --- | --- | --- | --- | --- |
| PPS-8a, first pass | stock-minimal | `2026-11-22_2134_PPS-8a-fx-spike-orbit-stock_run2` | 157 s | 6 engines, 2 RCS, 1 plate |
| PPS-8a, second pass | stock-minimal | `2026-11-22_2144_PPS-8a-fx-spike-orbit-stock` | 167 s | the same |
| PPS-8b | modded-compat | `2026-11-22_2151_PPS-8b-fx-spike-orbit-modded` | 170 s | the same |
| PPS-8c | stock-minimal | `2026-11-22_2149_PPS-8c-fx-spike-air-stock` | 139 s | `JetEngine`, `RAPIER` (air mode), Hammer |
| PPS-8d | modded-compat | `2026-11-22_2154_PPS-8d-fx-spike-air-modded` | 141 s | the same |

Orbit engines: `liquidEngine2.v2`, `solidBooster.sm.v2`, `ionEngine`, `nuclearEngine`,
`liquidEngine` and `RAPIER` in closed cycle; RCS: `RCSBlock.v2` and `RCSblock.01.small`; plate:
`spotLight1`. Per case: spawn and hold, press, wait for ignition, build the event-route ghost
from the stowed snapshot and the recorded event, prime it as E.2 steps 1 and 3 do, wait for the
plateau, then 16 samples on each of `fx-side-a`, `fx-far` and `fx-bottom` (flame over black, smoke
over black and white), 6 strip frames, and four more 16-sample passes of `fx-side-a` for U10.
Logs, atlases, strips and the console captures are in `<umbrella>/logs/partparity/p8-e0/`.

| Unknown | Measured | Consequence |
| --- | --- | --- |
| U1 a lone held engine ignites; a held jet makes static thrust | Every orbit engine reached its requested throttle on the independent throttle with `IsControllable` false: 0.01 to 0.02 s for the liquids, the ion engine, the nuclear engine and the RAPIER in closed cycle, 0.42 s for the Hammer (throttle-locked, response time). In the air both jets ignited at Mach 0 under the cheat (`JetEngine` 84.9 kN at throttle 0.91, `RAPIER` 78.6 kN at 0.98) but spool slowly: `JetEngine` throttle 0.70 at 10 s and 0.91 at 20 s (time constant about 8 s), so the 20 s timeout expired on both jets. | Authoring and press confirmed. Jet timeout raised to 45 s (E.2), jet wall time re-estimated (E.8). |
| U2 `ctrlState` and the RCS group fire a lone non-active RCS part | The group switched `rcs_active` on. A `ctrlState` written from a MonoBehaviour was found zeroed at every `FixedUpdate` (33 of 33 checks, first overwrite `X=0 Y=0 Z=0`); it fired only because the spike wrote again in its own `FixedUpdate`, which ran after the reset. Feeding the input through `vessel.OnPreAutopilotUpdate` fired 75 of 76 physics steps on the three parts whose input was predicted correctly (the callback ran every step and `ctrlState` kept the input). `RCSBlock.v2` fired exactly the 2 predicted nozzles at 0.71 each (an edge input) once inactive thruster transforms were skipped (4 of 9 active); the first pass, without the skip, predicted 5. On stock `RCSblock.01.small` the spike's rule predicted 3 nozzles for (-1, 0, 0) and stock fired none. Ghost reach: after the production priming the ghost drew nothing (`alive=0 renderersOn=0`, both installs); a direct `SetRcsEmission` with the recorded power drew 4 (stock) or 8 (ReStock) renderers against the 2 real fired nozzles. | The input goes through the callback; `ChooseRcsInput` transcribes stock exactly and the press checks it (`rcs-input-mismatch`, E.2, E.5). New ghost defect GHOST-RCS-DARK-AFTER-FX-SUPPRESSION (todo): `StopAllRcsFx` disables the renderers and `RestoreAllRcsEmissions` restores only modules with an enabled renderer, so a ghost that enters view or leaves FX suppression mid-RCS stays dark until its next RCS event. Every rcs case fails `state-not-modelled` until it is fixed. |
| U3 the hold keeps drift under 0.05 m at full thrust | Render-time drift (read in `LateUpdate` after the write): 0.00000 m on every case; rotation drift 0 for engines, at most 0.32 deg for RCS. The displacement one physics step makes before the write is a dt^2: 0.0574 m for the LV-T45 (143 m/s2), 0.0769 m for the LV-T30 (192 m/s2), 0.051 m for the Hammer, 0.003 m for the ion engine, 0.041 m for the Hammer in the air. Temperatures held within 0.3 K. | The gate is the render-time drift, under 0.001 m; the per-step displacement is logged, never gated (E.2). The write-back after `WaitForFixedUpdate` is the hold method. |
| U4 particle renderers draw in the capture camera; how often additive overlaps clip | Every stock and ReStock particle renderer drew in the dedicated ortho camera (`Legacy Shaders/Particles/Additive`, `KSP/Particles/Additive`, `Additive (Soft)`, the alpha-blended smoke). Clipping: 25 % of the real LV-T45's core pixels (6107 of 24148 px), 64 % of the real Hammer's (35204 of 54580), none on the ion engine and the RCS puffs. Additive renders leave alpha 0 over a cleared target. | Colour and brightness over unsaturated core pixels only (E.3, E.4); coverage from RGB; strips write alpha 255. ARGB32 stays. |
| U5 `GetParticles` reads `KSPParticleEmitter`-driven systems on both sides | Yes: on the RCS puffs and the ion engine (`KSPParticleEmitter` systems) both sides read `GetParticles` equal to `particleCount` (59 and 59 on the ion engine). But the stock legacy flame systems (`fx_exhaustFlame_*`, local space) read 0 particles at every sample while they draw (24148 core px on the LV-T45), and a Waterfall side has no particle system at all. | The plateau signal is the flame coverage for those sides (E.2); particle statistics stay report-only and cover no legacy flame. |
| U6 render cost per FX layer | 512 px tile: 0.16 to 0.20 ms per layer render (flame 0.17 to 0.20, smoke 0.15 to 0.17, body 0.14 to 0.17); the readback, 1.7 to 2.5 ms per render, dominates. 48 sample frames of 6 renders took 1.2 to 1.7 s (25 to 35 ms per frame). A lone orbit engine case took 11.5 to 12.2 s, most of it the plateau wait. | E.8's basis re-measured: capture is cheap, the warm-up is the cost; 10 s per case stays as the margin. |
| U7 Waterfall renderers draw in the capture camera | Yes. Modded LV-T45: 16 `Waterfall/` renderers (12 `Additive (Dynamic)`, three `Additive Directional`, one `Distortion (Dynamic)`), real flame core 17378 px; RAPIER 50 Waterfall renderers, core 24140 px; LV-T30 13, nuclear engine 6, ion engine 3. Every Waterfall engine also carries 1 or 2 `Waterfall/Distortion` renderers. No particle system on a Waterfall side. | The shader-name rule holds; distortion renderers leave the flame layer (E.3); Waterfall sides plateau on coverage (E.2). |
| U8 a world-space smoke trail looks the same on the real and the ghost emitter (no Krakensbane shear) | In the air: yes. Hammer smoke, real vs ghost: the real particles sit on the axis (centroid 0.4 m, 153 of 255 within 200 m), along-axis median 164 m (ghost 90 m), across-axis median 9 m (ghost 4 m): the trails differ in length, not in placement. In orbit (Krakensbane frame velocity 2240 m/s): no. Every stock legacy world-space system on the real side holds a population of particles kilometres from the part (LV-T45 smoke: 3 of 304 within 200 m, across-axis median 10.2 km, centroid 10 km off the axis), while the ghost's stay put (226 of 226 within 200 m, median 2.7 m). Stock hides it: in vacuum the real `fx_smokeTrail_*` renderer is disabled (`enabled` false, no smoke coverage on all four stock legacy engines), while the ghost draws its smoke trail (`fx-far` smoke core 9832 px on the LV-T45, 27120 px on the Hammer). | Framing from near-particle percentiles, never renderer bounds (E.3). Orbit smoke reads `smoke-extra` on every stock legacy engine: new ghost defect GHOST-SMOKE-IN-VACUUM (todo; fixed 2026-11-23, the ghost now runs stock's `SmokeTrailControl` fade from its own altitude). Smoke is judged where stock draws it, in the air cases. |
| U9 a part `Light`'s `cullingMask` reaches the plate's layer | Yes. Stock `spotLight1` mask 0x828001 (layers 0, 15, 17, 23), ReStock 0xFFFFFB37; the plate on layer 0 (the part's first rendered renderer) was lit on 40.8 % of its pixels at luminance 8 or more (real side, both installs), 0 % with the lights off, and the same on layer 15. The seven light parts checked (`spotLight1`, `spotLight3`, `domeLight1`, `navLight1`, `stripLight1`, `groundLight1`, `groundLight2`) carry only spot lights on both installs. Early parity signal: the stock ghost's spot light has intensity 2.0 against the real 1.0 and a warmer colour, plate mean luminance 49.5 against 23.3; on ReStock 26.8 against 23.4. The real colour was still 0.875 grey 4 s after `LightsOn`, so the stock fade may not have finished. | The plate works with a 2 % floor. The point-light control becomes optional (`n/a` when no part has one, E.5). F3 settles past the fade and re-measures before the intensity gap is filed. |
| U10 how far the hue rotation moves max-channel coverage | Every flame tint the spike saw is grey: `_TintColor` (0.537, 0.537, 0.537), (0.779, 0.779, 0.779), (1, 1, 1) on the ion engine and the RCS, (0.5, 0.5, 0.5) on the RAPIER. So the channel rotation is an exact no-op (pass C within the intact A / B noise on every engine). A (0, max, 0) tint gives chromaticity (0, 1) but moves core coverage by -4 % (LV-T45), -3 % (Hammer), -5 % (RAPIER) and -46 % (ion engine, whose blue comes from its particle colours). Noise between two intact 16-sample passes, core at threshold 16: real 0.4 to 5.6 %, ghost 0.3 to 7.5 %. | `ctl-fx-plume-hue` rotates the channels of the broken ghost's rendered flame pixels, which keeps coverage exact (E.5). N = 16 stays: the pass-to-pass noise is well under the 25 % length and 30 % width thresholds. |

Early parity signals, not judged (P8 judges them once built): the ghost's LV-T45 flame core is
about half the real one (12140 against 24148 px) and its nozzle shows no throttle glow in the
strip; the ghost's `JetEngine` draws no flame, which matches stock (the static jet draws none
either); the ghost's air-mode RAPIER flame is a fifth of the real one on stock (6256 against
32426 px), because the real side's trail (`fx_smokeTrail_aeroSpike`) is additive and so counts as
flame here, while the ghost drew an alpha-blended substitute in the smoke layer (fixed 2026-11-23,
todo GHOST-RAPIER-AIR-SMOKE-SUBSTITUTE: with its own trail the ghost reads 38237 px against a real
32550; the smoke core of 0 px on the real RAPIER was that split, not a missing trail);
ReStock's Hammer matches to 0.3 % (68641 against 68867 px), so a matching pair reads as one.
`FlameValueMin`: the envelope at max channel 8 is 10 to 20 % larger than at 16 and the core moves
less; 16 is the starting value.

Answered 2026-11-24: the real world-space particles in orbit drift kilometres away because stock
moves them back by the Krakensbane frame velocity every physics step (45 m at orbital speed, with
drift up to twice that), so the smoke stays where it was emitted; the ghost's was moved by nothing
(todo GHOST-SMOKE-RIDES-ACTIVE-VESSEL). Answered by F3: the stock spot light's plate gap is a
ghost difference, not a fade still running (U9; todo GHOST-LAMP-LIGHT-INTENSITY, fixed
2026-11-23).

### E.13 Ghost fixes after the 2026-11-24 readings (`ghost-fx-8`, flown 2026-11-26: PPS-19a / b / c, readings in the todo entries)

What the sweeps of 2026-11-24 read as real ghost differences, and what the next readings mean:

- RCS (GHOST-RCS-FX-STOCK-RULES). The ghost runs stock's EFFECTS rule. A one-nozzle module is judged
  as before; a block's nozzle power is the recorded mean without the transforms of other variants, so
  `rcsPowerRatio` (recorded mean over the fired nozzles' mean) understates what its puffs run at, and
  the puffs' speed is the node's own curve at the mean (0.8 to 1 of full, or 1). R4 stands.
- Variable nozzles (GHOST-JET-THROTTLE-CLIP). `AdvanceNozzleGlows` brings the petals to the capture's
  time too (they are part of `UpdateNozzleGlows`).
- The Goliath's fan (GHOST-GOLIATH-FAN-STATIC) turns on the ghost at stock's rate; its phase is its
  own, so `transformDiffers` on `FanCone` / `FanBlades` and the top view stay; the spin rule (D.6)
  leaves such a body route's picture unjudged (PARTPARITY-SPIN-PHASE).
- The Caravel's bell (GHOST-NOZZLE-GLOW-EVENT-RAMP) is hot at once, as stock's. The Kickback's 466 px
  was the recorded throttle's 5 % step (ENGINE-THROTTLE-EVENT-STEP).
- Air density (GHOST-JET-AIR-TEMPERATURE, 2026-11-30). Every ghost reader of the air density (the
  engines' thrust share, the smoke trail fade, the reentry FX) takes stock FlightIntegrator's
  temperature, `GetFullTemperature(altitude, offset)` with the sun and latitude offset
  `GetAtmoThermalStats` gives at the ghost's own position (`GhostPlaybackLogic.ReadFullAirTemperature`),
  never the standard atmosphere's `GetTemperature`; on the air sweep's held place that is 299 K, a
  25 K offset, density 0.925 against the standard 1.007.

## Appendix F. P5: baselines, the accepted list and the regression gate (2026-11-23)

Built on branch `part-parity-p5-gate` (rules in section 10, viewer mode in section 8). Every
reading run below flew main's code of 2026-11-22 (`4823e3440`) or, after the branch merged
`origin/main`, the merged code (P8 F1's FX contract and the ghost FX fixes), on both installs,
provisioned from this worktree's Debug DLL and checked against each manifest's `dllHash`. The
real-vs-real control's noise allowance (4.5, todo PARTPARITY-REAL-VS-REAL-ONE-PIXEL) is in every
one of them. `c0afedca` and `206033bd` are the same source but for one C# comment (the IL was not
compared); `36eabc6d` is the merged build. PP-4 `2026-11-22_2302` flew on a sibling session's DLL (`218c795f`: the driver
re-checked the deployed DLL before the lock wait, not after it); it is in no baseline, and reads
`gate=ok` against them.

| Lane | Label | Reading runs (DLL prefix) | Cases | pass / warn / fail |
| --- | --- | --- | --- | --- |
| PP-1 | `pp1` | `2026-11-22_2159` (c0afedca), `_2317` (206033bd); merged check `2026-11-23_0035` (36eabc6d) | 792 | 775 / 14 / 3, 775 / 15 / 2; 775 / 15 / 2 |
| PP-2 | `pp2` | `2026-11-22_2236`, `_2343` (206033bd); merged check `2026-11-23_0058` (36eabc6d) | 1510 | 1462 / 46 / 2, 1461 / 48 / 1; 1461 / 48 / 1 |
| PP-3 | `pp3` | `2026-11-22_2220`, `_2328` (206033bd); merged check `2026-11-23_0046` (36eabc6d) | 174 | 144 / 17 / 13, 146 / 15 / 13; 146 / 18 / 10 |
| PP-4 | `pp4` | `2026-11-22_2359` (206033bd), `2026-11-23_0016` (36eabc6d); merged check `2026-11-23_0115` (36eabc6d) | 240 | 196 / 26 / 18, 199 / 24 / 17; 198 / 26 / 16 |
| PP-5 | `pp5` | `2026-11-22_2157` (c0afedca), `_2315` (206033bd) | 10 | 0 / 10 / 0 both |
| PP-6 | `pp6` | `2026-11-22_2234`, `_2341` (206033bd) | 10 | 0 / 10 / 0 both |

All runs PASS attempt 1, controls ok, complete, recompute 0 mismatches. The merged check runs flew
armed (`gating = true`) on the specs and read `gate=ok`, reds 0, drift 0, unaccepted 0, gone 0:
PP-1 (accepted 3), PP-3 (accepted 69, improved 25), PP-2 (accepted 1) and PP-4 (accepted 66,
improved 22), against baselines holding none of those check runs. The committed baselines are
pinned over all three runs of each armed lane (two pre-merge reading runs and the merged check).

**Tolerances.** A blob measure drifts when it exceeds `hi + max(abs, 0.5 x hi)` of its band,
with `abs` 48 px for the shape blobs and 192 px for the colour blob; an IoU drifts below
`lo - 0.01`. The numbers were picked before the flights and then checked against them, not fitted.
Run-to-run movement of every measure no `noisy` entry covers, between the first two runs of a lane
(`part_parity_baseline.py spread --skip-noisy`, largest mover in brackets):

| Lane | shape blob (real-only / ghost-only) | colour blob | IoU |
| --- | --- | --- | --- |
| PP-1 | 7 / 9 px (`gearfree` side-b) | 94 px (`foldingradsmall` top) | 0.0011 |
| PP-2 | 3 / 6 px (`gearfixed`, `gearfree`) | 120 px (`restock-fueltank-sphere-375-1--blackandwhite`) | 0.0011 |
| PP-3 | 2 / 3 px (`smallgearbay`, `landingleg1`) | 163 px (`liquidenginelv-tx87--tankbutt--stowed--stacked`) | 0.0053 |
| PP-4 | 6 / 3 px (`groundlight1` lit) | 134 px (`liquidengine3.v2--size1--stowed--stacked`) | 0.0081 |

Margins: shape 5x, IoU 1.2x, colour 1.2x. The colour movers are one-pixel rows and seam lines that
come and go, so a rare one can still red a clean run, and three runs cannot rule that out. One did:
the mutation flight's only red not caused by the mutation was `rotor.01--gray`, a 312 px row seen
in 2 of 9 archived PP-1 runs and in none of the three baseline runs (todo
PARTPARITY-ROTOR01-GRAY-EDGE-LINE, accepted on stock). The global colour tolerance was not widened
for it. Evidence that the rest holds, and its limits: each armed lane's three clean runs read
`gate=ok` leave-one-out (two pinned, the third judged) and against the committed baseline, but the
accepted list was written partly from those same runs (the ReStock wheels, the RoveMate seam, the
scanners), so only `2026-11-22_2302` is fully out of sample. Runs of older builds (before
`4823e3440`) red on cases whose ghosts or capture changed since; they were not triaged case by case.

What moves run to run by its nature is covered by `noisy` entries, which waive the picture drift
of that case and nothing else: the twelve sun trackers (the sun's direction changes per run; over
the current build's clean runs up to 2360 px of colour and 0.37 of IoU on PP-4), the running
orbital scanners (spin phase), the LV-1 stacked shroud (z-fight), the KE-1 rods (37 to 522 px), the
ReStock wheels' free-fall droop (`roverwheel1` colour 16556 to 27694 px), the stock EM-16 row above
and the owner-accepted colour residuals. A picture regression on one of those cases is NOT caught
by the gate; a missing, extra or hidden mesh, a skin mismatch, a state flag or a blank ghost on any of them is.

**A wildcard accepts pictures only.** `measure = "*"` first covered every group, so such an entry
also waived a missing mesh: with a rendered missing mesh injected into every case of one run per
lane, 45 of 2716 cases did not red (PP-2 11, PP-3 13, PP-4 21). It now covers `shape-blob`,
`color-blob` and `iou` only, and all 2716 red (`test_no_committed_entry_hides_a_missing_mesh`).

**What the review found (all fixed before the PR; no flight, proved over the archived sidecars).**

- A slot copy's sweep names its profile `stock-minimal-2`, so a clean armed run there read
  `no-baseline`. The spec's `instanceProfile` now decides, else the name without the copy suffix.
- A setup fault on a baselined case was only a note, and the ghost builder runs inside the guard
  that records `crashed`: a sweep whose every case crashed read PASS. `crashed` now reds; any other
  new fault is `unmeasured`, which makes the armed row INVALID(parity-incomplete).
- A case that reads `reference` (a Waterfall FX case, E.6) is never gated; one whose baseline was
  judged and that now reads `reference` is `unmeasured`. FX findings over their fail line (groups
  `fx:<measure>` and `fx:structure`) red unless an entry names them, and a body fail never hides
  them.
- FX after the per-entry cap (merge of #2802, 2026-11-23). The gate reads a case's FX fails from its
  judgement (`CaseVerdict.fx`), where a fail the split-half rule caps is `warn`, never from the reason
  text, which still prints it; a body fail the old whole-case cap held at `warn` is gated like any
  other. A judged entry that reads `skipped` (two weak cores), and an FX check that did not run
  (`fx-structure-not-measured`, `fx-nozzle-not-measured`, `fx-no-real-effect`), is `unmeasured` on a
  baselined case (`fx_unmeasured`), unless the baseline's runs show the same token (its optional
  `fxUnmeasured` list): then, and on a new case, it is the note `fx-unmeasured`. A skip needs the real
  core weak too, so a baselined one hides no lost plume. Three points were left to settle before any
  FX lane was armed (no band for an FX fail, plate cases `unmeasured` against their own baseline, a
  layer empty on both sides judged `pass`): settled 2026-11-24, "PP-7 armed" below.
- A missing view or route, a null measure, an unmeasured structure or a capture that threw was
  skipped. Each is `unmeasured` now.
- A ghost renderer that exists but is disabled, a ghost that was not built and a state the ghost did
  not play were invisible on the noisy cases. `renderedDiffers` (groups `hidden` and `drawn`),
  `ghost-not-built*` and `state-not-*` red now whatever the verdict, and a noisy case whose IoU falls
  under half its band's low end reds too. Since 2026-12-28 a `renderedDiffers` entry with a
  `nonVisual` reason is left out, except a plume mesh the ghost draws and the real part does not:
  an engine that is off keeps its Waterfall plume mesh switched on and invisible, the ghost
  switches it off.

Known to pass still (re-review): a state case whose ghost stays stowed while its read-back claims
`applied` and no flag is raised, where the picture cannot tell: 9 of 134 PP-3 and 18 of 179 PP-4
cases (both scanners, one claw, and lit cases whose lit / unlit difference is inside tolerance).

None of the seventeen clean runs of the six lanes carries any of these except the five
stowed chutes (`drawn`) and the nine lit cases (`state-not-modelled`), which are accepted by name.

**Accepted list** (`harness/partparity/accepted.toml`, 72 entries, 41 of them `noisy`, each with
its todo id; as pinned by P5): 18 for the 9 lit cases stock draws no light on
(PARTPARITY-STOCK-INVISIBLE-LIGHT-READBACK, two `flag:` entries each), 16 under
GHOST-PARITY-RESIDUALS-2026-11-22 (the four cosmetic colour residuals and 12 ReStock wheel cases
under the suspension-droop ruling it records), 12 sun trackers (PARTPARITY-SUN-TRACKER-RESIDUAL), 5
KE-1 cases (PARTPARITY-KE1-STRUT-ROLL, new), 5 stowed chutes (`drawn`,
PARTPARITY-STOWED-CANOPY-RENDERED, new), 5 small state residuals
(PARTPARITY-STATE-SWEEP-FINDINGS-2026-11-22), 4 Waterfall-lit lamps
(GHOST-WATERFALL-LIGHT-FX-MISSING), 2 scanners (PARTPARITY-SPIN-PHASE, new), 2 LV-1 shrouds
(PARTPARITY-LV1-SHROUD-ZFIGHT), 1 open-top fairing (GHOST-FAIRING-OPEN-TOP-SEAM, a warn today), 1
RoveMate seam (PARTPARITY-ROVERBODY-WHITE-TOP-SEAM, new) and 1 stock EM-16 row
(PARTPARITY-ROTOR01-GRAY-EDGE-LINE, new). One entry since, 73 in all (42 `noisy`): the truss edge row
(PARTPARITY-TRUSSPIECE-BLANKETS-EDGE-LINE), from PP-2's armed flight `2026-11-23_1846`. Five since for PP-7
(78 in all, 46 `noisy`; "PP-7 armed" below). Some matched nothing in any clean current-build run:
owner-ruled residuals that did not recur, and cases listed because their family moves (wheels,
three sun trackers, KE-1). Every fail of every baseline run is covered (the writer refuses
otherwise); every warn is listed in todo PARTPARITY-P5-WARN-CENSUS.

**Kinds** (2026-11-24). Every entry names what it is, in `kind`, read by the page (E.7, "Page states")
and by nothing else: no red, note, drift or verdict moves with it. `ruled`: the owner ruled on it by
name and its todo records the ruling (16 entries, GHOST-PARITY-RESIDUALS-2026-11-22; the parser asks
for "owner ruling" in the reason). `accepted`: a known cause that is not the ghost's (41: sun trackers,
lights stock does not show, spin phase, the LV-1 z-fight, the three edge rows, the four Waterfall lamps,
which no ruling names). `defect`: a real or unexplained difference, red on the page (16: the small
deploy and colour residuals, the open-top fairing, the KE-1 rods, the stowed canopies). An entry
without a kind reads as a defect. Re-judged over the 54 archived PP-1 to PP-6 sweeps with the
committed files, the gate's reds, notes and unmeasured list are identical before and after (the
mutation run `2026-11-23_0607` 27 reds, every clean run 0); a rendered missing, extra or hidden mesh
injected into each of 5472 cases of their newest runs is never shown as anything but a fail.

**Armed:** PP-1, PP-2, PP-3, PP-4 (`gating = true`, roster `PARTPARITY_ARMED_SPECS`) and, of the
effects lanes, PP-7 alone ("PP-7 armed" below), and the P7 motion lanes PP-14 / PP-15 (2026-12-04,
Appendix H.3). **Report-only:** PP-5 and PP-6 (their `pp5mo` / `pp6mo` motion labels too), and the effects
lanes PP-8 to PP-10. A canopy follows the airflow, so every picture measure of a chute case moves run to
run (PP-5: colour blob moves up to 5012 px, IoU 0.26; PP-6: 6768 px, 0.21) and no band holds; the
canopy cap of D.4 keeps them at warn, which only the viewer can judge. Their baselines are
committed for `--pinned` reading.

**Mutation proof.** A local, uncommitted line in `GhostVisualBuilder.AddPartVisuals` skipped renderer 0
of every `radialDecoupler*` ghost (DLL prefix 3f6af586, both installs). Armed PP-1
`2026-11-23_0607`: PARSEK-FAIL(part-parity), attempt 1, controls ok, 28 reds: 27 on
`radialdecoupler`, `radialdecoupler1-2` and `radialdecoupler2` (3 `missing-rendered`, 24 drift) and
the `rotor.01--gray` row above. Re-judged with the final rules and list: 27 reds, those three cases
only. The line was reverted (empty diff against HEAD) and the DLL rebuilt; the mutated DLL stayed on
both installs until the next session re-provisioned them.

### PP-7 armed (2026-11-24, flown 2026-11-27)

Owner ruling 2026-11-24: fix the three blockers above, then arm PP-7 (stock orbit FX) alone of the
effects lanes, after two clean runs. Built on branch `pp7-arm`, flown on its successor
`claude/project-thread-0fwpkz` over main with #2836, #2837, #2839, #2845 and #2849.

What changed in the gate (section 10, "FX cases"; E.4, "Split halves in every case"):
- A plate case owes its one view, `plate`, and its `colorBlobPx` drifts like any other.
- A layer drawn on neither side reads `empty`; a baselined case whose baseline drew it is
  `unmeasured`. PP-7 holds 648 empty smoke entries (vacuum), the same in every run.
- FX bands: the baseline keeps, per judged entry (`<route>:<view>:<layer>`) and compare key, the
  band of the raw values over its runs when some run read half the fail line or more. A standing
  numeric FX fail is a `near-line-fail` note inside its band and a `drift` red past it.
- The split-half rule holds in every case, matched by compare value, and a missing effect is never
  held by an unsettled entry.
- A clean-context review found six ways the gate passed what it should not (a missing effect held
  at `warn`, a compare value gone null, a far fail the cap hid, a new smoke layer, among them); each
  reds or is `unmeasured` now, with a cell.

Accepted for PP-7 (five entries): the RCS blocks' mean-power puffs (RCS-PER-NOZZLE-RECORDING,
owner ruling R4; `color-blob` on `rcsBlock.v2`, `fx:colour` noisy, and `fx:cross-section` /
`fx:direction` noisy on `RCSblock.01.small`; kind `defect`, so the page keeps them red) and the
Spark's stray particle (`fx:origin`, noisy, PARTPARITY-SPARK-FLAME-ORIGIN, kind `accepted`). The
four noisy ones matched nothing in either pinning run; they are kept because each failed in one
run of two before.

**Baseline** `pp7` (stock-minimal): `2026-11-27_2025` and `_2042`, both PASS attempt 1 (999 s and
987 s wall) on one build (automation DLL sha256 prefix d25ecb80), each `gate=ok` against the
provisional section it replaced (pinned from `2026-11-24_0735` alone). 128 cases, 23 with FX
bands; each run: 8 accepted fails, 1 FX entry the runs could not judge
(`size1p5.tank.05` burn-full smoke). The writer warned of 7 bands that sit past their fail line,
the worst `rcsblock.01.small` start cross-section (1.34 lines) and `microengine.v2` burn-low far
length (1.23).

Run to run (`spread`): no real-only or ghost-only blob pixel; `colorBlobPx` max 100
(`rcsBlock.v2` side-b), p99 14; IoU max change 0.0007. Of 3950 FX measures, 52 moved more than
half a fail line and 8 more than one, the most `memlander--default--rcs-fire--7a095970` direction (1.63
lines) and the Spark's origin (1.39).

Re-judged with this build: the nine PP-1 / PP-3 / PP-4 runs the baseline lists and PP-2's
`2026-11-27_1813` / `_1829` read `gate=ok`; the mutation run `2026-11-23_0607` reds (3 unaccepted
`missing-rendered` and 24 drifts on the three radial decouplers). The two earlier PP-7 sweeps red
one case each against the provisional section and none against this one: `2026-11-24_2120`
(`liquidEngine2-2.v2` doublebell burn-low, side-a direction 10.87 deg) and `2026-11-27_1725` (the
#2837 build, `omsEngine` burn-low far length 1.467).

**Mutation proof.** A local, uncommitted block at the end of `EngineFxBuilder.TryBuildEngineFX`
moved every top-level ghost emitter of `toroidalAerospike` 0.5 m sideways (2 per build, logged
six times; DLL prefix 39691154). Armed PP-7 `2026-11-27_2100`: PARSEK-FAIL(part-parity), 981 s,
12 drifts, all on `toroidalaerospike--default--burn-full--9ff6c660` and `--burn-low--f6013965`:
on each, lateral offset on side-a (-80 px) and far (-27 px full, -67 px low) and cross-section
offset about 0.84 (8.4 lines) on bottom, on both routes. Nothing else red. The block was reverted,
the DLL rebuilt and re-provisioned (no mutation marker in the automation DLL, prefix 72c76c79).

Known soft spots: a plume cut to 0.6 to 0.7 of its length passes silently on 1 or 2 of the 74
plume cases, whose length band is wide. And since the split-half rule reads the ghost's halves
too, a ghost that flickers between its two halves has its fails held at `warn` and reads
`unmeasured` only past 1.75 times its limit; a large flicker usually unsettles the entry anyway.

## Appendix G. P9 plan: effects Parsek builds itself (rev 1, 2026-11-26)

Status: BUILT, flown but for one part (FXC-1, SPL-1 and PP-12 green, FXC-2 not made). The text is the
plan; the "as built" notes in G.7 and G.10 say what was built. The owner (2026-11-26) asked for the parity comparison to
cover the effects Parsek draws itself, explosions and reentry fire first: "I would like if they
looked like stock". P8 (Appendix E) compares a part's OWN EFFECTS (plumes, smoke, RCS, heat clips,
lamps). P9 compares what Parsek builds, substitutes or triggers on a ghost when stock would draw
something else: explosions, part puffs, launch dust, reentry fire and glow, and the stock effects a
ghost does not draw at all. It takes over E.1's exclusions `fx-reentry-camera`, `fx-blackbody` and
`fx-ablator-char` and E.9's later piece R1 (the reentry reference lane), here lane FXC-1 (the lane
id `R1` is taken: `harness/scenarios/R1-rewind-loop-flown.toml`).

Sources. Stock: the full decompile of the harness install's `Assembly-CSharp.dll` in
`<umbrella>/logs/decompile/2026-10-26_full/` (`FXMonger`, `Part.explode`, `ModuleSurfaceFX`,
`SurfaceFX`, `FXCamera`, `ModuleDecouple` / `ModuleDecouplerBase`, `PartBuoyancy`, `KerbalEVA`) and
`p8-plan/AerodynamicsFX.cs`; `Physics.cfg` and the ModuleManager caches of the three harness
installs. Parsek: `origin/main` 3ae94db1c. Coordination: another session is changing the floating
origin registration of these same effects (todo GHOST-TRANSIENT-FX-RIDE-ACTIVE-VESSEL, files in
`Source/Parsek/Ghost/`, branch `ghost-fx-9`). That change makes the reentry fire, the launch dust,
the part puff and the built fallback explosion follow `FloatingOrigin.setOffset` (the shift only,
stock's rule for plain systems); the flight-scene explosion stays stock's FXMonger prefab, which
stock itself moves only while the active vessel's radar altitude is under
`FloatingOrigin.altToStopMovingExplosions` (10 km), as for a real explosion. P9 edits nothing under
`Source/Parsek/Ghost/` until that lands (piece X2, G.7), and every finding below that reads
world-space particles is to be re-read on that build.

### G.1 Inventory

Every effect a ghost draws that is not the stock part's own EFFECTS, with what stock draws in the
same situation. The sound of rows 1 and 2 is stock's own, turned down to the Ghost audio setting in the
frame it starts (`GhostExplosionVolume`, 2026-12-28). Stock's `VolumeController` on that effect, which would
set the volume again one frame later, is disabled there; a blast a real part shares is not touched. Rows 1 to 8 are as read on 2026-11-26, before the fixes Y1 to Y5 and Y7: G.8 and the
"as built" notes in G.7 say what a ghost draws now.

| # | Ghost effect | Built / triggered at | When the ghost draws it | Stock in the same situation | Differs (from reading) |
| --- | --- | --- | --- | --- | --- |
| 1 | Vessel end explosion (flight) | `GhostPlaybackEngine.PlayDestroyedExplosion` (`SpawnDestroy.cs`) -> `GhostPlaybackLogic.TryTriggerStockExplosionFxOrCustom` -> stock `FXMonger.Explode(null, pos, power)` | a recording with a Destroyed ending reaches its end, at the clearance-checked anchor (`TryResolveExplosionAnchorPosition`); `power = Clamp01(vesselLength / 20)` (`GhostAudioPresets.VesselLengthPowerDivisor`) | each part dies on its own impact: `Part.explode()` -> `FXMonger.Explode(part, part position, explosionPotential + speed term)`; blasts within 10 m (`minDistanceFromOtherBlasts`) merge (power summed, position power-weighted); `LateUpdate` instantiates `explosions[(int)(Clamp01(power) * (n - 1))]` with `up = FlightGlobals.upAxis` | the same prefab family, but one blast whose power comes from the ghost's length, where stock makes one blast per merged cluster of parts from their `explosionPotential` |
| 2 | Destroyed part (flight) | `GhostPlaybackLogic.PlayPartDestroyedFxAtPart` (`PartEvents.cs`) -> `FXMonger.Explode` at the ghost part | a recorded `Destroyed` part event, when FXMonger is live and the pause menu is closed | `Part.explode()` as row 1 | `ResolvePartExplosionPower` (`PartEvents.cs:863`) takes the prefab's `explosionPotential` only; stock adds 0.12 or 0.25 keyed on the ACTIVE vessel's surface speed (`FlightGlobals.ship_srfSpeed`; the decompiled branch order is mangled) |
| 3 | Custom explosion | `GhostVisualBuilder.SpawnExplosionFx` (`TransientFx.cs:380`): additive fireball (200 to 300 particles, sized by vessel length, gravity 0.15, noise) + alpha-blended smoke child, destroyed after 5 s | always in the Space Center scene (`ParsekKSC.cs:2245`: FXMonger lives in FLIGHT only); in flight when the pause menu is open or `FXMonger.Explode` failed | none in the Space Center (stock simulates no vessel there); the look to match is the FXMonger prefab of the same power | a hand-built fireball, never compared with the prefab it stands in for |
| 4 | Part puff (DELETED 2026-11-28, branch `p9-rig-capture`: Y2 and Y4 left it with no caller, so `SpawnPartPuffFx` / `SpawnPartPuffAtPart` and their smoke and spark builders were removed; the row records what it was) | `GhostVisualBuilder.SpawnPartPuffFx` (`TransientFx.cs:113`): alpha smoke burst + additive sparks, sized by the part's first renderer (`bounds.size.magnitude * 0.5`), destroyed after 3 s | (a) every recorded `Decoupled` event, on the joint CHILD (`ApplyDecoupledPartEvent`, `PartEvents.cs:636`; the recorder writes it for the child of any joint break, `FlightRecorder.RecordJointBreakDecoupledEvent`, `FlightRecorder.PartEvents.cs:475`); (b) a destroyed part when FXMonger is not live, failed, or the pause menu is open | (a) a decoupler that fires bursts its `decouple` FXGroup (`ModuleDecouplerBase.fxGroupName`, `FXGroup.Burst`): the legacy `fx_gasBurst_white` plus `sound_decoupler_fire`, on the decoupler part (30 parts on stock-minimal); any other joint break draws nothing; (b) the FXMonger prefab of row 2 | (a) smoke and sparks at the child where stock shows a white gas burst at the decoupler, and a puff on breaks stock draws nothing for; (b) a puff where stock shows an explosion |
| 5 | Launch dust | `GhostVisualBuilder.TryBuildLaunchDust` (`TransientFx.cs:509`), driven by `GhostPlaybackEngine.UpdateLaunchDust` (`ReentryFx.cs:179`) | any engine lit and the ghost ROOT within 40 m above a ground altitude latched once from the first trajectory point with a finite `recordedGroundClearance`; intensity `min(1, sum of engine powers * (1 - agl / 40))`; one additive particle disc (radius 4 m) at the ghost root | `ModuleSurfaceFX` per engine (39 parts on stock-minimal, 53 on modded-compat and modded-restock): a raycast from the thrust transform along its forward, up to `maxDistance` (50 m default); `ScaledFX = thrust / maxThrust * fxMax * (1 - d / maxDistance)^falloff`; a `SurfaceFX` prefab (cloud and dust systems) at the HIT POINT on terrain, a water prefab (wake) over the ocean, and on a collider tagged `LaunchpadFX` no dust but the pad's own FX | see G.8: placement, plane, shader, surface type, ground reference |
| 6 | Reentry fire | `GhostVisualBuilder.TryBuildReentryFx` (`HeatAndReentryFx.cs:582`): mesh-surface additive particles (world space, 0.1 to 0.35 s) + an additive shell redrawn 4 times behind the ghost with `Graphics.DrawMesh` | `ComputeReentryIntensity` (`HeatAndReentryFx.cs:1083`) above 0.02, from the ghost's surface speed, `body.GetDensity` at its altitude and Mach | `AerodynamicsFX`, from the ACTIVE vessel's conditions but drawn on whatever the camera sees near it (below): `FxScalar = min(1, (0.5 d' v^3.5 - p0) / (5 p0))`, `p0 = 8e6`, `d' = 0.0091 rho^0.5 + 0.09 rho^2` (faded toward 0 below rho 0.0015); colour and length blend from condensation (white) to plasma (orange) by `state = InverseLerp(2.5, 3.75, Mach)`; in air thinner than 0.25 kg/m3 the condensation share fades (`FxScalar *= Lerp(a, 1, state)`, `a = (rho - 0.0875) / 0.1625`, 0 below 0.0875), so there stock too is dark below Mach 2.5; drawn by `FXCamera`, a camera parented to the flight camera that re-renders what it sees with replacement shaders extruded along the active vessel's -velocity, so a staged booster or any other part in view near the camera wears the same fire, plus an `fxLight` lighting the vessel | the intensity curve is not stock's (G.8); no light |
| 7 | Reentry glow | Layer A of the same build (`CollectReentryGlowMaterials`, `ReentryFx.cs` `DriveReentryLayers`): every non-heat-managed material's emissive pushed toward a hot colour above `ReentryLayerAThreshold` | the same intensity | blackbody glow of every hot part of ANY loaded vessel: `_TemperatureColor` from `PhysicsGlobals.GetBlackBodyRadiation(skinTemperature)` above about 798 K, per part, from its own heating history | intensity-driven and uniform over the ghost, where stock is per part and lags the heating |
| 8 | Ablator char | `GhostPlaybackLogic.ApplyColorChangerCharState` from the same intensity | the same intensity | `ModuleAblator`'s char colour changer from the ablator's own state (8 parts on stock-minimal, 12 modded) | intensity-driven, not ablation-driven |
| 9 | Condensation (built 2026-11-28, Y1) | `GhostAeroFx`, G.7 "Condensation as built" | fast flight in dense air, by stock's own rule | `AerodynamicsFX` with `state < 1`: white condensation streaks whenever `FxScalar > 0` in air denser than 0.0875 kg/m3 (full strength above 0.25), on the active vessel | per ghost, from the ghost's own speed; stock uses the active vessel's |
| 10 | Water splash (built 2026-11-28, Y6) | `GhostPlaybackEngine.Splash.cs`, G.10 | a ghost part enters water in the flight scene; none at the Space Center and none on rails warp (owner ruling 2026-11-28); at most 8 per frame | `PartBuoyancy` calls `FXMonger.Splash` when a part enters water, sized by speed and part size | the same stock effect, G.10 |
| 11 | EVA jetpack puff | `GhostVisualBuilder.TryBuildEvaJetpackPlume` (`TransientFx.cs`): one local-space additive puff behind the pack, 300/s, 0.08 to 0.1 m, 0.2 s, alpha 0.7, plus a burst of 8 particles on each fresh thrust start (GHOST-EVA-JETPACK-PUFFS-INVISIBLE) | a recorded jetpack event (a thrust run of at least 0.2 s of game time, owner ruling 2026-12-20; shorter taps are not recorded) | `KerbalEVA`'s 12 thruster FXGroups (pitch, yaw, roll, x, y, z, each sign) latch every Update with the input, visual power 0.2 to 0.9 scaling each emitter's prefab size and lifetime; the prefab's 18 `fx_gasJet_*` emitters (15 groups) are 0.08 to 0.1 m, 0.2 s, 150/s, local space (H37 `S4 stock kerbal FX`, 2026-12-20) | one puff for every direction (rate set to two jets' worth); size, lifetime and rate match stock's emitters; the alpha and colour are Parsek's own (stock's jet material not measured) |
| 12 | Broken wheel | `PartEventType.WheelBroken` / `WheelRepaired`, `GhostPlaybackLogic.PartEvents.cs` | a wheel broke or was repaired in the recording (owner ruling 2026-11-07) | `ModuleWheelDamage` hides the intact wheel and shows the part's broken one | the same swap |

Not in P9: a replayed flag is a real stock `FlagSite` vessel (`GhostVisualBuilder.SpawnFlagVessel`,
`ReplayedFlagCatchUp`), so stock draws it; the part's own EFFECTS, its heat clip and its lamps are
P8; row 11 is listed for completeness and planned later (G.7, X9), because a kerbal is not a part
case and the jetpack is another session's open work (todo EVA-JETPACK-LIVE-LANES-2026-11-23).

Camera dependence, stock side. Only rows 6 and 9 depend on the flight camera. Rev 1 said stock
draws them on the active vessel only; the owner doubted it (2026-11-26) and the decompile agrees
with him. `AerodynamicsFX` takes ONE set of conditions, the active vessel's (surface velocity,
`atmDensity`, `mach`, read in its `Update`), and hands them to `FXCamera` as global shader values
(`_LightDirection0` = the effect direction, `_FXColor`, `_FxLength`, ...). `FXCamera` is a second
camera parented to `FlightCamera.fetch.mainCamera`, with the flight camera's field of view and a far
clip of at least its prefab value (300 m by the field default) or the camera distance plus the
vessel bounds, and it re-renders what it sees through replacement shaders keyed on `RenderType`.
Its occlusion map is an ortho depth camera on layer 0 (`cullingMask = 1`), centred on the camera
pivot and sized to the camera distance (at least the active vessel's size). Nothing in either
class names a vessel. So the fire is drawn on every opaque object that camera renders near the
camera:
- the active vessel;
- a booster staged during entry;
- debris;
- any other loaded vessel in view;
all with the active vessel's direction and strength. A vessel reentering while the active vessel
is slow shows none, and so does one beyond the camera's reach (X0 U8 measures both). So the part
sweep's capture camera (D4) never sees the effect. A stock reentry is photographed from the
flight camera, with the real vessel active or beside the active vessel. Rows 1, 2, 4, 5, 7, 8 and 10 are ordinary scene objects or materials of any loaded
vessel: FXMonger prefabs are instantiated unparented in world space, `SurfaceFX` registers its
systems with `FloatingOrigin`, blackbody and char are part materials. The rig camera sees those.

### G.2 How each is compared

P8's rules hold: C# measures from the 8-bit tiles it writes, Python decides and recomputes, every
constant in `PartParityFxRules` with its Python mirror, stochastic effects compared as accumulated
coverage and colour with split halves, broken-ghost controls against an intact ghost. Three things
are new: a burst lasts 1 to 5 s and cannot be held, so it is sampled in time bins over repeated
trials; a few stock effects exist only in front of the flight camera on the active vessel; and a
vessel-scale crash, reentry or launch is a flight, not a part case.

| Effect (G.1 row) | Kind | Real side | Ghost side | Why |
| --- | --- | --- | --- | --- |
| part explosion (2) | rig, burst | held lone part, `part.explode()` | event route: the snapshot plus the polled `Destroyed` event, applied by production's part-event code | both sides call FXMonger; the rig proves the power, place and time, and guards the path |
| vessel end explosion (1) | rig, burst | held stack of 1, 3 or 6 parts, every part's `explode()` in one frame (they merge as in a crash) | the stack's ghost with a Destroyed ending: production's end-explosion power and anchor | the length rule against stock's merge of part potentials, held still |
| custom explosion (3), puff fallback (4b) | rig, burst, instrument only | `FXMonger.Explode(null, pos, p)` at a free slot, no vessel | `SpawnExplosionFx(pos, L)` with `p = Clamp01(L / 20)`; `SpawnPartPuffFx` against the prefab of the part's potential | compares the stand-ins with what they stand in for; no part needed |
| decouple puff (4a) | rig, burst | held decoupler in the `stacked` context (a neighbour below), `Decouple` KSPEvent: the gas burst | event route: the polled `Decoupled` event on the joint child | the white burst against the puff, and its place |
| joint break puff (4a) | rig, burst | held 2-part case, the joint broken directly (`Part.decouple()` on a non-decoupler) | the same event | stock draws nothing; the ghost's puff must read `fx-extra` until fixed |
| launch dust (5) | rig, steady | engine held nose up, nozzle down, at h above terrain or water near KSC in the new context `ground` (F7's held surface slot), burning on the independent throttle under the propellant cheat (E.2) | event route: the burning engine's ghost, with the dust driven from a one-point trajectory stub (ground reference = the terrain altitude under the slot) | `SurfaceFX` and the ghost disc both reach a plateau in seconds, so P8's warm-up and plateau rule applies |
| pad launch dust (5, `LaunchpadFX`) | flight | a launch from the pad | its replay | the pad's own FX belongs to the pad facility, which a held case may not reach (X0 U4) |
| reentry fire, glow, char, condensation (6 to 9) | flight | the real probe reentering as the ACTIVE vessel, flight camera | its ghost replayed in watch mode at the same UT and camera pose, the active vessel parked in orbit | stock draws it from the active vessel's conditions through the flight camera, onto what is in view near it |
| vessel crash (1, 2) | flight | a real crash on terrain | its replay | the stock cascade of part blasts over the impact cannot be staged with held parts |
| splash (10) | flight | the reentry probe's splashdown | its replay | water entry at speed |

#### G.2.1 Burst cases (rig)

- Hosts and context. The `air` context of F7 (pad host `b1-pad-craft`, `host-not-at-pad`, slots
  1600 m above sea level, held). The active vessel is the pad host at rest, so stock's speed term
  is 0 on the real side and the ghost side is comparable; the speed term itself is a pure check
  (G.8 item 2).
- Origin. The air context's active vessel is the pad host on the ground, under the 10 km line, so
  stock moves FXMonger's prefabs with the origin on both sides alike; a burst case never runs in the
  orbit context, where stock stops moving them.
- Separation. FXMonger merges any two blasts within 10 m, and a P8 ghost sits at its real part's
  pose. So a burst case's ghost is placed at its own slot at least 20 m from every real source
  (a new slot pair rule in the burst driver), and each side is photographed from its own pose
  relative to its own source point (the views and framing are the same; only the origin differs).
- Trigger. Real and ghost fire in the same frame (the real call and the ghost's event apply in one
  `Update`, so FXMonger's `LateUpdate` instantiates both prefabs in that frame). Time t = 0 is
  that frame; every capture frame records its own t.
- Trials. N trials per case (default 4): the four slots of a wave fire one trial each in the same
  frame (each pair 40 m from the next), so one spawn, settle and teardown serves the case. Split
  halves are trials 1 and 3 against 2 and 4, independent draws, not alternate frames.
  `ctl-burst-real-vs-real` flies 8 (`BurstRealVsRealTrials`, the same line, centred), so each of
  its two real sides averages four blasts, as a real case's side does (G.7 "Burst and dust
  controls", flight `_1922`).
- Sampling. Every frame from t = 0 to the burst window (default 4 s; 2 s for a decouple burst), each
  view and layer rendered for each side (about 8 renders, 20 to 30 ms a frame, E.8), accumulated
  into time bins (default 0.25 s): a bin's tile is the E.4 tile over every frame of every trial
  in it. The atlas has one column per view and bin.
- Attribution. The explosion objects are not children of either side. Each frame the driver reads
  FXMonger's live `explosionObjects` (the reflection `GhostVisualBuilder.ResolveFxMongerExplosionObjects`
  already holds) and tags every new one to the nearest source within 10 m; the custom explosion
  and the puff are tagged from the GameObject they return (the puff's is dropped by
  `SpawnPartPuffAtPart` today: X2 records it). Each side's render hides every untagged and
  other-side effect object as well as P8's hide-all set.
- The ghost's event. A rig part case builds its event route from the recorder's pollers
  (`PartParityStateDriver`), and none of them writes `Destroyed` or `Decoupled`: production writes
  `Decoupled` from `onPartJointBreak` (`FlightRecorder.RecordJointBreakDecoupledEvent`,
  `BackgroundRecorder.GameEventHandlers.cs`) and `Destroyed` from `onPartDie` through
  `FlightRecorder.ClassifyPartDeath`. So X4 subscribes those two GameEvents for its case vessels and
  builds the event with the recorder's own code: the `PartEvent` construction of
  `RecordJointBreakDecoupledEvent` and of the part-die handler, extracted by X2 as `internal static`
  builders (pid, part name, UT in; the event out) that the recorders then call, with a source pin
  as E.2's `PartParityFxRecorderPinTests` so the two cannot drift. Stock fires `onPartJointBreak`
  inside `Decouple` and `onPartDie` inside `explode`, so the ghost's event is applied in the same
  frame as the real trigger, before FXMonger's `LateUpdate`.
- Schedule (deterministic). Per side, the list of blasts: frame, position relative to the source,
  power, and the prefab name (which gives the index). Real from the tagged objects; ghost from the
  same tagging plus X2's read-only record of the power Parsek passed.

#### G.2.2 Dust cases (rig)

Context `ground`: F7's held surface slots (`PartParityHeldSlot`) at a height h above the terrain
under the slot, sized from each part's own `ModuleSurfaceFX.maxDistance` (10 to 100 m on
stock-minimal: 14 parts at 50, 11 at 30, the rest 10, 20, 25, 40, 75, 80 or 100): h = 0.2 and 0.7
of it over terrain and 0.4 of it over the ocean east of KSC, so stock's raycast always reaches the
surface and a `dust-no-stock-hit` is a real setup fault. Each case
is one engine with `ModuleSurfaceFX` (the same family predicate as the module list, logged),
nozzle down, `burn-full` as E.2 (cheat, independent throttle, hold, temperature write-back);
air-breathing engines spool as in F7. The stock side's raycast result (surface type, hit point,
distance, `ScaledFX`) is read from the module each sample and written to the sidecar. The ghost's
dust needs a trajectory and a ground reference a part case has not got: X2 extracts the frame body
of `UpdateLaunchDust` as an engine-owned static that takes the ground reference and the altitude,
and the driver feeds it the slot's terrain altitude and the case altitude. Layers: a new `dust`
layer holds the `SurfaceFX` prefab's renderers (classified by their owning `SurfaceFX`) and the
ghost's `ParsekLaunchDust`; the engine's own plume stays in `flame` / `smoke` and is not judged
here (P8 judges it). Views: `dust-side` (horizontal, across the slot line), `dust-top` (straight
down on the footprint) and `dust-far`. The axis for the E.4 measures is the surface normal through
the stock hit point, so origin and lateral offset measure where the dust sits against where stock
puts it.

#### G.2.3 Flight lanes (record, rewind, replay at the same UT and camera)

The pattern is the throwaway SMK rig of GHOST-SMOKE-RIDES-ACTIVE-VESSEL (`SrbSmokeRig`, kept in
`<umbrella>/logs/flights/srb-smoke/rig/`): an ordinary flight recorded by the real recorder,
photographed at UT marks, `InvokeRewindToLaunch`, then the ghost photographed at the same UTs from
the same pose. Real and ghost occupy the same place at the same UT, so the sky, the planet and the
sun match frame for frame and a frame difference shows only the vessel and its effects. P9 builds
the committed form of that rig (X8): a `MissionMark`-driven component with named marks, poses and
toggles, in `Source/Parsek/InGameTests/` or `TestCommands/`, never in `Ghost/`.

- FXC-1, reentry and splash (stock-minimal). A probe with a heat shield and a chute on a steep
  Kerbin reentry from a parked orbit (the `B4-reentry-splashdown` craft, or the fixture
  `graze-low-probe-stack`, decided by X0 U7). Marks at fixed UTs chosen from the reading flight's
  Mach and density trace: one above the atmosphere (75 km, no effect on either side), Mach 2.0
  (condensation only where the air is dense enough), 2.5, 3.0, 3.75 (full plasma), peak heating,
  Mach 1.5 on the way down, and the splash. The craft drops a stage during entry, so the real
  side also shows stock's fire on a booster that is not the active vessel, against that booster's
  ghost. Camera: the flight camera at a fixed pose relative to the
  vessel (side-on, across the velocity, at k vessel lengths; and one rear-quarter view), camera
  shake off (X0 U6). At each mark, eight consecutive frames (the distribution over about 0.15 s,
  little change in Mach) and, per side, two isolation frames: real with `AerodynamicsFX`'s cameras
  off for one frame (body plus blackbody), then with blackbody also off
  (`part.blackBodyRadiationAlphaMult = 0` on every part, restored) for the body alone; ghost with
  the fire particles and the shell off, then with Layer A cold (X2's seam). The differences give
  three layers per side: `aero` (stock streaks against the ghost's fire and shell), `glow`
  (blackbody against Layer A) and `body` (char included). Pixels are read in C# from the
  composited frame (`ScreenCapture.CaptureScreenshotAsTexture` after `WaitForEndOfFrame`), since
  `FXCamera` composites over the main camera. The rewind strips the recorded vessel (`RewindLauncher`), so the replay's active vessel is a
  separate host the fixture carries, landed at KSC under the descent's ground track, with the
  deorbit timed so the splash falls within about 100 km of it; it is at rest, so `FxScalar` is 0 on
  it and no stock streak reaches the ghost (X0 U8 measures whether the velocity camera would paint a
  ghost near a hot active vessel). Watch mode exits past 300 km from the active vessel
  (`DefaultWatchCameraCutoffKm`, `ParsekConfig.cs:89`), and an unwatched ghost past 10 km draws
  no FX (`FullFidelityRangeMeters`), so every mark must be within the cutoff of the host: X0 U10
  measures the distances on the reading flight, and a mark beyond it is either moved or served by
  a test-only cutoff raise in the X8 rig (logged, restored at the end of the step).
- FXC-2, pad launch and crash (stock-minimal). A small rocket on the pad (`b1-pad-craft`) lit at
  full throttle, a short hop, engine cut, a fall onto the grass beside the pad: pad FX and dust on
  the way up, the stock cascade of part blasts at impact. Camera: the parity capture camera (no
  flight camera needed: neither effect is camera-bound) at two fixed WORLD poses, one 80 m from
  the pad, one 60 m from the impact point (known from the reading flight), rendering the effect
  layers alone over black and white as E.3 does, so terrain and the vessel never enter the tile.
  Frames every rendered frame from ignition + 0 to + 6 s and from the first blast to + 5 s. The
  schedule of G.2.1 is read on both sides: the real cascade (count, powers, positions, times)
  against the ghost's per-part `Destroyed` blasts plus its end explosion.

### G.3 Measures

Burst cases (per route, view, layer and bin, then over the bins). There is no exhaust axis: the
measures are radial around the source point, projected into the view.

| Measure | Definition | Fail (starting guess) | Warn |
| --- | --- | --- | --- |
| presence | any bin with core px on one side (`PresenceMinPx`) and none in the same bin on the other: `burst-missing` / `burst-extra` | either | - |
| onset | first bin with envelope px, ghost minus real | over 1 bin | - |
| peak time | the peak plateau's envelope-weighted centre bin (the bins within 10 % of the largest envelope; since 2026-12-01, before: the largest bin), ghost minus real | over 2 bins | 1 bin |
| duration | last bin with core px, ghost minus real, over the real duration | over 40 % | 20 % |
| peak area | largest core area, ghost over real | outside [0.6, 1.6] | outside [0.8, 1.25] |
| radius | 95th percentile envelope distance from the source point at the real peak bin, ghost over real; 0 where a ghost that draws in the window draws no envelope in that bin (since flight `_1922`) | outside [0.7, 1.4] | outside [0.85, 1.18] |
| centroid offset | core centroid from the source point at each side's own first core bin (since flight `_1839`, G.7 "Burst and dust controls"), ghost minus real, over the source part's box diameter | over 0.5 (0.3 until flight `_2044`, G.7 "Burst and dust controls") | 0.15 |
| colour | E.4's chromaticity and hue L1 over unsaturated core px, pooled over each side's own peak plateau (since 2026-12-01; at each side's own peak bin since flight `_1839`) and averaged over the bins paired by the onset delta | E.4's lines | E.4's |
| brightness | E.4's ratio | - | outside [0.5, 2.0] |
| smoke | the smoke layer's presence and peak area, as above with `SmokeMinPx` | either / area as peak area | - |
| schedule | per side the list of blasts; count, prefab index and power must match, positions within 1 m (rig) | count or index differs | power differs inside one index |

Dust cases: E.4's measures over the `dust` layer with the surface-normal axis (presence, origin,
lateral offset, length = height of the cloud, width = footprint, cross-section on `dust-top`,
colour, brightness), plus the stock raycast record (a ghost that draws dust where stock's raycast
hit nothing, or the pad, is `dust-extra:<surface>`).

Flight lanes (reference class): per mark and layer, presence, area, trail length and width along
the projected -velocity (E.4 with `axis.dirPx` = projected -velocity, origin at the projected
vessel centre), colour, brightness; for `glow` the mean luminance and hue per part over the part's
own pixels (the real and ghost masks come from the body frames, which match: same UT, same pose);
for the crash and the launch the burst measures and the schedule. Nothing in FXC-1 / FXC-2 fails a
lane until two reading runs show which numbers are stable.

### G.4 Controls and verdicts

In the F4 judge's terms: a case's verdict is the worst of its schedule, its burst or dust measures
per (route `event`, view, layer), its structural raise (an effect missing or extra on the ghost),
and P8's tags; split halves cap an unsettled ENTRY at `warn` (the per-entry cap of "FX instrument
fixes", E.4), the weak-core rule applies unchanged, and a case whose stock side drew nothing it
was meant to (no blast tagged, no gas burst, no raycast hit) is a setup status, never a pass:
`burst-not-triggered`, `dust-no-stock-hit` (both `error`s). Only the `event` route exists for P9's
rig cases: a recording that starts after a burst replays no burst, and dust is rebuilt every frame
from the engine's power.

| Control | Subject | Required |
| --- | --- | --- |
| `ctl-burst-empty` | a burst wave with nothing triggered | zero coverage in every bin and layer |
| `ctl-burst-real-vs-real` | one part, eight real trials, the odd-numbered four against the even-numbered four | passes every burst measure (the noise floor) |
| `ctl-burst-off` | an intact ghost against one whose event is dropped | fails presence; the schedule reads one blast against none |
| `ctl-burst-late` | an intact ghost against one triggered 0.5 s late | fails onset; passes peak area and colour |
| `ctl-burst-power` | an intact ghost against one exploded one prefab index lower | fails the schedule (index) and peak area or radius |
| `ctl-burst-shift` | an intact ghost against one triggered 3 m off its part | fails centroid offset; passes area and colour |
| `ctl-burst-hue` | an intact ghost against one whose readback channels are rotated (E.5's `ctl-fx-plume-hue` rule) | fails colour only |
| `ctl-dust-real-vs-real` | the LV-T45 (`maxDistance` 30, `falloff` 1.7) at 0.2 of its reach, split halves | passes every dust measure |
| `ctl-dust-off` | an intact ghost against one with its dust hidden | fails dust presence; the flame layer passes |
| `ctl-dust-above-reach` | the LV-T45 held at 36 m (1.2 of its `maxDistance`) | stock draws no dust (raycast miss); the ghost must not either: recorded `n/a` while G.8 item 3 stood, judged `ok` / `bad` since Y3 |
| `ctl-aero-cold` (FXC-1) | the 75 km mark, above the atmosphere | the real `aero` layer difference is zero (the isolation frames add nothing) |
| `ctl-aero-hot` (FXC-1) | the Mach 3.75 mark | the real `aero` layer difference is non-zero (the isolation frames remove the stock streaks) |

Every control with no eligible subject is `bad` (INVALID(parity-controls)) except the ones marked
`n/a`. Report-only first: every P9 lane, every family, like PP-7 to PP-10 before their readings.
The schedule is the one deterministic measure and becomes judged first inside the report-only
lanes; the picture measures stay report-only until a reading run re-pins their lines against
the controls; the flight lanes stay `reference` until two reading runs agree; no P9 lane joins the
P5 gate (Appendix F) before that.

### G.5 Lanes and machine time

Basis: P8's measured rates (6.5 s per held FX case plus 80 to 90 s of controls per sweep, F6 as
flown; F7's slowest spool sets an air wave, 29 to 114 s), E0's 25 to 35 ms per sample frame, and
the SMK flights (each 10 to 14 minutes for a recorded flight and two replays).

| Lane | Install | Cases | Estimate | Steps (480 s, +50 %) | `budgetSeconds` |
| --- | --- | --- | --- | --- | --- |
| PP-11 (new), labels `pp11burst` and `pp11dust` | stock-minimal | burst: 4 part-power buckets (potential 0, 0.1, 0.5, 1.0 on the install) + 4 vessel stacks + 9 custom / puff stand-ins + the 30 decouplers + 2 joint breaks + 8 controls; dust: 39 `ModuleSurfaceFX` engines x 3 slots (117, heights per part) + 3 controls | burst about 10 s per case (one wave per case) = about 550 s; dust about 8 s per rocket case and about 80 s per wave of 4 jets = about 1200 s; with the boot about 1850 s | 6 | 3600 |
| PP-12 (new), the same labels | modded-restock | ReStock's decouplers and 53 engines, about 1.3 x | about 2400 s | 8 | 4200 |
| FXC-1 (new) | stock-minimal | reentry and splash, 8 marks | X8 as built: the rig's teleport instead of a parked orbit; PPS-20c (two 1x legs to UT 260) took 568 s, FXC-1's legs run 1x to UT 110, physics 2x to 330, 1x to 430: about 750 s | flight (2 legs) | 1500 |
| FXC-2 (new) | stock-minimal | pad launch and crash | about 800 s (SMK-like) | flight (2 legs) | 1500 |

modded-compat adds nothing: Waterfall patches no decoupler, no `ModuleSurfaceFX` and no Parsek
effect. Tier `operator`, report-only, `[retry] policy = "none"`, one slot each; the lane ids PP-11,
PP-12 and FXC-1, FXC-2 are free on `origin/main` and every remote branch (checked 2026-11-26).
Each lane's first flight is a `limit=20` reading flight, its step count set from its `wall=`.

### G.6 Unknowns the spike answers (X0)

- U1 FXMonger: the length of `explosions[]` and its prefab names, `minPower`, how long
  `queuedExplosions` keeps an entry (can a later frame's blast merge into an earlier one), the
  prefabs' shaders, layers and simulation space, and whether each draws in the capture camera.
- U2 Tagging: a new `explosionObjects` entry is visible to the driver in the frame it spawns, and
  its root carries the prefab's name.
- U3 Decouple: `Decouple` on a held `stacked` case fires the `decouple` FXGroup burst and
  `onPartJointBreak`; `Part.decouple()` on a plain part fires the joint break and no FX.
- U4 Dust: `ModuleSurfaceFX` runs on a held non-active engine (its update is not gated on the
  active vessel; `SurfaceFX` reads `FlightGlobals.ActiveVessel.upAxis` for its up), its prefab
  draws in the capture camera, which colliders carry `LaunchpadFX` (the pad only, or the runway
  too), and whether a held case can stand over one.
- U5 The ghost's reentry shell is drawn with `Graphics.DrawMesh` to every camera: does a manual
  `Camera.Render` see it (it decides whether any held ghost reentry render is possible).
- U6 Flight camera: `ScreenCapture.CaptureScreenshotAsTexture` includes `FXCamera`'s composite;
  the reentry and Mach camera shake (`CameraFX` wobble) can be switched off for the lane and
  restored; disabling `AerodynamicsFX`'s cameras for one frame removes the streaks and the next
  frame restores them; `blackBodyRadiationAlphaMult = 0` takes effect within one frame.
- U7 FXC-1's vessel and fixture: which parked-orbit fixture reaches Mach 3.75 below the density
  where plasma shows, with the heat shield leading, and splashes intact.
- U8 Who wears stock's fire. With a real booster staged during entry beside the active vessel:
  - is the fire drawn on the booster, and at what distance from the camera does it stop;
  - which layers `FXCamera` renders, and what `RenderType` the ghost's materials carry;
  - whether a ghost near a hot active vessel is painted too. If so, it wears stock's fire and its
    own, which is a product question as well.
  - whether a reentering non-active vessel shows any fire while the active vessel is slow.
- U9 Replay background: at the same UT and pose, how many pixels of the real and ghost frames
  differ outside the vessel's mask (the sky and planet should be equal; the camera pose is set
  from the vessel's interpolated pose on the ghost side).
- U10 FXC-1 distances: the ghost-to-host distance at every mark on the reading flight, against
  the 300 km watch cutoff (G.2.3).

#### X0 as run (2026-11-27)

Two rounds of the three report-only lanes on the throwaway `fx-x0-spike` branch: PPS-20a (burst /
dust cell, stock-minimal), PPS-20b (the same cell, modded-restock), PPS-20c (reentry rig,
stock-minimal). The first flights (spike 2191dc953) answered little: the burst cell stopped after
`U1 burst index=0` (its `Track()` read `.name` on an Explosion 0 object FXMonger had already
destroyed), and the rig flew with stock aero FX off (below). The re-flight (spike 62f4cebd: every
burst sub-case guarded, the rig raising `AERO_FX_QUALITY` for its legs, the ghost watched from
its first recording) passed on all three lanes with `failures=0 [] exceptions=0`, and the table
answers from it. Evidence: `docs/dev/research/p9-x0-spike-2026-11-27/reflight/` (README, per lane
`log-*.txt`, `result-summary.json`); the first flights' text is one folder up; the pngs stay on
branch `p9-x0-results` (commits 74e43cde0 and 4593ebe20) and only orient the reader. Below, `20a`,
`20b` and `20c` mean `reflight/PPS-20a/log-PartParityBurstSpike.txt`,
`reflight/PPS-20b/log-PartParityBurstSpike.txt` and `reflight/PPS-20c/log-FxReentryRig.txt`.

`AERO_FX_QUALITY`. Every harness profile pins it to `"0"` (`harness/provision/profiles/*.toml`,
`[settings]`, the low-detail pin). Decompiled: `AerodynamicsFX.OnSettingsUpdate` copies it into
`detailLevel`, and the FX update takes its disable branch while `detailLevel <= 0` (the same branch
as map view), so 0 = stock aero FX off (no reentry flames, no Mach streaks, the FX camera never
runs); 1 to 3 = on, choosing `FXCamera`'s occlusion map (512 / 1024 / 2048 px) and the
replacement shader; 3 is stock's default. The first rig flight logged `aeroFxQuality=0` on its env line and
`fxCam enabled=False` on every line, so its real frames held no stock fire. The re-flight's rig
raised it for each leg and put it back (20c `real aero fx quality: AERO_FX_QUALITY 0 -> 3
detailLevel 0 -> 3 saved=0`, `aero fx quality restored (real leg done): AERO_FX_QUALITY 3 -> 0
detailLevel 3 -> 0`, the same pair for the ghost leg), re-running the two private
`OnSettingsUpdate` methods. With it at 3 the FX camera ran and `FxScalar` rose from ut 43.5
(53.4 km, Mach 7.64) to 1.000 at Mach 7.17, held 1.000 down to Mach 4.13, and fell to 0.866 at
Mach 3.79, 0.143 at Mach 3.00, 0.017 at Mach 2.62 and 0 (camera off) at Mach 2.39 (20c `trace`).
At the marks: m6 1.000, m375 0.836, m3 0.143, m25 0.000, m2 camera off; the real frames show the
stock flames at m6 and m375, a faint glow at m3 and none at m25 or m2 (`fxr-real-*-mainA.png`).

| U | Status | What the re-flight shows |
|---|---|---|
| U1 | answered | `explosions[]` has 7 prefabs: Thud 0, Explosion 0, 1, 2, 4, 5, 6, all on layer 1, every renderer a `ParticleSystemRenderer` with a Legacy or Mobile particle shader, mixed Local / World simulation space, no KSP emitters, no lights (20a `U1 prefab[i]`). `minPower=0.001`, `minDistanceFromOtherBlasts=10`, `queueRemovalTimeMultiplier=5`. Merge: two blasts 5 m apart in the same frame make one instance at the midpoint; one or two frames apart, or 12 m apart, make two (20a `U1 merge`). `queuedExplosions` is back to 0 by the end of the call frame, so a later frame's blast never merges into an earlier one. Two merged 0.7 blasts spawn Explosion 4, the index of 0.7, not of the sum. Each power spawns the prefab of its expected index (the six that could still be named; index 1's object was already destroyed), and all seven draw in the capture camera (20a `U1 burst index=`, side view): peak coverage 6245 px at 0 s (Thud 0), 2383 at 1.0 s (Explosion 0), 5428 at 1.0 s (1), 6070 at 1.25 s (2), 16385 at 0 s (4), 32411 at 0.25 s (5), 10149 at 1.0 s (6); the last bin with pixels starts at 2.25, 1.75, 2.25, 3.5, 1.0, 1.25 and 3.0 s. Object lifetimes: Explosion 0's object is destroyed inside its 4 s capture window (`names=[destroyed]`, `prefab1:destroyed-before-track`); every other prefab's object outlives the window. The `U1 lifetimes` numbers are bounds, not lifetimes: the cell polls after each index and then only in the lifetimes section, so Thud 0, Explosion 1, 2 and 4 (4.51 s after their window) died within about 8.5 s of the spawn, Explosion 5 and 6 within about 21 and 16 s; the pixels are gone long before the objects. Parsek's stand-ins (`GhostExplosionFx` L=5 / L=20, `GhostPartPuffFx`) draw on layer 0 with `KSP/Particles` shaders; the puff reaches at most 5 px and is destroyed inside its 3 s window. 20b has the same structure, coverage within about 30 %. |
| U2 | answered | The new `explosionObjects` entry is there at the end of the call frame (`newEntries=1`, `newEntries=2` for the 12 m pair), active, named `<prefab>(Clone)`, with 0 particles in that frame (20a `U2 same-frame`; the first flight read the same). |
| U3 | answered | Three held cases at 1600 m (20a `U3`, `spawn u3-`). `u3-stacked-3part` (tank, `Decoupler.1`, tank): `onPartDeCouple`, `onPartJointBreak` (force 0) and `onPartDeCoupleComplete` all in the trigger frame, two vessels after, and the `decouple` FXGroup's one emitter `fx_gasBurst_white(Clone)` (`Legacy Shaders/Particles/Additive (Soft)`, layer 1, World space) holds 179 particles (194 on 20b) with FX pixels only in the first second (189 to 433 px per 0.25 s bin, 0 from 1.00 s). `u3-plain-2part` (`Part.decouple()` on a tank): the same three events, two vessels, no emitter, 0 FX px. `fxMongerNew=0` in every case: a decouple fires no FXMonger blast. Oddity: `u3-decoupler-root-2part` (the decoupler is the root, the tank its child, `explosiveNode=top`) logs `isDecoupled=True` and the gas burst (196 particles, 132 to 344 px; 182 on 20b) but `jointBreaks=0 decouples=0 decoupleCompletes=0`, no events and one 2-part vessel after: by reading, the top node it fired holds nothing, so the burst plays and nothing separates. |
| U4 | partly | `ModuleSurfaceFX` runs on a held non-active engine and draws in the capture camera (20a `U4`, LV-T45 `maxDistance=30 falloff=1.70`, the active vessel on the pad): at 0.2 of the reach (6 m) over terrain a `SurfaceFX(Clone)` at `scaled=0.268` gives side `dustPx=8233` (7540 on 20b), top 0; at 0.7 (21 m) the object lives (`scaled=0.051`, three playing systems) but draws 0 px; at 1.2 (36 m) the raycast misses and no object exists (`srfFX=null`, 0 px); over the ocean at 0.4 (12 m, 2.1 km east of the pad) a `WaterFX(Clone)` at `scaled=0.164` gives 11822 side / 8946 top (10497 / 9050 on 20b). Colliders: of 1655 within 3000 m of the host, one carries `LaunchpadFX`, the pad's `PadFXReceiver` (layer 30, box 7.5 x 12.9 x 10.8 m). The pad slot never ran (`no LaunchpadFX surface found 18-40 m from the host`: the host stands on the pad itself), so whether a held case over the pad draws pad FX, and whether the runway carries the component, are still open. |
| U5 | answered | `Graphics.DrawMesh` reaches a manual `Camera.Render` when submitted before the render in the same frame: from `Update` it is seen by a render later that frame and at end of frame (16384 px each, the same as the `MeshRenderer` control); from `LateUpdate` it is seen at end of frame but not by a render between `Update` and `LateUpdate` (0 px); an immediate `DrawMesh` with a null camera or the capture camera is seen (20a `U5 drawmesh`, identical to the first flight). |
| U6 | partly | `ScreenCapture.CaptureScreenshotAsTexture` returns 1280x720 frames that include `FXCamera`'s composite: with the FX on, the real frames carry the stock flames (`fxr-real-m6-mainA.png`, `fxr-real-m375-mainA.png`). The camera shake switch works and is restored on both legs (20c `camera shake off: CAMERA_FX_EXTERNAL 1.00 -> 0, CAMERA_FX_INTERNAL 1.00 -> 0`, `camera shake restored`). The isolation frames do not isolate: disabling `AerodynamicsFX`'s cameras before the `mainB` frame leaves the flames in it (`fxr-real-m6-mainB.png`), the `aero-off` line read after it logs `fxCam enabled=True` and `velocityCam enabled=True`, and while the fire burns every pair differs about as much as two plain frames (m6: aero `mainA-mainB` 23290 px, probe 347; noise `mainA-mainA2..A4` 13883 to 20183, probe 259 to 290; m375: 13955 against 13016 to 16777). So the one-frame camera switch does not hold to the capture, and the blackbody step (`mainB2-mainC1`, 14626 at m6) cannot be read either. Above the atmosphere, at m25 and at m2 the aero pair (A-B) is 0 (`above` still shows `mainA-mainD: all=6`). |
| U7 | partly | Unchanged from the first flight: the rig teleports a probe + HeatShield1 + booster stack to 95 km, 2.2 km/s, 35 degrees down instead of using a fixture. The re-flight: peak Mach 7.84 (`real end`), the heat shield leading (hottest part HeatShield1, 1885 K at m6, 1969 K at the peak), Mach 3.75 at 21.0 km (density 0.033, `FxScalar` 0.836), booster staged at 44.9 km and Mach 7.29, and under the chute at 482 m descending 3.9 m/s when the log ends. Which parked-orbit fixture does the same, and the splash, were not seen. |
| U8 | partly | `FXCamera` renders layers 0 and 17 (`cullingMask=0x20001` on every line); the ghost's part materials are `Opaque` / `TransparentCutout` on layer 0, its particle renderers `Transparent` on layers 0 and 1 (20c `ghost renderers (main)`, `real side ghost renderers`). Booster: stock draws its fire on the staged booster, about 2.8 km from the hot active probe at m6, at every swept camera distance, 20, 60, 150, 400 and 1000 m (`fxr-real-m6-bst20A.png` to `bst1000A.png`; the booster rect shrinks from 74x146 to 2x4 px; `FXCamera`'s far plane follows the flight camera out to 3216.5), so no stop distance was found within 1000 m. The side ghost: stock's fire is painted on the ghost riding 10 m from the hot real probe (the right-hand object in `fxr-real-m6-mainA.png` and `fxr-real-m375-mainA.png`). That ghost is a bare snapshot build parented to the probe (`FxReentryRig.cs` on the spike), with no reentry FX of its own, so the fire on it is stock's. A playback ghost beside a hot active vessel therefore wears stock's fire as well as its own: an open product question for the owner, to raise at Y1. A reentering non-active vessel while the active vessel is slow was not flown (the booster was swept at m6 only; `booster=none` at the later marks). |
| U9 | answered | 27 ghost frames, none late or missing (`GHOST DONE captured=27 late=0 missing=0`), each within 0.02 s of its real frame's UT. The framing matches: the real probe rect and the ghost's rect agree to 2 px (m6 real `[524,354,36,15]`, ghost `[524,352,36,17]`; m375 `[524,353,36,16]` / `[524,351,36,18]`), so the first flight's "ghost is smaller" was its rect union with the side ghost. Outside the masks the main pose differs on 0.45 to 0.50 % of pixels at m3, m25 and m2, about 4100 px of it in the top 52 rows: the watch-mode label (`Watching: FXR Probe (57.7 km)`) still drawn on the ghost frames; 0.69 % at `above`; 2.0 to 2.9 % at m6 and m375, all in the top half, where stock's flame trail on the real frame and the ghost's own fire leave the masks. The rear pose differs on 0.6 % at `above` and 1.9, 3.4, 3.8, 4.9, 6.6 % from m6 to m2, mostly in the bottom half (the planet). |
| U10 | answered | The ghost is watched at every mark, `above` included (`ghost watch enter index=0`, `watching=True` on every shot). Ghost-to-host distance (`ghostToActive`): above 75.2 km, m6 50.2 km, m375 54.7 km, m3 56.0 km, m25 56.8 km, m2 57.7 km, the booster's ghost 51.7 km at m6; all inside the 300 km cutoff and the 120 km `ghostVisualRangeM`. |

Also in the re-flight logs:

- The ghost's reentry fire runs below stock's between Mach 6 and Mach 3.75: ghost `intensity` 0.940 at m6 (stock `FxScalar` 1.000), 0.274 at m375 (0.836), 0.156 at m3 (0.143), 0.007 at m25 (0) (20c `ghost shot ... flags[...]`), as G.8 reads from the code. At m6 the ghost carries `fireParticles=840 shellMeshes=6`; at `above` it has no reentry FX built yet (`pendingBuild=True`).
- WARN lines are the first flight's kinds, on `FXR Probe Debris` or budgets, plus one `[TestRunner] Late vessel switch` line (`reflight/PPS-20c/log-warn-err.txt`): frame-budget overruns, `PatchedSnapshot solver unavailable`, the #419 flush stitch, three MergeTree boundary discontinuities over unrecorded gaps, two `recorded-relative-retired`.

What the plan's later pieces take from this:

- X8 and the FXC lanes raise `AERO_FX_QUALITY` (to 3) for the run and restore it, the way the
  spike rig does (save, set, re-run both `OnSettingsUpdate` methods, log the setting and
  `detailLevel` before and after, restore at the leg's end and in `OnDestroy`); the profiles keep
  their pin. Under the pin there is no stock reference at all.
- On this rig the reentry reference exists only between Mach 6 and about Mach 3: the stock FX run
  from Mach 7.6 to Mach 2.6, but of the marks only m6 and m375 show the flames, m3 a faint glow,
  m25 and m2 nothing. FXC-1's marks at Mach 2.5 and 2.0 compare no stock fire on such an entry.
- X8 needs an aero switch that holds through the captured frame. Turning `AerodynamicsFX`'s
  cameras off for one frame did not remove the flames, so `ctl-aero-hot` (G.4) would read the
  fire's flicker, not the isolation; `ctl-aero-cold` (all 0 at `above`) holds.
- U9's diff subtracts or hides the watch label before the harness reads it.
- Y1 takes the side-ghost question (U8) to the owner.

Still open after the re-flight: U7's fixture choice and the splash, U4's pad slot and runway,
U8's slow active vessel beside a hot non-active one, and U6's aero and blackbody isolation.

### G.7 Work breakdown

D.10's rule holds: two pieces in flight never touch one file, each is green on its own, a C#
literal a Python cell mirrors moves with its mirror in one piece, and docs move in each piece's own
G subsection.

| # | Piece | Files | Runs alongside | Acceptance |
| --- | --- | --- | --- | --- |
| X0 | Spike (throwaway branch, never merged): one in-game cell for U1 to U5 and U8 on the pad host, one SMK-shaped flight for U6, U7, U9, U10; three operator flights | spike branch only | before everything | every unknown answered in G.2 / G.6 |
| X1 | The contract, both sides: in `PartParityFxRules` the families `explode`, `vessel-explode`, `burst-custom`, `decouple`, `dust`, the `ground` context and its slots, the burst window and bins, every G.3 constant and line, the new setup statuses, the new `fx=` values (refused combinations), `ControlSetFor` for the burst and dust sets; every Python mirror; the committed part lists and count pins (`explode` buckets, decouplers, `ModuleSurfaceFX` engines per install); the no-change cells (the existing `fx=` values plan exactly as today) | `PartParityFxRules.cs`, `TestCommandPartParitySweep.cs`, `PartParityJson.cs`, `PartParitySweepPlan.cs`, xUnit, `harness/lib/partparity.py`, `test_partparity.py` (sync class), `hlib.py` (arg table) | X3 | `dotnet test` and the lib suite green; with every old `fx=` value each plan, control set and manifest `settings` equals today's |
| X2 | Ghost and recorder seams, no behaviour change, AFTER the floating-origin fix for these effects lands: the `PartEvent` builders of G.2.1 for `Decoupled` and `Destroyed`, called by both recorders, with their source pin; an engine-owned static for the launch dust frame body (ground reference and altitude passed in; inline fold proof as F2's); a read-only record of every explosion and puff Parsek starts (kind, position, power, the GameObject when there is one), insert-only; a pure `TerminalExplosionPower(vesselLength)` read by `PlayDestroyedExplosion`; a test-only per-ghost suppress for the reentry fire, shell and Layer A for one frame | `GhostPlaybackEngine.ReentryFx.cs`, `GhostPlaybackEngine.SpawnDestroy.cs`, `GhostVisualBuilder.TransientFx.cs`, `GhostPlaybackLogic.PartEvents.cs`, `FlightRecorder.PartEvents.cs`, `BackgroundRecorder.GameEventHandlers.cs`, the part-die handler's file, xUnit | X1, X3 | IL proofs; ghost tests green |
| X3 | Pure burst measures: the time-binned accumulator (bins over frames and trials, the E.4 tile rule), radial measures, onset / peak / duration, schedule diff, split halves by trial; a committed synthetic burst atlas and sidecar for the Python recompute | `PartParityBurstMetrics.cs` (new, `TestCommands/`), xUnit, the fixture | X1, X2 | xUnit on synthetic bursts: late, small, shifted, hue-rotated and missing bursts each move exactly their own measure |
| X4 | Live burst and dust driver: the burst wave (slot pairs 20 m apart, one-frame trigger, trials, per-side poses, tagging, schedule), the vessel stacks, the stand-in cases, the decouple press and the joint break, the `ground` context spawn and hold, the stock raycast read, the dust layer, the trajectory stub, the setup statuses | `PartParityBurstDriver.cs` (new), `PartParityAirContext.cs`, `PartParityCaseCapture.cs`, `PartParitySweepRunner.cs`, `PartParityInGameTests.cs` (the `fx=` filter only, no new `[InGameTest]`) | X5 | a dev-install run of every family on stock: each case reaches its trigger, every row written, controls ok, nothing left after teardown |
| X5 | Harness judge: burst and dust verdicts, the schedule judge, the burst controls, the recompute from the burst atlas | `harness/lib/partparity.py` (logic), `test_partparity.py` (new cells) | X4 (recompute cells after X3's fixture) | lib suite green; each broken fixture fails its own measure; a mutated atlas reds INVALID(parity-instrument) |
| X6 | Viewer: per case, real and ghost bin strips in lock step, the schedule table, the dust raycast record; FXC reference pages (pairs per mark and layer) | `harness/tools/part_parity_view.py`, `harness/lib/test_part_parity_view.py` | after X5 | viewer tests green on the synthetic fixtures |
| X7 | Rig lanes PP-11 / PP-12: specs, hlib wiring cells, lane catalog regen, status rows | `harness/scenarios/PP-11-*.toml`, `PP-12-*.toml`, `docs/dev/flight-profiles.md`, `docs/dev/autotest-status.md`, hlib cells | X8 | harness suites green; first flights (`limit=20`, then full), findings filed |
| X8 | Flight rig and lanes FXC-1 / FXC-2: the committed mark-driven rig (poses, isolation frames, composited readback, world-pose capture, schedule), the specs, a small mission shell for the deorbit and the hop | `Source/Parsek/InGameTests/FxFlightCompareRig.cs` (new), `harness/scenarios/FXC-1-*.toml`, `FXC-2-*.toml`, `harness/missions/` (one shell) | X4 to X7 (after X0, X3) | both lanes fly green and report-only; the reference pages read by the owner |
| X9 | Later, own plan: the EVA jetpack against `KerbalEVA`'s thruster groups (a held kerbal with a fed input, the RCS pattern of E.2) | - | - | - |
| Y1 to Y7 | The fixes, after the comparison has read each mismatch, one PR each with before / after pictures from the lane that found it and a `## 1.0.4` CHANGELOG line: Y1 the reentry intensity to stock's curve, with condensation, density fade and the light, the streaks re-tuned against FXC-1 (G.8 item 1; G.9 ruling 1); Y2 the part explosion's speed term from the ghost's recorded surface speed (item 2); Y3 launch dust to stock's rule (per engine along the thrust axis, at the hit point, the surface type, each part's `maxDistance` and `falloff`), preferably by spawning stock's own `SurfaceFX` / water / pad prefabs (item 3); Y4 a decouple plays the decoupler's own stock `decouple` FX group, and a plain joint break draws nothing (item 4); Y5 the Space Center explosion uses stock's own FXMonger prefab, loaded and kept from the flight scene (ruling 2); Y6 the water splash through `FXMonger.Splash` (item 6); Y7 the end-explosion power, only if PP-11 / FXC-2 show it differs (item 5) | `Source/Parsek/Ghost/` (after ghost-fx-9 merges), CHANGELOG, todo | one at a time per file | the comparison case that found the mismatch reads pass, or a named residual, on the same lane |

Order: X0 first; X1 and X3 together; X2 once the floating-origin change for these effects has
merged; X4 after X1, X2 and X3, with X5; X6 after X5; X7 after X4 and X5; X8 after X0 and X3 (it
uses X3's measures and X6's pages, and the rig is its own file). Machine time for the pieces'
own acceptance (every flight on the operator's go): X0 three throwaway flights of 10 to 15 minutes; X4 one dev-install run of about
10 minutes; X7 the four PP-11 / PP-12 flights of G.5; X8 the two FXC flights twice (reading, then
full); each Y fix one re-flight of the lane that found its mismatch.

X1 as built (2026-11-26, no flight). The contract lives in the partial `PartParityFxRules.Burst.cs`
(families, words, states, the `ground` context and its slots, the window, bins and trials, every
G.3 constant and line, the enumeration, the control subjects and judges), the sweep's arg, setup,
control and admission rules in `TestCommandPartParitySweep.cs`, and the sidecar tables in
`PartParityJson.cs`; every literal is mirrored in `harness/lib/partparity.py` and hlib's arg
table, pinned by `PartParitySourceSyncTests`' `test_the_burst_*` cells and
`PartParitySweepSourceSyncTests.test_the_burst_dust_*`. Decisions it took:
- Words and runs. `fx=` also names `explode`, `vessel-explode`, `burst-custom`, `decouple` (the
  burst words) and `dust`; `fx=all` stays the four P8 words, so every run named before P9 plans
  what it planned. A run's words are of one kind (`FxCombinationValid(a, fx)`): burst words with
  exactly `contexts=air`, `dust` with exactly `contexts=ground`, P8 words as before; anything else
  is `fx-arg-invalid`. `ground` is a new context of the FX rules, not of P6 (`KnownContexts` is
  unchanged; the parse reads `KnownRunContexts`), stands alone, and without `fx=` is refused
  `contexts-arg-invalid`. A ground run is admitted at the pad like an air run (`IsPadHostRun`).
- Until X4, a well-formed burst or dust run is REJECTED `burst-dust-runs-not-built` (detail
  `fx=..`; `BurstDustRunsBuilt`, hlib `PARTPARITY_BURST_DUST_RUNS_BUILT`), F1's pattern, after
  the last grammar token and before the admission; the grammar alone (`TryParseGrammar`) plans.
- Enumeration. `EnumerateBurstDust` runs over the whole install (the power buckets, the stacks
  and the stand-ins are install-level choices) and is a separate call from P8's per-part
  `Enumerate`, so no P8 plan, count line or fixture count moves. Its input
  (`PartParityBurstPart`) adds two part-level config facts the module list lacks: the part's
  `explosionPotential` (stock's default 0.5 when absent) and the FX group names of its `fx_*`
  keys; X4 fills them from `partConfig`.
  - `explode`: one case per potential value present, its ordinal-first part. The installs hold
    THREE values, not G.5's four: 0, 0.1 and the 0.5 default (no part names 1.0; stock-minimal
    16 / 46 / 416 parts, modded-restock 23 / 46 / 533), so 3 cases (`MpoProbe`,
    `AdvancedCanard`, `CargoStorageUnit` on stock).
  - `vessel-explode`: `fuelTank` (else `fuelTankSmallFlat`) stacks of 1, 2, 3 and 6 parts. G.2
    names 1, 3 and 6 and G.5 four stacks; the fourth is 2, the smallest cluster FXMonger's 10 m
    merge raises from 0.5 to 1.0 (G.8 item 5).
  - `burst-custom`: the custom explosion at L = 1, 5, 10, 15 and 20 m (Parsek's power 0.05 to 1;
    part name `parsek.customExplosion`), then the part puff on each explode bucket's part: 5 + 3 =
    8 stand-ins (G.5's 9 assumed four buckets). The puff stand-in is retired (2026-11-28, branch
    `p9-rig-capture`): no product path draws the part puff any more, and the custom stand-in
    already photographs the destroyed-part fallback at every bucket's prefab index, so 5
    `burst-custom` cases (G.7, "Rig capture fixes" item 6).
  - `decouple`: every module implementing `ModuleDecouplerBase` whose part names an FX group of its
    `fxGroupName` (`decouple` by default): 30 on stock-minimal, 50 on modded-restock; the two stock
    heat shields `HeatShield0` / `HeatShield1` carry none (`decouple-no-fx-group`). The plain joint
    breaks are this family's `joint-break` state on `fuelTank` and `trussPiece1x`. Every burst case
    is in the `air` context; a decouple case's window is 2 s, every other 4 s.
  - `dust`: every module named `ModuleSurfaceFX` whose `thrustProviderModuleIndex` is an engine
    (else `dust-no-thrust-provider`; none on either install): 39 modules on 36 parts on
    stock-minimal, 53 on 49 on modded-restock, each at the slots `dust-low` (0.2 of its
    `maxDistance`, terrain), `dust-high` (0.7, terrain) and `dust-water` (0.4, water), so 117 / 159
    cases; two modules on one part take the same-word tiebreak by module index
    (`dust-low-m10`). The drive is the thrust provider's `burn-full` (its recorder key index, air
    breathing and spool read off it); `ModuleSurfaceFX`'s stock defaults (`fxMax` 1,
    `maxDistance` 50, `falloff` 2, provider -1) are the decompiled field initializers.
- Committed part lists `Source/Parsek.Tests/Fixtures/PartParity/burst-parts-<profile>.txt`
  (stock-minimal, modded-restock): every sweep part (478 / 602) with its potential and FX groups,
  and the decoupler, `ModuleSurfaceFX` and engine modules at their prefab index, read from each
  install's ConfigCache (the MODULE order is the prefab order: it matched all 2084 modules of the
  stock fixtures and 3421 of modded-compat's). `TheFixtures_PinTheG5Counts` pins every count above.
- Controls (G.4). A burst run's set is the seven `ctl-burst-*`, a dust run's the three
  `ctl-dust-*` (G.4 names no coverage control for dust). Subjects: `fuelTank` (else
  `fuelTankSmallFlat`) for the burst controls, the LV-T45 for the dust ones, which must carry a
  `ModuleSurfaceFX` (`PartParityFxSubjectFacts.HasSurfaceFx`, refusal `no-surface-fx`).
  `ctl-dust-above-reach` is a `KnownDifferenceControlIds` member: its judge
  (`JudgeDustControl`) records `n/a` when stock missed and the ghost drew dust while
  `DustAboveReachGhostJudged` is false (Y3 sets it), and `dust-no-stock-hit` is its pass
  condition there, not a setup fault. `JudgeBurstControl` reads each required outcome of G.4 off
  the failing measures and the schedule counts. The late / shift / power steps are constants
  (0.5 s, 3 m, one prefab index).
- G.3 lines (`BurstMeasureLevel`, `BurstColourLevel`). A bin delta fails over its fail line and
  warns at or over its warn line (onset fails at 2 bins; peak time warns at 1 or 2, fails at 3);
  duration fails over 40 % and warns over 20 %; peak area, radius and brightness are bands; the
  centroid offset fails over 0.5 (0.3 as built, raised after flight `_2044`) and warns over 0.15. G.3 leaves two numbers open: two schedule
  powers inside one index differ beyond 0.0001 (`BurstSchedulePowerEpsilon`), and a schedule
  position more than 1 m off its counterpart fails (G.3 lists it among the musts, not the warns).
- Views and layers. G.2.1 names no burst views: `burst-side`, `burst-top`, `burst-far`, layers
  `flame` and `smoke` (`ClassifyFxRenderer`). The dust views and the `dust` layer are G.2.2's.
- Sidecar. Two top-level blocks, `burst` and `dust` (`BurstKeys`, `DustKeys`, null on every other
  case), with their sub-tables (schedule, trigger, source, per-bin and summary measures, compare,
  halves, the dust raycast); the atlases are `<caseId>.burst.png` (rows `BurstAtlasRows`, columns
  view-major over the bins) and `<caseId>.dust.png`. The committed P8 FX fixture was rebuilt for
  the two null keys (`WriteFxFixture`; its atlas pixels did not move).
- No-change cells: `WithEveryP8FxValue_ThePlanControlSetAndSettingsAreUnchanged` (nine fx= values
  with and without `contexts=air`: control set, settings keys and values, and the plan with P9
  keys mixed in equal to the plan without them) and Python's
  `test_with_every_p8_fx_value_the_control_set_is_unchanged`.
- No CHANGELOG entry: tooling only, as F1 and F1b.
- Left for X4 / X5 (clean review, 2026-11-27): `JudgeBurstControl`'s `ctl-burst-off` asks for
  `RealBlasts == 1`, so the schedule it reads counts blasts per trial, not per case (a case fires
  four trials); and G.2's decouple row holds the decoupler with a neighbour below, which the
  enumerated `air` decouple cases do not carry yet, so the X4 driver adds it.

X3 as built (2026-11-26, no flight). The pure burst measures live in `PartParityBurstMetrics.cs`
(`Source/Parsek/TestCommands/`), which holds no constant of its own (every one is
`PartParityFxRules`'; a Python cell reds on a `const`, a `static readonly` or a threshold literal
there). Definitions, which `partparity.py` transcribes (`burst_measure_bin`, `burst_measure_side`,
`burst_compare`, `burst_schedule_compare`, `burst_failing_measures`, `recompute_burst_case`):
- Accumulation. `PartParityBurstAccumulator` per side, view and layer: one E.4 accumulator per
  bin and per trial half (trials 1 and 3 against 2 and 4); a bin's tile is E.4's 8-bit tile over
  every frame of every trial in it (the whole set is the two halves' sum). `burst.samples` holds
  each side's sample count per bin.
- One bin (`MeasureBin`, every `BurstBinMeasureKeys` key): E.4's core, envelope and saturated
  counts, core centroid, colour, luminance, chromaticity and hue histogram, plus `radiusPx`, the
  nearest-rank 95th percentile (`PartParityMetrics.NearestRankPercentile`) of the envelope pixels'
  distances from the side's OWN projected source point (`burst.views[].source.realPx` /
  `ghostPx`; each side is photographed from its own pose).
- One side over the bins (`MeasureSide`): `onsetBin` (first envelope), `peakBin` (the peak
  plateau's envelope-weighted centre, rounded half up: `PeakPlateau`, the bins whose envelope is
  at least 0.9 of the largest, `BurstPeakPlateauFraction`; before 2026-12-01 the largest bin,
  earliest on a tie), `lastCoreBin`, `peakCorePx` (largest core).
- Compare (`Compare`, ghost minus real): `onsetDeltaBins`, `peakTimeDeltaBins`;
  `durationDelta` = last core bins' delta over the real duration, which runs from the trigger to
  the end of its last core bin (`lastCoreBin + 1` bins: G.3 does not say where the duration
  starts); `peakAreaRatio`; at the REAL peak bin `radiusRatio`, `centroidOffset` (each centroid
  from its own side's source, ghost minus real, over `source.diameterPx`), `chromaDistance`,
  `hueL1`, `brightnessRatio`; and `chromaDistanceMean` / `hueL1Mean` over every bin where both
  are defined (G.3's "averaged over the bins"). Changed after flight `_1839` (G.7, "Burst and
  dust controls"): `centroidOffset` at each side's own first core bin, the colour and brightness
  at each side's own peak bin, the means over the bins paired by the onset delta. Changed
  2026-12-01: the peak colour and brightness are pooled over each side's peak plateau
  (`PooledPlateau`: chromaticity and luminance as envelope-weighted means, the hue histograms
  summed); the radius ratio, read at the real `peakBin`, is now read at the real plateau's centre.
- Presence is read over the WINDOW, not bin by bin (a G.3 wording changed): one side's largest
  core at `PresenceMinPx` (`SmokeMinPx` on the smoke layer) and the other side drawing no core
  in any bin is `burst-missing` / `burst-extra` (`smoke-missing` / `smoke-extra`). The per-bin
  reading made every timing shift a presence failure (`ctl-burst-late`'s 0.5 s leaves two bins
  with the real core only), which is onset's and duration's measure.
- Fail lines (`FailingMeasures`, for the C# control judges; case verdicts stay X5's): a layer one
  side lacks fails presence alone (F4's rule); E.4's weak-core rule then leaves only presence; the
  flame layer judges onset, peak time, duration, peak area, radius, centroid offset and colour
  (`BurstColourLevel` at the peak bin or over the mean); the smoke layer judges `smoke` (its
  presence or its peak area); brightness is warn-only. The schedule diff (`CompareSchedule`)
  pairs the blasts in order: count, prefab index or a position more than 1 m off fails, a power
  over 0.0001 off inside one index warns.
- Split halves (`SplitHalfDisagreement`): the halves of one side disagree on presence or their
  largest cores differ by more than `SplitHalfPct` of the larger (E.4 read lengths and widths; a
  burst has neither). Halves are written as numbers only (`BurstHalfKeys`).
- Synthetic bursts (`PartParityBurstSynthetic.cs`): a disc about the source whose radius follows
  a per-bin profile with one peak, brightness to half at the rim, a stochastic rim from a fixed
  LCG. Against another draw of itself every measure passes; a burst 2 bins late fails onset only
  (peak time warns), one at 0.6 scale fails peak area and radius only, one 3 px off its source
  (0.76 of a 4 px box; 0.375 of an 8 px box until flight `_2044`) fails centroid offset only, a hue-rotated one fails colour only with
  every shape and time measure equal to the intact ghost's, a missing one fails presence only; one
  cut off after bin 7 fails duration only, one peaking 3 bins late fails peak time only, one
  hue-rotated in every bin but the real peak bin fails colour on the mean only, a weak smoke
  (both cores under `PresenceMinPx`) is not judged on its failing peak area, and a peak tie reads
  its earliest bin; the six G.4 burst controls are met by their own synthetic ghosts and refuse
  another's. Hand-built measures pin the same fail lines at their boundaries (duration and peak
  time fail against warn, the weak-core rule at `PresenceMinPx - 1` against `PresenceMinPx` on
  both layers, a peak tie, a colour wrong off the peak bin) with the same inputs in C# and in
  Python's `BurstFailLineTests`, which also pin the schedule's strict 1 m line and a power
  difference read only inside one prefab index.
- Exact recompute. The committed fixture `Source/Parsek.Tests/Fixtures/PartParity/burst/`
  (`burstfixturepart--default--explode--air--ddae84c8`: `.burst.png`, 4 rows x 3 views x 16 bins
  of 48 px, 8 samples a bin, and its `.part.json`, whose `burst.views[]` hold 6 entries; ghost
  late / shifted / hue-rotated on the three views' flame, smoke another draw / missing / small,
  a schedule whose power warns) is rebuilt by `PARSEK_WRITE_PART_PARITY_BURST_FIXTURE=1 dotnet
  test --filter WriteBurstFixture` and pinned by pixels and numbers. Python's `BurstMeasureTests`
  check that all 1848 bin, side and compare values recompute bit for bit (a cell asserting exact
  equality); `recompute_burst_case`, the reader X5 runs, compares the pixel counts, the sides'
  bin indices and the schedule's counts and flags exactly and every other number within
  `RECOMPUTE_FLOAT_TOLERANCE` (1e-9, relative above 1), recomputes the halves' comparisons from
  their side blocks and the schedule diff, and reds on every tampered number, a mutated pixel,
  an alpha no sample count writes and a wrong layout.

X2 as built (2026-11-27, no flight, no behaviour change; IL proofs in
`<umbrella>/logs/refactor/p9-x2/`). Built on main after ghost-fx-9 (#2837) merged. Pinned by
`PartParityGhostSeamTests`; the whole-assembly `il_compare.py` of the build before and after lists
only the members below as changed or new.
- `PartEvent` builders. `FlightRecorder.BuildDecoupledPartEvent(pid, partName, ut)` and
  `BuildDestroyedPartEvent(pid, partName, ut, deathType)` (`FlightRecorder.PartEvents.cs`), the
  `partName ?? "unknown"` inside them. The death builder takes `ClassifyPartDeath`'s answer
  rather than fixing `Destroyed`, because the part-die handler writes `ParachuteDestroyed` for a
  part dying with its canopy out; X4 runs the same two calls. Callers: `OnPartDie`,
  `RecordJointBreakDecoupledEvent` and the deferred split check's `RecordFallbackDecoupleEvent`
  in the active recorder, `OnBackgroundPartDie` and `OnBackgroundPartJointBreak` in the background
  recorder (the part-die handlers live in those same two files). The source pin reds on an inline
  `new PartEvent` of a decouple or death type anywhere in `Source/Parsek` outside `InGameTests/`
  and the builders, and on any recorder call fed other reads than the joint child, its name and
  the UT. The fallback's explicit `value = 0f, moduleIndex = 0` were the struct defaults.
- Launch dust frame body. `GhostPlaybackEngine.DriveLaunchDustFrame(recIdx, state, enginePower,
  altitude, groundRefAltitude, ref lazyBuildCount)` (`GhostPlaybackEngine.ReentryFx.cs`) is the
  tail of `UpdateLaunchDust` from the intensity gate on (intensity, the lazy build under the
  shared per-frame cap, the emission and size drive, the log line); `UpdateLaunchDust` keeps the
  warp, engine power and ground-reference latch gates and passes its ghost's
  `lastInterpolatedAltitude`, `launchDustGroundRefAltitude` and `frameLazyReentryBuildCount`. The
  latch and intensity math the plan located in `GhostPlaybackLogic.SynthesizedMotion.cs` (1271 to
  1318) and the build in `GhostVisualBuilder.TransientFx.cs` (509 to 592) were statics already and
  did not move; the plan's `ReentryFx.cs` 197 to 212 is the latch, which stays in the caller (a
  case has no trajectory to latch from). A case sets `state.launchDustPendingBuild` itself before
  its first call, as the latch does. Proof (`fold_launch_dust.py`): the static's body folded back
  into its call site, each parameter load replaced by the caller's argument expression (the by-ref
  counter's `ldind.i4` / `stind.i4` reading as the field's `ldfld` / `stfld`, a value parameter's
  `ldarga` as the expression's address, the static's `ret` as the caller's), equals the old
  `UpdateLaunchDust` instruction for instruction (308) and local for local (19, by order of first
  use and type), with the seam's two `nop`s dropped; swapping two substituted operands reds it.
- Transient FX record. `GhostTransientFxRecord` (`Ghost/GhostTransientFxRecord.cs`): entries of
  kind (`StockExplosion`, `CustomExplosion`, `PartPuff`), world position, the FXMonger power (NaN
  for Parsek's own), the size argument (vessel length for the fireball, the part scale before the
  clamp for the puff; NaN for a stock blast), the GameObject (null for a stock blast, whose object
  FXMonger instantiates in its `LateUpdate`) and a sequence number. Noted at the three starts:
  `TryTriggerStockExplosionFx` once the call returned (outside its try, so a note can never turn a
  queued blast into the fallback), `SpawnExplosionFx` and `SpawnPartPuffFx` just before they
  return their object (so the puff `SpawnPartPuffAtPart` drops is recorded). The puff and its
  note were deleted on 2026-11-28 (branch `p9-rig-capture`); the `PartPuff` kind value stays so
  the other kinds keep their numbers, and nothing notes it. Decision: it records
  only while armed (`Arm` opens a fresh record, `Disarm` drops it; readers get a read-only view),
  because an always-on list of GameObjects grows for the whole session; unarmed a start costs one
  null check. The X4 driver arms it for a run. Lifetimes: `entries` and `view` are `test-hook`
  in `scripts/arch/lifetimes.toml`, written only by the record's own `Arm` / `Disarm`, so the
  test-hook-written-by-production finding stays 0.
- `GhostPlaybackEngine.TerminalExplosionPower(vesselLength)` (`SpawnDestroy.cs`, the line the plan
  named held): `Clamp01(length / VesselLengthPowerDivisor)`, read by `PlayDestroyedExplosion`;
  its IL is the four replaced instructions. `ParsekKSC` and the manual preview in
  `ParsekFlightPlaybackHost` compute the same expression and were left alone (not X2's files).
- Reentry isolation frame. `GhostPlaybackEngine.ArmReentryIsolationForOneFrame(state, mode)` with
  `ReentryIsolation.FireAndShell` or `FireShellAndGlow` (the two ghost isolation frames of G.2.3):
  the next `DriveReentryLayers` of that ghost consumes it, turns the fire particle renderer off
  (the particles keep simulating), skips the shell's `DrawMesh` passes and, for the glow mode,
  drives Layer A cold; the char keeps the drive's intensity (it is the body layer). The first
  drive that does not isolate turns the renderer back on, so two isolation frames in a row keep
  it off across both. The armed mode and the hidden flag live on the ghost's `ReentryFxInfo`
  (false for a ghost with no reentry FX built), so every drive path, the warp drive-to-zero
  included, restores it, and a rebuilt or destroyed info carries no stale flag.
- Ratchet: the five seams no production code calls yet (`Arm`, `Disarm`, `Entries`, `IsArmed`,
  `ArmReentryIsolationForOneFrame`; X4 and X8 call them) raise `uncalledInAssembly` from 374 to
  377 (it read 372 before X2), pinned by name in `scripts/arch/facts_pins.toml` as F2 did. Only
  that section was re-written from the build (the pin requires bound = keys), so it also takes in
  the swaps earlier PRs left inside the old bound (7 keys in, 9 out); the other sections are as
  they were.
- No CHANGELOG entry (no behaviour change); no todo entry.

X5 as built (2026-11-27, no flight; harness only, no C#). The burst and dust judge is the
block "P9 X5: the burst and dust judge" at the end of `harness/lib/partparity.py`; its cells are
`BurstJudgeTests`, `BurstControlJudgeTests`, `DustJudgeTests` and `P9SweepTests` in
`harness/lib/test_partparity.py`, over a synthetic sweep built in the X1 / X3 row shape (each bin
measured from its own atlas tile by the X3 transcription, so the recompute passes by construction).
- Dispatch. A sidecar with a `burst` or `dust` block is a P9 case (`is_p9_case`): `judge_case`
  sends it to `judge_p9_case`, never to the body-view judge, and the verdict carries a
  `BurstJudgement` (kind `burst` or `dust`) the verdicts document writes under that kind. A setup
  fault (`burst-not-triggered`, `dust-no-stock-hit` included) is `error` with `setup:<status>`
  first. `is_fx_run` is true for a burst or dust run, so every P8 FX path (the control re-judge,
  the FX run problems) now asks `is_fx_run and not` a P9 run.
- Burst entries. Per (event route, view, layer) entry the G.3 findings, reasons
  `event:<view>:<layer>:<reason>` (`onset=+2bins`, `duration=-0.455`, `peak-area=0.494`,
  `centroid-offset=1.000`, `colour=peak chroma 0.4010 hueL1 2.0000` and its `mean` twin,
  `brightness=` warn only, `smoke=peak-area 0.474`, the presence words `burst-missing`,
  `burst-extra`, `smoke-missing`, `smoke-extra`). An entry's fails are exactly
  `PartParityBurstMetrics.FailingMeasures` (a cell checks every fixture entry). Both largest cores
  weak: the measures are skipped and `burst-weak-core:event:<view>:<layer>:real=N,ghost=M` raises
  the case to warn (E.4's rule). The split-half cap is per entry: halves that disagree (the
  real side's, else the ghost's: a presence reason, or largest cores more than 10 % apart) hold
  that entry's fails at warn, list it under `unsettled`, add the `burst-unsettled` flag and the
  `burst-unsettled:capped at warn` reason; another entry still fails.
- Schedule. Judged for every family but `burst-custom` (the stand-ins draw a Parsek fireball or
  puff, never an FXMonger blast, so its count always differs; the diff is still written under
  `schedule.findings`, reported only). Fails: `schedule=count R/G`, `schedule=index blast i a/b`,
  `schedule=offset blast i D.DDDm` (over 1 m); warns: `schedule=power blast i x/y` (one index).
- Structure and contradictions. A rendered effect missing or extra on the ghost fails
  (`missing-burst:<key>` / `extra-burst:<key>`, the dust words for a dust case); a null
  `structure` flags `burst-structure-not-measured` (or the dust one) and warns. Error, and the
  sweep INVALID(parity-instrument): the block's family against the state word, a context other
  than `air` (burst) or `ground` (dust), a lost entry (`burst-no-entries:N lost, first ...`), and on
  an `ok` case a stock side that drew nothing: no envelope, `trigger.realTagged` 0, or an empty
  real schedule for an FXMonger family (the writer must record that `burst-not-triggered`); for
  dust, stock's raycast hits 0 (the writer records `dust-no-stock-hit`). `joint-break` alone is
  meant to draw nothing on stock's side.
- Dust. The dust-layer entries read E.4's findings with P8's split-half rule, only the G.3 dust
  measures (no direction, no core IoU), presence as `dust-missing` / `dust-extra:<surface>`; a
  ghost core where stock's raycast surface is `none` or `launchpad` fails `dust-extra:<surface>`
  once at case level. The flame layer is measured but not judged here (P8 judges plumes); it is
  evidence for `ctl-dust-off` only.
- Instrument check and completeness. Every captured P9 case has its block shape checked (keys,
  window / bins / trials of its family, samples, atlas block, trigger, schedule and its diff,
  every expected entry once with sides, summaries and compare recomputed from its own numbers,
  the halves the same way); every control with a P9 atlas and the seeded sample of the part cases
  are recomputed from `<caseId>.burst.png` / `.dust.png`, listed as `<caseId>.burst` / `.dust`. A
  block outside its run, a captured case of a P9 run without its block and a manifest row whose
  family is not the block's are instrument problems. A P9 case needs its entries and its atlas
  harvested (`no-burst-views`, `p9-atlas-missing:<file>`, INVALID(parity-incomplete)). The press
  gate counts `burst-not-triggered` and `dust-no-stock-hit` as dead presses per family.
- Controls. `judge_burst_control` / `judge_dust_control` transcribe `JudgeBurstControl` /
  `JudgeDustControl` with their detail wording (source-synced against
  `PartParityFxRules.Burst.cs`); in a P9 run every control recorded `ok` is re-judged, and
  `ctl-dust-above-reach` recorded `n/a` had to re-judge `n/a` (`recorded-n/a-judged-ok()` otherwise)
  while it was a known difference; since Y3 the known-difference list is empty and an `n/a` there
  is an unmet control.
  Stricter than the C#: every burst control but `ctl-burst-empty` needs a real flame core
  (`no real core`), and the dust real-vs-real and off controls a real dust core (`no real dust
  core`). The C# per-trial note of X1 stands.
- Documents and gate. The verdicts document gains a `burst` section (cases, kinds, verdicts per
  family, flag kinds); the summary line ends ` burst=N dust=M`; fail reasons group as
  `burst:<measure>` / `dust:<measure>`, `:schedule`, `:raycast`, `:structure` (no accepted entry
  names them: no P9 lane joins the P5 gate before its reading runs).
- What X4 must emit, where X1 / X3 left the shape open: `trigger` null or its five keys with
  `frame`, `realTagged`, `ghostTagged` non-negative ints, `ut` a number, `ghostEvent` a string or
  null; `schedule.real` / `.ghost` one trial's FXMonger blasts with `offsetM` from that trial's
  own source part (so `ctl-burst-off` reads 1 against 0); `burst.structure` / `dust.structure`
  null or the four `FX_STRUCTURE_KEYS` lists; a dust entry in E.4's entry shape (`FX_VIEW_KEYS`,
  route `event`) for every `DUST_VIEWS` x (`dust`, `flame`); `dust.atlas` as `FX_ATLAS_KEYS` with
  rows `DUST_ATLAS_ROWS` and cols `DUST_VIEWS`; `dust.samples` one int; `dust.raycast.hits` equal
  to the `hit` samples, `hits + misses` the sample count, `surface` `none` exactly when hits is 0;
  no `stateProof` on a P9 case, and the manifest row's `family` the block's. `dust-top` is the
  axis view: X4's `PartParityFxMetrics.TryAxis` / `Compare` must treat it as they treat
  `fx-bottom` today (the cross-section scale is the axis' `nozzleDiameterPx`), or the recompute
  reds every dust case. `ctl-dust-real-vs-real`'s ghost side is the second real draw.
- The legacy burst sweep of `LegacySweepByteIdentityTests` (two state-shaped cases with no burst
  block) was re-pinned on purpose: it now reads INVALID(parity-controls), `no burst block` on
  every control and every case.
- Lane ids. G.5 and X7 name the rig lanes PP-11 / PP-12, but PP-11 is the mod-parts lane on main
  (`harness/scenarios/PP-11-part-parity-mod-parts.toml`). PP-12 and PP-13 are free on `origin/main`
  and every remote branch (checked 2026-11-27; PP-14 / PP-15 are claimed by Appendix H's motion
  lanes), so X7 takes PP-12 (stock-minimal) and PP-13 (modded-restock). The plan text above is
  left as written.
- No CHANGELOG entry (harness only); no todo entry.

X7 as built (2026-12-11, todo PARTPARITY-REGEN-MODULE). One rig lane: PP-12
(`harness/scenarios/PP-12-part-parity-burst-dust-stock.toml`, stock-minimal, operator,
report-only, green on 2026-12-25, `2026-12-25_1953`), labels `pp12burst` (fx = explode, vessel-explode, burst-custom,
decouple, contexts = air, 2 run steps) and `pp12dust` (fx = dust, contexts = ground, 4 run
steps), controls on, 480 s per step, `budgetSeconds = 4000`; step counts come from the throwaway
P9-burst-dust flight of 2026-11-28 (`pb` 47 cases in one 220 s step, `pd` 117 cases over three
steps of 250 to 320 s), each with one step of headroom. Changed 2026-12-24: `pp12dust` is gone from
the lane and the budget is 1600 s. Its only flight read INVALID on `ctl-dust-real-vs-real`
(`lateral`; the plateau capped with the coverage still moving 40569 to 54333 px), and that is the
measure, not a short wait. Stock's `SurfaceFX` particles are few, faint and live about 15 s (10 s over
water), so after one life the cloud is steady but its coverage at the 8/255 line still swings: in the
rig's readings of 2026-11-28, 41 of 117 dust cases ended at the plateau cap. The window averages 16
frames, 32 for that control, far less than one life, so two readings of the same dust are two
different clouds. A repeatable reading needs about eight lives per wave, an hour for the label. The
dust run stays in the seam for pictures (`contexts=ground fx=dust`). PP-13 (modded-restock) is not built. The
module page, the regenerate tool and what is safe to delete: `harness/partparity/README.md`.

Y1 design (2026-11-27; owner: "I would like if they looked like stock"; G.8 item 1, G.9 ruling 1).
The X0 re-flight (`p9-x0-results`, `reflight/PPS-20c`, `fxr-real-*` against `fxr-ghost-*` at
`m6` / `m375` / `m3` / `m25` / `m2`) shows the gap: stock draws a wide orange sheath streaming
back from the heat shield, strongest at Mach 6 (`FxScalar` 1.000), weaker at Mach 3.75 (0.836),
faint at Mach 3 (0.143), gone at Mach 2.5; the ghost drew a thin vertical trail of yellow sparks
and a glow, intensity 0.274 at Mach 3.75 where stock reads 0.836, sparks still at Mach 3. Its shell
(the ghost's meshes redrawn 4 times with `Graphics.DrawMesh`, logged as `shellMeshes=6`) was
nearly invisible: each copy moved back by at most 5 % of the vessel length (10 cm on the 2 m
probe), so the opaque hull hid it, and its tint was 0.03 to 0.15 per pass; only submesh 0 drew.
Y1 replaces the sparks and the shell with stock's own effect, driven by the ghost's conditions.

- Owner rulings (V, 2026-11-28): (1) "make it look acceptable and similar to stock but with a
  similar performance impact, so ghosts don't slow down the PC": a close-to-stock look is the
  goal, not pixel parity, and a ghost may cost no more than the old effect (no particles, no more
  draw calls, no camera or render texture of its own). (2) "it should activate and be visible and
  have size similar to stock, in similar parameters like heat, atmosphere etc.": the ghost fire
  switches on and off where stock's would (stock's `FxScalar` rule from Mach, air density and the
  `PhysicsGlobals` constants, on the ghost's recorded speed and altitude on its body), about as
  bright, about stock's size. Stock's own pass reads only the active vessel (in watch mode it sits
  on the pad), so the ghost has its own pass and never drives stock's. (3) 01:06, on the first
  build's rule that a ghost beside a hot active vessel wears stock's fire: "that does not sound
  good: 'Only the direction and strength come from your ship. If the ghost is flying a different
  way, its flames still stream along your ship's direction of travel.'" Every ghost always draws
  its own fire, with its own direction and strength, even while stock's is on, and stock's fire
  must not paint ghosts, so nothing doubles up. (4) 01:07: "ok, lets make it look correct first
  and worry about perf optimization later": the look wins over ruling 1's cost limit, so the
  4-ghost cap, the shared 256 px atlas tile and the stock-ownership gates are gone (a render
  texture per ghost is allowed); the cost stays logged.

- What stock does (decompiled `AerodynamicsFX`, `FXCamera`, `FXDepthCamera`, KSP 1.12.5).
  `AerodynamicsFX.Update` reads the active vessel's `atmDensity`, surface speed and Mach;
  `LateUpdate` computes `FxScalar` and `state` (G.1 row 6) and blends every look value as
  `Lerp(Condensation.x.GetLerp(FxScalar), ReentryHeat.x.GetLerp(FxScalar), state)` for colour,
  length, edge fade, three falloffs, intensity, wobble and light power (the two `AeroFXState`
  sets are prefab data). With `FxScalar > 0`, the map closed and `detailLevel`
  (`AERO_FX_QUALITY`) above 0 it enables `FXCamera` and `FXDepthCamera`. `FXCamera` is a camera
  on the flight camera that re-renders layers 0 and 17 out to `max(300, camera distance + 100)` m
  through `ReplacementShaders[shaderLOD]` keyed on `RenderType`, after setting the globals
  `_LightDirection0` (= -velocity), `_FXColor` (white, alpha `intensity * (shaderLOD + 1)`),
  `_MyLightColor0`, `_FxLength`, `_EdgeFade`, `_Obliqueness`, `_FXTextureSpeed`,
  `_FXTextureScale`, `_FXMainTex`, `_FXFalloff` 1 to 3, `_FXWobble`, `_FXWorld2Velocity` and the
  occlusion map: `_FXDepthMap` from an orthographic "velocity camera" looking along -velocity
  (layer 0, 32-bit depth texture, white clear, near 0, far `max(50, box + size)`), with
  `_FXDepthCamMatrix`, `_FXDepthProjMatrix`, `_FXCameraPos`, `_FXProjectionNear` / `Far` /
  `Bias`. `FXDepthCamera` first lays the scene's depth for that projection. `fxLight` (any detail
  level) points along -velocity with the blended colour and light power. The shader does the
  sheath: the multi-pass extrusion along the flow is what the pictures show as bands.
- What the ghost does. Per ghost, the pure `GhostAeroFx.ComputeFxScalar` runs stock's
  `Update` + `LateUpdate` arithmetic on the ghost's own density (stock's full temperature, with
  the sun and latitude offset), surface speed (the one stock's `vessel.speed` would read, "After
  flight 3" below) and Mach, with the
  constants from `PhysicsGlobals` (read once; Physics.cfg's values when it is not there); the
  engine smooths the clamped scalar as before. When the result is above 0 the ghost asks
  `GhostAeroFxRenderer` (Ghost module, one per flight scene on its own object; only its two
  camera copies are parented beside stock's cameras under the flight camera) for a sheath this
  frame. The renderer copies stock's two cameras (`Camera.CopyFrom` of `FXCamera` and
  `FXDepthCamera`, the same replacement shaders at the same LOD), but its FX camera sees only
  layer 6, a Unity built-in layer KSP leaves unnamed. In its own LateUpdate (execution order
  10000, so after the ghosts' final placement and after stock's `AerodynamicsFX.LateUpdate` has
  switched stock's effect on or off) it renders each drawing ghost's own velocity depth map (one
  velocity camera built as stock's, boxed and stood off on the camera's distance to the ghost as
  stock does on the camera distance, "After flight 3" below, into that ghost's own depth
  render texture at stock's `FXCamera.occlusionMapResolution`, 256 / 512 / 1024 / 2048 by
  `AERO_FX_QUALITY`; pooled by drawing slot, a slot idle 5 s is released, a size change releases
  them all) and, last in that drive (after the cameras are set, "After flight 2" below), submits
  each visible ghost mesh with `Graphics.DrawMesh` on that layer and that camera, with the ghost's own materials and a `MaterialPropertyBlock` carrying every value stock
  sets as a global. The variant: the draw does not use the replacement shader as its material;
  the FX copy carries `SetReplacementShader(ReplacementShaders[lod], "RenderType")`, so Unity
  picks the subshader from each part material's own `RenderType` tag, opaque and transparent
  alike, exactly as stock's camera does. While stock's camera is off, the first drawn ghost also
  sets the values as globals, as stock does; while it is on, the renderer writes no global
  (stock's `OnPreRender` owns them for the active vessel) and every ghost value rides in its own
  block. The copies render just after stock's two cameras (depth `max(stock depth camera, stock
  FX camera) + 0.01`, FX copy one step later; stock sits at 2 or 3, `FXCamera.OnCameraChange`),
  so stock's pass and the ghosts' never interleave. No ghost cap. One light with `fxLight`'s
  colour, power, culling mask and render mode, shadows off, goes to the nearest ghost that offers
  one (a ghost with no visible mesh, a loop pause, offers none); stock's own light being on does
  not stop it.
- Masking (ruling 3). Stock's FX camera and its velocity camera re-render layers 0 and 17 / 0
  in their reach, so a ghost beside a hot active vessel would also wear the active vessel's fire.
  Both are enabled cameras in Unity's normal loop (decompile: no `Camera.Render`,
  `RenderWithShader` or command buffer; `AerodynamicsFX.LateUpdate` enables `fxCamera` and the
  depth camera, `FXCamera.LateUpdate` makes `velocityCam` follow). Every ghost the engine drives
  (`UpdateReentryFx`, burning or not) is noted; while stock's camera is on, each such ghost
  within stock's reach has its active renderers on a layer either camera draws collected, and in
  `Camera.onPreCull` for exactly those two cameras (the velocity camera is read from the private
  `FXCamera.velocityCam` by reflection) each one not already off gets
  `Renderer.forceRenderingOff = true` (present in KSP's Unity 2019.4 CoreModule). The pure
  `StockFxMaskLedger` remembers exactly the renderers it switched and restores them on that
  camera's `onPostRender`, on any other camera's cull (so the main camera's next cull finds every
  ghost visible even if stock's post-render never came, a camera disabled mid-frame or an
  exception), at the start of the renderer's next LateUpdate, and on its disable and destroy
  (scene change); a renderer something else switched off is never touched. Stock's scene depth
  camera still sees the ghosts, so a ghost hull in front of the ship still hides its flames.
  Stock's `fxLight` still lights a ghost in its range in the main render (`forceRenderingOff`
  cannot mask a light; accepted). The `_FX*` globals reach only the replacement shaders, so
  ghost materials are untouched by stock's globals.
- Stock-sourced: the scalar and state arithmetic and its constants, the blend, both look sets,
  the shaders and LOD rule, the texture and its speed / scale / obliqueness / bias, the camera
  settings, the occlusion map setup, the reach, the light's settings and drive, and the gates
  (detail level 0 draws no sheath, map view draws nothing, `ThermalColorsDebug` draws nothing).
- Approximated: the density is `body.GetDensity` at the standard temperature, not the vessel's
  `atmDensity` (the ghost has no flight integrator; G.8 item 1); the occlusion box is the ghost's
  bounds (stock boxes the camera distance around the active vessel), at stock's own size; the light
  is a point light one and a half ghost radii ahead of the ghost along its flow, reaching four
  radii (stock's `fxLight`, when it is a directional light, would light the whole scene from the
  ghost's direction), and has no shadows; the glow and char layers
  (rows 7, 8) are driven by the thermal share `FxScalar * state`, as dark below Mach 2.5 as
  before, and stay a later piece.
- Two fires (first build, retired by ruling 3). The first build drew no ghost sheath while
  stock's camera was on, so a ghost beside a hot active vessel wore the active vessel's fire,
  streaming along the active vessel's flow; now the ghost always draws its own and is masked out
  of stock's.
- Build floor. Stock's scalar has no Mach gate: in dense air it rises above 0 at the speed where
  `0.5 * densityFactor(rho) * v^3.5 = p0` (about 198 m/s at Kerbin sea level, full by about
  350 m/s; about 80 m/s on Eve). The old 400 m/s floor (`TrajectoryMath.ReentryPotentialSpeedFloor`,
  read by `HasReentryPotential` at spawn and `ShouldBuildLazyReentryFx` in flight) left a
  300 to 390 m/s low pass with no fire where stock shows 0.6 to 1.0. The floor is now derived from
  stock's own formula: `TrajectoryMath.MinimumAeroFxSpeed` at the densest stock surface air
  (Eve's sea level, 6.24 kg/m^3), less 5 %, about 76 m/s; a unit test keeps its Physics.cfg
  constants equal to the live effect's. More ghosts now build the (particle-free) reentry info.
- Activation against stock's own numbers. The ghost rule fed the 48 in-atmosphere trace lines of
  the `PPS-20c` real side (`log-FxReentryRig.txt`: the vessel's `atmDensity`, Mach, surface speed
  and stock's `FxScalar` / `state`) switches on and off on the same lines and reads within 0.041
  of stock's strength (the log's five-decimal rho moves it that much near the top of the air);
  the reference points read 0 at rho 0, 1.0 at Mach 6, 0.796 at Mach 3.75 (on the ghost's
  standard-atmosphere density at that mark), 0.133 with state 0.40 at Mach 3, 0 at Mach 2.5 and
  Mach 2. Size: the sheath is stock's shader with stock's blended length, edge fade and falloffs
  on the ghost's own meshes, so its length and width relative to the vessel are stock's for the
  same scalar; the rig pictures confirm it.
- Cost, per ghost, before (main) and after (Y1):
  - Before, for every ghost with intensity above 0.02, at any distance: one particle system
    (up to 2000 live particles, 600 to 4000 emitted a second, noise module, world-space
    simulation, one batched draw) and the shell, 4 `DrawMesh` passes over every mesh (4 x N draw
    calls a frame); the build combined every ghost mesh into one emission mesh.
  - After, only for a ghost whose scalar is above 0 and within reach of the camera (stock's 300 m or
    camera distance + 100 when measured; the near ghost range since 2026-12-16, see "Near ghosts
    keep their fire" below), whether or not stock's own effect is on, then capped to the 4
    nearest (see "Y1 cap as built" below; uncapped when first built): no
    particles; one draw call per submesh with a material (about N) on the shared FX camera; one
    depth render of the ghost's box into its own depth texture at stock's occlusion size (512 px,
    1 MB of 32-bit depth, at quality 1 up to 2048 px, 16 MB, at quality 3; depth only, the
    ghost's meshes and whatever sits in the box). Any other ghost keeps only its glow and char (material
    colour writes, as before).
  - While stock's fire is on, per ghost in reach (burning or not): one `GetComponentsInChildren`
    walk and two `forceRenderingOff` writes per renderer per stock camera (mask and restore, two
    cameras), about 4 x R writes for R renderers; every other camera's cull pays one early-out.
  - Shared, once a frame while any ghost draws (never per ghost): the copied depth camera's scene
    depth pass (the pass stock itself pays whenever the active vessel is hot), the copied FX
    camera, which culls only layer 6, and one point light. Created once per scene: the three
    cameras and the light; the depth textures as ghosts need them.
  - Logged: each build writes `Reentry FX built for ghost #<n> "<vessel>": particles=0
    glowMaterials= sheathMeshes=; per frame while its sheath draws: drawCalls= velocityDepthRenders=1
    ...`, and the rate-limited frame line carries `cpuMs=` (the renderer's main-thread time,
    including the mask collection) with the mask and depth-map counts.
- Timing probe (for the before / after rig flight; it belongs in the rig on `fx-x0-spike`, which
  owns the marks, the poses and the isolation seam, not in this PR as a test command, which would
  ship automation for a one-off measurement): at each mark, hold the ghost frame and read 120
  frames of `Time.unscaledDeltaTime` with the sheath on, then 120 with
  `ArmReentryIsolationForOneFrame(st, ReentryIsolation.FireAndShell)` armed every frame (sheath
  off), and log mean and p95 milliseconds plus the renderer's `cpuMs=`; repeat with the same
  recording replayed as 4 and as 8 overlapping ghosts a few seconds apart (no cap: 8 shows the per-ghost scaling), and
  fly the same marks on main's DLL (particles and shell on against the old `fxOff`) for the before
  numbers. The answer is the on minus off difference per mark and per ghost count, before and
  after.
- Fallback. When a stock piece is missing (no `AerodynamicsFX`, no `FXCamera` or no shaders, no
  depth texture support), the ghost draws no sheath and the renderer warns once naming the piece
  (after a second look two seconds later, so the first frames of a scene do not warn); the glow
  and char still run.
- Logs (`ReentryFx`): `Ghost aero FX renderer ready: shaders= detailLevel= layer= stockFxMask=
  stockLight=` once per scene; `Ghost #<n> reentry sheath: <decision> (fx= state= dist= reach=)`
  on every change of a ghost's decision; `Ghost #<n> sheath drawn: fx= state= submeshes= lod=
  alpha= length= color= box=` and `Ghost aero FX frame: offers= drawn= outOfReach= isolated=
  other= light= reach= stockOn= ready= maskGhosts= maskRenderers= lastMasked= maskWriteFailures=
  depthMaps= depthRes= cpuMs=` rate-limited; `Ghost aero FX: hiding <n> ghost(s) (<r> renderers)
  from stock's FX and velocity cameras while stock's fire is on` and its end on a change; the
  depth map creates, releases and resizes; a mask restore on disable / destroy / rebuild; the
  camera and light owner changes. The in-game cell `Y1_ReentrySheath_StockScalarDrivesTheGhostSheath` (category
  `ReentryFx`, in place of the Bug538 particle cell) drives a one-cube ghost root through
  `UpdateReentryFx` on Kerbin and asserts a renderer decision that only stock's gates can refuse.
- Pictures. The rig on `fx-x0-spike` (`FxReentryRig.cs`) captures what Y1 needs, with two
  changes, because it reads `ReentryFxInfo.fireParticles`, which Y1 removes (the branch stops
  compiling once it takes this change): `GhostFlags` drops `fireParticles=` and prints
  `sheath=<lastSheathDecision>` beside `shellMeshes=`, and the ghost `fxOff` frame arms
  `GhostPlaybackEngine.ArmReentryIsolationForOneFrame(st, ReentryIsolation.FireAndShell)` before
  its `yield return null` instead of switching a particle renderer off and swapping
  `fireShellMeshes` (an empty mesh list alone would hide the sheath but leave the ghost light on).
  The rig keeps raising `AERO_FX_QUALITY` to 3 (at 0 the ghost, like stock, draws no sheath:
  `DetailOff`). The after sheet is the re-flown `PPS-20c` `mainA` pair at every mark (`m6`,
  `m375`, `m3`, `m25`, `m2`) plus `mainB` (sheath isolated) to show the ghost's difference is the
  sheath and not the glow; the flight's KSP.log must carry `Ghost aero FX renderer ready:` and, at
  each ghost mark with a scalar above 0, `Ghost #<n> reentry sheath: Draw` (`StockDraws` is gone:
  with the active vessel hot the ghost still draws its own, and the frame line's `lastMasked=`
  reads above 0 while stock's camera is on).

- After flight 1 (2026-11-28, `PPS-20c` run `2026-11-28_0018`, DLL 3fd255f44 from `p9-y1-rig-after`;
  evidence `docs/dev/research/p9-x0-spike-2026-11-27/y1-after/` on `p9-y1-flight-after`). No ghost
  fire is visible at any mark, only the hull. The log shows the renderer ready (3 shaders,
  detail level 3, so LOD 0 as stock's `min(3 - 3, 2)`), `Draw` decisions, `sheath drawn: fx=1.000
  alpha=0.110 length=15.00` on 6 to 15 submeshes, two 2048 px depth maps, stock's camera off for
  every ghost frame (so the slot-0 globals were written as well as the block), no WRN or ERR; the
  ghost materials are `KSP/*` shaders tagged `Opaque` / `TransparentCutout` on layer 0, the same
  tags stock's own vessel draws through the replacement. About +0.3 ms for one ghost.
  - Found and fixed: the rig's timing copies (`#9001`-`#9007`) read `NoMeshes` because the build
    and `RebuildReentryMeshes` kept only parts active at that moment, and a copy is built under an
    inactive root (`sheathMeshes=0`). That is Y1's: any ghost built or rebuilt while hidden lost its
    sheath for good. Both now collect every part; the renderer skips per frame a part that is
    hidden, has its renderer off, or sits on a layer stock's FX camera does not draw
    (`GhostAeroFx.SheathMeshVisible`, layers 0 and 17 from `stockFxMask=0x20001`), for the bounds,
    the decision's mesh count and the submissions alike.
  - Not found offline: stock's shaders and its camera prefab values (`FXCamera` / `FXDepthCamera`
    clear flags, depth, target) are not in the reference DLLs, and both copies take them through
    `Camera.CopyFrom`. Ranked hypotheses, each with what decides it:
    1. The FX copy never reaches the screen: it does not render (its on state lost to the
       per-frame `CopyFrom`, now set again after it and logged once if it was off), or it renders
       into a target or at a depth that is not composited over the main camera. Decided by the
       frame line's `fxCopyRenders=` / `depthCopyRenders=` against `framesCopiesOn=`, the one-time
       `Ghost aero FX camera state:` dump (every camera: on, depth, clear flags, mask, target,
       near / far, parent), and the `SanityUnlit` screenshot (flat magenta on screen proves the
       copy composites).
    2. The copy renders but stock's replacement draws nothing for a `Graphics.DrawMesh`
       submission with a property block. Decided by the capture: `plain` covered above 0 with
       `fx` covered 0.
    3. Occlusion hides it: the copied scene depth pass (decided by the `NoSceneDepth`
       screenshot, and by the capture, which renders with no scene depth at all), or the ghost's
       own velocity depth map reading every fragment as shadowed (decided by the depth map
       picture and its `red=` / `differFromCorner=` line; the ghost's box is its own bounds, 3 to
       5 m, where stock boxes the camera distance, about 30 m).
    4. A shader input only stock's pass provides. Decided by elimination: `fx` covered 0 with
       `plain` covered above 0 and a sane depth map.
  - Diagnostics for the next flight (rig only, play never runs them): the frame line gains
    `fxCopyRenders= depthCopyRenders= framesCopiesOn= mode=`; `Ghost #<n> sheath materials:`
    logs once per ghost build the shader, `RenderType` tag and layer of every submitted material;
    `GhostAeroFxRenderer.RequestDiagnosticCaptureForTesting(label, done)` renders, on the next
    drawing frame, the FX copy alone into a cleared transparent texture twice (stock's
    replacement with the ghost's values, then a flat magenta material (`Unlit/Color`, else `Hidden/Internal-Colored`, else `KSP/Emissive/Diffuse`; named in the log)
    with no replacement), reads back the ghost's depth map (blit, depth in red), and hands the
    pixels plus a report (`Ghost aero FX capture '<label>': ...` with both pixel summaries, the
    depth summary, the camera dump and the shader names) to the rig;
    `SetDiagnosticModeForTesting(SanityUnlit | NoSceneDepth | Normal)` switches the on-screen
    draw. Rig changes (`p9-y1-rig-after`; its 3fd255f44 already reads no removed member): at the
    end of the ghost shots of `m6` and `m375`, before that mark's timing probe (so no shot goes
    late), hold the `mainA` pose on the main ghost, request a capture, wait for the callback (at
    most 310 frames) and write `fxr-diag-<mark>-fx`, `-plain` (`Width` x `Height`) and `-depth`
    (`DepthSize` square) and the report; then grab one frame each in `SanityUnlit` and
    `NoSceneDepth` (`fxr-diag-<mark>-sanity`, `-nodepth`), and set `Normal` again. The copies
    need no rig change.
- After flight 2 (2026-11-28, `PPS-20c` run `2026-11-28_0126`, PASS, rig 218497290 over
  ab72f0e9d; evidence `docs/dev/research/p9-x0-spike-2026-11-27/y1-after-diag/` on
  `p9-y1-flight-after-diag`). Hypothesis 1's first half, 2 and 3 are ruled out: `fxCopyRenders=`
  climbs with `framesCopiesOn=` (3560 against 3556), the FX copy sits at depth 3.02 after stock's
  3, clear `Nothing`, mask `0x40`, target the screen; the offscreen `fx` capture is a stock-like
  orange shell (covered 1.78 %, maxRGB 255,224,86), `plain` the probe's silhouette in magenta at
  the right place, the depth map one disc. On screen neither `SanityUnlit` (magenta) nor
  `NoSceneDepth` (flame) shows anything. So the material, the values, the meshes, their matrices
  and the depth map are right, and the copy renders, but it renders without our meshes.
  - What differs between the two paths is only WHEN the submission is made. The capture submits
    the ghost and calls `fxCamera.Render()` at once. The per-frame path submitted every sheath
    (`Graphics.DrawMesh(..., camera: fxCamera, ...)`) inside the ghost loop and only then ran
    `DriveCameras`: a `CopyFrom` of stock's camera onto each copy and two depth writes every
    frame (`CopyFrom` set the copy's depth back to stock's 3, then 3.02 was written again), plus
    the replacement set or reset. A submission for one camera is held by that camera until it
    renders; the reading is that the per-frame `CopyFrom` or depth re-sort discards what the
    camera holds. Not provable offline: `Camera.CopyFrom`, `Camera.set_depth` and
    `Graphics.Internal_DrawMesh` are `internalcall`s in the 2019.4 `UnityEngine.CoreModule.dll`
    (no managed body), and the Unity manual says only that `DrawMesh` "submits" the mesh for the
    frame. The one measured fact is Parsek's own: U5 (20a) saw a `DrawMesh` from `LateUpdate`
    reach the end-of-frame render, with nothing written to that camera in between, so
    the `LateUpdate` submission itself is sound and the writes after it are what changed. The
    matrix, layer and block are the same on both paths: the ghost positions are final
    by our `LateUpdate` (execution order 10000; the `CameraPreCull` re-apply skips every entry,
    `ShouldProcessGhostPositionReapply`), the layer is 6 in the copy's mask, no shadows either
    way, and the property block is the same slot (none with the sanity material).
  - Fix: the drive prepares every sheath first (depth map render, block, globals), then sets the
    cameras, then runs a rig capture, and submits LAST in the frame (`SubmitPrepared`, the frame
    line's `submitted=`), so no camera write or manual render comes between a submission and the
    copy's own render. The per-frame `CopyFrom` is gone (the copies take stock's settings once at
    build and follow `Camera 00` as its children; per frame only field of view, far clip, the
    replacement and the copy's mask are set), and a depth is written only when it changes
    (`GhostAeroFx.CameraDepthNeedsWrite`). `SanityUnlit` resets the replacement before the
    submissions with no `CopyFrom` after it, so the sanity pass is replacement-free. Not chosen:
    a `CommandBuffer` on the copy, because a replacement shader does not apply to command buffer
    draws (stock's look is its replacement pass), and submitting in the copy's `onPreCull`,
    because nothing writes the copies after our `LateUpdate`. The rig needs no change: its
    capture, sanity and nodepth shots and the normal ghost shots read the fix as they stand.
- After flight 3 (2026-11-28, `PPS-20c` run `2026-11-28_0203`, PASS, rig 0fd539e50 over
  a7b89b3fb; evidence `docs/dev/research/p9-x0-spike-2026-11-27/y1-after-fix/` on
  `p9-y1-flight-after-fix`, sheet `contact-real-before-after-fix.png`). The order fix works: the
  sheath reaches the screen (`submitted=` 6 / 15 / 41, magenta in `SanityUnlit`, flame in
  `NoSceneDepth` and in the normal shots at m6, m375 and m3, no ReentryFx WRN / ERR, every timing
  copy `Draw`). Cost uncapped: about +0.37 / +0.8 / +1.35 ms for 1 / 4 / 8 burning ghosts at m6;
  left alone under the 01:07 ruling. Three look gaps against stock, side camera, same probe:
  1. Mach 3.75 dimmer and narrower. The ghost read fx 0.708 state 0.93 on its m375 shot (UT
     71.90; the values rose to 0.719 by 72.14 while stock's fell); stock read 0.836 state 0.998 at
     UT 71.86 (srfSpeed 1110.2, rho 0.03291) and 0.723 at 72.10. Two speed errors, both proved:
     - Stock's `airSpeed` is `vessel.speed`, which `FlightIntegrator.SmoothVelocity` makes the
       magnitude of the mean velocity of the last `VelSmoothLen` = 10 physics frames, so 4.5
       frames old. With stock's own logged inputs the formula gives 0.796, not 0.836 (xUnit
       `ComputeFxScalar_StocksMach375Reading_NeedsItsSmoothedSpeed`); the 4 % heat flux is a
       speed about 1.2 % (13 m/s) above the instantaneous `srfSpeed`, and the same holds at m375
       end (3.5 %) and m3 (4.7 %). Stock's Mach (and so its thermal blend) is that speed too.
     - The ghost's speed was the bracket's position chord, the mean over a recorder bracket
       (0.51 s average there, up to 3 s): the speed at the bracket's middle. The log shows the
       ghost 2 % slow for its altitude (1217 m/s at 21843 m, stock about 1242 there), and a
       2 % slow speed reproduces the ghost's 0.71 with state 0.93 (xUnit
       `ComputeFxScalar_TwoPercentSlowSpeed_ReadsTheGhostsLowValue`): thin air multiplies the
       scalar by the blend below Mach 3.75, and the blend is Mach.
     Fix: the reentry scalar reads `GhostSurfaceVelocity.SpeedForAeroFx`, the bracket's recorded
     speed magnitudes (the vessel's own `rb_velocityD` plus Krakensbane's frame velocity, the
     vector `vessel.velocityD` is, so surface speed while the world co-rotates) interpolated at
     the bracket fraction 4.5 physics steps (`TimeWarp.fixedDeltaTime`) before the playback UT
     (`StockSpeedFraction`), when the mean of the two magnitudes agrees with the chord within
     1.5 % (2 m/s floor; an inertial pair differs by the body's rotation along the track and
     keeps the chord). Only the point-interpolation path derives it; every other path and every
     other reader keep the chord. The direction stays the chord's. Also: stock's density and
     speed of sound use `GetFullTemperature(altitude, offset)` with the sun and latitude offset
     `GetAtmoThermalStats` gives (`FlightIntegrator.CalculateSunBodyFlux`); the ghost used the
     standard atmosphere's `GetTemperature`. It now takes the same offset at its own position
     (`ReadAtmosphereTemperatureOffset`). Its size at that mark is not logged; the next flight
     logs it.
  2. Base shape. Stock's flame starts as a wide, even bowl around the hull's base; the ghost's
     streaks fan out from a point just under the base, with a weak rim. Value by value against
     the decompiled `FXCamera.OnPreRender` / `LateUpdate` and `FXDepthCamera`, every shader input
     the block carries matches (direction, `_FXColor` alpha `intensity * (lod + 1)`, colour with
     alpha 1, length, edge fade, `obliqueness`, texture speed / scale / texture, depth map,
     matrices, camera position, near 0, far, bias 0.001, `_FXWorld2Velocity`, falloffs, wobble;
     depth map 32-bit `Depth`, white clear, layer 0, forward = effect direction; the depth
     copy's replacement and far clip), except the velocity camera's box: stock sets
     `cameraDistance = max(FlightCamera.Distance, |vesselSize|)` and puts the camera at
     `pivot - effectDirection * cameraDistance` with `orthographicSize = cameraDistance`
     (the rig logged `velocityCam ortho=32.4 far=50.0`), where the ghost used its own size (3 m
     box, 3 m stand-off). A camera 3 m ahead of the hull is the point the ghost's streaks fan
     from, where stock's, 32 m ahead, stream back almost parallel. The shader is not in the
     reference DLLs, so how it reads the stand-off is inferred; the box itself is stock's rule.
     Fix: `GhostAeroFx.VelocityCamBox(size, cameraDistance)` is stock's rule on the main
     camera's distance to the ghost (32 m in the rig's pose, as stock's).
  3. Overall at m6 slightly dimmer: both read fx 1.000 there, so the scalar is not it; most
     likely the same fan spreading the light thinner (item 2). Not proved; the next flight reads
     it.
  - Logged for the next flight, all Parsek-side, no rig change: the `Reentry isolation frame
    applied to ghost #<n>` line (the rig arms it on every B shot, one frame after the A shot)
    now carries `fx= state= speed= speedSource=stock|chord chordSpeed= rho= temp=K tempOffset=K
    mach= rawFx=`; the rate-limited `ReentryFx: ghost #<n> intensity=` and `sheath drawn` lines
    carry the same inputs, the latter also `velFar=`; the capture report adds `fx= state=` and
    `velocityCam ortho= far=` with the inputs. Read beside the rig's real-mark line (`FxScalar=
    state= mach= airDensity= velocityCam ... ortho= far=`).
- After flight 4 (2026-11-28, `PPS-20c` run `2026-11-28_0251`, PASS, rig 903d72696 over
  bec866fca; evidence `docs/dev/research/p9-x0-spike-2026-11-27/y1-after-tune/` on
  `p9-y1-flight-after-tune`, sheet `contact-real-before-after-tune.png`). The inputs track
  stock: m6 fx 1.000 state 1.000 on both, speed 1818.2 (source `stock`) against stock's 1818.0;
  m375 0.806 against 0.836 (0.708 before); m3 0.136 against 0.143. The look is close in colour,
  length, width and direction at m6 and m375. One artifact is left, and two report questions:
  1. A bright V of two converging streaks at the base of the ghost's flame (m6, m375, m3) that
     stock's flame does not show. What the captures show:
     - It is in the offscreen `fx` render (no scene depth) and in `NoSceneDepth`, so it comes from
       the ghost's own submitted meshes and its own velocity map, not the scene depth copy.
     - Laid over the `plain` silhouette (same camera, same pixels, m375): the shield is the 25 px
       band at the base, the chute and probe stack the 12 px bump on top. The V's two streaks
       start right above the shield's top edge, 19 px apart (about 0.75 of the shield's
       diameter), and meet on the axis about 19 px (about 1 m) downstream. Stock's flame has no V;
       its base is a bright rim at the shield's edge, the stack visible but unlit. So surfaces in
       the shield's shadow (its back face, the stack) stream fire on the ghost and not on stock,
       which hides what its occlusion test puts behind the map's surface.
     - The ghost's map (`fxr-diag-m375-depth.png`, 2048 px, box 32.4 m) holds one 43 px disc
       (1.36 m, the shield seen from upstream), red 91 inside and 92 on the rim of 255: on a
       reversed-Z device 32.16 m from a camera standing 32.4 m ahead of the bounds centre, the
       shield's front face. Nothing else is on it. The m375 capture ran with stock's FX camera
       off, so the globals were this ghost's values as well as its block, and every block value
       matched stock's already (flight 3, item 2).
     Not separable from this flight: whether the occlusion test does not act on the ghost's map
     as it does on stock's (its sampling, depth convention or texel), or whether a mesh the ghost
     submits draws where stock's vessel draws nothing. Not proved, so nothing in the look is
     changed. The capture report now separates them (logging only, `RunCapture`):
     - `emptyMap (nothing occludes): covered= rgbSum= vs normal covered= rgbSum=
       pixelsChangedByOcclusion=`: the ghost rendered again with a cleared velocity map. Near 0
       changed pixels means occlusion does not act on the map the ghost hands the shader.
     - one `mesh[i] '<object>'/'<mesh>' <shader>[<RenderType>] L<layer> verts= fxPx= fxSum= d=
       dNear= mapD= texel=(x,y) raw= behindMap=` per visible mesh: what that mesh alone draws
       through the FX shader, and where its bounds stand against slot 0's map at its centre
       texel (`behindMap` > 0: its nearest bound is behind the map's surface, in stock's
       shadow). The mesh with the V's pixels names the source; behind the map and still drawing
       points at the test, in front of it at the map or its placement.
     - the report header adds `slot0SetGlobals=` and `reversedZ=`.
  2. The m6 capture's `velocityCam ortho=2856.5 far=2861.1` was a report bug. It read the shared
     velocity camera after the frame's last map render (slot 1, a ghost 2.86 km out). Each drawing
     ghost renders its own pooled map (`depthPool[slot]`) and its own block carries that map,
     its matrices and its box; `depthMap0` at m6 is ghost #1's (1443 px off the clear, red
     0..92, the same 43 px disc as m375, a 32.4 m box). No ghost reads another's map. The report
     now prints `velocityCam(slot0) box= far=` from slot 0's prepared sheath, and
     `sheathsThisFrame=`.
  3. The ghost 2.86 km out draws under stock's reach: stock's FX camera far clip is
     `max(300, FlightCamera.Distance + 100)`, and at m6 the rig's camera stood about 2.87 km off
     (the copy's `far=2971.74`). Its box is stock's rule on its own camera distance (2856 m, the
     vessel under one texel), as stock would map its own vessel from there. Kept.
  - Review follow-ups in the same change: the per-frame `sheath drawn`, frame and intensity lines
    build their text only when the rate limit lets one out; the materials-logged mark is a flag on
    the ghost's `ReentryFxInfo` (the renderer no longer holds infos); the two camera copies are
    re-parented to stock's FX camera parent (the main camera when that parent is null), with an
    Info line, if a frame finds them elsewhere; a pending capture is finished as abandoned when
    the renderer is destroyed.
  - The rig needs no change: it already logs the whole capture report.
- After flight 5 (2026-11-28, `PPS-20c` run `2026-11-28_0332`, PASS, rig e6427561b over
  fbfb9f0d5; evidence `docs/dev/research/p9-x0-spike-2026-11-27/y1-after-vdiag/` on
  `p9-y1-flight-after-vdiag`). The V is the heat shield's fairing, and the cause is a ghost
  visual parity bug in the recorder, not in Y1's renderer:
  1. Occlusion acts on the ghost's map: `emptyMap ... pixelsChangedByOcclusion=6660` at m6.
  2. The m6 mesh probes: `mesh[5] 'fairing'` (HeatShield1's `ModuleJettison` shroud, KSP/Diffuse,
     480 verts, 1.4 m wide, 0.2 m deep) draws the most fire of any mesh (fxPx 18785, fxSum 1.22M)
     and is the frontmost (dNear 31.95 m, `behindMap=-0.21`, ahead of the shield's own face at
     32.23 m), the same at m375.
  3. (a) The ghost shows that fairing in its ordinary render and the real vessel does not. In the
     no-fire frames (m2 / m25 `mainA`, m3 `mainB`) the real's base rows are 21 px wide, the
     ghost's 27 px with one more row: the 1.4 m fairing ring around the 1.25 m shield. So stock
     draws no fire from it because it is not there.
  4. Why it is there. Stock `ModuleJettison.SetupJettisonState` (decompiled) re-parents an
     `isFairing` + `decoupleEnabled` shroud onto the part on its bottom node at flight start, so
     the fairing travels with that part (here `Decoupler.1`). On the decouple at ut 50.04 stock's
     `DecoupleAction` calls `Jettison()`, which refuses (`checkBottomNode`: the log's "Checked
     bottom node and found an attached part. Unable to Jettison"), so `isJettisoned` stays
     false, but the fairing has already left with the decoupler. The recorder read only
     `isJettisoned` and the shroud transform under the shield's own model (not found once it is
     re-parented), so it recorded no `ShroudJettisoned`; the ghost, built from the launch
     snapshot (`starts shown ... bottomEmpty=False`), kept the fairing to the end.
  5. (b) needs no change: the sheath already skips disabled and inactive renderers
     (`SheathMeshVisible`), so a ghost that hides the fairing stops drawing its fire. (c) was not
     needed.
  - Fix (recorder, both recorders through `PartStatePoller.PollJettisons`): a jettison module
     whose own `jettisonTransform` now sits under a part off this vessel, under no part, or was
     destroyed (`ClassifyJettisonCarrierNotInlined`, pure `IsJettisonCarriedOff`) counts as
     jettisoned, so the decouple records `ShroudJettisoned` for the shield and the ghost hides
     the fairing at that UT. Logged once per transition (`Jettison shroud of '<part>' pid=
     carried off: carrier= carrierPart=`). A shroud re-parented onto a part still on the vessel
     stays shown. Recordings made before the fix keep the fairing on the ghost.
  - Not fixed in Y1: the decoupler's debris ghost did not show the fairing it carried away (it is
     part of the shield's model, not the decoupler's snapshot). Fixed later at playback (todo
     GHOST-DEBRIS-LACKS-CARRIED-FAIRING): a parent-anchored ghost reads its parent's snapshot and
     draws each shroud whose owner is off the ghost and whose bottom-node carrier is on it, under
     the carrier's ghost part at the owner's pose in the carrier's frame
     (`GhostVisualBuilder.PlanInheritedShroudLends`).
  - Review follow-ups in the same change: the three per-frame log lines pass their values in a
     struct to a non-capturing lambda under a cached key (`VerboseRateLimitedComposed<TState>`,
     the per-ghost keys composed once per recording index on the ghost's `ReentryFxInfo`), so a
     suppressed line allocates nothing.
  - Review follow-up of the fix: the native-reading helper is entered only for a module that
     holds a transform (`ReadJettisonCarrier` does the null check in managed code; the Windows
     .NET host throws on entry to a method that names a Unity internalcall, and the
     characterization stubs hold none), and `PartStateSeeder.SeedJettisons` reads the same rule
     (`IsShroudGone`), so a recording that starts after the shroud left seeds it at its start
     rather than emitting it on its first poll (which a switch segment's no-op test would read
     as activity).
- After flight 6, final (2026-11-28, `PPS-20c` run `2026-11-28_0404`, PASS, rig 1f26c8647 over
  60d5cdb04; evidence `docs/dev/research/p9-x0-spike-2026-11-27/y1-after-fairing/` on
  `p9-y1-flight-after-fairing`, sheet `contact-real-before-after-fairing.png`). The fairing fix
  holds: `ShroudJettisoned 'HeatShield1'` is recorded at the booster separation (ut about 49.5,
  `carrier=OtherVessel carrierPart='Decoupler.1'`) and applied on replay; the capture reports
  list no 'fairing' mesh; the ghost's no-fire rect equals the real one (72 km and Mach 2.5
  `[524,282,36,87]` / `[524,352,36,17]` both). The V is gone at Mach 6, 3.75 and 3. Against
  stock: Mach 6 same colour, shell, direction, base width, about the same length and
  brightness; Mach 3.75 same colour, direction and length, a little wider and brighter; Mach 3
  faint on both; 72 km, Mach 2.5 and Mach 2 dark on both. Cost, uncapped (`deltaMs` with the
  sheath on): about +0.3 ms for 1 burning ghost, +0.75 to +0.9 ms for 4, +1.1 to +1.25 ms for 8;
  no cost when nothing burns. Y1's look is done. Left open, each its own todo: perf tuning
  (owner ruling "look correct first, perf later"), recordings made before the fix keeping the
  fairing, and the decoupler's debris ghost lacking the fairing it carried away.

Y1 cap as built (2026-11-28, todo GHOST-REENTRY-FIRE-PERF; C# only; flown green 2026-11-28 run `2026-11-28_1853_PPS-20c-fire-cap`: 8 burning ghosts draw 4 sheaths and 4 glows, 8-ghost cost 0.87 to 0.93 ms).
Owner ruling 2026-11-28 18:15, "Nearest 4, faint glow beyond": full fire on at most the 4 nearest
burning ghosts within stock's fire range; every other burning ghost wears a cheap faint glow.
(The range half is replaced since 2026-12-16 by "Near ghosts keep their fire" below; the cap of 4
and the glow stand.)
- Range (until 2026-12-16; now the floor under the near ghost range, and still the masking's
  reach). Stock's own limit, already the gate: its FX camera's far clip,
  `max(FXCamera.startFarClipPlane 300, FlightCamera.Distance + farClipPlaneBuffer 100)`
  (`GhostAeroFx.StockReach`, `WithinReach` counting the ghost's bounds radius). Stock has no other
  distance rule for the fire; the U8 sweep saw it on a booster 2.8 km off because that far plane
  follows the camera out.
- Cap. `GhostAeroFx.FullFireCap = 4`. The renderer works out every offer's gates and distance
  first (`EvaluateOffers`), ranks each `Draw` candidate by its camera distance, less a lead of
  `max(5 m, 15 %)` when it drew the full fire on the previous selection frame
  (`FullFireRankDistance`, stamped on `ReentryFxInfo.fullFireFrame`), keeps the 4 smallest by one
  insertion pass into a 4-slot buffer (`SelectNearest`: no sort of every ghost, no allocation;
  ties keep the earlier offer), and turns the rest into the new decision `OverCap`. The lead is the
  hysteresis: two ghosts trading places by a few per cent do not swap the fire every frame.
- Glow. A burning ghost whose decision is `OutOfReach` or `OverCap`, with a visible mesh and no
  isolation frame (`DecideGlow`), gets one camera-facing additive quad (`KSP/Particles/Additive`,
  Parsek's soft circle texture, layer 1 TransparentFX so stock's FX cameras, layers 0 and 17, never
  see it), half size 1.6 bounds radii, set 0.35 radii behind the centre along the flow, tinted
  with the sheath's own blended colour times `FxScalar` times 0.35 (`GlowTint`, `GlowHalfSize`).
  One `Graphics.DrawMesh` per glowing ghost, one shared property block, no depth render, no shell
  pass; the quad, material and texture are built once per scene and destroyed with the renderer.
  Map view, thermal-colour debug, detail level 0 and missing stock pieces draw no glow either.
- Light. The one ghost light keeps stock's own rule (`DecideLight`, so detail level 0 and
  thermal-colour debug still light), except that a ghost over the cap glows and lights nothing.
- Logs (`ReentryFx`). The rate-limited frame line gains `candidates= drawn= cap=4 outOfReach=
  overCap= glow=` (`Ghost aero FX frame: offers=...`); a ghost's change to or from `OverCap` writes
  the usual `Ghost #<n> reentry sheath: OverCap (...)` line; `Ghost aero glow built: shader=...
  layer=1 cap=4` once per scene, or one Warn if the shader is missing.
- Tests: `GhostAeroFxCapTests` (the rank lead, the selection with ties and buffer clamps, a
  frame-by-frame swap that must not flicker and a clear overtake that must, the glow gate over
  every decision, the tint and size).
- First flight check: with 5 or more burning ghosts in reach, the frame line reads `drawn=4`,
  `overCap=` the rest and `glow=` the overCap plus outOfReach count, the `deltaMs` with 8 ghosts
  falls to about the 4-ghost figure (+0.75 to +0.9 ms), and the glow is visible but faint on the
  capped ghosts.

Near ghosts keep their fire (2026-12-16, todo REENTRY-FIRE-300M-REACH; flown 2026-12-17 by lanes
GFR-1, FXC-1 and MRW-5; GFR-1 measured the reach's cost). Owner, 2026-12-16: "we should keep the flames visible for vessels
around us up to 100x if there are up to 3, or at least up to 10x if there are many and performance
could be bad".

The rule, as a player meets it (about 2.3 km is the reach; GFR-1 measured its cost, FXC-1 and MRW-5
flew it in a near watch and a rewatch):
- The 4 nearest burning ghosts within about 2.3 km of the camera wear the full fire. Every other
  burning ghost whose model is drawn with its effects (out to 10 km) wears the faint glow.
- This holds at every warp a ghost is drawn at. Up to 50x every ghost is drawn. Between 50x and 100x
  the ghosts within about 2.3 km of your ship (of the watched ghost, while watching) stay drawn when
  at most 3 of them are there; with 4 or more they are hidden, as before. Above 100x, and for ghosts
  farther out than that above 50x, nothing changed: hidden.
- The ghost you watch, and the other vessels of its looped mission, stay drawn at any warp, as before.

What it replaces: of the ruling of 2026-11-28 18:15, "Nearest 4, faint glow beyond", the meaning of
"beyond" (stock's 300 m or camera distance + 100 becomes the near ghost range when that is farther);
of the 50x hide, the stretch from 50x to 100x for up to 3 near ghosts. It does not touch the ruling of
2026-12-02 (steady effects show at every warp the ghost is drawn at), which already gives more than
the "up to 10x if there are many" half asks: many ghosts burn up to 50x.

Why distance. The played log (a far watch, 2026-12-16) has the separated stage going from `Draw` at
253 m to `OutOfReach (fx=0.586 state=1.00 dist=303m reach=300m)` at 1x, before the 10x warp. Lane
FXC-1's run of 2026-12-01 has the same switch on its booster (fx=1.000, 305 m). Gate by gate, for a
stage burning near the viewer:

| Gate | 1x | 10x | 50x | 100x |
| --- | --- | --- | --- | --- |
| Reach 300 m (`GhostAeroFx.StockReach`) | put it out | put it out | put it out | put it out |
| Reach now (`GhostAeroFx.GhostReach`) | full fire to 2.3 km | same | same | same |
| Nearest 4 (`SelectNearest`) | glow for the fifth on | same | same | same |
| Steady effect gate (`SteadyFxSuppress`) | open | open | open | open |
| Mesh hide (`GhostHide`, strictly above 50x) | open | open | open | hid it; open now for up to 3 near |
| Visual range zones | fire and glow end at 10 km | same | same | same |

A watch in an atmosphere is capped at 100x (design-far-watch.md 8.6), so 100x is also the most such a
watch reaches. At 100x a separating stage is past 2.3 km within a fraction of a real second, so what
the rule shows there is short; it lasts for pieces that stay close together.

As built:
- One number: `DistanceThresholds.GhostFlight.NearGhostRangeMeters` (2300, the physics bubble). It is
  the fire's reach and the near range of the warp rule. A lane varies the fire's half through
  `GhostAeroFxRenderer.FullFireReachOverrideForTesting`; there is no setting.
- Measured from where the viewer is THIS frame. The fire reads the camera and the ghost's drawn
  bounds in `LateUpdate` after both were placed. The warp rule runs before the ghosts are placed, so
  it works out the watched ghost's place and every other ghost's at the frame's game time with one
  resolver (`GhostPlaybackEngine.NearWarpViewer.cs`): the watched ghost's transform still holds last
  frame's place, and in a near watch at 100x that is 2 s of flight behind, which made a stage beside
  it strobe above about 1150 m/s (review of PR #3278). A looped watched ghost is read on its own
  clock, one held past its end where its hold draws it. The exception is a looped one anchored to a
  live vessel: it is read from its transform, so from last frame's place (todo
  NEAR-WARP-ANCHORED-WATCH-LAG); on a frame it has no place (it blew up, or nothing holds it yet) the near
  ghosts keep the answers they had. Without a watch the viewer is your ship. The detail level of a
  ghost between 50x and 100x is judged from the same place.
- Near counts drawn moving timeline ghosts, burning or not. A hidden ghost's fire is never worked out,
  so burning ghosts cannot be counted while hidden, and a ghost flaring up would pop others out. Not
  counted, because they keep their own rules: the watched ghost, its loop unit, its successor, a
  coast's takeover, parked ghosts, looped copies and their debris.
- Against flicker at the edges. Reach: a ghost that drew last frame leaves 5 per cent (at least 10 m)
  farther than it enters. Nearest 4: the existing lead, now only for a ghost that drew in the frame before. Light: the
  owner has the same lead. Warp rule: a near ghost leaves 15 per cent farther than it enters, and a
  fourth one has to stay for 10 frames before the three go. This keeps a ghost sitting on a boundary
  from blinking; it does not remove every flicker: a watched loop anchored to a live vessel is read
  from last frame's place (todo NEAR-WARP-ANCHORED-WATCH-LAG), and a ghost that really goes out and
  comes back goes and comes back (FXC-1's booster, 425 m at UT 73.5).
- Copied cameras. The depth and FX copies' far clip stays stock's until a ghost beyond it draws, then
  reaches that ghost (`CopyFarClip`); GFR-1's numbers below include the copies. The masking keeps stock's reach.
  The per-ghost velocity camera's stand-off is held at 300 m or less, so a far ghost's own occlusion
  keeps its texels.
- Cost, measured by lane GFR-1 (`2026-12-17_1943`, stock-minimal, 1280x720, ghosts of 94 meshes at a
  full scalar; `Fire reach case:` lines, `fireFullMs` the fire's share of a frame, `addedMs` what the
  longer reach adds over the old 300 m one). One burning ghost: its fire costs 0.62 ms at 250 m, and
  the longer reach adds 0.46 to 0.58 ms at 550, 1150, 1650 and 2200 m. Four burning ghosts: 3.98 ms
  at 250 m, and the longer reach adds 3.06 to 4.47 ms at the same distances. So a fire past 300 m
  costs about what the same fire costs inside it: the reach does not make a fire dearer, it lets up
  to 4 fires burn that stock put out, and the cap of 4 bounds that. The 2300 m reach stays as built,
  because a shorter trial reach saves nothing per fire, only the fires it puts out. Before, from logs:
  0.998 ms with 2 fires near 250 m, 0.801 ms with one of them a glow. Not separated: the scene depth
  pass out to 2.3 km is inside these numbers, not measured alone, and a slower machine than this PC
  pays more per fire.
- Logs. `Ghost aero FX frame` and `reentry sheath:` lines keep their form; `reach=` now reads the
  ghosts' reach. New: `[Engine] near ghosts at warp: near=<n> limit=3 range=2300m <kept drawn|hidden>
  warp=<r>x`, on a change, and `near ghosts at warp: rule off, warp=<r>x`.
- Lanes for the 50x to 100x half: FXC-1's third leg (a near watch at 100x beside the dropped booster)
  and MRW-5's long jump (a rewatch at 100x beside two stages dropped in space).
- Tests: `GhostAeroFxCapTests` (the reach section, and the source check that the frame uses it),
  `NearGhostWarpKeepTests`, `NearGhostWatchClockTests` (two ghosts side by side up to 9500 m/s at 40,
  60 and 120 fps), `GhostFireReachTimingTests`.

Firefly's flames on ghosts (built 2026-12-24, todo FIREFLY-ON-GHOSTS; PP-73 to PP-76
green 2026-12-25). Owner, 2026-12-24, on the card "Build Firefly's flames for ghosts?": "Flames, sparks and smoke",
the full version, and in words: "lets build it and see how it behaves, i like the long smoke trails; we
can remove effects depending on speed of warp if needed; we're limited to 100x max in atmo anyway". It
replaces the ruling of 2026-12-02 (stock-style flames on ghosts while Firefly draws the real ship)
wherever the installed Firefly can be used; the stock-style fire stays the fallback.

The rule, as a player meets it: with Firefly installed a ghost burns as a real ship does, in its own
direction and strength, with the bow shock, streaks, sparks, debris and the smoke that hangs for up to
10 s behind it. The rules above still say which ghosts: the 4 nearest within about 2.3 km, the faint
glow beyond, at every warp a ghost is drawn at.

As built:
- Nothing of Firefly is in Parsek. `FireflyBinding` (`FireflyCompat.cs`) reads the loaded assembly by
  reflection: its settings, body configs, part colours, loaded shader material and particle prefabs.
  One missing member refuses the whole binding with its name; there is no half effect.
- One more partial of the renderer that draws the stock-style sheath (`GhostAeroFxRenderer.Firefly.cs`):
  same offers, reach, cap of 4, glow and cost line. A ghost that wins a full fire gets a copy of the
  material, an airstream depth map of its own hull and a command buffer on the flight camera at
  `AfterForwardAlpha`, where Firefly draws a real vessel's. Every global the shader reads is set before
  the first draw, so a real ship's buffer and a ghost's cannot leak into each other.
- Strength (`GhostFireflyFx.TargetStrength`) is Firefly's own sum from stock's scalar BEFORE its clamp:
  stock lets it go down to -0.2 in thin air and Firefly's dynamic pressure term cancels exactly that. A
  clamped scalar would light every ghost above Mach 2.5 at a fifth of full strength. It is smoothed as
  on a real vessel, two steps a frame, and carried across a seam hand-over.
- Smoke and sparks live in a frame that travels with the ghost and never turns. Firefly itself runs
  them in the world and adds the vessel's speed against the active one, which holds only while nothing
  but the origin moves; a ghost also moves by warp, by jumps and by origin shifts. The picture is the
  same and no particle is moved by hand. They run on out of sight (Firefly's prefabs pause there, which
  suits smoke that stays where it was laid): paused under the map, the old trail would come back on a
  ghost that has long landed. After the fire the smoke goes on following the ghost until the
  last puff is gone; a jump in time, a loop starting over or a hidden ghost drops it at once.
- Meshes come from the ghost as drawn, and a mesh that is hidden, shown or folded out makes the buffer
  be recorded again (`FoldVisibility`). Parts Firefly leaves bare (parachutes, decals, radial drills,
  a wheel's flare) stay bare; `GhostPartTag` carries the part's name for that and for per-part colours.
- Flame shapes (`atmofx_envelope`), which Firefly hides on a real vessel: a ghost was built from the
  part prefab with them on, a second hull on the shuttles and Bluedog's Apollo. They are hidden on
  every ghost and only the flames use them.
- Cost, measured by PP-76 (`2026-12-25_0245`, modded-bluedog, ghosts of 94 meshes, full trails): one burning
  ghost 0.50 to 0.55 ms a frame, four 2.00 to 2.59 ms, no more than the stock-style fire in GFR-1.
- Warp. Nothing is dropped with speed; the owner allows it if needed. On rails the particles live by
  Unity's clock, which does not run ahead: PP-74 at 25x had smoke on the ghost over 7 s after its fire,
  some 3 minutes of its flight. The smoke runs with the warp now, up to 10x, so it still shows for a
  second (`GhostFireflyFx.ParticleSpeed`); sparks keep their pace. PP-74's third leg gates it at 25x.
- Beyond the 2.3 km reach a ghost has the glow and no smoke, while Firefly burns every loaded ship: a
  dropped booster 3 km ahead leaves a trail the replayed capsule does not fall through (PP-74, `m375`).
- Tests: `GhostFireflyFxTests` (the numbers, the refusal of a changed Firefly, the picture measure), the
  in-game categories `FireflyGhost` (4) and `FireflyGhostCost` (1).

Contrails behind replayed jets (built 2026-12-30, todo CONTRAILS-ON-REPLAYS, lane PP-164; owner's go
2026-12-29). The rule, as a player meets it: with the mod Contrails installed a replayed jet leaves the
trail its real plane would leave at that place now, by the player's settings of the mod: inside the mod's
height band, from each running nozzle, with the mod's width, look and life, at every warp the replay is
drawn at. The replay being watched comes first and has all of its trails, then the nearest while places
are left: 4 nozzles in all in the mod's look `arcade`, 1 in `realistic`. A ship has all of its trails or
none, never a part of them. Engines that burn no air leave none, as in the mod.

As built:
- Nothing is recorded and nothing of the mod is in Parsek. `ContrailsBinding` (`ContrailsCompat.cs`)
  reads the loaded assembly by reflection; one missing member refuses the whole binding with its name.
- Nozzles are found once, when the ghost is built (`GhostVisualBuilder.ContrailNozzles.cs`), and only on
  a part that carries the mod's module: without the mod a ghost has none and costs nothing. The test for
  an engine that burns air and the width (the model's smaller size across the thrust axis, 0.3 to 6 m,
  halved from four nozzles on, a propeller at most 1.2 m) are the mod's own, `ModuleContrail`. A jet
  without a flame of its own (a propeller) gets an engine entry, so its recorded throttle is read.
- `GhostContrails` runs once a frame after the ghosts stand in their final place and before the mod
  builds its mesh. The engine offers each ghost at the end of its effects step, drawn or not. A trail
  grows only behind a ghost that flew on: its replay clock moved with the game's (0.5 s of slack), and it
  covered no more than 5000 m/s. A loop restart, a jump of either clock or a cut therefore ends the
  trail, and the next one starts at the new place, so no line is drawn across the sky.
- A ghost not offered as drawn in a frame (hidden, too far, retired, destroyed, another planet) loses its
  trails in that frame. Losing one lets go of it: the mod ages it out by itself, as behind a plane that
  is gone. A seam hand-over carries the trail on, so it does not break where one recording takes over
  from the next.
- Only the first ship's first nozzle casts a shadow.
- The cap is for the mod's cost, not for Parsek's 0.024 ms: the mod rebuilds every point of every trail
  once a frame on the main thread, about 2 ms for 1000 points on the owner's PC (PP-164 logs both, `cost
  own` and `cost mod`). `PlacesFor` allows 2000 points, counted as full-length trails from the look's life
  and the emit interval, and never more than 4 nozzles: about 4 ms of the 16.7 ms a frame has at 60 fps.
  The first ship may go over it: in `realistic` a plane of four nozzles costs 12 ms, flown or replayed.
- Tests: `GhostContrailsTests` (the rules, the refusal of a changed mod), the in-game category
  `GhostContrails` (3).

Condensation as built (2026-11-28, branch `p9-condensation`, no flight; xUnit
`GhostAeroCondensationTests`). The white condensation of a fast craft in dense air needed no new
draw path: Y1 already draws it.
- Stock's rule (decompiled `AerodynamicsFX`, KSP 1.12.5; dump
  `<umbrella>/logs/decompile/condensation/AerodynamicsFX.cs`). There is one effect, not two:
  `Update` (lines 233 to 250) takes the density factor and sets
  `state = InverseLerp(aeroFXStartThermalFX 2.5, aeroFXFullThermalFX 3.75, mach)`; `LateUpdate`
  (lines 280 to 321) computes `FxScalar = min(1, (0.5 d' v^3.5 - p0) / (5 p0))` and, while
  `state < 1` and the density is under `aeroFXMachFXFadeStart` (0.25), multiplies it by
  `Lerp(a, 1, state)`, `a` running from 1 at 0.25 to 0 at `aeroFXMachFXFadeEnd` (0.0875); then
  every look value is `Lerp(Condensation.x.GetLerp(FxScalar), ReentryHeat.x.GetLerp(FxScalar),
  state)` (lines 411 to 419 for `FXCamera`, 531 and 532 for `fxLight`, 652 and 654 for the
  airspeed noise). `AeroFXState` (dump `AeroFXState.cs`) holds a `MinMaxColor` and nine
  `MinMaxFloat`s (`GetLerp(t)` is `Mathf.Lerp(min, max, t)`), prefab data. So condensation
  is the same `FXCamera`, the same replacement shaders and the same globals (`FXCamera.OnPreRender`,
  dump `FXCamera.cs`) as the flames; only the look set the blend weights differs. Below Mach 2.5
  it is the `Condensation` set alone, from Mach 3.75 the `ReentryHeat` set alone. In dense air it
  starts where the heat flux crosses `p0`: about 198 m/s at Kerbin sea level, 395 m/s at 0.3 kg/m3,
  80 m/s at Eve sea level; under 0.0875 kg/m3 there is none below Mach 2.5.
- What the ghost does. Y1's `GhostAeroFx.ComputeFxScalar` is that arithmetic on the ghost's own
  density, stock-read speed and Mach, and `GhostAeroFx.Blend` is that lerp over the two sets
  `GhostAeroFxRenderer` reads from stock's live `AerodynamicsFX` (`Condensation`, `ReentryHeat`),
  for the sheath block and the light, so a ghost below Mach 2.5 in dense air already wears the
  condensation set with its own direction and strength, with Y1's per-ghost submission, depth map
  and light and no extra cost. The glow and char read only the heat share (`ThermalShare`), dark
  under condensation as stock's hull stays. Proof from a flight already flown: WL-1
  (`2026-11-28_1354`, the Kerbal X ascent ghost) logs `state=0.00` with `rawFx` 0.131 at 3.9 km,
  0.323 at 6.4 km, 0.519 at 10.4 km, the blend from 13 km (state 0.02) and the flames from about
  19 km; each line's logged rho, speed and Mach give its `rawFx` under stock's arithmetic (xUnit).
  It was never on screen because every harness profile sets `AERO_FX_QUALITY = 0`, where stock
  and the ghost both draw no sheath (`DetailOff`, logged on those lines).
- Added: `GhostAeroRegime` and `GhostAeroFx.ClassifyRegime` (none at a scalar of 0 or below,
  condensation at state 0, mixed between, flames at state 1) and `CondensationShare` (scalar times
  1 - state, the twin of `ThermalShare`); `GhostAeroFx.NoteRegime`, called from every
  `DriveReentryLayers`, logs `Ghost #<n> aero regime: <regime> (was <regime>, changes=<n>) fx=
  state= white= heat= speed= ... rho= ... mach= rawFx=` when the regime differs from the one last
  logged for that ghost, at most once a second per ghost (`TryClaimRateLimitSlot`; a change inside
  the second is counted and the next line reports the regime then current), and a stable regime
  costs two compares and no string; `GhostAeroFxRenderer` logs once per resolve `Ghost aero FX
  looks from stock's AerodynamicsFX: condensation color=(...)->(...) length= edgeFade= falloff=
  intensity= wobble= lightPower= | reentryHeat ...`, the prefab values no reference DLL holds.
  Fidelity fix: the density fade under 0.0015 kg/m3 now clamps its lerp as `UtilMath.Lerp` does
  (dump `UtilMath.cs`; stock's multiplier is `ceil(1 / 0.0015) = 667`, so just under 0.0015 its t
  is 1.00017; the ghost was 0.02 % strong there).
- Not on the ghost: stock's airspeed noise (`airspeedNoiseVolume` / `airspeedNoisePitch` sets),
  an `AudioSource` on stock's effect for the active vessel; the camera wobble (`machCameraFX`),
  which shakes the player's camera, not a craft.
- The first picture: a liftoff with a brisk ascent through the lower atmosphere, which every
  stock launch to orbit is (the Kerbal X passes Mach 1 at about 5 km and Mach 2 at about
  10 km), on an install with `AERO_FX_QUALITY` above 0, as the PPS-20c rig sets it (that rig reaches only
  Mach 2 in thin air, under 0.0875 kg/m3, where stock draws no condensation). WL-1
  (`harness/scenarios/WL-1-liftoff-kerbin.toml`, fixture `refly-a-recorded`) flies such an
  ascent; no low pass is needed. The real side for a comparison is the same ascent flown as the
  active vessel; the frame line to read is `aero regime: Condensation` beside `sheath drawn:`.

X4 as built (2026-11-27, no flight; C# only, compiled and unit-tested, never run in KSP). The live
driver is `Source/Parsek/TestCommands/PartParityBurstDriver.cs` (the burst wave) and
`PartParityBurstDriver.Dust.cs` (the dust wave); every decision it takes is in the pure
`PartParityBurstPlan.cs`, covered by xUnit `PartParityBurstPlanTests`.
- Dispatch. A burst or dust run (`IsBurstDustRun`) enumerates through `PartParityBurstDriver.Enumerate`
  (X1's `EnumerateBurstDust` over the install, `explosionPotential` and the `fx_*` groups read from
  each part config) with `PartParityBurstPlan.ExclusionApplies` (family of the run's words, in its
  context). Its wave kinds are `p9:burst` (one case per wave) and `p9:dust` (up to four), a control
  getting its kind from its id even with no subject (`ControlWaveKind`); the admission is
  `PartParityBurstPlan.AdmitWave` (worst wave 60 s burst, 180 s dust: 150 s before the spool-aware
  ignition of the first live run's fixes). `PartParitySweepRunner`
  dispatches a `p9:burst` wave to `RunWave` and a `p9:dust` wave to `RunDustWave`; P8's
  `PartParityFxDriver.RunWave` and the air context's flow are not used (the air admission's pad
  check is, through `DecideAdmission`). A burst or dust control is judged by
  `PartParityBurstPlan.JudgeControl` (the evidence flag `burst-evidence:` / `dust-evidence:`,
  else the setup fault) through X1's judges.
- Burst wave. Four trials per case, real slots 40 m apart north of the band centre at 1600 m, each
  ghost 20 m east of its real slot (`BurstGhostSeparationM`), every real vessel held still by
  `PartParityFxHold.AttachAtSlot`, settled 1.5 s, then every trial triggered in one frame
  (`TriggerAll`, after Update so FXMonger's LateUpdate reads the queue). Real side: `explode` is
  `Part.explode()`, `vessel-explode` every stacked part's `explode()`, root first (stack of 1, 2, 3 or 6 tanks
  along their stack nodes), the `burst-custom` stand-ins have no vessel (`FXMonger.Explode(null,
  slot, potential)` for the real side, Parsek's `SpawnFallbackExplosionFx` / `SpawnPartPuffFx` for
  the ghost: the fallback is production's custom route since the kept stock copy, so the case
  photographs the copy when it is cached and the hand-built fireball only when it is not, and
  `PartParityGhostSeamTests` keeps the hand-built one callable from the fallback alone), `decouple` presses the module's `Decouple` event on a
  tank-decoupler-tank stack (radial decouplers on one tank's side), `joint-break` breaks the joint of a two-part stack. An explode
  family drops its hold first; a decouple keeps it. The ghost side is the production route: the
  trial's ghost built from its live vessel, the Decoupled / Destroyed events from the pids the
  real side lost (`onPartDie`, `onPartJointBreak`), applied through `ApplyPartEvents`; the
  vessel explode is `TryTriggerStockExplosionFxOrCustom` at the terminal power. The shift and
  power controls trigger `TryTriggerStockExplosionFx` directly (3 m north; one prefab index lower,
  `LowerIndexPower`); the late control waits 0.5 s; off, empty and real-vs-real drop the ghost
  event (real-vs-real reads trials 1 / 3 against 2 / 4 of the real side).
- Tagging and schedule. A new FXMonger effect object, and an object the transient-FX record
  holds, is tagged to the nearest of the eight sources (four real, four ghost; record objects to
  the ghost sources only) within `TagRadiusM` (10 m plus half the stack); anything else counts as
  stray. The schedule is trial 1's FXMonger queue entries read in the trigger frame (reflection on
  `queuedExplosions`), offsets in the slot frame from that trial's own source part.
- Capture. One trial per frame, round robin, at end of frame: per side and view the flame render
  (hue rotated for `ctl-burst-hue`) and the smoke matte into the per-bin accumulators, side views
  from 100 m south looking north, top from above, the near views 15 m half-height, far 45 m; the
  burst tile is the run's tile capped at 128 px and has its own capture.
- Dust wave. Up to four engines per wave in the `ground` context: the real engine nozzle down at
  its slot height over the terrain north of the pad (or over the first deep water east of the pad,
  `FindWaterEastM`), its ghost 150 m east, each held by `PartParityFxHold`, the vessel load and
  unpack ranges widened to 15 km for the ocean slot, the propellant cheat on, the engine pressed
  with `Activate` at 100 % independent throttle. The ghost gets an `EngineIgnited` event and its
  dust is driven every frame by `GhostPlaybackEngine.DriveLaunchDustFrame` with the trajectory
  stub: the ghost slot's altitude and, as the ground reference, the terrain altitude under the
  ghost slot (0 over water), not production's latched clearance. Warm-up is P8's plateau rule over
  the real dust coverage; then 16 rounds (32 for real-vs-real, alternate rounds of the real part)
  render the dust and flame layers per view; the footprint and the axis origin are the ground point
  under each slot on both sides. Stock's raycast is read each round by reflection on
  `ModuleSurfaceFX.hit` / `distance` (point and normal in the slot frame, the point from the thrust
  transform) and summarised by `SummarizeRaycast`; no hit sets `dust-no-stock-hit`.
- Setup statuses: `BurstSetupStatus` (`burst-not-triggered` when stock's side drew nothing, a
  joint break needing only its trigger, the empty control always ok), `DustSetupStatus`, and the
  runner's spawn-timeout / died-settling.
- The in-game cell. `SweepStateAcceptanceSet` (no new `[InGameTest]`) runs, from a pad host
  (PRELAUNCH or LANDED within the air admission's pad distance), only the pad half: the label
  `ingame-burst` (every burst word, `contexts=air`, controls) and then `ingame-dust` (`fx=dust`,
  `contexts=ground`, controls), each reset once and resumed step by step until `done` (at most 40
  steps), asserting done and controls ok and logging setup faults; from an orbit it runs as before.
- What the first dev-install or lane run must check (each read in KSP.log, the sidecars and the atlas):
  1. Every case reaches its trigger: `burst case <id>: captured` with `realTagged` > 0 and the
     schedule counts; the potential-0 puff, if the install has one, is expected to read
     `burst-not-triggered`; `burst-custom` writes a null `structure` by design.
  2. No stray objects (`stray=` 0) and no layer-0 / layer-1 effect hidden from the capture; the
     10 m tag radius holds at the 20 m slot pair spacing (no ghost blast tagged real).
  3. FXMonger.Explode with a null part is accepted (the custom real side), and `Part.explode()`
     does not move the source transform before the source is read.
  4. Exploded parts and decoupled halves fall away inside the 4 s window without hitting a
     neighbour trial; the held decoupler stays put.
  5. The radial decoupler authoring (`srfN` attach on one tank) spawns and decouples.
  6. Exploding test vessels leave no recorder side effect (no recording started, no ledger row).
  7. The ocean slot is found and loads with the widened ranges; no building sits near a dust slot;
     no dust from the warm-up lingers into the rounds; no dust renderer sits on layer 15
     (`dust-on-terrain-layer`).
  8. The ghost dust appears at `dust-high` (Parsek's 40 m ground-clearance gate). Obsolete since
     Y3: the ghost follows stock's reach, so at `dust-high` both sides draw nearly nothing.
  9. Frame time and memory with 18 renders per frame (`[PartParity] memory` lines).
  10. Every control reads ok, and after teardown no trial vessel, ghost, hold or effect is left.
- No CHANGELOG entry (test tooling only); no todo entry.
- First live run (2026-11-28, `2026-11-28_1119`, throwaway lane `P9-burst-dust` on main 068c715c7,
  evidence on branch `p9-y-flights`, `docs/dev/research/p9-y-flights/before/`) and the fixes
  (branch `p9-x4-fix`):
  1. Every burst case (47 of 47) logged `trigger: NullReferenceException` and then
     `burst-not-triggered` (realTagged 0, no ghost event; the trial vessels survived to the
     release). Cause: `TriggerAll` subscribed the STATIC `OnPartDie` / `OnJointBreak` to
     `GameEvents.onPartDie` / `onPartJointBreak`; stock's `EventData.Add` builds an
     `EvtDelegate` whose constructor runs `evt.Target.GetType().Name` (decompiled 1.12.5), so a
     static handler throws inside `Add`, before the first trial's trigger and outside its
     per-trial catch. No unit test reaches `TriggerAll` (it needs live vessels). Fix: the handlers
     are instance methods of a `TriggerListener`; the new assembly-wide IL gate
     `GameEventStaticHandlerIlGateTests` reds on any Parsek method that builds a stock
     `OnEvent` delegate over a static method (`ldnull; ldftn static; newobj OnEvent`), the fourth
     time this trap shipped. `PartParitySweepRunner.Guard` now also logs a case's first exception
     whole (`<stage> exception stack: <type, message, stack>`, once per case), and the per-trial
     trigger catches log the exception text with its stack.
  2. Dust: 54 cases ok, 9 `state-timeout: engine not lit 5 s after the press` (the air-breathers
     JetEngine, miniJetEngine, turboFanSize2, all three slots) and 27 `dust-no-stock-hit` (every
     water slot). The jets spool (`useEngineResponseTime`: stock closes `currentThrottle` on the
     request by `Lerp(current, requested, engineAccelerationSpeed * dt)`), so they were lit but
     under the 0.5 throttle check at 5 s (turboFanEngine scraped through at 0.500, its ghost built
     at half throttle). Fix: the dust ignition reuses P8's plume recipe: lit when the recorder's
     ignition predicate holds and `currentThrottle` is within 0.01 of the request
     (`PartParityBurstPlan.DustEngineLit`), with P8's spool press timeout for a spooling engine
     (`DustIgnitionTimeoutFor`: 45 s, longer for a slow spool, capped at 120 s; 5 s otherwise); a
     timeout's detail names the throttle, request, ignition, flameout, thrust and spool rate, and
     the lit line logs the time it took. The dust wave's worst case in the time box rises from 150 s
     to 180 s (the 120 s spool cap plus a minute).
  4. The real side of a `vessel-explode` trial exploded its parts last to first while the ghost
     explodes root first; FXMonger keeps a merged blast's first power and pulls its position
     toward later blasts, so for x6 the two merged blasts landed up to about 5.7 m apart. The real
     side now explodes root first, in the vessel's (and its snapshot's) PART order.
  3. The water no-hit was a driver read bug, not stock: over an ocean stock's physics raycast
     finds nothing and `ModuleSurfaceFX.Update` takes its ocean branch, which sets
     `hit = Water`, `distance` (altitude over the cosine) and `point` while its private
     `raycastHit` stays false; the driver required `raycastHit`, so it read stock's water dust
     (distance 12.0 m, `ScaledFX` 0.19 in the sidecars) as a miss. Fix: a sample is a hit when
     stock's own `hit` is not `None` (`PartParityBurstPlan.DustSampleHit`).

Y4 as built (2026-11-28, branch `p9-y4`, no flight; C# compiled and unit-tested, never run in KSP;
G.8 item 4, todo GHOST-DECOUPLE-PUFF-NOT-STOCK).
- The stock rule (decompiled 1.12.5). `ModuleDecouple.OnDecouple` calls `fx.Burst()` on its FX
  group (`fxGroupName`, default `decouple`) and then decouples the part on its explosive node
  (`explosiveNodeID`, default `top`; `srf` is the surface attach node): `part.decouple()` when that
  part is its parent, `attachedPart.decouple()` when it is a child; an omni decoupler decouples
  every child and then itself. `ModuleAnchoredDecoupler` bursts only with a part on its explosive
  node and has no omni branch. `isDecoupled` is set after the decouple. A joint that breaks with no
  decoupler (a structural failure, a part pulled off) draws nothing. `FXGroup.Burst` is `Play()` on
  each `fxEmittersNewSystem` system plus a `PlayOneShot` of its sound.
- The signal: nothing new is recorded. A recorded `Decoupled` event names the joint child
  (`FlightRecorder.BuildDecoupledPartEvent`), and the ghost's own vessel snapshot holds the rest.
  `GhostDecoupleTopology` (`Source/Parsek/Ghost/GhostDecoupleBurst.cs`) parses it once per ghost,
  lazily (`GhostPlaybackState.EnsureDecoupleTopology`, set by `SetDecoupleSnapshot` at each of the
  three ghost builds: the flight engine, the KSC scene and the co-orbital rig): per part its name,
  parent, `attN` / `srfN` lines and each module's `isDecoupled`. The decoupler facts (module index
  and name, explosive node, omni, FX group) are read from the part PREFAB
  (`GhostVisualBuilder.ReadPrefabDecouplerModules`, `ModuleDecouplerBase`, omni false for an
  anchored decoupler). `ResolveFiredDecoupler` tries the child side, then the parent side: a side
  fired when it has a decoupler module not already decoupled in the snapshot that is omni or has
  the other part of the joint on its explosive node. Reasons logged when nothing fires:
  `plain-joint-break`, `decoupler-faces-elsewhere`, `decoupler-already-fired`, `no-snapshot`,
  `part-not-in-snapshot`. The structure cannot tell a fired decoupler from one torn off at its own
  explosive node, so recordings made since "Y4 torn decouplers as built" (below) also carry the
  fire itself on the event, and the rule above is the fallback for recordings without it.
- What plays. `GhostVisualBuilder.SpawnDecoupleBurstFx` copies each emitter of the prefab's group
  (skipping one on the part root, which would copy the part) at its own pose on the ghost
  decoupler part, at the prefab emitter's world scale, under an unparented `GhostDecoupleBurstFx`
  root; strips KSP's controllers (`StripKspFxControllers`); mutes any AudioSource; `Clear` and
  `Play` once; attaches `GhostWorldSpaceEmitter.AttachOwn` so the cloud stays in the air it was made
  in; destroys the root after the longest `duration + startLifetime + 0.5 s` (1 to 10 s). On stock
  decouplers that is `fx_gasBurst_white`. A missing prefab, group or emitter logs the reason and
  draws nothing. The burst runs before `HidePartSubtree` (the decoupler may be the joint child) and
  only with transient effects allowed and no high warp (`ShouldSuppressVisualFx`). One burst per
  decoupler per (UT, frame) (`IsRepeatBurst`), so an omni separator's several joints burst once; a
  loop replay in a later frame bursts again. Every decision is one Verbose `DecoupleFx` line:
  `Decoupler fired: ... burst=played|none (<reason>)`, `Joint break draws nothing: ... reason=`,
  `Decouple burst already drawn this frame`, `Decouple burst skipped` (decoupler hidden or not on
  the ghost), and `Decouple burst played: ... emitters= lifetime=`.
- The smoke-and-sparks part puff (`SpawnPartPuffAtPart`) is no longer called for a joint break; it
  stays only as the destroyed-part fallback (Y2's to replace). The X4 `burst-custom` stand-in still
  calls `SpawnPartPuffFx` directly. The X4 `decouple` cases' ghost objects are now tagged
  `GhostTransientFxKind.DecoupleBurst` (a fifth `GhostTransientFxRecord.Note` site), and the
  `joint-break` cases' ghosts draw nothing.
- Tests: xUnit `GhostDecoupleBurstTests` (topology reads, every rule branch both ways: stack child,
  parent's bottom node, radial `srf`, omni, already fired, root decoupler, plain break, missing
  snapshot or part; the repeat rule; the lifetime clamp; the state cache);
  `PartParityGhostSeamTests`: the own-effects cell counts five Note sites, and
  `ADecoupledEvent_PlaysTheDecouplersStockBurst_NeverThePartPuff` pins that the Decoupled arm calls
  the burst before the hide and never a puff; `PartEventApplyCharacterizationTests`' every-family
  golden re-pinned (`E057C172E64D18AD`, 437 lines: one `Joint break draws nothing ... no-snapshot`
  line on the transient Decoupled arm).
- Left open: a decoupler torn off by a structural failure at its own explosive joint still bursts
  (the break force is only on the BranchPoint, not the part event; closed for new recordings by
  "Y4 torn decouplers as built" below); a decoupler that fires with nothing on its explosive node
  writes no event, so the ghost draws nothing where stock bursts; the decouple sound is not played
  on the ghost.
- What the first in-game check must look at (the X4 burst wave, `ingame-burst`, from the pad):
  1. A `decouple` case's ghost draws `fx_gasBurst_white(Clone)` on the decoupler, white and
     additive, about 180 to 195 particles visible in the first second and gone after, at the same
     place and size as the real one in the same view (same scale: the copy keeps the prefab's).
  2. The radial decoupler case bursts on the radial decoupler, not on the tank it leaves.
  3. A `joint-break` case's ghost draws nothing (0 ghost FX px), and KSP.log shows its
     `Joint break draws nothing: ... reason=plain-joint-break` line.
  4. Every `decouple` case logs `Decoupler fired: ... burst=played` with `emitters=` at least 1, and
     no `burst=none`; an omni separator, if the install has one, bursts once per firing.
  5. No Unity warning from the copy (a disabled AudioSource, a missing material), and the root is
     gone within its logged lifetime.

Y4 torn decouplers as built (2026-11-28, branch `p9-decouple-force`, no flight; C# compiled and
unit-tested, never run in KSP; todo GHOST-DECOUPLER-TORN-OFF-BURSTS; owner rulings: match stock,
and a decouple stays silent).
- Stock (throwaway rig DCF-1, run 2026-11-28_1843, PASS; key lines in the X0 results branch,
  `docs/dev/research/p9-y-flights/decoupler-force/log-key-lines.txt`). A TD-12 or radial decoupler
  that is FIRED runs `ModuleDecouplerBase.Decouple` / `OnDecouple` and `FXGroup.Burst`, shows 166
  to 189 particles of its decouple FX and fires `onStageSeparation` once. The same decoupler with
  its own joint broken without firing runs no `OnDecouple`, no `Burst`, draws 0 particles and fires
  no `onStageSeparation`; `onPartDeCouple` and `onPartJointBreak` still fire. A plain joint between
  two tanks likewise draws nothing. The rig could not make Unity's physics break the joint (40 m/s
  of push, the joint weakened to 50), so the force cases call stock's own `Part.OnPartJointBreak`;
  that is the method a physics break reaches: decompiled `PartJoint.OnJointBreak` (Unity's
  callback; dumps under `logs/decompile/decouple-force/`) returns while the vessel ignores
  collisions, else fires `onPartJointBreak(joint, breakForce)` and calls
  `child.OnPartJointBreak(breakForce)`, which fires `onJointBreak` for a positive force and calls
  `Part.decouple(breakForce)`; nothing on that path reaches a decoupler module.
- The fire signal is `GameEvents.onStageSeparation` with the decoupler as origin. Decompiled
  `ModuleDecouple.OnDecouple` and `ModuleAnchoredDecoupler.OnDecouple` burst, decouple (the
  synchronous `onPartJointBreak` the recorders write), then fire it, then set `isDecoupled`, all
  in one call at one UT, so the recorder sees it right after the event it wrote. Why not the
  others: `isDecoupled` flips only after the joint break, so the joint-break handler reads it
  false either way and a later read needs the part to outlive the split; a Harmony bracket on
  `OnDecouple` would have to patch every override (the base method returns before the fire) and
  miss a modded subclass; the break force is 0 on the `onPartJointBreak` that `DestroyJoint`
  raises inside `Part.decouple`, and a part torn away when its parent dies has no force at all.
- The recorded shape: the fire state is the Decoupled event's `value` (`DecoupleFireState`,
  `Source/Parsek/Recording/DecoupleFireWatch.cs`): 0 unrecorded (what every Decoupled event wrote
  before, and still the deferred split check's fallback event), 1 fired, 2 not fired. `value` is
  already written and read by both trajectory codecs, so the binary and text layouts, the format
  and the generation are unchanged (an older build reads the number and ignores it). Both
  recorders (`FlightRecorder.RecordJointBreakDecoupledEvent`,
  `BackgroundRecorder.OnBackgroundPartJointBreak`) hand the event they just wrote to their
  `DecoupleFireWatch` (stamped not fired, with the joint's parent pid); their `onStageSeparation`
  handlers (`OnStageSeparation`, `OnBackgroundStageSeparation`) mark every waiting event of that
  UT and call scope whose joint has the origin on either side fired (an omni decoupler's several
  joints all), then drop every wait: a decoupler's joints all break inside its own call, before
  its fire. The call scope (`DecoupleFireWatch.ReadCallScope`: Unity's frame and whether it runs
  in the physics step) keeps apart a joint torn by physics and a decoupler staged on one side of
  it in the same frame's Update before UT moves, which share a UT; a wait from an earlier UT is
  dropped too. One Verbose line per fire:
  `Decouple fire recorded: decoupler '<name>' pid=<pid> events=<n>` (`Recorder`) or
  `Decouple fire recorded on background vessel: ...` (`BgRecorder`).
- Playback: `GhostDecoupleBurst.ResolveFiredDecoupler` takes the event's state. The structural
  rule still picks the decoupler and its module; when it picks one and the state is not fired, the
  choice fires nothing with reason `decoupler-torn-off` (`Joint break draws nothing: ...
  reason=decoupler-torn-off decoupler='<name>' fire=not-fired ut=`). Fired and unrecorded keep the
  structural answer, so recordings without the state behave as before, and the log lines of an
  unrecorded event are byte-identical to Y4's (`fire=` is written only for a recorded state).
- Tests: `DecoupleFireWatchTests` (encoding, the wait: child side, parent side, omni, another
  decoupler, a later UT, a tear in the physics step then the decoupler staged at the same UT, a
  tear then a stage in a later frame, two decouplers of one stage, a shifted or emptied list; the binary and text sidecar round trips;
  `RecordingBuilder.AddDecoupledEvent`), `GhostDecoupleBurstTests` (fired bursts, not fired is
  torn off for a stack child, a stack parent and a radial decoupler, a plain joint keeps its
  reason, unrecorded keeps the structural rule, the playback line carries `fire=not-fired`).
- What a flight must show: the P9 burst lane's decouple cases (`PartParityBurstDriver` builds its
  events unrecorded) still log `Decoupler fired: ... burst=played`; a recorded flight that fires a
  decoupler logs `Decouple fire recorded:` and its ghost bursts with `fire=fired`; a recorded flight
  that tears a decoupler off at its explosive node (a hard landing on a decoupler, an overload) logs
  no `Decouple fire recorded:` for it, and its ghost logs `reason=decoupler-torn-off` and draws 0
  FX particles. No committed fixture holds such a tear: every committed Decoupled event reads
  unrecorded, and all 403 committed `splitCause` lines (`harness/fixtures`,
  `Source/Parsek.Tests/Fixtures`) are `DECOUPLE`, none `BROKE_OFF`.

Y2 as built (2026-11-28, no flight; C# only, unit-tested; G.8 item 2, todo
GHOST-PART-EXPLOSION-NO-SPEED-TERM).
- Stock's rule, from the IL of `Part.explode(float)` (KSP 1.12.5, `ksp-refs`): `num = 0`; if
  `ship_srfSpeed > 1000` then, if `ship_srfSpeed < 200`, `num = 0.12` and skip the next test; then
  if `ship_srfSpeed >= 2000`, `num = 0.25`; then `FXMonger.Explode(this, pos, explosionPotential +
  num)`, the sum in float. No speed is above 1000 and below 200, so the 0.12 step never runs:
  stock adds 0.25 from 2000 m/s surface speed on and nothing below (G.8 item 2 and G.1 row 2 read
  "0.12 or 0.25" from the decompiled C#, whose branch order is mangled). `ship_srfSpeed` is the
  ACTIVE vessel's unsmoothed `srfSpeed`. `FXMonger.explode` raises a power below `minPower`
  (0.001) to it; a merge (within 10 m, same frame) moves the queued blast's position only and keeps
  its power (X0 U1); `LateUpdate` draws `explosions[(int)(Clamp01(power) * 6)]` of the seven.
- The ghost (`GhostPlaybackLogic.PartExplosionPower.cs`): `StockPartExplosionSpeedOffset(speed)`
  is that rule; `StockPartExplosionPower(potential, speed)` sums in float and clamps to [0, 1],
  which keeps stock's prefab and sound index for every sum (a sum at or below 0 lands on index 0
  either way); `ResolvePartExplosionPotential` (`PartEvents.cs`) returns the prefab's raw
  potential, so the clamp now follows the sum instead of preceding it. The speed is the ghost's
  OWN surface speed (G.8 item 2), `PartExplosionSurfaceSpeed(state)`: the speed its reentry fire
  reads (`GhostSurfaceVelocity.SpeedForAeroFx`: the bracket's recorded speeds when they are
  surface speeds, `speedSource=recorded`, else the position chord, `positions` / `orbit` /
  `surfaceHold`), at this frame's UT, which the part-event walk reaches after positioning, so at
  most one frame past the event; no known surface velocity reads 0 (`none`), so no term is
  invented. Below 2000 m/s nothing changes; at or above it a default 0.5 part draws Explosion 4
  (index 4) instead of Explosion 2, a 0 part Explosion 0 instead of Thud 0, a 0.1 part Explosion 1.
  The Space Center fallback and the independent explosion sound take the same power. Per event:
  one prefab lookup (as before), four field reads, one log string.
- Log: every `FXMonger.Explode queued for destroyed part`, `FXMonger.Explode failed` and
  `Fallback explosion spawned for destroyed part` (follow-up a below; was `Particle puff spawned
  ...`) line now ends with
  `potential= srfSpeed= speedSource= speedOffset= power= prefabIndex=`.
- Tests: xUnit `PartExplosionSpeedTermTests` (the rule at every boundary of the IL, the index
  against stock's own arithmetic, the float sum, the speed source, the invariant format, a source
  cell that the destroyed-part path reads the ghost's speed and no active-vessel field) and the
  reworked `GhostAudioTests` bucket cells. The X4 burst wave cannot witness the term: every trial
  is held still, so both sides read 0 m/s and its plans, cases and pins are unchanged.
- What the first in-game check must look at: a ghost whose parts are destroyed at or above 2000
  m/s (a fast reentry breakup, e.g. a Mun return overheating) logs `speedOffset=0.25` with
  `speedSource=recorded` and `prefabIndex=4` for a default part, and draws the larger blast; a
  slower destroyed part logs `speedOffset=0` and its old index; a ghost whose `srfSpeed` sits
  within a few m/s of 2000 is where the ghost's reading (lagged by stock's 10-frame smoothing,
  about 0.1 s) and the real part's unsmoothed one can fall on different sides.
- Y7 follows in its own commit ("Y7 as built" below).

Y7 as built (2026-11-28, no flight; C# only, unit-tested; G.8 item 5, todo
GHOST-CRASH-ONE-LENGTH-SIZED-BLAST). The coordinator's evidence run (`ghost-fx-9-evidence`, run
`2026-11-27_2339`): a real 3-part crash shows small grey blasts, its ghost one Explosion 0
(power 0.20 from `Clamp01(length / 20)`) with a dark cloud and chunks, bigger and darker.
- Stock's crash (IL, as Y2 above): every dying part calls `Part.explode()` ->
  `FXMonger.Explode(part, pos, explosionPotential + speed term)`; `FXMonger.explode` raises a power
  below 0.001 to it, then merges the blast into the FIRST blast queued this frame whose squared
  distance is below `minSqrBlast` (10 m squared): position to the power-weighted mean, power left
  as the first's (never summed); `LateUpdate` spawns every queued blast and clears the queue. So a
  crash's size shows as the number of blasts, never as a bigger prefab.
- The ghost (`GhostPlaybackLogic.VesselEndBlasts.cs`, pure merge `FxMongerBlastMerge.cs`):
  `PlayDestroyedExplosion` writes the explosion anchor to the root as before, then
  `TryPlayVesselEndBlasts` explodes every part still on the ghost (`logicalPartIds`, active part
  transform), in the snapshot's PART order (root first), each at its prefab potential plus the Y2
  speed term from the ghost's own surface speed. In flight with FXMonger live and no pause menu it
  calls `FXMonger.Explode` once per part in one frame, so stock's own merge makes the clusters.
  Under the pause menu or with no live FXMonger it draws the planned blasts
  as silent stock copies, one per part, which the copy path merges the same way (follow-up b below;
  before the session's first flight the planned blasts of `FxMongerBlastMerge.Plan`, hand-built,
  route suffix `-handbuilt`). When no part resolves it
  falls back to the old single blast of `TerminalExplosionPower(length)` (that function, its
  mirrors in `PartParityFxRules` / `partparity.py` and the `burst-custom` stand-ins at L = 1 to 20
  m are unchanged: they still describe that fallback). One summary line per crash:
  `End explosion for ...: parts= skipped= srfSpeed= speedSource= speedOffset= route= blasts=` then
  `[i] power= prefabIndex= sources=` for at most 20 blasts. Cost per crash: one snapshot walk, one
  prefab lookup per distinct part name, one transform lookup and one `FXMonger.Explode` per part,
  as stock pays.
- The X4 `vessel-explode` ghost side now calls `TryPlayVesselEndBlasts` on the trial ghost (the
  length-sized blast only when no part resolves), so the case compares the production route.
- Before and after, default (0.5) parts below 2000 m/s, every part dying in one frame:

  | Craft | Stock | Ghost before Y7 | Ghost after Y7 |
  | --- | --- | --- | --- |
  | 1 part, 2 m probe | 1 blast, 0.5, Explosion 2 (index 3) | 1 blast, 0.1, Thud 0 (index 0) | 1 blast, 0.5, Explosion 2 |
  | 3 parts, 6 m rocket | 1 merged blast, 0.5, Explosion 2 (3 when they die in 3 frames) | 1 blast, 0.3, Explosion 0 (index 1) | 1 merged blast, 0.5, Explosion 2 |
  | 20 parts, 30 m rocket (1.5 m apart) | 1 blast that chases the stack (each merge moves it halfway to the new part), 0.5, Explosion 2; more when the parts die over several frames | 1 blast, 1.0, Explosion 6 (index 6) | 1 blast, 0.5, Explosion 2 |

  At or above 2000 m/s every blast is 0.75, Explosion 4 (index 4); a part of potential 0 or 0.1
  draws index 0 (1 or 2 at speed).
- Residual: stock's parts die over the frames of the impact (a part per contact), so a long craft
  can make several blasts where the ghost, which knows only that the vessel ended, makes them all
  in one frame and so merges more. The recording holds no per-part death time for the parts still
  on the vessel at its end.
- What the first in-game check must look at: a crash ghost logs `End explosion for ghost #N ...
  route=fxmonger blasts=K` with every blast `prefabIndex=3` for default parts, and draws the same
  small grey blasts as the real crash beside it (the 3-part case of run `2026-11-27_2339`); the
  pause menu logs `route=copy-paused`; a ghost whose parts were all removed earlier logs `no ghost
  part to explode` and plays the old single blast.

Y2 follow-ups as built (2026-11-28, from a review of the merged ghost FX work; no flight).
- (a) A destroyed part whose `FXMonger.Explode` cannot run (Space Center, pause menu, a failed
  call) draws `SpawnFallbackExplosionFx(part position, Y2 power, part size)`, the silent stock copy
  (the hand-built explosion before the session's first flight), not the part puff (G.1 row 4
  case b; todo GHOST-PART-DESTROYED-FALLBACK-PUFF). The puff helper stays for the decouple (Y4).
  First check: a part destroyed at the Space Center logs `Fallback explosion spawned for destroyed
  part ... prefabIndex=3` for a default part and draws a full copy, not a 5 px puff.
- (b) The copy path merges as FXMonger does (todo GHOST-STOCK-COPY-NO-MERGE). Stock queues a
  blast in `explode` and spawns the queue in `LateUpdate`; the copy path spawns at once, so
  `StockExplosionPrefabCache.TrySpawn` keeps this frame's copies in a pure
  `FxMongerFrameQueue<GameObject>` (keyed by `Time.frameCount`, emptied by a spawn in a later
  frame): a blast within 10 m of one of them (first match, strictly below 100 m squared, power
  floored at 0.001) moves that copy to the power-weighted mean and returns it with `merged`
  true (its prefab, the first blast's power, stays); `SpawnFallbackExplosionFx` records only a
  new copy. A copy is moved in the frame it was made, before its particles first update, so it
  draws from the merged position. First check: a crash at the Space Center logs `Stock explosion
  copy merged a blast` for parts closer than 10 m and draws as many copies as FXMonger would.
- (c) `StockExplosionPrefabCache`'s two catch blocks destroy what their try made: the
  DontDestroyOnLoad holder with its partial copies in `CaptureFrom`, the instance in `TrySpawn`
  (todo GHOST-STOCK-COPY-CACHE-LEAKS). No player-visible change; no CHANGELOG line.
- (d) Owner rulings on Y2 / Y7 (2026-11-28): Q1 the speed term copies stock exactly (only +0.25
  from 2000 m/s; stock's dead 0.12 step stays dead); Q2 each ghost reads its own recorded surface
  speed, never the player's ship (as the reentry fire); Q3 a crash's blasts stay in one frame, the
  residual under "Y7 as built" accepted; Q4 the Space Center and manual preview end explosions take
  the Y7 route. `ParsekKSC.TriggerExplosionIfDestroyed` and the manual preview's end in
  `ParsekFlightPlaybackHost.UpdatePlayback` call `TryPlayVesselEndBlasts` first (same planner,
  merge, routes and `End explosion for` line) and keep the length-sized blast only when no part
  resolves. The Space Center passes its pause flag as flight does, and its overload returns
  whether FXMonger took a part blast and the loudest planned power
  (`VesselEndBlastLoudestPower`): FXMonger plays its own sound then, otherwise the Space
  Center's one-shot plays at the loudest power. Since 2026-12-27 every route leaves out the parts that
  a piece of the breakup carries on (`BreakupCarriedParts`; none left: no blast and no sound).
  Residual: a Space Center ghost has no surface
  speed source (`PartExplosionSurfaceSpeed` reads `none`), so its blasts and its destroyed parts
  carry no speed term. The manual preview cannot start in the current tree (`isPlaying` is never
  set and `previewRecording` never assigned), so its branch is wired for parity but unreachable.
  First check: a crash replayed at the Space Center logs `End explosion for KSC ghost #N ...
  route=copy-no-fxmonger blasts=K` (or `route=fxmonger`) with `prefabIndex=3` for default parts.

Y3 as built (2026-11-28, branch `p9-y3`; C# compiled and unit-tested, never run in KSP; G.8
item 3, todo GHOST-LAUNCH-DUST-NOT-STOCK). Launch dust follows stock's `ModuleSurfaceFX` /
`SurfaceFX` rule (decompiled, KSP 1.12.5); the pure half is `GhostPlaybackLogic.LaunchDust.cs`, the
raycasts and the drive `GhostPlaybackEngine.LaunchDust.cs`, the emitters
`GhostVisualBuilder.LaunchDust.cs`.
- Sources. At ghost build each engine whose part carries a `ModuleSurfaceFX` gets a
  `GhostSurfaceFxSource` (`EngineFxBuilder.AttachSurfaceFxSources`): the ghost's copy of the
  module's thrust transform (the part's own transform when the name is empty, as stock), its
  `maxDistance`, `falloff` and `fxMax`. `thrustProviderModuleIndex` is mapped to the engine's
  ordinal among the part's `ModuleEngines` (`ResolveSurfaceFxEngineOrdinal`); an index that names
  no engine draws nothing, as stock. An engine that built no FX systems is not in the ghost's
  engine list and so raises no dust either (a known gap, not seen on stock parts).
- Each frame (`DriveLaunchDustFrame`): no lit source returns at once; `GameSettings.SURFACE_FX`
  off, no body, or a ghost above 25 km plus the longest reach (`ShouldProbeLaunchDust`, a cost gate
  over the highest stock terrain) skip; else every lit source casts `Physics.Raycast` from its
  thrust transform along its forward for its own reach on stock's mask `0x40008000`, and
  `ClassifySurfaceFxRay` applies stock's branches: an ocean body with the engine at or under sea
  level draws nothing, a hit above the datum is `LaunchpadFX` (pad), `Wheel_Piston_Collider`
  (nothing) or terrain at the hit's distance, and otherwise over an ocean body a downward axis
  with the engine under its reach is water at `altitude / cos` along the axis. The strength is
  stock's `ScaledFX`, `thrust share * fxMax * (1 - d / maxDistance)^falloff`, the thrust share the
  ghost's throttle times its `thrustFraction` in the ghost's air (stock: current over max thrust);
  zero at or past the reach (stock's water branch can pass a slant distance past it; clamped).
  One deliberate addition: stock runs this only for loaded vessels, whose ground always has a
  collider, but a ghost far from the active vessel can be over land with no terrain collider
  built, where a missed ray would read as sea. So a water result sprays only when the terrain
  height under the sea-level point (`CelestialBody.TerrainAltitude`) is at or below the datum
  (`IsSeaUnderWaterSprayPoint`; an unknown height keeps stock's branch).
- Log. One `Launch dust ghost` Verbose line when the drawn surfaces, a pad hit or the skip reason
  change, at once; a strength-only change (tenths) is rate limited to one line per 0.5 s per ghost
  (`ComputeLaunchDustLogKind` vs `ComputeLaunchDustLogSignature`). A steady frame builds nothing.
- Combine. Each surface's sources feed ONE emitter per ghost (`LaunchDustAggregate`): the
  strength is the clamped sum, one source stands at its own point, normal and push, several at the
  `ScaledFX`-weighted mean with the push times 5, as `SurfaceFX.LateUpdate`. Stock merges only
  hits within about 2.2 m (`mergeThreshold`, squared 5) into one `SurfaceFX`, so one nozzle or a
  tight cluster is identical; a wide cluster draws one cloud at the mean where stock draws one per
  spot. Chosen for cost: at most two emitters (terrain, water) and two builds per ghost.
- Pad. A `LaunchpadFX` hit raises no dust and calls the pad's own `LaunchPadFX.AddFX(ScaledFX)`, as
  stock, so the pad's smoke plays for a ghost lift-off (the pad sums and consumes it per frame).
- Look. The emitter is a copy of stock's own `SurfaceFX` prefab (`WaterFX` over water) from
  `AssetBase.GetPrefab`, instantiated under an inactive holder, its private `srfCloud` / `srfDust`
  / `srfWake` read by reflection, every MonoBehaviour (the stock `SurfaceFX`) destroyed before it
  wakes, audio muted, parented under the ghost root as `ParsekLaunchDust`, world-space systems
  attached to the floating origin (`GhostWorldSpaceEmitter.AttachOwn`). It is driven by stock's
  `LateUpdate` rule (`DriveLaunchDustEmitter`): `LookRotation(push, normal)` at the hit point (any
  surface axis when the push is zero, `ResolveSurfaceFxForward`); dust and wake play, the cloud
  only where the body has an atmosphere; each keeps the prefab's colour with start alpha
  `Lerp(0, 0.5, fxScale)` and its emission untouched; each live dust and cloud particle gets
  `push * (remaining / startLifetime)^0.5` added to its velocity per frame, given on every fourth
  frame as the sum of the pushes since (`LaunchDustPush`). At zero strength the
  emission stops and what was emitted lives out (stock destroys its `SurfaceFX` 10 s later; the
  ghost keeps its emitter for the next burn). Only when the prefab is missing or not that shape
  does a Parsek-built disc stand in, alpha-blended and driven by the same alpha rule; its colour,
  size, speed and lifetime are guesses. Taken from stock: the rule, the reach and falloff per
  part, the alpha, the push, the pad and water branches, the prefabs. Guessed: the fallback's
  look, and the single combined emitter for a wide cluster.
- Removed: the latched launch-site ground reference, the 40 m linear reach, the flat additive
  disc, `SumEnginePower`. `ctl-dust-above-reach` is judged now (`DustAboveReachGhostJudged` true,
  the known-difference list empty, C# and `harness/lib/partparity.py` alike).
- What the first in-game check must look at (rig lane `FX9-3-ground-look-stock` on branch
  `ghost-fx-9-evidence`, case `dust`, the grass lift-off with the LV-T45; the rig finds the ghost's
  dust by the `ParsekLaunchDust` root, whose systems are now its children):
  1. KSP.log shows `Launch dust built for '<vessel>': stock SurfaceFX prefab copy (cloud=True
     dust=True wake=True)`, not the fallback line, and no NullReferenceException from a stock
     `SurfaceFX` (the component must never wake).
  2. The ghost's dust is a faint grey haze like the real one beside it, thinning as the nozzle
     climbs and gone by 30 m along the LV-T45's axis; it no longer lingers as a bright ring.
  3. The haze's place and spread follow the nozzle's ground hit, pushed away along a slope.
  4. From the pad: no ghost dust, the pad's own smoke plays (`padHits=` in the `Launch dust ghost`
     line), and a real vessel on the pad at the same time is not disturbed.
  5. Over the sea (the X4 `dust-water` slot): the `WaterFX` copy builds and the spray sits at sea
     level.
  6. `ctl-dust-above-reach` reads `ok`; the X4 dust wave's controls stay `ok`.
  7. Frame time with several ghosts launching at once (the build is capped per frame; the
     per-particle push runs only while a surface is drawn).

Rig capture fixes (2026-11-28, branch `p9-rig-capture`; C# and harness, compiled and unit-tested,
not flown). The two P9-burst-dust flights of 2026-11-28 (`2026-11-28_1305` on main, `_1325` with
Y2 / Y3 / Y4 / Y7; evidence `p9-y-flights/before2/` and `/after/`) ran all 47 burst and 117 dust
cases and both read INVALID. Every gap was the instrument, not the ghost; no ghost visual changed.
1. The decouple real side counted, but not in the sidecar. `TriggerReal` read the decoupler's
   own FX group emitters (stock's whole decouple effect: `fx_gasBurst_white`, no FXMonger blast)
   into `RealEmitters`, and `MeasureBurst` added their count to `realTagged` for the C# setup
   status only; the sidecar's `trigger.realTagged` wrote `run.RealTagged`, which never held them,
   so `burst_contradictions` read 0 on all 29 decouple cases (`the real side drew nothing on an
   ok decouple case`, INVALID(parity-instrument)). Fix: every tag goes through one counter,
   `PartParityBurstPlan.TagOnce` (counts an object once, the first time it enters its side's
   set), the decoupler's emitters included, so the status and the sidecar read the same number.
2. The ghost stand-ins were never counted. `TriggerGhost` put the custom explosion (and the puff)
   straight into `GhostObjects`; the record pass counted only on a successful `Add`, which the
   object already in the set never made, so every `custom-l*` and `puff` case logged
   `ghostTagged=0` while its ghost drew (the atlases show it). Fix: `TagGhost` through `TagOnce`
   from the trigger and from both passes; the record pass skips an object a trial already holds
   (not a stray).
3. The structure named roots. The real decouple effect is the emitter object
   `fx_gasBurst_white`; the ghost's copy (Y4) carries the emitter's own name under a
   `GhostDecoupleBurstFx` root, so every decouple read `missing-burst:fx_gasBurst_white` +
   `extra-burst:GhostDecoupleBurstFx`. Fix: a tagged effect is named by the objects that hold its
   renderers (`NoteNames`), on both sides; an object with no renderer keeps its own name. FXMonger
   blasts are one prefab on both sides, so the explode families' structure does not move.
4. The decouple gas burst was too small to read. The burst views framed every family for an
   explosion: 15 m near / 45 m far half-height at the 128 px burst tile, 4.3 px a metre, so the
   metre-wide gas cloud drew 12 to 26 px of rings (the atlases nearly empty), where X0's U3 cell
   saw 189 to 433 px a bin at 21 px a metre. Fix: `BurstOrthoM(view, family, sizeM)` frames the
   `decouple` family at `max(3 m, 1.2 x the decoupler's size)` near and 3 x that far (21 px a
   metre for a 1.25 m decoupler, 10.7 for a 5 m one); every other family keeps 15 / 45 m. The
   capture and the measure's `source.diameterPx` read the same framing; Python reads the
   framing off the sidecar, so nothing there moved.
5. The dust layer covered nothing. `DustRound` rendered the `dust` layer once over black; the
   sample rule reads every layer but flame by its alpha byte (`SampleCovered`), and a particle
   shader leaves the render target's alpha at the clear's 0, so stock's dust and the ghost's read
   0 px on all 117 cases (the warm-up's colour count saw stock's cloud: 54k to 58k px on the
   `liquidEngine2` `dust-low`), and the dust rows were empty. Fix: `PartParityFxRules.LayerIsMatted`
   (every layer but flame) and `RenderLayer`: a matted layer is the matte of a render over black
   and one over white (`ComposeMatte`), as the smoke layer always was.
6. The part puff stand-in is retired (coordinator ruling, this branch): its real side is
   `FXMonger.Explode` at the part's potential and its ghost `SpawnPartPuffFx`, which no product
   path called any more (`SpawnPartPuffAtPart` had no caller; the destroyed-part fallback is
   `SpawnFallbackExplosionFx` since Y2, a decouple plays the decoupler's group since Y4). With the
   rig case gone both were dead code and are deleted, with `BuildPuffSmokeBurst` /
   `BuildPuffSparkBurst`, so the `[uncalledInAssembly]` code-facts bound does not rise.
   Re-pointing it at `SpawnFallbackExplosionFx` would duplicate `custom-l*`: the fallback's look
   is by prefab index only (`FallbackExplosionLook.ResolveTier`, the stock copy by the same
   index), and the custom lengths already reach indices 0, 1, 3, 4 and 6, the explode buckets
   0, 0.1 and 0.5 indices 0, 0 and 3. The `puff` state, `StandInPuff` and the planner's loop are
   gone on both sides (`BUILT_STATES`, `STAND_IN_PUFF`); `burst-custom` is 5 cases. Read before
   retiring: the rig did draw and capture the ghost puff (10 to 17 px envelope in bins 0 and 1,
   the X0 measure of the puff itself), it only failed to count it (item 2).
7. Controls. `check_controls` reads a run with `controls=false` (state `off`) as INVALID by
   design ("proves nothing about the instrument"), so the reading lane `P9-burst-dust` runs its
   seven burst and three dust controls (`controls = "true"` on every run step; about 10 more
   waves, inside the steps' slack).
Tests: xUnit `PartParityRigCaptureTests` (the counter, the source pins of every tag site, the
status-equals-sidecar count, the renderer naming, the decouple framing against U3's density, the
matte rule with a dust pixel that a single over-black render misses, the dust round's matte, the
retired puff and the custom indices covering the buckets); `PartParityBurstContractTests` re-pinned
(`burst-custom=5`, no puff case).
What a re-flight must show (`P9-burst-dust`, stock-minimal, controls on): `burst case decoupler...:
captured ... realTagged=4 ... status=ok` on every decouple case (one emitter per trial), no
`burst-not-triggered` on a decouple case, no `missing-burst:fx_gasBurst_white` /
`extra-burst:GhostDecoupleBurstFx`; decouple atlases with a readable cloud (tens to hundreds of
core px a bin in the first second on both sides); `custom-l*` lines with `ghostTagged=4`;
44 burst cases (3 explode, 4 vessel-explode, 5 custom, 30 decouple, 2 joint-break) plus 7
controls, 117 dust cases plus 3 controls; dust atlases with non-empty `real-dust` rows on every
case stock's raycast hit and `ghost-dust` rows where the ghost drew; `controls=ok` on the final
run step of both labels; no recompute mismatch.

Burst and dust controls (2026-11-28, branch `p9-rig-capture`, after the re-flight `2026-11-28_1839`
on the fixes above: every case read right, 0 recompute mismatches; INVALID on five controls only).
Each control and what it catches:
- `ctl-burst-real-vs-real` (the noise floor: a real blast against itself must pass every
  measure) read `centroid-offset` 0.31 to 0.83: at the REAL peak bin a fuel tank's fire-and-smoke
  cloud (30 to 57 px across) wanders a few metres between trial pairs, and the line is 0.3 of the
  part's box (2.5 px). The measure is a placement measure, so it is read where the blast is
  placed: each side's own first core bin. The flight's bins re-read that way: real-vs-real 0.16,
  0.25, 0.15 (passes), `ctl-burst-shift` (3 m off its part: must fail centroid) still 1.62 in the
  top view, the one that sees a north shift, every decouple case under 0.04.
- `ctl-burst-late` (0.5 s late: must fail onset and pass peak area and colour) failed colour, and
  `ctl-burst-hue` (rotated channels: must fail colour only) failed centroid too. Colour was read
  at the REAL peak bin, so a late ghost was compared at a younger phase of the same fire (hue L1
  1.23); its means paired bins by index. Colour and brightness are now read at each side's own
  peak bin and the means over the bins paired by the onset delta, so timing stays onset's and peak
  time's. Re-read: late fails onset, peak time and radius only; hue fails colour only; power and
  shift keep their required failures; off and empty are unchanged.
- `ctl-dust-real-vs-real` (the dust noise floor) read `no real dust core`, and `ctl-dust-off` (the
  ghost's dust hidden: must fail dust presence) read `dust presence passes`: the LV-T45 at 0.2 of
  its reach draws stock's faint haze (`ScaledFX` 0.27, start alpha about 0.14), whose matte never
  reached the smoke line `AlphaCovered` 128; on the same flight every LV-T45 dust case read 0 dust
  core while the warm-up's colour count saw 41k to 52k px. The dust layer now covers at
  `DustAlphaCovered` 16 (the flame line's 16 of 255; nothing drawn composes to alpha 0 exactly).
  Nothing was loosened: each control keeps its required outcome, and the shift, hue, late, power
  and off controls still read their defects.
Open, not a control: `dust-top` (straight down) read 0 dust px on both sides of every case,
`massiveBooster`'s 89k side px included, so stock's `SurfaceFX` dust draws nothing seen from
straight above (by reading, billboards that stay upright); the cross-section measures there
are empty until the view is tilted.
Tests: `PartParityRigCaptureTests` (the centroid at the first core bin against a drifting cloud,
a shift and a late ghost; colour apart from timing against a late and a hue-rotated ghost; the
dust line) and their Python twins `BurstControlMeasureTests`; the burst fixture rebuilt
(`WriteBurstFixture`; the shifted synthetic's top-view offset 0.371 -> 0.366).
The re-flight `2026-11-28_1922` (controls on) read every case right and went INVALID on two
burst controls, both read from the flight's sidecars:
- `ctl-burst-real-vs-real` failed `centroid-offset` 0.32 / 0.35 / 0.35 (side, top, far) at the
  first core bin. The capture was sound (`ghostTagged=0` is by design: its ghost side is the real
  trials of odd 0-based index, `PartParityBurstPlan.RealVsRealTrial` (trials 2 and 4 of that flight's
  four; trials 2, 4, 6 and 8 of the eight it flies now), whose blasts tag as real; both sides' bins are full). The cause is the trial
  count: with four trials each side averaged two blasts, and a fuel tank's first fire core lands
  about 0.2 of the part's box apart from blast to blast (on the side view the four trials'
  first-core centroids sat 0.43 to 0.86 box widths to one side of the source). Every real
  explosion case, four blasts a side, read 0.04 to 0.24 on that flight and 0.04 to 0.27 on
  `_1839`. The control now flies eight trials (`BurstRealVsRealTrials`), four a side, so it
  measures the noise floor at a real case's sample size; no line moved.
- `ctl-burst-power` (one prefab index lower: must fail peak area or radius) read `peak area and
  radius pass`. The lowered blast does differ: its fire is out by bin 3 to 4 (core 0 from bin 3,
  envelope 0 from bin 4) where the real core lasts to bin 6 or 7, and its side-view radius at
  bin 2 is 42 px against 58. Peak area is blind to it (0.98 / 1.10 / 0.99: the largest cores match), and the
  radius is read at the real peak bin, which on this flight was bin 4 (envelope 5933 against 5552
  at bin 3): the ghost bin there is empty, so the ratio read null and never failed. On `_1839` the
  real peak was bin 3, where the ghost still drew, and the ratio read 0.63 to 0.68 (a fail). A
  ghost that draws in the window but not at the real peak is now radius 0 (`RadiusRatio`), a fail;
  a ghost that draws nothing stays presence's. Re-judged over the sidecars of all five P9 burst
  flights (`_1119`, `_1305`, `_1325`, `_1839`, `_1922`) the rule adds `radius` to `ctl-burst-power`
  on `_1922` and to two cases that already failed five or more measures (the inflatable heat
  shield, the retired puff) and to nothing else.
Tests: `PartParityRigCaptureTests` (the radius of a ghost fire out at the real peak, the radius
ratio's null cases, the driver spawning and sampling its own trial count),
`PartParityBurstPlanTests` (`BurstTrialCount`, the eight-trial slots and round robin) and the
Python twins in `BurstControlMeasureTests`.
The re-flight `2026-11-28_2044` (controls on, eight real-vs-real trials) read every case right and
failed one control, on centroid: `ctl-burst-real-vs-real` read `centroid-offset` 0.276 / 0.302 /
0.047 / 0.298 / 0.318 / 0.312 (side flame, side smoke, top flame, top smoke, far flame, far smoke),
the noise floor at four trials a side up to 0.32, over the 0.3 line. Real cases on the same flight
read up to 0.35 on the fuel tanks and 0.41 on `cargostorageunit`, while `ctl-burst-shift` (3 m)
read 1.60. The fail line rises 0.3 -> 0.5 of the source part's box (`BurstCentroidOffsetFail`,
`burstCentroidOffsetFail`; the warn line stays 0.15): over every noise and real-case reading, with
the shift control at three times the line. Re-judged offline over the `_2044` sidecars, not
re-flown. The synthetic bursts follow the rig's proportions: the source box is 4 px against a
16 px blast in C# (`FxBurst.Source`) and 4 px against a 10 px flame in Python (`BURST_SRC`), so
the shifted ghosts read 0.76 and 1.0 with every disc, tile and other measure unchanged (a larger
shift of the same discs crosses the radius fail line first: 1.48 at 6 px in Python). The burst
fixture was rebuilt (`WriteBurstFixture`; atlas unchanged, `source.diameterPx` 8 -> 4, the
shifted top-view offset 0.366 -> 0.733).
`custom-l20`'s far flame view on `_2044` (read 2026-12-01, todo BURST-PEAK-PLATEAU): the case
failed on `colour=peak` (chroma 0.107, hue L1 0.316), with `peak-time=+2bins` (a warn) and
`brightness=0.474` beside it. The fire matches bin for bin (chromaticity, luminance and hue at
the same bin index within a few hundredths); the envelope holds near its top for three bins, the
real's largest at bin 3 (2073 px, bin 4 2049) and the ghost's at bin 5 (2193 px, bin 4 2168,
bin 3 2065), so "the largest bin" picked bins two apart and the peak colour compared a fire two
bins older. The peak is now the plateau's centre and the peak colour is pooled over it (the
`MeasureSide` and `Compare` entries above). Re-judged over the sidecars of all six P9 burst
flights (`_1119` to `_2044`, Python twin, the recorded bins): every burst control reads `ok`
(`ctl-burst-late` still fails onset), `custom-l20` passes colour on all three of `_1839`,
`_1922` and `_2044` (it failed colour at peak on `_1839` and `_2044`), and over all cases colour
fails 44 -> 42, colour warns 61 -> 51, peak-time fails 12 -> 11 and warns 135 -> 117; no part
case gained a fail (`ctl-burst-late` gained a peak-time fail on `_1922`, as a burst 0.5 s late
should).

X8 as built (2026-11-28, branch `p9-fxc1`; C# compiled and unit-tested, never run in KSP; lane
FXC-1 only, FXC-2 and its mission shell not started). The rig is
`Source/Parsek/InGameTests/FxFlightCompareRig.cs`, its pure half `FxFlightComparePlan.cs` (xUnit
`FxFlightComparePlanTests`: mark selection over X0's descent, the shot lists, the camera
placement, the surface basis, the rects and the watch-overlay mask, the differences, the two
controls, the index). It is the X0 rig (`fx-x0-spike`, as re-flown on `p9-y1-rig-after`) made
committed, with these decisions:

- Started by MissionMark labels `fxc1-real` / `fxc1-ghost` (`ParsekTestCommandAddon.MissionMarkImpl`
  calls `FxFlightCompareRig.OnMark`; any other label only stamps its line).
- Fixture (X0 U7): the rig's own teleport on `b1-pad-craft`, the entry X0 and the five Y1 flights
  flew (95 km, 50 km west of the pad, 2.2 km/s, 35 degrees down; peak Mach 7.84, heat shield
  leading, Mach 3.75 at 21 km), not a parked-orbit fixture: it is deterministic to a second, it
  puts every mark 50 to 76 km from the pad host (U10) with no deorbit mission, and a
  Rewind-to-Launch of a parked-orbit tree would replay the orbit too. The splash lands in the sea
  east of KSC, under the descent.
- Marks: `above` (75 km, ctl-aero-cold), `m6` (stands for "peak heating": FxScalar 1.000 from
  Mach 7.17 to 4.13 on X0), `m375` (ctl-aero-hot), `m3`, `m25`, `m2`, `m15`, `splash` (the first
  frame a part touches the water or the vessel reads SPLASHED). Each Mach mark needs a higher
  Mach first; a mark the descent skipped is recorded `missed`, one never reached `not-reached`.
  The booster drops at 45 km; the chute arms after `m15` (or below 5 km), so it never opens in
  the plasma.
- Shots per aero mark: A1..A8 (eight consecutive frames, the distribution), B (real: stock aero
  off; ghost: `ReentryIsolation.FireAndShell`), C (real: and every loaded part's blackbody alpha
  0; ghost: `FireShellAndGlow`), D (real only: restored), rA (rear quarter), bA / bB with the
  booster loaded (bB real only). Layers: aero = A1 - B, glow = B - C, body = C. Splash: S1..S8
  from the splash frame, then t05 / t10 / t20 and h30 at 0.5 / 1 / 2 / 3 s; the recording runs
  4 s past the splash, then the rig commits it (by UT 415 at the latest).
- The real aero switch that holds (X0 U6): `AerodynamicsFX.detailLevel = 0` for the isolation
  frame. Its LateUpdate then takes the disable branch and keeps `fxCamera` and `fxDepthCamera` off
  through the render (decompiled: it re-enables them every frame only while `detailLevel > 0`,
  which is what undid X0's one-frame camera switch). Its light is enabled whenever `FxScalar > 0`
  at any detail level, so the rig turns it off in `Camera.onPreCull` of the main camera, after
  that LateUpdate. Untested in KSP: ctl-aero-hot (A1 - B above the largest A1 - Ak) reads whether
  it holds.
- Poses (fixed to the vessel, the same spec on both sides): main side-on along the root part's
  +X at 32 m, focus on the part (X0 aimed 5 m toward the side ghost); rear (0.8, 0.6, 0.2) at
  40 m; booster side-on to the tank at 60 m; splash 12 degrees above the local horizon from the
  east at 30 m and h30 50 degrees up at 40 m, in the local vertical frame so a bobbing vessel does
  not swing the horizon. The ghost frame is the ghost part of the root part's pid.
- Framing: X0's first-flight "ghost framed much smaller" was the real rect's union with the side
  ghost parented to the probe; the re-flight's probe-only rect agreed to 2 px. FXC-1 builds no
  side ghost (U8's question went to Y1) and logs `framingDeltaPx` (largest edge offset between
  the real and the ghost rect) on every ghost shot. The 'above' frame missing on X0's first
  flight is covered as the re-flight did: the main recording covering the UT is watched by its
  committed index before a visible ghost exists.
- U9's watch label: the overlay box (`WatchModeController.WatchOverlayBox*`, now named
  constants) is a mask in every real-vs-ghost background difference; it stays in the ghost
  pictures (the overlay ignores the UI hide, a product behaviour this lane does not change).
- The replay ends quietly: after the commit the probe's recordings end Recovered and the
  booster's Destroyed, all with no snapshot, so no vessel spawns and no end blast plays beside
  the splash mark.
- Output (the reference page's input, every file in `results/<runId>_shots/`):
  `fxc1-<real|ghost>-<mark>-<kind>.png`, `fxc1-<side>-<mark>-layer-<aero|glow>.png`,
  `fxc1-diff-<mark>-<kind>.png` (kept shots A1, rA, bA and the splash S1 / t05 / t10 / t20 / h30)
  and the index `fxc1-real.fxc.json` (after the real leg) / `fxc1-index.fxc.json` (both legs;
  schema `parsek-fxc/1`: per mark its status, UT, altitude, Mach, density, stock FxScalar and the
  ghost-to-host distance; per shot side, mark, kind, file, pose, isolation, UT and wanted UT,
  rects and framing delta; per control its verdict). `hlib.ARTIFACT_SHOTS_SUFFIXES` harvests
  `.fxc.json`, pinned against `FxFlightComparePlan.OutputSuffix` by
  `test_contact_sheet.test_the_fxc_index_suffix_is_the_one_the_rig_writes`.
- The splash on the ghost side needs PR #2878 (branch `p9-splash`, Y6). On a build without it the
  ghost frames show the probe ghost meeting the water with nothing around it and no `[SplashFx]`
  line; with it the ghost logs `Ghost splash: ghost #N "FXC Probe" ... route=fxmonger` within
  the S1 frame's UT (chute descent about 4 to 6 m/s, above stock's 2 m/s gate). The lane reads
  the splash, never gates it.

What the first flight must show (report-only, nothing gated but both legs finishing):
  1. Every mark shot on the real side (`mark <m> begin` for all 8, or a `missed` /
     `not reached` line naming why), the splash near UT 385, `real end: reason=SplashDwellDone`.
  2. `control ctl-aero-cold mark=above verdict=ok` and `control ctl-aero-hot mark=m375
     verdict=ok` (the detailLevel switch holds), and an m6 `real layers` aero count well above
     its noise.
  3. `GHOST DONE captured=N late=0 missing=0`, every ghost shot within 0.1 s of its real UT,
     `framingDeltaPx` 0 to 2 on the main pose.
  4. The background difference outside the masks near X0's 0.45 to 0.5 % at the quiet marks,
     without the 4100 px of the watch label.
  5. The 2x descent leg's wall time (`flight_efficiency.py`); 4x needs a chute-stability reading.

First flight (2026-11-28, `2026-11-28_1908_FXC-1-reentry-splash-stock`, PASS attempt 1, 713 s
wall, DLL f99d23f6, with PR #2878 merged into the branch): `REAL DONE shots=98 storedFrames=20
files=112 marksShot=8 splash=True end=SplashDwellDone`, peak Mach 7.84, the splash at ut 381.84 (the
probe into the sea at 3.6 m/s under the chute); `GHOST DONE captured=80 late=10 missing=0
files=105`; the ghost's `[SplashFx] Ghost splash:` at ut 381.80 on HeatShield1. Real against ghost
the pictures match at m6, m375, m3 and the splash (sheet on `p9-y-flights` a4028f4f1,
`docs/dev/research/p9-y-flights/fxc1/`). Against the checklist above: item 1 holds (8 of 8 marks,
the splash near the predicted UT); item 2 half: `ctl-aero-hot` read `ok` (the `detailLevel` switch
holds at Mach 3.75), `ctl-aero-cold` read `bad`; item 3 not yet: 10 ghost shots late. Two open
readings (todo FXC1-FIRST-FLIGHT-READINGS, fixed 2026-12-01 on branch `fx-instrument-readings`):

- The ghost layers read `all=-1` on most marks (measured only at m375 aero 9634, m2 81, m15 57 /
  glow 1379): -1 is `DiffAll` on a missing frame, and a LATE ghost shot keeps none. Read: every
  LATE shot was 0.12 s past its UT (above-B, m6-B, m375-C, m3-A8 / B, m25-A8 / B, m2-A8, m15-A8,
  splash-S8), the end of a burst. The real leg took its burst one physics step per frame
  (A1 ... A8 0.02 s apart at about 20 ms a frame); the ghost leg's frames took about 33 ms, so
  Unity ran two fixed steps in many of them and the ghost's burst drifted 0.02 s a shot. Fix: the
  ghost leg caps `Time.maximumDeltaTime` at the fixed step while it shoots a mark (one step per
  frame, the game clock waits for the frame; `ghost frame step locked` / `restored` lines) and
  waits only for a shot still ahead (an empty nested wait cost each shot a frame), so each ghost
  shot lands on its real UT: `2026-12-01_2024` read `late=0`, every ghost shot within 0.02 s.
- `ctl-aero-cold` at `above` read aero 5570 against noiseMax 4199: read from the kept frames, A8
  against B differs by 0 px (B is two frames after A8), and plain frames two apart differ by up to
  129 px; A1 - B is nine frames of the background's own motion. Fix: the cold control compares B
  with A8 against the two-frame noise (`AeroColdVerdict(near, noise2)`, `TwoFrameNoise`), and
  every mark's layer line also logs `near(A8-B)` and `noise2(Ak-Ak+2)` on both sides.
  `ctl-aero-hot` takes the same near-frame rule (`2026-12-01_2004` read the old A1 rule `bad`,
  5534 against 8095 of mostly background motion; `_2024` reads 7673 against 5547, ok). The aero
  layer picture (A1 - B) is unchanged.
- The sheet's "ghost flame dimmer at Mach 3.75" (todo FXC1-MACH375-FLAME-DIMMER): one frame of a
  flicker. Over the eight plain frames of each mark the flame regions agree (red summed in
  thousands, real against ghost: m6 784 / 786, m375 628 / 627, m3 27 / 29; lit pixels 9328 /
  11182, 8309 / 8330, 1314 / 1310; bright pixels at m375 1688 / 1678), while A1 alone read 1036
  real against 544 ghost at m375, both sides swinging by a factor of two frame to frame; the
  ghost's `intensity` 0.823 against stock's FxScalar 0.836. No playback change. Each mark now
  logs `mark <m> <side> flame mean(A1..A8) luminance= lit=` (`FlameMean`, inside the probe rect
  grown 160 px), so the next sheet can read the mean beside the A1 picture. Its first two
  readings (luminance, real / ghost): m375 281582 / 303617 (`_2004`) and 250498 / 202643
  (`_2024`), m6 355159 / 296202 and 346984 / 351722: the ghost within 20 % either way, no steady
  dimming.

### G.8 Found by reading (not flown; each to be confirmed by the first capture)

1. The reentry intensity is not stock's curve, although its comment says it is
   (`Source/Parsek/Ghost/GhostVisualBuilder.HeatAndReentryFx.cs:1083` to `1125`, constants
   `GhostVisualBuilder.cs:35` to `42`). Stock (`AerodynamicsFX`, decompiled):
   `FxScalar = min(1, (0.5 d' v^3.5 - 8e6) / (5 x 8e6))`, then, while `state < 1` and the density
   is under 0.25, `FxScalar *= Lerp(a, 1, state)` with `a = (rho - 0.0875) / 0.1625` (0 below
   0.0875), and a density fade below 0.0015. Parsek: `(d' v^3.5) / (d'(0.1) x (340 x 3.75)^3.5)`,
   zero below Mach 2.5 (line 1094) and a hard cut below 0.0015 (line 1098).
   - At density 0.1 (about 20 km on Kerbin, sound speed about 297 m/s): stock's raw scalar starts
     at about 563 m/s and clamps to 1 by about 939 m/s, but the Mach fade (`a` = 0.077) holds it
     to about 0.57 at 939 m/s (Mach 3.2) and lets it reach 1 only at Mach 3.75 (about 1.1 km/s);
     the ghost is 0.34 at 939 m/s and about 0.6 at 1.1 km/s, and reaches 1 only at 1275 m/s.
   - In air thinner than 0.0875 stock is also dark below Mach 2.5 (the multiplier is `state`), so
     there the ghost's Mach gate agrees with stock; in denser air it does not: at 0.3 kg/m3 stock
     shows white condensation from about 395 m/s and full strength by about 660 m/s, where the
     ghost shows nothing (G.1 row 9).
   - So through most of a reentry the ghost's fire is weaker than stock's, and the condensation
     of a fast pass in dense air is missing. The density also differs a little: the ghost reads
     `body.GetDensity` at the standard temperature (`GhostPlaybackEngine.ReentryFx.cs:140`), stock
     the vessel's `atmDensity`. The streaks were tuned by eye against the current curve (todo
     GHOST-TRANSIENT-FX-RIDE-ACTIVE-VESSEL says so), so a fix re-tunes both together.
2. (Fixed by Y2, "Y2 as built" in G.7: stock's 0.12 step never runs, so the term is 0.25 from
   2000 m/s on.) A ghost part explosion has no speed term (`GhostPlaybackLogic.PartEvents.cs:863`); stock adds
   0.12 or 0.25 to every part's potential by the active vessel's surface speed (`Part.explode`),
   which is the crashing vessel itself when the player flew it. With most parts at the default
   0.5, that can move the prefab index. The faithful input for a ghost is its own recorded surface
   speed at the event.
3. Launch dust (`Source/Parsek/Ghost/GhostVisualBuilder.TransientFx.cs:509` to `592`,
   `GhostPlaybackLogic.SynthesizedMotion.cs:1271` to `1318`, `GhostPlaybackEngine.ReentryFx.cs:197`
   to `212`):
   - it is emitted at the ghost ROOT (line 523), the command pod on most rockets, not at the
     ground where stock's raycast hits;
   - it is a Unity `Circle` shape with no rotation (line 543), which lies in the root's local XY
     plane: for a vessel standing on its long axis (local +Y) that is a vertical disc through the
     rocket, not a ground ring;
   - it uses the additive particle shader (line 513), so grey dust can only brighten what is behind
     it, where dust should occlude;
   - AGL is the root's altitude above ONE ground altitude latched from the first point with a
     finite clearance (line 1271), whatever the engines point at and wherever the ghost is later:
     a landing far from that reference at another terrain height gets no dust or dust in mid-air,
     and a plane rolling on a runway gets dust from engines that point backward;
   - it ignores the surface: the pad (stock: the pad's own FX, no dust) and water (stock: the wake
     prefab) both get the same grey disc;
   - the reach is 40 m (`LaunchDustMaxAglMeters`) with a linear falloff for every vessel; stock's
     is `maxDistance` per part (10 to 100 m on stock-minimal, 50 m by default) along the thrust axis
     with `(1 - d / maxDistance)^falloff` (2 by default, 1.7 on the LV-T45).
   Status 2026-11-28: fixed by Y3 ("Y3 as built" in G.7); the file and line numbers above are the
   pre-Y3 code. Not flown yet.
4. The decouple puff (`GhostPlaybackLogic.PartEvents.cs:636`, `1133` to `1154`) sits on the joint
   child and fires for every recorded joint break (`FlightRecorder.PartEvents.cs:475`), with sparks
   and a size from the child's renderer bounds (line 1151); stock bursts a white gas cloud
   (`fx_gasBurst_white`) on the decoupler that fired, and nothing for a joint that just broke.
   Done by Y4 (G.7 "Y4 as built").
5. (Fixed by Y7, "Y7 as built" in G.7: one blast per part, merged as FXMonger merges; a merge
   keeps the first blast's power, it never sums.) The vessel end explosion's power is `Clamp01(length / 20)`
   (`GhostPlaybackEngine.SpawnDestroy.cs:809`), so every ghost of 20 m or more takes the largest
   prefab; stock's merged part potentials (0.5 each, summed within 10 m, then clamped) also reach 1
   for any cluster of two or more default parts that merge (how long a queued blast can absorb
   later ones is X0 U1), so the two may agree for crashes and disagree for
   small craft and for spread-out breakups. To measure, not yet a finding.
6. Missing on the ghost: the water splash (no `FXMonger.Splash` in `Source/Parsek`), condensation
   (item 1) and the reentry light (`AerodynamicsFX`'s `fxLight`, which lights the active vessel and
   its surroundings in the effect's colour). The splash: Y6, built 2026-11-28 (G.10, "Y6 as built").
   Status 2026-11-28: condensation and the reentry light are drawn since Y1 (G.7 "Y1 design",
   "Condensation as built").

### G.9 Owner rulings (2026-11-26)

- Ruling 1 (was Q1). A ghost shows reentry fire wherever stock would draw it on the real vessel.
  Rev 1's premise that stock draws only on the active vessel was wrong (G.1, "Camera dependence"):
  stock keys the effect on the active vessel's conditions and draws it on whatever the flight
  camera sees near it, a staged booster included. A ghost keys it on its own conditions. For
  anything flying beside the active vessel the two agree; X0 U8 and FXC-1's staged booster measure
  where they part.
- Ruling 2 (was Q2). The Space Center explosion uses stock's own FXMonger prefab, loaded and kept
  from the flight scene, not a hand-built match (fix Y5).
- Build. The comparison is built, then each mismatch it reads is fixed in its own PR with before /
  after pictures (Y1 to Y7), X0 first and X2 after ghost-fx-9 merges; flights run on the
  operator's go only.

### G.10 Y6 design: the ghost water splash (built and flown 2026-11-28, lane SPL-1)

Status: BUILT and flown 2026-11-28 (SPL-1; G.10.8 "Y6 as built" lists where the code
follows reality instead of the text below); G.8 item 6, G.7 fix Y6. Before it, a ghost that came down
on water showed no splash; stock shows one. Goal: the smallest change that makes a ghost part splash the way
stock's does, for every existing recording (no new recorded data), cheap with many ghosts.

Stock (decompile of the harness install, `<umbrella>/logs/decompile/splash/`; file:line below is
in `PartBuoyancy.cs` and `FXMonger.cs` there, `PartBuoyancy.il` is the class's IL, `Part.cs` is
`../p9-x1/Part.cs`).
- Trigger, per PART, in `PartBuoyancy.FixedUpdate` (physics parts only, so never on a packed or
  on-rails vessel): only on an ocean body (535); the part's DEEPEST point is under the water
  (`maxDepth > 0`, 1196; `maxDepth` is the depth of the lowest of the 8 corners of the part's drag
  cube box, `WeightedCenter` / `WeightedSize` or the override cube, in part space, 611-896; a kerbal
  uses its centre, 611); the part is not dead and was not splashed last tick (`!splashed`, 1219).
  Then, once: `localVelocityMag = |rb.velocity| + |Krakensbane frame velocity|` (910),
  `num7 = dot(velocity direction, downAxis) * localVelocityMag`, the descent rate (911, 924, 1233);
  the splash only if `localVelocityMag > 2` m/s (1234) and the part is within 5000 m of
  `FlightGlobals.camera_position` (1245). `splashed` is set either way (1285) and is cleared only
  when the part is clear of the water (1393-1405), so a bobbing part does not re-splash and a part
  that leaves the water and comes back does.
- Strength: `FXMonger.Splash(pos, num7 * 0.1 * maxDimension)` (1282). `maxDimension` is
  `max(size.x, size.y)` of the drag cube size: the IL compares `y` against it twice and stores `z`
  on the second compare (`PartBuoyancy.il:696-726`, the decompiled 386-412), so `z` never wins; the
  collider fallback has the same shape (464-489) and the default is 1 m (311).
- Place: the centre of buoyancy moved along the down axis (1282), then `FXMonger` turns the effect
  to the body's up and translates it to altitude 0 on `FlightGlobals.currentMainBody` (1031-1034,
  and 678-683 for the queued path). Only the horizontal position survives the snap.
- `FXMonger.Splash` (991-1019): with `splashMonger` on (106, the default) the splash is queued
  (`splashMongered`, 1043-1118): `howHard` clamped to 0..1, merged into a queued splash closer than
  `minDistanceFromOtherSplashes` (1.5 m default, 88; `GameSettings.MIN_DISTANCE_FROM_OTHER_SPLASHES`,
  124-127) by power-weighted position, the power kept, or dropped against that splash's timing
  (`minTimeBetweenSplashes`, 90, 1065); `LateUpdate` spawns `splashes[(int)(p * (n - 1))]` with the
  matching `splashSounds` clip (600-720) and adds it to `explosionObjects`, which Parsek's pause walk
  already reaches (`GhostPlaybackLogic.Audio.cs:531`).
- Water crash: the splash is fired BEFORE the crash check (1282, then 1286); a part over the
  crash tolerance is marked dead (1299) and goes through `Part.Die()` (1835-1871), whose body
  (`Part.cs:11615-11912`) calls no `explode()` or `FXMonger` (its `onPartExplode` is the empty
  virtual at `Part.cs:12062`). By reading, stock shows a splash and the part vanishes, no fireball.
  Not seen in a flight yet (Q1 below).

Parsek facts the design leans on.
- A ghost frame: `ApplyFrameVisuals` (`GhostPlaybackEngine.InRangeRender.cs:698`) runs after
  positioning, applies part events first (706), then reentry FX and launch dust in the
  unsuppressed branch (731-732). `suppressVisualFx` covered warp above 10x
  (`ShouldSuppressVisualFx`, `GhostPlaybackLogic.WarpLoopPolicy.cs:99`, `FxSuppress = 10`,
  `ParsekConfig.cs:329`; since owner ruling 2026-12-02, todo GHOST-FX-UNDER-WARP, the flag's warp
  half is `ShouldSuppressSteadyFx`, never true, so steady FX show at every warp, while the one-off
  effects, the splash included, keep that 10x gate themselves) and an unwatched ghost past `FullFidelityRangeMeters` (10 km,
  `ParsekConfig.cs:73`); seeks, hidden primes and watch syncs pass `allowTransientEffects: false`
  (`GhostPlaybackEngine.GhostVisuals.cs:408-411`, `InRangeRender.cs:478`, `:572`).
- Velocity: `lastInterpolatedSurfaceVelocity` with its source (`GhostPlaybackState.cs:211-212`),
  surface-relative in today's axes; the recorded `lastInterpolatedVelocity` (207) is
  surface-relative below the body's inverse-rotation altitude (`GhostSurfaceVelocity.cs:10-13`),
  which covers sea level, so its magnitude is the surface speed there.
- Body and altitude: Y3 reads the ghost's body from `lastInterpolatedBodyName` and its altitude
  from the root's world position (`GhostPlaybackEngine.LaunchDust.cs:144-151`), which holds in
  Relative sections too, where the stored altitude field is a metre offset.
- Endings: the active recorder samples the vessel at its destruction
  (`FlightRecorder.cs:1993-1995`), and a predicted tail on an ocean body ends at the sea surface
  (`BallisticExtrapolator.cs:115-117`), so a Destroyed-in-water ending's last pose is at the water.
  The optimizer cuts a chain row at the first surface contact (version-1 Surface split), so a
  splashdown is usually a ROW SEAM: the descending row ends at the splash and the afloat row starts
  wet (WRC-1's host: row 0 ends at the splash at loop UT 393.14, row 1 is afloat,
  `harness/scenarios/WRC-1-watch-row-change-overlap-loop.toml:43-47`). The past-end path positions
  the ghost at its endpoint and then calls `TriggerExplosionIfDestroyed`
  (`GhostPlaybackEngine.Completion.cs:126`, `:170`); a Destroyed part event goes through
  `ApplyDestroyedPartEvent` (`GhostPlaybackLogic.PartEvents.cs:161-169`) to `FXMonger.Explode`
  (`PlayPartDestroyedFxAtPart`, 895-970).

#### G.10.1 Trigger

Per part, stock's edge, evaluated on the ghost's own geometry, behind cheap per-ghost gates.
1. Where. A new `UpdateGhostSplash` runs in `ApplyFrameVisuals` BEFORE `ApplyPartStateForFrame`,
   only when the frame is unsuppressed and `allowTransientEffects` is true, so a part that dies on
   its water entry this frame (its Destroyed event hides it) splashes first, as stock fires the
   splash before the crash check. Flight scene only (G.10.2 for the others).
2. Per-ghost gates, in order, each a constant-time read, none allocating: the scene is flight and
   the warp is not on-rails warp (stock packs the vessels there, so no `PartBuoyancy` runs; physics
   warp up to 4x evaluates); the pause menu is not open (`state.audioPaused`); the body has an
   ocean; the root altitude is inside the band `[-(extent), extent + 50 m + speed * 0.5 s]`, where
   `extent` is the ghost's half-size (below). Above the band the ghost is marked all-dry with one
   flag, without touching the per-part list. A Mun or Duna ghost stops at the ocean read; a Kerbin
   ghost in orbit stops at the band.
3. Continuity, the one rule for loops, rewinds, seeks, warp and rebuilds: the ghost keeps the
   playback UT of its last evaluation. If there is none, the UT went backward, or the step is longer
   than `SplashMaxStepSeconds` (0.5 s; 4x physics warp at 20 fps is 0.2 s), the frame RESEEDS: every
   part's wet flag is set from the current pose and nothing fires. A loop wrap, a ghost rebuilt for
   a new cycle or after distance LOD, a time jump, a stretch skipped under rails warp or the pause
   menu, a seek: each lands on a reseed, so time jumping past a crossing never splashes and a
   ghost that appears already afloat never splashes. One splash per real crossing per replay of the
   flight (each loop cycle and each overlap copy is a real replay, and each has its own state).
4. Per part (inside the band only): the deepest corner altitude of the part's box,
   `centreAlt - 0.5 * (|up . X| sx + |up . Y| sy + |up . Z| sz)` (X, Y, Z the ghost part's axes,
   s the box size, centre the box centre in world), which is exactly stock's 8-corner minimum
   (611-896) for three dot products; a kerbal uses its centre. Wet means at or below 0 (the sea
   datum; stock's `waterOffset` and PQS level offset are dropped, the effect snaps to 0 anyway).
   A dry -> wet edge is a CANDIDATE; a part that goes dry is reset, as stock.
5. Candidate -> splash, stock's gates: speed above 2 m/s; the part within 5000 m of
   `FlightGlobals.camera_position` (in watch mode the camera is the watch camera, so a watched ghost
   splashes wherever it is; Parsek's 10 km FX range is wider than this gate); the ghost's body is
   `FlightGlobals.currentMainBody` (`FXMonger` snaps to that body; any other is skipped); the sea
   is under the point (`body.TerrainAltitude` at or below the datum, Y3's
   `IsSeaUnderWaterSprayPoint`, `GhostPlaybackLogic.LaunchDust.cs:244`, read only on a candidate,
   because a ghost far from the active vessel can be over land with no terrain built under it); and
   at most `MaxGhostSplashesPerFrame` (8) splashes across all ghosts this frame, an engine counter
   reset per frame like `frameLazyReentryBuildCount` (`GhostPlaybackEngine.cs:97`, `:1102`). A gate
   that fails still sets the part wet, so it is that crossing's answer, as stock's `splashed` flag.
6. Endings. Three paths end a ghost on the water without a normal frame showing the crossing, and
   each runs the same per-part evaluation once with an END MARGIN (wet when the deepest corner is
   within `max(1 m, descent * 0.1 s)` of the datum), on parts not yet wet: the past-end path
   (`HandlePastEndGhost`, after `PositionGhostAtRecordingEndpoint` and before
   `TriggerExplosionIfDestroyed`), which serves a row seam (the descending row's last pose has its
   lowest part at the water) and a Destroyed ending; the loop copy's own end
   (`GhostPlaybackEngine.LoopCopyEnds.cs`, the same place); and a Destroyed part event on an ocean
   body (in the Destroyed case at `GhostPlaybackLogic.PartEvents.cs:161`, before its explosion). The
   successor row seeds wet on its first frame (rule 3), so a seam never splashes twice.
7. Per-ghost cache (`GhostSplashInfo`, an instance field of `GhostPlaybackState`, reset with the
   state, never static): built lazily the first time a ghost passes the ocean gate below 1000 m,
   under the engine's per-frame lazy-build cap: for each part in `logicalPartIds` its ghost
   transform, box centre and size, `maxDimension`, kerbal flag and wet flag; `extent` = the largest
   `|part offset from root| + half box diagonal`; the last evaluated UT. A part whose transform is
   inactive (destroyed, decoupled away) is skipped. The build walks the snapshot once and looks a
   part name's drag cube up once (cached per part name for the process, a static with a lifetime
   entry).
8. Part size, from the part prefab (`PartLoader.getPartInfoByName(name).partPrefab.DragCubes`): the
   cube named `Default` if present, else the only cube, else the first (a deployable's weights
   follow its module state in stock; the first cube is a named residual). No cube (procedural
   fairings): a 1 m box at the part origin, stock's own default (311). `maxDimension` is
   `max(size.x, size.y)`, copied with stock's quirk (the precedent: Y2's speed term copies stock
   exactly, owner ruling Q1 2026-11-28). Not shielded by a fairing or bay: the ghost has no
   shielding flag, so a shielded part may splash where stock's would not (a residual; FXMonger
   merges it with the fairing's own splash when they are within 1.5 m).

Cost per ghost per frame: away from an ocean body, one bool; over an ocean body outside the band,
one vector subtraction and magnitude; in the band, three dot products per part for the seconds a
ghost spends near the water, and for a floating ghost every frame it floats (no fire, the speed
gate fails first on a candidate only). No allocation per frame; the cache is built once per ghost.

#### G.10.2 Effect route

- Flight: `FXMonger.Splash(boxCentreWorld, howHard)` through a new
  `GhostVisualBuilder.TryTriggerStockSplashFx` beside `TryTriggerStockExplosionFx`
  (`GhostVisualBuilder.TransientFx.cs:364`, same `IsFxMongerLive` check at 332, the call in a
  try/catch, a `GhostTransientFxRecord.Note` with a new kind `StockSplash = 5` for the rig).
  `howHard = descent * 0.1 * maxDimension`, unclamped (stock passes it so; FXMonger clamps).
  Descent and speed: `lastInterpolatedSurfaceVelocity` dotted with the part's down axis and its
  magnitude when its source is not None; otherwise the descent from the root altitude step between
  this frame and the last evaluated one (floating-origin safe, both from the root's distance to the
  body centre) and the speed from `|lastInterpolatedVelocity|`; the line names which. One velocity
  for every part of the ghost (stock reads each part's rigidbody; the ghost's rotation term is a
  residual). The pause walk already reaches the splash's sound (`explosionObjects`).
- Space Center: skip, logged once per ghost. Stock simulates no vessel there, and stock's own
  5000 m camera gate would refuse nearly every splash seen from the KSC camera (AIR-1's splash is
  about 9 km from KSC). The alternative (silent copies of `FXMonger.splashes` beside the explosion
  copies, plus a one-shot sound) is Q2.
- Tracking Station and map: no ghost meshes, nothing to splash.
- Watch mode needs nothing of its own (rule 5).

#### G.10.3 Logging

Tag `SplashFx` (new; `scripts/arch/log_tags.json` refreshed). Formats invariant (a unit test
reads them).
- Firing, the one literal a flight asserts on, one line per ghost per firing frame (batch
  convention): `Ghost splash: ghost #N "<vessel>" cycle=C trigger=edge|end|part-destroyed
  fired=K skipped=S speedSource=positions|hold|orbit|altitude-step route=fxmonger` then, per
  splash (at most 8), `[pid=P part='<name>' speed=F1 descent=F1 maxDim=F2 dimSource=dragcube|default
  howHard=F3 prefabIndex=I/n camDist=F0]`. Verbose; bounded by the per-part latch and the frame cap.
- Gates, `Ghost splash gate: ghost #N reason=<r> ...`, VerboseRateLimited keyed per ghost and
  reason (5 s): `reseed-first|reseed-backward|reseed-jump dt=`, `rails-warp`, `paused`,
  `not-main-body`, `no-fxmonger`, `ksc-scene`, `frame-cap`, `stock-call-failed <msg>`; the
  per-candidate refusals (`slow`, `camera-far`, `not-sea`) are counted into the firing line's
  `skipped=` and, on a frame where nothing fires, one rate-limited gate line with the counts. The
  ocean and band gates log nothing per frame (standing conditions); the cache build logs once:
  `Ghost splash info built for ghost #N: parts= kerbals= extent= dragcube= default=`.
- `Ghost splash: ` (colon, space) occurs in no gate line, so a regex on it counts only splashes.

#### G.10.4 Tests

xUnit, pure `internal static` in `GhostPlaybackLogic.Splash.cs`, `Source/Parsek.Tests/GhostSplashTests.cs`:
- `ResolveSplashFrameMode(lastUT, ut, maxStep)`: first, backward, jump, equal UT and a normal step.
- `ShouldEvaluateGhostSplash(scene, suppressVisualFx, allowTransient, paused, railsWarp)` reasons.
- `IsInSplashBand(rootAlt, extent, speed)` edges, NaN.
- `DeepestBoxCornerAltitude` against a brute-force 8-corner minimum over random rotations; kerbal.
- `ResolveSplashEdge(wasWet, deepestAlt, margin)`: dry->wet fires once, wet stays quiet, wet->dry
  resets, the end margin.
- `StockSplashMaxDimension(size)`: `z` larger than `x` and `y` is ignored (the IL quirk, cited).
- `StockSplashStrength(descent, maxDim)` and `PassesStockSplashSpeedGate` (2 m/s exclusive),
  `PassesSplashCameraGate` (5000 m exclusive), `SplashEndMargin`.
- `ResolveSplashPrefabIndex(howHard, n)` mirrors `FXMonger.splash` (1029-1030): clamp, floor, NaN.
- The descent fallback from an altitude step; the frame cap.
- The firing and gate formatters under `de-DE`.
- A source gate: the splash path calls `FXMonger.Splash` and reads no `FlightGlobals.ActiveVessel`
  field, and `UpdateGhostSplash` sits before `ApplyPartStateForFrame` in `ApplyFrameVisuals`.

Filming. The host is `harness/fixtures/saves/air-circuit-recorded`: AIR-1's Mallard glides onto
the sea east of KSC (`terminalState = 2`, `persistent.sfs:729`), and WRC-1 measured its loop clock
(row 0 ends at the splash, loop UT 393.14; launch 0 at 440.74, so the splash at 803.14; the real
Mallard floats at the splash point, so the ghost is near the active vessel and in the watch range,
WRC-1 header 40-61). A new lane `SPL-1-ghost-splash-mallard` (no `SPL-` spec on any fetched
remote branch, checked 2026-11-28) reuses WRC-1's steps without the overlap: LoadGame focus on
the Mallard, a loop at a cadence above the span, EnterWatchMode, WarpToUT to splash - 15 s at 10x,
then 1x through the splash: requires `Ghost splash: ghost #[0-9]+ "Mallard" .*trigger=(edge|end)
fired=[1-9]` and `route=fxmonger`; a second cycle crossed at 10x requires the `rails-warp` gate
line and no second `Ghost splash: ` line in that window (the warp control). Report-only, tier
operator until flown, a screenshot at the splash. For the owner to watch, `make_watch_lane.py` over
the same host with `--hold`. The capsule splash (FXC-1, real beside ghost) and a burst-rig `splash`
case in X4's `dust-water` slot (a held part released onto the sea at 8 m/s, its ghost driven
through the production evaluator, both FXMonger queues read) come later with X8 / X4.

#### G.10.5 Files and steps

1. `Source/Parsek/Ghost/GhostPlaybackLogic.Splash.cs` (new, pure): the gates, the edge, the box
   corner, the strength, the prefab index, the end margin, the formatters, the drag-cube lookup
   seam (a delegate, as `ExplosionPotentialLookup`).
2. `Source/Parsek/Ghost/GhostSplashInfo.cs` (new) and a `splashInfo` field in `GhostPlaybackState.cs`
   with its reset.
3. `Source/Parsek/Ghost/GhostPlaybackEngine.Splash.cs` (new): `UpdateGhostSplash`, the cache build,
   the end hook, the frame counter; Unity reads (`TimeWarp.WarpMode`, `FlightGlobals.camera_position`,
   `currentMainBody`, `TerrainAltitude`, part transforms) in `[MethodImpl(NoInlining)]` helpers.
4. `GhostPlaybackEngine.InRangeRender.cs` (`ApplyFrameVisuals`), `GhostPlaybackEngine.Completion.cs`
   (`HandlePastEndGhost`), `GhostPlaybackEngine.LoopCopyEnds.cs`, `GhostPlaybackLogic.PartEvents.cs`
   (the Destroyed case), `GhostPlaybackEngine.cs` (the counter reset): the call sites.
5. `GhostVisualBuilder.TransientFx.cs` (`TryTriggerStockSplashFx`, the live `splashes.Length`),
   `GhostTransientFxRecord.cs` (the kind), `ParsekConfig.cs` (the constants).
6. Tests (G.10.4); `scripts/arch/lifetimes.toml` (the drag-cube cache), `facts_pins.toml` if a
   method lands in the watch band, `log_tags.json`.
7. Docs in the same commit: `## 1.0.4` CHANGELOG line ("Ghosts now splash when they hit water, like
   the real craft."), a todo entry (`GHOST-NO-WATER-SPLASH`) and the G.8 item 6 status, and the
   umbrella P9 todo `GHOST-TRANSIENT-FX-STOCK-DIFFERENCES-2026-11-26`.
8. `harness/scenarios/SPL-1-ghost-splash-mallard.toml`, `python harness/tools/lane_catalog.py`, the
   `autotest-status.md` row; fly it on the coordinator's turn; before / after pictures in the PR.

#### G.10.6 Risks

- The ghost part transform must be the part transform stock's drag cube is expressed in; the build
  line logs the extent and the first firing line the deepest-corner altitude, so a wrong frame shows
  as a splash metres off the water on the first flight.
- Row seams: the end margin carries the splash on the descending row's last frame; if a recorder
  path cuts the row a frame before contact, the margin (1 m, or 0.1 s of descent) may miss it and
  the successor seeds wet. SPL-1's host is exactly a row seam, so its first flight answers it.
- Prefab drag cubes: if `WeightedSize` / the cube list is empty on the prefab before flight, every
  part reads the 1 m default; the build line's `dragcube=` count shows it.
- A Destroyed ending in water: answered by Q1 (b), the parts in the water splash and do not explode.
- Per-frame cost on a floating fleet: bounded, three dots per part; the frame cap bounds FXMonger.

#### G.10.7 Owner questions (all three ruled 2026-11-28)

- Q1 A ghost part destroyed in water. RULED (b), owner ruling 2026-11-28, filmed in SCR-1 (run
  `2026-11-28_1619`): seven stock parts crashed into the sea (a girder at 15 and 300 m/s, an
  FL-T400 at 15, 60, 150 and 300 m/s, a Mk1 pod at 150 m/s) each logged exactly one
  `FXMonger.Splash` (howHard 1.8 to 29, clamped to 1) and no `FXMonger.Explode` /
  `ExplodeWithDebris`; six died through `onPartDie` and `onCrashSplashdown` (SPLASHDOWN_CRASH),
  the 15 m/s girder survived; the pictures show a white plume and no fire. So where the ghost
  would explode a part (a Destroyed part event, the Y7 per-part blasts at a Destroyed ending),
  a part at or below the sea at that moment (its deepest point within the end margin of the
  datum, the sea under it, an ocean body) plays no explosion and splashes under the usual gates
  (speed above 2 m/s, the camera within 5000 m, no rails warp; none when it already splashed); a
  part above the water explodes as before. The options were: (a) keep the blasts, add the splash
  on top; (b) the splash instead of the explosion; (c) decide after one captured real water
  crash, which SCR-1 was.
- Q2 The Space Center. RULED (a), owner decision card 2026-11-28 15:55Z: no ghost splash there (and, with Q1 b, no explosion for a part lost in the water). The options were: (a) No splash there (stock simulates nothing and its 5000 m camera gate
  would refuse almost every splash the KSC camera could see); (b) silent copies of
  `FXMonger.splashes` kept beside the explosion copies, snapped to sea level, with a one-shot
  sound, as ruling Q4 did for the explosion. Recommended: (a).
- Q3 Warp. RULED (a), owner decision card 2026-11-28 15:55Z: no splash under rails warp, as stock. The question: stock draws no splash under on-rails warp (packed vessels); a watched ghost crossing the
  water at 5x or 10x would then show none. (a) copy stock (no splash on rails warp); (b) splash at
  rails warp too while FX are not suppressed (up to 10x). Recommended: (a), the stock rule.

#### G.10.8 Y6 as built (2026-11-28, flown in SPL-1)

Files: `Ghost/GhostPlaybackLogic.Splash.cs` (pure: the gates, the edge, the box corner, the
strength, the prefab index, the end margin, the motion, the band, the drag cube choice and its
per-name cache, the evaluation over an `IGhostSplashWorld`, the formatters, the owner defaults),
`Ghost/GhostSplashInfo.cs`, `Ghost/GhostPlaybackEngine.Splash.cs` (the engine side and the live
world), `GhostVisualBuilder.TryTriggerStockSplashFx` (kind `StockSplash = 5`), the constants
`GhostPlayback.MaxGhostSplashesPerFrame` (8) and `SplashMaxStepSeconds` (0.5), tests
`GhostSplashTests`, lane `SPL-1-ghost-splash-mallard`.

Owner answers, each in one place in `GhostPlaybackLogic.Splash.cs`, region "Owner defaults": Q1
(b), RULED 2026-11-28 (SCR-1): `GhostSplashReplacesWaterDeathExplosion = true`, read through
`ShouldReplaceExplosionWithSplash`. Every splash evaluation first judges the parts that die with
its pose, whatever the splash gates say (the Destroyed events the walk applies next, from the
cursor up to the UT, and at a Destroyed ending every drawn part): `IsPartDestroyedInWater`
(deepest point within `SplashEndMargin` of the datum, the sea under it, an ocean body) fills
`GhostPlaybackState.splashWaterDeathPids`, cleared at the start of each evaluation. The
Destroyed part event (`SkipExplosionForWaterDeath`, before `PlayPartDestroyedFxAtPart`) and the
Destroyed ending's per-part blasts (`CollectVesselEndBlastParts`' exclusion; an ending whose
every part is in the water returns drawn, so no length-sized blast replaces them) play no
explosion for those parts and log `Ghost explosion suppressed: ... reason=destroyed-in-water`;
their splash, when the gates pass and the part was not already wet, carries
`reason=destroyed-in-water` in its bracket on the `Ghost splash: ` line. The early-debris
completion runs the end evaluation before its explosion too. The Space Center and the Tracking
Station (owner ruling 2026-11-28, SCR-1, with Q2 a): a part lost in the water draws NOTHING there,
no splash and no explosion. `ParsekKSC.JudgeKscWaterDeaths` (`Controllers/ParsekKSC.Splash.cs`)
runs the same `GhostPlaybackLogic.JudgeWaterDeaths` before each of its four part-event walks and
before its Destroyed ending's per-part blasts (the scene is the judge's live world; its splash call
always refuses; the end margin uses the descent from the recording's own last two samples,
`EstimateSplashDescentFromPoints`, NaN in a Relative section, so a fast sea crash whose last pose
is a few metres up is judged as in flight), so the shared paths skip those parts, and an ending left with only parts in the
water also plays no explosion sound (`TryPlayVesselEndBlasts`' `onlyWater`); the scene logs
`Ghost splash gate: ghost #N "<vessel>" reason=ksc-scene inWater=K ... drawn=nothing`, and its
ending line reads `Ending for ghost #N "<vessel>" in the water: nothing drawn` instead of
`Explosion for ghost #N`. Parts lost
above the water still explode there as today (Y7 ruling Q4). The Tracking Station draws no ghost
meshes, so it has no explosion to suppress. Pending: Q2 (a) `ResolveGhostSplashSceneGate` (flight only; `ParsekKSC.Start` and
`ParsekTrackingStation.Start` log `Ghost splash gate: scene=... reason=ksc-scene|tracking-station`
once per scene through `LogGhostSplashSceneSkip`, not once per ghost); Q3 (a)
`GhostSplashOnRailsWarp = false`.

Where the code differs from the text above, and why:
1. The part-destroyed hook is not inside `ApplyDestroyedPartEvent`: that case is static, shared
   with the Space Center path, and has neither the frame cap nor the warp. The engine reads the
   Destroyed events the walk is about to apply this frame (`CollectDestroyedPartsDueThisFrame`,
   from the cursor up to the frame's UT, read only) and gives those parts the end margin in the
   same evaluation, before the walk; the pose is the same one the walk explodes them at.
2. The firing line is Info, not Verbose (a flight lane asserts it with verbose logging off too),
   and carries `ut=` (the ghost's own playback UT: a loop copy's recording UT, not the game UT),
   and per splash `deepest=` and `pos=` besides the design's fields (G.10.6's first-flight
   reading).
3. Gate order: the scene, rails warp and pause gates are read after the ocean, cache and band
   gates, so a `rails-warp` or `paused` line names only a ghost that is near the water (every
   ghost in the game would log it otherwise); the cost is the same constant reads. While one of
   those three holds, the evaluation UT is not recorded, so the stretch is a jump afterwards and
   reseeds (the continuity rule). Above the band the UT is recorded and the parts are marked dry.
   Below the band (the whole ghost under water) the parts are evaluated as in the band.
4. A frame at the same UT as the last evaluation (a pause frame, a second `ApplyFrameVisuals` call
   in one frame) evaluates nothing (`Hold`).
5. A refused candidate's gate line has `reason=` the most telling refusal (stock-call-failed,
   no-fxmonger, frame-cap, not-main-body, camera-far, not-sea, slow) and every count; `no-fxmonger`
   and `stock-call-failed` are per candidate, not per ghost. A failed stock call also writes a
   rate-limited Warn.
6. The camera gate reads the part origin (`partTransform.position`, stock's operand); the splash
   is placed at the box centre (FXMonger keeps only its horizontal position). A kerbal's depth is
   its box centre's.
7. End hooks: besides the past-end path and a loop copy's own end (`ApplyEndPartEvents`), the
   single-ghost loop's cycle boundary, its pause window (its first frame only,
   `ShouldEvaluateLoopPauseEndSplash`: not once the pause hid the parts or the explosion fired)
   and a standalone overlap copy that expires at a trimmed or windowed end (the `!ends.AtOwnEnd`
   branch of the copy expiry, which runs no own-end part events) evaluate at the end, before
   their explosion. A non-overlapping mission unit member gets no end evaluation: it is hidden the
   frame its window ends, with no end pose (`HideUnitMemberOutsideWindow`), so a row seam there
   relies on the edge alone. That is why SPL-1 keeps WRC-1's overlapping 120 s cadence, against the
   "without the overlap" of G.10.4: only the overlap copy path places a copy at its own end.
8. The engine itself implements `IGhostSplashWorld` (explicit members, `[NoInlining]`): a nested
   world class that called the engine's terrain read joined the architecture type knot
   (`test_archview` knot 449 -> 451); the refusal lead reason moved off the struct into
   `GhostPlaybackLogic.SplashRefusalLeadReason` for the same reason.
9. The per-name drag cube cache is `GhostPlaybackLogic.splashBoxByPartName` (lifetime `process`);
   a size that is zero or not finite reads as stock's 1 m default.
10. Re-arm hysteresis (SPL-1 `2026-11-28_1642`, PARSEK-FAIL): a wet part goes dry, and may splash
   again, only once its deepest point is above `SplashRearmClearance = max(0.5 m, 0.25 *
   maxDimension)`. Stock re-arms when the part is clear of the water, which a floating part never
   is; the ghost reads its pose from interpolated recorded samples whose waterline jitters by
   centimetres to decimetres (the flight's afloat row crossed 0 at -0.06..0.00 every few frames and
   re-fired), and a large part rocks further, so the clearance scales with size. A reseed seeds a
   part wet within that clearance (`ResolveSplashReseedWet`), so a ghost that appears at the
   waterline is never armed by the next frame's jitter; only a first evaluation (`ReseedFirst`: a
   new ghost, a seam's successor row) widens it to the end margin. A jump or a backward step does
   not, because it can reseed a ghost diving at the sea (250 m/s, 20 m up after a rails warp exit),
   which must stay armed to splash on the next step.
11. Row seams: the end margin can splash a part up to `max(1 m, descent * 0.1 s)` above the water
   on the descending row's last pose. The successor row's first evaluation is a `ReseedFirst`,
   whose wet test reaches the same end margin, so a part the seam just splashed seeds wet and
   does not splash again on real contact. A second splash is left only when the successor row's
   first pose has the part higher than that margin (a seam whose rows do not share a pose).
12. The water-death judge (Q1 b) reads the splash cache, building it on the spot if needed (deaths
   are rare, so the lazy build cap does not apply), runs only with the root under the cache
   ceiling (1000 m) and allocates nothing per part; it tests the depth before the ground height
   (a terrain query).

Log literals a flight greps: `[SplashFx] Ghost splash: ghost #N "<vessel>" cycle=C ut=U
trigger=edge|end|part-destroyed fired=K skipped=S speedSource=positions|hold|orbit|altitude-step|none
route=fxmonger`; `Ghost splash gate: ghost #N "<vessel>" reason=<r>`; `Ghost splash info built for
ghost #N "<vessel>": parts= kerbals= extent= dragcube= default=`; `Ghost splash gate: scene=SpaceCenter
reason=ksc-scene`.

## Appendix H. P7 plan: motion over time (rev 1, 2026-11-26)

Status: BUILT, PP-14 / PP-15 armed 2026-12-04. The text is the plan. Owner approval to plan: 2026-11-26. Review: H.9. P6
compares a moving part's two END states (stowed, and the state after its done signal) and P8 its
effects; neither looks at the motion between them. P7 photographs the motion itself, real and ghost,
at fixed times after the press, and measures when it starts, how fast it runs, the shape of its
curve, the in-between pose, and when it ends.

Section 9.2 planned the real side as a sampled clip (`normalizedTime = t`, `speed = 0`,
`Animation.Sample()`). That is kept only as a per-frame READING of stock's own clock (H.2): a real
side posed by Parsek cannot show a ghost that starts late, runs at the wrong speed or snaps, which
is what the code already suggests (H.6). So the real part plays its motion live, in game time, and
the ghost is posed afterwards at exactly the game UT each real frame was taken.

### H.1 What "same over time" means, and which parts

A MOTION CASE is one press of one transforming part, from its stowed state to its target state
(`motion-<state>`, below), on the event route: the ghost built from the stowed snapshot plus the
events the recorder's own pollers emitted during the real motion (D.5 `ghost` row), exactly what a
recording made during that motion replays. The start route has no motion (it begins at the
target) and the stowed reference does not move, so neither has a motion row.

Per side the case reads a PROGRESS curve p(t) in [0, 1] over the time t since the press:

- Pose progress (primary). The family's moved transforms (H.2: the ghost's own deploy transform
  list, paired by part path with the real part's transforms; a servo's moving transform; a chute's
  canopy transform). For each transform, its travel since frame 0, accumulated frame to frame (so a
  turn past 180 degrees is not folded back), over its total travel on that side: position, rotation
  and scale, whichever moved most against its still threshold (0.5 deg, 1 mm, 0.001 scale units).
  A transform that moves less than all three on a side is left out. The side's p(t) is the
  travel-weighted mean, each transform weighted by its travel in its channel over that channel's
  still threshold. Each side is normalised by its OWN frame 0 and its own final pose, so an
  end-pose difference (P6's finding) does not bend the curve. A spin the real frames cannot
  follow is left out of BOTH sides (2026-12-01, `PartParityMotionRules.AliasedOnRealFrames`):
  a transform whose scout turns more than 180 deg within the largest real frame interval and
  whose real rotation travel is under 0.8 of the scout's (kept when nothing else on the part moves,
  so the case still has something to time). The real frames read the shortest arc
  between two poses, so such a spin is undersampled (the ReStock MiniDrill's bit: 534 deg read
  against the scout's 1778, real frames 0.76 s apart) and its weight is a third of the scout's,
  which weighed the two sides differently and read a 1.45 s lag no pose showed. The arrays of an
  excluded transform stay in the sidecar; `staggerDev` and `travelRatio` (report-only) still
  read it.
- Picture progress (secondary, recomputable in Python from the atlas). Per view, a(t) = tolerant
  mismatch pixels (section 6) between frame t and frame 0 of the same row, b(t) = against the row's
  last frame, p = a / (a + b) (0 when both are 0).

From each curve, by linear interpolation, the first crossing times t02 (start), t10, t50, t90 and
t98 (end): the real's between its frames (T / 8 apart, H.2), the ghost's on its 50 ms scout grid
(H.2), which the sidecar carries so Python recomputes both. Measures per case:

| Measure | Definition | What it catches |
| --- | --- | --- |
| `eventDelayS` | first polled event UT minus the press UT | when the recording says the motion happened |
| `ghostStartDelayS` | the ghost's transition start UT (read from its own playback info after the event replay) minus the press UT | the event UT on the ghost against the real press time |
| `lagS` | ghost t50 minus real t50 | a ghost that runs late or early |
| `onsetLagS`, `endLagS` | the same at t02 and at t98 | start time, end time |
| `durationRatio` | ghost (t90 - t10) over real (t90 - t10) | rate |
| `curveShapeDev` | max over the real frames with 0.05 < p < 0.95 of `|p_ghost(t + lagS) - p_real(t)|` | the curve's shape once timing is taken out (a straight line against stock's eased or staged clip) |
| `staggerDev` | the same per transform, the largest over transforms | a staged clip played all at once |
| `travelRatio` | per transform, ghost total travel over real | a rotation that takes the short way round |
| `motion-snap` | the ghost rises from under 0.1 to over 0.9 between two adjacent frames while the real takes 3 frames or more | a snap where stock animates |
| `motion-stepped` | the ghost holds still (within 1e-4) between adjacent frames, in 2 or more separate holds, while the real rises more than 0.05 per frame; a hold counts only strictly inside 0.02 < p < 0.98, so a late start or a snap's flat ends is not a step | a staircase (servo samples) |
| `motion-not-modelled` | the real reaches 0.9 and the ghost never reaches 0.1 in the window | a motion the ghost does not show at all |
| `angleMaxDevDeg` | servos only: max over frames of the angle (or travel) difference at the same time | servo pose over time |

The in-between POSE at fixed fractions is compared in two rows (H.2): the ghost at the same time
as the real frame (timing and pose together), and the ghost at the same PROGRESS as the real frame
(pose only, timing removed). A ghost that is late but has the right in-between poses fails the
first row and passes the second; a ghost on time with straight-line poses passes on timing and
shows in the second row and in `curveShapeDev`.

Families and cases. Every P6 family whose state is reached by motion, with P6's own predicates,
presses and done signals (D.1, `PartParityStateRules`), plus the two P6 left to P7:

| Family (P6 id) | Motion case | Stock / modded cases | Notes |
| --- | --- | --- | --- |
| `deployable` (panels, antennas, radiators) | `motion-deployed` | 19 / 22 | sun trackers: the tracking pivot is left out of the progress transforms (its slew after the done signal is P6's, D.3) |
| `gear` (gear, legs, deploying wheels) | `motion-deployed` | 8 / 9 | free-fall droop as P6 (`context-dependent`), which moves no deploy transform |
| `ladder` | `motion-deployed` | 2 / 2 | |
| `animation-group` (drills, in orbit) | `motion-deployed` | 4 / 4 in the committed lists, 3 / 3 live | the stock ISRU stays `auto-deploy` (D.1); a `ModuleAnimationGroup` whose config names no `deployAnimationName` (the orbital scanner: only its running loop, which is `loop-phase`) is `no-animation`, since stock flips its deployed state at once (P7 instrument fix, todo PARTPARITY-P7-READING-INSTRUMENT); a fixture line that carries no config keeps its case |
| `cargo-bay` | `motion-open` | 8 / 9 | |
| `animate-generic` (doors, inflatables, port shields, Klaw, science doors, the two thrust reversers) | `motion-deployed` | 12 / 17 | the reversers are the "engine nozzle" motion stock animates on a press |
| `airbrake` | `motion-deployed` | 1 / 1 | no Animation: progress from the surface transform; its deploy flag flips on the press frame while the surface still turns, so its real motion is done at P6's settle (the surface still for 0.5 s), and T reads `aeroDeployAngle / actuatorSpeed` |
| `parachute` (air, D.4) | `motion-semi`, `motion-full` | 10 / 10 | progress from the canopy transform's scale; a rigged canopy (ReStock: the ghost's parachute info carries animated canopy bones, the canopy root never scales) from those bones in full pose, paired by path; `realClock` stays the canopy root's mean scale; pictures report-only (canopy aim, D.4) |
| `robotics` (NEW; P6 `p7-robotics`: `BaseServo` hinges, rotation servos, pistons) | `motion-swept` | 13 / 13 (4 rotation servos, 5 hinges, 4 pistons; the 22 `BaseServo` parts less 9 rotors) | target swept (H.2); the servo modules by the robotic poll's exact names (`FlightRecorder.IsRoboticModuleName` less the rotor); rotors excluded (`rotor-spin-not-primed`, below), any other `BaseServo` `not-polled` |
| `control-surface` (NEW; P6 `cs-deploy-sign`) | `motion-deployed`, context `radial` | 24 / 24 | every module named exactly `ModuleControlSurface` (PollControlSurfaces); the subject on a hidden filler's radial node pins the deflection sign (D.1); its end state has no P6 case, so P7 judges its last frame too |
| `mod-deploy` (2026-12-24, D.1) | `motion-deployed` | 0 / 0 (modded-nertea only) | T reads the module's own deploy clip, never a loop that turns beside it; a clip that moves no transform is `no-pose` |
| `module-pose` (D.13, 2026-12-24) | `motion-deployed` | 0 / 0; 7 on `modded-planes` for Firespitter | a mod module that moves a transform by code (kind `pose`): progress from the moved transform, T from the replay's own rate, the wing's real rate follows the frame rate |

Counted by M1 over the committed part lists `Source/Parsek.Tests/Fixtures/PartParity/motion-parts-
<profile>.txt` (the state lists' parts with a case or an exclusion here): 91 orbit cases and 10 chute
cases on stock-minimal, 101 and 10 on modded-compat, plus the reading-only light cases (15 + 26 /
18 + 37). Every P6 exclusion of a motion family carries over with its P6 reason (`ground-deploy`,
`no-pose`, `fairing-bay`, `bay-deploy-not-animated`, `no-animation`, `auto-deploy`). A standalone
`ModuleAnimateGeneric` whose clip moves no transform between its two ends (ReStock's surface
scanner switches its screen colour only) is `no-pose` too: the live builder samples the clip on
the prefab's model (`GhostVisualBuilder.ClipMovesTransforms`, the rest-state sample the ghost
builder reads) into `PartParityStateModule.ClipMovesNoTransform`, which the pure enumeration reads
(todo PARTPARITY-P7-SURFACESCANNER-NO-PROGRESS; the committed part lists carry no such field, so
their counts are unchanged). Its colour is judged by the still deployed state. A stock deployable whose
clip moves nothing (the joint locks of HabTech2's ISS trusses) is `no-pose` the same way.

Not in P7, each a manifest exclusion with its reason (never silently dropped). An exclusion names
a MOTION, not a part: `synthesized-from-trajectory` and `loop-phase` also stand beside a case of the
same module (a control surface's deploy is a case, its flight deflection is excluded; a drill's
deploy is a case, its running loop is excluded):

- `motion-physics`: jettisons and fairings, every module implementing `ModuleJettison` or
  `ModuleProceduralFairing` (48 / 78). The shroud or panels leave as free physical objects
  and the ghost hides them at the event; there is no animation on either side (P6 covers the end).
- `light-fade`: lights and cabin lights. A brightness ramp, not a motion, and the ghost snaps it on
  by design (`GhostPlaybackLogic.HeatDeployablesLights.cs:1057-1060`); selectable by name
  (`motion=light`, kind `fade`, one case per P6 light case) for a reading run, never in
  `motion=all`; a run that names `light` lists no `light-fade` row.
- `synthesized-from-trajectory`: engine gimbals and control-surface flight deflection. The ghost
  derives them from its own body rates (`GhostPlaybackLogic.SynthesizedMotion.cs:25-31`) and the
  recorder records no gimbal, so a held lone part has nothing to compare; they need a flown vessel
  (a later reference lane, like P8's R1).
- `loop-phase`: running drills, converters and spinning scanners (`ConverterLoopGhostInfo`), whose
  phase depends on the start time (PARTPARITY-SPIN-PHASE); their period is a later P7 piece. Every
  `ModuleAnimationGroup` on a part with no `ModuleGroundPart` (5 / 4).
- `ground-scan`: `ModuleRobotArmScanner` (extends only while scanning a surface feature).
- `rotor-spin-not-primed`: rotors (`ModuleRoboticServoRotor`). A primed ghost never spins one:
  `PrimeHiddenPartStateAtUT` re-walks every event from the first
  (`Ghost/GhostPlaybackEngine.InRangeRender.cs:678-690`), `ApplyRoboticEvent` stamps
  `lastUpdateUT` with the prime UT on each (`GhostPlaybackLogic.Robotics.cs:293`), and
  `UpdateActiveRobotics` then advances nothing (`deltaSeconds <= 0`). A rotor needs a ghost
  stepped frame to frame past its last event, a later P7 piece.

Case ids: the 5.2 rule with the motion word as the state (`longantenna--default--motion-deployed--
<hash>`, `parachutesingle--default--motion-semi--air--<hash>`), so no P6 id moves. Motion cases run
at the base skin (R2).

### H.2 Capture

Host and waves: P6's (4.1, D.3): the orbit host `eva2-lko-crewed`, every other slot (4 cases a
wave, 80 m apart), the host guard, resume and `inflight.txt`; the air host and the showcase band of
D.4 for chutes. Each wave is pressed in one frame. P6's preparation runs first on every case (the
ReStock depth-mask repair, the colour-changer leak repair, stowed inputs, authored electric charge
for servos as for lights).

Holding the scene still: the P6 rig. The ghost is parented to the real part's root at zero offset,
the views are fixed in the PART's frame (4.3) and the key light is camera-relative (D5), so a ghost
tile taken after the real motion ended is the same picture it would have been at that frame: the
part's drift between the real frame and the ghost render changes nothing in part space. The real
side is the subject's own renderers; context fillers are hidden on every side (D.3).

Frame schedule (pure, `PartParityMotionRules.PlanFrameTargets`):

- `T`, the predicted motion time, read from the real part on the first frame after the press: its
  playing `AnimationState` `length / |speed|` (stock's own clock); a servo `|target - start| /
  traverseVelocity`; an airbrake or control surface `deployAngle / actuatorSpeed`; a chute the semi
  or full clip over its module speed (confirmed by M0, U6). Clamped to [0.25, 30] s.
  As built (M3, `PartParityMotionPlan.ChoosePredicted`): a servo or a surface takes its formula,
  any other family its playing clip; while no clip plays yet (the press frame, a chute still
  arming) the part's longest clip stands in as a PROVISIONAL T, replaced by the first final reading
  before frame 1 is taken, else kept, else the 30 s cap. M3 has no chute-speed formula, so a chute
  reads the longest-clip or cap source; the source is logged on the `predicted T=` line.
- Targets `t_k = k T / n` from the press (frame 0 at the press frame, before stock moves anything),
  n the step's `frames=` (4 to 16, default 8; `frames-arg-invalid` out of range or on a step that is
  not a motion run). Capture continues at that spacing until the real done signal (P6's rule, D.3)
  plus the GHOST's own expected run (its built clip length, known before the press from the framing
  ghost below; a servo's 0.25 s stop hold) plus 0.5 s, so a ghost that starts when the real ends is
  still in the window: about 17 to 25 frames for a clip (a window of about 2 T + 1 s); after every
  block of 4 n intervals the spacing doubles (past frame 33 at the default 8, again past frame 65);
  a 40 s cap ends the window (flag `motion-window-capped`). A control's altered route (H.3) extends
  the window by its own change (its doubled clip, its 1 s shift).
- A target is taken on the first end-of-frame at or after it; the actual offset is recorded
  (`realS`), and a frame later than half the starting spacing (T / 16 at the default 8) is tagged
  `frame-jitter:<ms>`. The ghost rows use the actual offsets, so the same-time pair has no time
  skew at all.

Real side, live: at each target frame, after `WaitForEndOfFrame`, the case renders ONLY the real
side (the ghosts do not exist yet, apart from the framing ghost, hidden) through
`PartParityCapture.CaptureSides` with one side, two clears, the motion views (below), and keeps the
composed RGBA tiles in memory (256 px: 16 frames x 2 views is 4 MB a case). Each frame also records
the game UT, stock's own clock (`realClock`: the module's `AnimationState.normalizedTime`, a
servo's position, a surface's deflection, a canopy's scale), the module's state field (logged
on the frame line, not written to the sidecar: no sidecar key reads it), and the pose of every
progress transform: local, except a servo's, read in the part's own frame because its moving half
is a separate jointed body (local poses would not move), and a canopy's, whose progress is its
scale alone. Per frame cost: 2 views x 2 clears at about 2.2 ms each
with readback (E.8, U6), about 35 ms for a wave of 4 on a target frame, nothing in between.

The recorder's pollers run every frame into the case's `PartParityPollSink` (D.3, unchanged), so
the events are those `FlightRecorder` would append. Servos poll through the shared robotic poll
(M2). The press gate, `action-failed` and `state-timeout` are P6's.

Framing box: the motion sweeps through poses neither end state shows, and the box must be known
before the first real frame. Before the press the case builds a FRAMING GHOST from the stowed
snapshot (the D2 seam) and reads its box stowed and at the motion's target (posed through the
family's own applier: the deploy infos snapped to 1 through the baseline overload, a servo at its
target value, a canopy at its stage's pose; a pose used for framing only, never measured or
shown); the shared box is the union of the real stowed box (the 4.2 rule) and both framing-ghost
boxes, grown 20 %. A frame whose real or ghost coverage touches the border is tagged
`motion-clipped-at-border` (report-only; the reading flight re-pins the margin). The framing
ghost is destroyed as soon as its boxes and its built clip length are read, before the press (M3:
nothing later needs it, and no ghost then exists while the real frames are taken).

Ghost side, after the real motion: once the window has ended,

1. A SCOUT ghost (event route: the stowed snapshot, the stowed seeds at `t0`, the polled events at
   their UTs) is primed through `GhostPlaybackEngine.PrimeHiddenPartStateAtUT` at the union of a
   50 ms grid over the window and every real frame's own UT, in increasing UT, unrendered, reading
   its own pose progress at each prime. That gives p_ghost(u) densely, and exactly at every
   same-time UT, with no shortcut.
2. For each real frame k: the same-time UT is the real frame's own UT (the same-time ghost progress
   written per frame is the scout's progress interpolated at the frame's `realS`, so `partparity`
   recomputes it from the `scout` arrays); the matched UT is the first
   scout UT where p_ghost reaches the real frame's progress (interpolated between the two scout
   points that bracket it; at p = 0 and 1 the ghost's own first and last pose; none when the ghost
   never reaches it, or when the bracketing interval holds a jump (its two points differ by more
   than 0.25, a snap or a servo step): tile left empty, flag `no-match` on that frame).
3. A RENDER ghost, built the same way, is primed once at every UT of the merged, increasing list of
   same-time and matched UTs, and each primed pose is captured into its row with the real side's
   renderers `forceRenderingOff` (4.4), two clears. A same-time render's pose progress must equal
   the scout's at that exact UT within 1e-4, and a matched render's must be the progress it targeted
   within the scout's own change across the interval it was interpolated in (else the instrument flag
   `scout-render-disagree`), so a snap or a step the defects of H.6 predict is never read as an
   instrument fault. A render's progress is read per transform at the scout pose nearest its own,
   found by walking downhill from the scout point nearest the render's offset
   (`PartParityMotionMetrics.ProgressOnScout`): a transform that comes back to a pose it held
   earlier (out and back, a spinning bit) is equally near two scout points, and a global search
   took the earlier one (2026-11-30, the claw's folding caps). Primes go only forward in UT, and each re-walk lands on the same pose because
   the pose is a pure function of the event UTs (D.5); for a part with a sun
   tracker, uncaptured sub-primes keep every step under `MaxSynthSampleSeconds` (1 s,
   `GhostPlaybackLogic.SynthesizedMotion.cs:19`).

   Skinned pieces in the motion rows (triage M10, 2026-11-30). Unity skins a
   `SkinnedMeshRenderer` once a frame, before that frame's cameras render, and every pose of
   step 3 is photographed inside ONE Unity frame (the live wave cannot yield there: the other
   cases' real frames are still being taken), so a skinned piece (a dish's petals, an airlock's
   bellows, the inflatable heat shield, a drill's arm, ReStock's claw and chute canopies) showed
   its last skinning, the bind pose of a ghost built that frame, in every ghost tile, although
   its transforms (and so every timing measure) moved. `PartParitySkinBake` gives each skinned
   renderer of the shown ghost side a proxy `MeshRenderer` whose mesh is skinned on the CPU at
   each prime from the bones' current transforms (`PartParitySkinMath`: linear blend skinning,
   `bone.localToWorld * bindpose` per bone, in world space, the same sum Unity computes); the shot
   shows the proxy in its renderer's place, with its materials, property block, layer and
   render-off flag. A renderer whose mesh is not readable keeps itself and the case carries
   `motion-skin-unbaked` (none on either install so far). The real side needs nothing: each real
   frame is taken at end of frame, after that frame's own skinning. Live proof: throwaway lane
   on modded-compat `2026-11-30_1348` (DLL line `motion render skinned pieces baked=N`), the
   dishes, airlocks, heat shield, drills, claw and antennas now photographed through their motion.

Views: `side-a` and `side-b` (4.3) at 256 px by default (`views=` widens them, `tile=` sets the
size; the motion defaults apply only when the step names neither); a motion row of 17 frames is a
strip, not a still, and the end states at 512 px are P6's.

The args (M1): `motion=none|all|<csv>` over the family words and `light` (`all` is the ten judged
families), and `frames=4..16`. A motion run plans ONLY motion cases, so it names no `states=`, no
`fx=` and at most `contexts=air` (the chutes); anything else beside it is `motion-arg-invalid`.
There is no interim refusal: until M3 the runner hands `PlanCases` no motion keys, so a motion step
plans no case.

The motion atlas `<caseId>.motion.png`: rows `real:<view>`, `ghost:<view>` (same time),
`ghost-matched:<view>` (same progress) for each view, grouped by view in the views' order
(`PartParityJson.MotionAtlasRows`; the real-vs-real control has no matched row), columns the
frames in order (`cols` is the list of the frames' `k`): 6 rows x 17
columns of 256 px (4352 x 1536 px) by default. It is the case's strip: the viewer crops and plays it
(H.5) and `--gif` turns it into an animation. The P6 four-row still atlas is not written by a
motion case (its `atlas` key is null; only `motionAtlas` is set). A slot with no tile (a `no-match`
frame, a render that failed) is a fully transparent tile, measured as an empty picture.

Measures per frame (C# `PartParityMotionMetrics`, pure, over the 8-bit tiles it writes, so Python
recomputes them exactly): for the same-time and the matched pair of each view, P6's shape and colour
measures (section 6: tolerant mismatch, largest blobs, IoU, colour blob), the picture progress of
every row, and the pose progress values of both sides. The `same` block is written for every view
of every frame (an absent tile is measured as the empty tile), so a captured frame never carries a
null `same`; `matched` is null exactly when that frame's matched slot is empty. The timing measures of H.1 are pure functions
of the per-frame arrays (`PartParityMotionRules`, xUnit on synthetic curves) and are written beside
them.

Robotics: the real servo is unlocked and driven the way its PAW slider does (the module's
`targetAngle` / `targetExtension` field set through its `BaseField`, motor engaged, authored
electric charge), from its rest value to the nearer of +45 deg (hinge, rotation servo; half the
travel for a piston) and its range limit, at its own `traverseVelocity`. Done: the moving signal
false and the position within the module deadband of the target. Rotors are excluded (H.1).

Control surfaces: context `radial`, the subject on a `fuelTankSmallFlat` filler's radial node (M3:
the filler sits along the subject's `srfAttachNode.orientation`, at the filler's own radius) so the
centre of mass, and with it stock's deflection sign, is fixed (D.1 `cs-deploy-sign`); the filler is
hidden and left out of the records like a stacked filler. Press: the module's deploy action
(KSPAction, Activate). Done: the deflection still for 0.5 s (the airbrake rule, D.3). The deflection
read is stock's own `deflection` field (what turns the transform), not `currentDeployAngle`, which
is the deploy TARGET and jumps at the press. A surface whose ghost builds no deploy info (no
`transformName` in its config, the R8 winglet) still has a real progress transform: the module's
own `ctrlSurface`, paired by path with whatever the ghost holds there, so that ghost reads
`motion-not-modelled` instead of a window-rule setup fault.

Sidecar (`parsek-part-parity-case/1`, additive keys, every key always written, null when not
measured; tables in `PartParityJson`, mirrored in `partparity.py`): a `motion` block (`family`,
`kind` `clip|servo|surface|canopy|fade`, `module`, `moduleIndex`, `pressUT`, `predictedS`,
`ghostClipS`, `eventDelayS`, `ghostStartDelayS`, `framesPerMotion`, `window` {`endS`, `spacingS`,
`capped`}, `scout` {`stepS`, `s` (every scout offset since the press), `progress` (the ghost's pose
progress at each)}, `frames[]` {`k`, `targetS`, `realS`, `ut`, `realClock`, `ghostClock` (a servo's
position on the scout at the same UT, null otherwise), `realProgress`, `ghostProgress` (same time),
`matchedS`, `matchedProgress` (the matched render's own progress), `imgProgress` (an object keyed by
atlas row name, each the row's picture progress at that frame; null only for a matched row whose
slot is empty, and the whole key null when no atlas was built),
`views[]` {`view`, `same`, `matched`, each a `start`-shaped measure block}, `flags`}, `transforms[]`
{`path`, `channel`, `travelReal`, `travelGhost`, `real` (fractions at the real frames), `ghost`
(fractions on the scout); a still transform, neither side past the still thresholds, has `channel` and both travels null and zero-filled `real` / `ghost` arrays of the frame and scout lengths}, `timing` {`real` and `ghost` crossings `t02` to `t98`, the H.1 measures
and `flags`}), `motionAtlas` {`file`, `tile`, `rows`, `cols`}; the manifest's `settings` gain
`motion` and `frames`, written by a motion run only (every other run's settings are unchanged).
The timing block is a pure function of those arrays (`PartParityMotionRules.Timing`, written by
`PartParityJson.MotionTimingBlock`); `partparity.motion_timing` recomputes it, and both sides are
pinned to the committed golden `Source/Parsek.Tests/Fixtures/PartParity/motion/timing-golden.json`
(written by `harness/tools/build_motion_timing_golden.py`). `stateProof` (D.2) keeps the press, done signal and events, so the press gate reads a
motion case like a state case (its `state` is the case's own state word). `structure` is the stowed
framing diff (the real stowed records against the framing ghost's stowed records), the one diff a
motion case has; the last-frame rules of H.3 read it.

Waves and the window rule (M3): a motion wave holds motion cases only
(`PartParitySweepRunner.WaveKindOf`), a real-vs-real pair flies in a wave of its own, and admission
is `PartParityMotionPlan.AdmitWave` over the worst-case window. The H.3 `error` rule "fewer than 5
frames, or no real frame reaching 0.9" is applied by C# as a setup fault
(`PartParityMotionPlan.WindowRuleProblem`): such a case's setup status is `state-timeout` with a
`window rule:` detail, so a run never counts it as a measured case.

### H.3 Controls, verdicts, report-only

Controls (`TestCommandPartParitySweep.ControlSetFor` on both sides, as D.2). An orbit motion run
records `ctl-empty`, `ctl-ghost-absent`, `ctl-real-vs-real` (the capture primitive, unchanged) and
three motion controls, the real-vs-real and late controls on `longAntenna` (the P6 state controls'
subject) and the slow control on `airbrake1` (below), each judged RELATIVE to its own normal event route, so the product's own timing (H.6) cannot move a control:

| Control | Subject and change | Required |
| --- | --- | --- |
| `ctl-motion-real-vs-real` | two of one antenna in one wave (the first of `RealVsRealCandidates` with a stock model: `longAntenna`, else `commDish`), pressed in the same frame; copy B's live frames stand in for the ghost rows (same index; no matched row) | both copies' curves agree: `|lagS|` at most one frame interval or 0.02 T, `|durationRatio - 1| <= 0.05`, `curveShapeDev <= 0.05`; frame 0 and the last frame within the real-vs-real allowance of 4.5. This is the timing noise floor of the live capture. |
| `ctl-motion-ghost-slow` | `airbrake1`, a START-marked family: its event marks the start of stock's motion, so the ghost's transition starts at the event and runs its built clip. The normal case plus a second event route whose built deploy info has its clip length doubled (the rig's own ghost instance, after the build; no production code changes). Not `longAntenna`: an END-marked family plays its motion over [event UT - motion, event UT] with the motion time stamped from the clip at build (#2838, `GhostPlaybackLogic.DeployMotionEnd.cs`), so a doubled clip after the build changes nothing and a doubled motion time moves the start before the press | `durationRatio(slow) / durationRatio(normal)` in [1.9, 2.1], the onset unchanged within one frame interval, the slow route failing on duration while its last frame passes the P6 end-state rules: an end-state comparison cannot see it, the motion judge does |
| `ctl-motion-ghost-late` | the normal case plus a second event route with every polled event moved 1.0 s later | `lagS(late) - lagS(normal)` in [0.98, 1.02] s (exact by construction: the ghost is posed at the real frames' UTs), `durationRatio` unchanged within 0.02; the late route failing on lag only when the 1.0 s shift is past that motion's lag fail line, `max(0.5 s, 0.25 T_real)`, i.e. for T_real under 4 s, since a longer real motion holds a 1 s lag inside its line and the relative requirement is then the whole test |

An air motion run records `ctl-empty`, `ctl-ghost-absent` and `ctl-motion-real-vs-real-air` (two
`parachuteSingle` pressed together, the canopy-scale curves only: its end frames are not compared,
since stock aims each open canopy along its own airflow every tick; the C# judge and
`judge_motion_control` both pass the end-frame check for it). A control that does not behave
is INVALID(parity-controls). The C# judges of the three motion controls are pure
(`PartParityMotionRules.JudgeRealVsReal`, `JudgeGhostSlow`, `JudgeGhostLate`, M1) over two routes'
timing blocks; the slow and late ones compare the altered route with the same subject's normal
route (ratio of ratios, difference of lags), so the product's own timing cannot move them.

What the controls write and how Python re-judges them (M4, `judge_motion_control`, the C# judges
transcribed with their detail words): a real-vs-real control is one motion sidecar under its id,
copy B's live frames as its ghost rows and scout (no matched row). The slow and late controls each
write TWO motion sidecars over the same real frames: the ALTERED route under the control's id (its
rows show the slowed or late ghost) and the normal route under `<controlId>--normal`, each with its
own motion atlas; a missing or faulted normal route is `bad`. The real-vs-real end-frame allowance
is read from frame 0 and the last frame: every view's same-time block with `realOnlyTolPx = 0`,
`ghostOnlyTolPx = 0` (the edge-tolerant counts: the two copies sit at different places in one wave,
so a silhouette edge can differ by a pixel with identical timing) and `colorOverPx <= 8`
(`RealVsRealColorNoisePx`, the 4.5 rule) and some view covered. The slow route's last frame passes when its same-time pictures and the case's `structure`
do not fail the P6 rules (`judge_route`). A control the manifest records `ok` that Python judges
`bad` is INVALID(parity-controls).

As built (M3): the slow and late controls each write TWO sidecars with their own motion atlas, the
altered route under the control id and the normal route under `<controlId>--normal`
(`PartParityMotionRules.NormalRouteCaseId`; Python finds it by file name, so it has no manifest
row). The late judge requires "the late route failing on lag" only where the 1.0 s shift can cross
the lag line, `LateShiftSeconds > max(LagFailMinSeconds, LagFailRealFraction x T_real)`
(`PartParityMotionRules.LateMustFailOnLag`): on a `longAntenna` of T_real above 4 s the shift sits
inside the fail line by construction, and asking for a fail there would make the control red on a
correct rig. "Frame 0 and the last frame within the real-vs-real allowance" and "its last frame
passes the P6 end-state rules" are the same derivations as `partparity`'s
`motion_end_frames_within_allowance` (every view's `same` block in frame 0 and the last frame with
no real-only or ghost-only pixel outside the edge tolerance, at most 8 colour-over pixels, and some
real coverage) and
`motion_last_frame_route` (the `judge_route` view rules over the last frame's `same` blocks plus
the sidecar `structure`; a context-dependent tag caps a view failure at warn; a rendered,
non-nonVisual missing or extra entry fails), in C# `PartParityMotionControls.EndFramesWithinAllowance`
and `LastFramePasses`. C# judges a control from its in-memory routes and keeps the inputs in the
control's `motion-evidence:` case flag, because the sidecar reader does not read the motion blocks
back: a resumed run re-judges a finished control from that flag. A copy B whose vessel is lost mid-motion
faults the control (`died-settling`, detail `copy B vessel lost mid-motion`) instead of leaving its
rows empty. While a motion wave runs, `inflight.txt` names every live case whose sidecar is not
written yet (design 5.3), rewritten after each case is written and deleted when none remain.

Verdicts (`harness/lib/partparity.py`, `judge_motion`; every threshold a constant at the top of the
module, starting guesses re-pinned from the reading runs against the controls, no flight needed):

| Level | Rule |
| --- | --- |
| `fail` | `motion-not-modelled`; `motion-snap`; `|lagS| > max(0.5 s, 0.25 T_real)` (T_real = real t98 - t02); `durationRatio` outside [0.6, 1.67], judged (here and at warn) only when the two t90 - t10 differ by more than the widest gap between two frames up to the real t90, because a panel that opens in 0.2 s and is photographed every 0.26 s has no measured duration (2026-12-28, PP-84); `curveShapeDev > 0.30`; servos `angleMaxDevDeg > max(5 deg, 0.15 x sweep)` (sweep: the largest `|realClock - realClock[0]|` over the frames); `lagS` or `durationRatio` not measured while the real moved and the ghost is not `motion-not-modelled` (the ghost never crossed a level the real crossed); on the two new families only (servos, control surfaces), the last frame judged by the P6 picture and structure rules (its same-time blocks and the case's `structure`, `judge_route`) |
| `warn` | each numeric line at half its distance from the ideal value (lag, `curveShapeDev` and the servo angle at half their lines, `durationRatio` outside [0.8, 1.25]); `motion-stepped`; the new families' last frame at warn |
| `error` | a P6 setup fault (`action-failed`, `state-timeout`, ...), a contradicting press proof (a servo, driven through its field, may carry `action` null when it `reached` its target), no `motion` or `timing` block, fewer than 5 frames, no real frame reaching 0.9 inside the window, or a last frame with no same-time picture (the window rule failed; outside a setup fault each of these also makes the sidecar incomplete, so an armed sweep reads INVALID(incomplete), never PASS over it) |

Report-only from the start, never in a verdict: the per-frame picture verdicts (a late ghost fails
every in-between frame; the timing measures carry that finding once), `staggerDev`, `travelRatio`
(`travel-differs` outside [0.9, 1.1]), picture progress and its disagreement with pose progress
(`progress-disagree`, an instrument hint, when the two t50 differ by more than two frame intervals),
`motion-clipped-at-border`, `frame-jitter`, the chute pictures (canopy aim, D.4), and the
last frame of every family P6 already judges.

Gates, as P6 / P8, in the same order: host-damaged > controls (the motion set) > state-press (the
motion families) > instrument > incomplete. The instrument gate recomputes, for every control and
`ceil(2 %)` of the motion cases (at least one; `random.Random(<runId>)`), each frame's measures and
picture progress from the motion atlas, and for EVERY motion case the H.1 crossings and measures
from the sidecar's per-frame arrays (a pure function, exact to 1e-9); `scout-render-disagree` on
any case is a mismatch. The orbit lanes PP-14 / PP-15 are armed since 2026-12-04 (`gating =
true`; the air labels `pp5mo` / `pp6mo` stay report-only with their lanes); arming followed the
P5 rule (two matching reading runs, a baseline section per label with regression keys
`<caseId>/motion/<measure>`, an accepted list for the known differences of H.6).

Built (M4, `harness/lib/partparity.py`). Entry points: `judge_case` hands a motion case (a `motion`
block or a `motion-` state) to `judge_motion_case` / `judge_motion` (a `MotionJudgement` on the
case's verdict: verdict, reasons `motion:<...>`, flags, judged measures, report-only measures);
`evaluate_sweep` adds `motion_recompute`, `motion_run_problems` and the motion controls
(`judge_motion_control`) to its gates; `verdicts_document` adds a `motion` section (per-family
verdicts, cases per flag kind, the judge's lines) and each motion case's `motion` dict, and the
summary line a `motion=` part, only when the sweep has a motion case, so a stowed, state, FX or
burst sweep's document is byte for byte what it was (pinned by digest). The flags are the timing
block's, then `motion-window-capped`, the case flags, the frame flag kinds and each
`frame-jitter:<ms>`, then `progress-disagree` (report-only, computed here from `imgProgress`).
What the instrument check reads, so M3 writes it so:

- Every motion case (the controls and the normal routes too): every key of the motion tables
  present, `scout.s` and `scout.progress` one length, each transform's `real` one value per frame
  and `ghost` one per scout point, every frame listing the views in frame 0's order; the `timing`
  block equal to `motion_timing` of the arrays (numbers within 1e-9, flags exactly); each frame's
  `ghostProgress` within 1e-4 of the scout series at that frame's `realS`; no
  `scout-render-disagree` on the case or any frame.
- The motion atlas: `motionAtlas.rows` is `MotionAtlasRows` over the frames' views (no matched row
  for a real-vs-real control), `motionAtlas.cols` the frames' `k` in order. Per frame and view the
  `same` block is `recompute_view` of the `real:` and `ghost:` tiles and the `matched` block of the
  `real:` and `ghost-matched:` tiles (a null `matched` block sits over an empty tile); the counts,
  bboxes and border flags equal, centroids and IoU within 1e-9. `imgProgress` is an object keyed
  by atlas row name; its value is `a / (a + b)` with `a` the tolerant mismatch (realOnlyTolPx +
  ghostOnlyTolPx of the pair) of the frame's tile against the row's frame-0 tile and `b` against
  the row's last tile; null only on a matched row whose block is null.
- The run: a motion run plans only motion cases and a run whose settings name no motion plans
  none; a row's `family` equals its sidecar's `motion.family`. A captured motion case is complete
  with a `motion` block, at least one frame and a harvested motion atlas. The press gate counts a
  motion case like a state case, its family the row's, else `stateProof.family`, else
  `motion.family`.

A null in a progress array is read as the C# NaN it stands for: every comparison with it is false
and arithmetic through it is not measured (`motion_snapped`, `motion_stepped`,
`motion_shape_deviation` and `motion_interpolate` tolerate it like `motion_crossing`; the C#
writes no NaN into the pose arrays today).

The P5 regression gate is motion-aware (built 2026-12-01, `harness/lib/partparity.py`; PP-14 /
PP-15 armed 2026-12-04 on the owner's go, with two matching reading runs each and a baseline
section per label written by `harness/tools/part_parity_baseline.py`, "Armed" below):

- A motion case is gated by its timing, never by its frames' pictures: `case_measures` is empty
  for it (no picture band, no picture drift), and `unmeasured_reason` asks only for its `timing`
  block (a judge error on a baselined case is unmeasured, as every other case's).
- `motion_fail_reasons`: each timing measure over its H.3 fail line is a numeric reason in group
  `motion:<measure>` (`lagS`, `durationRatio`, `curveShapeDev`, `angleMaxDevDeg`); the
  `motion-not-modelled` and `motion-snap` flags are `motion:flag:<flag>`, an unmeasured lag or
  duration `motion:unmeasured`, the judged last frame's picture failure (servos and control
  surfaces) `motion:last-frame`; all case-level (view `*`).
- Bands in fail lines, as the FX measures (`motion_severity`: 1.0 at the line; the lag against
  the case's own line from this run's real duration, the servo angle against its own; the lag's
  sign and the duration ratio's side of 1 are sides). The baseline entry's `motion` object keeps
  `[lo, hi]` of the raw values for each measure some reading run read at 0.5 of its line or more.
  A standing fail reds past max(1, hi + max(0.5, 0.5 x hi)) of its band's far end on its side
  (`motion_drift_limit`); a measure with no band reds at the line itself; a fail inside the
  limit is a near-line note. Passing and warn readings never red. Tolerances `motionAbs` /
  `motionRel` are stored with the others.
- The accepted list takes `motion:<measure>`, `motion:flag:motion-not-modelled`,
  `motion:flag:motion-snap`, `motion:unmeasured`, `motion:last-frame` and `motion:*` (every motion
  group, never a picture one), each with view `*`; a `noisy` entry waives the drift rule up to
  1.75 times its limit, as an FX entry's.
- The one ruled difference the reading runs show is `landingleg1-2`'s duration ratio (0.58 to
  0.80; the real foot keeps turning to its droop after the clip, owner ruling 2026-11-22:
  suspension droop is not modelled). Its accepted entry (modded-compat, where it fails;
  `motion:durationRatio`, kind `ruled`, not `noisy`) went in with the motion baseline sections
  (`test_every_accepted_case_is_baselined_on_its_profile` refuses an entry for a case no section
  holds). Replayed over the archived runs, a baseline from PP-15
  `2026-11-30_2000` reds every case the 2026-11-30 fixes moved when judged against `_1516`
  (84 drifts and 11 unaccepted fails, every one a known pre-fix difference) and PP-14 `_2032`
  against `_2040` reads nothing but the leg's state-timeout (unmeasured).
- Armed 2026-12-04 (owner go; main b4d9b4ab1, automation DLL sha256 prefix 1370f76b on both
  installs, copy leases). Reading runs, all PASS attempt 1, controls ok, recompute 0 mismatches,
  0 setup faults: PP-14 `2026-12-04_0927` (90 cases 90 pass, 450 s) and `_0935` (89 pass / 1
  warn, the stock LT-2 strut's duration ratio 0.80, 442 s); PP-15 `_0942` and `_0951` (99 cases
  97 pass / 1 warn / 1 fail each: the MiniDrill's duration ratio 0.79 and the strut's 0.575;
  518 s / 511 s). Run to run the largest timing move is 0.06 fail lines on stock and 0.063 on
  modded (`part_parity_baseline.py spread`, which reads the motion measures since this change);
  nothing on stock comes within half a line but the strut. `pp14` (90 cases) and `pp15` (99) are
  pinned from both runs; the only motion bands are the strut on both installs and the MiniDrill
  on modded. `part_parity_baseline.py check` reads `gate=ok` on all four runs (PP-15: the
  strut's accepted fail). No stock entry: the stock strut reads 0.80 (warn), its band sits at half
  a fail line, so a stock fail would read past its drift limit and red as drift whatever the list said and leave-one-out in both
  directions per lane. The writer had refused both sweeps first: its completeness check read the
  atlas names from the still and FX keys only, so every motion case was `motion-atlas-missing`
  (fixed: `claimed_atlases` adds `motionAtlas` and the P9 block atlas). Armed confirmation
  flights on the branch, same DLL: PP-14 `2026-12-04_1021` PASS (89 pass / 1 warn, 447 s) and
  PP-15 `_1029` PASS (97 / 1 / 1, the accepted strut fail, 523 s), both `gate=ok`, reds 0.

### H.4 Lanes and wall time

Measured basis: P6 orbit state cases about 3.3 s per case at waves of 4 with one done wait (D.8);
E.8's 2.2 ms per render with readback. A motion case waits two motion times instead of one (the
window of H.2) and adds its ghost rows after the window: 17 frames x 2 rows x 2 views x 2 clears =
136 renders, about 0.3 s, plus about 200 unrendered scout primes per 10 s of window (under 0.1 s).
Planning rate 5 s per case (P6's measured rate plus the second wait, with P6's lesson that the first
estimate ran 50 % low); an orbit sweep adds about 30 s for the slow and late controls' normal routes.
Rev 1 estimated about 99 / 110 orbit cases (about 53 / 64 of P6's motion families plus all 22
`BaseServo` parts); M1's count (H.1) is 91 / 101 (54 / 64 plus 13 servos, the 9 rotors being
`rotor-spin-not-primed` exclusions), so the estimates below fell by about 40 s each (M6,
2026-11-27); the step count stays 3, set again from each lane's reading-flight `wall=`.

| Lane | Install | Cases (motion + controls) | Sweep estimate | Steps (480 s, +50 %) | `budgetSeconds` |
| --- | --- | --- | --- | --- | --- |
| PP-14 (new, `pp14`), orbit | stock-minimal | 54 + 13 servos + 24 control surfaces = 91 (counted by M1, H.1; 90 live, see below); 6 | about 515 s (measured 362 s) | 3 (2 as flown) | 2400 (1800 as flown) |
| PP-15 (new, `pp15`), orbit | modded-compat | 64 + 13 + 24 = 101 (M1; 100 live); 6 | about 565 s (measured 444 s) | 3 (2 as flown) | 2400 (1800 as flown) |
| PP-5 / PP-6 (third label `pp5mo` / `pp6mo`), air | stock-minimal / modded-compat | 10 chute cases (5 semi, 5 full); 3 | about 70 s (a semi wave about 15 s, a full wave about 35 s: semi done 1.7 to 3.5 s after the press, full 4.9 to 13 s, D.4) | 1 | 3000 (from 2400) |

Each orbit lane: LoadGame, the four settings, `WarpToUT`, `op=reset motion=all`, three (two as flown) `op=run
motion=all controls=true maxSeconds=480`, quit without saving; tier `operator`, armed since 2026-12-04,
`[retry] policy = "none"`, one slot each, on the installs PP-1 to PP-4 use. The orbit lanes are new
lanes and not a label in PP-3 / PP-4, because those are ARMED and the P5 gate reds a label with no
baseline section (`no-baseline`, Appendix F). The chutes join PP-5 / PP-6 (report-only) as a third
label with its own reset and run step, since 70 s of sweep does not earn its own boot and LoadGame
(fast-lane rule, the `pp5fx` precedent); the budget gains that reset and run step (120 s + 540 s:
2820 s of steps). The motion label runs LAST, after the FX label, so a label never flown cannot
stop the two flown ones (an unmet step ends the drive).
No modded-restock lane: motion does not depend on Waterfall, and modded-compat holds the ReStock
models. Each lane's first flight is a `limit=20` reading flight and its step count is set from its
`wall=` (D.8). PP-11 is taken (the mod-parts lane, branch `mod-parts`, PR #2836), so Appendix G's rig lanes,
written as PP-11 / PP-12, move up when P9 builds them; PP-12 and PP-13 are left to them, and
PP-14 and PP-15 are free on `origin/main` and on every remote branch (re-checked 2026-11-27). Expected wall per full pass: about 660 s (PP-14), 715 s (PP-15), plus about 90 s on
each of PP-5 / PP-6.

As flown (2026-11-27 / 28, main 05c456742, reference DLL; report-only): the live plans hold 90 / 100
orbit cases, one fewer than M1's fixture count, because #2862 made the orbital scanner (an animation
group with no deploy clip) a `no-animation` exclusion. PP-14 `2026-11-27_2359` PASS: the first step
finished the sweep at 362.2 s, the others answered `done=true` in 0.4 s, 456 s wall. PP-15
`2026-11-28_0007` PASS: the first step hit its 480 s box at 421.7 s with 95 of 100 cases, the second
took 22.1 s, the third 0.4 s, 535 s wall. So both run two steps (PP-14's sweep fits one with 118 s to
spare and the second is D.8's margin; PP-15 needs both) and `budgetSeconds` 1800 (the step budgets
sum to 1620, PP-3's 1800). The air labels ran alone on motion-label-only local copies (`pp5mo`
`2026-11-27_2306`, 85 s; `pp6mo` `_2308`, 90 s), inside H.4's estimate; PP-5 / PP-6 keep their one
step and 3000. Verdicts and findings: `autotest-status.md` and todo GHOST-DEPLOY-MOTION-TIMING-2026-11-26.

Air risk: a full case falls for the semi wait plus a window of up to about 27 s from 1600 m; P6's
300 m terrain guard ends a case `died-settling`. If the reading flight shows it, the motion label
spawns at 1900 m (still inside the 2000 m flying unpack range, D.4).

### H.5 Viewer

- A motion case joins its part's skin like a P6 state case (D.7), its family words after P6's and
  P8's (`motion-*` states), with its chips: lag, duration ratio, curve shape, and the flags.
- Strip block, per view: REAL | GHOST same time | GHOST same progress | DIFFERENCE (real against the
  same-time ghost), CSS crops of the motion atlas. One JavaScript clock sets a single CSS variable
  (the frame index) that every row's `background-position` reads, so all rows move in lock step;
  Play / Pause plays the frames at their REAL offsets (true speed, with a 0.25x toggle), since the
  frames are not evenly spaced in time (window extension, doubled spacing) and CSS `steps(K)` (the
  F5 strips) assumes they are; a scrubber (`input type=range`) sets the frame; with
  `prefers-reduced-motion` the strips start paused. No canvas, so it works on `file://`.
- Timing chart, inline SVG per case: real and ghost pose progress against the seconds since the
  press, the press and the event UT as ticks, t10 / t50 / t90 marks, the lag drawn between the two
  t50 marks, and the scrubber's frame as a vertical line.
- Details: the per-frame table (offset, stock clock, both progresses, the same-time and matched
  measures per view), the per-transform travel and stagger, the press and event proof.
- Filters: Family gains `robotics`, `control-surface`; a Motion flags filter (`motion-snap`,
  `motion-stepped`, `motion-not-modelled`, `travel-differs`, `progress-disagree`). Regression:
  per measure moves past its own warn distance, and flags added or dropped.
- `--gif` (the reserved flag of section 8, built here): per motion case an animated PNG
  `<caseId>.motion.apng` (default) or a GIF (`--gif-format gif`), each frame the `side-a` REAL |
  GHOST same time | GHOST same progress tiles side by side, each frame shown for its real duration
  (at least 20 ms). Stdlib only: the atlas decoded by `gui_mirror.py`'s `read_png`, APNG written as
  zlib plus the `acTL` / `fcTL` / `fdAT` chunks, GIF through a median-cut 256-colour palette and an
  LZW writer. Written under the site's `img/`, linked from the case; the case row's `strips` slot
  (`part_parity_view.py`, now `None`) carries the motion atlas and the animation paths.
  Round-trip decode tests in `harness/lib/test_part_parity_view.py`.
- Built (M5, 2026-11-27), with these readings of the plan:
  - The frame clock is per case: each case's motion box carries its own `--f` (Play / Pause, the
    0.25x toggle and the scrubber, which pauses), and the header's Play strips button, shown
    when the site has an FX strip or a motion case, plays or pauses every clock at once; with
    `prefers-reduced-motion` every clock starts paused. A frame shows until the next frame's real
    offset (at least 20 ms); the last frame is held 1 s before the loop restarts, in the page and
    in both animations.
  - The 1:1 dialog shows a view's motion row at the case's current frame and follows the scrubber.
  - A slow or late control's normal route (`<controlId>--normal`) is a control row right under its
    control, with the control's outcome and judgement (the two routes are judged together), never
    a part case; the sweep header's motion counts are partparity's (the manifest's part cases).
  - `--gif-format` without `--gif` refuses (exit 2); `--gif` over sweeps with no motion case writes
    nothing and says so. The animations go to `<out>/img/<k>/<caseId>.motion.apng|.gif` (k: the
    sweep's index), always copied under the site whatever `--images` says. The APNG keeps the
    atlas's RGBA exactly; the GIF has no partial alpha, so its frames are the atlas composited
    over the page's tile grey `#8f959c` (one global palette, exact when the frames hold at most
    256 colours). A case whose atlas does not decode or does not match its sidecar's layout is
    reported on stderr and keeps no animation; the run still writes the site.
  - A malformed motion sidecar (an array that is not one, a number that is not one) is a problem
    on its own case's row (`motionProblem`, shown as a note on the case), never a stop of the
    site: every array is type-checked before it is read and every number the page formats is a
    number or null in `data.js`. partparity's motion readers read a non-array as empty.
  - The chart's ghost line is the scout grid (`motion.scout`), the real line the real frames; the
    event ticks are `stateProof.events` UTs from the press.

### H.6 Motion defects visible from the code (to be measured by P7)

Read on `origin/main` a3812a8d4. Each is a hypothesis until the reading flight measures it (M0
checks the first live); filed as todo GHOST-DEPLOY-MOTION-TIMING-2026-11-26. Item 1 was confirmed
live and fixed on playback by PR #2838 (2026-11-26, owner approval), which also carries the todo entry: the five end-marked
families now play their motion over [event UT - motion, event UT], the motion being the clip at the
module's own speed over its travel. The motion lanes of H.4 keep measuring it, so a regression shows
as lag again.

1. A deploy plays one clip LATE on the ghost, for five of the seven in-orbit families. The pollers
   emit only at the END of stock's motion: deployables skip `EXTENDING` / `RETRACTING`
   (`Recording/PartStatePoller.cs:737-739`), gear skips "Deploying" / "Retracting" (`:776-777`), a
   cargo bay mid-travel reads neither open nor closed (`Recording/FlightRecorder.Classifiers.cs:261-276`),
   a standalone animate generic is deployed only at `animTime >= 0.99`
   (`FlightRecorder.Classifiers.cs:86-90`, read at `FlightRecorder.ReflectionClassifiers.cs:856`),
   a ladder's `Extending` name reads as unknown (`FlightRecorder.ReflectionClassifiers.cs:805`). The
   ghost then STARTS its transition at that event UT
   (`Ghost/GhostPlaybackLogic.HeatDeployablesLights.cs:615-618`) and runs one clip from there
   (`:201`). So a replayed panel, gear leg, bay door or ladder begins to move when the real one had
   finished, and finishes one clip after it: several seconds for a large panel or bay, and a gear
   deployed just before touchdown is still swinging out when the ghost lands. P6's own event-route
   prime at `tE = last event UT + clip + 1 s` (D.5) is consistent with this. Animation groups (their
   `isDeployed` is set before the clip, D.3), the airbrake (read from its event activity at the
   press, `FlightRecorder.ReflectionClassifiers.cs:886-905`) and chutes (state set at the start)
   emit at the start, so they do not lag.
2. The in-between pose is a straight line between two sampled ends. The ghost samples a clip at two
   times only (`Ghost/GhostVisualBuilder.AnimationSampling.cs:523-536`, the scored branch `:470-508`)
   and poses every transform at one shared fraction with `Lerp` / `Slerp`
   (`GhostPlaybackLogic.HeatDeployablesLights.cs:249-254`). Stock's keyframe curves (ease in and
   out), a staged clip (one panel segment after another) and a transform that turns more than 180
   degrees (Slerp takes the short way) are lost: `curveShapeDev`, `staggerDev`, `travelRatio`.
   Fixed on playback 2026-11-30 (branch `pp-fix-clips`): the build samples each clip densely and
   keeps the fewest keys that reproduce it within 0.5 mm / 0.25 deg / 0.002 scale, no key step
   turning more than 90 deg (`GhostPlaybackLogic.DeployCurve.cs`,
   `GhostVisualBuilder.DeployCurveSampling.cs`); playback blends the two keys around the fraction.
   The ends write the old two poses unchanged, and a transform the clip moves only in between its
   ends (its two ends at its rest pose) is driven too.
3. Chutes snap open. The semi and full canopy poses are written at once
   (`Ghost/GhostPlaybackLogic.PartEvents.cs:916-919`, `:1702-1705`), while stock plays its clips
   over seconds: the five stock-minimal chutes carry `semiDeploymentSpeed = 0.5` and
   `deploymentSpeed = 0.12` / `0.16667` (the install's ConfigCache; that they are the clip speeds is
   M0 U6), and P6 measured semi done 1.7 to 3.5 s after the press and full 4.9 to 13 s (D.4).
   `motion-snap`. Fixed on playback 2026-11-30 (branch `pp-fix-chutes`): the chute events mark the
   START of stock's clips (the poller reads the state stock sets before `PlayDeployAnimation`), so
   each stage now plays from its event UT over the clip length divided by the module's speed
   (`semiDeploymentSpeed` / `deploymentSpeed`), sampled at 25 points along the clip at build time
   (canopy root scale and position, and every rigged canopy bone; `GhostPlaybackLogic.CanopyGrowth.cs`).
   The full clip is sampled after the semi one ends, as stock plays it. A pure function of the
   event UT; a start seed and a snapshot baseline still show the stage's end at once. The aim keeps
   the root's rotation, and its full-stage spread now eases from a third to full over the clip as
   stock's does (`spread / (3 - 2 * normalizedTime)`).
4. Servos move in 4 Hz steps. A hinge, rotation servo or piston ghost is posed only when an event
   is applied (`Ghost/GhostPlaybackLogic.Robotics.cs:287-300`); the per-frame pass advances only
   rotors and wheels (`:353`, `:371`, `:411`); the recorder samples a moving servo at most every
   0.25 s on a deadband change (`Recording/FlightRecorder.cs:606`, `BackgroundRecorder.cs:209`). So a
   sweep replays as a staircase up to one sample behind: `motion-stepped`, `angleMaxDevDeg`.
   Fixed on playback 2026-11-30 (todo GHOST-DEPLOY-MOTION-TIMING-2026-11-26 item 4): the ghost
   blends between consecutive recorded samples of one module at the playback UT
   (`Ghost/GhostPlaybackLogic.RoboticInterpolation.cs`), holding after a Stopped. Found with it
   (item 6 there): a telescoping piston (`piston.03` / `piston.04`) moved only its top rod; the
   ghost now spreads the `slaveTransformNames` sleeves between the moving and base transforms as
   stock's `ModuleRoboticServoPiston.LateUpdate` does.

Measured and FIXED (todo GHOST-SURFACE-DEPLOY-MOTION): an airbrake or control surface has no
Animation, so its ghost ran the 3 s default clip. Stock moves every flight surface at 25 deg/s
whatever its config says (`actuatorSpeed` is reset each FixedUpdate to `originalActuatorSpeed`,
captured in OnAwake before the config is applied; PP-14 `2026-11-27_2359` measured 25 deg/s on
parts configured 20 to 40), so the ghost now runs |deploy angle| / 25 deg/s
(`GhostPlaybackLogic.SurfaceDeflection.cs`). A displaceVelocity blade adds its deploy angle straight
onto the deflection (no rate limit), so its ghost snaps, and the planner predicts the shortest
window for it (`PartParityMotionRules.SurfacePredictedSeconds`). A module naming no
`transformName` uses stock's `obj_ctrlSrf`. Stock's deployed pose is
`AngleAxis(d, right) * neutral` (fixed surface, airbrake) or `neutral * AngleAxis(-d, right)`
(blade) with a sign from the centre of mass and the invert flags, so the recorder stores the signed
`d` in the DeployableExtended event's value (`Recording/SurfaceDeployDeflection.cs`; 0 in older
recordings keeps the built pose). Still open: a part with two clip-driven families shares one clip
length, last written wins (`GhostVisualBuilder.AnimationSampling.cs:459`).

### H.7 Work breakdown

Rule (D.10, E.9): two pieces in flight never touch one file, each is green on its own, and every C#
literal a Python cell mirrors changes in ONE piece with its mirror. M1 adds the mirrored
`PartParityMotionRules.cs`, holding every motion constant. Docs: each piece edits only its own H
subsection.

| # | PR | Files | Runs alongside | Acceptance |
| --- | --- | --- | --- | --- |
| M0 | Spike (throwaway branch, never merged, the P0 / E0 pattern), two flights on stock-minimal and one in the air: U1 rendering the real part on target frames during its live clip (the frame time and the stock clip clock, at a wave of 4); U2 a ghost primed afterwards at increasing UTs gives the same pose as one advanced frame by frame in lock with the real (fraction within 1e-4); U3 the one-clip lag of H.6 item 1 on `solarPanels4` and `GearSmall` (`eventDelayS` against the clip length); U4 a lone servo in orbit driven through its target field with electric charge, and the recorder's robotic poll reading it; U5 a control surface deploy on the radial context, its sign; U6 the speed fields stock applies to each family's clip (decompiled `ModuleParachute`, `ModuleDeployablePart`, `ModuleAnimateGeneric`, `ModuleWheelDeployment`, `RetractableLadder`); U7 the framing ghost's box against the real motion's swept box | spike branch only | before everything | every unknown answered in H.2 |
| M1 (DONE 2026-11-27) | The contract, both sides: `PartParityMotionRules` (families, predicates reused from `PartParityStateRules`, the two new ones the pollers' own (`PollControlSurfaces`, the robotic poll), exclusions, words, the `motion=` / `frames=` args and their refusals `motion-arg-invalid` / `frames-arg-invalid`, `IsMotionRun` at every state-run site, `PlanCases`, `ControlSetFor`, `PlanFrameTargets`, the progress and timing math, the control judges' thresholds, the key tables and `MotionAtlasRows`); AND every Python mirror (`partparity.py` constants, readers, `control_set`, the sync cells, hlib's arg table); committed fixture part lists `Source/Parsek.Tests/Fixtures/PartParity/motion-parts-<profile>.txt` with xUnit count pins. BUILT: the counts of H.1, the timing golden shared by both sides, `test_hlib.py`'s arg cells | `PartParityMotionRules.cs` (new), `TestCommandPartParitySweep.cs`, `PartParityJson.cs`, `PartParitySweepPlan.cs`, xUnit, `harness/lib/partparity.py` (constants, readers), `test_partparity.py` (sync class), `hlib.py` (arg table) | M2 | `dotnet test` and the lib suite green; with `motion=none` every plan, control set and `settings` equals today's for PP-1 to PP-10; synthetic curves move exactly their own measure (late, slow, eased, staged, snapped, stepped) |
| M2 | Robotic poll extraction: the active recorder's per-module robotic poll moved to `PartStatePoller.PollRobotics`, called by `FlightRecorder`; the background recorder untouched (the S2 light precedent) | `Source/Parsek/Recording/PartStatePoller.cs`, `FlightRecorder.PartEvents.cs`, `FlightRecorder.PartModuleStates.cs` (the active sink's ownership guard) | M1 | `scripts/refactor/il_compare.py --fold` shows the moved body only; recorder tests green. Done 2026-11-27: il_compare lists only `CheckRoboticState` (now the wrapper), the new `PollRobotics` and the `PartPollSink.ShouldPollCachedModule` guard with its active override; the moved body differs from the old one only by fields read as arguments and the sink indirection |
| M3 (BUILT 2026-11-27, awaiting the dev-install run) | Live motion engine: `PartParityMotionDriver` (P6's press, step, poll and observe reused from `PartParityStateDriver`; the framing ghost; the live real frames; the scout and render ghosts; the servo drive and the radial context; the three controls' altered routes; the motion atlas through `PartParityImage`), the motion wave dispatch in `PartParitySweepRunner`, the chute motion hook in `PartParityAirContext.RunWave` (the `DecideAdmission(args, active,` call the hlib cell reads stays in `ParsekTestCommandAddon.PartParitySweep.cs`, which M3 does not edit), the in-game cell's `motion=` filter (no new `[InGameTest]`) | `PartParityMotionDriver.cs` (new), `PartParityMotionMetrics.cs` (new, pure, no constants), `PartParitySweepRunner.cs`, `PartParityAirContext.cs`, `PartParityCaseCapture.cs` (keeps `AtlasRowsFor`), `PartParityInGameTests.cs`; no mirrored file. As built also: `PartParityMotionRules.cs` (the late judge's `LateMustFailOnLag` and the `--normal` route suffix, both asked for by M4's derivation and mirrored there), `PartParityJson.cs` (two writer helpers, no key change), `PartParityStateDriver.cs` and `FlightRecorder.cs` (visibility only), xUnit `PartParityMotionPlanTests.cs` / `PartParityMotionMetricsTests.cs`; the motion acceptance step rides the existing `SweepStateAcceptanceSet` cell | M4 | a dev-install run over `longAntenna`, `solarPanels4`, `GearSmall`, `mk2CargoBayS`, `telescopicLadder`, `airbrake1`, `hinge.01`, `StandardCtrlSrf` (radial) and the three controls: every case writes its frames, controls ok, nothing left after teardown, sidecars parse |
| M4 (DONE 2026-11-27) | Harness judge: `judge_motion`, the flags, the motion recompute (atlas frames and the timing arrays), the motion controls' judges, the press gate over the motion families, the verdicts JSON | `harness/lib/partparity.py` (logic), `test_partparity.py` (new cells) | M3 | lib suite green on synthetic sidecars: each control's perturbation is caught, a mutated frame reds INVALID(parity-instrument), a stowed / state / FX sweep judges byte-identically to before. BUILT (H.3 "Built"): a synthetic motion sidecar + atlas builder in the tests; every control's perturbation caught (and an unperturbed one bad); mutated atlas tiles and tampered arrays INVALID(parity-instrument); ten legacy stowed / state / FX / burst sweeps hash to their pre-M4 digests. For the C# side: `JudgeGhostLate` must require the lag fail only when the 1.0 s shift is past the line (its xUnit cell for a 10 s motion expects `bad`), and M3 writes the slow / late normal route as `<controlId>--normal` |
| M5 (DONE 2026-11-27) | Viewer and `--gif` (H.5) | `harness/tools/part_parity_view.py`, `harness/lib/test_part_parity_view.py` | M3 (after M4) | viewer tests green (the node page tests read back lock step, the scrubber and the chart); the APNG and GIF decode back to the atlas tiles. BUILT (H.5 "Built"): over M4's synthetic motion sweep, the rows equal partparity's `judge_motion`; the node page tests read every crop of a case from its one `--f` at the scrubbed, ticked and wrapped frame, the clock's delays (real offsets, 0.25x, the 1 s hold), reduced motion, the chart's lines, marks, lag and frame line; the APNG (each frame rebuilt and read by `gui_mirror.read_png`) and the GIF (a test-side LZW decoder) decode to the atlas tiles; three legacy sites (stowed, state, FX) keep their pre-M5 `data.js` and built-DOM digests. For M3: the viewer reads `motion` (the M4 keys), `motionAtlas {file, tile, rows, cols}` with rows `real:` / `ghost:` / `ghost-matched:<view>` and one column per frame, `stateProof.events`, and the normal routes under `<controlId>--normal` |
| M6 (DONE 2026-11-28) | Orbit lanes PP-14 / PP-15: specs, lane catalog regen, hlib wiring cells (the lane shape cells and the operator-tier reason table in `test_hlib.py`), `autotest-status.md` rows | `harness/scenarios/PP-14-*.toml`, `PP-15-*.toml`, `docs/dev/flight-profiles.md`, `docs/dev/autotest-status.md` | M7 (C# half) | harness suites green; first flights on request (`limit=20`, then full), findings filed. BUILT: `PP-14-part-parity-motion-stock` / `PP-15-part-parity-motion-modded` (tag `pending-flight`, H.4's steps and budget), `PartParityMotionLaneShapeTests` (the lane shapes, the log pins, the `motion cases:` literal; its runner half arms itself when M3's `PartParityMotionDriver.cs` is in the tree, so M3 must log `PartParityMotionRules.FormatCounts` on the PartParity tag at Info, as the state and FX counts are), `REVIEWED_UNTAGGED` rows, the status rows. FLOWN: reading flights `limit=20` (`2026-11-27_2159` / `_2202` INVALID, fixed by #2862; `_2258` / `_2302` INVALID, fixed by #2864; `_2350` / `_2353` PASS), then full PP-14 `2026-11-27_2359` and PP-15 `2026-11-28_0007` PASS (controls ok, recompute 0, every sidecar complete); steps 3 -> 2, budget 2400 -> 1800 from their walls (H.4 "As flown"); tag `flown` |
| M7 (lane half BUILT 2026-11-27, label READ 2026-11-27) | Air motion labels `pp5mo` / `pp6mo` in PP-5 / PP-6 | the two specs and the M6 doc rows, after M6 | M6 | a dev-install run of `parachuteSingle` and `parachuteLarge` semi and full writes its frames. BUILT with M6: the third label in both specs (an air reset and one `contexts=air motion=all` step, LAST in the lane, budget 2400 -> 3000, its own step, applier and `motion cases:` pins; report-only, so no P5 `no-baseline`), the air half of `PartParityMotionLaneShapeTests`, the two lane rows. READ: each label alone on a motion-label-only local copy, `pp5mo` `2026-11-27_2306` and `pp6mo` `_2308` PASS (controls ok, 10 chute fails each on the expected snap); the committed PP-5 / PP-6 have not flown whole with the label |

Order: M0; then M1 and M2 together; M3 and M4 together (M4 on M1's synthetic helpers); M5 after
M4; M6 after M3 and M4; M7 after M3 (its lanes after M6). The C# pieces get the end-of-task review;
M2 carries its IL fold proof as its review evidence.

What P7 reuses from P6 and P8 unchanged: the D.1 family table, predicates, presses, done signals,
timeouts and exclusions; `PartParityPollSink` and the shared pollers; the case preparation and its
two repairs; `GhostCoOrbitalRig.TryBuildGhostFromSnapshot`, the D2 seam and
`PrimeHiddenPartStateAtUT`; the capture primitive `CaptureSides`, the light rig and the double
clear; section 6's measures and their Python recompute; the wave slots, worst-case admission, host
guard, resume, harvest and archive; the press gate and the gate order; the air context; F5's strip
crops and play button (extended to a clock).

### H.8 Owner questions

None block the plan. Item 1 of H.6 is decided (owner, 2026-11-26: fix on playback, done in #2838).
Two decisions follow the reading flight, each about a fix, not about P7:

- H.6 items 2 to 4 (curve, chute snap, servo steps): each is playback-only (more clip samples at
  build, the canopy clip over stock's speeds, interpolation between servo samples) and records
  nothing new; the reading flight shows how visible each is at playback speed.
- Whether the P7 lanes are armed once two reading runs match (P5 rule), or stay report-only.
  Decided 2026-12-04 (owner go): PP-14 / PP-15 armed (H.3 "Armed"); the air labels stay
  report-only with PP-5 / PP-6.

### H.9 Review disposition

Rev 1 had a self-review against the code (the window for a late or slowed control route, the
ghost crossings read from the scout grid, the framing pose per family); the clean-context review
(merge-blocking findings only) ran on 2026-11-27, after the merge with main that renumbered this
plan from Appendix G to H and its orbit lanes from PP-12 / PP-13 to PP-14 / PP-15. Its findings and
their fixes:

- The slow control could not pass on `longAntenna`: since #2838 an end-marked family plays its
  motion over [event UT - motion, event UT] with the motion time stamped at build, so doubling the
  clip after the build changed nothing and doubling the motion time moved the start before the
  press. Fixed: the slow control's subject is `airbrake1`, a start-marked family (H.3).
- H.8 still listed the item 1 fix as open after H.6 recorded it fixed in #2838. Fixed (H.8).
- H.4's sentence on Appendix G's lane ids disagreed with Appendix G, which names PP-11 / PP-12 while
  the mod-parts branch already holds PP-11. Fixed: H.4 says G's ids move up when P9 builds them.
- The todo entry GHOST-DEPLOY-MOTION-TIMING-2026-11-26 pointed at Appendix G.6. Fixed (H.6).
- Minor: M3 named the wrong file for the `DecideAdmission` call the hlib cell reads. Fixed (H.7).

## Appendix I. The read list: the gate of a mod pack's lane (2026-12-29)

Todo PARTPARITY-MOD-LANES-GREEN-ON-REAL-FAULTS. Until 2026-12-29 the lanes of the mod packs only
reported, and PP-81 was green with 22 fails, 12 of them from three real faults. Bands (Appendix F)
would need two flights for every pin of thousands of cases, and most of their numbers would say
nothing. What a pack's lane has is one flight that somebody looked at.

**The rule.** `harness/partparity/read-<profile>.json` keeps, for each label, the fails of that flight:
the case, what fails, how far in fail lines, and why it stays. An armed lane then reads:

- **red** `new-fail`: a fail that is not on the list. One with a size counts from 2 fail lines on;
  under that it is a `just-over-line` note. A missing, hidden or extra mesh, a wrong skin, a missing or
  one-sided effect, a failed ghost build and a crash have no size and red at once.
- **red** `grew`: a listed fail past three times the size it was read at, or 3 fail lines more,
  whichever is larger.
- **red** `gone`: a listed case the sweep no longer plans, or fewer cases than when it was read.
- **INVALID(parity-incomplete)** `unmeasured`: a case that was measured then and was not now; a flame or
  smoke that was judged then and is dark on both sides now (the list keeps `<route>:<layer>` for each
  effects case, in `judged`); an effect whose own two sample halves disagree and that reads 5 fail
  lines or more. No effect of 1,650 cases read more than 3.2 that way, and over 1,578 pairs of flights
  one judged flame went dark, in a flight where it was a fault. Smoke in orbit is left out since
  2026-12-29: it is never judged when both sides draw it, and which view catches a puff is chance (PP-143
  read INVALID over the smoke of two boosters that passed). In the air it still counts.
- **notes**: each listed fail with its reason (`read-fail`), and a listed one that no longer fails
  (`read-fail-gone`): pin the list again, or the fault can come back unseen.

The view and the route are not part of a fail's name: a difference just over its line shows in one view
today and in the next one tomorrow. A mesh is named by the last two names of its path. A label with a
baseline section keeps the bands; a label with neither reds an armed lane.

**Writing one.** `tools/part_parity_baseline.py read --label L --why 'CASES=TEXT' <sweep dir>` takes what
the newest flight shows; an older one given with it only widens the sizes, and a case it
measured is not excused (`notRun`) when the newest one lost it. It writes nothing while a failing case has
no reason. The steps are in `harness/partparity/README.md`.

**Measured** on 253 archived sweeps of 107 labels, 2026-12-21 to 2026-12-29. Two flights of one label
with no change between them differ by next to nothing in these terms; 1.5 fail lines for a new fail gave
chance reds (a sun-tracking panel one degree further, 1.6 lines), 2.0 did not. With the lists of
2026-12-29 the newest flight of 102 labels passes. The other two red on purpose, on fails taken off
their lists by hand: PP-20's foot pads, fixed after that flight, and PP-78's runway piece under KSP's
green mouse-over highlight. Of the 77 older flights 49 pass and 28 do not, all but two or three on
faults that were real then: the seven dark flames of Starship Expansion, the scoops of Moldavite
Machines, the shrouds of Near Future Launch Vehicles, the 128 cases of the rocket packs.

**Not yet:** 134 labels of 79 lanes are listed on 2026-12-29. The lanes left out and why: `harness/partparity/README.md`.
