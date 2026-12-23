using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The one routine that moves what a recorder holds into the recording it belongs to. The save
    /// flush, the stop flush, a split's stop capture and the parked-recorder save all go through
    /// it, so a buffer added to <see cref="FlightRecorder"/> has one place to be added here and
    /// cannot be left behind on one of those paths (<c>RecordedDataAppendTests</c> reds until it is).
    /// </summary>
    internal static class RecordedDataAppend
    {
        /// <summary>
        /// Appends the six recorded lists to <paramref name="target"/>, puts its events back in UT
        /// order and marks its files for writing. A null list adds nothing. The sources are only read.
        /// Returns how many points were added: the leading ones a little older than the target's last
        /// are left out (<see cref="FlightRecorder.AppendPointsInTimeOrder"/>).
        /// </summary>
        /// <remarks>The event sorts are STABLE: events at one UT keep the order they were recorded
        /// in, so an engine shutdown that ends one stretch stays before the ignition that seeds the
        /// next (#287). List.Sort is not stable.</remarks>
        internal static int Append(
            Recording target,
            IList<TrajectoryPoint> points,
            IEnumerable<OrbitSegment> orbitSegments,
            IEnumerable<PartEvent> partEvents,
            IEnumerable<FlagEvent> flagEvents,
            IEnumerable<SegmentEvent> segmentEvents,
            IEnumerable<TrackSection> trackSections,
            [CallerMemberName] string site = null)
        {
            int addedPoints = FlightRecorder.AppendPointsInTimeOrder(
                target.Points, points, target.RecordingId, site);
            if (orbitSegments != null) target.OrbitSegments.AddRange(orbitSegments);
            if (partEvents != null) target.PartEvents.AddRange(partEvents);
            if (flagEvents != null) target.FlagEvents.AddRange(flagEvents);
            if (segmentEvents != null) target.SegmentEvents.AddRange(segmentEvents);
            if (trackSections != null) target.TrackSections.AddRange(trackSections);

            Refill(target.PartEvents, FlightRecorder.StableSortPartEventsByUT(target.PartEvents));
            Refill(target.FlagEvents, FlightRecorder.StableSortByUT(target.FlagEvents, e => e.ut));
            Refill(target.SegmentEvents, FlightRecorder.StableSortByUT(target.SegmentEvents, e => e.ut));

            target.MarkFilesDirty();
            return addedPoints;
        }

        /// <summary>Appends everything <paramref name="recorder"/> holds. Its buffers are left as they are.</summary>
        internal static int Append(
            Recording target, FlightRecorder recorder, [CallerMemberName] string site = null) => Append(
            target, recorder.Recording, recorder.OrbitSegments, recorder.PartEvents,
            recorder.FlagEvents, recorder.SegmentEvents, recorder.TrackSections, site);

        /// <summary>Appends everything <paramref name="source"/>, a recorder's stop capture, recorded.</summary>
        internal static int Append(
            Recording target, Recording source, [CallerMemberName] string site = null) => Append(
            target, source.Points, source.OrbitSegments, source.PartEvents,
            source.FlagEvents, source.SegmentEvents, source.TrackSections, site);

        /// <summary>
        /// Gives <paramref name="target"/> the vessel and the start place the recorder noted, where
        /// it has none of its own: a recording resumed by a later recorder keeps its first start.
        /// </summary>
        internal static void FillStart(Recording target, FlightRecorder recorder)
        {
            if (target.VesselPersistentId == 0 && recorder.RecordingVesselId != 0)
                target.VesselPersistentId = recorder.RecordingVesselId;
            if (string.IsNullOrEmpty(target.StartBodyName))
                target.StartBodyName = recorder.StartBodyName;
            if (string.IsNullOrEmpty(target.StartBiome))
                target.StartBiome = recorder.StartBiome;
            if (string.IsNullOrEmpty(target.StartSituation))
                target.StartSituation = recorder.StartSituation;
            if (string.IsNullOrEmpty(target.LaunchSiteName))
                target.LaunchSiteName = recorder.LaunchSiteName;
        }

        private static void Refill<T>(List<T> list, List<T> sorted)
        {
            list.Clear();
            list.AddRange(sorted);
        }
    }
}
