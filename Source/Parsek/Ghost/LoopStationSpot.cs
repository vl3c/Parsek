using System;

namespace Parsek
{
    /// <summary>
    /// A ship's place beside the live station it flies up to, in the station's own axes, as the last frames drew it.
    /// A reader between two frames gets it carried on at the speed the ship had, so a follow that reads it once a
    /// physics step sees no steps at the frames. Pure.
    /// </summary>
    internal sealed class LoopStationSpot
    {
        internal uint StationPid { get; private set; }
        internal string StationGuid { get; private set; }
        private Vector3d offset, metresPerSecond;
        private double noteUT = double.NaN, spacing;
        private int noteFrame = int.MinValue;

        /// <summary>One drawn frame: <paramref name="at"/> metres along the station's axes at <paramref name="ut"/>.</summary>
        internal void Note(uint stationPid, string stationGuid, Vector3d at, double ut, int frame)
        {
            double step = ut - noteUT;
            bool goesOn = frame - noteFrame <= 1 && stationPid == StationPid
                && string.Equals(stationGuid, StationGuid, StringComparison.Ordinal);
            if (goesOn && step > 0.0)
            {
                metresPerSecond = (at - offset) / step;
                spacing = step;
            }
            else if (!goesOn)
            {
                metresPerSecond = Vector3d.zero;
                spacing = 0.0;
            }
            StationPid = stationPid;
            StationGuid = stationGuid;
            offset = at;
            noteUT = ut;
            noteFrame = frame;
        }

        /// <summary>The place at <paramref name="ut"/>, carried on for one more frame at most. False when neither this frame
        /// nor the last one drew the ship so.</summary>
        internal bool TryRead(double ut, int frame, out Vector3d at)
        {
            at = offset;
            int age = frame - noteFrame;
            if (age < 0 || age > 1)
                return false;
            at += metresPerSecond * Math.Max(0.0, Math.Min(ut - noteUT, spacing));
            return true;
        }
    }
}
