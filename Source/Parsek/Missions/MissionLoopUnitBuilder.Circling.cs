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
            double undockUT, in StationLockResult destinationLock, double spanStartUT, double spanEndUT, IBodyInfo bodyInfo, out CirclingRefusal refusal)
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
            var sections = new List<TrackSection>();
            for (int i = 0; i < (memberIndices?.Count ?? 0); i++)
            {
                Recording rec = memberIndices[i] >= 0 && memberIndices[i] < committed.Count ? committed[memberIndices[i]] : null;
                if (rec?.TrackSections != null && rec.RecordingId != null && shipRecordingIds.Contains(rec.RecordingId))
                    sections.AddRange(rec.TrackSections);
            }
            double start = Math.Max(undockUT, spanStartUT);
            double end = ComputeCoastGuardUT(segments, extraction, spanEndUT, out _);
            foreach (double ut in CollectDockEventUTs(tree, shipRecordingIds))
                if (ut > start + 1.0 && ut < end)
                    end = ut;
            return CirclingDeparture.Build(new CirclingDepartureQuery
            {
                Sections = sections,
                Segments = segments,
                UndockUT = start,
                ApproachStartUT = end,
                Destination = destinationLock.HaveMeeting ? destinationLock.Meeting : (StationMeetingPoint?)null,
                Body = (bodyInfo as IStationGeometrySource)?.BodyRotationOf(body),
                Limits = bodyInfo is IBodyOrbitLimitsSource source
                    && source.TryGetOrbitLimits(body, out BodyOrbitLimits limits) ? limits : (BodyOrbitLimits?)null,
                OriginPeriodSeconds = origin.PeriodSeconds,
                SpanSeconds = spanEndUT - spanStartUT,
            }, out refusal);
        }
    }
}
