namespace Parsek
{
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The one table that decides when a looped mission or a supply route launches
        /// (<see cref="LaunchPlanner"/>), the first method that applies wins. The two station rows stand
        /// before the whole periods, which would take the same flights and wait for one station alone;
        /// between planets is last because only a flight nothing round one planet can time is aimed anew.
        /// It stands here and not on the planner, which so needs nothing of the builder. How to add a
        /// row: docs/dev/plans/plan-one-launch-planner.md section 3.1.
        /// </summary>
        internal static readonly LaunchMethod[] LaunchMethods =
        {
            new LaunchMethod("both-stations", TimeByBothStations,
                "station-to-station", "next-station"),
            new LaunchMethod("turned-ground-launch", TimeByStationOverhead,
                "ground-to-station"),
            new LaunchMethod("whole-periods", TimeByWholePeriods,
                "ground-to-orbit", "ground-to-station", "station-to-station", "next-station", "orbit-to-landing",
                "planet-to-own-moon", "moon-to-moon", "planet-to-tilted-moon"),
            new LaunchMethod("between-planets", TimeBetweenPlanets,
                "planet-to-planet", "station-to-planet", "moon-to-planet", "planet-to-far-moon", "past-a-moon",
                "burn-round-the-sun"),
        };
    }
}
