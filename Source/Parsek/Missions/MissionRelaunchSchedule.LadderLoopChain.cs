using System;
using System.Globalization;

namespace Parsek
{
    // The launches of a looped mission on the station ladder (StationLadderInput.LoopChain,
    // docs/dev/route-and-loop-rules.md). A supply route saves how far its chain has come and every
    // build counts on from there; a loop saves nothing, so its chain follows from the floor alone:
    // the same launches whenever, and however often, the unit is built.
    //
    // Counting every launch since the floor would cost more with every year played. The chain is
    // therefore cut into eras of fixed length from the floor. An era is timed from its own start and
    // knows nothing of the launches before it, and none of its runs goes on past its end. Cycle
    // numbers rise but leave a gap at the end of an era (era n starts at n * LoopEraCycles).
    internal sealed partial class MissionRelaunchSchedule
    {
        internal const long LoopEraCycles = 8192;
        // Two stations may line up only once in thousands of flights, and a run's longest docked wait
        // (StationLadderStay.MaxExtraDockedLaps) must fit in. The station passes the launch site all the
        // time, each pass searched on its own: a short era keeps the first question of an old loop cheap.
        private const long LoopEraSpacings = 4096, LoopEraSpacingsFromTheGround = 256;
        // About a low orbit's lap: keeps an era of very short runs from holding a handful of laps.
        private const double LoopEraLeastSpacingSeconds = 2000.0;
        // The era the cached launches start at (their first launch may be in a later one).
        private long loopFromEra;
        // Where a search that found nothing goes on (with ladderSearchFromUT, its start).
        private long loopSearchEra;

        internal bool IsLoopChain => ladder != null && ladder.LoopChain;

        /// <summary>Hands the launches of a loop's chain to the next build of <paramref name="missionId"/>
        /// (<see cref="StationLaunchCommitment"/>). Nothing on every other schedule, and while the build knew no
        /// clock.</summary>
        internal void AnnounceLoopChain(string missionId)
        {
            if (IsLoopChain && !double.IsNaN(ladderBuildUT))
                StationLaunchCommitment.Publish(missionId, minSpacing, resolvedStationLaunches, ladder.UT0);
        }

        /// <summary>The length of an era: from the recording and the player's interval alone, never
        /// from a station's reading, so that a reading that moves by a hair moves no era. Later waits
        /// count, since a run that waits its longest must fit into an era.</summary>
        internal double LoopEraSeconds
        {
            get
            {
                double spacing = Math.Max(minSpacing, LoopEraLeastSpacingSeconds);
                for (int i = 0; i < ladder.Later.Length; i++)
                    spacing = Math.Max(spacing, ladder.Later[i].LapSeconds);
                // Every further leg may wait as long as the first one.
                return (ladder.Overhead == null ? LoopEraSpacings : LoopEraSpacingsFromTheGround)
                    * (1 + ladder.FurtherLegs.Length) * spacing;
            }
        }

        private double LoopEraStartUT(long era) => floorUT + era * LoopEraSeconds;

        private long LoopEraAt(double ut) => ut > floorUT ? (long)Math.Floor((ut - floorUT) / LoopEraSeconds) : 0;

        private void LoopRestart(long era)
        {
            ladderLaunches.Clear();
            ladderTimings.Clear();
            resolvedStationLaunches.Clear();
            ladderSearchFromUT = double.NaN;
            loopFromEra = era;
        }

