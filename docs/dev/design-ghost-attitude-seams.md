# Ghost attitude seams

Status: BUILT 2026-12-01 (todo GHOST-ATTITUDE-SEAMS, branch `ghost-attitude-seams`); lane
`GA-1-watch-attitude-seams` live-proven. Section 5 (follow the recording) is the 1.0.5 change
(todo GHOST-ATTITUDE-FOLLOW-RECORDING). Flight scene only.

## 1. Player rule

A watched ghost must not visibly snap its orientation when its replay hands over from one kind
of data to another: from a recorded (physics-frame) stretch to an on-rails or synthetic stretch
(an orbit segment, an orbital checkpoint, a predicted tail, a continuation coast), between two
on-rails stretches, or from one recording's ghost to the next recording's ghost.

1. **Aligned attitude.** A controllable ghost (its snapshot has at least one part whose prefab
   has `ModuleCommand`) on any orbit-driven placement is shown lined up with its path: its nose
   axis exactly along the orbital velocity, its top (vessel-local -Z; KSP's `transform.forward`
   is the belly) rolled toward radial-out (since 1.0.5 the leading end and the roll come from
   the recording, 5.1). Orbit segments, orbital checkpoints (with or without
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

5. **About its centre of mass.** (2026-12-31, todo HULL-ASIDE-IN-MID-COAST.) However a ghost is turned, by these
   rules or by an ease, its centre of mass stays on the path the ship flew; the root part moves instead. A long
   station with its root part at one end used to swing beside its path. Known where the coast has recorded points
   beside it (`OrbitPointJoin.TryMassCentre`), and kept for the ease after the coast (`GhostAttitudeSeams.MassCentreOf`).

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
  asks `ParsekFlightGhostPositioner.ResolveFinalAttitude` for the rotation to write, and for what to move the root by
  so that the ship turns about its centre of mass (`GhostMassCentre.Shift`); that reads the
  entry's body, UT and `attitudeAligned` and hands them to `GhostAttitudeSeams.ResolveLive` (one
  instance per playback engine, `ParsekFlightPlaybackLane.AttitudeSeams`). The seams class names no flight
  controller type, so it stays out of the Controllers dependency knot. For a controllable ghost it keeps, per ghost
  instance, the last applied attitude (stored body-fixed, so the planet frame cannot drift it)
  and the last source; a source change whose jump is at least 0.5 deg starts a 1.5 s smoothstep
  ease (real time, `Time.unscaledTime`). No ease when the playback UT went backwards (loop
  restart, rewind), when the ghost teleported (body-relative jump beyond 1 km + 30 km/s * |dUT|),
  on a ghost's first frame, or after a ghost was not written for over 1 s. Tracks are pruned
  5 s after their last write.
