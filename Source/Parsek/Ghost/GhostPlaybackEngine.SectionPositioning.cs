using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // Relative-section, body-fixed and orbit-tail positioning, and parent-anchored debris coverage retirement.
    internal partial class GhostPlaybackEngine
    {
        internal static bool TryGetRelativeSectionAtUT(
            IPlaybackTrajectory traj,
            double playbackUT,
            out RelativeSectionPlaybackTarget target,
            bool shadowSections = false)
        {
            target = default;
            if (traj?.TrackSections == null || traj.TrackSections.Count == 0)
                return false;

            int sectionIdx = DrawnSectionIndex(traj, playbackUT, shadowSections);
            if (sectionIdx < 0)
                return false;

            TrackSection section = traj.TrackSections[sectionIdx];
            if (section.referenceFrame != ReferenceFrame.Relative)
                return false;

            target = new RelativeSectionPlaybackTarget(
                traj.RecordingId,
                sectionIdx,
                section);

            // A foreign-anchored section names its station by pid alone (no recording of the
            // tree is that vessel), so a missing anchor recording id is its shape, not a defect.
            if (!target.HasAnchorRecordingId && !IsForeignAnchoredRelativeDraw(traj, section))
            {
                string key =
                    "relative-section-missing-anchor-recording-id|" +
                    (traj.RecordingId ?? "(none)") + "|" +
                    sectionIdx.ToString(CultureInfo.InvariantCulture);
                ParsekLog.WarnRateLimited(
                    "Engine",
                    key,
                    $"RELATIVE section missing anchorRecordingId: " +
                    $"recordingId={traj.RecordingId ?? "(none)"} " +
                    $"sectionIndex={sectionIdx} " +
                    $"sectionUT=[{section.startUT.ToString("F2", CultureInfo.InvariantCulture)}," +
                    $"{section.endUT.ToString("F2", CultureInfo.InvariantCulture)}]",
                    10.0);
            }
            return true;
        }

        /// <summary>The section that draws <paramref name="playbackUT"/>
        /// (<see cref="StationLeaveBlend.DrawnSectionAt"/>); a parent-anchored recording keeps its own coverage
        /// contract and reads the one recorded there, and so does a ship laps away from its start station
        /// (<see cref="LoopTurnBack.ShadowSections"/>), which is on its own path on both sides too. Pure.</summary>
        internal static int DrawnSectionIndex(IPlaybackTrajectory traj, double playbackUT, bool shadowSections)
            => shadowSections || traj.ParentAnchorRecordingId != null
                ? TrajectoryMath.FindTrackSectionForUT(traj.TrackSections, playbackUT)
                : StationLeaveBlend.DrawnSectionAt(traj.TrackSections, playbackUT);

        internal static bool ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
            IPlaybackTrajectory traj,
            double playbackUT)
        {
            return ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, playbackUT, out _);
        }

        internal static bool ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
            IPlaybackTrajectory traj,
            double playbackUT,
            out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            if (!ShouldApplyOrdinaryParentAnchoredDebrisCoveragePolicy(traj, playbackUT))
            {
                diagnostic = default;
                return false;
            }

            return DebrisRelativePlaybackPolicy.ShouldRetireOutsideAuthoredRelativeCoverage(
                    traj, playbackUT, out diagnostic)
                && !TryCoverSectionMiss(traj, playbackUT, ref diagnostic);
        }

        /// <summary>
        /// Owner rulings Q1a / Q2: past the last track section the recording's own predicted
        /// tail is authored coverage, so a miss there is not a retirement. True (and the
        /// diagnostic renamed <see cref="DebrisRelativePlaybackPolicy.CoveredByPredictedTailReason"/>)
        /// only when no section covers the UT and <see cref="IsInAcceptedPredictedTail"/> does.
        /// A coast bridge over an unrecorded hole between two sections answers the same way: the
        /// positioner draws the ghost on it there, and the map draws its orbit. So does an orbit of
        /// a launch that is aimed anew: what flies it may have come off a carrier.
        /// </summary>
        private static bool TryCoverSectionMiss(
            IPlaybackTrajectory traj,
            double playbackUT,
            ref DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            if (!DebrisRelativePlaybackPolicy.IsSectionMissAPredictedTailMayCover(diagnostic))
                return false;
            if (traj is Reaim.ReaimedTrajectory && TrajectoryMath.FindOrbitSegmentIndex(traj.OrbitSegments, playbackUT) >= 0)
            {
                diagnostic.Reason = DebrisRelativePlaybackPolicy.CoveredByLaunchOrbitReason;
                return true;
            }
            if (IsInAcceptedPredictedTail(traj, playbackUT))
            {
                diagnostic.Reason = DebrisRelativePlaybackPolicy.CoveredByPredictedTailReason;
                return true;
            }
            if (CoastBridgePlayback.TryGetBridgeAtUT(traj, playbackUT, out OrbitSegment _, out int _))
            {
                diagnostic.Reason = DebrisRelativePlaybackPolicy.CoveredByCoastBridgeReason;
                return true;
            }
            return false;
        }

        /// <summary>
        /// True when <paramref name="playbackUT"/> lies past the recording's last track section
        /// and the orbit-tail dispatch draws the recording's own PREDICTED tail there: inside a
        /// predicted segment, in the short bridged gap before the first one, or sliding to it
        /// (owner ruling L5) from a last point a section places. It reads the same finders as
        /// the dispatch (<see cref="ShouldUseOrbitTailPlayback"/>,
        /// <c>IGhostPositioner.PositionFromOrbit</c>), so a UT accepted here is never positioned
        /// from flat points. False before and between sections, past the end of the tail, and on
        /// a segment that is not predicted. Pure.
        /// </summary>
        internal static bool IsInAcceptedPredictedTail(
            IPlaybackTrajectory traj, double playbackUT)
        {
            if (traj?.OrbitSegments == null
                || traj.OrbitSegments.Count == 0
                || !(playbackUT > DebrisRelativePlaybackPolicy.ResolveTrackSectionsEndUT(traj)))
            {
                return false;
            }

            if (traj.Points == null || traj.Points.Count == 0)
            {
                // No points: the dispatch falls to the segment holding the UT, behind a
                // surface pose when there is one.
                if (traj.SurfacePos.HasValue)
                    return false;
                int index = FindOrbitSegmentIndexHoldingUT(traj.OrbitSegments, playbackUT);
                return index >= 0
                    && traj.OrbitSegments[index].isPredicted
                    && TrajectoryMath.HasUsableOrbitSegmentElements(traj.OrbitSegments[index]);
            }

            if (TryFindOrbitTailPlaybackSegment(traj, playbackUT, out OrbitSegment segment, out _))
                return segment.isPredicted;

            // The slide starts at the last flat point, so its frame must be known: a point no
            // section holds may be an anchor-local offset.
            return TryFindPredictedOrbitTailSlide(traj, playbackUT, out _, out _, out double lastPointUT)
                && TrajectoryMath.FindTrackSectionForUT(traj.TrackSections, lastPointUT) >= 0;
        }

        // Same rule as the raw-segment fallback in IGhostPositioner.PositionFromOrbit: the first
        // segment in list order that holds the UT, the last one with an inclusive end.
        private static int FindOrbitSegmentIndexHoldingUT(
            List<OrbitSegment> segments, double playbackUT)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                bool inRange = i == segments.Count - 1
                    ? playbackUT >= segments[i].startUT && playbackUT <= segments[i].endUT
                    : playbackUT >= segments[i].startUT && playbackUT < segments[i].endUT;
                if (inRange)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// One line per recording per 5 s while a parent-anchored ghost is drawn on its
        /// predicted tail past its last section (the frames the section coverage alone would
        /// hide). Called after the frame's activation, so <c>active</c> is what is on screen.
        /// </summary>
        private static void LogParentAnchoredPredictedTailDrawn(
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT)
        {
            if (!ParsekLog.IsVerboseEnabled
                || !IsParentAnchoredBodyFixedPrimaryCandidate(traj)
                || !IsInAcceptedPredictedTail(traj, playbackUT))
            {
                return;
            }

            ParsekLog.VerboseRateLimited(
                "Anchor",
                "parent-anchored-predicted-tail|" + (traj.RecordingId ?? "(none)") + "|"
                + index.ToString(CultureInfo.InvariantCulture),
                BuildParentAnchoredPredictedTailDrawnMessage(
                    index, traj, playbackUT,
                    !ReferenceEquals(state?.ghost, null) && IsGhostRootActive(state.ghost)),
                5.0);
        }

        internal static string BuildParentAnchoredPredictedTailDrawnMessage(
            int index, IPlaybackTrajectory traj, double playbackUT, bool active)
        {
            return "parent-anchored predicted tail: "
                + "recording=#" + index.ToString(CultureInfo.InvariantCulture)
                + " vessel=\"" + (traj?.VesselName ?? "(unknown)") + "\""
                + " recordingId=" + (traj?.RecordingId ?? "(none)")
                + " active=" + (active ? "T" : "F")
                + " playbackUT=" + playbackUT.ToString("F2", CultureInfo.InvariantCulture)
                + " sectionsEndUT=" + DebrisRelativePlaybackPolicy.ResolveTrackSectionsEndUT(traj)
                    .ToString("F2", CultureInfo.InvariantCulture)
                + " endUT=" + (traj != null ? traj.EndUT : double.NaN)
                    .ToString("F2", CultureInfo.InvariantCulture);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsGhostRootActive(GameObject ghost)
        {
            return ghost != null && ghost.activeSelf;
        }

        internal static bool ShouldApplyOrdinaryParentAnchoredDebrisCoveragePolicy(
            IPlaybackTrajectory traj,
            double playbackUT)
        {
            return DebrisRelativePlaybackPolicy.ShouldRetireOnRecordedParentAnchorMiss(traj)
                && traj.LoopAnchorVesselId == 0u
                && !ShouldUseLoopAnchoredDebrisChain(traj, playbackUT);
        }

        internal static bool ShouldSkipRecordedRelativeResolverForAuthoredFrameGap(
            IPlaybackTrajectory traj,
            double playbackUT,
            out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            if (!ShouldApplyOrdinaryParentAnchoredDebrisCoveragePolicy(traj, playbackUT))
            {
                diagnostic = default;
                return false;
            }

            return DebrisRelativePlaybackPolicy.ShouldSkipRecordedRelativeResolverForAuthoredFrameGap(
                    traj,
                    playbackUT,
                    out diagnostic)
                && !TryCoverSectionMiss(traj, playbackUT, ref diagnostic);
        }

        private bool TryPositionRelativeSectionAtPlaybackUT(
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT,
            bool suppressFx,
            out bool usedBodyFixedPrimary)
        {
            usedBodyFixedPrimary = false;
            // Parent-anchored gate is now `ParentAnchorRecordingId != null` alone.
            // Both genuine debris (IsDebris=true) and controlled-decoupled children
            // (IsDebris=false) take this path while inside a Relative section against
            // their parent. Post-window Absolute sections bypass this method entirely
            // through TryGetRelativeSectionAtUT returning false for non-Relative
            // sections (see plan section 7).
            bool parentAnchored = IsParentAnchoredBodyFixedPrimaryCandidate(traj);
            bool loopAnchoredDebrisChain = parentAnchored
                && ShouldUseLoopAnchoredDebrisChain(traj, playbackUT);
            DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic = default;
            if (!loopAnchoredDebrisChain
                && ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                    traj,
                    playbackUT,
                    out diagnostic))
            {
                MarkParentAnchoredDebrisCoverageRetired(
                    index,
                    traj,
                    state,
                    playbackUT,
                    "GhostPlaybackEngine.TryPositionRelativeSectionAtPlaybackUT",
                    diagnostic);
                return true;
            }

            // A station-locked loop's docking ship on a hand-over or final frame: drawn against the
            // live station (looped station dock step 5), from its approach section's start to the
            // dock, also past the section's end (a section may end up to 1 s before the dock).
            if (!parentAnchored
                && stationApproachDrawActive
                && stationApproachDrawIndex == index
                && stationApproachDrawFrame.IsReanchored
                && TryResolveStationApproachTarget(
                    traj, stationApproachDrawFrame, playbackUT, stationApproachDrawStationLost, out _))
                return TryPositionReanchoredStationApproach(
                    index, traj, state, playbackUT, suppressFx, out usedBodyFixedPrimary);
            if (!parentAnchored
                && stationApproachDrawActive
                && stationApproachDrawIndex == index
                && TryResolveStationApproachTarget(
                    traj, stationApproachDrawFrame, playbackUT, stationApproachDrawStationLost,
                    out RelativeSectionPlaybackTarget approachTarget)
                && TryPositionStationApproachSection(index, traj, state, approachTarget))
            {
                usedBodyFixedPrimary = true;
                return true;
            }

            if (!TryGetRelativeSectionAtUT(traj, playbackUT, out RelativeSectionPlaybackTarget target,
                    state != null && state.shadowSections))
                return !parentAnchored && TryPositionBesideLeftStation(index, traj, state, playbackUT, suppressFx);

            if (parentAnchored
                && !loopAnchoredDebrisChain
                && TryPositionBodyFixedPrimary(
                    index,
                    traj,
                    state,
                    playbackUT,
                    "relative-section-direct"))
            {
                usedBodyFixedPrimary = true;
                return true;
            }
            // A section the recorder anchored to a live vessel outside the tree (another
            // mission's station) names no recording to resolve against, so its body-fixed
            // frames are the playback surface: the same samples an Absolute approach holds.
            // Where its own shadow stops short of its end, the next foreign section's shadow
            // (which starts at that sample) carries the UT (ResolveForeignAnchoredShadowSectionIndex).
            if (!parentAnchored
                && IsForeignAnchoredRelativeDraw(traj, target.Section)
                && TryPositionBodyFixedPrimary(
                    index,
                    traj,
                    state,
                    playbackUT,
                    "foreign-anchor-body-fixed",
                    ResolveForeignAnchoredShadowSectionIndex(traj, target.SectionIndex, playbackUT)))
            {
                usedBodyFixedPrimary = true;
                return true;
            }
            // Laps after the undock the real start station is somewhere else (LoopTurnBack.ShadowSections).
            if (!parentAnchored
                && state != null && state.shadowSections
                && TryPositionBodyFixedPrimary(
                    index, traj, state, playbackUT, "circled-away-from-start"))
            {
                usedBodyFixedPrimary = true;
                return true;
            }
            if (parentAnchored && !loopAnchoredDebrisChain)
            {
                diagnostic.Reason = "body-fixed-primary-position-failed";
                MarkParentAnchoredDebrisCoverageRetired(
                    index,
                    traj,
                    state,
                    playbackUT,
                    "GhostPlaybackEngine.TryPositionRelativeSectionAtPlaybackUT",
                    diagnostic);
                return true;
            }

            positioner.InterpolateAndPositionRelative(
                index, traj, state, playbackUT, suppressFx, target);
            // Body-fixed fallback when the relative anchor could not resolve (see the matching block
            // in PositionLoopAtPlaybackUT). Fires for parent-anchored loop-chain debris AND for a
            // top-level vessel whose active section is Relative against a sibling that ended early
            // (e.g. an upper stage recorded relative to a probe that crashed). TryPositionBodyFixedPrimary
            // is self-gating (Relative section + covering body-fixed frames), so it is inert otherwise.
            if (state != null
                && state.anchorRetiredThisFrame
                && TryPositionBodyFixedPrimary(
                    index,
                    traj,
                    state,
                    playbackUT,
                    "relative-section-anchor-retired-fallback"))
            {
                usedBodyFixedPrimary = true;
            }
            return true;
        }

        /// <summary>
        /// Draws a ship beside the live station it leaves where its recording holds that stretch the wrong
        /// way round (<see cref="StationLeaveInversion"/>). False when it does not, the station is not in the
        /// world, or the loop reads the ship's own samples (<see cref="LoopTurnBack.ShadowSections"/>): the
        /// caller then draws the ship as recorded.
        /// </summary>
        private bool TryPositionBesideLeftStation(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, bool suppressFx)
        {
            if (state == null || state.shadowSections || !(positioner is IStationLeavePositioner leaving)
                || !leaving.TryGetStationLeaveSection(traj, playbackUT, out int sectionIndex, out TrackSection section))
                return false;
            positioner.InterpolateAndPositionRelative(index, traj, state, playbackUT, suppressFx,
                new RelativeSectionPlaybackTarget(traj.RecordingId, sectionIndex, section));
            bool placed = !state.anchorRetiredThisFrame;
            state.anchorRetiredThisFrame = false;
            return placed;
        }

        /// <summary>
        /// True when the non-loop engine draws this Relative section from its body-fixed frames
        /// because it is foreign-anchored (<see cref="ForeignAnchorSection.IsForeignAnchored"/>):
        /// pid only, no anchor recording, and the trajectory carries no whole-recording live loop
        /// anchor (whose pid-only sections keep the loop contract).
        /// </summary>
        internal static bool IsForeignAnchoredRelativeDraw(IPlaybackTrajectory traj, TrackSection section)
        {
            return traj != null
                && ForeignAnchorSection.IsForeignAnchored(section, traj.LoopAnchorVesselId);
        }

        /// <summary>
        /// The section whose body-fixed shadow draws a foreign-anchored Relative section at
        /// <paramref name="playbackUT"/>: <paramref name="sectionIndex"/> itself when its shadow
        /// covers the UT, else the neighbouring foreign-anchored section on the same station
        /// whose shadow does (the recorder starts a section's samples at the previous one's last
        /// sample, which can lie before the section's start: LSD-1's carrier ends section 16's
        /// shadow 0.12 s before section 17 starts, right before the meeting). Otherwise
        /// <paramref name="sectionIndex"/> (the draw then fails as before). Pure.
        /// </summary>
        internal static int ResolveForeignAnchoredShadowSectionIndex(
            IPlaybackTrajectory traj, int sectionIndex, double playbackUT)
        {
            List<TrackSection> sections = traj?.TrackSections;
            if (sections == null || sectionIndex < 0 || sectionIndex >= sections.Count)
                return sectionIndex;
            TrackSection own = sections[sectionIndex];
            if (ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(own, playbackUT, out _, out _))
                return sectionIndex;
            for (int step = -1; step <= 1; step += 2)
            {
                int n = sectionIndex + step;
                if (n < 0 || n >= sections.Count)
                    continue;
                TrackSection neighbour = sections[n];
                if (neighbour.anchorVesselId == own.anchorVesselId
                    && IsForeignAnchoredRelativeDraw(traj, neighbour)
                    && ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(neighbour, playbackUT, out _, out _))
                    return n;
            }
            return sectionIndex;
        }

        private bool TryPositionBodyFixedPrimary(
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT,
            string phase,
            int explicitSectionIndex = -1)
        {
            if (positioner == null || traj == null || state?.ghost == null)
                return false;

            // The active Relative section determines which bodyFixedFrames list
            // we lerp through. Other reference frames have no body-fixed contract
            // (Absolute sections already render world positions; Orbital
            // checkpoints are computed from orbit state). A caller that already
            // picked the section (the foreign-anchored shadow) passes it.
            int sectionIndex = explicitSectionIndex >= 0
                && traj.TrackSections != null && explicitSectionIndex < traj.TrackSections.Count
                ? explicitSectionIndex
                : TrajectoryMath.FindTrackSectionForUT(traj.TrackSections, playbackUT);
            if (sectionIndex < 0)
                return false;
            TrackSection section = traj.TrackSections[sectionIndex];
            // Past the section's last sample or before its first, the positioner draws the edge seam.
            if (!ParsekFlight.BodyFixedPrimaryCoversPlaybackUT(
                    section, playbackUT, out _, out _)
                && !DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam(
                    traj.TrackSections, sectionIndex, playbackUT, out _, out _, out _, out _))
            {
                return false;
            }

            var target = new RelativeSectionPlaybackTarget(
                traj.RecordingId,
                sectionIndex,
                section);
            // Note: positioner.TryPositionFromBodyFixedPrimary calls
            // state.SetInterpolated(...) internally on success (matching the
            // existing positioner-with-state contract); engine does not need
            // to invoke it separately. anchorRetiredThisFrame is intentionally
            // NOT set so the post-position pipeline runs Activate /
            // TrackGhostAppearance for this frame -- the mesh stays visible.
            if (!positioner.TryPositionFromBodyFixedPrimary(
                    index, traj, state, playbackUT, target,
                    out double bracketBeforeUT,
                    out double bracketAfterUT))
            {
                return false;
            }

            state.anchorRetiredThisFrame = false;

            ParsekLog.VerboseRateLimited(
                "Anchor",
                $"body-fixed-primary-route-{index}",
                CultureInfo.InvariantCulture,
                $"body-fixed-primary-route: ghost #{index} \"{traj?.VesselName ?? state?.vesselName ?? "(unknown)"}\"  phase={phase ?? "(unknown)"} playbackUT={playbackUT:R} bracketBeforeUT={bracketBeforeUT:R} bracketAfterUT={bracketAfterUT:R} sectionIndex={sectionIndex} bodyFixedFrames={section.bodyFixedFrames.Count}",
                1.0);

            return true;
        }

        /// <summary>
        /// Gate for the body-fixed-primary playback route: a recording is a parent-anchored
        /// body-fixed-primary candidate when it carries a <c>ParentAnchorRecordingId</c>, REGARDLESS
        /// of <c>IsDebris</c>. Both genuine debris (IsDebris=true) and controlled-decoupled children
        /// (IsDebris=false: probes, landers, a continuing upper stage of a staged rocket) render
        /// through their own <c>bodyFixedFrames</c> first. Shared by the non-loop
        /// (<see cref="TryPositionRelativeSectionAtPlaybackUT"/>) and loop/overlap
        /// (<see cref="PositionLoopAtPlaybackUT"/>) paths so the two never diverge: the loop path
        /// used to additionally require IsDebris, which silently dropped controlled children to the
        /// plain relative resolver and retired them to a stale / garbage position whenever their
        /// transient sibling anchor (e.g. a probe that decoupled and crashed) ended before the
        /// child's own window did. Pure; unit-tested.
        /// </summary>
        internal static bool IsParentAnchoredBodyFixedPrimaryCandidate(IPlaybackTrajectory traj)
            => traj != null && !string.IsNullOrWhiteSpace(traj.ParentAnchorRecordingId);

        // KEEP debris-only: the `IsDebris` conjunct here is semantic. Loop-anchored
        // chains are debris-of-a-looped-vessel; controlled-decoupled children do
        // not participate in loop-anchored chains today (no design support for
        // re-attaching a controlled vessel as a loop anchor's payload).
        internal static bool ShouldUseLoopAnchoredDebrisChain(
            IPlaybackTrajectory traj,
            double playbackUT)
        {
            if (traj == null
                || !traj.IsDebris
                || string.IsNullOrWhiteSpace(traj.ParentAnchorRecordingId))
            {
                return false;
            }

            if (!TryFindPlaybackRecordingTree(traj, out RecordingTree tree, out _)
                || tree?.Recordings == null)
            {
                return false;
            }

            // Runs per debris ghost per frame, so the cycle guard counts hops instead of
            // allocating a visited set: a walk longer than the tree repeats a recording, and a
            // repeated one answers as it did before (no loop anchor).
            int hopsLeft = tree.Recordings.Count;
            string anchorRecordingId = traj.ParentAnchorRecordingId;
            while (!string.IsNullOrWhiteSpace(anchorRecordingId))
            {
                if (hopsLeft-- <= 0)
                    return false;
                if (!tree.Recordings.TryGetValue(anchorRecordingId, out Recording anchor)
                    || anchor == null)
                {
                    return false;
                }

                if (anchor.TrackSections == null || anchor.TrackSections.Count == 0)
                    return false;

                int sectionIndex = TrajectoryMath.FindTrackSectionForUT(anchor.TrackSections, playbackUT);
                if (sectionIndex < 0)
                    return false;

                TrackSection section = anchor.TrackSections[sectionIndex];
                if (section.referenceFrame != ReferenceFrame.Relative)
                    return false;
                if (!DebrisRelativePlaybackPolicy.RelativeFramesCoverUT(
                        anchor,
                        section,
                        playbackUT,
                        DebrisRelativeCoverageMode.RecorderPersistable))
                {
                    return false;
                }
                if (anchor.LoopAnchorVesselId != 0u)
                {
                    // Accept either: (a) section pid matches the recording's
                    // declared loop anchor (typical case), or (b) section pid
                    // is zero and the resolver will fall back to
                    // recording.LoopAnchorVesselId. Reject mid-loop pid
                    // mismatches — composing through a non-loop live PID
                    // across loop iterations is non-deterministic; body-fixed
                    // primary is the safe fallback.
                    bool sectionPidValid = section.anchorVesselId == anchor.LoopAnchorVesselId
                        || section.anchorVesselId == 0u;
                    if (!sectionPidValid)
                    {
                        LogLoopAnchorPidMismatch(
                            traj.RecordingId, anchorRecordingId, anchor.LoopAnchorVesselId,
                            section.anchorVesselId, sectionIndex, playbackUT);
                    }
                    return sectionPidValid;
                }
                if (string.IsNullOrWhiteSpace(section.anchorRecordingId))
                    return false;

                anchorRecordingId = section.anchorRecordingId;
            }

            return false;
        }

        // Its own method: a lambda in the per-frame walk above would allocate its captures on
        // every call, logged or not.
        private static void LogLoopAnchorPidMismatch(
            string recordingId,
            string anchorRecordingId,
            uint declaredLoopPid,
            uint sectionPid,
            int sectionIndex,
            double playbackUT)
        {
            ParsekLog.VerboseRateLimited("LoopAnchor",
                "loop-anchor-pid-mismatch:" + recordingId,
                () => "ShouldUseLoopAnchoredDebrisChain rejecting: mid-loop section pid mismatch"
                    + " recordingId=" + recordingId
                    + " anchorRecordingId=" + anchorRecordingId
                    + " declaredLoopPid=" + declaredLoopPid.ToString(CultureInfo.InvariantCulture)
                    + " sectionPid=" + sectionPid.ToString(CultureInfo.InvariantCulture)
                    + " sectionIndex=" + sectionIndex.ToString(CultureInfo.InvariantCulture)
                    + " ut=" + playbackUT.ToString("R", CultureInfo.InvariantCulture)
                    + "; body-fixed primary fallback");
        }

        private static bool TryFindPlaybackRecordingTree(
            IPlaybackTrajectory traj,
            out RecordingTree tree,
            out Recording recording)
        {
            tree = null;
            recording = null;
            if (traj == null || string.IsNullOrWhiteSpace(traj.RecordingId))
                return false;
            string recordingId = ShipRowId.Recorded(traj.RecordingId);

            if (PendingTreeSlot.HasPendingTree
                && TryFindRecordingInTree(PendingTreeSlot.PendingTree, recordingId, out recording))
            {
                tree = PendingTreeSlot.PendingTree;
                return true;
            }

            List<RecordingTree> committedTrees = RecordingStore.CommittedTrees;
            if (committedTrees != null)
            {
                for (int i = 0; i < committedTrees.Count; i++)
                {
                    if (TryFindRecordingInTree(committedTrees[i], recordingId, out recording))
                    {
                        tree = committedTrees[i];
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool TryFindRecordingInTree(
            RecordingTree tree,
            string recordingId,
            out Recording recording)
        {
            recording = null;
            return tree?.Recordings != null
                && !string.IsNullOrWhiteSpace(recordingId)
                && tree.Recordings.TryGetValue(recordingId, out recording)
                && recording != null;
        }

        /// <summary>
        /// Sentinel check for InterpolateAndPosition's complete-failure paths
        /// (empty points list, body-lookup miss). Both write
        /// <see cref="InterpolationResult.Zero"/> which has bodyName=null;
        /// success paths always copy bodyName from a recorded TrajectoryPoint.
        /// </summary>
        internal static bool IsInterpolationResultValid(InterpolationResult result)
        {
            return !string.IsNullOrEmpty(result.bodyName);
        }

        private bool TryRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT,
            string callsite)
        {
            if (ShouldUseLoopAnchoredDebrisChain(traj, playbackUT))
                return false;

            if (!ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                    traj,
                    playbackUT,
                    out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic))
            {
                return false;
            }

            MarkParentAnchoredDebrisCoverageRetired(
                index, traj, state, playbackUT, callsite, diagnostic);
            return true;
        }

        private bool TryHandleParentAnchoredDebrisCoverageRetired(
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT,
            double currentUT,
            float warpRate,
            string callsite,
            bool emitExitWatch,
            out bool ghostActive)
        {
            ghostActive = HasLoadedGhostVisuals(state);
            if (ShouldUseLoopAnchoredDebrisChain(traj, playbackUT))
                return false;

            if (!ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                    traj,
                    playbackUT,
                    out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic))
            {
                return false;
            }

            MarkParentAnchoredDebrisCoverageRetired(
                index, traj, state, playbackUT, callsite, diagnostic);
            if (state != null)
            {
                if (HasLoadedGhostVisuals(state))
                {
                    ApplyFrameVisuals(index, traj, state, playbackUT, warpRate,
                        skipPartEvents: true, suppressVisualFx: true,
                        allowTransientEffects: false);
                }
                ResetGhostAppearanceTracking(state);
            }

            GhostRenderTrace.EmitGuardSkip(
                traj, index, currentUT,
                "parent-anchored-debris-outside-relative-coverage playbackUT="
                + playbackUT.ToString("R", CultureInfo.InvariantCulture)
                + " coverageReason=" + (diagnostic.Reason ?? "(unknown)")
                + " callsite=" + (callsite ?? "(unknown)"));

            if (emitExitWatch && TryFindCoverageReturn(traj, playbackUT, out double returnUT))
            {
                ParsekLog.VerboseRateLimited(
                    "Engine",
                    "coverage-retired-watch-kept-" + index.ToString(CultureInfo.InvariantCulture),
                    "coverage-retired: watch kept, the path goes on in a moment for ghost #"
                    + index.ToString(CultureInfo.InvariantCulture)
                    + " \"" + (traj?.VesselName ?? state?.vesselName ?? "(unknown)") + "\" "
                    + "playbackUT=" + playbackUT.ToString("R", CultureInfo.InvariantCulture)
                    + " returnUT=" + returnUT.ToString("R", CultureInfo.InvariantCulture),
                    1.0);
            }
            else if (emitExitWatch)
            {
                OnLoopCameraAction?.Invoke(new CameraActionEvent
                {
                    Index = index,
                    Action = CameraActionType.ExitWatch,
                    Trajectory = traj,
                    Flags = default(TrajectoryPlaybackFlags)
                });
                ParsekLog.VerboseRateLimited(
                    "Engine",
                    "coverage-retired-exit-watch-" + index.ToString(CultureInfo.InvariantCulture),
                    $"coverage-retired: exiting direct debris watch for ghost #{index} " +
                    $"\"{traj?.VesselName ?? state?.vesselName ?? "(unknown)"}\" " +
                    $"playbackUT={playbackUT.ToString("R", CultureInfo.InvariantCulture)}",
                    1.0);
            }

            ghostActive = false;
            return true;
        }

        /// <summary>The longest hole in a watched ghost's path the watch stands through, in game seconds.</summary>
        internal const double WatchCoverageHoleSeconds = 3.0;

        /// <summary>
        /// Is the path drawn again within <see cref="WatchCoverageHoleSeconds"/> of
        /// <paramref name="playbackUT"/>, where it is not? It can only begin again where a section, its first
        /// body-fixed sample or an orbit segment does. A hidden ghost keeps its camera pivot, so a watch
        /// can wait there (todo WATCH-ENDS-ON-ONE-HIDDEN-FRAME). Pure.
        /// </summary>
        internal static bool TryFindCoverageReturn(IPlaybackTrajectory traj, double playbackUT, out double returnUT)
        {
            returnUT = double.PositiveInfinity;
            if (traj?.TrackSections != null)
                for (int i = 0; i < traj.TrackSections.Count; i++)
                {
                    TrackSection section = traj.TrackSections[i];
                    KeepEarlierReturn(traj, playbackUT, section.startUT, ref returnUT);
                    if (section.bodyFixedFrames != null && section.bodyFixedFrames.Count > 0)
                        KeepEarlierReturn(traj, playbackUT, section.bodyFixedFrames[0].ut, ref returnUT);
                }
            if (traj?.OrbitSegments != null)
                for (int i = 0; i < traj.OrbitSegments.Count; i++)
                    KeepEarlierReturn(traj, playbackUT, traj.OrbitSegments[i].startUT, ref returnUT);
            return !double.IsPositiveInfinity(returnUT);
        }

        private static void KeepEarlierReturn(
            IPlaybackTrajectory traj, double playbackUT, double candidateUT, ref double returnUT)
        {
            if (candidateUT > playbackUT && candidateUT <= playbackUT + WatchCoverageHoleSeconds
                && candidateUT < returnUT && candidateUT < traj.EndUT
                && !ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(traj, candidateUT))
                returnUT = candidateUT;
        }

        private void MarkParentAnchoredDebrisCoverageRetired(
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT,
            string callsite,
            DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic)
        {
            NoteCensusReason(FlightGhostCensusState.Hidden, FlightGhostCensus.ReasonCoverageRetired);
            GameObject ghost = state != null ? state.ghost : null;
            if (!ReferenceEquals(ghost, null))
                GhostPlaybackLogic.HideGhostForRetire(ghost);
            if (state != null)
            {
                state.anchorRetiredThisFrame = true;
            }

            string recordingId = traj?.RecordingId ?? "(none)";
            string key = BuildParentAnchoredDebrisCoverageRetiredKey(index, recordingId);
            // Warn (not Verbose): missing authored debris coverage is a
            // recording coverage gap, not the transient anchor-miss handled in
            // ParsekFlight.
            ParsekLog.WarnRateLimited(
                "Anchor",
                key,
                "recorded-relative-retired: " +
                "reason=parent-anchored-debris-outside-relative-coverage " +
                $"coverageReason={diagnostic.Reason ?? "(unknown)"} " +
                $"recording=#{index.ToString(CultureInfo.InvariantCulture)} " +
                $"vessel=\"{traj?.VesselName ?? state?.vesselName ?? "(unknown)"}\" " +
                $"recordingId={recordingId} " +
                $"playbackUT={playbackUT.ToString("R", CultureInfo.InvariantCulture)} " +
                $"sectionIndex={diagnostic.SectionIndex.ToString(CultureInfo.InvariantCulture)} " +
                $"sectionUT={FormatCoverageRange(diagnostic.SectionStartUT, diagnostic.SectionEndUT)} " +
                $"relativeFrames={FormatCoverageRange(diagnostic.FirstRelativeFrameUT, diagnostic.LastRelativeFrameUT)} " +
                $"bodyFixedFrames={FormatCoverageRange(diagnostic.FirstBodyFixedFrameUT, diagnostic.LastBodyFixedFrameUT)} " +
                $"anchorRec={diagnostic.AnchorRecordingId ?? "(none)"} " +
                $"callsite={callsite ?? "(unknown)"}",
                5.0);
        }

        private static string FormatCoverageRange(double startUT, double endUT)
        {
            if (double.IsNaN(startUT) || double.IsNaN(endUT))
                return "(none)";

            return "["
                + startUT.ToString("R", CultureInfo.InvariantCulture)
                + ","
                + endUT.ToString("R", CultureInfo.InvariantCulture)
                + "]";
        }

        private static string BuildParentAnchoredDebrisCoverageRetiredKey(
            int index, string recordingId)
        {
            return string.Concat(
                "parent-anchored-debris-outside-relative-coverage|",
                recordingId ?? "(none)",
                "|",
                index.ToString(CultureInfo.InvariantCulture));
        }

        private static bool ShouldExitWatchForCoverageRetiredState(
            int index,
            GhostPlaybackState state,
            FrameContext ctx)
        {
            if (ctx.protectedIndex != index)
                return false;
            if (ctx.protectedLoopCycleIndex == -1)
                return true;
            if (state == null)
                return false;
            return state.loopCycleIndex == ctx.protectedLoopCycleIndex;
        }

        private static bool ShouldExitWatchForCoverageRetiredCycle(
            int index,
            long loopCycleIndex,
            FrameContext ctx)
        {
            if (ctx.protectedIndex != index)
                return false;
            return ctx.protectedLoopCycleIndex == -1
                || loopCycleIndex == ctx.protectedLoopCycleIndex;
        }

        internal static bool ShouldPrimeSinglePointGhostFromOrbit(
            IPlaybackTrajectory traj, double playbackUT)
        {
            return traj?.Points != null
                && traj.Points.Count == 1
                && ShouldUseOrbitTailPlayback(traj, playbackUT);
        }

        internal static bool ShouldUseOrbitTailPlayback(
            IPlaybackTrajectory traj, double playbackUT)
        {
            return TryFindOrbitTailPlaybackSegment(traj, playbackUT, out _, out _)
                || TryFindPredictedOrbitTailSlide(traj, playbackUT, out _, out _, out _);
        }

        /// <summary>
        /// Owner ruling L5: when the predicted tail starts more than
        /// <see cref="PredictedOrbitTailBridgeMaxGapSeconds"/> after the last recorded point, a
        /// UT inside that gap slides the ghost from the last recorded point to the start of the
        /// predicted path (it is not bridged: the predicted orbit may be a later, post-burn one
        /// and is never run backwards into the gap). True when <paramref name="playbackUT"/> is
        /// inside such a gap, no segment covers it, the first usable segment after the last
        /// point is predicted, and the last point can anchor a slide
        /// (<see cref="GhostPlaybackLogic.TryGetTailSlideAnchorPoints"/>). Pure.
        /// </summary>
        internal static bool TryFindPredictedOrbitTailSlide(
            IPlaybackTrajectory traj,
            double playbackUT,
            out OrbitSegment segment,
            out int segmentIndex,
            out double lastPointUT)
        {
            segment = default(OrbitSegment);
            segmentIndex = -1;
            lastPointUT = double.NaN;
            if (traj?.Points == null
                || traj.Points.Count == 0
                || traj.OrbitSegments == null
                || traj.OrbitSegments.Count == 0
                || double.IsNaN(playbackUT)
                || double.IsInfinity(playbackUT))
            {
                return false;
            }

            double lastUT = traj.Points[traj.Points.Count - 1].ut;
            if (playbackUT <= lastUT + 1e-6)
                return false;

            int firstAfter = -1;
            for (int i = 0; i < traj.OrbitSegments.Count; i++)
            {
                OrbitSegment candidate = traj.OrbitSegments[i];
                if (!TrajectoryMath.HasUsableOrbitSegmentElements(candidate))
                    continue;
                bool covers = i == traj.OrbitSegments.Count - 1
                    ? playbackUT >= candidate.startUT && playbackUT <= candidate.endUT
                    : playbackUT >= candidate.startUT && playbackUT < candidate.endUT;
                if (covers)
                    return false;
                if (candidate.startUT <= lastUT + 1e-6)
                    continue;
                if (firstAfter < 0 || candidate.startUT < traj.OrbitSegments[firstAfter].startUT)
                    firstAfter = i;
            }

            if (firstAfter < 0)
                return false;
            OrbitSegment next = traj.OrbitSegments[firstAfter];
            if (!next.isPredicted)
                return false;
            if (next.startUT - lastUT <= PredictedOrbitTailBridgeMaxGapSeconds + 1e-6)
                return false;
            if (playbackUT >= next.startUT - 1e-6)
                return false;
            if (!GhostPlaybackLogic.TryGetTailSlideAnchorPoints(traj, next, out _, out _, out _))
                return false;

            segment = next;
            segmentIndex = firstAfter;
            lastPointUT = lastUT;
            return true;
        }

        /// <summary>
        /// Loop-path twin of the non-loop orbit-tail dispatch: a loop cycle past the last
        /// recorded point rides the orbit tail through <c>PositionFromOrbit</c> (the path that
        /// carries the trajectory, and so the tail continuity blend), unless the authored frame
        /// gap has a body-fixed shadow. Pure.
        /// </summary>
        internal static bool ShouldPositionLoopFromOrbitTail(
            IPlaybackTrajectory traj, double loopUT)
        {
            return !AuthoredFrameGapHasShadowCoverage(traj, loopUT)
                && ShouldUseOrbitTailPlayback(traj, loopUT);
        }

        /// <summary>
        /// The orbit that carries <paramref name="flown"/>, what the engine was given to draw, over a moment its recording
        /// left out beside an orbit (<see cref="OrbitAcrossShortHole"/>). A re-aim window flies orbits of its own over the
        /// recorded sections, so this asks before <see cref="Reaim.ReaimedTrajectory.DrawnSourceAt"/> puts the recording,
        /// with the orbits it flew then, in the window's place. Pure.
        /// </summary>
        internal static bool TryFindOrbitAcrossShortHole(
            IPlaybackTrajectory flown, double playbackUT, out OrbitSegment orbit, out int orbitIndex)
            => OrbitAcrossShortHole.TryFind(
                SectionsAroundShortHole(flown), flown?.OrbitSegments, playbackUT, out orbit, out orbitIndex, out _,
                OrbitAcrossShortHole.LeftOnOf(flown), LeadInStartOf(flown));

        private static double LeadInStartOf(IPlaybackTrajectory flown)
            => PlaybackTrajectoryBoundsResolver.ResolveOrbitLeadInStartUT(flown is Reaim.ReaimedTrajectory window ? window.Inner : flown);

        private static List<TrackSection> SectionsAroundShortHole(IPlaybackTrajectory flown)
            => flown is Reaim.ReaimedTrajectory window ? window.Inner?.TrackSections : flown?.TrackSections;

        /// <summary>
        /// Every draw path asks here before it places a ghost by its flat points: over a short hole beside an orbit of
        /// <paramref name="flown"/> the ghost is placed on that orbit, as every distance reads it. False, placing nothing,
        /// everywhere else, and for a launch that has no orbit of its own beside the hole: that one stays on its samples.
        /// </summary>
        private bool TryPositionAcrossShortHole(int index, IPlaybackTrajectory flown, GhostPlaybackState state, double playbackUT)
        {
            List<TrackSection> sections = SectionsAroundShortHole(flown);
            if (!OrbitAcrossShortHole.TryFind(sections, flown?.OrbitSegments, playbackUT,
                    out OrbitSegment orbit, out _, out int orbitSection, OrbitAcrossShortHole.LeftOnOf(flown),
                    LeadInStartOf(flown)))
                return false;
            OrbitAcrossShortHole.LogDrawn("Engine", flown.RecordingId, sections, orbitSection, orbit, playbackUT);
            positioner.PositionFromOrbit(index, flown, state, playbackUT);
            return true;
        }

        // A row with orbits and no samples. A launch that borrows its recording there (drawn) is not taken over a short
        // hole along an orbit of the recorded flight.
        private void PositionOnOrbitsAlone(
            int index, IPlaybackTrajectory flown, IPlaybackTrajectory drawn, GhostPlaybackState state, double playbackUT)
        {
            if (TryPositionAcrossShortHole(index, flown, state, playbackUT)
                || (!ReferenceEquals(flown, drawn) && TryFindOrbitAcrossShortHole(drawn, playbackUT, out _, out _)))
                return;
            positioner.PositionFromOrbit(index, drawn, state, playbackUT);
        }

        internal static bool AuthoredFrameGapHasShadowCoverage(
            IPlaybackTrajectory traj, double playbackUT)
        {
            return ShouldSkipRecordedRelativeResolverForAuthoredFrameGap(
                    traj,
                    playbackUT,
                    out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic)
                && diagnostic.SectionSurfaceDrawsUT;
        }

        internal static double ResolvePredictedOrbitTailContinuityBlendSeconds(
            double lastPointUT, double segmentStartUT)
        {
            double gap = Math.Max(0.0, segmentStartUT - lastPointUT);
            double duration = Math.Max(
                PredictedOrbitTailContinuityMinBlendSeconds,
                gap + PredictedOrbitTailContinuityExtraBlendSeconds);
            return Math.Min(duration, PredictedOrbitTailContinuityMaxBlendSeconds);
        }

        internal static double ResolvePredictedOrbitTailContinuityWeight(
            double lastPointUT, double playbackUT, double blendSeconds)
        {
            if (blendSeconds <= 1e-6)
                return 0.0;
            if (playbackUT <= lastPointUT)
                return 1.0;

            double t = (playbackUT - lastPointUT) / blendSeconds;
            if (t >= 1.0)
                return 0.0;
            if (t <= 0.0)
                return 1.0;

            double smooth = t * t * (3.0 - 2.0 * t);
            return 1.0 - smooth;
        }

        internal static bool TryFindOrbitTailPlaybackSegment(
            IPlaybackTrajectory traj,
            double playbackUT,
            out OrbitSegment segment,
            out int segmentIndex)
        {
            segment = default(OrbitSegment);
            segmentIndex = -1;
            if (traj?.Points == null
                || traj.Points.Count == 0
                || traj.OrbitSegments == null
                || traj.OrbitSegments.Count == 0)
            {
                return false;
            }

            double lastPointUT = traj.Points[traj.Points.Count - 1].ut;
            if (playbackUT <= lastPointUT + 1e-6)
                return false;

            for (int i = 0; i < traj.OrbitSegments.Count; i++)
            {
                OrbitSegment candidate = traj.OrbitSegments[i];
                if (!TrajectoryMath.HasUsableOrbitSegmentElements(candidate))
                    continue;

                bool inRange = i == traj.OrbitSegments.Count - 1
                    ? playbackUT >= candidate.startUT && playbackUT <= candidate.endUT
                    : playbackUT >= candidate.startUT && playbackUT < candidate.endUT;
                if (!inRange)
                    continue;

                segment = candidate;
                segmentIndex = i;
                return true;
            }

            for (int i = 0; i < traj.OrbitSegments.Count; i++)
            {
                OrbitSegment candidate = traj.OrbitSegments[i];
                if (!candidate.isPredicted)
                    continue;
                if (!TrajectoryMath.HasUsableOrbitSegmentElements(candidate))
                    continue;
                if (candidate.startUT <= lastPointUT + 1e-6)
                    continue;

                double gap = candidate.startUT - lastPointUT;
                if (gap > PredictedOrbitTailBridgeMaxGapSeconds + 1e-6)
                    continue;
                if (playbackUT < candidate.startUT - 1e-6
                    && playbackUT <= candidate.endUT
                    && playbackUT > lastPointUT + 1e-6)
                {
                    segment = candidate;
                    segmentIndex = i;
                    return true;
                }
            }

            return false;
        }
    }
}
