using System;
using System.Collections.Generic;

namespace Parsek
{
    internal static partial class MissionLoopUnitBuilder
    {
        // The recorded instants of the first leg (undock at the start station to the approach of the
        // destination) on the docking ship's own line; null with the reason. Only asked while
        // StationLadder.CirclingEnabled.
        private static CirclingDeparture ReadCirclingDeparture(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, int carrierIndex,
            RecordingTree tree, ConstraintExtraction extraction, IReadOnlyList<PhaseConstraint> ladderConstraints,
            double undockUT, in StationLockResult destinationLock, double spanStartUT, double spanEndUT, IBodyInfo bodyInfo, out CirclingRefusal refusal,
            LapsBesideOtherShips beside)
        {
            refusal = CirclingRefusal.UnusableInput;
            PhaseConstraint origin = default(PhaseConstraint), destination = default(PhaseConstraint);
            for (int i = ladderConstraints.Count - 1; i >= 0; i--)
            {
                if (ladderConstraints[i].Role == StationRole.Origin)
                    origin = ladderConstraints[i];
                else if (ladderConstraints[i].Role == StationRole.Destination)
                    destination = ladderConstraints[i];
            }
            string body = destination.BodyName;
            // The launch grid counts from UT0 and the clock from the span start, as for the direct coast.
            if (string.IsNullOrEmpty(body) || (!string.IsNullOrEmpty(origin.BodyName) && origin.BodyName != body)
                || !(Math.Abs(extraction.UT0 - spanStartUT) <= 1.0))
                return null;
            List<OrbitSegment> segments = GatherSelfLineSegments(
                committed, memberIndices, carrierIndex, out _, out HashSet<string> shipRecordingIds);
            double start = Math.Max(undockUT, spanStartUT);
            double end = ComputeCoastGuardUT(segments, extraction, spanEndUT, out _);
            foreach (double ut in CollectDockEventUTs(tree, shipRecordingIds))
                if (ut > start + 1.0 && ut < end)
                    end = ut;
            List<Recording> ship = SelfLineRecordings(committed, memberIndices, shipRecordingIds);
            return CirclingDeparture.Build(new CirclingDepartureQuery
            {
                Ship = ship,
                Sections = SectionsOf(ship),
                Segments = segments,
                UndockUT = start,
                ApproachStartUT = end,
                Destination = destinationLock.HaveMeeting ? destinationLock.Meeting : (StationMeetingPoint?)null,
                Body = (bodyInfo as IStationGeometrySource)?.BodyRotationOf(body),
                Limits = OrbitLimitsOf(bodyInfo, body),
                OriginPeriodSeconds = origin.PeriodSeconds,
                SpanSeconds = spanEndUT - spanStartUT,
                Beside = beside,
            }, out refusal);
        }

        /// <summary>
        /// The same for the leg after the docked wait, back to the start station or on to the next one:
        /// from the undock at the destination to the dock <paramref name="returnLock"/> read. The fuel
        /// limit is a share of the destination's speed, the station that leg leaves. Null with the reason.
        /// </summary>
        internal static CirclingDeparture ReadCirclingBack(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, RecordingTree tree,
            in StationLockResult returnLock, in StationMeetingPoint destinationMeeting,
            double spanStartUT, double spanEndUT, IBodyInfo bodyInfo, out CirclingRefusal refusal,
            LapsBesideOtherShips beside = null)
        {
            refusal = CirclingRefusal.UnusableInput;
            string body = destinationMeeting.BodyName;
            if (!returnLock.HaveMeeting || bodyInfo == null || string.IsNullOrEmpty(body) || returnLock.Meeting.BodyName != body
                || !TryFindLegOn(committed, memberIndices, tree, returnLock, destinationMeeting,
                    out List<OrbitSegment> segments, out HashSet<string> shipRecordingIds, out _,
                    out double undockUT, out double meetingUT))
                return null;
            List<Recording> ship = SelfLineRecordings(committed, memberIndices, shipRecordingIds);
            return CirclingDeparture.Build(new CirclingDepartureQuery
            {
                Ship = ship,
                Sections = SectionsOf(ship),
                Segments = segments,
                UndockUT = undockUT,
                ApproachStartUT = meetingUT,
                Destination = returnLock.Meeting,
                Body = (bodyInfo as IStationGeometrySource)?.BodyRotationOf(body),
                Limits = OrbitLimitsOf(bodyInfo, body),
                OriginPeriodSeconds = RecordedLapSeconds(destinationMeeting, bodyInfo.GravParameter(body)),
                SpanSeconds = spanEndUT - spanStartUT,
                Beside = beside,
            }, out refusal);
        }

        private static List<Recording> SelfLineRecordings(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, HashSet<string> shipRecordingIds)
        {
            var ship = new List<Recording>();
            for (int i = 0; i < (memberIndices?.Count ?? 0); i++)
            {
                Recording rec = memberIndices[i] >= 0 && memberIndices[i] < committed.Count ? committed[memberIndices[i]] : null;
                if (rec?.RecordingId != null && shipRecordingIds.Contains(rec.RecordingId))
                    ship.Add(rec);
            }
            return ship;
        }

        private static List<TrackSection> SectionsOf(List<Recording> ship)
        {
            var sections = new List<TrackSection>();
            foreach (Recording rec in ship)
                if (rec.TrackSections != null)
                    sections.AddRange(rec.TrackSections);
            return sections;
        }

        private static BodyOrbitLimits? OrbitLimitsOf(IBodyInfo bodyInfo, string body)
            => bodyInfo is IBodyOrbitLimitsSource source && source.TryGetOrbitLimits(body, out BodyOrbitLimits limits)
                ? limits : (BodyOrbitLimits?)null;
    }
}
