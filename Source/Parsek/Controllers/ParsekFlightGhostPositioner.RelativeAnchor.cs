using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // Recorded relative anchor pose resolution.
    internal sealed partial class ParsekFlightGhostPositioner
    {
        internal bool TryResolveRecordedRelativeAnchorPose(
            RelativeSectionPlaybackTarget target,
            double targetUT,
            out ParsekFlight.RelativeAnchorPose pose,
            out RelativeAnchorResolveFailure failure)
        {
            return TryResolveRecordedRelativeAnchorPose(
                target.RecordingId,
                target.AnchorRecordingId,
                target.SectionIndex,
                targetUT,
                out pose,
                out failure,
                activeLoopTurnBack);
        }

        internal bool TryResolveRecordedRelativeAnchorPose(
            string recordingId,
            string anchorRecordingId,
            int sectionIndex,
            double targetUT,
            out ParsekFlight.RelativeAnchorPose pose,
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            return TryResolveRecordedRelativeAnchorPose(
                recordingId,
                anchorRecordingId,
                sectionIndex,
                targetUT,
                out pose,
                out _,
                turnBack);
        }

        /// <summary>
        /// The recorded anchor pose of a Relative section at <paramref name="targetUT"/>. In a loop
        /// (<paramref name="turnBack"/> active) the pose is turned back with its body's spin when
        /// the recording whose body-fixed samples built it is drawn turned, so the placement sits
        /// beside its anchor as drawn (todo LOOP-BODY-FIXED-PHASE-MISMATCH).
        /// </summary>
        internal bool TryResolveRecordedRelativeAnchorPose(
            string recordingId,
            string anchorRecordingId,
            int sectionIndex,
            double targetUT,
            out ParsekFlight.RelativeAnchorPose pose,
            out RelativeAnchorResolveFailure failure,
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            pose = default(ParsekFlight.RelativeAnchorPose);
            failure = default;
            if (string.IsNullOrWhiteSpace(anchorRecordingId))
            {
                failure = RelativeAnchorResolveFailure.Create(
                    RelativeAnchorResolveOutcome.PreconditionFailed,
                    "anchor-recording-id-missing",
                    recordingId,
                    anchorRecordingId,
                    targetUT,
                    sectionIndex);
                GhostRenderTrace.EmitRelativeResolver(
                    recordingId,
                    -1,
                    Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                    targetUT,
                    "recorded-anchor-pose",
                    "anchor-recording-id-missing",
                    0u,
                    anchorRecordingId,
                    success: false,
                    fromRecordedTrajectory: true,
                    anchorPosition: Vector3d.zero,
                    anchorRotation: Quaternion.identity,
                    localOffset: Vector3d.zero,
                    outputPosition: Vector3d.zero);
                ParsekLog.WarnRateLimited(
                    "Anchor",
                    "recorded-relative-missing-anchor-recording-id|" +
                    (recordingId ?? "(none)") + "|" +
                    sectionIndex.ToString(CultureInfo.InvariantCulture),
                    $"recorded-relative-unresolved: reason=anchor-recording-id-missing " +
                    $"recordingId={recordingId ?? "(none)"} " +
                    $"sectionIndex={sectionIndex} ut={targetUT.ToString("R", CultureInfo.InvariantCulture)}",
                    5.0);
                return false;
            }

            anchorRecordingId = anchorRecordingId.Trim();
            if (!TryFindRelativeAnchorFocusTree(recordingId, out RecordingTree focusTree))
            {
                failure = RelativeAnchorResolveFailure.Create(
                    RelativeAnchorResolveOutcome.Other,
                    "focus-tree-missing",
                    recordingId,
                    anchorRecordingId,
                    targetUT,
                    sectionIndex);
                GhostRenderTrace.EmitRelativeResolver(
                    recordingId,
                    -1,
                    Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                    targetUT,
                    "recorded-anchor-pose",
                    "focus-tree-missing",
                    0u,
                    anchorRecordingId,
                    success: false,
                    fromRecordedTrajectory: true,
                    anchorPosition: Vector3d.zero,
                    anchorRotation: Quaternion.identity,
                    localOffset: Vector3d.zero,
                    outputPosition: Vector3d.zero);
                ParsekLog.WarnRateLimited(
                    "Anchor",
                    "recorded-relative-focus-tree-missing|" + (recordingId ?? "(none)"),
                    $"recorded-relative-unresolved: reason=focus-tree-missing " +
                    $"recordingId={recordingId ?? "(none)"} " +
                    $"anchorRecordingId={anchorRecordingId} " +
                    $"ut={targetUT.ToString("R", CultureInfo.InvariantCulture)}",
                    5.0);
                return false;
            }

            var context = ParsekFlight.BuildFlightRelativeAnchorResolverContext(
                focusTree,
                recordingId,
                ParsekScenario.Instance?.ActiveReFlySessionMarker,
                // Turned round, the ship stands beside its station: the station's own piece cannot stand beside the ship too.
                liveAnchorPose: IsStationOfTurnedLeave(recordingId, anchorRecordingId) ? NoLiveAnchor : LiveAnchorPoseForTesting);
            // The bind is kept for the anchor's row on the same ship.
            string boundRow = PlaybackRows.IdOnShipOf(anchorRecordingId, recordingId);
            bool boundBefore = RelativeAnchorResolver.IsLiveBoundThisFrame(boundRow);
            // Default, so never a Relative one, when the caller names no section.
            TrackSection focusSection = default(TrackSection);
            Recording focusRecording = null;
            focusTree.Recordings?.TryGetValue(ShipRowId.Recorded(recordingId), out focusRecording);
            int focusIndex = sectionIndex;
            List<TrackSection> focusSections = SectionsOf(focusRecording, ref focusIndex);
            if (focusSections != null && focusIndex >= 0 && focusIndex < focusSections.Count)
                focusSection = focusSections[focusIndex];
            HashSet<string> visited = recordedRelativeAnchorVisited;
            visited.Clear();
            bool resolved;
            AnchorPose anchorPose;
            // The live-launch-matched bind (ParsekFlight.TryResolveLiveLaunchMatchedAnchorPoseForResolver)
            // reads the start station where the recording had it at targetUT (StartStationPhase).
            StartStationPhase outerStartStation = resolvingStartStation;
            resolvingStartStation = turnBack.StartStation;
            try
            {
                resolved = RelativeAnchorResolver.TryResolveAnchorPose(
                    RelativeAnchorCoastArc.ContextForSection(context, focusSection),
                    anchorRecordingId,
                    targetUT,
                    visited,
                    out anchorPose,
                    out failure);
                if (RelativeAnchorCoastArc.AnswerChanged(context, focusSection, resolved,
                        out RelativeAnchorResolverContext settled))
                {
                    visited.Clear();
                    resolved = RelativeAnchorResolver.TryResolveAnchorPose(
                        settled, anchorRecordingId, targetUT, visited, out anchorPose, out failure);
                }
            }
            finally
            {
                visited.Clear();
                resolvingStartStation = outerStartStation;
            }

            if (!resolved)
            {
                if (!failure.HasFailure)
                {
                    failure = RelativeAnchorResolveFailure.Create(
                        RelativeAnchorResolveOutcome.Other,
                        "resolver-unresolved",
                        recordingId,
                        anchorRecordingId,
                        targetUT,
                        sectionIndex);
                }
                string reason = RelativeAnchorResolveFailure.ReasonOrFallback(
                    failure,
                    "resolver-unresolved");
                GhostRenderTrace.EmitRelativeResolver(
                    recordingId,
                    -1,
                    Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                    targetUT,
                    "recorded-anchor-pose",
                    reason,
                    0u,
                    anchorRecordingId,
                    success: false,
                    fromRecordedTrajectory: true,
                    anchorPosition: Vector3d.zero,
                    anchorRotation: Quaternion.identity,
                    localOffset: Vector3d.zero,
                    outputPosition: Vector3d.zero);
                return false;
            }

            anchorPose = RelativeAnchorResolver.SettleOnOwnSamples(context, focusSection, targetUT, anchorPose);
            pose.worldPos = anchorPose.WorldPos;
            pose.worldRotation = anchorPose.WorldRotation;
            TurnRecordedAnchorPoseBack(turnBack, anchorPose, recordingId,
                ref pose.worldPos, ref pose.worldRotation);
            if (turnBack.ShadowSections && !anchorPose.IsLiveVessel && string.IsNullOrEmpty(anchorPose.BodyFixedRecordingId))
                TurnOrbitAnchorWithTheShip(recordingId, focusSections, focusIndex, targetUT, turnBack,
                    ref pose.worldPos, ref pose.worldRotation);
            if (anchorPose.IsLiveVessel)
            {
                Recording station = null;
                focusTree.Recordings?.TryGetValue(anchorRecordingId, out station);
                // On its own path the ship leaves the recorded station, which must then be drawn: a bound anchor is
                // hidden as a double of the live vessel (GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed).
                if (!SettleBesideLiveStation(focusTree.Recordings, recordingId, station, focusSections, focusIndex,
                        targetUT, turnBack, ref pose.worldPos, ref pose.worldRotation) && !boundBefore)
                    RelativeAnchorResolver.TakeBackLiveBind(boundRow);
            }
            pose.fromRecordedTrajectory = true;
            GhostRenderTrace.EmitRelativeResolver(
                recordingId,
                -1,
                Planetarium.fetch != null ? Planetarium.GetUniversalTime() : targetUT,
                targetUT,
                "recorded-anchor-pose",
                "resolved",
                0u,
                anchorRecordingId,
                success: true,
                fromRecordedTrajectory: true,
                anchorPosition: pose.worldPos,
                anchorRotation: pose.worldRotation,
                localOffset: Vector3d.zero,
                outputPosition: pose.worldPos);
            return true;
        }

        /// <summary>
        /// The pose of an anchor that was recorded as an orbit, for a ship that is drawn from its own samples
        /// (<see cref="LoopTurnBack.ShadowSections"/>) and has none at <paramref name="targetUT"/>: a section ends up to
        /// a sample interval after its last one. Nothing has turned such a pose, so the ship would stand beside its
        /// anchor's recorded place, on the other side of the planet, between two stretches on its own path. It goes on
        /// along its own path, and where that does not reach, the anchor takes the turn its orbit is drawn with.
        /// </summary>
        private void TurnOrbitAnchorWithTheShip(
            string recordingId, List<TrackSection> sections, int sectionIndex, double targetUT, LoopTurnBack turnBack,
            ref Vector3d worldPos, ref Quaternion worldRotation)
        {
            if (sections == null || sectionIndex < 0 || sectionIndex >= sections.Count)
                return;
            string outcome;
            if (TryResolveOwnPathAnchor(sections, sectionIndex, targetUT, turnBack, out Vector3d place, out Quaternion attitude,
                    DebrisRelativePlaybackPolicy.CarryOnMaxSeconds))
            {
                worldPos = place;
                worldRotation = attitude;
                outcome = "its own path";
            }
            else
            {
                List<TrajectoryPoint> frames = sections[sectionIndex].frames;
                CelestialBody body = frames == null || frames.Count == 0
                    ? null : FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), frames[0].bodyName);
                if (body == null || !GhostPlaybackLogic.TryResolveTailPlanetTurn(
                        body, ResolveCheckpointOrbitTurnSeconds(turnBack, body.bodyName), out GhostPlaybackLogic.TailPlanetTurn turn))
                    return;
                worldPos = turn.Apply(body.position, worldPos);
                worldRotation = turn.ApplyRotation(worldRotation);
                outcome = "its anchor's turned orbit";
            }
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited("Playback", "own-path-past-samples|" + recordingId,
                    () => "between its own samples: rec=" + ShortRecordingId(recordingId)
                        + " section=" + sectionIndex.ToString(CultureInfo.InvariantCulture)
                        + " ut=" + targetUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " drawn on " + outcome,
                    5.0);
        }

        /// <summary>
        /// Settles where a stretch recorded beside a live station (<paramref name="station"/>) stands: beside it, up to
        /// the end of the stretch, where the anchor goes over (<see cref="StationLeaveBlend"/>) to where the ship's
        /// own body-fixed samples put it, so the ship is on its own path when the stretch ends. A station that is
        /// elsewhere takes no part: the whole stretch is drawn on the ship's own samples, as what comes before and
        /// after it is. Elsewhere is farther than <see cref="StationLeaveBlend.MaxGapMeters"/> from there on a plain
        /// replay, and out of docking range for a loop or route that does not bring its ship to that very station
        /// (<see cref="GhostPlaybackLogic.LoopUnitSet.VisitsLiveStation"/>); one that does stays beside it.
        /// Every place that draws or reads the ship asks for the anchor here, so all of them agree. Keeps the
        /// live pose without such samples. False when the ship is on its own path instead of beside the station.
        /// </summary>
        internal bool SettleBesideLiveStation(
            IReadOnlyDictionary<string, Recording> recordings, string recordingId, Recording station,
            List<TrackSection> sections, int sectionIndex, double targetUT, LoopTurnBack turnBack,
            ref Vector3d worldPos, ref Quaternion worldRotation)
        {
            if (sections == null || sectionIndex < 0 || sectionIndex >= sections.Count)
                return true;
            bool beside = SettleBesideStationHull(recordings, recordingId, station, sections, sectionIndex, targetUT, turnBack,
                ref worldPos, ref worldRotation, out double liveWeight);
            if (beside)
                TurnWithLeftPort(recordingId, station, sections, sectionIndex, targetUT, liveWeight,
                    ref worldPos, ref worldRotation);
            return beside;
        }

        // The same with the station as one body, whatever was turned on it since. liveWeight: how far beside it the ship is.
        private bool SettleBesideStationHull(
            IReadOnlyDictionary<string, Recording> recordings, string recordingId, Recording station,
            List<TrackSection> sections, int sectionIndex, double targetUT, LoopTurnBack turnBack,
            ref Vector3d worldPos, ref Quaternion worldRotation, out double liveWeight)
        {
            Recording ship = null;
            recordings?.TryGetValue(ShipRowId.Recorded(recordingId) ?? "", out ship);
            bool handsOver = StationLeaveBlend.TryFindHandOver(sections, sectionIndex, recordings,
                out double startUT, out double endUT, PlaybackRows.FliesOnPastItsEnd(recordingId) || StationLeaveBlend.GoesOnAlone(ship, recordings));
            // A launch that circles before the stretch ends stays beside the station as it stands and is turned, and moves over
            // during the wait. That way knows the station as one body, so a turned port is let go of before it.
            if (TryGetWaitBeside(recordingId, station, targetUT, out double undockUT, out double waitUT))
            {
                liveWeight = StationLeaveBlend.LiveWeight(targetUT,
                    System.Math.Max(undockUT, System.Math.Min(handsOver ? startUT : waitUT, waitUT - LoopStationAnchor.MinHandOverSeconds)), waitUT);
                return true;
            }
            double weight = handsOver ? StationLeaveBlend.LiveWeight(targetUT, startUT, endUT) : 1.0;
            liveWeight = weight;
            double gap = double.NaN;
            bool beside = true;
            string outcome;
            if (!TryResolveOwnPathAnchor(sections, sectionIndex, targetUT, turnBack,
                    out Vector3d place, out Quaternion attitude))
            {
                if (weight >= 1.0)
                    return true;
                outcome = "no samples of its own path, stays on the live station";
            }
            else
            {
                // A launch whose coast from here starts at the station has its own path beside it.
                if (TryGetStationLeft(recordingId, station, targetUT, out Vector3d left))
                    place = left;
                bool? visits = StationLeaveBlend.IsOutOfDockingRange((place - worldPos).magnitude)
                    ? VisitsLiveStation(recordingId, station, StationLeaveBlend.StretchStartUT(sections, sectionIndex, recordings))
                    : null;
                switch (StationLeaveBlend.Settle(weight, visits, place, attitude, ref worldPos, ref worldRotation, out gap))
                {
                    case StationLeaveBlend.Side.OwnPath:
                        outcome = "the station is too far from its recorded place, the ship stays on its own path";
                        beside = false;
                        break;
                    case StationLeaveBlend.Side.FarBeside:
                        outcome = "the station is far from its recorded place and the ship is at it on this launch, stays beside it";
                        break;
                    case StationLeaveBlend.Side.HandingOver:
                        outcome = "handing over to its own path";
                        break;
                    default:
                        return true;
                }
            }
            if (ParsekLog.IsVerboseEnabled)
                LogHandBack(recordingId, targetUT, startUT, endUT, weight, gap, outcome);
            return beside;
        }

        private bool TryGetStationLeft(string recordingId, Recording station, double targetUT, out Vector3d worldPos)
        {
            worldPos = Vector3d.zero;
            BesideStationPaths paths = host?.cachedLoopUnits?.BesideStations;
            if (paths == null || station == null || !paths.TryGetStationLeft(recordingId, station.VesselPersistentId, targetUT,
                    LiveUTForTesting ?? Planetarium.GetUniversalTime(), out string bodyName, out double lat, out double lon, out double alt))
                return false;
            CelestialBody body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), bodyName);
            if (body == null)
                return false;
            worldPos = body.GetWorldSurfacePosition(lat, lon, alt);
            return ParsekFlight.IsFiniteVector3d(worldPos);
        }

        private bool TryGetWaitBeside(string recordingId, Recording station, double targetUT, out double undockUT, out double waitUT)
        {
            undockUT = waitUT = double.NaN;
            BesideStationPaths paths = host?.cachedLoopUnits?.BesideStations;
            return paths != null && station != null && paths.TryGetWaitBeside(recordingId, station.VesselPersistentId, targetUT,
                LiveUTForTesting ?? Planetarium.GetUniversalTime(), out undockUT, out waitUT);
        }

        private bool? VisitsLiveStation(string recordingId, Recording station, double stretchStartUT)
            => VisitsLiveStationForTesting != null ? VisitsLiveStationForTesting(station, stretchStartUT)
                : ParsekFlight.VisitsLiveStation(host?.cachedLoopUnits, recordingId, station, stretchStartUT);

        // Every frame of a hand-over asks; the text is built only for the line that is written.
        private static void LogHandBack(
            string recordingId, double targetUT, double startUT, double endUT, double weight, double gap, string outcome)
            => ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag, "station-leave|" + recordingId + "|" + outcome,
                () => "leaving a station: rec=" + ShortRecordingId(recordingId)
                    + " ut=" + targetUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " stretch=" + startUT.ToString("F2", CultureInfo.InvariantCulture)
                    + ".." + endUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " liveWeight=" + weight.ToString("F3", CultureInfo.InvariantCulture)
                    + " gap=" + gap.ToString("F1", CultureInfo.InvariantCulture) + "m: " + outcome,
                1.0);

        private readonly List<TrajectoryPoint> ownPathPair = new List<TrajectoryPoint>(2);

        /// <summary>
        /// The anchor pose that puts a Relative section's ship on its own body-fixed samples: the samples'
        /// place and attitude, turned as the ship's Absolute sections are, less the recorded offset from the
        /// anchor. Read from the ship alone: the station's recording often ends a few seconds after an undock.
        /// With <paramref name="onlyWithinSeconds"/> false farther than that from the samples, instead of held at the
        /// nearest one.
        /// </summary>
        internal bool TryResolveOwnPathAnchor(
            List<TrackSection> sections, int sectionIndex, double targetUT, LoopTurnBack turnBack, out Vector3d worldPos, out Quaternion worldRotation,
            double? onlyWithinSeconds = null)
        {
            worldPos = Vector3d.zero;
            worldRotation = Quaternion.identity;
            TrackSection section = sections[sectionIndex];
            List<TrajectoryPoint> own = StationLeaveBlend.OwnSamplesAt(sections, sectionIndex, targetUT, ownPathPair);
            if (own == null
                || !LoopStationAnchor.TryInterpolateRelativeOffset(section.frames, targetUT, out Vector3d offset, out Quaternion relative))
                return false;
            // Where nothing follows, a stretch runs a sample interval past its samples: carried on at the speed it had there.
            double sampleUT = System.Math.Max(own[0].ut, System.Math.Min(targetUT, own[own.Count - 1].ut));
            CoastArcScope coast = CoastArcScope.ForSection(section);
            int cached = 0;
            if (!TryResolvePointWorldPosition(own, ref cached, sampleUT, out Vector3d place, coastScope: coast))
                return false;
            double past = targetUT - sampleUT;
            if (System.Math.Abs(past) > onlyWithinSeconds)
                return false;
            double beside = past > 0.0 ? own[own.Count - 2].ut : own[1].ut;
            if (past != 0.0 && beside != sampleUT && System.Math.Abs(past) <= (onlyWithinSeconds ?? LoopStationAnchor.RunGapToleranceSeconds))
            {
                cached = 0;
                if (!TryResolvePointWorldPosition(own, ref cached, beside, out Vector3d other, coastScope: coast))
                    return false;
                place += (other - place) * (past / (beside - sampleUT));
            }
            cached = 0;
            Quaternion surface = TrajectoryMath.InterpolatePoints(own, ref cached, sampleUT,
                    out TrajectoryPoint a, out TrajectoryPoint b, out float t)
                ? TrajectoryMath.PureSlerp(a.rotation, b.rotation, t)
                : TrajectoryMath.SanitizeQuaternion(a.rotation);
            CelestialBody body = FindBodyByNameOrNull(ParsekFlight.PlaybackBodies(), a.bodyName);
            if (body == null)
                return false;
            Quaternion attitude = TrajectoryMath.PureMultiply(
                ParsekFlightPlaybackHost.ResolveAnchorResolverBodyWorldRotation(a), surface);
            turnBack.ShadowSections = true;
            BodyFixedTurn shift = turnBack.AsHandedOut(turnBack.BodyFixedShiftFor(a.bodyName), a.bodyName);
            if (!shift.IsNone
                && GhostPlaybackLogic.TryResolveTailPlanetTurn(body, shift, out GhostPlaybackLogic.TailPlanetTurn turn))
            {
                place = turn.Apply(body.position, place);
                attitude = turn.ApplyRotation(attitude);
            }
            worldRotation = TrajectoryMath.PureMultiply(attitude, TrajectoryMath.PureInverse(TrajectoryMath.PureNormalize(relative)));
            worldPos = TrajectoryMath.ResolveRelativePlaybackPosition(place, worldRotation, -offset.x, -offset.y, -offset.z);
            return ParsekFlight.IsFiniteVector3d(worldPos);
        }

        /// <summary>
        /// The live-launch-matched anchor bind of a station ladder route's docking ship
        /// (<see cref="StartStationPhase"/>): when the bound live vessel is the route's start
        /// station, moves <paramref name="worldPos"/> along the station's own orbit by
        /// <see cref="StartStationPhase.LeadSeconds"/> (its orbit position at now + lead less
        /// the one at now), so the anchor stands where the recording had the station at
        /// <paramref name="recordedUT"/>. Rung 1 with no skew reads a lead near 0 (the live
        /// station is at its recorded phase); rung 4 reads the stations' phase gap (LSD-7: about
        /// 162 s, 30 degrees, 357 km). The attitude stays the live one. Identity for every other
        /// resolve, a lead under 1 ms or an orbit that does not resolve.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void ApplyStartStationLead(uint anchorPid, double recordedUT, ref Vector3d worldPos)
        {
            StartStationPhase phase = resolvingStartStation;
            if (!phase.IsSet || anchorPid != phase.Pid)
                return;
            double now = Planetarium.GetUniversalTime();
            double lead = phase.LeadSeconds(recordedUT, now);
            if (System.Math.Abs(lead) < LoopTurnBack.MinSeconds)
                return;
            Vessel v = FlightRecorder.FindVesselByPid(anchorPid);
            Orbit orbit = v != null ? v.orbit : null;
            if (orbit == null || orbit.referenceBody == null)
                return;
            Vector3d delta = (orbit.getRelativePositionAtUT(now + lead) - orbit.getRelativePositionAtUT(now)).xzy;
            if (!ParsekFlight.IsFiniteVector3d(delta))
                return;
            worldPos += delta;
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag, "start-station-lead|" + anchorPid.ToString(CultureInfo.InvariantCulture),
                    "start station read where the recording had it: pid=" + anchorPid.ToString(CultureInfo.InvariantCulture)
                        + " recordedUT=" + recordedUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " ut=" + now.ToString("F2", CultureInfo.InvariantCulture)
                        + " bias=" + phase.BiasSeconds.ToString("F2", CultureInfo.InvariantCulture)
                        + "s lead=" + lead.ToString("F2", CultureInfo.InvariantCulture)
                        + "s moved=" + delta.magnitude.ToString("F1", CultureInfo.InvariantCulture) + "m",
                    5.0);
        }

        internal static bool TryFindRelativeAnchorFocusTree(
            string recordingId,
            out RecordingTree focusTree)
        {
            focusTree = null;
            if (string.IsNullOrEmpty(recordingId))
                return false;
            recordingId = ShipRowId.Recorded(recordingId);

            List<RecordingTree> committedTrees = RecordingStore.CommittedTrees;
            if (committedTrees != null)
            {
                for (int i = 0; i < committedTrees.Count; i++)
                {
                    RecordingTree tree = committedTrees[i];
                    if (tree?.Recordings != null
                        && tree.Recordings.ContainsKey(recordingId))
                    {
                        focusTree = tree;
                        return true;
                    }
                }
            }

            RecordingTree pending = PendingTreeSlot.HasPendingTree
                ? PendingTreeSlot.PendingTree
                : null;
            if (pending?.Recordings != null && pending.Recordings.ContainsKey(recordingId))
            {
                focusTree = pending;
                return true;
            }

            return false;
        }
    }
}
