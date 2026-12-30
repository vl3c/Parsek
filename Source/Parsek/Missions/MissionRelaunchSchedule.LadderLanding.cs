namespace Parsek
{
    // The landing of a run that leaves the ground, waits at its stations and comes down again (StationLadderInput.Landing).
    // Its path is turned with the ground at the launch, and each second it waits after that takes its landing place on. So it
    // goes round its last orbit until the place is back, as after changed laps (LandingWait).
    internal sealed partial class MissionRelaunchSchedule
    {
        /// <summary>True for a run whose landing waits for its place after the stations it met.</summary>
        internal bool LandsAfterItsStations => ladder?.Landing?.Wait != null;

        // The wait follows from what the launch waits before, so it is saved nowhere. With no pass inside both limits
        // it is the nearest one: the landing is exact then too, and the step before it is as small as it gets.
        private LadderLaunch LadderWithItsLanding(LadderLaunch launch)
        {
            if (!LandsAfterItsStations)
                return launch;
            launch.LandingWaitSeconds = 0.0;
            LandingWait landing = ladder.Landing.Wait;
            landing.TryRead(LadderEventShiftSeconds(launch, landing.HoldUT), 0.0, out double seconds, out _);
            launch.LandingWaitSeconds = seconds > 0.0 ? seconds : 0.0;
            return launch;
        }
    }
}
