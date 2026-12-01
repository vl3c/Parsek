# Ghost attitude seams

Status: BUILT 2026-12-01 (todo GHOST-ATTITUDE-SEAMS, branch `ghost-attitude-seams`); lane
`GA-1-watch-attitude-seams` owed. Flight scene only.

## 1. Player rule

A watched ghost must not visibly snap its orientation when its replay hands over from one kind
of data to another: from a recorded (physics-frame) stretch to an on-rails or synthetic stretch
(an orbit segment, an orbital checkpoint, a predicted tail, a continuation coast), between two
on-rails stretches, or from one recording's ghost to the next recording's ghost.

1. **Aligned attitude.** A controllable ghost (its snapshot has at least one part whose prefab
   has `ModuleCommand`) on any orbit-driven placement is shown lined up with its path: its nose
   axis exactly along the orbital velocity, its top (vessel-local -Z; KSP's `transform.forward`
   is the belly) rolled toward radial-out. Orbit segments, orbital checkpoints (with or without
   frames), predicted tails and continuation coasts all count. A segment recorded spinning (above
   `TrajectoryMath.SpinThreshold`, e.g. under PersistentRotation) keeps its spin-forward replay:
   that is real recorded motion, and the seam ease covers the switch to and from it.
2. **Nose axis.** The vessel's engines choose which end points forward: the summed direction the
   engines push, else the command parts' summed up axis, else the root's up axis.
3. **Seam ease.** When the attitude source changes between recorded and aligned, the attitude
   eases from what was on screen to the new one over 1.5 s of real time, so it reads the same at
   1x and at rails warp.
