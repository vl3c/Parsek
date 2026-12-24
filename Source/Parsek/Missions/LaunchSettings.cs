namespace Parsek
{
    /// <summary>
    /// What the launch choice may do for a mission, by name. Loops and supply routes follow the same
    /// rules (docs/dev/route-and-loop-rules.md); where they differ, the difference is one of these.
    /// <see cref="For"/> is the one place that reads them from the mission, so a method asks for the
    /// setting it means and never whether the mission is a route's.
    /// </summary>
    internal readonly struct LaunchSettings
    {
        private LaunchSettings(Mission mission, bool loopsFollowStations)
        {
            bool route = StationLoopCancel.IsRouteBackingMissionId(mission.Id);
            CountsFromItsAnchor = !route;
            LoopsFollowStations = loopsFollowStations;
            UsesTripStations = TripTiming.UsesTripStations(mission);
            MayCircle = route;
            OneShipAtATime = mission.IsRouteOwned;
            TurnsGroundLaunch = StationLadder.GroundLaunchesTurn
                && (route ? mission.RouteLaunchesFromGround : loopsFollowStations);
            TimesLoneStation = !route;
            LeavesWithItsMoon = !route;
            FliesTrueWindows = mission.LoopFliesTrueWindows;
        }

        /// <summary>A looped mission leaves its real start station when the next one lines up, and turns
        /// a launch from the ground to a passing station (docs/dev/route-and-loop-rules.md, 2 to 4).
        /// Off, a loop is timed as before 1.0.6. No route reads it.</summary>
        internal readonly bool LoopsFollowStations;

        /// <summary>The launches are numbered from the mission's own switch-on. Off, they count from the
        /// base its owner saves (<see cref="Mission.RouteLadderBase"/>).</summary>
        internal readonly bool CountsFromItsAnchor;

        /// <summary>The stations of the mission's trip time its launches.</summary>
        internal readonly bool UsesTripStations;

        /// <summary>The ship may change the length of a lap between stations, for up to 2% more fuel.</summary>
        internal readonly bool MayCircle;

        /// <summary>A copy never launches before the last one has ended.</summary>
        internal readonly bool OneShipAtATime;

        /// <summary>A launch from the ground may turn to a station that passes over the launch
        /// site.</summary>
        internal readonly bool TurnsGroundLaunch;

        /// <summary>A flight timed by one station alone gets a schedule of its own instead of the
        /// station's period.</summary>
        internal readonly bool TimesLoneStation;

        /// <summary>A launch from a moon to another planet waits until the moon is back in place.</summary>
        internal readonly bool LeavesWithItsMoon;

        /// <summary>Launches to another planet leave at the true transfer windows and not at whole days
        /// of the launch planet.</summary>
        internal readonly bool FliesTrueWindows;

        /// <summary>The settings of <paramref name="mission"/>; all off for null.
        /// <paramref name="loopsFollowStations"/> is <see cref="LoopsFollowStations"/>. Pure.</summary>
        internal static LaunchSettings For(Mission mission, bool loopsFollowStations = true)
            => mission == null ? default : new LaunchSettings(mission, loopsFollowStations);
    }
}