        // Appends the launch after the cached ones, in this era or the next that has one.
        private bool LoopExtendOnce()
        {
            long era = loopFromEra, cycle = era * LoopEraCycles;
            double due = LoopEraStartUT(era), afterUT = double.NaN;
            if (LadderIsParked)
            {
                era = loopSearchEra;
                cycle = era * LoopEraCycles;
                due = LoopEraStartUT(era);
            }
            else if (ladderLaunches.Count > 0)
            {
                LadderLaunch prev = ladderLaunches[ladderLaunches.Count - 1];
                era = prev.Cycle / LoopEraCycles;
                cycle = prev.Cycle + 1;
                afterUT = prev.LaunchUT;
                due = prev.LaunchUT + LadderSpacingAfter(prev);
            }
            // One search goes as far as a loop may stand still, and at least into the next era.
            double untilUT = Math.Max(due + ladder.LoopSearchSeconds, LoopEraStartUT(era + 1));
            while (due <= untilUT)
            {
                if (LoopTryLaunchIn(era, cycle, due, afterUT, out LadderLaunch launch, out double noneBeforeUT))
                {
                    ladderSearchFromUT = double.NaN;
                    AppendLadderLaunch(launch);
                    LogLadderLaunch(launch);
                    return true;
                }
                era = Math.Max(era + 1, LoopEraAt(noneBeforeUT));
                cycle = era * LoopEraCycles;
                due = LoopEraStartUT(era);
                afterUT = double.NaN;
            }
            loopSearchEra = era;
            ladderSearchFromUT = due;
            if (!MissionPeriodicity.SuppressLogging)
                ParsekLog.InfoRateLimited("MissionPeriodicity", "station-loop." + ladder.Tag,
                    $"station loop: mission={ladder.Tag} has no launch before " +
                    $"{due.ToString("F2", CultureInfo.InvariantCulture)}; searched again from there", 60.0);
            return false;
        }

        // The first launch at or after `due` that belongs to `era`: it starts in it and is over, its
        // waits and the spacing after it included, before the next one starts. Without one,
        // `noneBeforeUT` says up to where the stations were found not to line up.
        private bool LoopTryLaunchIn(
            long era, long cycle, double due, double afterUT, out LadderLaunch launch, out double noneBeforeUT)
        {
            double endUT = LoopEraStartUT(era + 1);
            noneBeforeUT = endUT;
            launch = default;
            if (cycle >= (era + 1) * LoopEraCycles)
                return false;
            if (LoopTryKeep(cycle, due, afterUT, out launch))
                CommittedLaunchesKept++;
            else
            {
                long from = LadderFirstStep(due, afterUT, ladder.OriginGridUT0, ladder.OriginPeriodSeconds);
                if (!LoopTryFindStep(from, out long k))
                    return false;
                launch = LadderWithFurtherLegs(
                    LadderOnGrid(cycle, StationLadderGrid.Origin, k, 0, LoopLaterSteps(k), due, 1, LadderLaunchSource.Scan));
            }
            noneBeforeUT = launch.LaunchUT;
            return launch.LaunchUT + LadderSpacingAfter(launch) <= endUT;
        }

        // The first step of the start grid at or after `from` that meets the first station as
        // recorded: the one thing a loop waits for before it leaves. It never circles, never
        // leaves the start station off its place and changes no lap on the way.
        private bool LoopTryFindStep(long from, out long k)
        {
            k = from;
            if (ladder.Overhead != null)
            {
                for (; k < from + OverheadStepsPerSearch; k++)
                    if (LadderStrictWithin(StationLadderGrid.Origin, k, 0.0, null, firstLeg: true))
                        return true;
                return false;
            }
            StationLadderStrict destination = ladder.Strict[0];
            ladderProbes++;
            k = StationLineUp.FirstStep(from, ladder.OriginPeriodSeconds, destination.PeriodSeconds,
                destination.BiasSeconds - ladder.OriginBiasSeconds - destination.MiddleSeconds, destination.HalfWidthSeconds);
            return k != StationLineUp.Never;
        }

