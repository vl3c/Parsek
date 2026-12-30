using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // What a supply route's ship waits docked at each station after its first dock when its path is turned there
    // (TurnedAfterDock). The launch and the way to the first station are the ladder's, and so are the whole laps and the
    // circling after it: the turned path is flown where it comes to the last station sooner with no more time docked, so neither a
    // run nor its stops get longer. A run keeps the waits it was launched with (LadderWait.Turned), whatever its stations read later.
    internal sealed partial class MissionRelaunchSchedule
    {
        // A turned path that gains less than this on whole laps or circling is not worth another one.
        private const double TurnGainsAtLeastSeconds = 1.0;

        /// <summary>How the ladder's launches turn from their first dock on; null while none does.</summary>
        internal TurnedAfterDock LadderAfterDock => ladder?.AfterDock;

        /// <summary>False while the launch in the air at <paramref name="ut"/> is flown where it was recorded, on a schedule that
        /// turns only the launches that gain by it.</summary>
        internal bool TurnsItsPathAt(double ut)
            => LadderAfterDock == null || (TryResolveActiveLaunch(ut, out _, out long cycle) && TurnsItsPath(cycle));

        // The same for launch number `cycle`.
        private bool TurnsItsPath(long cycle)
            => LadderAfterDock == null || (TryGetLadderLaunch(cycle, out LadderLaunch at) && at.TurnedWaits != null);

        /// <summary>True when the launch in the air at <paramref name="ut"/> comes to its dock at <paramref name="dockUT"/> on a path
        /// turned after its first dock: a station it comes back to is met where it stands, not where the recording had it.</summary>
        internal bool ComesTurnedToDock(double ut, double dockUT)
            => LadderAfterDock?.IsAfterItsFirstDock(dockUT) == true && TurnsItsPathAt(ut);

        // The launch, turned at each dock after the first one where that ends it sooner and keeps the ship docked no longer.
        private LadderLaunch LadderTurnedAfterDock(LadderLaunch launch)
        {
            if (LadderAfterDock == null)
                return launch;
            PathChange[] waits = LadderAfterDock.TryReadWaits(LadderFirstDockOffset(launch));
            if (waits == null)
                return launch;
            if (LadderMeetsItsLaterDocks(launch)
                && (SumOf(waits) > LadderLaterSeconds(launch.LaterSteps, launch.CirclingBack, ladder.Later.Length, launch.LaterLaps) - TurnGainsAtLeastSeconds
                    || SumOf(waits) > LadderDockedLapsSeconds(launch)))
                return launch;
            return LadderWithTurnedWaits(launch, waits);
        }

        // What whole laps docked add to the recorded stays of a launch, or take from them.
        private double LadderDockedLapsSeconds(in LadderLaunch launch)
        {
            double sum = 0.0;
            for (int i = 0; launch.LaterSteps != null && i < launch.LaterSteps.Length; i++)
                if (ladder.Later[i].Kind == WaitKind.DockedLaps)
                    sum += launch.LaterSteps[i] * LadderLapOf(launch, i);
            return sum;
        }

        private LadderLaunch LadderWithTurnedWaits(LadderLaunch launch, PathChange[] waits)
        {
            launch.TurnedWaits = waits;
            launch.LaterSteps = null;
            launch.LaterLaps = null;
            launch.UndockWaits = null;
            launch.CirclingBack = null;
            launch.Later = StationLadder.ToWaits(waits);
            double error = LadderTurnedError(launch, 0);
            foreach (StationLadderStrict s in ladder.Strict)
                if (s.Role == StationRole.Return)
                    launch.ReturnErrorSeconds = error;
                else if (s.Role == StationRole.Next)
                    launch.NextErrorSeconds = error;
            return launch;
        }

        private double LadderFirstDockOffset(in LadderLaunch launch)
            => launch.LaunchUT - ladder.UT0 + LadderFirstLegSeconds(launch.Laps, launch.Circling);

        // At later dock `laterDock`, from 0 on, of a turned launch.
        private double LadderTurnedError(in LadderLaunch launch, int laterDock)
            => LadderAfterDock?.LeftoverAt(laterDock, LadderFirstDockOffset(launch), launch.TurnedWaits) ?? double.NaN;

        private bool LadderMeetsItsLaterDocks(in LadderLaunch launch)
        {
            double firstLeg = LadderFirstLegSeconds(launch.Laps, launch.Circling);
            foreach (StationLadderStrict s in ladder.Strict)
                if (s.Role != StationRole.Destination
                    && !(Math.Abs(ErrorAtUT(launch.LaunchUT, firstLeg, launch.LaterSteps, s, launch.CirclingBack, laps: launch.LaterLaps)) <= s.ToleranceSeconds))
                    return false;
            for (int leg = 0; leg < ladder.FurtherLegs.Length; leg++)
                if (!(Math.Abs(LadderFurtherError(launch, leg)) <= ladder.FurtherLegs[leg].Station.ToleranceSeconds))
                    return false;
            return true;
        }

        private static double SumOf(PathChange[] waits)
        {
            double sum = 0.0;
            for (int i = 0; i < (waits?.Length ?? 0); i++)
                sum += waits[i].Seconds;
            return sum;
        }

        // What a turned launch changes, first to last, and how that turns the parts of its path.
        private LadderLaunch LadderWithItsPath(LadderLaunch launch)
        {
            if (LadderAfterDock == null || launch.TurnedWaits == null)
                return launch;
            var changes = new List<PathChange>();
            void Add(double atUT, double seconds, double lapSeconds)
            {
                if (seconds != 0.0)
                    changes.Add(new PathChange { AtUT = atUT, Seconds = seconds, LapSeconds = lapSeconds });
            }
            if (launch.Circling != null)
                Add(launch.Circling.AtUT, launch.Circling.Seconds, launch.Circling.LapSeconds);
            else if (ladder.Coast != null)
                Add(double.IsNaN(ladder.Coast.HoldUT) ? ladder.Coast.EndUT : ladder.Coast.HoldUT, LadderLapSeconds(launch.Laps), ladder.Coast.PeriodSeconds);
            changes.AddRange(launch.TurnedWaits);
            launch.PathChanges = changes.ToArray();
            launch.Path = LadderAfterDock.PathOf(launch.LaunchUT - ladder.UT0, launch.PathChanges);
            return launch;
        }

        // The clock stands docked, or leaves docked time out.
        private static void AddTurnedWaits(
            in LadderLaunch launch, ref List<GhostPlaybackLogic.LoopCut> cuts, ref List<LoopInsert> inserts)
        {
            foreach (PathChange wait in launch.TurnedWaits ?? Array.Empty<PathChange>())
                if (wait.Seconds > 0.0)
                    (inserts = inserts ?? new List<LoopInsert>()).Add(new LoopInsert
                    {
                        AtUT = wait.AtUT, Seconds = wait.Seconds, LapSeconds = wait.LapSeconds > 0.0 ? wait.LapSeconds : wait.Seconds, Holds = true,
                    });
                else
                    (cuts = cuts ?? new List<GhostPlaybackLogic.LoopCut>()).Add(
                        new GhostPlaybackLogic.LoopCut { StartUT = wait.AtUT, LengthSeconds = -wait.Seconds });
        }

        // Whether launch `cycle` changes something on a path whose parts are turned by themselves, and what.
        private bool TryGetPathLaunch(long cycle, out LoopPathLaunch path, out PathChange[] changes, out double leavesAfterSeconds)
        {
            path = null;
            changes = null;
            leavesAfterSeconds = double.NaN;
            if ((LadderMeeting == null && LadderAfterDock == null && !LandsFromSpace) || !TryGetLadderLaunch(cycle, out LadderLaunch at))
                return false;
            path = at.Meeting?.Path ?? at.Path;
            changes = at.Meeting?.Changes ?? at.PathChanges;
            leavesAfterSeconds = at.Meeting?.LeavesAfterSeconds ?? at.LaunchUT - ladder.UT0;
            return path != null;
        }

        private string FormatAfterDock(in LadderLaunch launch)
            => LadderAfterDock == null ? ""
                : launch.TurnedWaits != null ? "afterDock=turned docked=[" + string.Join(" ", Array.ConvertAll(launch.TurnedWaits,
                    w => w.Seconds.ToString("+0.00;-0.00", CultureInfo.InvariantCulture))) + "] "
                : "afterDock=recorded-places (" + (LadderAfterDock.TryReadWaits(LadderFirstDockOffset(launch)) == null
                    ? "a turned path does not meet the next station" : "a turned path is no sooner, or docked longer") + ") ";
    }
}
