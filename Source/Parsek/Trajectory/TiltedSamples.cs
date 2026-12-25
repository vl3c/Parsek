using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Recorded samples as one launch draws them, turned into a station's orbit (<see cref="ITiltedTurn"/>): the same
    /// samples in the same order, each at its own time. It names the list it was made from, so that what the recording
    /// says of that list is found for this one too (<see cref="StationLeaveStretch.TryFind"/>).
    /// </summary>
    internal sealed class TiltedSamples : List<TrajectoryPoint>
    {
        private readonly List<TrajectoryPoint> recorded;

        internal TiltedSamples(List<TrajectoryPoint> recorded) : base(recorded)
        {
            this.recorded = recorded;
        }

        /// <summary>The list <paramref name="samples"/> was turned from, or itself. Pure.</summary>
        internal static List<TrajectoryPoint> RecordedOf(List<TrajectoryPoint> samples)
            => samples is TiltedSamples tilted ? tilted.recorded : samples;
    }
}
