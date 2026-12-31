using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // Orbit placement and every reader of the orbit cache.
    internal sealed partial class ParsekFlightGhostPositioner
    {
        void IGhostPositioner.PositionFromOrbit(int index, IPlaybackTrajectory traj,
            GhostPlaybackState state, double ut)
        {
            if (state?.ghost == null || traj?.OrbitSegments == null) return;
            // The conic itself is never turned; the turn-back and knob ambients serve the
            // body-fixed reads inside (the tail slide's last point, a tail's continuity anchor, a
            // checkpoint section's frames, the pre-turn attitude target).
            double savedBodyFixedShiftSeconds = activeBodyFixedShiftSeconds;
            activeBodyFixedShiftSeconds = state.bodyFixedShiftSeconds;
            BeginLoopTurnBack(state, ut, traj.RecordingId);
            try
            {
                PositionFromOrbitCore(index, traj, state, ut);
            }
            finally
            {
                EndLoopTurnBack();
                activeBodyFixedShiftSeconds = savedBodyFixedShiftSeconds;
            }
        }

        private void PositionFromOrbitCore(int index, IPlaybackTrajectory traj,
            GhostPlaybackState state, double ut)
        {
            bool foundSegment = GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(
                traj, ut, out OrbitSegment seg, out int segmentIndex);
            if (!foundSegment
                && GhostPlaybackEngine.TryFindPredictedOrbitTailSlide(
                    traj, ut, out OrbitSegment slideSegment, out int slideIndex, out double slideLastPointUT))
            {
                PositionGhostOnPredictedTailSlide(
                    index, traj, state, slideSegment, slideIndex, slideLastPointUT, ut);
                return;
            }
            if (!foundSegment)
            {
                for (int i = 0; i < traj.OrbitSegments.Count; i++)
                {
                    OrbitSegment candidate = traj.OrbitSegments[i];
                    bool inRange = i == traj.OrbitSegments.Count - 1
                        ? ut >= candidate.startUT && ut <= candidate.endUT
                        : ut >= candidate.startUT && ut < candidate.endUT;
                    if (!inRange)
                        continue;

                    seg = candidate;
                    segmentIndex = i;
                    foundSegment = true;
                    break;
                }
            }

            if (!foundSegment)
                foundSegment = GhostPlaybackEngine.TryFindOrbitAcrossShortHole(traj, ut, out seg, out segmentIndex);

            if (!foundSegment)
            {
                // No segment covers the UT. A re-aim window flies its recorded launch there, and a
                // arrival-turned one names the member's own recorded sections; anything else leaves
                // the model where it is.
                if (!TryPositionRecordedLaunch(index, traj, state, ut))
                    TryPositionLandingTurnSection(index, traj, state, ut);
                return;
            }

            if (foundSegment)
            {
                if (!TrajectoryMath.HasUsableOrbitSegmentElements(seg))
                    return;

                PlaybackOrbitDiagnostics.NotePlaybackPredictedTail(index, traj, seg, ut);

                long orbitTailCacheKey = index * 10000 + Math.Max(0, segmentIndex);
                // A loop cycle replays a ground-ending predicted tail turned with the planet
                // (owner ruling R4b), so each repeat reaches the recorded crash site.
                double planetTurnSeconds = ResolveLoopTailPlanetTurnSeconds(traj, seg, state, ut);
                // A loop cycle replays the tail under a different body rotation every cycle,
                // so its continuity offset (last body-fixed point vs the inertial conic) is
                // recomputed rather than reused from an earlier cycle.
                PositionGhostFromOrbit(
                    state.ghost,
                    seg,
                    ut,
                    orbitTailCacheKey,
                    traj.RecordingId,
                    traj,
                    cacheContinuityOffset: state.loopCycleIndex < 0,
                    planetTurnSeconds: planetTurnSeconds);
                SetOrbitTailInterpolated(state, seg, ut, orbitTailCacheKey);

                // Re-aim seam/arrival diagnostic: trace the orbit-only re-aim ghost vs the live bodies so a
                // teleport at a segment seam or an arrival where the target is NOT is visible in the log.
                if (state.ghost != null)
                {
                    // The transform read stays inside the gated arms so a
                    // tracing-off faithful ghost costs zero extra ECalls.
                    bool isReaim = Parsek.Reaim.ReaimedTrajectory.IsReaimWindow(traj);
                    bool seamTracing = ParsekSettings.Current != null
                        && ParsekSettings.Current.ghostRenderTracing;
                    if (isReaim || seamTracing)
                    {
                        Vector3 ghostWorldPos = ReadGhostPosition(state.ghost);
                        if (isReaim)
                            LogReaimGhostTrace(index, seg, segmentIndex, ut, ghostWorldPos);
                        // Mode-AGNOSTIC Tier-C seam-teleport instrument: unlike the
                        // [ReaimSeam] verbose trace above, this samples FAITHFUL
                        // members too, so a faithful-vs-re-aim A/B measures both
                        // modes' seam behavior with the same predicate.
                        if (seamTracing)
                            TrackLoopSeamTeleport(index, traj, seg, segmentIndex, ut, ghostWorldPos);
                    }
                }
            }
        }

        /// <summary>
        /// A re-aim window's ghost on the launch side, where none of its assembled segments covers
        /// the UT (todo REAIM-LOOP-CLIMB-NOT-IN-WINDOW): the climb from the pad and the burns between
        /// the parking orbits, drawn from the wrapped recording
        /// (<see cref="Parsek.Reaim.ReaimedTrajectory.DrawnSourceAt"/>) exactly as the recording draws
        /// them. False, placing nothing, everywhere else.
        /// </summary>
        private bool TryPositionRecordedLaunch(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut)
        {
            IPlaybackTrajectory source = Parsek.Reaim.ReaimedTrajectory.DrawnSourceAt(traj, ut);
            if (ReferenceEquals(source, traj) || state?.ghost == null)
                return false;
            double priorBodyFixedShiftSeconds = activeBodyFixedShiftSeconds;
            activeBodyFixedShiftSeconds = state.bodyFixedShiftSeconds;
            try
            {
                InterpolateAndPositionEntryCore(index, source, state, ut);
            }
            finally
            {
                activeBodyFixedShiftSeconds = priorBodyFixedShiftSeconds;
            }
            GhostPlaybackLogic.LogRecordedLaunchDraw(source, state, ut);
            return true;
        }

        /// <summary>
        /// An arrival-turned re-aim window's ghost where none of its assembled segments covers the UT
        /// (todos REAIM-SUBSTITUTED-MEMBER-FLIGHT-GHOST-STALLS, REAIM-MAP-LEG-TURN-LEFTOVERS): the window's
        /// <see cref="Parsek.Reaim.ReaimedTrajectory"/> presents no points or sections, so the engine
        /// places it from orbit only, and between the arrival's conics (over the recorded Absolute
        /// sections after the SOI arrival) nothing moved the model. This places it on the covering
        /// recorded section the window names
        /// (<see cref="Parsek.Reaim.ReaimedTrajectory.TryFindLandingTurnSection"/>) through the
        /// section-frames path a plain recording takes, with the state's body-fixed shift
        /// (<see cref="GhostPlaybackLogic.ResolveStateBodyFixedShiftSeconds"/>: the knob shift under
        /// the loop turn-back opened by the caller). After a landing's held clock the recorded samples at
        /// today's rotation are the turned path; an orbit arrival holds nothing, and its turn-back carries
        /// the window's turn (<see cref="LaunchCutClock.ArrivalTurn"/>). The point write stamps the positioned
        /// frame through the caller's <c>positioningState</c>. False, placing nothing, for every other
        /// trajectory and UT. A turned later piece (<see cref="Parsek.Reaim.ReaimedPieceTrajectory"/>)
        /// is not handled here on purpose: it presents its own recorded points and sections, so the
        /// engine already places it through the ordinary section path.
        /// </summary>
        private bool TryPositionLandingTurnSection(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut)
        {
            var reaimed = traj as Parsek.Reaim.ReaimedTrajectory;
            if (reaimed == null || state?.ghost == null
                || !reaimed.TryFindLandingTurnSection(ut, out int sectionIdx))
                return false;
            List<TrackSection> sections = reaimed.Inner.TrackSections;
            if (!ParsekFlight.TryGetAbsoluteSectionPlaybackFramesForPlayback(
                    sections, sectionIdx, out List<TrajectoryPoint> frames, out string frameSource, ut)
                || !JoinsItsOrbits(reaimed, frames[0].bodyName, activeLoopTurnBack, activeLoopTurnBack.KnobShiftSeconds))
                return false;

            int playbackIdx = state.playbackIndex;
            InterpolationResult interpResult;
            double priorBodyFixedShiftSeconds = activeBodyFixedShiftSeconds;
            activeBodyFixedShiftSeconds = state.bodyFixedShiftSeconds;
            try
            {
                InterpolateAndPosition(
                    state.ghost,
                    frames,
                    null,
                    ref playbackIdx,
                    ut,
                    index * 10000,
                    out interpResult,
                    allowActivation: ParsekFlight.ShouldAutoActivateGhost(state),
                    skipOrbitSegments: true,
                    recordingId: traj.RecordingId,
                    sectionIndex: sectionIdx,
                    pointFrameSource: frameSource,
                    coastScope: CoastArcScope.ForSection(sections[sectionIdx]));
            }
            finally
            {
                activeBodyFixedShiftSeconds = priorBodyFixedShiftSeconds;
            }
            state.SetInterpolated(interpResult);
            state.playbackIndex = playbackIdx;

            TrackSection section = sections[sectionIdx];
            // Per frame while the window is between its conics: the key and the message are built
            // only when the line emits.
            BodyFixedTurn turn = activeLoopTurnBack.BodyFixedShiftFor(frames[0].bodyName);
            bool orbitTurn = activeLoopTurnBack.LaunchTurn != null && activeLoopTurnBack.LaunchTurn.IsArrival;
            ParsekLog.VerboseRateLimited("Playback", $"landing-turn-section|{traj.RecordingId}",
                CultureInfo.InvariantCulture,
                $"{(orbitTurn ? "Orbit" : "Landing")}-turned re-aim ghost placed on its recorded section: rec={ShortRecordingId(traj.RecordingId)} " +
                $"ut={ut:F2} section={sectionIdx} [{section.startUT:F2},{section.endUT:F2}] " +
                $"body={frames[0].bodyName} frames={frames.Count} source={frameSource} shift={turn.Seconds:F1}s",
                5.0);
            return true;
        }

        /// <summary>
        /// False for a sample of a window with an unturned arrival over ground that does not stand as it did in the
        /// recording: the ship would leave its orbit at the start of every burn and come back at the end.
        /// </summary>
        private static bool JoinsItsOrbits(
            Parsek.Reaim.ReaimedTrajectory window, string bodyName, LoopTurnBack turnBack, double knobShiftSeconds)
        {
            if (!window.SamplesJoinRecordedOrbits)
                return true;
            CelestialBody body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), bodyName);
            double period = body == null ? double.NaN : body.rotates ? body.rotationPeriod : double.PositiveInfinity;
            if (turnBack.StandsWhereItWasInSpace(bodyName, period, knobShiftSeconds))
                return true;
            ParsekLog.VerboseRateLimited("Playback", $"landing-turn-section-off|{window.RecordingId}",
                CultureInfo.InvariantCulture,
                $"Re-aim ghost not placed on its recorded section: the ground of {bodyName} does not stand as recorded " +
                $"rec={ShortRecordingId(window.RecordingId)} offset={turnBack.ReplayOffsetSeconds:F1}s shift={knobShiftSeconds:F1}s",
                5.0);
            return false;
        }

        /// <summary>
        /// Orbit-tail playback positions the ghost from an orbit segment and writes no
        /// interpolation result of its own, so without this the wheel, reentry FX and watch
        /// readers would keep the last point frame's velocities. Mirrors the orbit-segment
        /// branch of the point playback: the segment's orbital velocity, and the surface
        /// velocity derived from it (source Orbit).
        /// </summary>
        private void SetOrbitTailInterpolated(
            GhostPlaybackState state, OrbitSegment seg, double ut, long cacheKey)
        {
            if (state?.ghost == null || host.orbitCache == null
                || !host.orbitCache.TryGet(cacheKey, seg, out Orbit orbit))
                return;
            CelestialBody body = orbit.referenceBody;
            if (body == null)
                return;
            Vector3d zupVelocity = orbit.getOrbitalVelocityAtUT(activeLoopTurnBack.OrbitUT(ut));
            Vector3d ghostWorldPos = state.ghost.transform.position;
            // A planet-turned placement: the surface velocity is the unturned one turned with
            // it (a rigid turn about the spin axis commutes with the rotating-frame term).
            GhostPlaybackLogic.TailPlanetTurn turn = lastOrbitPlacementTurn;
            Vector3d rFrmPos = turn.Unapply(body.position, ghostWorldPos);
            var interp = new InterpolationResult(
                (Vector3)zupVelocity, seg.bodyName, body.GetAltitude(ghostWorldPos))
                .WithSurfaceVelocity(
                    turn.ApplyVector(GhostSurfaceVelocity.FromOrbitVelocity(zupVelocity, body.getRFrmVel(rFrmPos))),
                    GhostSurfaceVelocitySource.Orbit);
            state.SetInterpolated(interp);
        }

        /// <summary>
        /// The planet turn (seconds of longitude shift) for a loop cycle's ground-ending
        /// predicted tail (owner ruling R4b): the replay offset, playback UT minus now; 0 for
        /// a non-loop ghost or a tail that does not end on the ground.
        /// </summary>
        private static double ResolveLoopTailPlanetTurnSeconds(
            IPlaybackTrajectory traj, OrbitSegment seg, GhostPlaybackState state, double ut)
        {
            bool isLoopCycle = state != null && state.loopCycleIndex >= 0;
            if (!isLoopCycle || Planetarium.fetch == null)
                return 0.0;
            return GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                traj, seg, isReplay: true, playbackUT: ut, currentUT: Planetarium.GetUniversalTime(),
                bodyFixedShiftSeconds: state.bodyFixedShiftSeconds,
                pathTurn: new LoopTurnBack(0.0, state.loopTurnBackBodies, ut).ConicTurn(seg));
        }

        /// <summary>
        /// Owner ruling L5: across a gap the bridge cap does not cover, slide the ghost from the
        /// last recorded point to the start of the predicted path
        /// (<see cref="GhostPlaybackLogic.TryComputeTailSlideWorldPosition"/>). The predicted
        /// orbit is placed only at its own start (never run backwards into the gap); the
        /// attitude eases from the last recorded one to the tail's start attitude; and the
        /// interpolation result carries no velocity, so no FX runs on a stale velocity.
        /// </summary>
        private void PositionGhostOnPredictedTailSlide(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            OrbitSegment seg, int segmentIndex, double lastPointUT, double ut)
        {
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(seg))
                return;
            if (!GhostPlaybackLogic.TryGetTailSlideAnchorPoints(traj, seg,
                    out TrajectoryPoint last, out TrajectoryPoint prev, out bool hasPrev))
                return;

            long cacheKey = index * 10000 + Math.Max(0, segmentIndex);
            // Place the ghost on the tail's start: this resolves the conic, its start pose and
            // the surface clamp exactly as the first tail frame after the gap will (turned
            // with the planet for a looped ground-ending tail, owner ruling R4b).
            PositionGhostFromOrbit(
                state.ghost,
                seg,
                seg.startUT,
                cacheKey,
                traj.RecordingId,
                traj,
                cacheContinuityOffset: false,
                planetTurnSeconds: ResolveLoopTailPlanetTurnSeconds(traj, seg, state, ut));
            GhostPlaybackLogic.TailPlanetTurn startTurn = lastOrbitPlacementTurn;
            GhostCoastPlacement startCoast = lastOrbitPlacementCoast;
            if (host.orbitCache == null
                || !host.orbitCache.TryGet(cacheKey, seg, out Orbit orbit))
                return;
            CelestialBody body = orbit.referenceBody;
            if (body == null)
                return;

            Vector3d bodyPos = body.position;
            Vector3d endWorld = state.ghost.transform.position;
            Quaternion endRot = state.ghost.transform.rotation;
            Vector3d endVelocity = (Vector3d)startTurn.ApplyVector((Vector3)TrajectoryMath.SwizzleZupBodyRelativeToWorld(
                orbit.getOrbitalVelocityAtUT(seg.startUT)));

            BodyFixedTurn shift = GhostPlaybackLogic.ResolveStateBodyFixedShiftSeconds(state, body.bodyName);
            Vector3d lastWorld = shift.WorldPosition(body, last.latitude, last.longitude, last.altitude);
            Vector3d prevWorld = hasPrev
                ? shift.WorldPosition(body, prev.latitude, prev.longitude, prev.altitude)
                : Vector3d.zero;
            if (!GhostPlaybackLogic.TryComputeTailSlideWorldPosition(
                    bodyPos, lastWorld, prevWorld, hasPrev, last.ut - prev.ut,
                    endWorld - bodyPos, endVelocity,
                    lastPointUT, seg.startUT, ut,
                    out Vector3d worldPos, out double fraction))
            {
                ParsekLog.VerboseRateLimited("Playback", "tail-slide-failed|" + (traj.RecordingId ?? "<no-rec>"),
                    "Predicted tail slide unresolved: rec=" + ShortRecordingId(traj.RecordingId)
                    + " ut=" + ut.ToString("F2", CultureInfo.InvariantCulture)
                    + "; ghost held at the predicted path's start", 5.0);
                return;
            }

            Quaternion startRot = body.bodyTransform != null
                ? body.bodyTransform.rotation * shift.TurnAttitude(TrajectoryMath.SanitizeQuaternion(last.rotation), body)
                : endRot;
            state.ghost.transform.position = worldPos;
            NoteGhostPositioned(state.ghost);
            state.ghost.transform.rotation = Quaternion.Slerp(
                startRot, endRot, (float)GhostPlaybackLogic.SmoothStep01(fraction));
            // Replace the tail-start Orbit entry: the LateUpdate re-apply must hold the slide
            // pose, not snap the ghost back to the tail start. The slide eases its own attitude
            // toward the tail's (aligned for a controllable ghost), so it is marked with the
            // tail's source: the seam ease then sees no jump at either end of the slide.
            RegisterBodyFixedPoseEntry(state.ghost, body, worldPos, traj.RecordingId, ut,
                host.PlaybackHost.AttitudeSeams.TryGetAlignedFrameRotation(state.ghost, out _), startCoast);

            // Body and altitude for the FX readers, and no velocity: the slide is not a flight
            // path, so re-entry flames fade instead of burning on the last point's velocity.
            state.SetInterpolated(new InterpolationResult(
                Vector3.zero, seg.bodyName, body.GetAltitude(worldPos)));

            ParsekLog.VerboseRateLimited("Playback", "tail-slide|" + (traj.RecordingId ?? "<no-rec>"),
                string.Format(CultureInfo.InvariantCulture,
                    "Predicted tail slide: rec={0} vessel=\"{1}\" ut={2:F2} lastPointUT={3:F2} tailStartUT={4:F2} gap={5:F1}s fraction={6:F3} startVelocity={7}",
                    ShortRecordingId(traj.RecordingId),
                    traj.VesselName ?? "?",
                    ut,
                    lastPointUT,
                    seg.startUT,
                    seg.startUT - lastPointUT,
                    fraction,
                    hasPrev ? "points" : "none"),
                5.0);
        }

        internal void InterpolateAndPosition(GameObject ghost, List<TrajectoryPoint> points,
            List<OrbitSegment> segments, ref int cachedIndex, double targetUT, int orbitCacheBase,
            out InterpolationResult interpResult, bool allowActivation = true, bool skipOrbitSegments = false,
            string recordingId = null, int sectionIndex = -1,
            string pointFrameSource = "input",
            List<TrackSection> flatPointSections = null,
            IPlaybackTrajectory coastTrajectory = null,
            CoastArcScope coastScope = default(CoastArcScope),
            bool overShortHoles = false)
        {
            // Check orbit segments first (unless suppressed for surface vehicles)
            if (!skipOrbitSegments && segments != null && segments.Count > 0)
            {
                int foundSegIdx = TrajectoryMath.FindOrbitSegmentIndex(segments, targetUT);
                OrbitSegment seg = foundSegIdx >= 0 ? segments[foundSegIdx] : default(OrbitSegment);
                // Only for a caller that hands over a recording as it was flown: the engine asks by itself
                // before it comes here, with the orbits of the launch it draws.
                int acrossHoleIdx = -1;
                if (foundSegIdx < 0 && overShortHoles && OrbitAcrossShortHole.TryFind(
                        coastTrajectory, targetUT, out seg, out acrossHoleIdx, out int acrossHoleSection))
                {
                    foundSegIdx = acrossHoleIdx;
                    OrbitAcrossShortHole.LogDrawn("Flight", recordingId, coastTrajectory.TrackSections, acrossHoleSection, seg, targetUT);
                }
                if (foundSegIdx >= 0)
                {
                    if (!TrajectoryMath.HasUsableOrbitSegmentElements(seg))
                    {
                        int smaKey = ~orbitCacheBase; // bitwise complement — guaranteed no collision with positive cache keys
                        if (host.loggedOrbitSegments.Add(smaKey))
                            host.Log($"Orbit segment rejected (unusable elements): sma={seg.semiMajorAxis:F0}, " +
                                "falling through to point interpolation");
                    }
                    else
                    {
                        CelestialBody segBody = FindBodyByNameOrNull(FlightGlobals.Bodies, seg.bodyName);
                        // Use segment index as cache key offset
                        int segIdx = acrossHoleIdx >= 0 ? acrossHoleIdx : TrajectoryMath.ResolveOrbitSegmentIndexOfFound(
                            segments, foundSegIdx, targetUT);
                        int cacheKey = orbitCacheBase + segIdx;
                        if (host.loggedOrbitSegments.Add(cacheKey))
                            host.Log($"Orbit segment activated: cache={cacheKey}, body={seg.bodyName}, " +
                                $"sma={seg.semiMajorAxis:F0}, UT {seg.startUT:F0}-{seg.endUT:F0}");
                        PositionGhostFromOrbit(ghost, seg, targetUT, cacheKey, recordingId,
                            attitudeTraj: coastTrajectory);
                        Vector3 vel = Vector3.zero;
                        Orbit orbit;
                        bool hasOrbit = host.orbitCache.TryGet(cacheKey, seg, out orbit);
                        Vector3d zupVelocity = hasOrbit
                            ? orbit.getOrbitalVelocityAtUT(activeLoopTurnBack.OrbitUT(targetUT)) : Vector3d.zero;
                        if (hasOrbit)
                            vel = zupVelocity;
                        Vector3d ghostWorldPos = ghost.transform.position;
                        double segAlt = segBody != null ? segBody.GetAltitude(ghostWorldPos) : 0;
                        interpResult = new InterpolationResult(vel, seg.bodyName, segAlt);
                        if (hasOrbit && segBody != null)
                        {
                            // A planet-turned placement (a turned landing rider, review C7): the
                            // surface velocity is the unturned one turned with it, as
                            // SetOrbitTailInterpolated does; identity when nothing turned.
                            GhostPlaybackLogic.TailPlanetTurn segTurn = lastOrbitPlacementTurn;
                            interpResult = interpResult.WithSurfaceVelocity(
                                segTurn.Active
                                    ? segTurn.ApplyVector(GhostSurfaceVelocity.FromOrbitVelocity(
                                        zupVelocity,
                                        segBody.getRFrmVel(segTurn.Unapply(segBody.position, ghostWorldPos))))
                                    : GhostSurfaceVelocity.FromOrbitVelocity(
                                        zupVelocity, segBody.getRFrmVel(ghostWorldPos)),
                                GhostSurfaceVelocitySource.Orbit);
                        }
                        return;
                    }
                }
            }

            // Fall through to point-based interpolation
            InterpolateAndPosition(ghost, points, ref cachedIndex, targetUT, allowActivation, out interpResult,
                recordingId, sectionIndex, pointFrameSource, flatPointSections, coastScope);
        }

        internal void ClearOrbitPlaybackCaches()
        {
            host.orbitCache?.Clear();
            predictedOrbitTailContinuityCache?.Clear();
            orbitJoins?.Clear();
        }

        void PositionGhostFromOrbit(GameObject ghost, OrbitSegment segment, double ut, long cacheKey,
            string recordingId = null, IPlaybackTrajectory traj = null, bool cacheContinuityOffset = true,
            double planetTurnSeconds = 0.0, IPlaybackTrajectory attitudeTraj = null,
            OrbitJoinRequest joinTo = default(OrbitJoinRequest))
        {
            lastOrbitPlacementTurn = default(GhostPlaybackLogic.TailPlanetTurn);
            lastOrbitPlacementCoast = default(GhostCoastPlacement);
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(segment))
            {
                host.Log($"Orbit segment rejected: unusable elements, sma={segment.semiMajorAxis:F0}, " +
                    $"UT {segment.startUT:F0}-{segment.endUT:F0}");
                return;
            }

            CelestialBody body = FindBodyByNameOrNull(FlightGlobals.Bodies, segment.bodyName);
            if (body == null)
            {
                host.Log($"Could not find body '{segment.bodyName}' for orbit playback");
                return;
            }

            if (!TryGetOrBuildCachedOrbit(segment, body, cacheKey, out Orbit orbit, out Exception buildError))
            {
                host.Log($"Orbit segment construction failed: body={segment.bodyName}, " +
                    $"sma={segment.semiMajorAxis:F0}, error={buildError?.GetType().Name ?? "<none>"}");
                return;
            }

            // A direct hop's held coast is flown on round this orbit (LoopTurnBack.CoastLeadSeconds):
            // the place, the velocity and the attitude frame are read at drawUT, while the segment,
            // the coast run and the trace keep the recorded UT. A slide onto a predicted tail (drawn
            // at the tail's start) never has a lead: only a closed recorded orbit takes one.
            double drawUT = activeLoopTurnBack.OrbitUT(ut);
            Vector3d rawOrbitWorldPos;
            try
            {
                rawOrbitWorldPos = orbit.getPositionAtUT(drawUT);
            }
            catch (Exception ex)
            {
                host.Log($"Orbit segment propagation failed: body={segment.bodyName}, " +
                    $"sma={segment.semiMajorAxis:F0}, error={ex.GetType().Name}");
                return;
            }
            if (!ParsekFlight.IsFiniteVector3d(rawOrbitWorldPos))
            {
                host.Log($"Orbit segment propagation produced non-finite position: body={segment.bodyName}, " +
                    $"sma={segment.semiMajorAxis:F0}");
                return;
            }

            // Owner ruling R4b: a looped ground-ending predicted tail is turned with the planet
            // (read from the body's surface frame this frame), so it meets the recorded ground.
            // A turned landing rider (todo REAIM-LANDING-DROPPED-STAGE-TURN) takes the same turn
            // on every orbit piece on the target: the R4b value, never added to it (both are the
            // replay offset at the drawn UT). Every orbit placement of a ghost comes here, the
            // continuation coast and the orbit-only placement included, so none can miss it.
            // A loop that turns whole (LoopTurnBackBodies.TurnsWithGround) turns every orbit it is
            // placed on, by the value its tail and its checkpoint sections take.
            if (planetTurnSeconds == 0.0 && activeLoopTurnBack.ConicTurn(segment) != null)
                planetTurnSeconds = ResolveCheckpointOrbitTurnSeconds(activeLoopTurnBack, segment.bodyName).Seconds;
            bool riderTurn = false;
            if (planetTurnSeconds == 0.0)
            {
                planetTurnSeconds = ActiveLandingRiderTurnSeconds(segment.bodyName);
                riderTurn = planetTurnSeconds != 0.0;
            }
            GhostPlaybackLogic.TailPlanetTurn planetTurn = default(GhostPlaybackLogic.TailPlanetTurn);
            if (planetTurnSeconds != 0.0
                && GhostPlaybackLogic.TryResolveTailPlanetTurn(body, planetTurnSeconds, out planetTurn))
            {
                ParsekLog.VerboseRateLimited("Playback", "orbit-tail-planet-turn|" + (recordingId ?? "<no-rec>"),
                    string.Format(CultureInfo.InvariantCulture,
                        "Loop orbit tail turned with the planet: rec={0} ut={1:F2} shiftSeconds={2:F2} turnDeg={3:F4} body={4}{5}",
                        ShortRecordingId(recordingId), ut, planetTurnSeconds,
                        planetTurn.AngleRad * (180.0 / Math.PI), segment.bodyName ?? "<none>",
                        riderTurn ? " rider=landing-turn" : ""),
                    5.0);
            }
            Vector3d worldPos = planetTurn.Apply(body.position, rawOrbitWorldPos);
            OrbitJoinRequest joined = joinTo.Rec != null ? joinTo : OrbitJoinOf(attitudeTraj ?? traj);
            Vector3d orbitJoinOffset = (Vector3d)planetTurn.ApplyVector((Vector3)OrbitJoinOffset(
                joined, segment, cacheKey, orbit, body,
                rawOrbitWorldPos, ut, drawUT));
            worldPos += orbitJoinOffset;
            Vector3d orbitContinuityOffset = Vector3d.zero;
            Vector3d rawOrbitContinuityOffset = Vector3d.zero;
            bool hasOrbitContinuityOffset = TryResolvePredictedOrbitTailContinuityOffset(
                traj,
                segment,
                orbit,
                ut,
                out orbitContinuityOffset,
                out rawOrbitContinuityOffset,
                out double orbitContinuityWeight,
                out double orbitContinuityAnchorUT,
                out double orbitContinuityBlendSeconds,
                out string orbitContinuityAnchorSource,
                cacheContinuityOffset && !planetTurn.Active,
                planetTurn,
                orbitJoinOffset,
                activeLoopTurnBack);
            if (hasOrbitContinuityOffset)
                worldPos += orbitContinuityOffset;
            if (!ParsekFlight.IsFiniteVector3d(worldPos))
            {
                host.Log($"Orbit segment continuity produced non-finite position: body={segment.bodyName}, " +
                    $"sma={segment.semiMajorAxis:F0}");
                return;
            }

            // Surface clamp: if the Keplerian orbit goes underground (e.g., deorbit
            // orbit with periapsis below surface, or impact trajectory on airless body),
            // clamp to surface altitude. Prevents the ghost mesh from tunneling through
            // the planet during orbit-only recording sections where no trajectory points exist.
            double orbitAlt;
            bool orbitTerrainClamped = false;
            try
            {
                orbitAlt = body.GetAltitude(worldPos);
                if (!ParsekFlight.IsFinite(orbitAlt))
                {
                    host.Log($"Orbit segment altitude was non-finite: body={segment.bodyName}, " +
                        $"sma={segment.semiMajorAxis:F0}");
                    return;
                }

                if (orbitAlt < 0)
                {
                    double lat = body.GetLatitude(worldPos);
                    double lon = body.GetLongitude(worldPos);
                    worldPos = body.GetWorldSurfacePosition(lat, lon, 0);
                    if (!ParsekFlight.IsFiniteVector3d(worldPos))
                    {
                        host.Log($"Orbit segment surface clamp produced non-finite position: body={segment.bodyName}, " +
                            $"sma={segment.semiMajorAxis:F0}");
                        return;
                    }
                    orbitTerrainClamped = true;
                }
            }
            catch (Exception ex)
            {
                host.Log($"Orbit segment body-position API failed: body={segment.bodyName}, " +
                    $"sma={segment.semiMajorAxis:F0}, error={ex.GetType().Name}");
                return;
            }

            ghost.transform.position = worldPos;
            NoteGhostPositioned(ghost);

            Vector3d velocity;
            try
            {
                velocity = orbit.getOrbitalVelocityAtUT(drawUT);
            }
            catch
            {
                velocity = Vector3d.zero;
            }
            if (!ParsekFlight.IsFiniteVector3d(velocity))
                velocity = Vector3d.zero;

            // Orbital rotation: 3-way branch. A controllable ghost decodes the aligned display
            // copy instead (nose along velocity, no spin); the conic itself is the recorded one.
            bool hasOfr = TrajectoryMath.HasOrbitalFrameRotation(segment);
            bool spinning = TrajectoryMath.IsSpinning(segment);
            bool attitudeAligned = TryApplyAlignedAttitude(
                ghost, segment, attitudeTraj ?? traj, ut, ref hasOfr, ref spinning,
                out OrbitSegment attitudeSegment, out GhostCoastPlacement coast);

            // The attitude is decoded in the conic's own (unturned) frame, then turned with it.
            var (ghostRot, boundaryWorldRot) = ParsekFlight.ComputeOrbitalRotation(
                attitudeSegment, orbit, drawUT, velocity, planetTurn.Unapply(body.position, worldPos), body.position,
                planetTurn.Active
                    ? TrajectoryMath.PureMultiply(TrajectoryMath.PureInverse(planetTurn.Rotation), ghost.transform.rotation)
                    : ghost.transform.rotation,
                cacheKey, hasOfr, spinning);

            ghost.transform.rotation = planetTurn.ApplyRotation(ghostRot);
            // The hull is drawn with its centre of mass on the orbit, whichever way it is turned.
            Vector3 massCentre = Vector3.zero, massArm = Vector3.zero, massShift = Vector3.zero;
            bool hasMassCentre = !orbitTerrainClamped && TryOrbitMassCentre(joined, segment, cacheKey, orbit, body,
                rawOrbitWorldPos, ut, drawUT, out massCentre, out massArm);
            if (hasMassCentre)
            {
                massArm = planetTurn.ApplyVector(massArm);
                massShift = GhostMassCentre.Shift(massCentre, massArm, ghost.transform.rotation, ghost.transform.rotation);
                worldPos += massShift;
                ghost.transform.position = worldPos;
                NoteGhostPositioned(ghost);
            }
            double traceCurrentUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : ut;
            if (GhostRenderTrace.ShouldEmitPhase(recordingId, traceCurrentUT))
            {
                GhostRenderTrace.EmitPhase(
                    recordingId,
                    -1,
                    traceCurrentUT,
                    ut,
                    "UpdatePath",
                    "mode=Orbit cacheKey=" + cacheKey.ToString(CultureInfo.InvariantCulture)
                    + " body=" + (segment.bodyName ?? "<none>")
                    + " segmentUT=[" + segment.startUT.ToString("F3", CultureInfo.InvariantCulture)
                    + "," + segment.endUT.ToString("F3", CultureInfo.InvariantCulture) + "]"
                    + " rawWorld=" + GhostRenderTrace.FormatVector3d(rawOrbitWorldPos)
                    + " joinOffset=" + GhostRenderTrace.FormatVector3d(orbitJoinOffset)
                    + " continuityHit=" + (hasOrbitContinuityOffset ? "true" : "false")
                    + " continuityAnchorUT=" + FormatFiniteOrNa(orbitContinuityAnchorUT, "F3")
                    + " continuityBlendSeconds=" + FormatFiniteOrNa(orbitContinuityBlendSeconds, "F3")
                    + " continuityWeight=" + FormatFiniteOrNa(orbitContinuityWeight, "F3")
                    + " continuityAnchorSource=" + (orbitContinuityAnchorSource ?? "<none>")
                    + " continuityRawOffset=" + GhostRenderTrace.FormatVector3d(rawOrbitContinuityOffset)
                    + " continuityOffset=" + GhostRenderTrace.FormatVector3d(orbitContinuityOffset)
                    + " massShift=" + GhostRenderTrace.FormatVector3d(massShift)
                    + " terrainClamp=" + (orbitTerrainClamped ? "true" : "false")
                    + " orbitAlt=" + orbitAlt.ToString("F2", CultureInfo.InvariantCulture)
                    + " final=" + GhostRenderTrace.FormatVector3d(ghost.transform.position)
                    + " rot=" + GhostRenderTrace.FormatQuaternion(ghost.transform.rotation)
                    + " rotationMode=" + (attitudeAligned ? "aligned" : spinning ? "spin-forward" : hasOfr ? "orbital-frame" : "prograde"));
            }

            // First-activation logging (once per segment)
            if (!host.loggedOrbitRotationSegments.Contains(cacheKey))
            {
                host.loggedOrbitRotationSegments.Add(cacheKey);
                if (attitudeAligned)
                    ParsekLog.Verbose("Playback", $"Orbit segment {cacheKey}: aligned attitude (controllable ghost, nose along velocity)");
                else if (spinning)
                    ParsekLog.Verbose("Playback", $"Orbit segment {cacheKey}: spin-forward (|angVel|={segment.angularVelocity.magnitude:F4})");
                else if (hasOfr)
                    ParsekLog.Verbose("Playback", $"Orbit segment {cacheKey}: orbital-frame rotation");
                else
                    ParsekLog.Verbose("Playback", $"Orbit segment {cacheKey}: velocity-derived prograde (no ofr data)");
            }

            lastOrbitPlacementTurn = planetTurn;
            lastOrbitPlacementCoast = coast;
            LogCoastExtraLap(recordingId, ut, orbit, orbitAlt, worldPos);
            if (planetTurn.Active)
            {
                // The Orbit re-apply re-evaluates the unturned conic; hold the turned pose in the
                // body-fixed frame instead (same frame, so a floating-origin shift is exact).
                RegisterBodyFixedPoseEntry(ghost, body, worldPos, recordingId, ut, attitudeAligned, coast,
                    hasMassCentre, massCentre, massShift);
                return;
            }

            // Register for LateUpdate re-positioning after FloatingOrigin shift
            host.AddOrReplaceGhostPosEntry(new ParsekFlight.GhostPosEntry
            {
                ghost = ghost,
                mode = ParsekFlight.GhostPosMode.Orbit,
                recordingId = recordingId,
                orbitCacheKey = cacheKey,
                orbit = orbit,
                orbitUT = ut,
                orbitLeadSeconds = activeLoopTurnBack.CoastLeadSeconds,
                orbitFrameRot = attitudeSegment.orbitalFrameRotation,
                hasOrbitFrameRot = hasOfr,
                orbitBody = body,
                orbitAngularVelocity = attitudeSegment.angularVelocity,
                isSpinning = spinning,
                orbitSegmentStartUT = segment.startUT,
                boundaryWorldRot = boundaryWorldRot,
                attitudeAligned = attitudeAligned,
                coast = coast,
                orbitJoinOffset = orbitJoinOffset,
                hasMassCentre = hasMassCentre,
                massCentre = massCentre,
                massArm = massArm,
                placedMassShift = massShift,
                orbitContinuityOffset = rawOrbitContinuityOffset,
                hasOrbitContinuityOffset = hasOrbitContinuityOffset,
                orbitContinuityAnchorUT = orbitContinuityAnchorUT,
                orbitContinuityBlendSeconds = orbitContinuityBlendSeconds,
            });
        }

        // The planet turn the last PositionGhostFromOrbit call applied (inactive when none), for
        // the interpolation result and the slide that follow it on the same frame.
        private GhostPlaybackLogic.TailPlanetTurn lastOrbitPlacementTurn;
        // The coast facts of the last PositionGhostFromOrbit call, for the predicted-tail slide
        // that registers its own pose entry right after placing the tail start.
        private GhostCoastPlacement lastOrbitPlacementCoast;

        /// <summary>
        /// Registers the ghost's current pose for the LateUpdate / pre-cull re-apply in the
        /// body-fixed frame (a SinglePoint entry), for poses the Orbit re-apply cannot rebuild:
        /// the predicted-tail slide and a planet-turned tail.
        /// </summary>
        private void RegisterBodyFixedPoseEntry(
            GameObject ghost, CelestialBody body, Vector3d worldPos, string recordingId, double pointUT,
            bool attitudeAligned, GhostCoastPlacement coast,
            bool hasMassCentre = false, Vector3 massCentre = default(Vector3), Vector3 placedMassShift = default(Vector3))
        {
            if (ghost == null || body == null || body.bodyTransform == null)
                return;
            host.AddOrReplaceGhostPosEntry(new ParsekFlight.GhostPosEntry
            {
                ghost = ghost,
                mode = ParsekFlight.GhostPosMode.SinglePoint,
                recordingId = recordingId,
                bodyBefore = body,
                latBefore = body.GetLatitude(worldPos),
                lonBefore = body.GetLongitude(worldPos),
                altBefore = body.GetAltitude(worldPos),
                pointUT = pointUT,
                interpolatedRot = Quaternion.Inverse(body.bodyTransform.rotation) * ghost.transform.rotation,
                attitudeAligned = attitudeAligned,
                coast = coast,
                // The place is the root part's for this attitude.
                hasMassCentre = hasMassCentre,
                massCentre = massCentre,
                massArm = hasMassCentre ? ghost.transform.rotation * massCentre : Vector3.zero,
                placedMassShift = placedMassShift,
            });
        }

        /// <summary>
        /// The aligned attitude rule (design-ghost-attitude-seams.md): for a controllable ghost,
        /// <paramref name="attitudeSegment"/> is a display copy of <paramref name="segment"/>
        /// carrying the ghost's aligned orbital-frame rotation, signed by its coast run's lead
        /// (section 5: the end of the ship the recording led with) and rolled about the
        /// velocity by the run's recorded roll, and the two flags are set
        /// to match; <paramref name="coast"/> carries the run, the segment and the pre-turn
        /// target for the final writer. A spinning segment keeps its recorded spin-forward
        /// replay; otherwise it is the segment itself and the flags are untouched. Display
        /// only: anchor poses (<c>TryComputeOrbitalCheckpointAnchorPose</c>) never come here.
        /// </summary>
        internal bool TryApplyAlignedAttitude(
            GameObject ghost, OrbitSegment segment, IPlaybackTrajectory traj, double ut,
            ref bool hasOfr, ref bool spinning,
            out OrbitSegment attitudeSegment, out GhostCoastPlacement coast)
        {
            attitudeSegment = segment;
            coast = default(GhostCoastPlacement);
            // A spinning segment keeps its recorded spin (real motion, e.g. PersistentRotation).
            if (TrajectoryMath.IsSpinning(segment))
                return false;
            GhostAttitudeSeams seams = host.PlaybackHost.AttitudeSeams;
            if (!seams.TryGetAlignedAxes(ghost, out Quaternion forwardOfr, out Quaternion reversedOfr,
                    out Vector3 noseLocal))
                return false;
            coast = ResolveCoastPlacement(seams, traj, noseLocal, ut, segment);
            Quaternion alignedOfr = coast.Run.FrameRotation(forwardOfr, reversedOfr);
            attitudeSegment = GhostAttitudeAxes.ApplyAlignedSubstitute(segment, alignedOfr, out hasOfr, out spinning);
            return true;
        }

        /// <summary>
        /// The coast facts of one aligned placement: its run (lead and pre-turn source) and the
        /// pre-turn target turned into the placement body's frame the Recorded placement uses
        /// at the seam (a loop cycle's longitude shift applied).
        /// </summary>
        private GhostCoastPlacement ResolveCoastPlacement(GhostAttitudeSeams seams, IPlaybackTrajectory traj,
            Vector3 noseLocal, double ut, OrbitSegment segment)
        {
            var coast = new GhostCoastPlacement
            {
                Run = seams.ResolveCoastRun(traj, noseLocal, ut, segment, BodyRadiusLookup, BodyRotationPeriodLookup),
                SegmentStartUT = segment.startUT,
            };
            if (coast.Run.HasPreTurn)
                coast.PreTurnTargetBodyFixed = ResolvePreTurnTargetBodyFixed(coast.Run);
            return coast;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private Quaternion ResolvePreTurnTargetBodyFixed(GhostCoastRun run)
        {
            Quaternion srfRel = TrajectoryMath.SanitizeQuaternion(run.PreTurnSurfaceRelative);
            if (activeBodyFixedShiftSeconds == 0.0 && !activeLoopTurnBack.IsActive)
                return srfRel;
            CelestialBody body = FindBodyByNameOrNull(FlightGlobals.Bodies, run.PreTurnBodyName);
            return body != null
                ? ResolveBodyFixedShiftSeconds(body).TurnAttitude(srfRel, body)
                : srfRel;
        }

        // The Unity reads and writes of a ghost, apart from the placement methods that headless tests run or patch.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Vector3 ReadGhostPosition(GameObject ghost) => ghost.transform.position;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Quaternion ReadGhostRotation(GameObject ghost) => ghost.transform.rotation;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void PlaceGhost(GameObject ghost, Vector3 position)
        {
            ghost.transform.position = position;
            NoteGhostPositioned(ghost);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteGhostRotation(GameObject ghost, Quaternion rotation) => ghost.transform.rotation = rotation;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShowGhost(GameObject ghost)
        {
            if (!ghost.activeSelf) ghost.SetActive(true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void HideGhost(GameObject ghost) => ghost.SetActive(false);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ResolveBodyRadius(string bodyName)
        {
            CelestialBody body = FindBodyByNameOrNull(FlightGlobals.Bodies, bodyName);
            return body != null ? body.Radius : double.NaN;
        }

        /// <summary>
        /// A body's sidereal rotation period for rule 2a: positive infinity for a body that does
        /// not rotate (stock <c>CBUpdate</c> advances no rotation then), NaN when there is no
        /// such body.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ResolveBodyRotationPeriod(string bodyName)
        {
            CelestialBody body = FindBodyByNameOrNull(FlightGlobals.Bodies, bodyName);
            if (body == null)
                return double.NaN;
            return body.rotates ? body.rotationPeriod : double.PositiveInfinity;
        }

        /// <summary>
        /// LateUpdate start of the attitude seam ease: hands the watched ghost (the watched
        /// recording's primary copy) to <see cref="GhostAttitudeSeams"/>.
        /// </summary>
        internal void BeginAttitudeFrame()
        {
            GameObject watched = null;
            WatchModeController watch = host.WatchMode;
            if (watch != null && watch.IsWatchingGhost && host.Engine != null
                && host.Engine.TryGetGhostState(watch.WatchedRecordingIndex, out GhostPlaybackState ws)
                && ws != null)
            {
                watched = ws.ghost;
            }
            host.PlaybackHost.AttitudeSeams.BeginLiveFrame(watched);
        }

        /// <summary>
        /// The final writer's attitude for one re-apply entry (design-ghost-attitude-seams.md):
        /// the target, eased across a Recorded / Aligned seam or an aligned run / lead /
        /// segment change, and turned toward the run's end attitude before it ends, for a
        /// controllable ghost.
        /// </summary>
        internal Quaternion ResolveFinalAttitude(
            ParsekFlight.GhostPosEntry entry, Vector3d targetPosition, Quaternion targetRotation)
            => ResolveFinalAttitude(entry, targetPosition, targetRotation, out _);

        /// <summary><paramref name="massShift"/>: what the root moves by when the ship is shown turned another way than
        /// placed, so that it turns about its centre of mass (<see cref="GhostMassCentre"/>).</summary>
        internal Quaternion ResolveFinalAttitude(
            ParsekFlight.GhostPosEntry entry, Vector3d targetPosition, Quaternion targetRotation, out Vector3 massShift)
        {
            CelestialBody body = entry.mode == ParsekFlight.GhostPosMode.Orbit
                ? entry.orbitBody
                : entry.mode == ParsekFlight.GhostPosMode.CheckpointPoint
                    ? (entry.orbitBody ?? entry.bodyBefore)
                    : entry.bodyBefore;
            bool hasBody = body != null && body.bodyTransform != null;
            var frame = new GhostAttitudeFrame
            {
                RecordingId = ParsekFlightPlaybackHost.ResolveGhostPosEntryRecordingId(entry),
                Aligned = entry.attitudeAligned,
                Target = targetRotation,
                BodyRotation = hasBody ? body.bodyTransform.rotation : Quaternion.identity,
                BodyName = hasBody ? body.bodyName : null,
                BodyRelativePosition = hasBody ? targetPosition - body.position : targetPosition,
                PlaybackUT = entry.mode == ParsekFlight.GhostPosMode.Orbit ? entry.orbitUT : entry.pointUT,
                OrbitLeadSeconds = entry.orbitLeadSeconds,
                Coast = entry.attitudeAligned ? entry.coast : default(GhostCoastPlacement),
                MassCentre = entry.hasMassCentre ? entry.massCentre : (Vector3?)null,
            };
            Quaternion shown = host.PlaybackHost.AttitudeSeams.ResolveLive(entry.ghost, frame, out Vector3 centre);
            massShift = GhostMassCentre.Shift(
                centre, entry.hasMassCentre ? entry.massArm : (Vector3?)null, targetRotation, shown);
            return shown;
        }

        internal static Vector3d ResolveOrbitContinuityOffset(ParsekFlight.GhostPosEntry entry, double playbackUT)
        {
            if (!entry.hasOrbitContinuityOffset)
                return Vector3d.zero;

            double weight = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                entry.orbitContinuityAnchorUT,
                playbackUT,
                entry.orbitContinuityBlendSeconds);
            if (weight <= 1e-6)
                return Vector3d.zero;

            Vector3d offset = entry.orbitContinuityOffset * weight;
            return ParsekFlight.IsFiniteVector3d(offset) ? offset : Vector3d.zero;
        }

        internal static string FormatFiniteOrNa(double value, string format)
        {
            return ParsekFlight.IsFinite(value)
                ? value.ToString(format, CultureInfo.InvariantCulture)
                : "n/a";
        }

        /// <summary>
        /// Computes Quaternion.LookRotation(velocity, radialOut) with a fallback to Vector3.up
        /// when velocity and radialOut are nearly parallel (dot > 0.99). Logs rate-limited
        /// diagnostic when the fallback is used. Pass suffix "start" for startUT context or
        /// null for current-time context.
        /// <para>
        /// BOTH arguments are Y-up WORLD (see <see cref="ParsekFlight.ComputeOrbitalRotation"/>'s frame
        /// contract). That also makes the near-parallel test mean what it reads as: the dot of a
        /// world velocity with a world radial is the sine of the flight-path angle, so the
        /// fallback now fires on genuinely radial motion rather than on a cross-frame accident.
        /// </para>
        /// </summary>
        internal static Quaternion SafeOrbitalLookRotation(
            Vector3 velocity, Vector3 radialOut, long cacheKey, string suffix)
        {
            if (Mathf.Abs(Vector3.Dot(velocity.normalized, radialOut.normalized)) > 0.99f)
            {
                string tagSuffix = suffix != null ? $"-{suffix}" : "";
                string msgSuffix = suffix != null ? $" at {suffix}UT" : "";
                ParsekLog.VerboseRateLimited("Playback", $"orbit-near-parallel{tagSuffix}-{cacheKey}",
                    $"Orbit segment {cacheKey}: velocity/radialOut near-parallel{msgSuffix}, LookRotation fallback");
                return ParsekFlight.OrbitalLookRotation(velocity, Vector3.up);
            }
            return ParsekFlight.OrbitalLookRotation(velocity, radialOut);
        }

        /// <summary>
        /// Draws a ghost past its recording end on the orbit it ended on, for the continuation
        /// coast (<see cref="ParsekPlaybackPolicy.UpdateContinuationCoasts"/>): the same orbit
        /// placement and attitude decode as orbit playback, joined to the last recorded point and, when
        /// <paramref name="next"/> goes on from it, to that one's first (<see cref="OrbitPointJoin"/>), with no
        /// predicted-tail continuity offset. With <paramref name="encodeEndAttitude"/> a segment without attitude data
        /// first takes the ghost's current pose as its orbital-frame rotation (encoded against
        /// world velocity and world radial, the recorder's contract), so the coast keeps the
        /// attitude the ghost ended with. A known <paramref name="endPose"/> says when that pose held: the ghost may
        /// have been built long after its end. False when nothing was placed.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryPositionContinuationCoast(GameObject ghost, ref OrbitSegment segment,
            bool encodeEndAttitude, double ut, long cacheKey, string recordingId,
            GhostPlaybackState state = null, IPlaybackTrajectory attitudeTraj = null, Recording next = null,
            CoastEndPose endPose = default(CoastEndPose))
        {
            if (ghost == null || !TrajectoryMath.HasUsableOrbitSegmentElements(segment))
                return false;
            if (encodeEndAttitude && !TrajectoryMath.HasOrbitalFrameRotation(segment))
            {
                if (!TryGetOrbitForSegment(segment, cacheKey, out Orbit orbit, out CelestialBody body))
                    return false;
                Vector3d pos;
                Vector3d worldVel;
                try
                {
                    double poseUT = endPose.Known ? endPose.UT : ut;
                    pos = orbit.getPositionAtUT(poseUT);
                    worldVel = TrajectoryMath.SwizzleZupBodyRelativeToWorld(orbit.getOrbitalVelocityAtUT(poseUT));
                }
                catch (Exception ex)
                {
                    host.Log($"Continuation coast attitude encode failed: body={segment.bodyName}, error={ex.GetType().Name}");
                    return false;
                }
                if (!ParsekFlight.IsFiniteVector3d(pos) || !ParsekFlight.IsFiniteVector3d(worldVel))
                    return false;
                Vector3d radial = (pos - body.position).normalized;
                // A pose fixed to the ground is drawn where the body has turned it since the end, so the
                // orbit's directions at the end are turned along before the two are compared.
                if (endPose.Known && endPose.TurnsWithBody
                    && GhostPlaybackLogic.TryResolveTailPlanetTurn(body, endPose.UT - ut, out GhostPlaybackLogic.TailPlanetTurn sinceEnd))
                {
                    worldVel = (Vector3d)sinceEnd.ApplyVector((Vector3)worldVel);
                    radial = (Vector3d)sinceEnd.ApplyVector((Vector3)radial);
                }
                segment.orbitalFrameRotation = TrajectoryMath.ComputeOrbitalFrameRotation(
                    ghost.transform.rotation, worldVel, radial);
            }
            PositionGhostFromOrbit(ghost, segment, ut, cacheKey, recordingId, traj: null,
                cacheContinuityOffset: false, attitudeTraj: attitudeTraj,
                joinTo: new OrbitJoinRequest { Rec = attitudeTraj as Recording, PastEnd = true, Next = next });
            // The ghost's altitude and velocity from its orbit, for the watch camera's horizon
            // basis and the FX readers: a coasting or held ghost past its end is not interpolated,
            // so without this they kept the last point's frame (the Mun watch's horizon read
            // alt=21143m playbackVel=0 for the whole gap).
            if (state != null && ReferenceEquals(state.ghost, ghost))
            {
                SetOrbitTailInterpolated(state, segment, ut, cacheKey);
                // The coast runs outside a placement call (no positioningState), so the write
                // above stamps nothing; the map marker reads this model as fresh only with it.
                StampPositionedThisFrame(state);
            }
            return true;
        }

        /// <summary>
        /// Positions a ghost using only orbit segments (no trajectory points).
        /// Used for background-only recordings (vessels that stayed on rails).
        /// </summary>
        internal void PositionGhostFromOrbitOnly(GameObject ghost, Recording rec, double ut, int orbitCacheBase,
            bool allowActivation)
        {
            for (int s = 0; s < rec.OrbitSegments.Count; s++)
            {
                var seg = rec.OrbitSegments[s];
                if (ut >= seg.startUT && ut <= seg.endUT)
                {
                    if (!TrajectoryMath.HasUsableOrbitSegmentElements(seg))
                        continue;

                    int cacheKey = orbitCacheBase + s;
                    if (host.loggedOrbitSegments.Add(cacheKey))
                        host.Log($"Orbit-only segment activated: cache={cacheKey}, body={seg.bodyName}, " +
                            $"sma={seg.semiMajorAxis:F0}, UT {seg.startUT:F0}-{seg.endUT:F0}");
                    PositionGhostFromOrbit(ghost, seg, ut, cacheKey, rec?.RecordingId, rec);
                    if (allowActivation)
                        ghost.SetActive(true);
                    return;
                }
            }
            // UT falls in a gap between orbit segments — hide ghost
            ghost.SetActive(false);
        }

        /// <summary>World place on <paramref name="segment"/>'s orbit at <paramref name="ut"/>, through
        /// the cached orbit <see cref="TryPositionContinuationCoast"/> draws with, joined to the points of
        /// <paramref name="traj"/> as it is there. Places nothing.</summary>
        internal bool TryResolveOrbitPlace(OrbitSegment segment, long cacheKey, double ut, out Vector3d place,
            IPlaybackTrajectory traj, Recording next = null)
        {
            place = Vector3d.zero;
            if (!TryGetOrbitForSegment(segment, cacheKey, out Orbit orbit, out CelestialBody body))
                return false;
            place = orbit.getPositionAtUT(ut);
            place += OrbitJoinOffset(new OrbitJoinRequest { Rec = traj as Recording, PastEnd = true, Next = next },
                segment, cacheKey, orbit, body, place, ut, ut);
            return ParsekFlight.IsFiniteVector3d(place);
        }

        /// <summary>
        /// How far a coasting ship is from the player's ship (what the Watch controls judge its range by) and from
        /// where the camera is anchored, the watched ghost or else the player's ship (what decides whether its model
        /// is built). Without a player's ship both are the second. False when a place is not known.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal bool TryResolveCoastDistances(OrbitSegment segment, long cacheKey, double ut,
            IPlaybackTrajectory traj, Recording next, out double toShip, out double toCamera)
        {
            toShip = toCamera = double.NaN;
            Vector3d? anchor = ResolveCameraAnchorWorldPosition();
            if (!anchor.HasValue || !TryResolveOrbitPlace(segment, cacheKey, ut, out Vector3d place, traj, next))
                return false;
            toCamera = Vector3d.Distance(place, anchor.Value);
            Vessel ship = BorrowedFocus.FlownVessel();
            toShip = ship != null ? Vector3d.Distance(place, ship.transform.position) : toCamera;
            return !double.IsNaN(toShip) && !double.IsNaN(toCamera);
        }

        private bool TryGetOrbitForSegment(
            OrbitSegment segment,
            long cacheKey,
            out Orbit orbit,
            out CelestialBody body)
        {
            orbit = null;
            body = null;
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(segment))
                return false;

            body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), segment.bodyName);
            if (body == null)
                return false;

            return TryGetOrBuildCachedOrbit(segment, body, cacheKey, out orbit, out _);
        }

        /// <summary>
        /// The orbit kept for <paramref name="cacheKey"/> and <paramref name="segment"/>'s elements, else a new
        /// one built and kept beside the others of that leg (<see cref="FlightOrbitCache"/>).
        /// </summary>
        private bool TryGetOrBuildCachedOrbit(
            OrbitSegment segment, CelestialBody body, long cacheKey,
            out Orbit orbit, out Exception buildError)
        {
            buildError = null;
            if (host.orbitCache.TryGet(cacheKey, segment, out orbit))
                return true;
            try
            {
                orbit = new Orbit(
                    segment.inclination,
                    segment.eccentricity,
                    segment.semiMajorAxis,
                    segment.longitudeOfAscendingNode,
                    segment.argumentOfPeriapsis,
                    segment.meanAnomalyAtEpoch,
                    segment.epoch,
                    body);
            }
            catch (Exception ex)
            {
                orbit = null;
                buildError = ex;
                return false;
            }
            int kept = host.orbitCache.Add(cacheKey, segment, orbit);
            if (kept > 1)
                ParsekLog.VerboseRateLimited("Playback", "orbit-cache-beside-" + cacheKey.ToString(CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Orbit of another launch kept for the leg: cache={0} body={1} sma={2:F0} epoch={3:F0} orbitsOfLeg={4}",
                        cacheKey, segment.bodyName ?? "<none>", segment.semiMajorAxis, segment.epoch, kept),
                    5.0);
            return true;
        }

        bool TryResolveOrbitTailWorldPosition(
            IPlaybackTrajectory traj,
            double targetUT,
            int orbitCacheBase,
            out Vector3d worldPos,
            GhostPlaybackState riderState = null,
            double coastLeadSeconds = 0.0)
        {
            worldPos = Vector3d.zero;
            if (!GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(
                    traj, targetUT, out OrbitSegment segment, out int segmentIndex))
            {
                if (!GhostPlaybackEngine.TryFindPredictedOrbitTailSlide(
                        traj, targetUT, out OrbitSegment slideSegment, out _, out double slideLastPointUT))
                    return false;
                CelestialBody slideBody = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), slideSegment.bodyName);
                // The slide ends on the turned tail start and leaves the shifted last point, as
                // PositionGhostOnPredictedTailSlide draws it (review C2).
                return GhostPlaybackLogic.TryGetTailSlideWorldPosition(
                    traj, slideSegment, slideBody, slideLastPointUT, targetUT,
                    WorldPositionLoopTurnBack(riderState, targetUT).BodyFixedShiftFor(slideSegment.bodyName),
                    out worldPos,
                    ResolveQueryTailTurn(traj, slideSegment, riderState, slideBody, targetUT));
            }

            long cacheKey = orbitCacheBase + Math.Max(0, segmentIndex);
            if (!TryGetOrbitForSegment(segment, cacheKey, out Orbit orbit, out CelestialBody body))
                return false;

            GhostPlaybackLogic.TailPlanetTurn tailTurn =
                ResolveQueryTailTurn(traj, segment, riderState, body, targetUT);
            worldPos = tailTurn.Apply(body.position, orbit.getPositionAtUT(targetUT + coastLeadSeconds));
            Vector3d tailJoin = (Vector3d)tailTurn.ApplyVector((Vector3)OrbitJoinOffset(OrbitJoinOf(traj), segment, cacheKey,
                orbit, body, tailTurn.Unapply(body.position, worldPos), targetUT, targetUT + coastLeadSeconds));
            worldPos += tailJoin;
            if (TryResolvePredictedOrbitTailContinuityOffset(
                    traj,
                    segment,
                    orbit,
                    targetUT,
                    out Vector3d continuityOffset,
                    out _,
                    out _,
                    out _,
                    out _,
                    out _,
                    useCache: !tailTurn.Active,
                    planetTurn: tailTurn,
                    orbitJoin: tailJoin,
                    turnBack: WorldPositionLoopTurnBack(riderState, targetUT)))
            {
                worldPos += continuityOffset;
            }

            if (!ParsekFlight.IsFiniteVector3d(worldPos))
                return false;

            double orbitAlt = body.GetAltitude(worldPos);
            if (orbitAlt < 0)
            {
                double lat = body.GetLatitude(worldPos);
                double lon = body.GetLongitude(worldPos);
                worldPos = body.GetWorldSurfacePosition(lat, lon, 0);
            }

            return ParsekFlight.IsFiniteVector3d(worldPos);
        }

        /// <summary>
        /// The planet turn a no-placement query of an orbit tail applies: a loop cycle's
        /// ground-ending tail turned with the planet (<see cref="ResolveLoopTailPlanetTurnSeconds"/>),
        /// else the landing rider's (<see cref="ResolveQueryLandingRiderTurn"/>), never both, in the
        /// order <see cref="PositionGhostFromOrbit"/> draws them. Without the first the distance and
        /// the zone of a looped falling stage were read a planet turn away from it.
        /// </summary>
        private static GhostPlaybackLogic.TailPlanetTurn ResolveQueryTailTurn(
            IPlaybackTrajectory traj, OrbitSegment segment, GhostPlaybackState state,
            CelestialBody body, double drawnUT)
        {
            GhostPlaybackLogic.TailPlanetTurn turn;
            double seconds = body != null ? ResolveLoopTailPlanetTurnSeconds(traj, segment, state, drawnUT) : 0.0;
            if (seconds != 0.0 && GhostPlaybackLogic.TryResolveTailPlanetTurn(body, seconds, out turn))
                return turn;
            return ResolveQueryLandingRiderTurn(state, body, segment.bodyName, drawnUT);
        }

        /// <summary>
        /// The landing-rider planet turn a no-placement position query of
        /// <paramref name="riderState"/> at <paramref name="drawnUT"/> applies on
        /// <paramref name="bodyName"/> (review C2: the distance and zone decisions read the place
        /// the ghost is drawn): the same value the placement takes
        /// (GhostPlaybackLogic.ResolveLandingRiderTurnSeconds over the engine's stamp); inactive for
        /// a null state (the far-watch and host callers, which never ask for a dropped stage), an
        /// unstamped ghost and every other body.
        /// </summary>
        private static GhostPlaybackLogic.TailPlanetTurn ResolveQueryLandingRiderTurn(
            GhostPlaybackState riderState, CelestialBody body, string bodyName, double drawnUT)
        {
            GhostPlaybackLogic.TailPlanetTurn turn = default(GhostPlaybackLogic.TailPlanetTurn);
            if (body == null)
                return turn;
            double seconds = ResolveQueryLandingRiderTurnSeconds(riderState, bodyName, drawnUT);
            if (seconds != 0.0)
                GhostPlaybackLogic.TryResolveTailPlanetTurn(body, seconds, out turn);
            return turn;
        }

        /// <summary>The seconds of <see cref="ResolveQueryLandingRiderTurn"/>: 0 for a null
        /// state, an unstamped ghost and every other body.</summary>
        private static double ResolveQueryLandingRiderTurnSeconds(
            GhostPlaybackState riderState, string bodyName, double drawnUT)
        {
            if (riderState == null || riderState.landingTurnRiderBody == null)
                return 0.0;
            return GhostPlaybackLogic.ResolveLandingRiderTurnSeconds(
                riderState.landingTurnRiderBody, bodyName, drawnUT,
                riderState.landingTurnRiderLiveUT, riderState.bodyFixedShiftSeconds);
        }

        /// <summary>
        /// The place on the orbit segment covering <paramref name="targetUT"/>.
        /// <paramref name="traj"/> is given when <paramref name="segments"/> are the ghost's own: a
        /// recording with no points has no orbit tail to find
        /// (<see cref="GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment"/>), so its ground-ending
        /// fall is read here and takes the turn it is drawn with (<see cref="ResolveQueryTailTurn"/>).
        /// </summary>
        bool TryResolveOrbitWorldPosition(
            List<OrbitSegment> segments, double targetUT, int orbitCacheBase, out Vector3d worldPos,
            GhostPlaybackState riderState = null, double coastLeadSeconds = 0.0,
            IPlaybackTrajectory traj = null)
        {
            worldPos = Vector3d.zero;
            if (segments == null || segments.Count == 0)
                return false;

            // Of two orbits that meet at an instant the later one, as the draw picks it: a wait at the
            // edge of a sphere stands on that instant, and the earlier orbit is another body's.
            int i = TrajectoryMath.FindOrbitSegmentIndex(segments, targetUT);
            if (i < 0)
                i = TrajectoryMath.FindFirstOrbitSegmentIndexClosed(segments, targetUT);
            if (i < 0)
                return false;

            OrbitSegment seg = segments[i];
            CelestialBody body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), seg.bodyName);
            if (body == null)
                return false;

            if (!TrajectoryMath.HasUsableOrbitSegmentElements(seg))
                return false;

            int cacheKey = orbitCacheBase + i;
            if (!TryGetOrBuildCachedOrbit(seg, body, cacheKey, out Orbit orbit, out _))
                return false;

            try
            {
                GhostPlaybackLogic.TailPlanetTurn turn = ResolveQueryTailTurn(traj, seg, riderState, body, targetUT);
                worldPos = turn.Apply(body.position, orbit.getPositionAtUT(targetUT + coastLeadSeconds));
                worldPos += (Vector3d)turn.ApplyVector((Vector3)OrbitJoinOffset(OrbitJoinOf(traj), seg, cacheKey,
                    orbit, body, turn.Unapply(body.position, worldPos), targetUT, targetUT + coastLeadSeconds));
                if (!ParsekFlight.IsFiniteVector3d(worldPos))
                    return false;

                if (body.GetAltitude(worldPos) < 0)
                {
                    double lat = body.GetLatitude(worldPos);
                    double lon = body.GetLongitude(worldPos);
                    worldPos = body.GetWorldSurfacePosition(lat, lon, 0);
                    if (!ParsekFlight.IsFiniteVector3d(worldPos))
                        return false;
                }
            }
            catch
            {
                return false;
            }

            return true;
        }
    }
}
