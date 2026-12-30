using System;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// How far a station has gone round its body since the ship left it, and so how far the path that ship flies from
    /// it is turned about the body's axis (<see cref="TurnedStationsLaunch"/>, <see cref="StationHop"/>). A round, level station takes the ship
    /// along to any place of its orbit. A tilted or stretched one stands off the turned place there, and a launch
    /// that would leave it too far off is not taken, by the limits a station is met with
    /// (<see cref="StationOverhead"/>). Pure.
    /// </summary>
    internal sealed class StationTurn
    {
        private const double TwoPi = 2.0 * Math.PI;
        // The places of a lap looked at for one the station can be left from.
        private const int PlacesPerLap = 360;

        private readonly TwoBodyOrbit orbit;
        private readonly Vector3d left, leftVelocity;
        private readonly double leavesUT, biasSeconds, missLimitMeters, slantLimit, aheadRadians;

        internal string BodyName { get; }
        internal double PeriodSeconds { get; }

        /// <summary>How fast the station goes round the body's axis (radians per second, signed).</summary>
        internal double Rate { get; }

        private StationTurn(
            in TwoBodyOrbit orbit, in StationLiveOrbit live, in StationMeetingPoint meeting, double biasSeconds, double leavesUT, double mostMeters)
        {
            this.orbit = orbit;
            this.leavesUT = leavesUT;
            this.biasSeconds = biasSeconds;
            BodyName = live.Elements.bodyName;
            PeriodSeconds = orbit.Period;
            // Where the recording had the station: the live one is so many seconds of its lap ahead of it.
            orbit.GetStateAtUT(leavesUT - biasSeconds, out left, out leftVelocity);
            Rate = TwoPi / orbit.Period * Math.Sign(left.x * leftVelocity.y - left.y * leftVelocity.x);
            // The place it is left at is read off its orbit of now: on another side of the lap a push shows twice.
            StationOrbitMatch.DriftOf(meeting, live, orbit, out double pushed, out double pushedSpeed);
            missLimitMeters = Math.Min(mostMeters, 2.0 * pushed + StationOrbitMatch.ComputeMoveLimitMeters(
                live.Elements.semiMajorAxis, live.Elements.eccentricity, live.BodyGravParameter, left.magnitude,
                StationOrbitMatch.StationMoveToleranceDeltaV));
            slantLimit = StationOverhead.SlantLimit + 2.0 * pushedSpeed / leftVelocity.magnitude;
            aheadRadians = AngleAt(0.0, 0.0);
        }

        /// <summary>The turn of a ship that leaves <paramref name="live"/> at the recorded instant
        /// <paramref name="leavesUT"/>, that station <paramref name="biasSeconds"/> ahead of the recording
        /// (<see cref="StationOrbitMatchResult.BiasSeconds"/>). Null with <paramref name="reason"/> when it has no
        /// orbit that goes round the body's axis. <paramref name="meeting"/>: where it was met, which tells how far it was
        /// pushed since. <paramref name="mostMeters"/>: the most it may stand off the turned place
        /// where the path begins, when that is less than a station that is met may. Pure.</summary>
        internal static StationTurn TryBuild(
            in StationLiveOrbit live, in StationMeetingPoint meeting, double biasSeconds, double leavesUT, out string reason,
            double mostMeters = double.PositiveInfinity)
        {
            reason = "the station the ship leaves has no orbit to read";
            if (!live.Found || live.OnSurface || double.IsNaN(biasSeconds + leavesUT) || double.IsInfinity(biasSeconds + leavesUT)
                || !(live.Elements.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(live.Elements, live.BodyGravParameter, out TwoBodyOrbit orbit)
                || !(orbit.Period > 0.0))
                return null;
            var turn = new StationTurn(orbit, live, meeting, biasSeconds, leavesUT, mostMeters);
            reason = turn.Rate != 0.0 ? null : "the station the ship leaves goes over the poles";
            return reason == null ? turn : null;
        }

        /// <summary>The angle (radians, about the body's axis) the station has gone round for a ship that leaves it
        /// <paramref name="offsetSeconds"/> later than recorded, whole laps counted. Pure.</summary>
        internal double Radians(double offsetSeconds) => AngleAt(offsetSeconds, aheadRadians);

        // The turn nearest to the mean one of a station so far ahead: half a lap ahead it would else jump by a whole turn.
        private double AngleAt(double offsetSeconds, double ahead)
        {
            orbit.GetStateAtUT(leavesUT + offsetSeconds, out Vector3d at, out _);
            double mean = Rate * offsetSeconds + ahead;
            return mean + Math.IEEERemainder(Math.Atan2(left.x * at.y - left.y * at.x, left.x * at.x + left.y * at.y) - mean, TwoPi);
        }

        /// <summary>How far the station is so long after <paramref name="recordedUT"/> from where it was in the recording then, turned by
        /// <paramref name="angle"/> (radians). Pure.</summary>
        internal double GapMeters(double recordedUT, double offsetSeconds, double angle)
        {
            orbit.GetStateAtUT(recordedUT + offsetSeconds, out Vector3d at, out _);
            orbit.GetStateAtUT(recordedUT - biasSeconds, out Vector3d was, out _);
            return (at - StationOverhead.Turned(was, angle)).magnitude;
        }

        /// <summary>Whether the turned path begins at the station then: it stands no farther from there, and goes no
        /// other way, than a station that is met may. Pure.</summary>
        internal bool TakesTheShipAlong(double offsetSeconds) => IsWhereAPathBegins(offsetSeconds, Radians(offsetSeconds));

        /// <summary>The same for a path turned by <paramref name="angle"/> (radians), whatever turned it. Pure.</summary>
        internal bool IsWhereAPathBegins(double offsetSeconds, double angle)
        {
            orbit.GetStateAtUT(leavesUT + offsetSeconds, out Vector3d at, out Vector3d velocity);
            return (at - StationOverhead.Turned(left, angle)).magnitude <= missLimitMeters
                && (velocity - StationOverhead.Turned(leftVelocity, angle)).magnitude <= slantLimit * leftVelocity.magnitude;
        }

        /// <summary>The first time from <paramref name="offsetSeconds"/> on at which the station takes the ship along: at
        /// once from a round, level orbit, and in its recorded place, less than a lap later, from any. Pure.</summary>
        internal double NextToLeaveAt(double offsetSeconds)
        {
            double inPlace = PhaseGrid.Ceil(offsetSeconds, -biasSeconds, PeriodSeconds) * PeriodSeconds - biasSeconds;
            for (double at = offsetSeconds; at < inPlace; at += PeriodSeconds / PlacesPerLap)
                if (TakesTheShipAlong(at))
                    return at;
            return inPlace;
        }

        /// <summary>How the path turns while it goes with this station: its angle over the one the ground, which
        /// takes <paramref name="daySeconds"/> for a turn, has turned by. Pure.</summary>
        internal double ShareOfTheGround(double offsetSeconds, double daySeconds)
            => Math.Abs(offsetSeconds) >= 1.0 ? Radians(offsetSeconds) / TwoPi * daySeconds / offsetSeconds : Rate * daySeconds / TwoPi;

        public override string ToString()
            => "lap=" + PeriodSeconds.ToString("F2", CultureInfo.InvariantCulture) + "s";
    }
}
