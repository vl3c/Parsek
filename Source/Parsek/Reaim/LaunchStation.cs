using System;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// The real station a flight to another planet leaves, for its launch times (<see cref="MoonLaunchTiming"/>):
    /// it is back at the recorded undock once a lap, and a launch a part of a lap later leaves it that part of a lap
    /// further on, with everything up to the planet's edge turned along: about the planet's pole when the orbit is
    /// level and about its own normal when it is tilted (<see cref="Lap"/>). An orbit too stretched for that
    /// (<see cref="StationLap.MaxMissShare"/>) points one way among the stars: the ship leaves on whole laps
    /// only, as recorded, and what is left to turn is a bend or a jump at the planet's edge. Immutable, pure.
    /// </summary>
    internal sealed class LaunchStation
    {
        /// <summary>The furthest the station may stand from where a turn puts it, as a share of its distance from the
        /// planet's centre, for the turn to go about the pole; and for one that goes round evenly, by the clock, as the
        /// launches from a station round a moon need it. The same 2% a ship may be moved across to a station
        /// (<c>StationOverhead.MaxCorrectionShare</c>), about 14 km in a low orbit round Kerbin.</summary>
        internal const double MaxMissShare = 0.02;

        private const int LapSteps = 12;

        internal uint Pid { get; }
        internal string Guid { get; }
        internal string Name { get; }
        /// <summary>It was moved or lost since: a loop leaves the recorded one, at the same launches.</summary>
        internal bool AsRecorded { get; private set; }
        /// <summary>One lap of the live station.</summary>
        internal double LapSeconds { get; }
        /// <summary>The recorded undock.</summary>
        internal double UndockUT { get; }
        /// <summary>How long after the recorded undock the live station passes that place, within half a lap.</summary>
        internal double LateSeconds { get; }
        /// <summary>No turn follows the station: the flight leaves on whole laps.</summary>
        internal bool WholeLapsOnly { get; }
        /// <summary>The normal of a tilted orbit a turn goes about; null for the planet's pole and when
        /// <see cref="WholeLapsOnly"/>.</summary>
        internal LaunchTurnAxis Axis => WholeLapsOnly ? null : Lap.Axis;
        /// <summary>How long the station takes to go round by a turn, and about what.</summary>
        internal StationLap Lap { get; }
        /// <summary>The station goes round the pole by the same angle in the same time, to <see cref="MaxMissShare"/>.</summary>
        internal bool GoesRoundEvenly { get; }

        private LaunchStation(uint pid, string guid, string name, double lapSeconds, double undockUT, double lateSeconds,
            bool wholeLapsOnly, StationLap lap, bool goesRoundEvenly)
        {
            Pid = pid;
            Guid = guid;
            Name = name;
            LapSeconds = lapSeconds;
            UndockUT = undockUT;
            LateSeconds = lateSeconds;
            WholeLapsOnly = wholeLapsOnly;
            Lap = lap;
            GoesRoundEvenly = goesRoundEvenly;
        }

        /// <summary>Reads the station from its live orbit; null when that cannot be read. Pure.</summary>
        /// <param name="orbit">The live orbit, stored elements.</param>
        /// <param name="passUT">When the live station passes the recorded place, near <paramref name="undockUT"/>.</param>
        internal static LaunchStation TryRead(uint pid, string guid, string name, in OrbitSegment orbit,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, double lapSeconds, double undockUT, double passUT,
            bool asRecorded = false, bool asOf106 = false)
        {
            if (!(lapSeconds > 0.0) || double.IsInfinity(lapSeconds) || double.IsNaN(passUT - undockUT)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, planet.GravParameter, out _))
                return null;
            StationLap lap = StationLap.TryRead(orbit, planet, passUT);
            if (lap == null)
                return null;
            bool wholeLaps = !(lap.MissShare <= (asOf106 ? StationLap.MaxMissShareOf106 : StationLap.MaxMissShare));
            bool evenly = MissShareOfATurn(orbit, planet, lapSeconds, passUT, out LaunchTurnAxis axis) <= MaxMissShare && axis == null;
            return new LaunchStation(pid, guid, name, lapSeconds, undockUT, passUT - undockUT, wholeLaps, lap, evenly)
                { AsRecorded = asRecorded };
        }

        /// <summary>How far, at worst over a lap, a station strays from where turning its place puts it, as a share of its
        /// distance; NaN when its orbit cannot be read. The planet's pole is asked first and leaves
        /// <paramref name="axis"/> null; an orbit it misses is asked for its own normal. Pure.</summary>
        internal static double MissShareOfATurn(in OrbitSegment orbit, in TrajectoryMath.BoundaryFrame.BodyRotation planet,
            double lapSeconds, double atUT, out LaunchTurnAxis axis)
        {
            axis = null;
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, planet.GravParameter, out TwoBodyOrbit path))
                return double.NaN;
            double miss = WorstMissShare(path, atUT, lapSeconds, new Vector3d(0.0, 0.0, 1.0));
            if (miss <= MaxMissShare)
                return miss;
            Vector3d normal = TrajectoryMath.AxisTurn.OrbitNormal(orbit.inclination, orbit.longitudeOfAscendingNode);
            axis = new LaunchTurnAxis(normal, planet.InitialRotationDeg, 0.0);
            return WorstMissShare(path, atUT, lapSeconds, normal);
        }

        // How far the station strays from where turning its place at the pass about an axis puts it, at worst over
        // a lap, as a share of its distance there.
        private static double WorstMissShare(TwoBodyOrbit path, double passUT, double lapSeconds, Vector3d about)
        {
            Vector3d at = path.GetPositionAtUT(passUT);
            double worst = 0.0;
            for (int step = 1; step <= LapSteps; step++)
                worst = Math.Max(worst, (TrajectoryMath.AxisTurn.About(about, step * 360.0 / LapSteps).Rotate(at)
                    - path.GetPositionAtUT(passUT + step * lapSeconds / LapSteps)).magnitude);
            return worst / at.magnitude;
        }

        /// <summary>The time between two launches from a station round a moon at which the station and the moon have
        /// gone round by the same angle since the recorded one: one lap as the planet sees it. Pure.</summary>
        internal double TurnStepSeconds(double moonPeriodSeconds) => 1.0 / (1.0 / LapSeconds - 1.0 / moonPeriodSeconds);

        /// <summary>How far the station has gone round, about <see cref="Axis"/> or the pole, since the recorded undock when
        /// the ship undocks <paramref name="launchShiftSeconds"/> later; 0 for one the flight leaves on whole laps. Pure.</summary>
        internal double DegreesSince(double launchShiftSeconds)
            => WholeLapsOnly ? 0.0 : Lap.PathDegrees(360.0 * ((launchShiftSeconds - LateSeconds) / LapSeconds % 1.0));

        /// <summary>The launches a flight from this station round a moon may stand on, turned with both. Pure.</summary>
        internal MoonGroundSteps StepsWithItsMoon(
            double moonPeriodSeconds, Func<long, double> wholeShift, Func<double, MoonTurnAnswer> solvesAt)
        {
            double step = TurnStepSeconds(moonPeriodSeconds);
            return new MoonGroundSteps(step, wholeShift, solvesAt, LateSeconds * step / LapSeconds);
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            return "station=" + Pid.ToString(ic) + (AsRecorded ? " as recorded" : "") + " late=" + LateSeconds.ToString("F2", ic) + "s "
                + (WholeLapsOnly ? "whole laps only" : Axis != null ? "turns about its own orbit" : "turns about the pole")
                + " miss=" + (100.0 * Lap.MissShare).ToString("F2", ic) + "%";
        }
    }
}