        // The laps the ship stays docked for after its first dock, and flies on the coast after it,
        // until the next station, or the start station on the way back, lines up too: those that add
        // the least time, a lap left out counted like one more (as a route picks them), docked ones
        // first among equals. Null (as recorded) where no later station is timed, and where no wait
        // does it: the loop carries nothing that station waits for, so it does not stand still for it.
        private long[] LoopLaterSteps(long k)
        {
            int j = ladder.SearchesLater ? Array.FindIndex(ladder.Strict, s => s.LaterPlaces > 0) : -1;
            if (j < 0)
                return null;
            var steps = new long[ladder.Later.Length];
            if (LadderTryLeastLaps(StationLadderGrid.Origin, k, 0.0, null, ladder.Strict[j], 0, ladder.LegPlaces, steps))
                return steps;
            LogNoLapsMeet(ladder.OriginGridUT0 + k * ladder.OriginPeriodSeconds, ladder.Strict[j]);
            return null;
        }

        // The changed laps at the places [from, to) that bring the ship to `station` for the least time,
        // written into `steps`, whose other places stay as they are. False, the places as recorded, when
        // none does.
        private bool LadderTryLeastLaps(
            StationLadderGrid grid, long k, double firstLegSeconds, LadderCircling back, in StationLadderStrict station,
            int from, int to, long[] steps)
        {
            int docked = -1, coast = -1;
            for (int p = from; p < to; p++)
            {
                steps[p] = 0;
                if (ladder.Later[p].Kind == WaitKind.DockedLaps)
                    docked = p;
                else
                    coast = p;
            }
            if (double.IsNaN(LadderStrictError(grid, k, firstLegSeconds, steps, station, back)))
                return false;
            LadderPlace c = coast < 0 ? default : ladder.Later[coast];
            double least = double.PositiveInfinity;
            long bestCoast = 0, bestDocked = 0;
            for (long i = 0; i <= 2 * Math.Max(-c.MinSteps, c.MaxSteps); i++)
            {
                // 0, -1, +1, -2, +2 and so on.
                long m = i % 2 == 1 ? -(i + 1) / 2 : i / 2;
                double coastSeconds = Math.Abs(m) * c.LapSeconds;
                if (coastSeconds >= least)
                    break;
                if (m < c.MinSteps || m > c.MaxSteps)
                    continue;
                if (coast >= 0)
                    steps[coast] = m;
                if (docked >= 0)
                    steps[docked] = 0;
                ladderProbes++;
                double error = LadderStrictError(grid, k, firstLegSeconds, steps, station, back);
                if (!LadderTryDockedLaps(docked, error, station, out long n))
                    continue;
                double total = coastSeconds + (n == 0 ? 0.0 : Math.Abs(n) * ladder.Later[docked].LapSeconds);
                if (total >= least)
                    continue;
                least = total;
                bestCoast = m;
                bestDocked = n;
            }
            bool found = !double.IsInfinity(least);
            if (coast >= 0)
                steps[coast] = found ? bestCoast : 0;
            if (docked >= 0)
                steps[docked] = found ? bestDocked : 0;
            return found;
        }

        private void LogNoLapsMeet(double launchUT, in StationLadderStrict station)
        {
            if (!MissionPeriodicity.SuppressLogging)
                ParsekLog.InfoRateLimited("MissionPeriodicity",
                    "station-later." + ladder.Tag + "." + station.StationPid.ToString(CultureInfo.InvariantCulture),
                    $"{(IsLoopChain ? "station loop" : "station ladder")}: mission={ladder.Tag} launch " +
                    $"{launchUT.ToString("F2", CultureInfo.InvariantCulture)} " +
                    $"flies on to station {station.StationPid.ToString(CultureInfo.InvariantCulture)} as recorded: " +
                    (double.IsNaN(station.PeriodSeconds) ? "it is not in place" : "no wait it has lines it up"), 60.0);
        }

