using System;

namespace Parsek
{
    // The circling of the leg after the docked wait, back to the start station or on to the next one
    // (docs/dev/plans/plan-route-catch-up-hop.md section 7). Same sums as rung 3, from the undock at the
    // destination: whole docked laps stand in for the launch grid and the later dock's station for the
    // destination. It is flown where it gets there on an earlier pass than whole laps alone.
    internal sealed partial class MissionRelaunchSchedule
    {
        // The waits after the first dock, for a launch and a first leg that stay as they are: whole laps
        // alone, or docked laps and a circling orbit where those meet the later dock sooner.
        private bool LadderSearchLeg(
            StationLadderGrid grid, long k, double firstLegSeconds, out long[] later, out LadderCircling back)
        {
            back = null;
            bool found = LadderSearchLater(grid, k, firstLegSeconds, out later);
            double seconds = found ? LadderLaterSeconds(later, null, ladder.Later.Length) : double.PositiveInfinity;
            if (!LadderTryCircleBack(grid, k, firstLegSeconds, seconds, out long[] docked, out LadderCircling circling))
                return found;
            later = docked;
            back = circling;
            return true;
        }

        // Puts a circling on the way on of a launch the rungs without circling picked, where it helps.
        private void LadderCircleBackSooner(ref LadderLaunch launch)
        {
            if (ladder.CirclingBack == null || launch.CirclingBack != null)
                return;
            double firstLeg = LadderFirstLegSeconds(launch.Laps, launch.Circling);
            double seconds = LadderStrictWithin(launch.Grid, launch.GridK, firstLeg, launch.LaterSteps, laterOnly: true)
                ? LadderLaterSeconds(launch.LaterSteps, null, ladder.Later.Length, launch.LaterLaps) : double.PositiveInfinity;
            if (LadderTryCircleBack(launch.Grid, launch.GridK, firstLeg, seconds, out long[] docked, out LadderCircling back))
                launch = LadderOnGrid(launch.Cycle, launch.Grid, launch.GridK, launch.Laps, docked, launch.DueUT,
                    launch.Rung, launch.Source, launch.Circling, back);
        }

        // The soonest pass of the later dock's station that docked laps and a circling orbit reach; there
        // the least fuel, then the fewest laps, then the longest docked wait. False when that is no pass
        // before the one a leg `soonerThan` seconds longer than recorded reaches.
        private bool LadderTryCircleBack(
            StationLadderGrid grid, long k, double firstLegSeconds, double soonerThan,
            out long[] later, out LadderCircling back)
        {
            later = null;
            back = null;
            CirclingDeparture table = ladder.CirclingBack;
            int target = Array.FindIndex(ladder.Strict, s => s.LaterPlaces > 0);
            if (table == null || target < 0)
                return false;
            StationLadderStrict station = ladder.Strict[target];
            double late = LadderStrictError(grid, k, firstLegSeconds, null, station);
            bool docks = ladder.Later[0].Kind == WaitKind.DockedLaps;
            double lap = docks ? ladder.Later[0].LapSeconds : 0.0;
            long least = docks ? ladder.Later[0].MinSteps : 0, most = docks ? ladder.Later[0].MaxSteps : 0;
            double pass = Math.Ceiling((least * lap + late) / station.PeriodSeconds);
            int orbits = MaxCirclingOrbits;
            for (int i = 0; i < MaxCirclingPasses && orbits > 0; i++)
            {
                double seconds = (pass + i) * station.PeriodSeconds - late;
                if (!(seconds < soonerThan - 0.5 * station.PeriodSeconds))
                    return false;
                PassLaunch best = default;
                for (long docked = docks ? Math.Min(most, (long)Math.Floor(seconds / lap)) : 0; docked >= least && orbits > 0; docked--)
                {
                    double fill = seconds - docked * lap;
                    double fewest = Math.Max(1.0, Math.Ceiling(fill / table.LongestLapSeconds - 1e-12));
                    if (fewest > LadderCircling.MaxLaps || (best.Found && best.Cost == 0.0 && fewest >= best.Laps))
                        break;
                    if (fill > 0.0)
                        LadderFill(table, docked, fill, (long)fewest, ref orbits, ref best);
                }
                if (!best.Found || !LadderTryMakeCircling(table, best.Pick, best.Laps, out back))
                    continue;
                later = new long[ladder.Later.Length];
                if (docks)
                    later[0] = best.K;
                if (LadderStrictWithin(grid, k, firstLegSeconds, later, laterOnly: true, back: back))
                    return true;
            }
            back = null;
            return false;
        }

        // An announced run's circling on its way on, under this build's reading: as LadderRetimeCircling,
        // null when the leg needs a new search. Kept as it is while the later dock is not timed.
        private LadderCircling LadderRetimeCirclingBack(
            LadderCircling announced, StationLadderGrid grid, long k, double firstLegSeconds, long[] later)
        {
            int target = Array.FindIndex(ladder.Strict, s => s.LaterPlaces > 0);
            return target < 0 ? LadderRestoreCircling(ladder.CirclingBack, announced, out _) : LadderRetime(ladder.CirclingBack, announced, ladder.Strict[target].ToleranceSeconds,
                LadderStrictError(grid, k, firstLegSeconds, later, ladder.Strict[target], announced), out _);
        }
    }
}