- **Watch hand-off.** At LateUpdate start `ParsekFlightGhostPositioner.BeginAttitudeFrame` reads
  the watched ghost through its lane's `Watch.WatchedGhostObject` (for the own lane
  `WatchModeController.WatchedRecordingIndex` and the engine's ghost state, primary copy) and passes it to `GhostAttitudeSeams.BeginLiveFrame`. A change from A notes a pending hand-off; the next watched ghost's first frame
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
- `Attitude seam skipped: rec=<id> reason=<ut-backwards|teleport> from=<cls> to=<cls> ut=<F1> jumpDeg=<F1> posJumpM=<F0|n/a>` (rate-limited per recording; Info for the watched ghost's Aligned -> Recorded change, Verbose otherwise): `jumpDeg` is the attitude change shown at once instead of eased, `posJumpM` the body-relative position jump that ruled the frame a teleport (`n/a` across two bodies).
- `Orbit segment <key>: aligned attitude (controllable ghost, nose along velocity)` (Playback, first activation).

## 4. Residue

- Closed in 1.0.5 (5.1 rule 2b): a capsule recorded heat-shield-first now coasts and re-enters
  that way. One whose recording does not say which end leads still flies nose-first (rule 2d).
- A spinning segment keeps its recorded spin, so a slowly spinning controllable vessel does not
  line up with its path on that segment (lane `MC-5-persistent-rotation` keeps pinning the
  spin-forward replay).
- Uncontrolled ghosts are unchanged, including their snap at a seam.
- The watch hand-off reads the watched recording's primary ghost; an overlap-cycle watch gets
  Verbose seam lines and no hand-off seed.

## 5. Following the recording (1.0.5, todo GHOST-ATTITUDE-FOLLOW-RECORDING)

Owner ask 2026-12-04: a ghost set up for a braking burn coasted engines-behind and turned
round at warp-out, into the burn ("it has to turn while engine is running"); orientations
must make sense in players' videos, and the smooth turns stay. Owner picked "follow the
recording" (thread card 2026-12-04). Five turn-arounds over 140 deg on V's 1.0.4 Steam play
test (`logs/2026-12-05_0134_steam-playtest-1204/KSP.log` on the PC): ignitions from 1 s before
to 37 s after the Aligned -> Recorded seam, and one watched ease that stepped 138 deg in a
single frame.

### 5.1 Player rule

1. **Coast run.** A run is a maximal stretch of one recording's aligned placements (orbit
   segments, orbital checkpoints, predicted tails, continuation coasts) with no Absolute
   physics frame inside it. Its END is the UT of the first Absolute frame after it (none for a
   run that reaches the recording's end).
2. **Leading end from the recording.** The ghost still lies along its path. Which end leads
   (`lead = +1`: nose along the velocity, engines behind; `-1`: nose against it, engines ahead)
   is read in this order, each accepted only when `|cos| >= 0.3` (about 72 deg off the line;
   nearer the perpendicular the recording does not say which end leads):
   a. **next-recorded**: the recorded attitude the ship comes out of the run with: the first
      frame F0 of the Absolute section that ends the run, `cos = dot(F0.rotation * noseLocal,
      unit(v))` with `v = (P(F1) - P(F0)) / (F1.ut - F0.ut) + omega x P(mid)`, where P is the
      body-local Cartesian position of a frame (`CelestialBody.GetRelSurfaceNVector`
      convention, the frame `srfRelRotation` lives in, verified by decompile), F1 the next
      frame at least 0.05 s later, `mid` the midpoint of P(F0) and P(F1), and
      `omega x P = (2 pi / rotationPeriod) * (-P.z, 0, P.x)`, the inertial motion of a point
      fixed to the surface (east; decompiled stock: `CelestialBody.angularVelocity =
      Vector3d.down * 2 pi / rotationPeriod`, `getRFrmVel(p) = Cross(angularVelocity, p)`,
      `Vessel.srf_velocity = orbit.GetVel() - getRFrmVelOrbit(orbit)`, `Vessel.east =
      getRFrmVel(CoM).normalized`). The recorded frames are body-fixed, so the chord alone is
      motion relative to the turning surface, while the aligned attitude decodes against the
      inertial velocity: above synchronous orbit (Kerbin about 2,863 km) and on every Sun orbit
      the surface-relative motion of a prograde orbit points backwards, so the frame's spin is
      added back. A body with no usable rotation period (lookup miss, zero, negative) gives no
      2a; a body that does not rotate counts as zero spin. F1 comes from F0's own section, or,
      when that section holds no frame far enough on (older recordings close a post-warp
      section after two frames 0.02 s apart), from the next Absolute section on the same body
      when it is at most 5 s after F0 and no orbit segment or Relative stretch lies between
      (a chord across a coast is not the motion at F0). Skipped when F0 is on another body than
      the run's last placement.
   b. **warp-in**: the run's FIRST placement's recorded orbital-frame rotation,
      `cos = (ofr * noseLocal).z` (the orbital frame's +z is the velocity). The recorder stamps
      the ofr when the vessel goes on rails, so it is right at the run's start; it is not the
      attitude at the run's end (stock holds a packed vessel's attitude fixed in the world
      frame, decompiled `OrbitDriver` / `Vessel`: nothing rewrites a packed orbiting vessel's
      rotation, while the orbital frame turns with the orbit). Predicted tails and
      continuation coasts, which have no following frame, land here: a capsule recorded
      heat-shield-first now coasts and re-enters heat-shield-first (closes residue 4.1).
   c. **last-recorded** (2026-12-30, todo ROUTE-WATCH-PASS-AND-DOCK-CAMERA): the recorded attitude the ship went into the
      run with: the last frame before it, read as 2a reads F0 with the chord from the frame before, of an Absolute section
      or of a Relative one's body-fixed frames, on the run's own body and ending where the run starts. Asked only when the
      run's first segment has no orbital-frame rotation at all: a tail that Parsek itself worked out after the last
      recorded frame. One that has it and does not say which end leads stays with the default.
   d. **default**: `+1`, today's engines-behind.
   One lead per run, so placements inside a run never disagree.
   **The roll comes from the same source.** The aligned attitude keeps the recorded roll
   about the velocity line, per run: the vessel-local top reference
   (`GhostAttitudeAxes.ResolveTopReference(nose)`, the same for both ends) is expressed in the
   orbital frame (`LookRotation(V, R)`: +z velocity, +y radial-out, +x `Cross(radial,
   velocity)`), and its angle from +y toward +x is `rollDeg`
   (`GhostAttitudeAxes.RollDegrees`; a top within about 3 deg of the line gives 0).
   a. next-recorded: the frame is built at F0 in body-local axes from the same inertial `v`
      the cosine used and the radial `P(F0)`, and the top is `F0.rotation * top`. World is
      `bodyTransform.rotation` times body-local for both, so the angle is the one the decode
      reproduces.
   b. warp-in: the top is `ofr * top` of the run's first placement (already orbital-frame).
   c. last-recorded: as next-recorded, at that last frame.
   d. default: `rollDeg = 0`, today's top-to-radial-out, bit for bit.
   The aligned ofr is `RollAboutVelocity(rollDeg) * Inverse(LookRotation(lead * nose, top))`
   (`GhostAttitudeAxes.ComposeRolledAlignedFrameRotation`, with `RollAboutVelocity(r) =
   LookRotation(+z, (sin r, cos r, 0))`): the nose on the line at the leading end, the top at
   the recorded roll. For both leads the same `rollDeg` is right, because the reversed
   rotation also sends the top to +y before the roll. A recorded attitude on the line is then
   reproduced exactly, so the pre-turn (rule 3) covers only how far the recorded nose is off
   the line (plus the planet-spin drift of the body-fixed hold over its window), not a roll:
   the first GA-2 flight's pre-turn read 114.4 deg, and on V's 1.0.4 play test recording the
   two capture-run ends read 87 and 92 deg with roll 0 and 31 and 12 deg (the nose's own
   distance from the line) with the recorded roll. The roll is one per run, so it holds
   across an SOI change inside the run; a run end on another body or in a Relative stretch
   falls back with the lead (warp-in or last-recorded roll, else 0).
3. **Turn before the burn, not in it.** When rule 2a found the run's end frame, the last part
   of the run turns from the aligned attitude to that frame's recorded attitude, held fixed to
   the body (`body.bodyTransform.rotation * F0.rotation`, what the Recorded placement shows at
   the seam, so the seam jump is about 0). The turn starts once the game time left to the run
   end is at most `max(3 s, 1.5 s x current warp rate)`, capped at the smaller of 60 game s
   and a quarter of the run's length, never under 3 s (a shorter run turns over all of it):
   the held attitude is fixed to the body while the orbit carries the ghost on, and 60 s is
   about 12 deg of a low Kerbin orbit, still a turn before the burn, where 1.5 s x rate is
   75 s at 50x and 150,000 s at 100,000x. The cap acts from 40x on; there the turn is not done
   at the seam and the seam ease finishes it. (A watched ghost is drawn at any warp, up to three
   near ones up to 100x, every other moving ghost up to 50x.) It runs 1.5 s of real time
   (smoothstep), never goes backwards (a warp drop during it does not swing it back), and once
   done holds the target until the seam. A turn not finished at the seam hands over to the existing post-seam
   ease from what is on screen. No turn when the jump is under 0.5 deg, when the run end is in
   a Relative or parent-anchored body-fixed stretch, or when the playback UT went backwards.
4. **Every aligned change eases.** Today only a Recorded <-> Aligned change eases. An aligned
   placement whose run, lead, roll or orbit segment differs from the previous frame's (an SOI
   change inside a coast, where the body-relative velocity turns; a growing recording whose
   rebuilt plan reads a new roll source) now eases the same way instead of snapping.
