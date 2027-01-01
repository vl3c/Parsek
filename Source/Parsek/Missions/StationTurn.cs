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
    internal class StationTurn
    {
        private const double TwoPi = 2.0 * Math.PI;
        // The places of a lap looked at for one the station can be left from.
        private const int PlacesPerLap = 360;

        private readonly TwoBodyOrbit orbit;
        private readonly Vector3d left, leftVelocity;
        private readonly double leavesUT, biasSeconds, slantLimit, aheadRadians;
        private double missLimitMeters;

        internal string BodyName { get; }
        internal double PeriodSeconds { get; }

        /// <summary>How fast the station goes round the body's axis (radians per second, signed).</summary>
        internal double Rate { get; }

        /// <summary>A path that leaves no station and goes round evenly with <paramref name="bodyName"/>.</summary>
        protected StationTurn(string bodyName, double periodSeconds)
        {
            BodyName = bodyName;
            PeriodSeconds = Math.Abs(periodSeconds);
            Rate = TwoPi / periodSeconds;
        }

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
        internal virtual double Radians(double offsetSeconds) => AngleAt(offsetSeconds, aheadRadians);

        // The turn nearest to the mean one of a station so far ahead: half a lap ahead it would else jump by a whole turn.
        private double AngleAt(double offsetSeconds, double ahead)
        {
            orbit.GetStateAtUT(leavesUT + offsetSeconds, out Vector3d at, out _);
            double mean = Rate * offsetSeconds + ahead;
            return mean + Math.IEEERemainder(Math.Atan2(left.x * at.y - left.y * at.x, left.x * at.x + left.y * at.y) - mean, TwoPi);
        }

        /// <summary>How far the station is so long after <paramref name="recordedUT"/> from where it was in the recording then, turned by
        /// <paramref name="angle"/> (radians). Pure.</summary>
        internal virtual double GapMeters(double recordedUT, double offsetSeconds, double angle)
        {
            orbit.GetStateAtUT(recordedUT + offsetSeconds, out Vector3d at, out _);
            orbit.GetStateAtUT(recordedUT - biasSeconds, out Vector3d was, out _);
            return (at - StationOverhead.Turned(was, angle)).magnitude;
        }

        /// <summary>Whether the turned path begins at the station then: it stands no farther from there, and goes no
        /// other way, than a station that is met may. Pure.</summary>
        internal virtual bool TakesTheShipAlong(double offsetSeconds) => IsWhereAPathBegins(offsetSeconds, Radians(offsetSeconds));

        /// <summary>The same station, left while it stands up to <paramref name="meters"/> from the turned place, when that is
        /// more than it may already: the ship is drawn from the one to the other as it leaves (<see cref="StationLeaveBlend"/>).
        /// Pure.</summary>
        internal virtual StationTurn LeftWithin(double meters)
        {
            if (!(meters > missLimitMeters))
                return this;
            var wider = (StationTurn)MemberwiseClone();
            wider.missLimitMeters = meters;
            return wider;
        }

        /// <summary>The same for a path turned by <paramref name="angle"/> (radians), whatever turned it. Pure.</summary>
        internal virtual bool IsWhereAPathBegins(double offsetSeconds, double angle)
        {
            orbit.GetStateAtUT(leavesUT + offsetSeconds, out Vector3d at, out Vector3d velocity);
            return (at - StationOverhead.Turned(left, angle)).magnitude <= missLimitMeters
                && (velocity - StationOverhead.Turned(leftVelocity, angle)).magnitude <= slantLimit * leftVelocity.magnitude;
        }

        /// <summary>The first time from <paramref name="offsetSeconds"/> on at which the station takes the ship along: at
        /// once from a round, level orbit, and in its recorded place, less than a lap later, from any. Pure.</summary>
        internal virtual double NextToLeaveAt(double offsetSeconds)
        {
            double inPlace = PhaseGrid.Ceil(offsetSeconds, -biasSeconds, PeriodSeconds) * PeriodSeconds - biasSeconds;
            for (double at = offsetSeconds; at < inPlace; at += PeriodSeconds / PlacesPerLap)
                if (TakesTheShipAlong(at))
                    return at;
            return inPlace;
        }

        /// <summary>How the path turns while it goes with this station: its angle over the one the ground, which
        /// takes <paramref name="daySeconds"/> for a turn, has turned by. Pure.</summary>
        internal virtual double ShareOfTheGround(double offsetSeconds, double daySeconds)
            => Math.Abs(offsetSeconds) >= 1.0 ? Radians(offsetSeconds) / TwoPi * daySeconds / offsetSeconds : Rate * daySeconds / TwoPi;

        public override string ToString()
            => "lap=" + PeriodSeconds.ToString("F2", CultureInfo.InvariantCulture) + "s";
    }

    /// <summary>The turn of a path that is not turned at all: the ship leaves the station on whole laps of it, at its recorded place. That
    /// holds for a station on any orbit. Pure.</summary>
    internal sealed class NoTurn : StationTurn
    {
        private readonly StationTurn station;

        internal NoTurn(StationTurn station) : base(station.BodyName, station.PeriodSeconds)
        {
            this.station = station;
        }

        internal override double Radians(double offsetSeconds) => 0.0;

        internal override bool TakesTheShipAlong(double offsetSeconds) => station.IsWhereAPathBegins(offsetSeconds, 0.0);

        internal override bool IsWhereAPathBegins(double offsetSeconds, double angle) => station.IsWhereAPathBegins(offsetSeconds, angle);

        internal override StationTurn LeftWithin(double meters) => new NoTurn(station.LeftWithin(meters));

        internal override double GapMeters(double recordedUT, double offsetSeconds, double angle) => station.GapMeters(recordedUT, offsetSeconds, angle);

        internal override double ShareOfTheGround(double offsetSeconds, double daySeconds) => 0.0;

        public override string ToString() => "whole laps, " + base.ToString();
    }

    /// <summary>The turn of a path that leaves the ground, a launch place or a base: it goes with the ground, which is under it
    /// at every instant. Pure.</summary>
    internal sealed class GroundTurn : StationTurn
    {
        // Two readings of one angle.
        private const double SameRadians = 1e-9;

        internal GroundTurn(string bodyName, double daySeconds) : base(bodyName, daySeconds)
        {
        }

        internal override double Radians(double offsetSeconds) => Rate * offsetSeconds;

        internal override bool TakesTheShipAlong(double offsetSeconds) => true;

        internal override bool IsWhereAPathBegins(double offsetSeconds, double angle)
            => Math.Abs(Math.IEEERemainder(angle - Radians(offsetSeconds), 2.0 * Math.PI)) <= SameRadians;

        internal override double NextToLeaveAt(double offsetSeconds) => offsetSeconds;

        internal override StationTurn LeftWithin(double meters) => this;

        internal override double ShareOfTheGround(double offsetSeconds, double daySeconds) => 1.0;

        public override string ToString() => "the ground";
    }
}
