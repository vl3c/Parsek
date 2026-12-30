using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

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
    //
    // Stations that hardly ever line up (StationLadderInput.LoopTakesClosest) take the closest launch of
    // the next 20 years, many eras on. Asked again from the start of each era on the way, that launch
    // would always be 20 years off. So there an era that has no launch of its own goes on with the one
    // before it, and only the others start afresh (LoopStartsAfresh).
    internal sealed partial class MissionRelaunchSchedule
    {
        internal const long LoopEraCycles = 8192;
        // Two stations may line up only once in thousands of flights, and a run's longest docked wait
        // (StationLadderStay.MaxExtraDockedLaps) must fit in. The station passes the launch site all the
        // time, each pass searched on its own: a short era keeps the first question of an old loop cheap.
        private const long LoopEraSpacings = 4096, LoopEraSpacingsFromTheGround = 256;
        // About a low orbit's lap: keeps an era of very short runs from holding a handful of laps.
        private const double LoopEraLeastSpacingSeconds = 2000.0;
        // For the closest launches two eras are at most one search: one dropped at an era's end is made up for in the
        // next era (LoopStartsAfresh). An interval of years still gets eras of several flights.
        private const double LoopEraMostSeconds = 0.5 * StationLadder.LoopLongestWaitSeconds;
        private const long LoopEraLeastSpacings = 16;
        // The era the cached launches start at (their first launch may be in a later one).
        private long loopFromEra;
        // Where a search that found nothing goes on (with ladderSearchFromUT, its start).
        private long loopSearchEra;
        private readonly Dictionary<long, LoopWayOn> loopWaysOn = new Dictionary<long, LoopWayOn>();

        internal bool IsLoopChain => ladder != null && ladder.LoopChain;

        /// <summary>Hands the launches of a loop's chain to the next build of <paramref name="missionId"/>
        /// (<see cref="StationLaunchCommitment"/>), under a name of its own for a second chain beside the loop's. Nothing on
        /// every other schedule, and while the build knew no clock.</summary>
        internal void AnnounceLoopChain(string missionId, string chain = null)
        {
            if (IsLoopChain && !double.IsNaN(ladderBuildUT))
                StationLaunchCommitment.Publish(missionId, minSpacing, resolvedStationLaunches, ladder.UT0, chain);
        }

        /// <summary>The length of an era: from the recording and the player's interval alone, never
        /// from a station's reading, so that a reading that moves by a hair moves no era. Later waits
        /// count, since a run that waits its longest must fit into an era.</summary>
        internal double LoopEraSeconds
        {
            get
            {
                double spacing = Math.Max(minSpacing, LoopEraLeastSpacingSeconds), least = LoopEraLeastSpacings * spacing;
                for (int i = 0; i < ladder.Later.Length; i++)
                {
                    spacing = Math.Max(spacing, ladder.Later[i].LapSeconds);
                    least = Math.Max(least, 2.0 * StationLadder.MaxExtraDockedLaps * ladder.Later[i].LapSeconds);
                }
                spacing = Math.Max(spacing, ladder.LongestLandingSeconds);
                // Every further leg may wait as long as the first one.
                int legs = 1 + ladder.FurtherLegs.Length;
                double era = (ladder.Overhead == null ? LoopEraSpacings : LoopEraSpacingsFromTheGround) * legs * spacing;
                return ladder.LoopTakesClosest ? Math.Max(legs * least, Math.Min(LoopEraMostSeconds, era)) : era;
            }
        }

        private const int MeetingSearchesPerEra = 16;
        // Launches that meet the first station looked at for one that meets the next one too.
        private const int LoopLaunchesPerSearch = 2048;

        private double LoopEraStartUT(long era) => floorUT + era * LoopEraSeconds;

        private long LoopEraAt(double ut) => ut > floorUT ? (long)Math.Floor((ut - floorUT) / LoopEraSeconds) : 0;

        // Whether the launches of an era are counted from its own start. For the closest launches only where a
        // ship that waits when the era starts would take the same launch: the one found from that start lies
        // in this era, and the era before has one of its own too, so the ship has not waited for years
        // already. Asked of the stations alone, so it is the same in every build.
        private bool LoopStartsAfresh(long era)
            => !ladder.LoopTakesClosest || era <= 0 || LoopHasOwnLaunch(era) && LoopHasOwnLaunch(era - 1);

        private bool LoopHasOwnLaunch(long era)
            => LoopTryFindStep(LadderFirstStep(LoopEraStartUT(era), double.NaN, ladder.OriginGridUT0, ladder.OriginPeriodSeconds), out long k)
                && LoopEraAt(ladder.OriginGridUT0 + k * ladder.OriginPeriodSeconds) == era;

        // Back to where the launches of `era` are counted from.
        private void LoopRestart(long era)
        {
            while (!LoopStartsAfresh(era))
                era--;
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
                if (LoopTryLaunchIn(era, cycle, due, afterUT, out LadderLaunch launch, out long nextEra))
                {
                    ladderSearchFromUT = double.NaN;
                    AppendLadderLaunch(launch);
                    // Thousands can lie between where the chain is counted from and now, and one line costs
                    // more than finding its launch.
                    if (!(ladder.LoopTakesClosest && launch.LaunchUT <= ladderBuildUT))
                        LogLadderLaunch(launch);
                    return true;
                }
                era = nextEra;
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
        // waits and the spacing after it included, before the next one starts. Without one, `nextEra` is
        // where to go on: the stations were found not to line up before it. A closest launch may lie in
        // a later era, whose first one it then is, as long as none on the way starts afresh.
        private bool LoopTryLaunchIn(
            long era, long cycle, double due, double afterUT, out LadderLaunch launch, out long nextEra)
        {
            nextEra = era + 1;
            launch = default;
            if (cycle >= (era + 1) * LoopEraCycles)
                return false;
            if (LoopTryKeep(cycle, due, afterUT, out launch))
                CommittedLaunchesKept++;
            else if (LadderMeeting != null)
            {
                // A station that is out of reach for longer than one search may come back within the era.
                double from = due;
                for (int search = 1; !LadderTryFindMeeting(cycle, due, from, afterUT, out launch, out long k); search++)
                {
                    from = ladder.OriginGridUT0 + k * ladder.OriginPeriodSeconds;
                    if (from >= LoopEraStartUT(era + 1) || search >= MeetingSearchesPerEra)
                        return false;
                }
            }
            else
            {
                long from = LadderFirstStep(due, afterUT, ladder.OriginGridUT0, ladder.OriginPeriodSeconds);
                if (!LoopTryFindLaunch(from, out long k, out long[] later))
                    return false;
                if (ladder.LoopTakesClosest)
                    cycle = Math.Max(cycle, LoopEraAt(ladder.OriginGridUT0 + k * ladder.OriginPeriodSeconds) * LoopEraCycles);
                launch = LadderWithFurtherLegs(
                    LadderOnGrid(cycle, StationLadderGrid.Origin, k, 0, later, due, 1, LadderLaunchSource.Scan));
            }
            double overUT = launch.LaunchUT + LadderSpacingAfter(launch);
            if (!ladder.LoopTakesClosest)
            {
                long found = LoopEraAt(launch.LaunchUT);
                // Not past an era whose own launch was announced or has left: the search from the era before knows only new ones.
                for (; nextEra < found && !LoopTryKeep(nextEra * LoopEraCycles, LoopEraStartUT(nextEra), double.NaN, out _); nextEra++) { }
                return overUT <= LoopEraStartUT(era + 1);
            }
            // One in the air stays, whatever the new reading makes of the eras after it.
            if (launch.Source == LadderLaunchSource.Commitment && launch.LaunchUT <= ladderBuildUT)
                return true;
            for (; LoopEraStartUT(nextEra) < overUT; nextEra++)
                if (LoopStartsAfresh(nextEra))
                    return false;
            return true;
        }

        // The first step of the start grid at or after `from` that meets the first station as
        // recorded: the one thing a loop waits for before it leaves. It never circles, never
        // leaves the start station off its place and changes no lap on the way. Stations that hardly
        // ever do: with none in one search, its step closest to it.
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
            if (!ladder.LoopTakesClosest)
                return k != StationLineUp.Never;
            long last = from + (long)(ladder.LoopSearchSeconds / ladder.OriginPeriodSeconds);
            if (k == StationLineUp.Never || k > last)
                k = StationLineUp.ClosestStep(from, last, ladder.OriginPeriodSeconds, destination.PeriodSeconds,
                    destination.BiasSeconds - ladder.OriginBiasSeconds);
            return k != StationLineUp.Never;
        }

        // An announced launch that misses the first station keeps its time while a new reading knows none
        // that is better by the station's tolerance.
        private bool LoopStaysClosest(long k, double due, double afterUT)
        {
            if (!ladder.LoopTakesClosest
                || !LoopTryFindStep(LadderFirstStep(due, afterUT, ladder.OriginGridUT0, ladder.OriginPeriodSeconds), out long best))
                return false;
            double Error(long step) => Math.Abs(LadderStrictError(StationLadderGrid.Origin, step, 0.0, null, ladder.Strict[0]));
            return Error(k) <= Error(best) + ladder.Strict[0].ToleranceSeconds;
        }

        // The step to launch at, and the laps the ship stays docked for after its first dock, and flies on the coast
        // after it, until the next station is in place too, or the start station on the way back: of those laps the
        // ones that add the least time, a lap left out counted like one more (as a route picks them), docked ones first
        // among equals. A later step whose run is over sooner goes first, one that is over at the same pass
        // of the last station when it waits less on the way, and before all that one that meets the stations after the
        // next too. Three stations on almost one orbit line up two by two on many launches in a row and all
        // three once in years: with none in one search, or with no later station to read, the first step, its later leg
        // flown as recorded (`steps` null), so a loop never stands still for a station no launch meets.
        private bool LoopTryFindLaunch(long from, out long k, out long[] steps)
        {
            steps = null;
            if (!LoopTryFindStep(from, out k))
                return false;
            int j = ladder.SearchesLater ? Array.FindIndex(ladder.Strict, s => s.LaterPlaces > 0) : -1;
            if (j < 0)
                return true;
            bool goesOn = !ladder.LoopTakesClosest && !double.IsNaN(ladder.Strict[j].PeriodSeconds), all = false;
            long last = from + (long)(ladder.LoopSearchSeconds / ladder.OriginPeriodSeconds), first = k, step = k;
            double soonest = double.PositiveInfinity, longer = double.PositiveInfinity;
            // Runs over at one pass of a station differ by no more than they are early or late there.
            double samePass = 2.0 * ladder.Strict.Max(s => s.ToleranceSeconds);
            for (int i = 0; i < LoopLaunchesPerSearch && !(all && (step - first) * ladder.OriginPeriodSeconds > soonest + samePass); i++)
            {
                LoopWayOn way = LoopWayOnFrom(step, ladder.Strict[j]);
                double over = (step - first) * ladder.OriginPeriodSeconds + way.LongerSeconds;
                bool better = way.MeetsAll != all ? way.MeetsAll
                    : over < soonest - samePass || over <= soonest + samePass && way.LongerSeconds < longer;
                if (way.Steps != null && better)
                {
                    soonest = way.MeetsAll != all ? over : Math.Min(soonest, over);
                    all = way.MeetsAll;
                    longer = way.LongerSeconds;
                    k = step;
                    steps = (long[])way.Steps.Clone();
                }
                if (!goesOn || !LoopTryFindStep(step + 1, out step) || step > last)
                    break;
            }
            if (steps == null)
                LogNoLapsMeet(ladder.OriginGridUT0 + k * ladder.OriginPeriodSeconds, ladder.Strict[j]);
            return true;
        }

        // How a launch goes on from its first station: the changed laps with which it meets the next one, null for none,
        // whether it meets those after it too, and how much longer than recorded it is on its way to the last.
        private struct LoopWayOn
        {
            public long[] Steps;
            public bool MeetsAll;
            public double LongerSeconds;
        }

        // Kept: with no launch that meets them all for years, every search looks at the same thousands of line-ups as the
        // one before it.
        private LoopWayOn LoopWayOnFrom(long step, in StationLadderStrict next)
        {
            if (loopWaysOn.TryGetValue(step, out LoopWayOn way))
                return way;
            var laps = new long[ladder.Later.Length];
            if (LadderTryLeastLaps(StationLadderGrid.Origin, step, 0.0, null, next, 0, ladder.LegPlaces, laps))
            {
                way = new LoopWayOn { Steps = laps, MeetsAll = true };
                double lastDockUT = next.DockUT;
                foreach (LadderFurtherLeg leg in ladder.FurtherLegs)
                {
                    lastDockUT = leg.Station.DockUT;
                    if (!LadderTryLeastLaps(StationLadderGrid.Origin, step, 0.0, null, leg.Station, leg.FirstPlace, leg.EndPlace, laps)
                        && !double.IsNaN(leg.Station.PeriodSeconds))
                        way.MeetsAll = false;
                }
                way.LongerSeconds = LadderLaterSeconds(laps, null, laps.Length)
                    + LadderUndockSeconds(LadderOffset(StationLadderGrid.Origin, step), 0.0, laps, null, lastDockUT);
            }
            if (loopWaysOn.Count >= 4 * LoopLaunchesPerSearch)
                loopWaysOn.Clear();
            loopWaysOn[step] = way;
            return way;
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
            LadderDockedSearch stay = docked < 0 ? default : LadderDockedLaps(grid, k, firstLegSeconds, steps, back, docked);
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
                if (!LadderTryDockedLaps(docked >= 0, stay, error, station, out long n))
                    continue;
                double total = coastSeconds + (n == 0 ? 0.0 : Math.Abs(n) * stay.LapSeconds);
                if (total >= least)
                    continue;
                least = total;
                bestCoast = m;
                bestDocked = stay.StepsOf(n);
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

        // `n` counts from the stay with no changed laps (LadderDockedSearch.StepsOf).
        private static bool LadderTryDockedLaps(
            bool docked, in LadderDockedSearch stay, double error, in StationLadderStrict station, out long n)
        {
            n = 0;
            double off = error - station.MiddleSeconds, half = station.HalfWidthSeconds;
            if (Math.Abs(off) <= half)
                return true;
            if (!docked)
                return false;
            long more = StationLineUp.FirstStep(1, stay.LapSeconds, station.PeriodSeconds, off, half);
            long fewer = StationLineUp.FirstStep(1, stay.LapSeconds, station.PeriodSeconds, -off, half);
            bool canStay = more != StationLineUp.Never && more <= stay.MaxSteps;
            bool canLeave = fewer != StationLineUp.Never && fewer <= -stay.MinSteps;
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
            if (lo > hi)
                return false;
            StationCommittedLaunch pin = committedLaunches[lo];
            // The closest launch after the one before, or the first of a chain, may be the first of a later era.
            if (ladder.LoopTakesClosest && pin.Cycle > cycle && pin.Cycle % LoopEraCycles == 0
                && (double.IsNaN(afterUT) || lo > 0 && committedLaunches[lo - 1].Cycle == cycle - 1)
                && LoopIsOneChain(cycle / LoopEraCycles, pin.Cycle / LoopEraCycles))
                cycle = pin.Cycle;
            if (pin.Cycle != cycle)
                return false;
            // Another chain's cycle of the same number.
            if (pin.LaunchUT < LoopEraStartUT(cycle / LoopEraCycles) - StationLadder.CommitmentMoveSlackSeconds)
                return false;
            return LadderTryKeepLaunched(pin, cycle, due, afterUT, out kept)
                || LadderEvaluatePin(pin, cycle, due, afterUT, out kept) == null;
        }

        private bool LoopIsOneChain(long era, long laterEra)
        {
            while (++era <= laterEra)
                if (LoopStartsAfresh(era))
                    return false;
            return true;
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