        private bool LadderTryDockedLaps(int docked, double error, in StationLadderStrict station, out long n)
        {
            n = 0;
            double off = error - station.MiddleSeconds, half = station.HalfWidthSeconds;
            if (Math.Abs(off) <= half)
                return true;
            if (docked < 0)
                return false;
            LadderPlace p = ladder.Later[docked];
            long more = StationLineUp.FirstStep(1, p.LapSeconds, station.PeriodSeconds, off, half);
            long fewer = StationLineUp.FirstStep(1, p.LapSeconds, station.PeriodSeconds, -off, half);
            bool canStay = more != StationLineUp.Never && more <= p.MaxSteps;
            bool canLeave = fewer != StationLineUp.Never && fewer <= -p.MinSteps;
            n = canLeave && (!canStay || fewer <= more) ? -fewer : more;
            return canStay || canLeave;
        }

        // A launch an earlier build of this session announced: kept as it was flown once the build's
        // clock is past it, else while the stations' new reading still admits it. Asked by its cycle,
        // so what is kept does not depend on the order the launches are asked in.
        private bool LoopTryKeep(long cycle, double due, double afterUT, out LadderLaunch kept)
        {
            kept = default;
            int lo = 0, hi = (committedLaunches?.Count ?? 0) - 1;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (committedLaunches[mid].Cycle < cycle) lo = mid + 1;
                else hi = mid;
            }
            if (lo > hi || committedLaunches[lo].Cycle != cycle)
                return false;
            StationCommittedLaunch pin = committedLaunches[lo];
            // Another chain's cycle of the same number.
            if (pin.LaunchUT < LoopEraStartUT(cycle / LoopEraCycles) - StationLadder.CommitmentMoveSlackSeconds)
                return false;
            return LadderTryKeepLaunched(pin, cycle, due, afterUT, out kept)
                || LadderEvaluatePin(pin, cycle, due, afterUT, out kept) == null;
        }

        // Caches the launches around `ut`: at least the newest at or before it and the next one.
        private void LoopCover(double ut)
        {
            if (double.IsNaN(ut) || double.IsPositiveInfinity(ut))
                return;
            int count = ladderLaunches.Count;
            long from = Math.Max(0, LoopEraAt(ut) - 1);
            bool tooLate = count == 0 || ladderLaunches[0].LaunchUT > ut && loopFromEra > 0;
            bool farBehind = count > 0 && from > ladderLaunches[count - 1].Cycle / LoopEraCycles;
            if (tooLate || farBehind && ladderLaunches[count - 1].LaunchUT <= ut)
            {
                LoopRestart(from);
                // Eras with no launch: back to the one the ship last left in.
                while ((!LoopExtendOnce() || ladderLaunches[0].LaunchUT > ut) && loopFromEra > 0)
                    LoopRestart(loopFromEra - 1);
            }
            while (ladderLaunches.Count > 0 && ladderLaunches[ladderLaunches.Count - 1].LaunchUT <= ut
                && !(ut < ladderSearchFromUT))
                if (!LoopExtendOnce())
                    break;
        }

        private bool LoopTryGetLaunch(long cycle, out LadderLaunch launch)
        {
            launch = default;
            if (cycle < 0 || double.IsNaN(FirstLaunchUT))
                return false;
            long era = cycle / LoopEraCycles;
            int count = ladderLaunches.Count;
            if (count == 0 || era < loopFromEra || era > ladderLaunches[count - 1].Cycle / LoopEraCycles + 1)
                LoopRestart(era);
            while (ladderLaunches.Count == 0 || ladderLaunches[ladderLaunches.Count - 1].Cycle < cycle)
                if (LadderIsParked || !LoopExtendOnce())
                {
                    // Never left with no launch at all: every other question starts from the cached ones.
                    if (ladderLaunches.Count == 0)
                    {
                        LoopRestart(0);
                        LoopExtendOnce();
                    }
                    return false;
                }
            int lo = 0, hi = ladderLaunches.Count - 1;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (ladderLaunches[mid].Cycle < cycle) lo = mid + 1;
                else hi = mid;
            }
            launch = ladderLaunches[lo];
            return launch.Cycle == cycle;
        }
    }
}
