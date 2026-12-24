using System;
using System.Collections.Generic;

namespace Parsek
{
    // The launches of a flight by way of a low orbit (LowOrbitLaunch) on the ladder's chains, a route's and a
    // loop's alike. The grid's steps are arrivals, so a launch stands its own wait before its step; the wait
    // is a held instant of the launch's clock (LoopInsert.Holds), and so is the one before a landing.
    internal sealed partial class MissionRelaunchSchedule
    {
        // An announced launch may move this far with a station's new reading: its wait moves with it.
        private const double LowOrbitMoveSlackSeconds = 1.0;

        // Launch and path meet here within a clock's rounding.
        private const double LowOrbitDustSeconds = 1e-5;

        private LoopPathTurn lowOrbitTurn, lowOrbitTurnStaysUp;

        /// <summary>What the launches wait for in the low orbit they begin with; null on every other
        /// schedule.</summary>
        internal LowOrbitLaunch LowOrbit => ladder?.Overhead as LowOrbitLaunch;

        /// <summary>How member <paramref name="member"/>'s path turns (<see cref="PathTurn"/>): one that stands
        /// on the ground turns with it at every instant, one that stays in orbit through the wait before
        /// another's landing keeps its turn.</summary>
        internal LoopPathTurn PathTurnOf(int member)
        {
            LowOrbitLaunch low = LowOrbit;
            if (low == null)
                return PathTurn;
            if (low.Stands(member))
                return LoopPathTurn.WithGround;
            return low.StaysUp(member)
                ? lowOrbitTurnStaysUp ?? (lowOrbitTurnStaysUp = MakeLowOrbitTurn(true)) : LowOrbitTurn;
        }

        // One object for the schedule's life: what draws with it tells a changed turn by it.
        private LoopPathTurn LowOrbitTurn => lowOrbitTurn ?? (lowOrbitTurn = MakeLowOrbitTurn(false));

        private LoopPathTurn MakeLowOrbitTurn(bool staysUp)
            => new LoopPathTurn(
                new Dictionary<string, double> { { LowOrbit.BodyName, 1.0 } },
                offset => LowOrbitShareAt(offset, staysUp));

        // Runs never overlap, so how far the drawn time is behind the clock names the launch.
        private double LowOrbitShareAt(double offsetSeconds, bool staysUp)
        {
            if (!LoopTurnBack.IsUsableOffset(offsetSeconds)
                || !TryGetLadderLaunchAtOrBefore(ladder.UT0 + offsetSeconds + LowOrbitDustSeconds, out LadderLaunch l))
                return 1.0;
            return LowOrbit.TurnSecondsAt(
                offsetSeconds, l.LaunchUT - ladder.UT0, l.LowOrbitSeconds, l.LandingSeconds, staysUp) / offsetSeconds;
        }

        // The wait of the launch that arrives at step k; not a number when none brings it into place.
        private double LowOrbitSecondsAt(long k)
            => LowOrbit?.WaitSecondsAt(k * ladder.OriginPeriodSeconds - ladder.OriginBiasSeconds) ?? 0.0;

        // A step of the grid says when the ship arrives; its launch must still be ahead of the due time and
        // after the launch before it.
        private bool LadderLeavesFrom(long k, double dueUT, double afterUT)
        {
            if (LowOrbit == null)
                return true;
            double launchUT = ladder.OriginGridUT0 + k * ladder.OriginPeriodSeconds - LowOrbitSecondsAt(k);
            return launchUT >= dueUT && !(launchUT <= afterUT);
        }

        private double LowOrbitLandingSecondsOf(double launchUT, double lowOrbitSeconds)
        {
            double seconds = LowOrbit?.LandingSeconds(launchUT - ladder.UT0, lowOrbitSeconds) ?? 0.0;
            return seconds > 0.0 ? seconds : 0.0;
        }

        private static double LowOrbitExtraSeconds(in LadderLaunch launch) => launch.LowOrbitSeconds + launch.LandingSeconds;

        private void AddLowOrbitWaits(in LadderLaunch launch, ref List<LoopInsert> inserts)
        {
            if (launch.LowOrbitSeconds > 0.0)
                (inserts = inserts ?? new List<LoopInsert>()).Add(new LoopInsert
                {
                    AtUT = LowOrbit.HoldUT, Seconds = launch.LowOrbitSeconds, LapSeconds = LowOrbit.LapSeconds, Holds = true,
                });
            if (launch.LandingSeconds > 0.0)
                (inserts = inserts ?? new List<LoopInsert>()).Add(new LoopInsert
                {
                    AtUT = Landing.Wait.HoldUT, Seconds = launch.LandingSeconds, LapSeconds = Landing.Wait.LapSeconds, Holds = true,
                });
        }

        // The seconds a launch waited before a recorded instant.
        private double LowOrbitSecondsBefore(in LadderLaunch launch, double recordedUT)
        {
            LowOrbitLaunch low = LowOrbit;
            return low == null ? 0.0
                : (recordedUT > low.HoldUT ? launch.LowOrbitSeconds : 0.0)
                    + (Landing?.Wait != null && recordedUT > Landing.Wait.HoldUT ? launch.LandingSeconds : 0.0);
        }

        /// <summary>How much of its waits launch <paramref name="cycle"/> has waited by the live time
        /// <paramref name="ut"/>. Pure.</summary>
        internal double LowOrbitClockSeconds(long cycle, double ut)
        {
            if (LowOrbit == null || !TryGetLadderLaunch(cycle, out LadderLaunch l))
                return 0.0;
            double flown = ut - l.LaunchUT, waited = Within(flown - (LowOrbit.HoldUT - ladder.UT0), l.LowOrbitSeconds);
            return Landing?.Wait == null ? waited
                : waited + Within(flown - l.LowOrbitSeconds - (Landing.Wait.HoldUT - ladder.UT0), l.LandingSeconds);
        }

        private static double Within(double seconds, double most) => Math.Max(0.0, Math.Min(seconds, most));

        // A dropped stage is drawn by a launch that neither stops it on its way down nor brings it down beside
        // the ground it fell on.
        private bool LowOrbitLeavesOutStage(int index, long cycle)
        {
            if (!TryGetLadderLaunch(cycle, out LadderLaunch l) || LowOrbitExtraSeconds(l) == 0.0)
                return false;
            if (l.LowOrbitSeconds > 0.0 && LowOrbit.Crosses(index))
                return true;
            if (Landing == null || !Landing.TryGetDropped(index, out DroppedStage stage))
                return false;
            bool lands = !double.IsNaN(stage.ContactUT);
            if (Landing.Wait != null && l.LandingSeconds > 0.0 && stage.StartUT < Landing.Wait.HoldUT
                && (lands ? stage.ContactUT : stage.EndUT) > Landing.Wait.HoldUT)
                return true;
            if (!lands)
                return false;
            double offset = l.LaunchUT - ladder.UT0 + LowOrbitSecondsBefore(l, stage.ContactUT);
            double turned = LowOrbit.TurnSecondsAt(offset, l.LaunchUT - ladder.UT0, l.LowOrbitSeconds, l.LandingSeconds, false);
            return LoopTurnBack.IsUsableOffset(LowOrbit.OffTheGroundSeconds(offset - turned));
        }
    }
}
