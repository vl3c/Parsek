using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Implements the relative-state time jump: a discrete UT skip that preserves
    /// the spatial configuration of all vessels in the physics bubble.
    /// Nothing moves. Orbital epochs are adjusted so Keplerian propagation at the
    /// new UT produces the same position. In a rotating reference frame "same" is the
    /// frame the whole bubble lives in (<see cref="DecideBubbleKeepsOrbits"/>): a bubble of
    /// vessels on orbits clear of their body keeps its orbits and the body turns under it; a
    /// bubble holding anything tied to the ground keeps its place over the ground.
    /// </summary>
    internal static partial class TimeJumpManager
    {
        private const string Tag = "TimeJump";
        // Keep the transient under a fraction of a second, but long enough to cover the
        // SetUniversalTime callback burst and a few trailing scene/render frames.
        private const int TimeJumpLaunchAutoRecordSuppressFrames = 8;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;
        private static bool isTimeJumpLaunchAutoRecordInProgress;
        // Frame-bounded rather than UT-bounded so rewinds/quickloads cannot revive stale suppression.
        private static int timeJumpLaunchAutoRecordSuppressUntilFrame = -1;
        internal static Action<string, double> RecalculateAfterTimeJumpOverrideForTesting;

        /// <summary>
        /// Unity frame on which a jump last set the game clock (int.MinValue before any jump).
        /// SetUniversalTime only moves the clock: body rotation and Planetarium.Zup catch up on
        /// the next Planetarium.FixedUpdate, so that frame mixes pre- and post-jump frames.
        /// Read by the map render probe to skip its icon-off-orbit check there.
        /// </summary>
        internal static int LastClockSetFrame { get; private set; } = int.MinValue;

        /// <summary>
        /// The game clock just before the last jump set it (NaN before any jump). Until the next
        /// fixed update every on-rails position (ghost map icons included) still belongs to this
        /// clock, so the map render probe measures a step across the jump against this span.
        /// </summary>
        internal static double LastClockSetPreJumpUT { get; private set; } = double.NaN;

        /// <summary>
        /// The game clock as the last jump left it, read back right after the set (NaN before any
        /// jump). A sample that still reads this clock was taken before any fixed update ran after
        /// the jump.
        /// </summary>
        internal static double LastClockSetUT { get; private set; } = double.NaN;

        internal static bool IsTimeJumpLaunchAutoRecordInProgress
            => isTimeJumpLaunchAutoRecordInProgress;

        internal static int TimeJumpLaunchAutoRecordSuppressUntilFrame
            => timeJumpLaunchAutoRecordSuppressUntilFrame;

        internal static bool IsTimeJumpLaunchAutoRecordSuppressed(
            bool timeJumpLaunchAutoRecordInProgress,
            int currentFrame,
            int suppressUntilFrame)
        {
            return timeJumpLaunchAutoRecordInProgress
                || (suppressUntilFrame >= 0 && currentFrame <= suppressUntilFrame);
        }

        private static void ArmTimeJumpLaunchAutoRecordSuppression(string jumpKind, double preJumpUT)
        {
            // Both jump paths call this right after SetUniversalTime.
            LastClockSetFrame = Time.frameCount;
            LastClockSetPreJumpUT = preJumpUT;
            LastClockSetUT = Planetarium.GetUniversalTime();
            timeJumpLaunchAutoRecordSuppressUntilFrame =
                Time.frameCount + TimeJumpLaunchAutoRecordSuppressFrames;

            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Time-jump launch auto-record suppression armed: jump={0} currentFrame={1} untilFrame={2} durationFrames={3} clock={4:R}->{5:R}",
                    jumpKind,
                    Time.frameCount,
                    timeJumpLaunchAutoRecordSuppressUntilFrame,
                    TimeJumpLaunchAutoRecordSuppressFrames,
                    LastClockSetPreJumpUT,
                    LastClockSetUT));
        }

        /// <summary>
        /// Forgets the last jump's frame and clocks (back to "no jump yet"). The map render tracer and
        /// the post-switch watch read them, and both start anew on a scene switch, so the scenario's
        /// scene-switch handler calls this on the same event: a jump from an earlier scene must
        /// not shape a check in the next one.
        /// </summary>
        internal static void ForgetLastClockSet(string reason)
        {
            if (LastClockSetFrame == int.MinValue)
                return;
            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "Time-jump clock-set record cleared: reason={0} frame={1} clock={2:R}->{3:R}",
                    reason ?? "(none)", LastClockSetFrame, LastClockSetPreJumpUT, LastClockSetUT));
            LastClockSetFrame = int.MinValue;
            LastClockSetPreJumpUT = double.NaN;
            LastClockSetUT = double.NaN;
        }

        internal static void SetLastClockSetForTesting(int frame, double preJumpUT, double postJumpUT)
        {
            LastClockSetFrame = frame;
            LastClockSetPreJumpUT = preJumpUT;
            LastClockSetUT = postJumpUT;
        }

        internal static void ResetRecalculateAfterTimeJumpOverrideForTesting()
        {
            RecalculateAfterTimeJumpOverrideForTesting = null;
        }

        /// <summary>
        /// Observes the playhead one final time at the PRE-jump UT for every effective
        /// committed recording, so any recording whose activation window still lies
        /// ahead of the playhead is latched into replay scope (BUG-B
        /// <see cref="PlaybackScopeTracker"/>) before the clock moves. The scope latch
        /// is otherwise per-frame: a discrete UT jump can cross a recording's
        /// activation start before any per-frame NotePlayhead sweep ever observed the
        /// pre-jump playhead (e.g. a recording committed and warped past within the
        /// same frame, as the Real Spawn Control warp-to-end canary does), which
        /// misclassified the recording as historical and silently suppressed its
        /// end-of-recording real spawn. Returns the number of newly latched recordings.
        /// </summary>
        // Callers feed this ERS (the mandated routing), a strict subset of the raw
        // CommittedRecordings list the per-frame flight/KSC sweeps note. That
        // asymmetry is deliberate: ERS-excluded recordings (NotCommitted, superseded,
        // rewind-retired) are timeline-inactive behind their own gates while excluded,
        // and any practical path to a jump has already had raw per-frame sweeps latch
        // everything ahead-window. Do not widen this to a raw read (CI ERS grep gate)
        // or narrow the per-frame sweeps to ERS to match.
        internal static int NotePlayheadSweepBeforeJump(
            IReadOnlyList<Recording> recordings, double preJumpUT)
        {
            int examined = 0;
            int newlyLatched = 0;
            int nullRecs = 0;
            int missingIds = 0;
            int count = recordings != null ? recordings.Count : 0;
            for (int i = 0; i < count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null)
                {
                    nullRecs++;
                    continue;
                }
                if (string.IsNullOrEmpty(rec.RecordingId))
                {
                    missingIds++;
                    continue;
                }

                examined++;
                bool wasInScope = PlaybackScopeTracker.IsInReplayScope(rec.RecordingId);
                double activationStartUT = GhostPlaybackEngine.ResolveGhostActivationStartUT(rec);
                PlaybackScopeTracker.NotePlayhead(rec.RecordingId, preJumpUT, activationStartUT);
                if (!wasInScope && PlaybackScopeTracker.IsInReplayScope(rec.RecordingId))
                    newlyLatched++;
            }

            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "NotePlayheadSweepBeforeJump: preJumpUT={0:F1} examined={1} newlyLatched={2} nullRecs={3} missingIds={4}",
                    preJumpUT, examined, newlyLatched, nullRecs, missingIds));
            return newlyLatched;
        }

        internal static void RecalculateLedgerAfterTimeJump(string jumpKind, double postJumpUT)
        {
            string label = string.IsNullOrEmpty(jumpKind) ? "unknown" : jumpKind;
            try
            {
                ParsekLog.Info(Tag,
                    string.Format(ic,
                        "Time jump ledger recalculation started: jump={0} cutoffUT={1:R}",
                        label,
                        postJumpUT));

                if (RecalculateAfterTimeJumpOverrideForTesting != null)
                    RecalculateAfterTimeJumpOverrideForTesting(label, postJumpUT);
                else
                    LedgerOrchestrator.RecalculateAndPatchForTimeJump(postJumpUT);

                ParsekLog.Info(Tag,
                    string.Format(ic,
                        "Time jump ledger recalculation complete: jump={0} cutoffUT={1:R}",
                        label,
                        postJumpUT));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "Time jump ledger recalculation failed: jump={0} cutoffUT={1:R} error={2}: {3}",
                        label,
                        postJumpUT,
                        ex.GetType().Name,
                        ex.Message));
            }
        }

        /// <summary>
        /// Pure: compute the epoch-shifted mean anomaly for an orbit.
        /// The orbit shape stays the same; only the phase reference changes
        /// so Keplerian propagation at the new UT produces the same position.
        /// newMeanAnomaly = oldMeanAnomaly + n * (newEpoch - oldEpoch)
        /// where n = sqrt(GM / a^3)
        /// Result is normalized to [0, 2*pi].
        /// </summary>
        // Used for diagnostic logging of epoch shift magnitude
        internal static double ComputeEpochShiftedMeanAnomaly(
            double oldMeanAnomalyAtEpoch, double oldEpoch,
            double sma, double gravParam,
            double newEpoch)
        {
            double sma3 = sma * sma * sma;
            double meanMotion = Math.Sqrt(gravParam / sma3);
            double jumpDelta = newEpoch - oldEpoch;
            double newM = oldMeanAnomalyAtEpoch + meanMotion * jumpDelta;

            // Normalize to [0, 2*pi]
            const double twoPi = 2.0 * Math.PI;
            newM %= twoPi;
            if (newM < 0) newM += twoPi;

            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "ComputeEpochShiftedMeanAnomaly: oldM={0:F6} oldEpoch={1:F1} " +
                    "sma={2:F0} newEpoch={3:F1} delta={4:F1} n={5:F8} newM={6:F6}",
                    oldMeanAnomalyAtEpoch, oldEpoch, sma, newEpoch, jumpDelta,
                    meanMotion, newM));

            return newM;
        }

        /// <summary>
        /// Pure: validate that a time jump is valid (targetUT strictly greater than currentUT).
        /// </summary>
        internal static bool IsValidJump(double currentUT, double targetUT)
        {
            bool valid = targetUT > currentUT;

            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "IsValidJump: current={0:F1} target={1:F1} valid={2}",
                    currentUT, targetUT, valid));

            return valid;
        }

        /// <summary>
        /// Pure: shifts a jump target back so the player lands
        /// <see cref="RecordingStore.RewindToLaunchLeadTimeSeconds"/> before the event,
        /// matching the pre-launch lead Rewind restores. Fast-forward and warp-to-departure
        /// use this; warp-to-spawn must stay precise and does NOT call it. Falls back to the
        /// exact event UT when the lead window would land at or before now (already inside the
        /// lead window) so the jump stays a forward jump.
        /// </summary>
        internal static double ApplyJumpLead(double eventUT, double currentUT)
        {
            double lead = RecordingStore.RewindToLaunchLeadTimeSeconds;
            double target = ResolveJumpLeadTarget(eventUT, currentUT);
            bool clamped = target == eventUT;

            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "ApplyJumpLead: event={0:F1} current={1:F1} lead={2:F0}s target={3:F1} clamped={4}",
                    eventUT, currentUT, lead, target, clamped));

            return target;
        }

        /// <summary>
        /// Quiet <see cref="ApplyJumpLead"/>: the same target with no log line, for the Real
        /// Spawn Control scan, which evaluates it every 1.5 s.
        /// </summary>
        internal static double ResolveJumpLeadTarget(double eventUT, double currentUT)
        {
            double target = eventUT - RecordingStore.RewindToLaunchLeadTimeSeconds;
            return target <= currentUT ? eventUT : target;
        }

        /// <summary>
        /// KSP runtime: execute the full time jump sequence.
        /// 1. Set Planetarium UT
        /// 2. Epoch-shift all vessel orbits (keep position/velocity, update epoch)
        /// 3. Note the jumped span for converters (<see cref="ConverterJumpPolicy"/>)
        /// 4. Trigger game actions recalculation at the post-jump UT
        /// The jump spawns nothing itself: every end-of-recording vessel the jump crosses
        /// spawns from the playback loop on the following frames, through the same
        /// <see cref="GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(Recording, bool, RecordingTree, bool)"/>
        /// gate as any other completion.
        /// </summary>
        internal static void ExecuteJump(
            double targetUT, FlightRecorder recorder = null, BackgroundRecorder background = null)
        {
            // Stop time warp before jumping — SetUniversalTime during warp can cause desync
            if (TimeWarp.CurrentRateIndex > 0)
            {
                TimeWarp.SetRate(0, true);
                ParsekLog.Info(Tag, "ExecuteJump: stopped time warp before jump");
            }

            double t0 = Planetarium.GetUniversalTime();
            double jumpDelta = targetUT - t0;

            if (!IsValidJump(t0, targetUT))
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "ExecuteJump: invalid jump t0={0:F1} target={1:F1} — aborted",
                        t0, targetUT));
                return;
            }

            int objectCount = FlightGlobals.VesselsLoaded != null
                ? FlightGlobals.VesselsLoaded.Count
                : 0;

            CelestialBody rotatingBody = ReadRotatingFrameBody();
            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Time jump initiated: T0={0:F1} target={1:F1} delta={2:F1}s objects={3} {4}",
                    t0, targetUT, jumpDelta, objectCount,
                    FormatRotatingFrameFields(rotatingBody, jumpDelta)));

            isTimeJumpLaunchAutoRecordInProgress = true;
            try
            {
                // Step 0: Latch any recording whose window still lies ahead of the
                // pre-jump playhead into replay scope BEFORE the clock moves. The jump
                // may cross its activation start before any per-frame NotePlayhead
                // sweep observed T0 (commit + warp within one frame).
                NotePlayheadSweepBeforeJump(EffectiveState.ComputeERS(), t0);

                // Step 1: Capture state vectors for all loaded vessels BEFORE changing UT.
                // If UT is set first, KSP's orbit propagation runs at the new UT with old epochs,
                // moving vessels before we can freeze them. In a rotating frame a bubble whose
                // every vessel is on an orbit clear of its body is packed first
                // (DecideBubbleKeepsOrbits): a world state in physics is fixed to the turning
                // ground, so physics would rebuild each orbit turned by the body's rotation over
                // the jump. A bubble holding anything tied to the ground keeps its place there.
                var capturedStates = CaptureOrbitalStates(rotatingBody, out EpochShiftFrameOutcome frame);
                bool unpackHeld = ShouldHoldUnpackAfterEpochShift(frame.BubbleKeepsOrbits, frame.PackedCaptured);
                if (unpackHeld)
                {
                    OrbitPhysicsManager.HoldVesselUnpack(EpochShiftRotatingFrameUnpackHoldFixedUpdates);
                    ParsekLog.Info(Tag,
                        string.Format(ic,
                            "Epoch shift: bubble kept on its orbits in the rotating frame of {0}: {1} vessel(s) packed for it, {2} on rails in all; unpack held {3} fixed updates",
                            rotatingBody.bodyName, frame.PackedForFrame, frame.PackedCaptured,
                            EpochShiftRotatingFrameUnpackHoldFixedUpdates));
                }

                // Step 1b: ships outside the bubble keep flying their own orbits across the skipped
                // time; one that changes sphere on the way is carried through the change.
                CarryUnloadedShipsAcrossJump("epoch-shift", t0, targetUT);

                // Step 2: Set game clock to target UT
                Planetarium.SetUniversalTime(targetUT);
                ArmTimeJumpLaunchAutoRecordSuppression("epoch-shift", t0);
                // Supply routes owe every run of the skipped time (owner ruling R7):
                // the next route ticks drain it under the raised catch-up budget.
                Parsek.Logistics.RouteOrchestrator.NoteTimeJump("epoch-shift", t0, targetUT);

                ParsekLog.Verbose(Tag,
                    string.Format(ic, "UT set to {0:F1}", targetUT));

                // Step 2b: the same converter policy as the forward jump: drills, refineries and
                // labs of the ships that are here work through the jump, and an end vessel spawned
                // after it keeps the clocks of its recording's end
                // (ConverterJumpPolicy.ApplyToSpawnSnapshot).
                ConverterJumpPolicy.Apply(t0, targetUT, "epoch-shift");

                // Step 3: Epoch-shift all captured vessel orbits.
                // Recompute orbital elements at the new epoch from the pre-jump state vectors.
                ApplyEpochShifts(capturedStates, targetUT);

                // Step 3b: under the hold, stock places the packed vessels from their shifted
                // orbits; the recorders' open orbit segments still carry the pre-shift orbits.
                RecaptureRecordersAfterEpochShift(capturedStates, unpackHeld, recorder, background, targetUT);

                // Step 4: Game actions recalculation. After UT has changed, replay the
                // committed ledger through the target UT and patch KSP state so
                // funds/science/reputation/contracts/facilities match the new time.
                RecalculateLedgerAfterTimeJump("epoch-shift", targetUT);

                ParsekLog.Info(Tag,
                    string.Format(ic,
                        "Time jump complete: UT={0:F1} (end-of-recording spawns follow from the playback loop)",
                        targetUT));
            }
            finally
            {
                isTimeJumpLaunchAutoRecordInProgress = false;
            }
        }

        /// <summary>
        /// Creates a TIME_JUMP SegmentEvent with pre/post state details.
        /// Called by FlightRecorder when a time jump occurs during active recording.
        /// </summary>
        internal static SegmentEvent CreateTimeJumpEvent(
            double preJumpUT, double postJumpUT,
            double lat, double lon, double alt,
            float velX, float velY, float velZ)
        {
            string details = string.Format(ic,
                "preUT={0:R};postUT={1:R};lat={2:R};lon={3:R};alt={4:R};vx={5:R};vy={6:R};vz={7:R}",
                preJumpUT, postJumpUT, lat, lon, alt, velX, velY, velZ);

            var evt = new SegmentEvent
            {
                ut = postJumpUT,
                type = SegmentEventType.TimeJump,
                details = details
            };

            ParsekLog.Info(Tag,
                string.Format(ic,
                    "TIME_JUMP event created: preUT={0:F1} postUT={1:F1} delta={2:F1}s",
                    preJumpUT, postJumpUT, postJumpUT - preJumpUT));

            return evt;
        }

        /// <summary>
        /// Notifies FlightRecorder (if actively recording) that a time jump occurred,
        /// so it can emit a TIME_JUMP SegmentEvent.
        /// </summary>
        internal static void NotifyRecorder(FlightRecorder recorder, double preJumpUT, double postJumpUT)
        {
            if (recorder == null || !recorder.IsRecording)
            {
                ParsekLog.Verbose(Tag,
                    "NotifyRecorder: no active recording, skipping TIME_JUMP event");
                return;
            }

            Vessel v = BorrowedFocus.FlownVessel();
            if (v == null)
            {
                ParsekLog.Warn(Tag,
                    "NotifyRecorder: no active vessel, skipping TIME_JUMP event");
                return;
            }

            double lat = v.latitude;
            double lon = v.longitude;
            double alt = v.altitude;
            Vector3 vel = v.GetSrfVelocity();

            var evt = CreateTimeJumpEvent(preJumpUT, postJumpUT, lat, lon, alt,
                vel.x, vel.y, vel.z);
            recorder.SegmentEvents.Add(evt);

            ParsekLog.Info(Tag,
                string.Format(ic,
                    "TIME_JUMP SegmentEvent emitted for recording vessel pid={0} name={1}",
                    v.persistentId, Recording.ResolveLocalizedName(v.vesselName)));
        }

        /// <summary>
        /// Executes a forward UT jump WITHOUT epoch-shifting orbits.
        /// Unlike ExecuteJump (which freezes relative positions for Real Spawn Control),
        /// this lets orbits propagate naturally — vessels advance along their Keplerian paths.
        /// Each vessel is judged on its own (<see cref="DecideForwardJumpPlacement"/>): an orbit
        /// that holds is placed on, in the jump frame or, while a rotating frame is active, by
        /// stock at its first fixed update; anything else keeps its place.
        /// Used for the FF button to skip ahead to a future recording's start.
        ///
        /// After advancing UT, applies <see cref="ConverterJumpPolicy"/> (the same policy as
        /// <see cref="ExecuteJump"/>): the jump is working time for the ships that are there.
        /// </summary>
        internal static void ExecuteForwardJump(double targetUT)
        {
            // Stop time warp before jumping — SetUniversalTime during warp can cause desync
            // (mirrors ExecuteJump). Matters for the KSC warp-to-time path, which may be
            // invoked while the player is at high warp.
            if (TimeWarp.CurrentRateIndex > 0)
            {
                TimeWarp.SetRate(0, true);
                ParsekLog.Info(Tag, "ExecuteForwardJump: stopped time warp before jump");
            }

            double t0 = Planetarium.GetUniversalTime();
            double jumpDelta = targetUT - t0;

            if (!IsValidJump(t0, targetUT))
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "ExecuteForwardJump: invalid jump t0={0:F1} target={1:F1} — aborted",
                        t0, targetUT));
                return;
            }

            int objectCount = FlightGlobals.VesselsLoaded != null
                ? FlightGlobals.VesselsLoaded.Count
                : 0;

            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Forward jump initiated: T0={0:F1} target={1:F1} delta={2:F1}s objects={3} {4}",
                    t0, targetUT, jumpDelta, objectCount,
                    FormatRotatingFrameFields(ReadRotatingFrameBody(), jumpDelta)));

            isTimeJumpLaunchAutoRecordInProgress = true;
            try
            {
                // Latch any recording whose window still lies ahead of the pre-jump
                // playhead into replay scope BEFORE the clock moves (mirrors
                // ExecuteJump; the discrete jump may cross an unlatched recording's
                // activation start within this same frame).
                NotePlayheadSweepBeforeJump(EffectiveState.ComputeERS(), t0);

                // Vessels on rails before the jump (rails warp): stock would unpack the ones in
                // range in this frame at their pre-jump world state unless the hold is armed.
                var alreadyPacked = CollectAlreadyPackedLoadedVessels();

                // Put in-physics vessels on rails temporarily so SetUniversalTime doesn't
                // cause physics interactions during the jump.
                var onRailsVessels = PutLoadedVesselsOnRails();

                // Stock only sees the end of the skipped time: an unloaded ship that changes
                // sphere on the way is carried through the change first.
                CarryUnloadedShipsAcrossJump("forward", t0, targetUT);

                // Advance UT — orbits propagate naturally (no epoch shift)
                Planetarium.SetUniversalTime(targetUT);
                ArmTimeJumpLaunchAutoRecordSuppression("forward", t0);
                // Supply routes owe every run of the skipped time (owner ruling R7):
                // the next route ticks drain it under the raised catch-up budget.
                Parsek.Logistics.RouteOrchestrator.NoteTimeJump("forward", t0, targetUT);

                ParsekLog.Verbose(Tag,
                    string.Format(ic, "Forward jump: UT set to {0:F1}", targetUT));

                // Drills, refineries and labs of the ships that are here work through the jump.
                ConverterJumpPolicy.Apply(t0, targetUT, "forward");

                // Place each vessel whose orbit provably holds to the new UT where that orbit
                // is now, the way stock's PostOrbitSet places a teleported ship: no FixedUpdate
                // runs between the clock move and an unpack in this frame, so a vessel unpacked
                // without it keeps its pre-jump state and its orbit loses the jumped time (and,
                // in a rotating frame, turns with the body). Where the frame of the new clock is
                // not built yet, the vessel stays on rails for stock's first fixed update.
                ForwardJumpPlacement placement = PlaceOnRailsVesselsFromOrbit(onRailsVessels, alreadyPacked, targetUT);

                // Then stock's PostOrbitSet tail for the placed ones (origin on the active
                // vessel while packed, reference frame, unpack hold), the hold for the ones left
                // on rails, and the immediate off-rails for the kept ones, after a zeroed
                // Krakensbane frame when the active vessel stays packed
                // (ForwardJumpStepsAfterPlacement).
                RunForwardJumpStepsAfterPlacement(
                    ForwardJumpStepsAfterPlacement(placement.Placed.Count, placement.LeftOnRails.Count,
                        placement.ActiveVesselStaysPacked), placement);

                // Mirror normal time-warp exit after the clock has advanced naturally,
                // preserving the jump target as the ledger cutoff.
                RecalculateLedgerAfterTimeJump("forward", targetUT);

                ParsekLog.Info(Tag,
                    string.Format(ic,
                        "Forward jump complete: delta={0:F1}s, {1} vessels temporarily on-railed, {2} placed, {3} left on rails for stock's first fixed update, {4} kept in place",
                        jumpDelta, onRailsVessels.Count, placement.Placed.Count,
                        placement.LeftOnRails.Count, placement.Kept.Count));
            }
            finally
            {
                isTimeJumpLaunchAutoRecordInProgress = false;
            }
        }

        /// <summary>
        /// Captures orbital state vectors (position, velocity, body, meanAnomaly) for all
        /// loaded vessels that are in orbital flight. Surface vessels are skipped (surface-fixed
        /// coords are UT-independent). Atmospheric vessels emit a warning. In a rotating frame
        /// the bubble rule (<see cref="DecideBubbleKeepsOrbits"/>) runs first over every loaded
        /// vessel; when the bubble keeps its orbits, each vessel in physics is packed before its
        /// state is read.
        /// </summary>
        private static List<(Vessel v, Vector3d pos, Vector3d vel, CelestialBody body, double oldMeanAnomaly)> CaptureOrbitalStates(
            CelestialBody rotatingBody, out EpochShiftFrameOutcome outcome)
        {
            outcome = default(EpochShiftFrameOutcome);
            var capturedStates = new List<(Vessel v, Vector3d pos, Vector3d vel, CelestialBody body, double oldMeanAnomaly)>();
            if (FlightGlobals.VesselsLoaded == null) return capturedStates;

            // Copy first: GoOnRails callbacks could mutate VesselsLoaded.
            var loaded = new List<Vessel>();
            var facts = new List<EpochShiftVesselFacts>();
            foreach (Vessel v in new List<Vessel>(FlightGlobals.VesselsLoaded))
            {
                if (v == null || v.orbit == null) continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                loaded.Add(v);
                facts.Add(ReadEpochShiftFacts(v));
            }

            bool rotatingFrameActive = rotatingBody != null;
            outcome.BubbleKeepsOrbits = DecideBubbleKeepsOrbits(rotatingFrameActive, facts, out outcome.GroundTied);
            if (rotatingFrameActive)
            {
                ParsekLog.Info(Tag, FormatEpochShiftFrameDecision(
                    rotatingBody.bodyName, loaded.Count, outcome.GroundTied, outcome.BubbleKeepsOrbits));
            }

            for (int i = 0; i < loaded.Count; i++)
            {
                Vessel v = loaded[i];
                if (facts[i].OnSurface)
                {
                    // Surface vessels: no epoch shift needed (surface-fixed coords are UT-independent)
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "Epoch shift skipped (surface): pid={0} name={1} situation={2}",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName), v.situation));
                    continue;
                }

                // Atmospheric warning
                if (v.mainBody != null && v.mainBody.atmosphere &&
                    v.altitude < v.mainBody.atmosphereDepth)
                {
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "vessel '{0}' is in atmosphere — epoch shift is approximate",
                            Recording.ResolveLocalizedName(v.vesselName)));
                }

                EpochShiftFrameVerdict frameVerdict = DecideEpochShiftFrame(
                    rotatingFrameActive, outcome.BubbleKeepsOrbits, facts[i]);
                if (frameVerdict == EpochShiftFrameVerdict.PackForRotatingFrame)
                    PackForRotatingFrame(v, ref outcome);

                capturedStates.Add((v, v.orbit.pos, v.orbit.vel, v.orbit.referenceBody, v.orbit.meanAnomalyAtEpoch));
                if (v.packed)
                    outcome.PackedCaptured++;
                ParsekLog.Verbose(Tag,
                    string.Format(ic,
                        "Epoch shift capture: pid={0} packed={1} frame={2} pe={3:F0} inc={4:F4} lan={5:F4} argPe={6:F4} ecc={7:F5} sma={8:F1}",
                        v.persistentId, v.packed, frameVerdict, facts[i].PeriapsisAltitude, v.orbit.inclination,
                        v.orbit.LAN, v.orbit.argumentOfPeriapsis, v.orbit.eccentricity, v.orbit.semiMajorAxis));
            }

            ParsekLog.Verbose(Tag,
                string.Format(ic, "CaptureOrbitalStates: captured {0} orbital vessel state(s), {1} on rails",
                    capturedStates.Count, outcome.PackedCaptured));
            return capturedStates;
        }

        /// <summary>Puts one vessel on rails for the rotating frame (<see cref="EpochShiftFrameVerdict.PackForRotatingFrame"/>).</summary>
        private static void PackForRotatingFrame(Vessel v, ref EpochShiftFrameOutcome outcome)
        {
            try
            {
                v.GoOnRails();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "Epoch shift: GoOnRails failed pid={0} name={1} error={2}",
                        v.persistentId, Recording.ResolveLocalizedName(v.vesselName), ex.Message));
            }
            if (v.packed)
            {
                outcome.PackedForFrame++;
                v.IgnoreGForces(ForwardJumpIgnoreGForceFrames);
                v.IgnoreSpeed(ForwardJumpIgnoreGForceFrames);
            }
            else
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "Epoch shift: pid={0} name={1} stayed in physics; its orbit turns with the body",
                        v.persistentId, Recording.ResolveLocalizedName(v.vesselName)));
            }
            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Epoch shift: rotating frame, pid={0} name={1} situation={2} alt={3:F0}m packed={4} " +
                    "(kept on its orbit, not on the ground)",
                    v.persistentId, Recording.ResolveLocalizedName(v.vesselName), v.situation,
                    v.altitude, v.packed));
        }

        /// <summary>
        /// Applies epoch shifts to all captured orbital states by recomputing orbital
        /// elements at the new UT from the pre-jump state vectors.
        /// </summary>
        private static void ApplyEpochShifts(
            List<(Vessel v, Vector3d pos, Vector3d vel, CelestialBody body, double oldMeanAnomaly)> capturedStates,
            double targetUT)
        {
            for (int i = 0; i < capturedStates.Count; i++)
            {
                var (v, pos, vel, body, oldMeanAnomaly) = capturedStates[i];
                try
                {
                    // Recompute orbital elements at new UT from same state vectors
                    v.orbit.UpdateFromStateVectors(pos, vel, body, targetUT);

                    double shift = v.orbit.meanAnomalyAtEpoch - oldMeanAnomaly;

                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "Epoch-shifted vessel: pid={0} name={1} body={2} dMeanAnomaly={3:F6}",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName),
                            body != null ? body.bodyName : "null",
                            shift));
                }
                catch (Exception ex)
                {
                    ParsekLog.Error(Tag,
                        string.Format(ic,
                            "Epoch shift failed: pid={0} name={1} error={2}",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName), ex.Message));
                }
            }
        }

        /// <summary>
        /// Puts all loaded in-physics vessels on rails to prevent physics interactions
        /// during a UT jump. Returns the list of vessels that were put on rails
        /// (for later off-rails restoration).
        /// </summary>
        private static List<Vessel> PutLoadedVesselsOnRails()
        {
            var onRailsVessels = new List<Vessel>();
            if (FlightGlobals.VesselsLoaded == null) return onRailsVessels;

            // Copy to list first — GoOnRails callbacks could mutate VesselsLoaded.
            var loadedSnapshot = new List<Vessel>(FlightGlobals.VesselsLoaded);
            foreach (Vessel v in loadedSnapshot)
            {
                if (v == null) continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;

                // Atmospheric warning: Keplerian propagation ignores drag,
                // vessel may end up underground after forward jump
                if (v.mainBody != null && v.mainBody.atmosphere &&
                    v.altitude < v.mainBody.atmosphereDepth)
                {
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "vessel '{0}' is in atmosphere — orbit propagation is approximate",
                            Recording.ResolveLocalizedName(v.vesselName)));
                }

                if (!v.packed && v.loaded)
                {
                    try
                    {
                        v.GoOnRails();
                        onRailsVessels.Add(v);
                        ParsekLog.Verbose(Tag,
                            string.Format(ic,
                                "Put vessel on rails: pid={0} name={1}",
                                v.persistentId, Recording.ResolveLocalizedName(v.vesselName)));
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn(Tag,
                            string.Format(ic,
                                "Failed to put vessel on rails: pid={0} name={1} error={2}",
                                v.persistentId, Recording.ResolveLocalizedName(v.vesselName), ex.Message));
                    }
                }
            }

            ParsekLog.Verbose(Tag,
                string.Format(ic, "PutLoadedVesselsOnRails: {0} vessel(s) put on rails",
                    onRailsVessels.Count));
            return onRailsVessels;
        }

        /// <summary>
        /// Destroys at once the wheel colliders the pack of this frame only marked. Stock's pack asks for
        /// <c>Object.Destroy</c>, which Unity carries out at the end of the frame
        /// (<c>ModuleWheelBase.DisableWheelCollider</c>), and its unpack takes the collider it finds on the
        /// wheel (<c>VPWheelCollider.SetupWheelCollider</c>). Packed and unpacked in one frame, a wheel
        /// takes the marked one and has none from the next frame on: it throws on every physics step and
        /// has no grip. With the old one gone the unpack makes a new one, as it does after a warp
        /// (all decompiled KSP 1.12.5). Only wheels that are off are touched. Returns how many it destroyed.
        /// </summary>
        private static int DestroyWheelCollidersOfThePack(Vessel v)
        {
            if (!v.packed || v.parts == null) return 0;
            int destroyed = 0;
            foreach (Part part in v.parts)
            {
                if (part == null) continue;
                foreach (ModuleWheelBase wheel in part.FindModulesImplementing<ModuleWheelBase>())
                {
                    if (wheel.Wheel == null || wheel.Wheel.enabled || wheel.Wheel.wheelCollider == null) continue;
                    // By name: WheelCollider's own assembly is not referenced.
                    foreach (Collider collider in wheel.Wheel.wheelCollider.GetComponents<Collider>())
                    {
                        if (collider == null || collider.GetType().Name != "WheelCollider") continue;
                        UnityEngine.Object.DestroyImmediate(collider);
                        destroyed++;
                    }
                }
            }
            return destroyed;
        }

        /// <summary>
        /// Takes a list of vessels off rails after a UT jump, in the frame that put them on.
        /// </summary>
        private static void TakeVesselsOffRails(List<Vessel> onRailsVessels)
        {
            foreach (Vessel v in onRailsVessels)
            {
                if (v == null) continue;
                try
                {
                    int wheelColliders = DestroyWheelCollidersOfThePack(v);
                    v.GoOffRails();
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "Took vessel off rails: pid={0} name={1} wheelColliders={2}",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName), wheelColliders));
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "Failed to take vessel off rails: pid={0} name={1} error={2}",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName), ex.Message));
                }
            }
        }
    }
}