5. **No one-frame turns.** The ease's clock advances by the frame's real time capped at 0.1 s,
   so a long frame (warp change, scene hitch, a busy ghost spawn) cannot finish a 180 deg ease
   in one step. Applies to the seam ease, the hand-off ease and the pre-turn. A ghost written
   on the previous rendered frame is never treated as stale, however long that frame took, so
   a hitch longer than the stale threshold is capped like any other long frame instead of
   restarting the ghost on the new attitude in one step.

Unchanged: physics stretches, uncontrolled ghosts, spinning segments, the anchor poses
Relative sections were recorded against, KSC and Tracking Station ghosts.

### 5.2 Mechanism

- `GhostAttitudeAxisTag` already carries `noseLocal`; the per-ghost cache in
  `GhostAttitudeSeams` adds it and the reversed aligned rotation
  (`ComputeAlignedFrameRotation(-nose)`; the top reference is the same for both ends).
- Pure `GhostCoastAttitudePlan` (no Unity call; xUnit) answers, for one trajectory, a
  placement UT and the placement's segment: the run (start UT, end UT), the lead and its
  source (`next-recorded | warp-in | last-recorded | default`, with `cos`), and the pre-turn target (F0's
  rotation, body name, F0's UT) or none. Cached per recording id and trajectory type (a
  re-aimed trajectory shares its recording's id, and one ghost reads both), rebuilt when an
  O(1) change key moves (a live recording grows): the point / section / segment counts, the
  last point's UT, the last section's end UT and frame count, the last segment's end UT. Not
  `EndUT`, whose `Recording` getter walks the sections and segments on every aligned
  placement of every ghost every frame.
- The aligned display sites (`PositionGhostFromOrbit`, the checkpoint section branch) receive the
  trajectory (threaded where they get none today), pick the signed aligned ofr rolled by the
  run's recorded roll (`GhostCoastRun.RollDeg`, read by the plan with the lead), and register
  the run key, lead, run end UT and pre-turn target on the `GhostPosEntry`, so the LateUpdate
  re-apply decodes identically. `ResolveFinalAttitude` passes them, the remaining game time and
  the warp rate in `GhostAttitudeFrame`; `GhostAttitudeSeams.Resolve` owns the pre-turn state
  per ghost (the one place, as for the seam ease).
- The plan reads only Absolute, non-predicted sections recorded as `frames` as run ends with a
  usable F0; a Relative, predicted or flat-points stretch ends a run but gives it no lead from
  rule 2a and no pre-turn. A run with no segment of its own (a continuation coast, a flat
  points recording) takes the placement's segment for rule 2b.
- In `GhostAttitudeSeams.Resolve` the pre-turn is applied to the placement's target first and
  any running ease blends from what was on screen to that result, so a segment or lead change
  during a pre-turn eases instead of jumping, and one while the pre-turn holds measures no jump
  (the held attitude does not depend on the segment). A change of run resets the pre-turn.

### 5.3 Log lines (tag `GhostAttitude`)

- `Coast attitude: rec=<id> run=[<startUT>,<endUT|open>] lead=<engines-behind|engines-ahead> source=<next-recorded|warp-in|last-recorded|default|as-recorded> cos=<F2> rollDeg=<F1>` (Verbose, once per run per ghost; Info when watched; again when the run's lead, source or roll changes).
- `Attitude pre-turn: rec=<id> runEnd=<F1> remainingGame=<F1> rate=<F0> jumpDeg=<F1> ut=<F1>` (Info watched, Verbose otherwise) and `Attitude pre-turn done: rec=<id> maxStepDeg=<F2> frames=<n> leftGame=<F1>`.
- `Attitude pre-turn skipped: rec=<id> runEnd=<F1> jumpDeg=<F2> reason=already-there` (Verbose) when the run's end attitude is already on screen.
- `Coast attitude plan <built|rebuilt>: rec=<id> runs=<n> sections=<n> segments=<n> endUT=<F1>` (Verbose, rate-limited) and `Coast attitude plans pruned: removed=<n> kept=<n>` (Verbose).
- `Attitude seam: rec=<id> from=Aligned to=Aligned reason=<run|lead|roll|segment> jumpDeg=...` for rule 4.
- The existing `Attitude seam: ... from=Aligned to=Recorded jumpDeg=` is the lane's gate: near 0 after a pre-turn. A warp-out whose position jump passes the teleport bound is not eased; its `Attitude seam skipped: ... reason=teleport from=Aligned to=Recorded ... jumpDeg=` (section 3) carries the same reading, Info when watched. GA-2 forbids an Aligned -> Recorded jump of 20 deg or more and, since the loop turn-back of 2026-12-09 (5.4), any teleport skip at its warp-out.

### 5.4 Residue

- A coast followed directly by another recording (a chain row cut at the burn) reads its lead
  from its own warp-in attitude only; the watch hand-off ease covers the rest.
- A run whose end frame is off the velocity line by more than about 72 deg (a normal or radial
  burn) coasts engines-behind and turns before the burn (rule 3).
- A loop cycle placed the conic-decoded aligned attitude at the loop UT (inertial) while the
  Recorded frames and the pre-turn target were held to the body's current rotation, so the two
  disagreed by the body's extra rotation over the replay offset: GA-2's first flight read a
  114.4 deg pre-turn and a ~170 km warp-out teleport on cycle 1 (Minmus, 241.2 deg over
  1,077,471 s). Fixed 2026-12-09 under the owner ruling "Burn stays with its orbit" (todo
  LOOP-BODY-FIXED-PHASE-MISMATCH, design-mission-periodicity.md rules 1 and 2): in a looped
  replay the Absolute body-fixed frames, the pre-turn target (`ResolvePreTurnTargetBodyFixed`)
  and the surface attitude seam on a body the replayed set never lands on and never flies
  through the air of are turned back by the body's rotation over the replay offset, so they
  sit in the conic's frame and the warp-out seam is an ease again. A landing or atmosphere body
  keeps the phasing knob, so a loop that lands on the body still shows its residue there (the
  ground is the recorded one and the conic is not). GA-2 flies cycle 1 again.
- The turned surface attitude takes the same turn as the turned longitude
  (`TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation`: `AngleAxis(+angle, up) * srfRel`
  for a position at `lon - angle`). GA-2's re-flight of 2026-12-09 (`2026-12-09_0833`) placed the
  position right but read a 127.0 deg pre-turn: the attitude took the opposite turn, two body
  turns (482.4 deg, 122.4 deg as an angle) away from the conic, plus the 4.5 deg residue. The
  same sign served the M4b phasing knob's shifted frames.

### 5.5 Looped trips aimed at another planet (1.0.6, todo FLYBY-SEAM-CENSUS-MISSES-JUMPS)

A re-aimed launch with a turned arrival draws the launch side and the turned arrival from the recorded samples
and everything between them on orbits. The samples between them (a course correction, the burn round the Sun)
are not drawn, but they still say which way round the ship flew.

- **The plan is read from the recording.** For such a launch (`ReaimedTrajectory.AttitudeWindowOf`) the runs, leads
  and rolls come from the recording's own sections and orbits, so each coast leads as recorded. Before, the plan saw no
  samples after the launch planet's edge and every later coast read its own warp-in: the coast before the capture burn
  of `mun-duna-recorded` flew engines-behind into a braking burn.
- **An undrawn stretch is held as recorded** (`source=as-recorded`). Inside it the attitude is the recorded one against
  the recorded path, sample by sample, put on the drawn path. It starts up to 60 s before the first sample, at most a
  quarter of the coast before it, so the 1.5 s ease is over before an engine lights. Sections written one after the
  other are one stretch. The coast before it has no pre-turn: there is no drawn frame to turn into.
- **The burn a launch is aimed from** (`KeptFirstLeg`) changes direction a little per launch. The recorded attitude is
  turned by the rotation that takes the recorded push to this launch's (`KeptFirstLeg.ThrustTurn`, on the
  `kept first leg:` line as `thrustTurn=`). The nose must stand on the push, not on the path: on `kerbin-return-recorded`
  the recorded nose is 0.00 degrees off the recorded push, and the drawn nose stays within 5 degrees of the drawn push
  through the 260 s of engine, turning under 2 degrees each half second. The turn is 5.2 to 19.6 degrees in windows
  0 to 10.
- The aimed orbits carry the recorded orbital-frame rotation, so an uncontrolled ghost keeps its attitude too.
- Checked and already right: the launch side of every turned launch, the ground of Minmus included (its samples are
  drawn, turned with the tilted axis), the capture burn and the approach of a turned arrival (drawn samples), and the
  ship's later recordings.
- A flight aimed from its burn is held this way whether its arrival turned or not (`duna3-landing-stock`: the nose
  within 0.05 degrees of the drawn push).
- Left as it was: any other launch whose arrival does not turn reads its Sun coasts from their warp-in, as in 1.0.5; the solved
  arc of a trip without a kept first leg stores no attitude for an uncontrolled ghost.
