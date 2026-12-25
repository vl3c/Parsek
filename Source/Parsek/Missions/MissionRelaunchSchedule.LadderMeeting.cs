using System;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight that waits in its low orbit for its station (LowOrbitMeeting), round a moon or
    // round the planet itself. They stand on no even grid: each leaves so long before its pass of the station as its wait in the low orbit lasts. A launch with a wait
    // is one that circles once (rung 3), without fuel; one that needs none is flown as recorded (rung 1).
    internal sealed partial class MissionRelaunchSchedule
    {
        private LowOrbitMeeting LadderMeeting => ladder?.Overhead as LowOrbitMeeting;

        private MoonTurn LadderMoon => ladder?.Overhead as MoonTurn ?? (LadderMeeting as MoonMeeting)?.Moon;

        /// <summary>True when what its launches circle on is the low orbit the ship flew, left later.</summary>
        internal bool WaitsInFlownOrbit => LadderMeeting != null;

        // How much later than recorded a launch flies everything after its wait.
        private double LadderArrivesAfter(in LadderLaunch launch)
            => launch.LaunchUT - ladder.UT0 + (launch.Circling?.Seconds ?? 0.0);

        /// <summary>The wait launch <paramref name="cycle"/> turned its path in, once recorded time
        /// <paramref name="ut"/> lies after it: what is fixed to the ground is not late by it any more. 0 for
        /// every other launch, and for a ship <paramref name="member"/> that goes on in the orbit the others
        /// waited in.</summary>
        internal double PathTurningWaitSeconds(int member, double ut, long cycle)
            => LadderMeeting != null && PathTurn.IsPastWait(ut) && !LadderMeeting.Companions.GoesOn(member) && TryGetLadderLaunch(cycle, out LadderLaunch launch)
                ? launch.Circling?.Seconds ?? 0.0 : 0.0;

        /// <summary>True for a ship that goes on alone while the others wait in the low orbit, left at recorded
        /// time <paramref name="waitUT"/> (<see cref="LowOrbitCompanions"/>).</summary>
        internal bool GoesOnBesideTheWait(string recordingId, out double waitUT)
        {
            waitUT = LadderMeeting?.LowOrbit?.LeaveUT ?? double.NaN;
            return !double.IsNaN(waitUT) && LadderMeeting.Companions.GoesOn(recordingId);
        }

        /// <summary>The wait of launch <paramref name="cycle"/>, whose head stands at recorded time
        /// <paramref name="ut"/>, <paramref name="lateSeconds"/> later than its launch alone makes it. None for a
        /// ship <paramref name="member"/> that stands on the ground.</summary>
        internal LoopPathTurn.Wait PathWait(long cycle, double ut, double lateSeconds, int member)
        {
            if (LadderMeeting == null || Landing?.Stands(member) == true
                || !TryGetLadderLaunch(cycle, out LadderLaunch launch))
                return default(LoopPathTurn.Wait);
            bool over = PathTurn.IsPastWait(ut);
            double seconds = launch.Circling?.Seconds ?? 0.0;
            return new LoopPathTurn.Wait
            {
                Seconds = seconds, IsOver = over,
                FlownSeconds = over ? seconds : Math.Max(0.0, Math.Min(seconds, lateSeconds)),
                LandingSeconds = launch.LandingSeconds,
                LandingFlownSeconds = PathTurn.IsPastLandingWait(ut) ? launch.LandingSeconds
                    : over ? Math.Max(0.0, Math.Min(launch.LandingSeconds, lateSeconds - seconds)) : 0.0,
            };
        }

        /// <summary>How the path of recording <paramref name="recordingId"/> turns: one that goes on beside the
        /// wait, or stands on the ground, turns with the ground alone, and one that stays up through the wait
        /// before the others' landing does not turn back to it.</summary>
        internal LoopPathTurn PathTurnOf(string recordingId)
            => LadderMeeting?.Companions.TurnsWithGround(recordingId) == true ? LoopPathTurn.WithGround
                : LadderMeeting is LowOrbitLaunch low && low.Landing.PlaysOn(recordingId) ? low.PathTurnInOrbit
                : PathTurn;

        /// <summary>True for what member <paramref name="member"/> flies after a wait that turned its path to one
        /// place for the whole launch (<see cref="LowOrbitLaunch"/>): no part of its delay moves it over the
        /// ground.</summary>
        internal bool TurnsByItsWait(int member, double ut)
            => LadderMeeting is LowOrbitLaunch low && PathTurn.IsPastWait(ut) && !low.Companions.GoesOn(member);

        /// <summary>How far the path of launch <paramref name="cycle"/> of such a flight is turned at its station,
        /// as the seconds the planet takes for that. False, and the value untouched, on every other
        /// schedule.</summary>
        internal bool TryGetTurnAfterTheWait(long cycle, ref double turnedSeconds)
        {
            var low = LadderMeeting as LowOrbitLaunch;
            if ((low == null && !(LadderMeeting is GroundWaitLaunch)) || !TryGetLadderLaunch(cycle, out LadderLaunch launch))
                return false;
            turnedSeconds = low?.TurnedSeconds(launch.LaunchUT - ladder.UT0, launch.Circling?.Seconds ?? 0.0) ?? LadderArrivesAfter(launch);
            return true;
        }

        // The launch whose run is `offsetSeconds` behind the clock: how much later than recorded it left, and its
        // wait. The runs of one schedule never overlap, so there is one.
        private bool LadderLaunchBehind(double offsetSeconds, out double leavesAfterSeconds, out double waitSeconds)
        {
            bool found = TryGetLadderLaunchAtOrBefore(ladder.UT0 + offsetSeconds + ClockRoundingSeconds, out LadderLaunch launch);
            leavesAfterSeconds = launch.LaunchUT - ladder.UT0;
            waitSeconds = launch.Circling?.Seconds ?? 0.0;
            return found;
        }

        // A clock far on rounds a launch's own instant to just before it.
        private const double ClockRoundingSeconds = 1e-5;

        // The first launch at or after the due time that meets the station; with none in a stretch of passes
        // the chain parks and is searched on from there.
        private bool LadderResolveMeeting(long cycle, double due, double searchFrom, double afterUT)
        {
            if (LadderTryFindMeeting(cycle, due, LadderEarliest(searchFrom), afterUT, out LadderLaunch launch, out long k))
            {
                AppendLadderLaunch(launch);
                LogLadderLaunch(launch);
                return true;
            }
            ladderSearchFromUT = ladder.OriginGridUT0 + k * ladder.OriginPeriodSeconds;
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.InfoRateLimited("MissionPeriodicity", "moon-meeting." + ladder.Tag,
                    $"{(LadderMeeting is MoonMeeting ? "moon meeting" : "longer low orbit")}: mission={ladder.Tag} cycle={cycle.ToString(ic)} due={due.ToString("F2", ic)} no launch: " +
                    $"no pass of the station can be flown [{ladder.Overhead}]; searched again from {ladderSearchFromUT.ToString("F2", ic)}", 60.0);
            }
            return false;
        }

        // The first launch from `earliest` on, and after `afterUT`, that meets the station; without one, `k` is
        // where the search ended.
        private bool LadderTryFindMeeting(
            long cycle, double due, double earliest, double afterUT, out LadderLaunch launch, out long k)
        {
            // A launch leaves before its own pass, never after it.
            long first = LadderFirstStep(earliest, afterUT, ladder.OriginGridUT0, ladder.OriginPeriodSeconds);
            long last = first + (LadderMoon?.StepsPerSearch ?? OverheadStepsPerSearch);
            for (k = first; k < last; k++)
            {
                ladderProbes++;
                if (!LadderMeeting.TryReadLaunch(k, out LowOrbitMeeting.Launch found))
                    continue;
                double launchUT = ladder.UT0 + found.LeavesAfterSeconds;
                if (launchUT < earliest || launchUT <= afterUT)
                    continue;
                launch = LadderAtMeeting(cycle, k, found, due, LadderLaunchSource.Scan);
                return true;
            }
            launch = default;
            return false;
        }

        private LadderLaunch LadderAtMeeting(
            long cycle, long step, in LowOrbitMeeting.Launch found, double due, LadderLaunchSource source)
            => new LadderLaunch
            {
                Cycle = cycle,
                LaunchUT = ladder.UT0 + found.LeavesAfterSeconds,
                DueUT = due,
                Rung = (byte)(found.Wait != null ? 3 : 1),
                Circling = found.Wait,
                LandingSeconds = found.LandingSeconds,
                Grid = StationLadderGrid.Origin,
                GridK = step,
                GridOriginUT = ladder.OriginGridUT0,
                DestinationErrorSeconds = found.LeftoverSeconds,
                ReturnErrorSeconds = double.NaN,
                // The one arrival meets a later station too, when there is one.
                NextErrorSeconds = ladder.Strict.Length > 1 ? found.LeftoverSeconds : double.NaN,
                Source = source,
            };

        // A launch's wait as this recording flies it, its length as it was. Null with the reason when the
        // recording holds no such orbit any more.
        private LadderCircling LadderRestoreWait(double launchUT, LadderCircling saved, out string problem)
        {
            problem = null;
            if (saved == null)
                return null;
            if (LadderMeeting.TryWait(launchUT - ladder.UT0, saved.Seconds, out LadderCircling wait))
                return wait;
            problem = "the low orbit is gone";
            return null;
        }

        // An announced launch is kept at the pass it was made for, under this build's reading of the station.
        // Null when it is; else why not.
        private string LadderEvaluateMeetingPin(
            in StationCommittedLaunch pin, long cycle, double due, double afterUT, out LadderLaunch kept)
        {
            kept = default;
            var ic = CultureInfo.InvariantCulture;
            long step = LadderMeeting.StepOf(pin.LaunchUT - ladder.UT0, pin.Circling?.Seconds ?? 0.0);
            if (!LadderMeeting.TryReadLaunch(step, out LowOrbitMeeting.Launch found))
                return "the station is not met under the new reading";
            LadderLaunch launch = LadderAtMeeting(cycle, step, found, due, LadderLaunchSource.Commitment);
            double allowance = LadderMeeting.MoveSlackSeconds;
            // The wait makes up for a part of what the station moved by.
            if (pin.GridOriginKnown && !double.IsNaN(pin.GridOriginUT) && !double.IsInfinity(pin.GridOriginUT))
                allowance += 2.0 * Math.Abs(ladder.OriginGridUT0 - pin.GridOriginUT);
            double moved = Math.Abs(launch.LaunchUT - pin.LaunchUT);
            if (moved > allowance)
                return $"moved {moved.ToString("F3", ic)}s with the station (allowed {allowance.ToString("F3", ic)}s)";
            if (launch.LaunchUT < due - 1e-6)
                return $"before the due time {due.ToString("F2", ic)}";
            if (launch.LaunchUT < ladderBuildUT - 1e-6)
                return $"before the build at {ladderBuildUT.ToString("F2", ic)}";
            if (launch.LaunchUT <= afterUT)
                return $"not after the previous launch {afterUT.ToString("F2", ic)}";
            kept = launch;
            return null;
        }
    }
}
