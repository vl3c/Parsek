using System;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// The live orbit of a station a looped arrival is turned to: what the arrival turns about, and how long the
    /// station takes to go round by the turn. On a stretched orbit those are two angles, because the station is faster
    /// where it is lower, so the ship comes when the station is really there. What a turn cannot follow is its height:
    /// <see cref="MissShare"/>, which the last stretch before the dock takes up. Immutable, pure.
    /// </summary>
    internal sealed class StationLap
    {
        /// <summary>The furthest the station may stand from the turned arrival, as a share of its distance from the
        /// planet's centre: an orbit about 25% stretched. A choice of the build, not a ruling: the ship slides over to the station
        /// before the dock (<see cref="StationArriveSlide"/>).</summary>
        internal const double MaxMissShare = 0.5;

        /// <summary>The same in 1.0.6, whose launches a loop that ran then finishes.</summary>
        internal const double MaxMissShareOf106 = 0.05;

        private const int LapSteps = 24;
        private const double Degree = Math.PI / 180.0;

        private readonly double eccentricity, recordedMean, recordedTrue;
        private readonly int direction;

        /// <summary>+1 when the station goes round with the axis the arrival turns about, -1 against it.</summary>
        internal int Direction => direction;
        internal double Eccentricity => eccentricity;

        /// <summary>The normal of the station's own orbit, which a tilted one turns about; null for the planet's
        /// pole.</summary>
        internal LaunchTurnAxis Axis { get; private set; }
        /// <summary>The worst miss of a turn, as a share of the distance.</summary>
        internal double MissShare { get; private set; }

        /// <summary><see cref="MissShare"/> without what a push since the recorded flight made of it: that never stops a flight
        /// (<see cref="Missions.StationOrbitMatch.MostPushMetersPerSecond"/>), and the coast to the station takes it up.</summary>
        internal double StretchedShare { get; private set; }

        // How much of the miss is the tilt of an orbit that is turned about the planet's pole all the same: no stretch, so
        // the wider limit is not for it.
        private double tiltedShare;

        /// <summary>Whether a turned arrival may be timed to it, by the limit of 1.0.6 or today's.</summary>
        internal bool IsFollowed(bool asOf106)
            => StretchedShare <= (asOf106 || !(tiltedShare <= MaxMissShareOf106) ? MaxMissShareOf106 : MaxMissShare);

        /// <summary>What such a push made of it.</summary>
        internal double PushedShare => MissShare - StretchedShare;

        private StationLap(double eccentricity, double recordedMean, int direction)
        {
            this.eccentricity = eccentricity;
            this.recordedMean = recordedMean;
            this.direction = direction;
            recordedTrue = TrueAt(recordedMean);
        }

        /// <summary>Reads the station from its live orbit (stored elements); null when that is no closed orbit.
        /// <paramref name="passUT"/> is when it passes the place the flight docked at. The planet's pole is asked first,
        /// and an orbit it does not carry is turned about its own normal, unless <paramref name="aboutThePole"/>: an arrival
        /// that comes down to the ground can turn no other way. <paramref name="pushedShare"/> is how much of its
        /// distance from the planet's centre a push since the recorded flight may account for. Pure.</summary>
        internal static StationLap TryRead(
            in OrbitSegment orbit, in TrajectoryMath.BoundaryFrame.BodyRotation planet, double passUT,
            bool aboutThePole = false, double pushedShare = 0.0)
        {
            if (!(orbit.eccentricity < 1.0) || double.IsNaN(passUT)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, planet.GravParameter, out TwoBodyOrbit path)
                || !(path.Period > 0.0))
                return null;
            double mean = orbit.meanAnomalyAtEpoch + 2.0 * Math.PI * ((passUT - orbit.epoch) / path.Period % 1.0);
            var pole = new StationLap(orbit.eccentricity, mean, Math.Cos(orbit.inclination * Degree) < 0.0 ? -1 : 1);
            pole.MissShare = pole.WorstMissShare(path, passUT, new Vector3d(0.0, 0.0, 1.0));
            pole.StretchedShare = pole.MissShare - pushedShare;
            if (pole.MissShare <= LaunchStation.MaxMissShare)
                return pole;
            Vector3d normal = TrajectoryMath.AxisTurn.OrbitNormal(orbit.inclination, orbit.longitudeOfAscendingNode);
            var own = new StationLap(orbit.eccentricity, mean, 1)
                { Axis = new LaunchTurnAxis(normal, planet.InitialRotationDeg, 0.0) };
            own.MissShare = own.WorstMissShare(path, passUT, normal);
            own.StretchedShare = own.MissShare - pushedShare;
            pole.tiltedShare = pole.MissShare - own.MissShare;
            return aboutThePole ? pole : own;
        }

        /// <summary>How far the clock lets the station go on (its share of a lap, in degrees) for it to stand over an
        /// arrival turned by <paramref name="pathDeg"/>, in (-180, 180]; 0 for 0. Pure.</summary>
        internal double ClockDegrees(double pathDeg)
            => pathDeg == 0.0 || double.IsNaN(pathDeg) || double.IsInfinity(pathDeg)
                ? 0.0 : Wrap180((MeanAt(recordedTrue + direction * pathDeg * Degree) - recordedMean) / Degree);

        /// <summary>The other way round: the turn of the arrival that has the station over it once the clock has let it
        /// go on by <paramref name="clockDeg"/>, in (-180, 180]. Pure.</summary>
        internal double PathDegrees(double clockDeg)
            => clockDeg == 0.0 || double.IsNaN(clockDeg) || double.IsInfinity(clockDeg)
                ? 0.0 : Wrap180(direction * (TrueAt(recordedMean + clockDeg * Degree) - recordedTrue) / Degree);

        /// <summary>What tells one reading from another: a window built with it is kept by them.</summary>
        internal double[] TellsApart
            => new[] { eccentricity, Wrap180(recordedMean / Degree), direction };

        /// <summary>Both read the same orbit, to the noise of a live reading; two unread ones do too. Pure.</summary>
        internal static bool Same(StationLap a, StationLap b)
        {
            if (a == null || b == null)
                return a == b;
            double[] x = a.TellsApart, y = b.TellsApart;
            return Math.Abs(x[0] - y[0]) <= SameEccentricity && Math.Abs(Wrap180(x[1] - y[1])) <= SameDegrees
                && x[2] == y[2];
        }

        // Its own copy: calling OrbitArrivalTurn's would close a ring of types with the arrival that reads this class.
        private static double Wrap180(double deg)
        {
            double d = deg % 360.0;
            return d > 180.0 ? d - 360.0 : d <= -180.0 ? d + 360.0 : d;
        }

        private const double SameEccentricity = 1e-6, SameDegrees = 1e-3;

        private double MeanAt(double trueAnomaly)
        {
            double e = 2.0 * Math.Atan2(
                Math.Sqrt(1.0 - eccentricity) * Math.Sin(trueAnomaly / 2.0),
                Math.Sqrt(1.0 + eccentricity) * Math.Cos(trueAnomaly / 2.0));
            return e - eccentricity * Math.Sin(e);
        }

        private double TrueAt(double mean)
        {
            double m = Math.IEEERemainder(mean, 2.0 * Math.PI);
            double e = eccentricity < 0.8 ? m : Math.PI * Math.Sign(m);
            for (int i = 0; i < 50; i++)
            {
                double step = (e - eccentricity * Math.Sin(e) - m) / (1.0 - eccentricity * Math.Cos(e));
                e -= step;
                if (Math.Abs(step) < 1e-13)
                    break;
            }
            return 2.0 * Math.Atan2(
                Math.Sqrt(1.0 + eccentricity) * Math.Sin(e / 2.0), Math.Sqrt(1.0 - eccentricity) * Math.Cos(e / 2.0));
        }

        private double WorstMissShare(TwoBodyOrbit path, double passUT, Vector3d about)
        {
            Vector3d at = path.GetPositionAtUT(passUT);
            double worst = 0.0;
            for (int step = 1; step < LapSteps; step++)
            {
                double turned = step * 360.0 / LapSteps;
                worst = Math.Max(worst, (TrajectoryMath.AxisTurn.About(about, turned).Rotate(at)
                    - path.GetPositionAtUT(passUT + ClockDegrees(turned) / 360.0 * path.Period)).magnitude);
            }
            return worst / at.magnitude;
        }

        public override string ToString()
            => (Axis != null ? "turns about its own orbit" : "turns about the pole") + " miss="
                + (100.0 * MissShare).ToString("F2", CultureInfo.InvariantCulture) + "%";
    }
}
