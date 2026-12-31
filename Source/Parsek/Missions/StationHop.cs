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
    // A first station on a tilted or stretched orbit is not turned with (NoTurn): the ship waits docked for whole laps of it, until the
    // second one stands where it was recorded, and flies on as recorded.
    //
    // On the way out what comes before is the ground, when the flight starts there: it leaves on the last pass of the first
    // station over the launch site. Nothing here names a body or knows a route. Pure.
    internal sealed class StationHop
    {
        // The passes of the second station tried after the ship came to the first one.
        private const int MostPasses = 64;
        // The passes over the ground tried before a time it leaves the first one.
        private const int MostPassesUp = 4;
        // The most laps of a first station that is not turned with, and how many are looked at for how seldom the second is in place.
        private const long MostLaps = 1200, LapsLookedAt = 3 * MostLaps;
        // Shorter than this the ship does not wait.
        private const double SameTimeSeconds = 1e-3;
        // The steps a stretched orbit's place is settled in.
        private const int MovedSteps = 4;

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
        // When the recorded ship was on its own beside the first station.
        private readonly double undocksUT;
        private readonly LoopPathTurn pathTurn;

        internal StationHop(
            StationOverhead passes, StationTurn turn, LowOrbitWait beside, double undocksUT, double onTheWayUT, StationOverhead overGround,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet)
        {
            Passes = passes;
            Turn = turn;
            Beside = beside;
            this.undocksUT = undocksUT;
            OnTheWayUT = onTheWayUT;
            this.overGround = overGround;
            groundTurnRate = 2.0 * Math.PI / planet.RotationPeriod;
            double rate = groundTurnRate;
            pathTurn = new LoopPathTurn(null, null, new Dictionary<string, Func<double, double>>(StringComparer.Ordinal)
            {
                [planet.BodyName] = offset => Math.Abs(offset) < 1.0 ? 1.0 : turn.Radians(offset) / (rate * offset),
            });
        }

        /// <summary>For a ship on its way out past a first station it does not turn with: it leaves that one on a lap that has the second in
        /// place, and waits there until it goes on as recorded.</summary>
        internal sealed class WaitAtTheSecond
        {
            /// <summary>The docked wait at the second station, for whole laps of it; null where the ship waits in a low orbit beside it.</summary>
            public LowOrbitWait Docked;
            /// <summary>How far the first station is ahead of its recorded place, and how long the second takes for a lap.</summary>
            public double FirstBiasSeconds, LapSeconds;
        }

        /// <summary>Null for every other hop.</summary>
        internal WaitAtTheSecond AtTheSecond { get; set; }

        /// <summary>The waits of a ship that leaves the second station <paramref name="offsetSeconds"/> later than recorded, at its recorded place:
        /// there, since the last lap of the first that has both in place, and docked at the first, where it comes from the ground. From
        /// <paramref name="lowOrbit"/> it goes on <paramref name="seconds"/> later and <paramref name="turnRadians"/> further round. False when
        /// that lap is too long ago. Pure.</summary>
        internal bool TryComeToTheSecondBefore(
            double offsetSeconds, LowOrbitWait lowOrbit, double seconds, double turnRadians, out LadderCircling atTheSecond, out LadderCircling atTheFirst)
        {
            atTheSecond = atTheFirst = null;
            double leaves = PhaseGrid.Floor(offsetSeconds + SameTimeSeconds, -AtTheSecond.FirstBiasSeconds, Turn.PeriodSeconds) * Turn.PeriodSeconds - AtTheSecond.FirstBiasSeconds;
            for (; offsetSeconds - leaves < (LadderCircling.MaxLaps - 1) * AtTheSecond.LapSeconds; leaves -= Turn.PeriodSeconds)
            {
                double all = offsetSeconds - leaves + seconds;
                atTheSecond = null;
                if (IsInTimeAfter(leaves) && (!(all > SameTimeSeconds) || TryWaitAtTheSecond(lowOrbit, all, turnRadians, 1, out atTheSecond))
                    && TryComeUpBefore(leaves, out atTheFirst))
                    return true;
            }
            return false;
        }

        /// <summary>The wait of <paramref name="seconds"/> at the second station in the <paramref name="laps"/> a launch left with, whatever that
        /// station's lap is by now; with one or none known, as many as fit. Pure.</summary>
        internal bool TryWaitAtTheSecond(LowOrbitWait lowOrbit, double seconds, double turnRadians, long laps, out LadderCircling wait)
        {
            wait = null;
            laps = laps > 1 ? laps : (long)Math.Round(seconds / AtTheSecond.LapSeconds);
            return AtTheSecond.Docked == null ? lowOrbit != null && lowOrbit.TryMakeBesideForLaps(laps, seconds, turnRadians, out wait)
                : laps > 0 && AtTheSecond.Docked.TryMakeLaps(laps, seconds, out wait);
        }

        /// <summary>True where the ship leaves the first station after whole laps of it alone, on a path that is not turned.</summary>
        internal bool InWholeLaps => Turn is NoTurn;

        /// <summary>Of a hop <see cref="InWholeLaps"/>: whether the second station is in place at least once in <see cref="MostLaps"/> laps of the
        /// first, whenever the ship comes there. Pure.</summary>
        internal bool ComesOftenEnough()
        {
            long last = -1;
            for (long lap = 0; lap < LapsLookedAt; lap++)
                if (IsInTimeAfter(lap * Turn.PeriodSeconds))
                    last = lap;
                else if (lap - last > MostLaps)
                    return false;
            return true;
        }

        private bool IsInTimeAfter(double leavesSeconds) => Passes.IsInTime(Passes.LeftoverOrNaN(leavesSeconds, 0.0));

        /// <summary>How the path is turned up to the second station, where it was turned by <paramref name="before"/> up to the
        /// first. Pure.</summary>
        internal LoopPathTurn PathTurnAfter(LoopPathTurn before)
            => InWholeLaps && overGround == null ? before : Beside == null ? pathTurn : before.Between(double.NaN, null, Beside.LeaveUT, pathTurn);

        /// <summary>How late a ship that leaves the ground so much later than recorded is at the first station. Pure.</summary>
        internal double LateAtFirst(double offsetSeconds) => overGround?.LeftoverOrNaN(offsetSeconds) ?? 0.0;

        /// <summary>How late a ship that leaves the first station so much later than recorded is at the second, where the first was
        /// moved <paramref name="movedSeconds"/> ahead since. Pure.</summary>
        internal double LateAtSecond(double offsetSeconds, double movedSeconds)
            => Passes.LeftoverOrNaN(offsetSeconds, Turn.Radians(offsetSeconds - movedSeconds));

        // A ship that has left flies on as it left: its path is turned as the first station stood then. A launch comes to
        // that station in its place, so what it is late there now is how far the station was moved since.

        /// <summary>How far the first station was moved ahead since a ship came to it from the ground
        /// <paramref name="offsetSeconds"/> later than recorded. Pure.</summary>
        internal double MovedSinceItCame(double offsetSeconds)
            => overGround != null && overGround.TryReadPass(offsetSeconds, out double late, out _) ? late : 0.0;

        /// <summary>The same since a ship left it <paramref name="offsetSeconds"/> later than recorded, whose path up to the second
        /// station was turned by <paramref name="turnRadians"/>. Pure.</summary>
        internal double MovedSinceItLeft(double offsetSeconds, double turnRadians)
        {
            double moved = 0.0;
            for (int i = 0; i < MovedSteps; i++)
                moved += Math.IEEERemainder(Turn.Radians(offsetSeconds - moved) - turnRadians, 2.0 * Math.PI) / Turn.Rate;
            return moved;
        }

        /// <summary>How much further than the station stands now the path of such a ship is turned, in seconds of the planet's
        /// turning. Pure.</summary>
        internal double TurnedFurtherSeconds(double offsetSeconds, double movedSeconds)
            => movedSeconds == 0.0 ? 0.0 : (Turn.Radians(offsetSeconds - movedSeconds) - Turn.Radians(offsetSeconds)) / groundTurnRate;

        /// <summary>The docked wait at the first station of a ship that comes from the ground and leaves that station
        /// <paramref name="offsetSeconds"/> later than recorded; null for none. False when it cannot leave there then, or comes
        /// up on no pass before. Pure.</summary>
        internal bool TryComeUpBefore(double offsetSeconds, out LadderCircling wait)
        {
            wait = null;
            if (!Turn.TakesTheShipAlong(offsetSeconds))
                return false;
            if (Beside == null)
                return true;
            // On a stretched orbit the station can be in its place at the dock and too far ahead or behind at the undock.
            double comes = offsetSeconds + 2.0 * SameTimeSeconds;
            for (int i = 0; i < MostPassesUp; i++)
            {
                comes = overGround.LastPassBefore(comes - SameTimeSeconds);
                if (double.IsNaN(overGround.LeftoverOrNaN(comes)))
                    return false;
                if (Turn.GapMeters(undocksUT, comes, groundTurnRate * comes) <= StationLeaveBlend.MaxGapAtLeaveMeters)
                    return TryWait(offsetSeconds - comes, offsetSeconds, out wait);
            }
            return false;
        }

        /// <summary>The docked wait at the first station of a ship that comes there from its moon
        /// <paramref name="offsetSeconds"/> later than recorded, until the second comes by. False when it does not within
        /// reach. Pure.</summary>
        internal bool TryFlyOn(double offsetSeconds, out LadderCircling wait)
        {
            wait = null;
            if (InWholeLaps)
            {
                long laps = 0;
                while (laps <= MostLaps && !IsInTimeAfter(offsetSeconds + laps * Turn.PeriodSeconds))
                    laps++;
                double leavesAt = offsetSeconds + laps * Turn.PeriodSeconds;
                return laps <= MostLaps && Turn.TakesTheShipAlong(leavesAt) && TryWait(leavesAt - offsetSeconds, leavesAt, out wait);
            }
            long next = (long)Math.Floor((offsetSeconds + Passes.BiasSeconds) / Passes.PeriodSeconds);
            for (int i = 0; i <= MostPasses; i++)
                if (Passes.TryReadExactPass(next + i, out double leaves) && leaves > offsetSeconds - SameTimeSeconds && Turn.TakesTheShipAlong(leaves)
                    && TryWait(leaves - offsetSeconds, leaves, out wait))
                    return true;
            return false;
        }

        /// <summary>The docked wait of so many seconds that ends as the ship leaves the first station
        /// <paramref name="leavesSeconds"/> later than recorded. False when no orbit near the station's takes it to its place in that
        /// time. Pure.</summary>
        private bool TryWait(double seconds, double leavesSeconds, out LadderCircling wait)
            => TryWait(seconds, leavesSeconds, 0.0, out wait, out bool exact) && exact;

        /// <summary>That of a launch that waited so, at a station moved <paramref name="movedSeconds"/> ahead since: the nearest there is
        /// now. Of a hop <see cref="InWholeLaps"/> it is the <paramref name="laps"/> it left with, whatever the station's lap is by now; with
        /// one or none known, as many as fit. Pure.</summary>
        internal bool TryWaitAgain(double seconds, double leavesSeconds, double movedSeconds, long laps, out LadderCircling wait)
            => !InWholeLaps ? TryWait(seconds, leavesSeconds, movedSeconds, out wait, out _)
                : overGround != null ? TryWaitForItsPlace(seconds, leavesSeconds, laps, out wait)
                : laps > 1 ? Beside.TryMakeLaps(laps, seconds, out wait) : TryWait(seconds, leavesSeconds, movedSeconds, out wait, out _);

        // Up from the ground the path is turned with that, and the ship leaves the first station at its recorded place.
        private bool TryWaitForItsPlace(double seconds, double leavesSeconds, long laps, out LadderCircling wait)
        {
            wait = null;
            return !(seconds > SameTimeSeconds)
                || Beside.TryMakeUpToThePlace(laps, seconds, -groundTurnRate * (leavesSeconds - seconds), Turn.PeriodSeconds, out wait);
        }

        private bool TryWait(double seconds, double leavesSeconds, double movedSeconds, out LadderCircling wait, out bool exact)
        {
            wait = null;
            exact = true;
            if (InWholeLaps && overGround != null)
                return TryWaitForItsPlace(seconds, leavesSeconds, 1, out wait);
            if (InWholeLaps)
                return !(seconds > SameTimeSeconds) || Beside.TryMakeLaps(Math.Max(1L, (long)Math.Round(seconds / Turn.PeriodSeconds)), seconds, out wait);
            double comes = leavesSeconds - seconds;
            double cameTurned = overGround == null ? Turn.Radians(comes - movedSeconds) : groundTurnRate * comes;
            return !(seconds > SameTimeSeconds) || (Beside != null
                && Beside.TryMakeBeside(seconds, Turn.Radians(leavesSeconds - movedSeconds) - cameTurned, Math.Abs(Turn.Rate), out wait, out exact));
        }

        public override string ToString()
            => "second=[" + Passes + "] first over the ground=[" + (overGround?.ToString() ?? "no") + "] docked=[" + (Beside?.ToString() ?? "starts there")
                + "] on from " + OnTheWayUT.ToString("F2", CultureInfo.InvariantCulture) + (InWholeLaps ? " after whole laps of the first" : "") + (AtTheSecond == null ? "" : ", waits at the second");
    }
}
