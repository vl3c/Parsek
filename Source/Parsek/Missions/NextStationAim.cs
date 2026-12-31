using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// A second station round the target, which a flight goes on to from the one its arrival is timed to
    /// (rules file section 9). The ship leaves the first one when this one stands where the way on leads: that way is flown as
    /// recorded, turned about the planet's axis, so nothing of it is aimed anew. Pure.
    /// </summary>
    internal sealed class NextStationAim : IWaitedFor, IMoonWindowAim
    {
        // The search for the moment to leave takes the uneven way round for what it was one step before: it settles where
        // that moves the moment by no more than half of what the step did.
        private const double SettlesByHalf = 2.0;

        private readonly StationMetNext station;
        private readonly double eccentricity;

        internal NextStationAim(StationMetNext station, double lapSeconds, double eccentricity)
        {
            this.station = station;
            this.eccentricity = eccentricity;
            LapSeconds = lapSeconds;
        }

        public double LapSeconds { get; }
        public int Direction => station.Lap.Direction;
        public double FastestShareOfItsRate
            => (1.0 + eccentricity) * (1.0 + eccentricity) / Math.Pow(1.0 - eccentricity * eccentricity, 1.5);
        public double LapsGainedToSettle => SettlesByHalf * (FastestShareOfItsRate - 1.0);
        // How long that may take is for the room before the next launch to say.
        public double LeastLapsGained => 1e-6;
        public string MoonName => null;

        private double LateDegrees => station.LateSeconds / LapSeconds * 360.0;
        public double ClockDegrees(double pathDeg) => station.Lap.ClockDegrees(pathDeg) + LateDegrees;
        public double PathDegrees(double clockDeg) => station.Lap.PathDegrees(clockDeg - LateDegrees);
        public double MoonExtraDegrees(double pathDeg) => 0.0;

        public IEnumerable<double> TellsApart
        {
            get
            {
                yield return station.Pid;
                yield return station.AsRecorded ? 1.0 : 0.0;
                yield return LapSeconds;
                yield return station.LateSeconds;
                foreach (double number in station.Lap.TellsApart)
                    yield return number;
            }
        }

        // ------------------------------------------------------------------ what a window asks: any turn will do

        public IMoonWindowAim InWindow(double arrivalShiftSeconds) => this;
        public IReadOnlyList<double> OnlyTurns => null;
        public bool Meets(double pathDeg) => true;
        public bool Reaches(double pathDeg) => true;
        public double SharpestEdgeStep(double pathDeg) => 0.0;
        public double OverTheLimit(double pathDeg) => 0.0;
        public TurnedBodies BodiesAt(string planet, double pathDeg) => planet;

        public double WayOnExtraDegrees(double pathDeg, out double fromUT)
        {
            fromUT = double.NaN;
            return 0.0;
        }

        public List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double pathDeg) => turned;
        public IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg) => recorded;

        public bool MissesTheStation(double pathDeg) => false;

        public string Describe(double pathDeg)
            => "station=" + station.Pid.ToString(CultureInfo.InvariantCulture) + " psi=" + pathDeg.ToString("F3", CultureInfo.InvariantCulture);

        public override string ToString()
            => "station=" + station.Pid.ToString(CultureInfo.InvariantCulture) + (station.AsRecorded ? " as recorded" : "")
                + " " + station.Lap;
    }
}
