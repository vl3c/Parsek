namespace Parsek
{
    internal static partial class MissionLoopUnitBuilder
    {
        private const string WholePeriods = "whole-periods";
        private const string BetweenPlanets = "between-planets";

        /// <summary>
        /// The one table that decides when a looped mission or a supply route launches
        /// (<see cref="LaunchPlanner"/>), the first method that applies wins. A flight that waits for long comes first: every row after it plays that wait
        /// in full. The rows that turn a
        /// flight or time it by two stations stand before the whole periods, which would take the same
        /// flights and wait for each place on its own; the tour does too, because the last two rows would time a
        /// flight past several planets by its first or its last part alone; a flight near one planet with more in place than one of those
        /// can do waits at each stop, and stands there too;
        /// between planets is last because only a flight nothing round one planet can time is aimed anew.
        /// A longer low orbit stands before the turned ground launch, which would take the same flights, and
        /// is refused where the launch as it was flown is there as soon.
        /// From a station down to the ground stands after it, which has the loops that leave no docked time out.
        /// It stands here and not on the planner, which so needs nothing of the builder. How to add a
        /// row: docs/dev/plans/plan-one-launch-planner.md section 3.1.
        /// </summary>
        internal static readonly LaunchMethod[] LaunchMethods =
        {
            new LaunchMethod("long-wait", TimeByLongWait,
                "long-wait"),
            new LaunchMethod("ground-on-the-way", TimeByGroundOnTheWay,
                "station-to-station", "next-station", "orbit-to-landing"),
            new LaunchMethod("both-stations", TimeByBothStations,
                "station-to-station", "next-station"),
            new LaunchMethod("ground-between-stations", TimeByGroundBetweenStations,
                "station-to-station", "orbit-to-landing"),
            new LaunchMethod("longer-low-orbit", TimeByLowOrbit,
                "ground-to-station"),
            new LaunchMethod("turned-ground-launch", TimeByStationOverhead,
                "ground-to-station"),
            new LaunchMethod("station-to-ground", TimeByStationToGround,
                "station-to-station", "orbit-to-landing"),
            new LaunchMethod("moon-station", TimeByMoonMeeting,
                "planet-to-own-moon", "planet-to-tilted-moon"),
            new LaunchMethod("turned-to-moon", TimeByMoonTurn,
                "planet-to-own-moon", "planet-to-tilted-moon", "moon-to-moon"),
            new LaunchMethod("tour", TimeByTour,
                "fits-no-rule"),
            new LaunchMethod("each-stop", TimeByWaitsAtEachStop,
                "planet-to-own-moon", "planet-to-tilted-moon", "moon-to-moon"),
            new LaunchMethod(WholePeriods, TimeByWholePeriods,
                "ground-to-orbit", "ground-to-station", "station-to-station", "next-station", "orbit-to-landing",
                "planet-to-own-moon", "moon-to-moon", "planet-to-tilted-moon"),
            new LaunchMethod(BetweenPlanets, TimeBetweenPlanets,
                "planet-to-planet", "station-to-planet", "moon-to-planet", "planet-to-far-moon", "past-a-moon",
                "burn-round-the-sun"),
            new LaunchMethod("direct-tour", TimeDirectByTour,
                "burn-round-the-sun"),
        };
    }
}
