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

        /// <summary>The legs the circling of a launch is picked from: the way out and the leg after
        /// the docked wait; null where the ladder has none.</summary>
        internal CirclingDeparture LadderCirclingTable => ladder?.Circling;
        internal CirclingDeparture LadderCirclingBackTable => ladder?.CirclingBack;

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
                bool circlingDone = !circlingMeets || fewest > LadderCircling.MaxLaps
                    || (circling.Found && circling.Cost == 0.0 && fewest >= circling.Laps);
                if (circlingDone && freeDone)
                    break;
                if (circlingDone || extra <= 0.0)
                    continue;
                LadderFill(table, k, extra, (long)fewest, ref orbits, ref circling);
            }
        }

        // Fills `seconds` with whole laps of a circling orbit of `table`, from `fewest` laps on, for
        // the launch (or the docked laps) at step k.
        private void LadderFill(
            CirclingDeparture table, long k, double seconds, long fewest, ref int orbits, ref PassLaunch best)
        {
            long most = (long)Math.Min(LadderCircling.MaxLaps, Math.Floor(seconds / table.ShortestLapSeconds + 1e-12));
            for (long n = fewest; n <= most && orbits > 0; n++)
            {
                if (best.Found && best.Cost == 0.0 && n >= best.Laps)
                    break;
                orbits--;
                ladderProbes++;
                CirclingPick pick = table.For(seconds / n);
                var candidate = new PassLaunch
                {
                    Found = pick.Found, K = k, FirstLegSeconds = n * pick.LapSeconds, Cost = Math.Round(pick.DeltaV, 2),
                    Laps = n, Circles = true, Pick = pick,
                };
                if (candidate.Found && (!best.Found || IsBetter(candidate, best)))
                    best = candidate;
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
            if (firstLeg - extra <= ladder.Strict[0].ToleranceSeconds
                && extra - firstLeg <= ladder.Strict[0].LateLimitSeconds && (!best.Found || IsBetter(candidate, best))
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
            if (p.Circles && !LadderTryMakeCircling(ladder.Circling, p.Pick, p.Laps, out circling))
                return false;
            long[] later = null;
            LadderCircling back = null;
            if (ladder.SearchesLater && !LadderSearchLeg(StationLadderGrid.Origin, p.K, p.FirstLegSeconds, out later, out back))
                return false;
            launch = LadderOnGrid(cycle, StationLadderGrid.Origin, p.K, p.CoastLaps, later, due,
                (byte)(p.Circles ? 3 : p.CoastLaps == 0 ? 1 : 2), LadderLaunchSource.Scan, circling, back);
            return true;
        }

        private static bool LadderTryMakeCircling(
            CirclingDeparture table, in CirclingPick pick, long laps, out LadderCircling circling)
        {
            circling = null;
            if (!table.TryToOrbit(pick, laps, out OrbitSegment orbit))
                return false;
            circling = new LadderCircling(pick.AtUT, laps, pick.LapSeconds, pick.DeltaV, orbit);
            return true;
        }

        // A launch's circling as this recording flies it: its numbers as they are, the orbit found
        // again from them. Null with the reason when the recording cannot any more.
        private static LadderCircling LadderRestoreCircling(
            CirclingDeparture table, LadderCircling saved, out string problem)
        {
            problem = null;
            if (saved == null)
                return null;
            if (table == null)
            {
                problem = "the leg has no circling orbit";
                return null;
            }
            CirclingPick pick = table.At(saved.AtUT, saved.LapSeconds);
            if (pick.Found && LadderTryMakeCircling(table, pick, saved.Laps, out LadderCircling circling))
                return circling;
            problem = pick.Refusal.ToString();
            return null;
        }

        // An announced run's circling under this build's reading: its numbers while they still meet
        // the destination to a millisecond, else the same laps on the lap that does. Null with the
        // reason past the station's tolerance, or when no orbit has that lap.
        private LadderCircling LadderRetimeCircling(LadderCircling announced, long k, out string why)
            => LadderRetime(ladder.Circling, announced, ladder.Strict[0].ToleranceSeconds,
                LadderStrictError(StationLadderGrid.Origin, k, announced.Seconds, null, ladder.Strict[0]), out why);

        private static LadderCircling LadderRetime(
            CirclingDeparture table, LadderCircling announced, double tolerance, double error, out string why)
        {
            why = null;
            if (!(Math.Abs(error) <= tolerance))
            {
                why = "a strict station is out of tolerance under the new reading";
                return null;
            }
            double lap = announced.LapSeconds;
            if (Math.Abs(error) <= StationLadder.CommitmentMoveSlackSeconds)
            {
                LadderCircling same = LadderRestoreCircling(table, announced, out _);
                if (same != null)
                    return same;
            }
            else
                lap = (announced.Seconds - error) / announced.Laps;
            CirclingRefusal refusal = CirclingRefusal.NoInstants;
            if (table != null)
            {
                CirclingPick pick = table.For(lap);
                if (pick.Found && LadderTryMakeCircling(table, pick, announced.Laps, out LadderCircling moved))
                    return moved;
                refusal = pick.Refusal;
            }
            why = "no circling orbit with a lap of " + lap.ToString("F2", CultureInfo.InvariantCulture) + "s: " + refusal;
            return null;
        }
    }
}
