using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // From a station round a planet on to a second one round it, on the way to its moon or after the way home from it (rules
    // file section 6, plan-route-catch-up-hop.md section 11).
    //
    // The two stations go round at different rates, so the way between them can be flown each time the second one stands to the
    // first as recorded. Seen from the first station that is a pass overhead: the path between them is turned as far as the
    // first has gone round since (StationTurn), and the second passes the turned place of the dock once each time it has
    // gained a lap (StationOverhead). A ship that comes to the first station waits for that docked there.
    //
    // On the way out what comes before is the ground, when the flight starts there: it leaves on the last pass of the first
    // station over the launch site. Nothing here names a body or knows a route. Pure.
    internal sealed class StationHop
    {
        // The passes of the second station tried after the ship came to the first one.
        private const int MostPasses = 64;
        // Shorter than this the ship does not wait.
        private const double SameTimeSeconds = 1e-3;

        /// <summary>When the second station stands to the first as recorded.</summary>
        internal readonly StationOverhead Passes;
        /// <summary>How the path between the two is turned.</summary>
        internal readonly StationTurn Turn;
        /// <summary>The docked wait at the first station; null for a flight that starts there.</summary>
        internal readonly LowOrbitWait Beside;
        /// <summary>A recorded instant on the way between them.</summary>
        internal readonly double OnTheWayUT;

        // When the first station passes over the launch site as recorded; null for a flight that does not come from the ground.
        private readonly StationOverhead overGround;
        private readonly double groundTurnRate;
        private readonly LoopPathTurn pathTurn;

        internal StationHop(
            StationOverhead passes, StationTurn turn, LowOrbitWait beside, double onTheWayUT, StationOverhead overGround,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet)
        {
            Passes = passes;
            Turn = turn;
            Beside = beside;
            OnTheWayUT = onTheWayUT;
            this.overGround = overGround;
            groundTurnRate = 2.0 * Math.PI / planet.RotationPeriod;
            double rate = groundTurnRate;
            pathTurn = new LoopPathTurn(null, null, new Dictionary<string, Func<double, double>>(StringComparer.Ordinal)
            {
                [planet.BodyName] = offset => Math.Abs(offset) < 1.0 ? 1.0 : turn.Radians(offset) / (rate * offset),
            });
        }

        /// <summary>How the path is turned up to the second station, where it was turned by <paramref name="before"/> up to the
        /// first. Pure.</summary>
        internal LoopPathTurn PathTurnAfter(LoopPathTurn before)
            => Beside == null ? pathTurn : before.Between(double.NaN, null, Beside.LeaveUT, pathTurn);

        /// <summary>How late a ship that leaves the ground so much later than recorded is at the first station. Pure.</summary>
        internal double LateAtFirst(double offsetSeconds) => overGround?.LeftoverOrNaN(offsetSeconds) ?? 0.0;

        /// <summary>How late a ship that leaves the first station so much later than recorded is at the second. Pure.</summary>
        internal double LateAtSecond(double offsetSeconds) => Passes.LeftoverOrNaN(offsetSeconds);

        /// <summary>The docked wait at the first station of a ship that comes from the ground and leaves that station
        /// <paramref name="offsetSeconds"/> later than recorded; null for none. False when it cannot leave there then, or comes
        /// up on no pass before. Pure.</summary>
        internal bool TryComeUpBefore(double offsetSeconds, out LadderCircling wait)
        {
            wait = null;
            if (!Turn.IsNearPlace(offsetSeconds))
                return false;
            if (Beside == null)
                return true;
            double comes = overGround.LastPassBefore(offsetSeconds + SameTimeSeconds);
            return !double.IsNaN(overGround.LeftoverOrNaN(comes)) && TryWait(offsetSeconds - comes, offsetSeconds, out wait);
        }

        /// <summary>The docked wait at the first station of a ship that comes there from its moon
        /// <paramref name="offsetSeconds"/> later than recorded, until the second comes by. False when it does not within
        /// reach. Pure.</summary>
        internal bool TryFlyOn(double offsetSeconds, out LadderCircling wait)
        {
            wait = null;
            long next = (long)Math.Floor((offsetSeconds + Passes.BiasSeconds) / Passes.PeriodSeconds);
            for (int i = 0; i <= MostPasses; i++)
                if (Passes.TryReadExactPass(next + i, out double leaves) && leaves > offsetSeconds - SameTimeSeconds && Turn.IsNearPlace(leaves))
                    return TryWait(leaves - offsetSeconds, leaves, out wait);
            return false;
        }

        /// <summary>The docked wait of so many seconds that ends as the ship leaves the first station
        /// <paramref name="leavesSeconds"/> later than recorded. Pure.</summary>
        internal bool TryWait(double seconds, double leavesSeconds, out LadderCircling wait)
        {
            wait = null;
            double cameTurned = overGround == null ? 0.0 : groundTurnRate * (leavesSeconds - seconds);
            return !(seconds > SameTimeSeconds) || (Beside != null && Beside.TryMake(seconds, Turn.Radians(leavesSeconds) - cameTurned, out wait));
        }

        public override string ToString()
            => "second=[" + Passes + "] first over the ground=[" + (overGround?.ToString() ?? "no") + "] docked=[" + (Beside?.ToString() ?? "starts there")
                + "] on from " + OnTheWayUT.ToString("F2", CultureInfo.InvariantCulture);
    }

    /// <summary>How far a station has gone round its planet's axis from where a flight left it, so long after: the turn of a path that
    /// goes on from there. It runs evenly on a round orbit and a little ahead or behind on a stretched one. Pure.</summary>
    internal sealed class StationTurn
    {
        private const double TwoPi = 2.0 * Math.PI;

        private readonly BallisticExtrapolator.TwoBodyOrbit orbit;
        private readonly double leavesUT;
        // The station's place and way where the recorded flight left it.
        private readonly Vector3d place, velocity;
        private readonly double fromAngle, missLimitMeters;

        /// <summary>The mean of it (radians per second, signed).</summary>
        internal double Rate { get; }
        /// <summary>The turn at no delay: what the station is ahead of the recording.</summary>
        internal double AheadRadians { get; }

        private StationTurn(BallisticExtrapolator.TwoBodyOrbit orbit, in StationLiveOrbit live, double leavesUT, double biasSeconds)
        {
            this.orbit = orbit;
            this.leavesUT = leavesUT;
            orbit.GetStateAtUT(leavesUT - biasSeconds, out place, out velocity);
            fromAngle = Math.Atan2(place.y, place.x);
            Rate = TwoPi / orbit.Period * Math.Sign(place.x * velocity.y - place.y * velocity.x);
            AheadRadians = Rate * biasSeconds;
            missLimitMeters = StationOrbitMatch.ComputeMoveLimitMeters(
                live.Elements.semiMajorAxis, live.Elements.eccentricity, live.BodyGravParameter, place.magnitude, StationOrbitMatch.StationMoveToleranceDeltaV);
        }

        /// <summary>The live station <paramref name="live"/>, <paramref name="biasSeconds"/> ahead of the recording, which the flight left at
        /// <paramref name="leavesUT"/>. Null when its orbit does not propagate. Pure.</summary>
        internal static StationTurn TryBuild(in StationLiveOrbit live, double leavesUT, double biasSeconds)
            => live.Found && !live.OnSurface && live.Elements.eccentricity < 1.0
                && BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(live.Elements, live.BodyGravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit)
                && orbit.Period > 0.0
                ? new StationTurn(orbit, live, leavesUT, biasSeconds) : null;

        /// <summary>The turn <paramref name="offsetSeconds"/> later than recorded, whole turns counted. Pure.</summary>
        internal double Radians(double offsetSeconds)
        {
            double mean = Rate * offsetSeconds + AheadRadians;
            orbit.GetStateAtUT(leavesUT + offsetSeconds, out Vector3d at, out _);
            double off = (Math.Atan2(at.y, at.x) - fromAngle - mean) % TwoPi;
            return mean + (off > Math.PI ? off - TwoPi : off < -Math.PI ? off + TwoPi : off);
        }

        /// <summary>Whether the station stands then where the turned path leaves it, and goes the same way: a tilted or stretched
        /// orbit only does at some points of its lap. Pure.</summary>
        internal bool IsNearPlace(double offsetSeconds)
        {
            double angle = Radians(offsetSeconds) % TwoPi, c = Math.Cos(angle), s = Math.Sin(angle);
            orbit.GetStateAtUT(leavesUT + offsetSeconds, out Vector3d at, out Vector3d goes);
            Vector3d Turned(in Vector3d v) => new Vector3d(c * v.x - s * v.y, s * v.x + c * v.y, v.z);
            return (at - Turned(place)).magnitude <= missLimitMeters && (goes - Turned(velocity)).magnitude <= StationOverhead.SlantLimit * velocity.magnitude;
        }
    }
}