4. **Watch hand-off.** When the watch moves from ghost A to a new ghost B close by (B's first
   frame within 2 real seconds and 1 km of A's last), B starts from A's last attitude and eases.

What stays recorded: every physics-frame stretch (absolute points, surface, relative, the
body-fixed frames of parent-anchored recordings) keeps its real recorded attitude. Uncontrolled
ghosts (no command part: debris, spent stages) keep the recorded orbital-frame attitude exactly
as before, and never ease.

## 2. Mechanism

- **Axis at build time.** `GhostVisualBuilder.AccumulateAttitudeAxisContribution` adds, per
  snapshot part, an engine part's push direction (minus its prefab thrust transform's forward
  in the part frame, else the part's +Y) and a command part's +Y, both turned into the ghost root
  frame by the part's snapshot rotation (`GhostAttitudeAxisAccumulator`).
  `GhostVisualBuilder.AttachAttitudeAxisTag` picks the axis (`GhostAttitudeAxes.ChooseNoseAxis`;
  a sum that cancels falls to the next source) and puts a data-only `GhostAttitudeAxisTag` on the
  ghost root with the precomputed aligned orbital-frame rotation.
- **Aligned decode.** With `orbFrame = LookRotation(V, R)` the aligned attitude is
  `orbFrame * Inverse(LookRotation(nose, top))`, i.e. the existing orbital-frame branch of
  `ParsekFlight.ComputeOrbitalRotation` with a substitute constant ofr
  (`GhostAttitudeAxes.ComputeAlignedFrameRotation`, pure managed math). Each display site
  (`ParsekFlightGhostPositioner.PositionGhostFromOrbit`, which covers orbit-only playback,
  predicted tails, the predicted-tail slide's end pose and `TryPositionContinuationCoast`, and
  the frames branch of the checkpoint placement) passes a display copy of the segment
  (`GhostAttitudeAxes.ApplyAlignedSubstitute`: aligned ofr, zero angular velocity, so
  hasOfr = true and spinning = false) through `TryApplyAlignedAttitude`, and registers the
  `GhostPosEntry` with the same substitutes, so the LateUpdate re-apply
  (`ReapplyOrbitEntry` / `ReapplyCheckpointPointEntry`) decodes identically. Every entry carries
  `attitudeAligned`, set truthfully per site (a planet-turned tail and the predicted-tail slide
  register a SinglePoint entry marked with the tail's source).
- **Seam ease, one place.** The final writer `ParsekFlightPlaybackHost.ApplyGhostReapplyTransform`
  asks `ParsekFlightGhostPositioner.ResolveFinalAttitude` for the rotation to write; that reads the
  entry's body, UT and `attitudeAligned` and hands them to `GhostAttitudeSeams.ResolveLive` (an
  instance owned by the playback host, `AttitudeSeams`). The seams class names no flight
  controller type, so it stays out of the Controllers dependency knot. For a controllable ghost it keeps, per ghost
  instance, the last applied attitude (stored body-fixed, so the planet frame cannot drift it)
  and the last source; a source change whose jump is at least 0.5 deg starts a 1.5 s smoothstep
  ease (real time, `Time.unscaledTime`). No ease when the playback UT went backwards (loop
  restart, rewind), when the ghost teleported (body-relative jump beyond 1 km + 30 km/s * |dUT|),
  on a ghost's first frame, or after a ghost was not written for over 1 s. Tracks are pruned
  5 s after their last write.
- **Watch hand-off.** At LateUpdate start `ParsekFlightGhostPositioner.BeginAttitudeFrame` reads
  the watched ghost through `WatchModeController.WatchedRecordingIndex` and the engine's ghost
  state (primary copy) and passes it to `GhostAttitudeSeams.BeginLiveFrame`. A change from A notes a pending hand-off; the next watched ghost's first frame
  accepts it within the time and distance limits and same body, else logs the refusal.
- **What is not touched.** `ComputeOrbitalRotation` itself, `TryComputeOrbitalCheckpointAnchorPose`
  and `Rendering/ProductionAnchorWorldFrameResolver.cs` produce the ANCHOR poses Relative
  sections were recorded against; they keep the recorded attitude, so no child moves. Ghosts
  change no game state. KSC and Tracking Station ghosts are out of scope.
- **Render tracer.** The tracing-only expected attitude
  (`TryResolveRecordedAttitudeForTrace`) decodes the same substitute for a controllable ghost,
  so `dRotDeg` keeps measuring the data selection and what happens after the decode. The
  `rotRef` token follows the decoded branch (a spinning segment is never aligned, so it still reads `orbit-spin`), and the
  `UpdatePath` line prints `rotationMode=aligned`.

## 3. Log lines (tag `GhostAttitude`)

- `Aligned attitude axis: rec=<id> source=<engines|command|root|uncontrolled> nose=(x,y,z) engines=<n> command=<m>` (Verbose, once per ghost build).
- `Attitude seam: rec=<id> from=<Recorded|Aligned> to=<Recorded|Aligned> jumpDeg=<F1> ease=1.5s ut=<F1>` (Info for the watched ghost, Verbose otherwise).
- `Attitude seam: watch handoff from=<idA> to=<idB> jumpDeg=<F1> ease=1.5s ut=<F1>` (Info); refusals `Attitude seam: watch handoff refused ... reason=<source-gone|time|body|distance>` (Verbose).
- `Attitude ease done: rec=<id> maxStepDeg=<F2> frames=<n>` (Info watched, Verbose otherwise).
- `Attitude seam skipped: rec=<id> reason=<ut-backwards|teleport> ...` (Verbose, rate-limited).
- `Orbit segment <key>: aligned attitude (controllable ghost, nose along velocity)` (Playback, first activation).

## 4. Residue

- A capsule on a synthetic tail through the atmosphere is shown nose-first (along its velocity),
  not heat-shield-first as it flew; its recorded physics frames keep the real attitude.
- A spinning segment keeps its recorded spin, so a slowly spinning controllable vessel does not
  line up with its path on that segment (lane `MC-5-persistent-rotation` keeps pinning the
  spin-forward replay).
- Uncontrolled ghosts are unchanged, including their snap at a seam.
- The watch hand-off reads the watched recording's primary ghost; an overlap-cycle watch gets
  Verbose seam lines and no hand-off seed.
