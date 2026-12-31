using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight timed by what it meets alone (LowOrbitMeeting). They stand on no even grid: each
    // leaves so long before that as what it changes on its way takes. A launch with a wait
    // is one that circles once (rung 3), without fuel; one that needs none is flown as recorded (rung 1).
    internal sealed partial class MissionRelaunchSchedule
    {
        private LowOrbitMeeting LadderMeeting => ladder?.Overhead as LowOrbitMeeting;

        /// <summary>Whether every launch of the list is on time at dock number <paramref name="laterDock"/>.</summary>
        internal bool MeetsAlways(int laterDock) => LadderMeeting?.MeetsAlways(laterDock) == true;

        private MoonTurn LadderMoon => ladder?.Overhead as MoonTurn ?? LadderMeeting?.Moon;

        /// <summary>True when what its launches circle on is the low orbit the ship flew, left later.</summary>
        internal bool WaitsInFlownOrbit => LadderMeeting != null;

        /// <summary>True for a ship that goes on alone while the others wait or change their coast at recorded time
        /// <paramref name="waitUT"/> (<see cref="LowOrbitCompanions"/>).</summary>
        internal bool GoesOnBesideTheWait(string recordingId, out double waitUT)
        {
            waitUT = double.NaN;
            if (LadderMeeting == null || !LadderMeeting.Companions.GoesOn(recordingId, out LowOrbitCompanions.Left left))
                return false;
            waitUT = left.FromUT;
            return true;
        }

        /// <summary>The turn of the path <paramref name="recordingId"/> flies: a ship that goes on alone keeps the one
        /// it was brought up with, one that stands on the ground all through turns with that, and one that stays up when
        /// the others land does not turn back to it.</summary>
        internal LoopPathTurn PathTurnOf(string recordingId)
            => LadderMeeting == null ? (Landing?.PlaysOn(recordingId) == true ? PathTurn?.WithoutAfter : PathTurn)
                : LadderMeeting.Companions.GoesOn(recordingId, out LowOrbitCompanions.Left left) ? PathTurnOf(left)
                : LadderMeeting.Companions.StandsAllThrough(recordingId) ? LoopPathTurn.WithGround
                : LadderMeeting.Landing?.PlaysOn(recordingId) == true ? PathTurn.WithoutAfter : PathTurn;

        private LoopPathTurn PathTurnOf(in LowOrbitCompanions.Left left)
            => PathTurn.Until(left.TurnsAtUT);

        /// <summary>How launch <paramref name="cycle"/> brings the parts of its path together, with its head at
        /// recorded time <paramref name="ut"/> and <paramref name="lateSeconds"/> later than its launch alone makes
        /// it. The default for a launch that changes nothing, and for a ship <paramref name="member"/> that stands on
        /// the ground all through.</summary>
        internal LoopPathTurn.Wait PathWait(long cycle, double ut, double lateSeconds, int member)
        {
            if (!TryGetPathLaunch(cycle, out LoopPathLaunch path, out PathChange[] changes, out _) || changes.Length == 0
                || Landing?.Stands(member) == true)
                return default(LoopPathTurn.Wait);
            // The clock runs through the change the head stands at; a station approach moves it by a little more.
            double from = path.LateAt(ut), to = from;
            foreach (PathChange c in changes)
                if (LoopPathTurn.IsPast(c.AtUT, ut) == LoopPathTurn.IsPast(ut, c.AtUT))
                    to += c.Seconds;
            return new LoopPathTurn.Wait
            {
                Launch = path,
                FlownSeconds = Math.Max(Math.Min(from, to), Math.Min(Math.Max(from, to), lateSeconds)),
            };
        }

        /// <summary>How launch <paramref name="cycle"/> comes to a dock after its first, recorded at <paramref name="dockUT"/> round
        /// <paramref name="bodyName"/>: how much later than recorded (<paramref name="offsetSeconds"/>, what it changed on the way
        /// included), and how far its path is turned there, as the seconds the body takes for that. False for a flight whose
        /// launches are drawn one by one. Pure.</summary>
        internal bool TryGetTurnAtLaterDock(
            long cycle, double dockUT, string bodyName, double leavesAfterSeconds, out double offsetSeconds, out double turnedSeconds)
        {
            offsetSeconds = leavesAfterSeconds + ClockShiftAt(cycle, dockUT);
            turnedSeconds = 0.0;
            if (DrawsEachLaunch || double.IsNaN(offsetSeconds))
                return false;
            if (PathTurn == null || !TurnsItsPath(cycle))
                return true;
            // What is fixed to the ground is drawn back by this shift (LoopTurnBack.ResolveShiftSeconds): the ground turned on
            // by the offset, so the path is turned by the rest.
            double shift = PathTurn.At(dockUT).SampleShiftSeconds(bodyName, offsetSeconds);
            if (LaunchRetimesCoast(cycle))
                shift += TryGetPathShiftSeconds(-1, dockUT, cycle, offsetSeconds - leavesAfterSeconds, out double own) ? own
                    : offsetSeconds - leavesAfterSeconds + StayCutSecondsBefore(dockUT);
            turnedSeconds = offsetSeconds - shift;
            return true;
        }

        /// <summary>
        /// The body-fixed shift of member <paramref name="member"/> of a launch whose path is turned in parts, at
        /// recorded time <paramref name="ut"/>: how late it is on its own part (<see cref="LoopPathLaunch"/>).
        /// False for every other launch. Pure.
        /// </summary>
        internal bool TryGetPathShiftSeconds(int member, double ut, long cycle, double lateSeconds, out double shiftSeconds)
        {
            shiftSeconds = 0.0;
            if (!TryGetPathLaunch(cycle, out LoopPathLaunch path, out _, out double leavesAfterSeconds))
                return false;
            LowOrbitCompanions beside = LadderMeeting?.Companions ?? LowOrbitCompanions.None;
            if (beside.Stands(member, ut))
                return true;
            LoopPathTurn turn = beside.GoesOn(member, out LowOrbitCompanions.Left left)
                ? PathTurnOf(left) : PathTurn;
            // Docked time left out is no shift: the ground it was spent on turns with the path.
            shiftSeconds = path.KnobSeconds(turn, ut, leavesAfterSeconds + lateSeconds + StayCutSecondsBefore(ut));
            return true;
        }

        private bool TryGetMeetingLaunch(long cycle, out LowOrbitMeeting.Launch launch)
        {
            launch = LadderMeeting != null && TryGetLadderLaunch(cycle, out LadderLaunch at) ? at.Meeting : null;
            return launch != null;
        }

        /// <summary>How far the path of launch <paramref name="cycle"/> of such a flight is turned at its station,
        /// as the seconds the body it goes round takes for that. False, and the value untouched, on every other
        /// schedule.</summary>
        internal bool TryGetTurnAtMeeting(long cycle, ref double turnedSeconds)
        {
            double seconds = TryGetMeetingLaunch(cycle, out LowOrbitMeeting.Launch launch)
                ? LadderMeeting.TurnedSecondsAtStation(launch) : double.NaN;
            if (double.IsNaN(seconds))
                return false;
            turnedSeconds = seconds;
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
                    $"{LadderMeeting.Name}: mission={ladder.Tag} cycle={cycle.ToString(ic)} due={due.ToString("F2", ic)} no launch: " +
                    $"no pass of the station can be flown [{ladder.Overhead}]; searched again from {ladderSearchFromUT.ToString("F2", ic)}", 60.0);
            }
            return false;
        }

        // The first launch from `earliest` on, and after `afterUT`, that can be flown; without one, `k` is where the
        // search ended.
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
            long cycle, long step, LowOrbitMeeting.Launch found, double due, LadderLaunchSource source)
            => new LadderLaunch
            {
                Cycle = cycle,
                LaunchUT = ladder.UT0 + found.LeavesAfterSeconds,
                DueUT = due,
                Rung = (byte)(found.Wait != null ? 3 : 1),
                Meeting = found,
                Circling = found.Wait,
                Later = found.ToWaits(),
                Grid = StationLadderGrid.Origin,
                GridK = step,
                GridOriginUT = ladder.OriginGridUT0,
                DestinationErrorSeconds = found.LeftoverSeconds,
                ReturnErrorSeconds = double.NaN,
                // The one arrival meets a later station too, when there is one.
                NextErrorSeconds = ladder.Strict.Length > 1 ? found.LeftoverAtLaterDock(1) : double.NaN,
                Source = source,
            };

        // A saved launch as this recording flies it, its changes as they were. One the recording has no place for
        // any more is flown as recorded, with a Warn.
        private LadderLaunch LadderDescribeMeeting(
            long cycle, double launchUT, double due, IReadOnlyList<LadderWait> savedLater, LadderCircling savedCircling,
            LadderLaunchSource source)
        {
            double leaves = launchUT - ladder.UT0;
            LowOrbitMeeting.Launch found = LadderMeeting.Restore(leaves, savedCircling, savedLater, out string problem);
            if (problem != null)
            {
                ParsekLog.WarnRateLimited("MissionPeriodicity", "station-ladder-waits." + ladder.Tag,
                    $"station ladder: mission={ladder.Tag} cycle={cycle.ToString(CultureInfo.InvariantCulture)} cannot fly " +
                    $"its waits on the way ({problem}); flown as recorded", 60.0);
                found = LadderMeeting.Restore(leaves, null, null, out _);
            }
            LadderLaunch launch = LadderAtMeeting(
                cycle, LadderMeeting.StepOf(found.LeavesAfterSeconds, found.ArrivesAfterSeconds), found, due, source);
            // As saved, to the last digit.
            launch.LaunchUT = launchUT;
            return launch;
        }

        // An announced launch is kept at the pass it was made for, under this build's reading of the station.
        // Null when it is; else why not.
        private string LadderEvaluateMeetingPin(
            in StationCommittedLaunch pin, long cycle, double due, double afterUT, out LadderLaunch kept)
        {
            kept = default;
            var ic = CultureInfo.InvariantCulture;
            LowOrbitMeeting.Launch announced = LadderMeeting.Restore(
                pin.LaunchUT - ladder.UT0, pin.Circling, pin.Later, out string problem);
            if (announced == null)
                return problem;
            long step = LadderMeeting.StepOf(announced.LeavesAfterSeconds, announced.ArrivesAfterSeconds);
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

        // What such a launch puts on its clock: the waits in a low orbit are circled, a longer coast is waited on,
        // a shorter one skipped into. The docked time every launch leaves out stays left out.
        private LaunchTimingEntry LadderMeetingTiming(in LadderLaunch launch)
        {
            var cuts = new List<GhostPlaybackLogic.LoopCut>();
            if (stayCuts != null)
                cuts.AddRange(stayCuts.Cuts);
            var inserts = new List<LoopInsert>();
            foreach (PathChange c in launch.Meeting.Changes)
            {
                LadderCircling wait = launch.Meeting.WaitAt(c.AtUT);
                if (wait != null)
                    inserts.Add(wait.ToInsert());
                else if (c.Seconds > 0.0)
                    inserts.Add(new LoopInsert { AtUT = c.AtUT, Seconds = c.Seconds, LapSeconds = c.LapSeconds > 0.0 ? c.LapSeconds : c.Seconds, Holds = true });
                else
                    cuts.Add(new GhostPlaybackLogic.LoopCut { StartUT = c.AtUT, LengthSeconds = -c.Seconds });
            }
            cuts.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            double error = Math.Abs(launch.DestinationErrorSeconds);
            return MakeTimingEntry(0, error, error <= ladder.Strict[0].ToleranceSeconds,
                cuts.Count > 0 ? cuts : null, inserts.Count > 0 ? inserts : null, ladder.SpanSeconds);
        }
    }
}
