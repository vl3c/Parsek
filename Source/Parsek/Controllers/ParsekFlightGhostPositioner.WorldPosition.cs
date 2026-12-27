using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // TryResolvePlaybackWorldPosition and its resolvers (no placement, no host state).
    internal sealed partial class ParsekFlightGhostPositioner
    {
        /// <summary>
        internal static string FormatStandaloneCoverageRange(double startUT, double endUT)
        {
            if (double.IsNaN(startUT) || double.IsNaN(endUT))
                return "(none)";
            return "[" + startUT.ToString("R", CultureInfo.InvariantCulture)
                + "," + endUT.ToString("R", CultureInfo.InvariantCulture) + "]";
        }

        private static void LogPlaybackWorldPositionParentAnchoredDebrisBodyFixedFailClosed(
            IPlaybackTrajectory traj,
            int recordingIndex,
            double playbackUT,
            string callsite,
            string routeReason,
            DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            string recordingId = traj?.RecordingId ?? "(none)";
            string key = "playback-world-parent-debris-body-fixed-failed-closed|"
                + recordingId + "|" + recordingIndex.ToString(CultureInfo.InvariantCulture)
                + "|" + (callsite ?? "(unknown)");
            ParsekLog.WarnRateLimited(
                "Playback",
                key,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}: body-fixed primary failed closed for parent-anchored debris; recorded-relative fallback suppressed recording=#{1} recordingId={2} vessel=\"{3}\" playbackUT={4} routeReason={5} coverageReason={6} sectionIndex={7} sectionUT={8} relativeFrames={9} bodyFixedFrames={10} anchorRec={11}",
                    callsite ?? "(unknown)",
                    recordingIndex.ToString(CultureInfo.InvariantCulture),
                    recordingId,
                    traj?.VesselName ?? "(unknown)",
                    playbackUT.ToString("R", CultureInfo.InvariantCulture),
                    routeReason ?? "(unknown)",
                    diagnostic.Reason ?? "(unknown)",
                    diagnostic.SectionIndex.ToString(CultureInfo.InvariantCulture),
                    FormatStandaloneCoverageRange(diagnostic.SectionStartUT, diagnostic.SectionEndUT),
                    FormatStandaloneCoverageRange(diagnostic.FirstRelativeFrameUT, diagnostic.LastRelativeFrameUT),
                    FormatStandaloneCoverageRange(diagnostic.FirstBodyFixedFrameUT, diagnostic.LastBodyFixedFrameUT),
                    diagnostic.AnchorRecordingId ?? "(none)"),
                5.0);
        }

        /// <summary>
        /// Where the ghost of <paramref name="traj"/> is drawn at recorded time
        /// <paramref name="playbackUT"/>, placing nothing: the far watch's follow, the zone distance,
        /// the LOD and the near-ghost rule read it. A body-fixed sample takes the same longitude shift
        /// as in the draw (<see cref="GhostPlaybackLogic.ResolveReadKnobShiftSeconds"/>). With a null
        /// <paramref name="state"/> that is only the cut named by <paramref name="unstampedCut"/>; a
        /// caller that names none (the ghost CommNet node, which stands for the real flight on the live
        /// clock and never for a loop copy) reads the recorded place. A ship that circles between its burns
        /// (<see cref="LoopCircling"/>) is where the orbit has carried it, or with
        /// <paramref name="beforeCircling"/> where it was recorded. A ship held docked
        /// (<see cref="GhostPlaybackState.dockedHold"/>) is on the live station's port, which its recorded
        /// dock spot need not be near.
        /// </summary>
        internal bool TryResolvePlaybackWorldPosition(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            double playbackUT, out Vector3d worldPos, LaunchCutClock unstampedCut = null,
            bool beforeCircling = false)
        {
            if (state?.dockedHold != null && TryResolveDockedHoldPosition(state.dockedHold, traj, playbackUT, out worldPos))
                return true;
            LoopCircling circling = ResolveQueryCircling(index, traj, playbackUT, out bool shadowSections);
            if (circling != null && !beforeCircling)
                return TryResolveCirclingWorldPosition(
                    index, traj, state, playbackUT, circling, unstampedCut, out worldPos);

            worldPos = Vector3d.zero;
            if (traj == null)
                return false;
            if (state == null && (state = GroundTurnedQueryState(index, playbackUT)) != null)
                state.shadowSections = shadowSections;
            // A re-aim window's climb and launch burns are drawn from its recording.
            traj = Parsek.Reaim.ReaimedTrajectory.DrawnSourceAt(traj, playbackUT);
            double knobShift = GhostPlaybackLogic.ResolveReadKnobShiftSeconds(state, unstampedCut, playbackUT);

            // Read from the loop clock, never from the state's stamp: the far watch also asks with
            // no state, and a hidden ghost's state carries none.
            double coastLeadSeconds = ResolveQueryCoastLeadSeconds(index, traj, playbackUT);
            int cachedIndex = state != null ? state.playbackIndex : 0;
            if (GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                    traj,
                    playbackUT,
                    out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic retireDiagnostic))
            {
                LogPlaybackWorldPositionParentAnchoredDebrisBodyFixedFailClosed(
                    traj,
                    index,
                    playbackUT,
                    "TryResolvePlaybackWorldPosition",
                    "body-fixed-primary-unavailable",
                    retireDiagnostic);
                return false;
            }

            bool skipRecordedRelativeResolverForAuthoredFrameGap =
                GhostPlaybackEngine.ShouldSkipRecordedRelativeResolverForAuthoredFrameGap(
                    traj,
                    playbackUT,
                    out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic);
            bool authoredGapHasShadow =
                skipRecordedRelativeResolverForAuthoredFrameGap
                && diagnostic.SectionSurfaceDrawsUT;

            if (!authoredGapHasShadow
                && TryResolveOrbitTailWorldPosition(
                    traj, playbackUT, index * 10000, out worldPos, state, coastLeadSeconds))
            {
                return true;
            }

            if (traj.TrackSections != null && traj.TrackSections.Count > 0)
            {
                int sectionIdx = GhostPlaybackEngine.DrawnSectionIndex(traj, playbackUT, shadowSections);
                if (sectionIdx >= 0)
                {
                    var section = traj.TrackSections[sectionIdx];
                    if (!shadowSections
                        && TryGetStationLeaveTarget(traj, playbackUT, out RelativeSectionPlaybackTarget leaving)
                        && TryResolveRelativeWorldPosition(
                            leaving.Section.frames, playbackUT, leaving, traj.RecordingFormatVersion, out worldPos,
                            WorldPositionLoopTurnBack(state, playbackUT, unstampedCut: unstampedCut)))
                        return true;
                    if (section.referenceFrame == ReferenceFrame.Relative)
                    {
                        var target = new RelativeSectionPlaybackTarget(
                            traj.RecordingId,
                            sectionIdx,
                            section);
                        LoopTurnBack relativeTurnBack = WorldPositionLoopTurnBack(state, playbackUT, unstampedCut: unstampedCut);
                        relativeTurnBack.ShadowSections = shadowSections;
                        // A foreign-anchored section names no recording to compose against:
                        // its body-fixed frames below are its world position.
                        if (!skipRecordedRelativeResolverForAuthoredFrameGap
                            && !(shadowSections && ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(
                                section, playbackUT, out _, out _))
                            && !GhostPlaybackEngine.IsForeignAnchoredRelativeDraw(traj, section)
                            && TryResolveRelativeWorldPosition(
                                section.frames ?? traj.Points,
                                playbackUT,
                                target,
                                traj.RecordingFormatVersion,
                                out worldPos,
                                relativeTurnBack))
                        {
                            return true;
                        }
                        if ((!skipRecordedRelativeResolverForAuthoredFrameGap
                                || diagnostic.BodyFixedFramesCoverUT)
                            && ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(
                                section, playbackUT, out _, out _))
                        {
                            int absoluteCachedIndex = 0;
                            bool bodyFixedResolved = TryResolvePointWorldPosition(
                                section.bodyFixedFrames,
                                ref absoluteCachedIndex,
                                playbackUT,
                                out worldPos,
                                coastScope: CoastArcScope.ForSection(section));
                            if (bodyFixedResolved && section.bodyFixedFrames.Count > 0)
                                worldPos = TurnLoopWorldPositionBack(relativeTurnBack,
                                    section.bodyFixedFrames[0].bodyName, worldPos,
                                    GhostPlaybackLogic.TurnBackAnchorKey(section));
                            if (!bodyFixedResolved && skipRecordedRelativeResolverForAuthoredFrameGap)
                            {
                                LogPlaybackWorldPositionParentAnchoredDebrisBodyFixedFailClosed(
                                    traj,
                                    index,
                                    playbackUT,
                                    "TryResolvePlaybackWorldPosition",
                                    "body-fixed-primary-position-failed",
                                    diagnostic);
                            }
                            return bodyFixedResolved;
                        }
                        // Past the section's last sample the draw goes on with the neighbour's
                        // (TryDrawRelativeSectionEdgeSeam). Refusing here would read as an infinite
                        // distance, and the zone rule would hide the ghost before it is drawn.
                        if (TryGetRelativeEdgeSeamSurface(
                                traj, sectionIdx, playbackUT, relativeEdgeSeamReadPair,
                                out List<TrajectoryPoint> seamSamples, out int seamDrawnIndex,
                                out CoastArcScope seamScope))
                        {
                            int seamCachedIndex = 0;
                            if (!TryResolvePointWorldPosition(
                                    seamSamples, ref seamCachedIndex, playbackUT, out worldPos,
                                    coastScope: seamScope))
                                return false;
                            worldPos = TurnLoopWorldPositionBack(relativeTurnBack,
                                seamSamples[0].bodyName, worldPos,
                                GhostPlaybackLogic.TurnBackAnchorKey(traj.TrackSections[seamDrawnIndex]));
                            return true;
                        }
                        if (skipRecordedRelativeResolverForAuthoredFrameGap)
                        {
                            LogPlaybackWorldPositionParentAnchoredDebrisBodyFixedFailClosed(
                                traj,
                                index,
                                playbackUT,
                                "TryResolvePlaybackWorldPosition",
                                diagnostic.BodyFixedFramesCoverUT
                                    ? "body-fixed-primary-position-failed"
                                    : "body-fixed-primary-unavailable",
                                diagnostic);
                        }
                        // Relative sections store metre offsets in the
                        // lat/lon/alt fields. If their anchor cannot resolve,
                        // do not fall through to absolute/interpolated
                        // surface playback or checkpoint recovery.
                        return false;
                    }
                    else if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                        && section.frames != null
                        && section.frames.Count > 0)
                    {
                        // The draw's own decision (TryInterpolateAndPositionCheckpointSection):
                        // the conic whenever it covers the UT, the frames only in a segment gap,
                        // so the watch camera, the LOD distance and CommNet read where the ghost
                        // is drawn.
                        if (TryResolveCheckpointSectionOrbitPoint(
                                index, sectionIdx, section, playbackUT,
                                WorldPositionLoopTurnBack(state, playbackUT, coastLeadSeconds, unstampedCut), traj,
                                out _, out _, out CheckpointOrbitPoint checkpointOrbitPoint,
                                queryRiderState: state))
                        {
                            worldPos = checkpointOrbitPoint.PlacedPos;
                            return true;
                        }
                        if (TryResolvePointWorldPosition(
                                section.frames,
                                ref cachedIndex,
                                playbackUT,
                                out worldPos))
                        {
                            LogCheckpointPointPlayback(traj, sectionIdx, section, playbackUT, worldPos);
                            worldPos = TurnLoopWorldPositionBack(state, playbackUT, section.frames[0].bodyName,
                                worldPos, knobShift);
                            return true;
                        }
                    }
                    else if (ParsekFlight.TryGetAbsoluteSectionPlaybackFramesForPlayback(
                        traj.TrackSections,
                        sectionIdx,
                        out List<TrajectoryPoint> bodyFixedFrames,
                        out _,
                        playbackUT))
                    {
                        // Section-local absolute frames are authoritative at
                        // frame boundaries. The flat Points list can contain
                        // adjacent Relative metre-offset samples; interpreting
                        // those as lat/lon/alt causes planet-scale spikes.
                        int sectionCachedIndex = 0;
                        if (!TryResolvePointWorldPosition(
                                bodyFixedFrames,
                                ref sectionCachedIndex,
                                playbackUT,
                                out worldPos,
                                coastScope: CoastArcScope.ForSection(section)))
                            return false;
                        if (bodyFixedFrames.Count > 0)
                            worldPos = TurnLoopWorldPositionBack(state, playbackUT, bodyFixedFrames[0].bodyName,
                                worldPos, knobShift);
                        return true;
                    }
                }
            }

            // An unrecorded coast hole: the bridge conic, as InterpolateAndPositionEntryCore places
            // the ghost (same cache slots), never the flat chord through the body.
            if (CoastBridgePlayback.TryGetBridgeAtUT(traj, playbackUT, out OrbitSegment _, out int _)
                && TryResolveOrbitWorldPosition(CoastBridgePlayback.Bridges(traj), playbackUT,
                    index * 10000 + CoastBridgePlayback.FlightOrbitCacheOffset, out worldPos, state))
            {
                return true;
            }

            if (OrbitAcrossShortHole.TryFind(traj, playbackUT, out OrbitSegment acrossHole, out int acrossHoleIdx, out _)
                && TryResolveOrbitWorldPosition(new List<OrbitSegment> { acrossHole }, playbackUT,
                    index * 10000 + acrossHoleIdx, out worldPos, state, coastLeadSeconds, traj))
            {
                return true;
            }

            bool surfaceSkip = TrajectoryMath.IsSurfaceAtUT(traj.TrackSections, playbackUT);
            if (!surfaceSkip
                && TryResolveOrbitWorldPosition(
                    traj.OrbitSegments, playbackUT, index * 10000, out worldPos, state, coastLeadSeconds, traj))
            {
                return true;
            }
            // No assembled segment covers the UT: an arrival-turned re-aim window presents no points
            // or sections of its own, so read the recorded section the draw places it on.
            if (TryResolveLandingTurnSectionWorldPosition(traj, playbackUT, state, out worldPos, knobShift))
                return true;
            int flatCachedIndex = cachedIndex;
            if (TryResolveInterpolatedWorldPosition(
                    traj.Points, traj.OrbitSegments, ref cachedIndex,
                    playbackUT, index * 10000, true, out worldPos,
                    traj.TrackSections))
            {
                if ((knobShift != 0.0 || state?.loopTurnBackBodies != null)
                    && traj.Points != null && traj.Points.Count > 0)
                {
                    TrajectoryMath.InterpolatePoints(traj.Points, ref flatCachedIndex, playbackUT,
                        out TrajectoryPoint flatBefore, out _, out _);
                    worldPos = TurnLoopWorldPositionBack(state, playbackUT, flatBefore.bodyName,
                        worldPos, knobShift);
                }
                return true;
            }

            if (traj.SurfacePos.HasValue)
                return TryResolveSurfaceWorldPosition(traj.SurfacePos.Value, out worldPos);

            return false;
        }

        /// <summary>
        /// The stamps a read with no ghost state needs of a loop that turns whole
        /// (<see cref="LoopTurnBackBodies.TurnsWithGround"/>): without them its orbits would be read
        /// where they were recorded, up to a planet's width away. The same on a way down that turns
        /// with the ground after changed laps (<see cref="LoopTurnBackBodies.ConicsTurnFromUT"/>), where
        /// nothing is shifted any more. Null for every other recording and time, whose stateless read is
        /// unchanged.
        /// </summary>
        private GhostPlaybackState GroundTurnedQueryState(int index, double playbackUT)
        {
            GhostPlaybackLogic.LoopUnitSet units = host?.cachedLoopUnits;
            if (units == null || units.OwnerByIndex.Count == 0 || Planetarium.fetch == null)
                return null;
            // The set the engine draws it with says which anchors turn along; before its first frame there
            // is only how the path turns.
            LoopTurnBackBodies bodies = host.engine?.LoopTurnBackBodiesOf(index);
            if (bodies?.PathTurn == null && !(playbackUT >= bodies?.ConicsTurnFromUT))
            {
                LoopPathTurn turn = GhostPlaybackLogic.UnitPathTurn(index, null, units);
                if (turn == null)
                    return null;
                if (!ReferenceEquals(memberlessTurnBodies?.PathTurn, turn))
                    memberlessTurnBodies = new LoopTurnBackBodies(null, null, null) { PathTurn = turn };
                bodies = memberlessTurnBodies;
            }
            if (groundTurnedQueryState == null)
                groundTurnedQueryState = new GhostPlaybackState { loopCycleIndex = 0 };
            GhostPlaybackLogic.StampLoopTurnBack(
                groundTurnedQueryState, bodies, Planetarium.GetUniversalTime());
            groundTurnedQueryState.playbackIndex = 0;
            return groundTurnedQueryState;
        }

        private GhostPlaybackState groundTurnedQueryState;
        private LoopTurnBackBodies memberlessTurnBodies;

        /// <summary>
        /// The coast lead a position query of member <paramref name="index"/> at
        /// <paramref name="playbackUT"/> reads its orbit with
        /// (<see cref="GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds"/> on the live clock):
        /// 0 unless the loop clock is held at that UT now.
        /// </summary>
        private double ResolveQueryCoastLeadSeconds(int index, IPlaybackTrajectory traj, double playbackUT)
        {
            GhostPlaybackLogic.LoopUnitSet units = host?.cachedLoopUnits;
            if (units == null || units.OwnerByIndex.Count == 0 || Planetarium.fetch == null)
                return 0.0;
            return GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(
                index, Planetarium.GetUniversalTime(), playbackUT, units, traj, CoastLeadClock.Flight);
        }

        /// <summary>
        /// Where <see cref="TryPositionLandingTurnSection"/> draws an arrival-turned re-aim window
        /// between its conics, read without placing anything (todo
        /// FARWATCH-REAIMED-LANDING-NEVER-FOLLOWS): the recorded Absolute section the window names,
        /// through the same section frames, under the loop turn-back every other point read here
        /// takes. False for every other trajectory and UT, as in the draw. The far watch's follow
        /// reads it: without it the drone never moved over those sections and, on a direct far
        /// start, watch mode was never entered.
        /// </summary>
        internal bool TryResolveLandingTurnSectionWorldPosition(
            IPlaybackTrajectory traj, double playbackUT, GhostPlaybackState state, out Vector3d worldPos,
            double knobShift = 0.0)
        {
            worldPos = Vector3d.zero;
            var reaimed = traj as Parsek.Reaim.ReaimedTrajectory;
            if (reaimed == null || !reaimed.TryFindLandingTurnSection(playbackUT, out int sectionIdx))
                return false;
            List<TrackSection> sections = reaimed.Inner.TrackSections;
            if (!ParsekFlight.TryGetAbsoluteSectionPlaybackFramesForPlayback(
                    sections, sectionIdx, out List<TrajectoryPoint> frames, out _, playbackUT)
                || !JoinsItsOrbits(reaimed, frames[0].bodyName, WorldPositionLoopTurnBack(state, playbackUT), knobShift))
                return false;
            int sectionCachedIndex = 0;
            if (!TryResolvePointWorldPosition(
                    frames,
                    ref sectionCachedIndex,
                    playbackUT,
                    out worldPos,
                    coastScope: CoastArcScope.ForSection(sections[sectionIdx])))
                return false;
            worldPos = TurnLoopWorldPositionBack(state, playbackUT, frames[0].bodyName, worldPos, knobShift);
            return true;
        }

        /// <summary>
        /// The world position of a body-fixed sample turned about the body's spin axis by the shift
        /// the positioner draws it with (ResolveBodyFixedShiftSeconds, the same rule over the same
        /// stamps): the loop's whole replay offset on an orbit-only body and the launch turn of its
        /// window, else <paramref name="knobShiftSeconds"/>
        /// (<see cref="GhostPlaybackLogic.ResolveReadKnobShiftSeconds"/>).
        /// </summary>
        private static Vector3d TurnLoopWorldPositionBack(GhostPlaybackState state, double playbackUT,
            string bodyName, Vector3d worldPos, double knobShiftSeconds)
        {
            BodyFixedTurn shift = WorldPositionLoopTurnBack(state, playbackUT).ShiftFor(bodyName, knobShiftSeconds);
            return TurnWorldPositionAboutBody(bodyName, shift, worldPos);
        }

        /// <summary>
        /// The world position of a Relative section's body-fixed sample turned back as the
        /// positioner draws it: by the replay offset when the section's anchor
        /// <paramref name="anchorRecordingId"/> is drawn turned on <paramref name="bodyName"/>,
        /// else by the phasing knob's shift (LoopTurnBack.AnchoredBodyFixedShiftFor).
        /// </summary>
        private static Vector3d TurnLoopWorldPositionBack(LoopTurnBack turnBack, string bodyName,
            Vector3d worldPos, string anchorRecordingId)
        {
            return TurnWorldPositionAboutBody(
                bodyName, turnBack.AnchoredBodyFixedShiftFor(anchorRecordingId, bodyName), worldPos);
        }

        /// <summary>The loop turn-back a world-position read of <paramref name="state"/> at
        /// <paramref name="playbackUT"/> uses (default outside a loop). Pure over the state; it
        /// does not write the state's placement offset. It carries the station ladder carrier's
        /// start station like the draw does (<see cref="GhostPlaybackLogic.BeginLoopTurnBackPlacement"/>),
        /// so the zone distance, the far-watch follow and the playback position read judge the
        /// ghost where it is drawn, not beside the live start station. The knob shift is the one of
        /// the UT read (<see cref="GhostPlaybackLogic.ResolveReadKnobShiftSeconds"/>); a null state
        /// has only that of <paramref name="unstampedCut"/>.</summary>
        internal static LoopTurnBack WorldPositionLoopTurnBack(
            GhostPlaybackState state, double playbackUT, double coastLeadSeconds = 0.0,
            LaunchCutClock unstampedCut = null)
        {
            double knobShift = GhostPlaybackLogic.ResolveReadKnobShiftSeconds(state, unstampedCut, playbackUT);
            if (state == null)
                return new LoopTurnBack { KnobShiftSeconds = knobShift, CoastLeadSeconds = coastLeadSeconds };
            LoopTurnBack turnBack = state.loopTurnBackBodies == null
                || double.IsNaN(playbackUT) || double.IsInfinity(playbackUT)
                ? default(LoopTurnBack)
                : new LoopTurnBack(state.loopTurnBackLiveUT - playbackUT, state.loopTurnBackBodies, playbackUT);
            turnBack.KnobShiftSeconds = knobShift;
            turnBack.StartStation = state.startStationPhase;
            turnBack.CoastLeadSeconds = coastLeadSeconds;
            turnBack.ShadowSections = state.shadowSections;
            turnBack.TurnedConicBodies = GhostPlaybackLogic.TurnedConicBodiesOf(state);
            return turnBack.WithLaunchTurn(state.launchCut, playbackUT);
        }

        private static Vector3d TurnWorldPositionAboutBody(string bodyName, BodyFixedTurn shift, Vector3d worldPos)
        {
            if (shift.IsNone)
                return worldPos;
            CelestialBody body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), bodyName);
            if (body == null
                || !GhostPlaybackLogic.TryResolveTailPlanetTurn(body, shift, out GhostPlaybackLogic.TailPlanetTurn turn))
                return worldPos;
            return turn.Apply(body.position, worldPos);
        }

        bool TryResolveInterpolatedWorldPosition(
            List<TrajectoryPoint> points,
            List<OrbitSegment> segments,
            ref int cachedIndex,
            double targetUT,
            int orbitCacheBase,
            bool skipOrbitSegments,
            out Vector3d worldPos,
            List<TrackSection> flatPointSections = null)
        {
            if (!skipOrbitSegments
                && TryResolveOrbitWorldPosition(segments, targetUT, orbitCacheBase, out worldPos))
            {
                return true;
            }

            return TryResolvePointWorldPosition(
                points, ref cachedIndex, targetUT, out worldPos, flatPointSections);
        }

        /// <summary>
        /// Body-fixed samples that carry an Absolute section from its <paramref name="last"/> own sample to its end:
        /// the following sections' samples up to the first one at or past the end, or, where an orbit checkpoint comes
        /// next, the place that orbit takes over. Null at a <paramref name="playbackUT"/> the section's own samples
        /// reach and when nothing on the same body follows. A stretch without samples of
        /// <see cref="UnrecordedCoastBridge.MinHoleSeconds"/> or more before the orbit is no straight way to it.
        /// The recording's own last section in space goes on as the ship flew into it (<see cref="TryGoOnToTheRecordingsEnd"/>).
        /// </summary>
        internal static List<TrajectoryPoint> FramesPastSectionEnd(
            List<TrackSection> trackSections, int sectionIdx, TrajectoryPoint last, double playbackUT)
        {
            if (playbackUT <= last.ut)
                return null;
            double endUT = trackSections[sectionIdx].endUT;
            List<TrajectoryPoint> past = null;
            TrajectoryPoint reached = last;
            if (sectionIdx == trackSections.Count - 1)
                return TryGoOnToTheRecordingsEnd(trackSections, last, endUT, out TrajectoryPoint atEnd)
                    ? new List<TrajectoryPoint> { atEnd } : null;
            for (int i = sectionIdx + 1; i < trackSections.Count; i++)
            {
                TrackSection next = trackSections[i];
                if (next.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    if (!IsSurfaceSection(trackSections[sectionIdx])
                        && TryGoOnAlongNextOrbit(next, endUT, reached, out TrajectoryPoint onOrbit))
                        (past ?? (past = new List<TrajectoryPoint>())).Add(onOrbit);
                    return past;
                }

                List<TrajectoryPoint> frames = GetAbsolutePlaybackFrameList(next);
                if (frames == null)
                    return past;
                for (int k = 0; k < frames.Count; k++)
                {
                    TrajectoryPoint candidate = frames[k];
                    if (!string.Equals(candidate.bodyName, last.bodyName, StringComparison.Ordinal))
                        return past;
                    if (!(candidate.ut > reached.ut + 1e-6))
                        continue;
                    (past ?? (past = new List<TrajectoryPoint>())).Add(candidate);
                    reached = candidate;
                    if (candidate.ut >= endUT)
                        return past;
                }
            }
            return past;
        }

        // A landed ship stands where it was recorded; the orbit of one is a path through the ground.
        private static bool IsSurfaceSection(TrackSection section)
            => section.environment == SegmentEnvironment.SurfaceMobile
                || section.environment == SegmentEnvironment.SurfaceStationary;

        /// <summary>
        /// Where a ship in space is at the end of its recording, the recorder having taken its last sample up to a sample
        /// interval before it: on along the orbit it coasted in on, else along its own last stretch
        /// (<see cref="DebrisRelativePlaybackPolicy.TryCarryOn"/>). In the air or on the ground the last sample holds: a
        /// straight way down could end under the ground.
        /// </summary>
        private static bool TryGoOnToTheRecordingsEnd(
            List<TrackSection> trackSections, TrajectoryPoint last, double endUT, out TrajectoryPoint point)
        {
            point = last;
            int own = trackSections.Count - 1;
            if (trackSections[own].environment != SegmentEnvironment.ExoBallistic
                && trackSections[own].environment != SegmentEnvironment.ExoPropulsive)
                return false;
            var flown = new List<TrajectoryPoint>();
            bool coasts = true;
            for (int i = own; i >= 0; i--)
            {
                TrackSection section = trackSections[i];
                if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    if (coasts && TryGoOnAlongOrbit(section.recordedCheckpoints ?? section.checkpoints, endUT, last, PlaybackBodyRotation, out point))
                        return true;
                    break;
                }
                List<TrajectoryPoint> frames = GetAbsolutePlaybackFrameList(section);
                if (frames == null)
                    break;
                coasts &= section.environment == SegmentEnvironment.ExoBallistic;
                for (int k = frames.Count - 1; k >= 0 && !HasStretch(flown); k--)
                    if (flown.Count == 0 || frames[k].ut < flown[0].ut)
                        flown.Insert(0, frames[k]);
                if (!coasts && HasStretch(flown))
                    break;
            }
            return DebrisRelativePlaybackPolicy.TryCarryOn(flown, endUT, out point);
        }

        private static bool HasStretch(List<TrajectoryPoint> samples)
            => samples.Count > 1
                && samples[samples.Count - 1].ut - samples[0].ut >= DebrisRelativePlaybackPolicy.CarryOnMinBaselineSeconds;

        private static bool TryGoOnAlongNextOrbit(
            TrackSection checkpoint, double sectionEndUT, TrajectoryPoint last, out TrajectoryPoint point)
            => TryGoOnAlongOrbit(checkpoint.recordedCheckpoints ?? checkpoint.checkpoints, Math.Max(sectionEndUT, checkpoint.startUT), last,
                PlaybackBodyRotation, out point);

        // The last sample moved over the ground as the recorded orbit moves from the sample's time to the given instant.
        // Only the way it goes is read from the orbit: the samples of a piece turned with its
        // planet are longitudes of their own, so a place read off the orbit can be thousands of km from them.
        internal static bool TryGoOnAlongOrbit(
            List<OrbitSegment> orbits, double ut, TrajectoryPoint last, Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> bodies,
            out TrajectoryPoint point)
        {
            point = last;
            if (!(ut > last.ut + 1e-6) || ut - last.ut >= UnrecordedCoastBridge.MinHoleSeconds
                || !TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(orbits, last.ut, bodies,
                    out string fromBody, out double fromLat, out double fromLon, out double fromAlt)
                || !TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(orbits, ut, bodies,
                    out string toBody, out double toLat, out double toLon, out double toAlt)
                || !string.Equals(fromBody, last.bodyName, StringComparison.Ordinal)
                || !string.Equals(toBody, last.bodyName, StringComparison.Ordinal))
                return false;
            double turned = (toLon - fromLon) % 360.0;
            point.ut = ut;
            point.latitude += toLat - fromLat;
            point.longitude += turned > 180.0 ? turned - 360.0 : turned < -180.0 ? turned + 360.0 : turned;
            point.altitude += toAlt - fromAlt;
            return true;
        }

        private static TrajectoryMath.BoundaryFrame.BodyRotation? PlaybackBodyRotation(string bodyName)
        {
            CelestialBody body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), bodyName);
            return object.ReferenceEquals(body, null)
                ? (TrajectoryMath.BoundaryFrame.BodyRotation?)null
                : Parsek.Rendering.AnchorPropagator.ReadBodyRotationCore(body);
        }

        internal static bool TryFindAdjacentAbsolutePlaybackFrame(
            List<TrackSection> trackSections,
            int adjacentIdx,
            bool searchForward,
            double requireBeforeUT,
            double requireAfterUT,
            string bodyName,
            out TrajectoryPoint frame)
        {
            frame = default(TrajectoryPoint);
            if (trackSections == null
                || adjacentIdx < 0
                || adjacentIdx >= trackSections.Count)
            {
                return false;
            }

            List<TrajectoryPoint> adjacentFrames =
                GetAbsolutePlaybackFrameList(trackSections[adjacentIdx]);
            if (adjacentFrames == null || adjacentFrames.Count == 0)
                return false;

            if (searchForward)
            {
                for (int i = 0; i < adjacentFrames.Count; i++)
                {
                    TrajectoryPoint candidate = adjacentFrames[i];
                    if (IsEligibleBoundaryBridgeFrame(
                            candidate,
                            requireBeforeUT,
                            requireAfterUT,
                            bodyName))
                    {
                        frame = candidate;
                        return true;
                    }
                }
            }
            else
            {
                for (int i = adjacentFrames.Count - 1; i >= 0; i--)
                {
                    TrajectoryPoint candidate = adjacentFrames[i];
                    if (IsEligibleBoundaryBridgeFrame(
                            candidate,
                            requireBeforeUT,
                            requireAfterUT,
                            bodyName))
                    {
                        frame = candidate;
                        return true;
                    }
                }
            }

            return false;
        }

        internal static List<TrajectoryPoint> GetAbsolutePlaybackFrameList(TrackSection section)
        {
            if (section.referenceFrame == ReferenceFrame.Absolute)
                return section.frames;
            if (section.referenceFrame == ReferenceFrame.Relative)
                return section.bodyFixedFrames;
            return null;
        }

        internal static bool IsEligibleBoundaryBridgeFrame(
            TrajectoryPoint candidate,
            double requireBeforeUT,
            double requireAfterUT,
            string bodyName)
        {
            const double epsilonSeconds = 1e-6;
            if (!double.IsNaN(requireBeforeUT)
                && !(candidate.ut + epsilonSeconds < requireBeforeUT))
            {
                return false;
            }

            if (!double.IsNaN(requireAfterUT)
                && !(candidate.ut > requireAfterUT + epsilonSeconds))
            {
                return false;
            }

            return string.IsNullOrEmpty(bodyName)
                || string.IsNullOrEmpty(candidate.bodyName)
                || string.Equals(candidate.bodyName, bodyName, StringComparison.Ordinal);
        }

        internal bool TryResolvePointWorldPosition(
            List<TrajectoryPoint> points,
            ref int cachedIndex,
            double targetUT,
            out Vector3d worldPos,
            List<TrackSection> flatPointSections = null,
            CoastArcScope coastScope = default(CoastArcScope))
        {
            worldPos = Vector3d.zero;
            if (points == null || points.Count == 0)
                return false;

            TrajectoryPoint before;
            TrajectoryPoint after;
            float t;
            if (points.Count == 1)
            {
                before = points[0];
                after = points[0];
                if (flatPointSections != null
                    && !TryDispatchFlatPointEndpoints(
                        flatPointSections, ref before, ref after, targetUT, null, "world-resolve-flat-points"))
                {
                    return false;
                }
                return TryResolveTrajectoryPointWorldPosition(before, out worldPos);
            }

            bool hasSegment = TrajectoryMath.InterpolatePoints(
                points, ref cachedIndex, targetUT, out before, out after, out t);
            if (!hasSegment)
                after = before;
            if (flatPointSections != null
                && !TryDispatchFlatPointEndpoints(
                    flatPointSections, ref before, ref after, targetUT, null, "world-resolve-flat-points"))
            {
                return false;
            }
            if (!hasSegment)
            {
                return points != null
                    && points.Count > 0
                    && TryResolveTrajectoryPointWorldPosition(before, out worldPos);
            }

            if (t == 0f && before.ut == after.ut)
                return TryResolveTrajectoryPointWorldPosition(before, out worldPos);

            List<CelestialBody> bodies = ParsekFlight.PlaybackBodies();
            CelestialBody bodyBefore = FindBodyByNameOrNull(bodies, before.bodyName);
            CelestialBody bodyAfter = FindBodyByNameOrNull(bodies, after.bodyName);
            if (bodyBefore == null || bodyAfter == null)
                return false;

            Vector3d posBefore = bodyBefore.GetWorldSurfacePosition(
                before.latitude, before.longitude, before.altitude);
            Vector3d posAfter = bodyAfter.GetWorldSurfacePosition(
                after.latitude, after.longitude, after.altitude);

            worldPos = Vector3d.Lerp(posBefore, posAfter, t);
            // The curve InterpolateAndPosition draws on the same pair.
            if (coastScope.HasCurve && ReferenceEquals(bodyBefore, bodyAfter)
                && IsCoastArcPair(coastScope, cachedIndex, before, after, bodyBefore, out CoastArcKick kick)
                && CoastArc.TryEvaluate(posBefore, posAfter, after.ut - before.ut, t,
                    ParsekFlight.ReadCoastArcBody(bodyBefore), kick, out Vector3d arcPosition))
                worldPos = arcPosition;
            if (double.IsNaN(worldPos.x) || double.IsNaN(worldPos.y) || double.IsNaN(worldPos.z))
                worldPos = posBefore;
            return true;
        }

        bool TryResolveTrajectoryPointWorldPosition(TrajectoryPoint point, out Vector3d worldPos)
        {
            worldPos = Vector3d.zero;
            CelestialBody body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), point.bodyName);
            if (body == null)
                return false;

            worldPos = body.GetWorldSurfacePosition(
                point.latitude, point.longitude, point.altitude);
            return true;
        }

        bool TryResolveRelativeWorldPosition(
            List<TrajectoryPoint> frames,
            double targetUT,
            RelativeSectionPlaybackTarget target,
            int recordingFormatVersion,
            out Vector3d worldPos,
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            worldPos = Vector3d.zero;
            if (!TrySelectRelativeOffset(frames, targetUT, out double dx, out double dy, out double dz))
                return false;
            return TryResolveRelativeOffsetWorldPosition(
                dx,
                dy,
                dz,
                target,
                targetUT,
                recordingFormatVersion,
                out worldPos,
                turnBack);
        }

        /// <summary>
        /// The anchor-local offset of RELATIVE <paramref name="frames"/> at
        /// <paramref name="targetUT"/>: interpolated inside the samples, held at the first or
        /// last one outside them. The caller applies it to the pose the anchor has at
        /// <paramref name="targetUT"/>, never at the UT of the held sample.
        /// </summary>
        internal static bool TrySelectRelativeOffset(
            List<TrajectoryPoint> frames,
            double targetUT,
            out double dx,
            out double dy,
            out double dz)
        {
            dx = dy = dz = 0.0;
            if (frames == null || frames.Count == 0)
                return false;

            int cachedIndex = 0;
            int indexBefore = frames.Count < 2
                ? -1
                : TrajectoryMath.FindWaypointIndex(frames, ref cachedIndex, targetUT);
            TrajectoryPoint before = frames[indexBefore < 0 ? 0 : indexBefore];
            TrajectoryPoint after = indexBefore < 0 ? before : frames[indexBefore + 1];
            double segmentDuration = after.ut - before.ut;
            float t = segmentDuration <= 0.0001
                ? 0f
                : Mathf.Clamp01((float)((targetUT - before.ut) / segmentDuration));

            dx = before.latitude + (after.latitude - before.latitude) * t;
            dy = before.longitude + (after.longitude - before.longitude) * t;
            dz = before.altitude + (after.altitude - before.altitude) * t;
            return true;
        }

        bool TryResolveRelativeOffsetWorldPosition(
            double dx,
            double dy,
            double dz,
            RelativeSectionPlaybackTarget target,
            double targetUT,
            int recordingFormatVersion,
            out Vector3d worldPos,
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            worldPos = Vector3d.zero;
            ParsekFlight.RelativeAnchorPose anchorPose;
            if (!TryResolveRecordedRelativeAnchorPose(
                    target.RecordingId,
                    target.AnchorRecordingId,
                    target.SectionIndex,
                    targetUT,
                    out anchorPose,
                    out RelativeAnchorResolveFailure failure,
                    turnBack))
            {
                string reason = RelativeAnchorResolveFailure.ReasonOrFallback(
                    failure,
                    "anchor-pose-unresolved");
                GhostRenderTrace.EmitRelativeResolver(
                    target.RecordingId,
                    -1,
                    Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                    targetUT,
                    "recorded-relative-offset",
                    reason,
                    0u,
                    target.AnchorRecordingId,
                    success: false,
                    fromRecordedTrajectory: true,
                    anchorPosition: Vector3d.zero,
                    anchorRotation: Quaternion.identity,
                    localOffset: new Vector3d(dx, dy, dz),
                    outputPosition: Vector3d.zero);
                return false;
            }

            worldPos = TrajectoryMath.ResolveRelativePlaybackPosition(
                anchorPose.worldPos,
                anchorPose.worldRotation,
                dx,
                dy,
                dz);
            if (double.IsNaN(worldPos.x) || double.IsNaN(worldPos.y) || double.IsNaN(worldPos.z))
                worldPos = anchorPose.worldPos;
            GhostRenderTrace.EmitRelativeResolver(
                target.RecordingId,
                -1,
                Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                targetUT,
                "recorded-relative-offset",
                "resolved",
                0u,
                target.AnchorRecordingId,
                success: true,
                fromRecordedTrajectory: anchorPose.fromRecordedTrajectory,
                anchorPosition: anchorPose.worldPos,
                anchorRotation: anchorPose.worldRotation,
                localOffset: new Vector3d(dx, dy, dz),
                outputPosition: worldPos);
            return true;
        }

        bool TryResolveSurfaceWorldPosition(SurfacePosition surfacePos, out Vector3d worldPos)
        {
            worldPos = Vector3d.zero;
            CelestialBody body = FindBodyByNameOrNull(FlightGlobals.Bodies, surfacePos.body);
            if (body == null)
                return false;

            worldPos = body.GetWorldSurfacePosition(
                surfacePos.latitude, surfacePos.longitude, surfacePos.altitude);
            return true;
        }
    }
}
