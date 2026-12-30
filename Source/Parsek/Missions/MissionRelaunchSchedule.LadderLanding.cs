using System.Collections.Generic;

namespace Parsek
{
    // The landing of a run that leaves the ground, waits at its stations and comes down again (StationLadderInput.Landing).
    // Its path is turned with the ground at the launch, and each second it waits after that takes its landing place on. So it
    // goes round its last orbit until the place is back, as after changed laps (LandingWait). So does one that leaves a
    // station, whose path stays where it was recorded in space.
    internal sealed partial class MissionRelaunchSchedule
    {
        /// <summary>True for a run whose landing waits for its place after the stations it met.</summary>
        internal bool LandsAfterItsStations => LadderLandingWait != null || LadderMeeting is TurnedStationsLaunch && LadderMeeting.Landing != null;

        /// <summary>True when such a run leaves a station in its recorded place: its path stands in space as recorded up to the
        /// wait.</summary>
        internal bool LandsFromSpace => ladder?.LandsFromSpace != null;

        private LandingWait LadderLandingWait => ladder?.Landing?.Wait;

        // The wait follows from what the launch waits before, so it is saved nowhere. With no pass inside both limits
        // it is the nearest one: the landing is exact then too, and the step before it is as small as it gets.
        private LadderLaunch LadderWithItsLanding(LadderLaunch launch)
        {
            if (LadderLandingWait == null)
                return launch;
            launch.LandingWaitSeconds = 0.0;
            LandingWait landing = ladder.Landing.Wait;
            // One that leaves a station in its recorded place is not turned with the ground: all it is late by counts.
            double late = LadderEventShiftSeconds(launch, landing.HoldUT) + (LandsFromSpace ? launch.LaunchUT - ladder.UT0 : 0.0);
            landing.TryRead(late, 0.0, out double seconds, out _);
            launch.LandingWaitSeconds = seconds > 0.0 ? seconds : 0.0;
            if (LandsFromSpace)
            {
                launch.PathChanges = ChangesOf(LadderTiming(launch));
                launch.Path = new LoopPathLaunch(
                    launch.LaunchUT - ladder.UT0, new[] { landing.HoldUT }, launch.PathChanges, ut => landing.BodyName);
            }
            return launch;
        }

        // Everything a launch puts on its clock, first to last.
        private static PathChange[] ChangesOf(in LaunchTimingEntry timing)
        {
            var changes = new List<PathChange>();
            foreach (LoopInsert insert in timing.Inserts ?? new List<LoopInsert>())
                if (insert.Applies)
                    changes.Add(new PathChange { AtUT = insert.AtUT, Seconds = insert.Seconds, LapSeconds = insert.LapSeconds });
            foreach (GhostPlaybackLogic.LoopCut cut in timing.Cuts ?? new List<GhostPlaybackLogic.LoopCut>())
                changes.Add(new PathChange { AtUT = cut.StartUT, Seconds = -cut.LengthSeconds });
            changes.Sort((a, b) => a.AtUT.CompareTo(b.AtUT));
            return changes.ToArray();
        }
    }
}
