using System;
using System.Globalization;

namespace Parsek
{
    // Rung 3 of the station ladder (docs/dev/plans/plan-route-catch-up-hop.md section 2): a run may
    // circle whole laps on an orbit between the stations' until the destination is in place. With a
    // departure table (StationLadderInput.Circling) this pick replaces the cap and the rung order: of
    // the launches from due on, flown as recorded, with changed coast laps or circling, the one that
    // docks on the soonest pass of the destination, then on the least fuel, then with the fewest
    // laps, then the latest. Pure function of the ladder, `earliest` and `afterUT`.
    internal sealed partial class MissionRelaunchSchedule
    {
        // The bounds of one pick, counted in work so the pick stays a pure function.
        private const int MaxCirclingPasses = 2000;
        private const int MaxCirclingSteps = 100000;
        private const int MaxCirclingOrbits = 4000;
        // Passes whose later waits were searched in vain.
        private const int MaxCirclingLaterMisses = 4;

        // One launch that docks on a pass.
        private struct PassLaunch
        {
            public bool Found;
            public long K;
            public double FirstLegSeconds;
            /// <summary>Fuel to 0.01 m/s: less is no reason to fly more laps.</summary>
            public double Cost;
            public long Laps;
            /// <summary>Not found on a launch as recorded or with changed coast laps.</summary>
            public CirclingPick Pick;
            public bool Circles;
            public long CoastLaps;
        }

        private bool LadderTryCircling(long cycle, double due, double earliest, double afterUT, out LadderLaunch launch)
        {
            launch = default;
            double tS = ladder.OriginPeriodSeconds, tD = ladder.DestinationPeriodSeconds;
            long k0 = LadderFirstStep(earliest, afterUT, ladder.OriginGridUT0, tS);
            // The first leg must run `pass * tD - offset - k * tS` longer than recorded.
            double offset = ladder.Strict[0].BiasSeconds - ladder.OriginBiasSeconds;
            double leftOut = ladder.Coast != null ? ladder.Coast.MinExtraLaps * ladder.Coast.PeriodSeconds : 0.0;
            double pass = Math.Ceiling((k0 * tS + offset + leftOut - ladder.Strict[0].ToleranceSeconds) / tD);
            int steps = MaxCirclingSteps, orbits = MaxCirclingOrbits, misses = 0;
            for (int i = 0; i < MaxCirclingPasses && steps > 0 && orbits > 0 && misses < MaxCirclingLaterMisses; i++)
            {
                LadderBestOfPass((pass + i) * tD - offset, k0, leftOut, ref steps, ref orbits, out PassLaunch free, out PassLaunch circling);
                if (!free.Found && !circling.Found)
                    continue;
                bool circlingFirst = circling.Found && (!free.Found || IsBetter(circling, free));
                if (LadderTryPassLaunch(cycle, due, circlingFirst ? circling : free, out launch)
                    || LadderTryPassLaunch(cycle, due, circlingFirst ? free : circling, out launch))
                    return true;
                misses++;
            }
            if (!MissionPeriodicity.SuppressLogging)
                ParsekLog.InfoRateLimited("MissionPeriodicity", "station-ladder-circling." + ladder.Tag,
                    $"station ladder: mission={ladder.Tag} cycle={cycle.ToString(CultureInfo.InvariantCulture)} no circling launch " +
                    $"(later waits missed on {misses.ToString(CultureInfo.InvariantCulture)} passes, orbits tried " +
                    $"{(MaxCirclingOrbits - orbits).ToString(CultureInfo.InvariantCulture)}); the rungs without circling decide", 60.0);
            return false;
        }

        private static bool IsBetter(in PassLaunch a, in PassLaunch b)
            => a.Cost != b.Cost ? a.Cost < b.Cost : a.Laps != b.Laps ? a.Laps < b.Laps : a.K > b.K;

        // The best launch without circling and the best that circles, for a first leg that must end at
        // `target` counted from the start grid's origin. From the latest launch back: the time to fill
        // and with it the fewest laps only grow.
        private void LadderBestOfPass(
            double target, long k0, double leftOut, ref int steps, ref int orbits, out PassLaunch free, out PassLaunch circling)
        {
            free = default;
            circling = default;
            double tS = ladder.OriginPeriodSeconds, tolerance = ladder.Strict[0].ToleranceSeconds;
            double coastLap = ladder.Coast != null ? ladder.Coast.PeriodSeconds : 0.0;
            double mostCoast = ladder.Coast != null ? ladder.Coast.MaxExtraLaps * coastLap : 0.0;
            CirclingDeparture table = ladder.Circling;
            if (!ladder.SearchesLater)
            {
                // Nothing beats a launch as recorded, and no later wait can refuse it.
                long asRecorded = (long)Math.Floor((target + tolerance) / tS);
                if (asRecorded >= k0)
                    LadderTryFree(asRecorded, target - asRecorded * tS, 0, ref free);
                if (free.Found)
                    return;
            }
            // A circling run reaches every later dock at the same time whichever launch it is.
            bool circlingMeets = LadderStrictWithin(StationLadderGrid.Origin, 0, target, null, firstLeg: true);
            for (long k = (long)Math.Floor((target + tolerance - leftOut) / tS); k >= k0 && steps > 0 && orbits > 0; k--)
            {
                steps--;
                double extra = target - k * tS;
                bool freeDone = extra - tolerance > mostCoast || (free.Found && free.Laps == 0);
                if (!freeDone)
                {
                    LadderTryFree(k, extra, 0, ref free);
                    if (coastLap > 0.0)
                        LadderTryFree(k, extra, (long)Math.Round(extra / coastLap), ref free);
                }
                double fewest = Math.Max(1.0, Math.Ceiling(extra / table.LongestLapSeconds - 1e-12));
                bool circlingDone = !circlingMeets || fewest > StationLadder.MaxCirclingLaps
                    || (circling.Found && circling.Cost == 0.0 && fewest >= circling.Laps);
                if (circlingDone && freeDone)
                    break;
                if (circlingDone || extra <= 0.0)
                    continue;
                long most = (long)Math.Min(StationLadder.MaxCirclingLaps, Math.Floor(extra / table.ShortestLapSeconds + 1e-12));
                for (long n = (long)fewest; n <= most && orbits > 0; n++)
                {
                    if (circling.Found && circling.Cost == 0.0 && n >= circling.Laps)
                        break;
                    orbits--;
                    ladderProbes++;
                    CirclingPick pick = table.For(extra / n);
                    var candidate = new PassLaunch
                    {
                        Found = pick.Found, K = k, FirstLegSeconds = n * pick.LapSeconds, Cost = Math.Round(pick.DeltaV, 2),
                        Laps = n, Circles = true, Pick = pick,
                    };
                    if (candidate.Found && (!circling.Found || IsBetter(candidate, circling)))
                        circling = candidate;
                }
            }
        }

