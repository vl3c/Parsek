# Plan: ghost RCS puffs per nozzle (todo RCS-PER-NOZZLE-RECORDING)

> Archived 2026-12-23: step 1 is on main (todo RCS-PER-NOZZLE-RECORDING, closed, volume 13). Step 2 (nozzle glow) was not built; section 11 keeps why.

Status: step 1 (recording and puffs) BUILT 2026-11-30 on branch `rcs-per-nozzle`, not flown;
step 2 (nozzle glow) not started, see section 11. Planned 2026-11-30. Owner go: Vlad 2026-11-30 ("it really helps to see accurate RCS puffs
during mission watching"), reversing the 2026-11-24 "stays a known difference" ruling.

## 1. Player rule

A ghost's RCS block puffs from the nozzles the real block fired, not from all of them. A
translation shows one side of the block firing; a rotation shows the nozzles that turned the
craft. Short SAS twitches stay as invisible as they are today. A recording made before this
change looks exactly as it does today (every nozzle at the block's mean).

## 2. Today

- Recorder: one power per RCS module, `ComputeRcsPower` = sum(thrustForces) / (thrusterPower x
  N), N = `thrustForces.Length` (= `thrusterTransforms.Count`, other variants' transforms
  included). Events `RCSActivated` (value = power) / `RCSThrottle` (|delta| > 0.05) /
  `RCSStopped`, start debounce 8 firing frames, stop after 25 quiet frames
  (`FlightRecorder.ProcessRcsDebounce`, shared by the active recorder, `BackgroundRecorder`,
  `ParsekFlightPostSwitchAutoRecord` and `PartParityFxDriver`).
- Stock (decompiled `ModuleRCS.FixedUpdate`): nozzle i gets `thrustForces[i]` from
  `Max(Dot(axis_i, input), 0)`, zeroed every step, nonzero only past EPSILON 0.05.
- Ghost: `SetRcsEmissionWithOutcome` plays every particle system / KSP emitter of the module at
  `RcsNozzlePower(mean)`; `RcsGhostInfo.particleThrusters` (P8 F2) already maps each particle
  system to its nozzle index i, read-only today.
- Measured cost base (456 committed section-authoritative `.prec` files): RCS events are 2,981
  of 41,203 part events (~83 KB of 10 MB); worst file, a docking flight: 798 RCS events, ~22 KB
  of 120 KB. A part event is 28 bytes on disk.

## 3. Data: one new additive event type

`PartEventType.RCSNozzles = 48` (next free explicit number; recheck `PartEvent.cs` and open PRs at build
time). `value` = the lit-nozzle mask as an exact integer in a float (bit i = nozzle i, i <
24; 2^24 is exact). `moduleIndex` / `partPersistentId` as on the other RCS events.

- Additive enum member: no format or generation bump (`docs/dev/design-save-format-policy.md`,
  the forward-compat note in `PartEvent.cs`: an older build raw-casts it, ignores it in
  `ApplyPartEvents`, and `IsGhostingTrigger` defaults to true, same as every other RCS event).
- Absent mask (old recordings, a module with more than 24 nozzles, a module whose mask was
  never written): today's behaviour, every nozzle at the mean. No migration.
- No per-nozzle strength is stored. A lit nozzle draws `RcsNozzlePower(mean x N / lit)`
  (the recorded mean spread over the lit nozzles instead of the active ones), clamped [0.1, 1]
  as today.

## 4. Recorder rule (pure, in `FlightRecorder.EngineAndRcs.cs`)

Per module key, alongside the existing debounce state:

- Per firing frame, `frameMask` = bits of `thrustForces[i] > 0`.
- `litMask` = OR of `frameMask` over the last W = 25 firing-or-quiet frames (a per-nozzle
  last-fired frame counter; a bit drops after 25 frames without firing, the same 0.5 s the stop
  debounce uses). This keeps SAS alternation from flickering the mask (both sides read lit,
  which is what stock shows on average) and keeps a translation to one side.
- Write `RCSNozzles` when the module starts recording (same UT, written BEFORE `RCSActivated`
  so the activation already draws the right nozzles) and afterwards whenever `litMask` differs
  from the last written mask AND the new value has held K = 8 consecutive frames (the start
  debounce). Not written while the module is not recording; `RCSStopped` needs no mask.
- Modules with N > 24, or N == 1 (the mask is always 1), write no mask.
- The background recorder and the post-switch auto-record path go through the same function
  (new dictionary parameters on `ProcessRcsDebounce`; `PartParityFxDriver` gets the same call
  so the parity rig's ghost carries the mask too).
- Logging: one Verbose line per written mask (`RCS nozzles: pid= midx= mask=0x.. lit=k/N`),
  rate-limited per key.

## 5. Seeds and the optimizer

- `PartStateSeeder.SeedRcs` / `EmitRcsSeedEvents`: a module seeded as already firing also seeds
  its current lit mask (from `thrustForces`) as an `RCSNozzles` seed before its `RCSActivated`
  seed. `PartTrackingSets` gains `lastRcsMask`; `PartStateSeeder.Diff.DiffRcs` emits the mask
  with the activation.
- `RecordingOptimizer.SeedEvents`: the RCS transient state carries the last mask; a split seed
  for an active module writes `RCSNozzles` (when known) then `RCSActivated`.
  `IsRcsVisualStateEvent` includes the new type; `BoundaryTransientEventCoversSeed`: a boundary
  `RCSNozzles` covers a mask seed.
- `RecordingOptimizer.TailTrim.IsInertPartEventForTailTrim`: `RCSNozzles` is inert (power
  events carry the activity). `SwitchSegmentNoOpClassifier.IsMeaningfulPartEvent`: not
  meaningful on its own. `GhostingTriggerClassifier`: true, like the other RCS events.
- Every other switch over `PartEventType` with an RCS arm (grep `RCSThrottle`) gets an explicit
  decision; `GhostPartEventApplyLog` tallies it.

## 6. Playback

- `RcsGhostInfo` gains `int nozzleMask = -1` (-1 = unknown: all nozzles).
- New `ApplyPartEvents` arm `RCSNozzles`: set `info.nozzleMask`, then re-apply
  `SetRcsEmissionWithOutcome` at `info.currentPower` so a mask change mid-burn moves the puffs.
- `SetRcsEmissionWithOutcome`: the decision half computes, per particle system, lit or not
  (`TryGetParticleThruster` -> bit test; an unmapped system stays lit, today's behaviour) and the
  per-lit-nozzle power. The Unity half stops / clears / hides an unlit system as it does for
  power 0 and plays a lit one. KSP emitters (`kspEmitters`) and `fxRules` are per FX instance,
  so the build records each emitter's / rule's nozzle index next to it (same index as the
  particle systems of that `fxInstance`); unmapped ones stay lit.
- `RestoreAllRcsEmissions` already re-applies through `SetRcsEmission`, so the mask survives FX
  suppression with no change.
- Nozzle glow (`GhostVisualBuilder.RcsGlowPowerIsPerNozzle` gate, ReStock
  `BuildReStockRcsGlow`): step 2 of this plan, same PR if small. The glow is a pure function of
  UT over the row's events (`GhostPlaybackLogic.NozzleGlow`, `TryReadGlowPower`); with a mask
  timeline each nozzle's clip i takes the lit nozzle power when bit i is set, else 0. Blocks
  whose recording has no mask keep today's dark glow.

## 7. Tests

- xUnit: the mask rule (translation -> one side; SAS alternation -> both sides stay lit, no
  write churn; a bit drops after 25 quiet frames; hold of 8 frames before a rewrite; N == 1 and
  N > 24 write nothing; mask written before `RCSActivated` at the same UT), the float encoding
  round trip through `TrajectorySidecarBinary` and the text codec, split seeds, tail trim /
  no-op classification, the playback decision (lit set and per-lit power, unknown mask = all,
  unmapped system = lit), a pre-change recording playing byte-for-byte as before.
- Live: the part parity FX cases (PP-7 orbit, ReStock lanes) - the "ghost-all" row should now
  match the real fired nozzles on `RCSBlock.v2` / `RCSblock.01.small` / ReStock blocks; a
  docking lane (bdock) to read the written mask counts and the `.prec` size against the base
  above. Flights on a copy lease only.

## 8. Docs

CHANGELOG 1 line; todo RCS-PER-NOZZLE-RECORDING closed with the fix and the measured cost;
`design-part-ghost-parity.md` R4 note updated (the known difference is gone for new
recordings; the parity rig's reported-only RCS measures can become judged - left to the part
parity work).

## 9. Out of scope

Per-nozzle strength (rotation inputs fire nozzles at different forces; lit nozzles share the
mean). Recording the pilot's input. Changing old recordings. The parity tool's multi-puff
direction measure (a tool issue, reported to the part parity session).

## 10. Review amendments (second opinion, 2026-11-30) - these override sections 4 to 7

1. Mask rule: a nozzle that fires while the module is recording is added to the lit mask and
   written in that frame (no hold on additions). A bit drops after Q quiet frames
   (`RcsNozzleDropQuietFrames`, a named constant; start at 12, tune from the docking lane's
   dither); drops are coalesced to at most one write per 8 frames. Worst case: a write per
   physics frame only while new nozzles keep joining, bounded by N additions per drop cycle;
   steady state is one write per input change. Tracking runs during the 8-frame start
   debounce, so the first mask is the OR of those frames.
2. Per-module `maskUsable` at ghost build: the mask is used only when every FX transform is a
   stock nozzle's emitter: its index under the model (`FindModelTransforms(fxTransformName)`,
   stock's emitter order) equals the ghost walk's and is below `recordedNozzles` (amended after
   the first flight: requiring the thruster's name refused RCSBlock.v2 and every ReStock block,
   whose puffs sit on `RCSjet`); otherwise the whole module ignores the mask (today's behaviour). No
   per-system "unmapped stays lit" mixing inside one block.
3. `lit` = popcount(mask AND mapped nozzles); 0 means unknown (all nozzles, old power). Never
   write a zero mask; a seed takes the mask from the tracked window, not a quiet frame's
   `thrustForces`.
4. `nozzleMask` resets to -1 whenever the module's power goes to 0: `RCSStopped` and every
   direct `currentPower = 0f` site (EngineRcsFx loop / seek resets, `Visibility.cs`).
5. No dependence on same-UT order: the `RCSNozzles` arm re-applies at the current power; a mask
   arriving at power 0 is stored only. Tests for both orders.
6. The deadband gate stays on the mean over active nozzles. `RcsEmission` gets the lit count
   (one lit nozzle takes stock's curve). `ApplyRcsFxRules`, `ApplyFxMagnitudeScale` and
   `SetKspEmittersEnabled` are split per nozzle (KSP emitters are the only particle source;
   gating particle systems alone changes nothing).
7. One recorder state object per module key (per-nozzle last-fired frame, lit mask, last
   written mask, last write frame), cleared or pruned at every `rcsActiveFrameCount` site.
8. Explicit `RCSNozzles` arms in `SwitchSegmentNoOpClassifier` (not meaningful) and
   `MissionStructureList.PartActions.cs` (null), extend the raw-cast forward-compat test with
   48, and grep the analyzer and harness Python for part-event-type whitelists.
9. Glow is a second commit; `TryReadGlowPower` returns false for the mask event and the mask
   timeline gets its own reader.

## 11. Build notes (2026-11-30)

- Step 1 as section 10 says, with these shapes: the window lives in `RcsNozzleMaskState` (per
  module key, `FlightRecorder.ApplyRcsNozzleMask` after the power half of `ProcessRcsDebounce`);
  `PartTrackingSets.rcsNozzleStates` points at the recorder's map, so a seed marks its mask as
  written and the next poll writes only a change (section 5's `lastRcsMask` is that map). The
  post-switch watch passes no map: it drops its events. The mask limit lives in
  `RcsNozzleMask.MaxNozzles` (`PartEvent.cs`), a type that references nothing, so the ghost's
  pure helpers do not join the type knot. All lit nozzles share one power, so the per-nozzle
  split of `ApplyFxMagnitudeScale` is that power for every drawn source (the unlit ones are dark).
- A ghost's mask resets to -1 when the RECORDED power is 0 (`RCSStopped`) and at the direct
  power resets, not when the deadband draws a positive mean dark: the recorder writes no new mask
  after such a dip.
- `PartEventApplyCharacterizationTests`' digest is measured on mono only (CI); member 48 is pinned
  by its own transcript cell and left out of the digest loop, so the digest stays mono's.
- Step 2 (glow) was not built, for two findings that make it more than a gate flip:
  (a) the FXModuleAnimateRCS clips are sampled all at once (`SampleNozzleGlowClip` over every
  Animation), so per-nozzle glow needs a per-Animation sampling pass (Unity-only, untestable
  headless) to attribute each colour to nozzle i; (b) binding a glow builds a `HeatGhostInfo` on
  the part (`AddNozzleGlow`, `throttleGlowsOnly` false for a clip with colours), which takes the
  block out of the reentry glow on EVERY recording, old ones included, unless the glows are bound
  only for a recording that carries masks. Design for it: one `NozzleGlowInfo` per nozzle
  (`nozzleIndex`, the persisted `animStates[i]` as its initial level), per-Animation samples
  cached per part and nozzle, ReStock's `ModuleRestockRCSGlow` one material per thruster; a
  mask reader beside `TryReadGlowPower` sets each glow's power to the lit-nozzle force
  (mean x N / lit, no floor) or 0, reset on a recorded power of 0; and per-nozzle glows built or
  bound only when the trajectory holds an `RCSNozzles` event for the module, so a recording
  without one keeps today's dark block and its reentry glow.
