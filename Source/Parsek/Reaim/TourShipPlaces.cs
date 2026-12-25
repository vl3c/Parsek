using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>Where a ship of a tour was round the common parent while it was not on a recorded orbit: by its samples.</summary>
    internal sealed class TourShipPlaces
    {
        /// <param name="readUT">The time the place was read at, a sample's own at the end of a stretch.</param>
        internal delegate bool Reads(double recordedUT, out double readUT, out Vector3d place);

        private readonly Reads reads;
        /// <summary>The recorded times it is known in.</summary>
        internal readonly List<KeyValuePair<double, double>> Covered;

        internal TourShipPlaces(Reads reads, List<KeyValuePair<double, double>> covered)
        {
            this.reads = reads;
            Covered = covered;
        }

        internal bool TryAt(double recordedUT, out double readUT, out Vector3d place) => reads(recordedUT, out readUT, out place);
    }
}