        private void LadderTryFree(long k, double extra, long coastLaps, ref PassLaunch best)
        {
            if (!LadderLapsAllowed(coastLaps))
                return;
            double firstLeg = LadderLapSeconds(coastLaps);
            var candidate = new PassLaunch
            {
                Found = true, K = k, FirstLegSeconds = firstLeg, Laps = Math.Abs(coastLaps), CoastLaps = coastLaps,
            };
            if (Math.Abs(extra - firstLeg) <= ladder.Strict[0].ToleranceSeconds && (!best.Found || IsBetter(candidate, best))
                && LadderStrictWithin(StationLadderGrid.Origin, k, firstLeg, null, firstLeg: true))
                best = candidate;
        }

        // The launch with its later waits; false when none of them brings the run to its later docks.
        private bool LadderTryPassLaunch(long cycle, double due, in PassLaunch p, out LadderLaunch launch)
        {
            launch = default;
            if (!p.Found)
                return false;
            LadderCircling circling = null;
            if (p.Circles && !LadderTryMakeCircling(p.Pick, p.Laps, out circling))
                return false;
            long[] later = null;
            if (ladder.SearchesLater && !LadderSearchLater(StationLadderGrid.Origin, p.K, p.FirstLegSeconds, out later))
                return false;
            launch = LadderOnGrid(cycle, StationLadderGrid.Origin, p.K, p.CoastLaps, later, due,
                (byte)(p.Circles ? 3 : p.CoastLaps == 0 ? 1 : 2), LadderLaunchSource.Scan, circling);
            return true;
        }

        private bool LadderTryMakeCircling(in CirclingPick pick, long laps, out LadderCircling circling)
        {
            circling = null;
            if (!ladder.Circling.TryToOrbit(pick, laps, out OrbitSegment orbit))
                return false;
            circling = new LadderCircling(pick.AtUT, laps, pick.LapSeconds, pick.DeltaV, orbit);
            return true;
        }

        // A launch's circling as this recording flies it: its numbers as they are, the orbit found
        // again from them. Null with the reason when the recording cannot any more.
        private LadderCircling LadderRestoreCircling(LadderCircling saved, out string problem)
        {
            problem = null;
            if (saved == null)
                return null;
            if (ladder.Circling == null)
            {
                problem = "the leg has no circling orbit";
                return null;
            }
            CirclingPick pick = ladder.Circling.At(saved.AtUT, saved.LapSeconds);
            if (pick.Found && LadderTryMakeCircling(pick, saved.Laps, out LadderCircling circling))
                return circling;
            problem = pick.Refusal.ToString();
            return null;
        }

        // An announced run's circling under this build's reading: its numbers while they still meet
        // the destination to a millisecond, else the same laps on the lap that does. Null with the
        // reason past the station's tolerance, or when no orbit has that lap.
        private LadderCircling LadderRetimeCircling(LadderCircling announced, long k, out string why)
        {
            why = null;
            double error = LadderStrictError(StationLadderGrid.Origin, k, announced.Seconds, null, ladder.Strict[0]);
            if (!(Math.Abs(error) <= ladder.Strict[0].ToleranceSeconds))
            {
                why = "a strict station is out of tolerance under the new reading";
                return null;
            }
            double lap = announced.LapSeconds;
            if (Math.Abs(error) <= StationLadder.CommitmentMoveSlackSeconds)
            {
                LadderCircling same = LadderRestoreCircling(announced, out _);
                if (same != null)
                    return same;
            }
            else
                lap = (announced.Seconds - error) / announced.Laps;
            CirclingRefusal refusal = CirclingRefusal.NoInstants;
            if (ladder.Circling != null)
            {
                CirclingPick pick = ladder.Circling.For(lap);
                if (pick.Found && LadderTryMakeCircling(pick, announced.Laps, out LadderCircling moved))
                    return moved;
                refusal = pick.Refusal;
            }
            why = "no circling orbit with a lap of " + lap.ToString("F2", CultureInfo.InvariantCulture) + "s: " + refusal;
            return null;
        }
    }
}
