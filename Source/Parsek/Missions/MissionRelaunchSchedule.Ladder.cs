using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The station ladder mode of MissionRelaunchSchedule (docs/dev/plans/plan-route-destination-lock.md
    // 4.6, step 2b). One schedule owns the mixed chain: rung-1 launches on the start station's
    // grid, rung-4 launches on the destination's, resolved in order from the chain's base. The
    // k grid of every other schedule (lastK, the throttle snap, ut0 + k * anchorPeriod) is not
    // used here; every query surface the other modes answer is answered from the LadderLaunch
    // list, whose indexes are absolute cycles (the route's cursor numbering) counted from the
    // base. Pure apart from the logging.
    internal sealed partial class MissionRelaunchSchedule
    {
        private readonly StationLadderInput ladder;
        private readonly List<LadderLaunch> ladderLaunches = new List<LadderLaunch>();
        private long ladderFirstCycle;
        private int ladderPinIndex;
        private bool ladderCapWarned;
        // The game UT of the build, NaN when it has none: what is announced and what has launched
        // are told apart by it (LadderEarliest, LadderTryKeepLaunched).
        private readonly double ladderBuildUT;
        private long ladderProbes;
        // The docked waiting every launch leaves out; null when it leaves out none.
        private readonly GhostPlaybackLogic.LoopCut[] ladderStayCuts;
        // The loop-clock timing of every launch with extra or fewer laps, by absolute cycle; of
        // every launch when the docked waiting is shortened.
        private readonly Dictionary<long, LaunchTimingEntry> ladderTimings =
            new Dictionary<long, LaunchTimingEntry>();

        /// <summary>True when this is a supply route's station ladder schedule.</summary>
        internal bool IsStationLadder => ladder != null;

        /// <summary>The absolute cycle of the chain's first launch (the base launch, or the
        /// first launch after a virtual base). 0 for every other schedule.</summary>
        internal long LadderFirstCycle => ladder != null ? ladderFirstCycle : 0;

        /// <summary>How many strict-station evaluations the ladder has run (diagnostic, the
        /// rebuild-cost cell).</summary>
        internal long LadderProbeCount => ladderProbes;

        /// <summary>The launches the ladder has resolved so far (diagnostic).</summary>
        internal int LadderResolvedCount => ladderLaunches.Count;

        /// <summary>The base the chain was built from (lock plan 4.6 item 4): the route's base,
        /// or none when the chain starts at the floor. What a route records before the chain's
        /// first launch has passed, so a virtual base survives a save.</summary>
        internal StationLadderBase LadderBuiltBase => ladder != null ? ladderBuiltBase : default;

        private StationLadderBase ladderBuiltBase;

        /// <summary>
        /// The start station this ladder reads (its pid, its live phase bias and its period, the
        /// build's reading): the live station at <c>u</c> stands where the recording had it at
        /// <c>u + bias</c>. False on every other schedule. Pure.
        /// </summary>
        internal bool TryGetLadderStartStation(out uint pid, out double biasSeconds, out double periodSeconds)
        {
            pid = 0u;
            biasSeconds = double.NaN;
            periodSeconds = double.NaN;
            if (ladder == null || ladder.OriginPid == 0u || !IsPositiveFinite(ladder.OriginPeriodSeconds)
                || double.IsNaN(ladder.OriginBiasSeconds) || double.IsInfinity(ladder.OriginBiasSeconds))
                return false;
            pid = ladder.OriginPid;
            biasSeconds = ladder.OriginBiasSeconds;
            periodSeconds = ladder.OriginPeriodSeconds;
            return true;
        }

        internal MissionRelaunchSchedule(
            StationLadderInput ladderInput, double floorUT, double minSpacingSeconds,
            StationLadderBase ladderBase, IReadOnlyList<StationCommittedLaunch> committed,
            double buildUT = double.NaN)
        {
            ladder = ladderInput;
            ladderBuildUT = buildUT;
            ut0 = ladderInput != null ? ladderInput.OriginGridUT0 : double.NaN;
            anchorPeriod = ladderInput != null ? ladderInput.OriginPeriodSeconds : double.NaN;
            otherPeriods = System.Array.Empty<double>();
            otherTolerances = System.Array.Empty<double>();
            this.floorUT = floorUT;
            lookaheadMultiples = 0;
            minSpacing = (double.IsNaN(minSpacingSeconds) || minSpacingSeconds < 0.0) ? 0.0 : minSpacingSeconds;
            knob = null;
            stationLock = null;
            committedLaunches = committed != null && committed.Count > 0 ? committed : null;
            loneGrid = false;
            FirstLaunchUT = double.NaN;
            MinIntervalSeconds = double.NaN;
            MaxIntervalSeconds = double.NaN;
            AverageIntervalSeconds = double.NaN;
            if (ladderInput == null || ladderInput.Strict == null || ladderInput.Strict.Length == 0
                || !IsPositiveFinite(ladderInput.OriginPeriodSeconds)
                || !IsPositiveFinite(ladderInput.DestinationPeriodSeconds)
                || double.IsNaN(floorUT) || double.IsInfinity(floorUT))
                return;

            if (ladder.StayLaps > 0)
                ladderStayCuts = new[]
                {
                    new GhostPlaybackLogic.LoopCut
                    {
                        StartUT = ladder.Stay.StartUT, LengthSeconds = ladder.StayCutSeconds,
                    }
                };
            ladderBuiltBase = ladderBase;
            if (!LadderInstallFirst(ladderBase))
                return;
            FirstLaunchUT = ladderLaunches[0].LaunchUT;

            double minInterval = double.PositiveInfinity;
            double maxInterval = double.NegativeInfinity;
            for (int i = 0; i < MinIntervalProbeLaunches; i++)
            {
                if (!LadderExtendOnce())
                    break;
                double interval = ladderLaunches[ladderLaunches.Count - 1].LaunchUT
                    - ladderLaunches[ladderLaunches.Count - 2].LaunchUT;
                if (interval < minInterval) minInterval = interval;
                if (interval > maxInterval) maxInterval = interval;
            }
            MinIntervalSeconds = double.IsPositiveInfinity(minInterval) ? anchorPeriod : minInterval;
            MaxIntervalSeconds = double.IsNegativeInfinity(maxInterval) ? anchorPeriod : maxInterval;
            AverageIntervalSeconds = ladderLaunches.Count >= 2
                ? (ladderLaunches[ladderLaunches.Count - 1].LaunchUT - ladderLaunches[0].LaunchUT)
                    / (ladderLaunches.Count - 1)
                : anchorPeriod;
        }

        private static bool IsPositiveFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v) && v > 0.0;
        }

        // The coast lap a launch's changed laps are counted in, 0 when it flies as recorded.
        private double LadderCoastLapOf(long laps)
        {
            return laps != 0 && ladder.Coast != null ? ladder.Coast.PeriodSeconds : 0.0;
        }

        // The chain's first launch: the base installed as recorded, or the first derived launch
        // after a virtual base or from the floor.
        private bool LadderInstallFirst(StationLadderBase ladderBase)
        {
            if (ladderBase.Set && !ladderBase.IsVirtual
                && !double.IsNaN(ladderBase.LaunchUT) && !double.IsInfinity(ladderBase.LaunchUT)
                && ladderBase.Cycle >= 0)
            {
                ladderFirstCycle = ladderBase.Cycle;
                LadderLaunch b = LadderDescribe(ladderBase.Cycle, ladderBase.LaunchUT, double.NaN,
                    ladderBase.Rung, ladderBase.Laps, LadderLaunchSource.Base);
                AppendLadderLaunch(b);
                return true;
            }
            long cycle = 0;
            double due = floorUT;
            if (ladderBase.Set && ladderBase.IsVirtual && ladderBase.Cycle >= -1)
            {
                cycle = ladderBase.Cycle + 1;
                if (!double.IsNaN(ladderBase.LaunchUT) && !double.IsInfinity(ladderBase.LaunchUT)
                    && ladderBase.LaunchUT > due)
                    due = ladderBase.LaunchUT;
            }
            ladderFirstCycle = cycle;
            return LadderResolve(cycle, due, double.NaN);
        }

        // Appends the launch after the chain's tail. False on the CPU valve.
        private bool LadderExtendOnce()
        {
            if (ladderLaunches.Count == 0)
                return false;
            if (ladderLaunches.Count >= StationLadder.MaxLaunchesFromBase)
            {
                if (!ladderCapWarned)
                {
                    ladderCapWarned = true;
                    ParsekLog.Warn("MissionPeriodicity",
                        $"station ladder: mission={ladder.Tag} reached " +
                        $"{StationLadder.MaxLaunchesFromBase.ToString(CultureInfo.InvariantCulture)} launches " +
                        "from its base in one build; parking at the last launch until the route re-bases");
                }
                return false;
            }
            LadderLaunch prev = ladderLaunches[ladderLaunches.Count - 1];
            double due = Math.Max(prev.LaunchUT + LadderSpacingAfter(prev), floorUT);
            return LadderResolve(prev.Cycle + 1, due, prev.LaunchUT);
        }

        // The spacing after a launch: the relaunch spacing (already at least the span), and at
        // least the whole run when it flies extra laps, so the next run never starts over it.
        private double LadderSpacingAfter(in LadderLaunch prev)
        {
            if (prev.Laps <= 0 || ladder.Coast == null)
                return minSpacing;
            return Math.Max(minSpacing,
                ladder.Coast.SpanSeconds - ladder.StayCutSeconds + prev.Laps * ladder.Coast.PeriodSeconds);
        }

        // The seconds `laps` extra laps of the coast add to everything after it.
        private double LadderLapSeconds(long laps)
        {
            return laps == 0 || ladder.Coast == null ? 0.0 : laps * ladder.Coast.PeriodSeconds;
        }

        // True when the coast can fly `laps` more (or fewer) than recorded.
        private bool LadderLapsAllowed(long laps)
        {
            return laps == 0
                || (ladder.Coast != null && laps >= ladder.Coast.MinExtraLaps && laps <= ladder.Coast.MaxExtraLaps);
        }

        // Resolves the launch of one cycle that comes due at `due`: the previous build's launch
        // when it has flown or is still admissible (4.6 item 3), else the rung scan, from the
        // build's clock on when this cycle cannot have launched before it (LadderEarliest).
        // `afterUT` is the previous launch (NaN for the chain's first): every launch is strictly
        // after it, so a zero spacing still steps the chain forward instead of repeating one UT.
        private bool LadderResolve(long cycle, double due, double afterUT)
        {
            if (LadderTryKeepCommitted(cycle, due, afterUT, out LadderLaunch kept))
            {
                AppendLadderLaunch(kept);
                CommittedLaunchesKept++;
                LogLadderLaunch(kept);
                return true;
            }
            LadderLaunch derived = LadderScan(cycle, due, LadderEarliest(due), afterUT);
            AppendLadderLaunch(derived);
            LogLadderLaunch(derived);
            return true;
        }

        // 4.6 item 4: a cycle re-derived after the base launches at or after the build's clock, or
        // the route owes a delivery, and shows a ship in mid-flight, for a run nobody saw leave.
        // That holds once an announced launch was let go (it and every later one were still to
        // come) and for a chain that knows its base but no announced launch. It does not hold
        // while the announced launches have all flown: the clock then jumped past the whole list
        // in one tick, and the runs that follow it are owed at their own times.
        private double LadderEarliest(double due)
        {
            bool stillToCome = commitmentReleased || (committedLaunches == null && ladderBuiltBase.Set);
            return stillToCome && ladderBuildUT > due ? ladderBuildUT : due;
        }

        // Rungs 1 and 2: a good launch is one on the start station's grid at or after due with
        // every strict station inside its tolerance, flown as recorded or with changed laps of the
        // coast. The cap decides only whether to wait at all (R-1): with a good launch in
        // [due, due + cap], both ends inclusive, the one the ladder's rule prefers
        // (StationLadder.IsPreferred) is taken, inside the cap or after it; with none, rung 4 at
        // once: the destination's first window at or after due. On either grid the scan starts no
        // earlier than the first step strictly after `afterUT`.
        // `earliest` past due (LadderEarliest) moves the launch, not the wait: a good launch
        // between due and it still says the run waits, so a cycle let go under a reading that
        // did not really change gets its launch back. Past the whole cap the wait starts over.
        private LadderLaunch LadderScan(long cycle, double due, double earliest, double afterUT)
        {
            double ut0S = ladder.OriginGridUT0;
            double tS = ladder.OriginPeriodSeconds;
            double waitFrom = earliest > due + ladder.CapSeconds ? earliest : due;
            long k0 = LadderFirstStep(earliest, afterUT, ut0S, tS);
            long k1 = StationLadder.GridFloor(waitFrom + ladder.CapSeconds, ut0S, tS);
            LadderCandidate? gone = null;
            for (long k = LadderFirstStep(waitFrom, afterUT, ut0S, tS); k < k0 && !gone.HasValue; k++)
                LadderFindLaps(k, ut0S + k * tS, ref gone);
            if (gone.HasValue)
                k1 = StationLadder.GridFloor(earliest + ladder.CapSeconds, ut0S, tS);
            LadderCandidate? best = null;
            long bestK = 0;
            for (long k = k0; best.HasValue || k <= k1; k++)
            {
                double launchUT = ut0S + k * tS;
                // A step's best case is the recorded flight, and it worsens with every step: once
                // it does not win, no later one can.
                if (best.HasValue && !StationLadder.IsPreferred(ladder.Rule,
                        new LadderCandidate { LaunchUT = launchUT }, best.Value))
                    break;
                if (LadderFindLaps(k, launchUT, ref best))
                    bestK = k;
            }
            if (best.HasValue)
                return LadderOnGrid(cycle, StationLadderGrid.Origin, bestK, best.Value.Laps, due,
                    (byte)(best.Value.Laps == 0 ? 1 : 2), LadderLaunchSource.Scan);
            long kD = LadderFirstStep(earliest, afterUT, ladder.DestinationGridUT0, ladder.DestinationPeriodSeconds);
            return LadderOnGrid(cycle, StationLadderGrid.Destination, kD, 0, due, 4, LadderLaunchSource.Scan);
        }

        // Tries every lap count the coast can fly at step k of the start station's grid: 0 first,
        // then -1, +1, -2, +2 and so on (the same order as the phasing knob's). Replaces `best`
        // with each preferred one that puts every strict station inside its tolerance; true when
        // it did.
        private bool LadderFindLaps(long k, double launchUT, ref LadderCandidate? best)
        {
            bool found = LadderTryLaps(k, launchUT, 0, ref best);
            if (ladder.Coast == null)
                return found;
            long most = Math.Max(-ladder.Coast.MinExtraLaps, ladder.Coast.MaxExtraLaps);
            for (long n = 1; n <= most; n++)
            {
                found |= LadderTryLaps(k, launchUT, -n, ref best);
                found |= LadderTryLaps(k, launchUT, n, ref best);
            }
            return found;
        }

        private bool LadderTryLaps(long k, double launchUT, long laps, ref LadderCandidate? best)
        {
            if (!LadderLapsAllowed(laps))
                return false;
            var candidate = new LadderCandidate
            {
                LaunchUT = launchUT, Laps = laps, ExtraSeconds = LadderLapSeconds(laps),
            };
            if (best.HasValue && !StationLadder.IsPreferred(ladder.Rule, candidate, best.Value))
                return false;
            if (!LadderStrictWithin(StationLadderGrid.Origin, k, laps))
                return false;
            best = candidate;
            return true;
        }

        // The smallest grid step at or after `due` and strictly after `afterUT` (ignored when NaN).
        private static long LadderFirstStep(double due, double afterUT, double origin, double period)
        {
            long k = StationLadder.GridCeil(due, origin, period);
            if (!double.IsNaN(afterUT) && !double.IsInfinity(afterUT))
            {
                long kAfter = StationLadder.GridFloor(afterUT, origin, period) + 1;
                if (kAfter > k)
                    k = kAfter;
            }
            return k;
        }

        // True when every strict station is inside its tolerance at step k of a grid with `laps`
        // extra laps.
        private bool LadderStrictWithin(StationLadderGrid grid, long k, long laps)
        {
            StationLadderStrict[] strict = ladder.Strict;
            for (int j = 0; j < strict.Length; j++)
            {
                ladderProbes++;
                double err = LadderStrictError(grid, k, laps, strict[j]);
                if (double.IsNaN(err) || Math.Abs(err) > strict[j].ToleranceSeconds)
                    return false;
            }
            return true;
        }

        // A strict station's signed error at step k of a grid with `laps` extra laps: the
        // schedule's convention, scored relative to the grid's own bias. Every strict dock is
        // after the coast, so the laps move all of them alike; the docked waiting left out moves
        // only those after it.
        private double LadderStrictError(StationLadderGrid grid, long k, long laps, in StationLadderStrict s)
        {
            double period = grid == StationLadderGrid.Destination
                ? ladder.DestinationPeriodSeconds : ladder.OriginPeriodSeconds;
            double gridBias = grid == StationLadderGrid.Destination
                ? ladder.DestinationBiasSeconds : ladder.OriginBiasSeconds;
            return MissionPeriodicity.SignedPhaseWrap(
                k * period + LadderLapSeconds(laps) - s.StayCutSeconds + (s.BiasSeconds - gridBias), s.PeriodSeconds);
        }

        private LadderLaunch LadderOnGrid(
            long cycle, StationLadderGrid grid, long k, long laps, double due, byte rung, LadderLaunchSource source)
        {
            bool onD = grid == StationLadderGrid.Destination;
            double origin = onD ? ladder.DestinationGridUT0 : ladder.OriginGridUT0;
            double period = onD ? ladder.DestinationPeriodSeconds : ladder.OriginPeriodSeconds;
            var launch = new LadderLaunch
            {
                Cycle = cycle,
                LaunchUT = origin + k * period,
                DueUT = due,
                Rung = rung,
                Laps = laps,
                CoastLapSeconds = LadderCoastLapOf(laps),
                Grid = grid,
                GridK = k,
                GridOriginUT = origin,
                DestinationErrorSeconds = onD ? 0.0 : LadderStrictError(grid, k, laps, ladder.Strict[0]),
                ReturnErrorSeconds = double.NaN,
                Source = source,
            };
            for (int j = 1; j < ladder.Strict.Length; j++)
            {
                if (ladder.Strict[j].Role == StationRole.Return)
                {
                    launch.ReturnErrorSeconds = LadderStrictError(grid, k, laps, ladder.Strict[j]);
                    break;
                }
            }
            return launch;
        }

        // A launch at a UT off this build's grids (the base, recorded under an older reading):
        // its errors are read at its own UT. Laps the coast cannot fly (none recorded, or outside
        // its limits) are dropped with a Warn: the run is then drawn as recorded.
        private LadderLaunch LadderDescribe(
            long cycle, double launchUT, double due, byte rung, long laps, LadderLaunchSource source)
        {
            if (!LadderLapsAllowed(laps))
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.WarnRateLimited("MissionPeriodicity", "station-ladder-laps." + ladder.Tag,
                    $"station ladder: mission={ladder.Tag} base cycle={cycle.ToString(ic)} has " +
                    $"extraLaps={laps.ToString(ic)} its coast cannot fly " +
                    $"(coast={(ladder.Coast != null ? ladder.Coast.ToString() : "none")}); flown as recorded", 60.0);
                laps = 0;
            }
            bool onD = rung == 4;
            double origin = onD ? ladder.DestinationGridUT0 : ladder.OriginGridUT0;
            double period = onD ? ladder.DestinationPeriodSeconds : ladder.OriginPeriodSeconds;
            var launch = new LadderLaunch
            {
                Cycle = cycle,
                LaunchUT = launchUT,
                DueUT = due,
                Rung = rung,
                Laps = laps,
                CoastLapSeconds = LadderCoastLapOf(laps),
                Grid = onD ? StationLadderGrid.Destination : StationLadderGrid.Origin,
                GridK = (long)Math.Round((launchUT - origin) / period),
                GridOriginUT = origin,
                DestinationErrorSeconds = ErrorAtUT(launchUT, laps, ladder.Strict[0]),
                ReturnErrorSeconds = double.NaN,
                Source = source,
            };
            for (int j = 1; j < ladder.Strict.Length; j++)
            {
                if (ladder.Strict[j].Role == StationRole.Return)
                {
                    launch.ReturnErrorSeconds = ErrorAtUT(launchUT, laps, ladder.Strict[j]);
                    break;
                }
            }
            return launch;
        }

        private double ErrorAtUT(double launchUT, long laps, in StationLadderStrict s)
        {
            return MissionPeriodicity.SignedPhaseWrap(
                launchUT - ladder.UT0 + LadderLapSeconds(laps) - s.StayCutSeconds + s.BiasSeconds, s.PeriodSeconds);
        }

        // 4.6 item 3: the previous build's launch of this cycle is kept at the nearest point of
        // its rung's grid under this build's reading when (a) it moved by at most that grid's
        // bias change plus 1 ms, (b) it is at or after this build's due time and strictly after
        // the previous launch and (c) its rung still admits it (rungs 1 and 2: every strict station
        // inside its tolerance with the announced laps; rung 4: always). The first launch not kept releases it and every
        // later one. With a build clock, a launch that has flown is kept as it was
        // (LadderTryKeepLaunched) and an announced one must also still be ahead of it.
        private bool LadderTryKeepCommitted(long cycle, double due, double afterUT, out LadderLaunch kept)
        {
            kept = default;
            if (committedLaunches == null || commitmentReleased)
                return false;
            while (ladderPinIndex < committedLaunches.Count
                && committedLaunches[ladderPinIndex].Rung != 0
                && committedLaunches[ladderPinIndex].Cycle < cycle)
                ladderPinIndex++;
            if (ladderPinIndex >= committedLaunches.Count)
                return false;
            StationCommittedLaunch pin = committedLaunches[ladderPinIndex];
            // A route saved with more than one run owed knows its base and the next launch only:
            // the cycles between them have flown and are derived from the base.
            if (pin.Rung != 0 && pin.Cycle > cycle && LadderBaseIsRecordedLaunch)
                return false;
            if (LadderTryKeepLaunched(pin, cycle, due, afterUT, out kept))
            {
                ladderPinIndex++;
                return true;
            }
            string why = LadderEvaluatePin(pin, cycle, due, afterUT, out kept);
            var ic = CultureInfo.InvariantCulture;
            if (why != null)
            {
                commitmentReleased = true;
                if (!MissionPeriodicity.SuppressLogging)
                    ParsekLog.Verbose("MissionPeriodicity",
                        $"station ladder commitment released: mission={ladder.Tag} cycle={cycle.ToString(ic)} " +
                        $"launchUT={pin.LaunchUT.ToString("F2", ic)} rung={pin.Rung.ToString(ic)}: {why}; " +
                        "this and every later launch are re-derived");
                return false;
            }
            ladderPinIndex++;
            return true;
        }

        private bool LadderBaseIsRecordedLaunch
            => ladderBuiltBase.Set && !ladderBuiltBase.IsVirtual && !ladderBuiltBase.Derived;

        // 4.6 item 3: a launch whose UT has passed never changes, whatever the stations read now.
        // The base holds the newest one the route has consumed; this keeps the ones after it (a
        // run under way before the route recorded it, runs still owed). Not for launches of
        // another chain: before the floor (the route was stopped and started again), or when the
        // base was derived from cursors that counted another clock since.
        private bool LadderTryKeepLaunched(
            in StationCommittedLaunch pin, long cycle, double due, double afterUT, out LadderLaunch kept)
        {
            kept = default;
            if (!(pin.LaunchUT <= ladderBuildUT) || pin.Cycle != cycle || ladderBuiltBase.Derived
                || (pin.Rung != 1 && pin.Rung != 2 && pin.Rung != 4))
                return false;
            double from = ladderBuiltBase.IsVirtual && ladderBuiltBase.LaunchUT > floorUT
                ? ladderBuiltBase.LaunchUT : floorUT;
            if (pin.LaunchUT < from - 1e-6 || pin.LaunchUT <= afterUT)
                return false;
            kept = LadderDescribe(cycle, pin.LaunchUT, due, pin.Rung, pin.ShiftRevs, LadderLaunchSource.Commitment);
            return true;
        }

        private string LadderEvaluatePin(
            in StationCommittedLaunch pin, long cycle, double due, double afterUT, out LadderLaunch kept)
        {
            kept = default;
            var ic = CultureInfo.InvariantCulture;
            if (pin.Rung == 0 || pin.Cycle != cycle)
                return "no announced launch for this cycle";
            if (double.IsNaN(pin.LaunchUT) || double.IsInfinity(pin.LaunchUT))
                return "no launch UT";
            if (pin.Rung != 1 && pin.Rung != 2 && pin.Rung != 4)
                return "rung " + pin.Rung.ToString(ic) + " is not built";
            long laps = pin.ShiftRevs;
            if ((pin.Rung == 2) != (laps != 0))
                return "extraLaps=" + laps.ToString(ic) + " on rung " + pin.Rung.ToString(ic);
            if (!LadderLapsAllowed(laps))
                return "the coast cannot fly extraLaps=" + laps.ToString(ic);
            // A trim can leave a direct hop another coast with another lap: the same number of
            // laps is then another run. A pin seeded from the save does not know its lap.
            if (laps != 0 && ladder.Coast.HoldsClock && pin.CoastLapSeconds > 0.0
                && Math.Abs(pin.CoastLapSeconds - ladder.Coast.PeriodSeconds) > StationLadder.CommitmentMoveSlackSeconds)
                return $"announced on a coast lap of {pin.CoastLapSeconds.ToString("F2", ic)}s, " +
                    $"now {ladder.Coast.PeriodSeconds.ToString("F2", ic)}s";
            bool onD = pin.Rung == 4;
            StationLadderGrid grid = onD ? StationLadderGrid.Destination : StationLadderGrid.Origin;
            double origin = onD ? ladder.DestinationGridUT0 : ladder.OriginGridUT0;
            double period = onD ? ladder.DestinationPeriodSeconds : ladder.OriginPeriodSeconds;
            double kReal = (pin.LaunchUT - origin) / period;
            if (double.IsNaN(kReal) || Math.Abs(kReal) > long.MaxValue / 4)
                return "off its grid";
            long kNew = (long)Math.Round(kReal);
            double utNew = origin + kNew * period;
            double allowance = StationLadder.CommitmentMoveSlackSeconds;
            if (pin.GridOriginKnown && !double.IsNaN(pin.GridOriginUT) && !double.IsInfinity(pin.GridOriginUT))
                allowance += Math.Abs(origin - pin.GridOriginUT);
            double moved = Math.Abs(utNew - pin.LaunchUT);
            if (moved > allowance)
                return $"moved {moved.ToString("F3", ic)}s on its grid (allowed {allowance.ToString("F3", ic)}s)";
            if (utNew < due - 1e-6)
                return $"before the due time {due.ToString("F2", ic)}";
            if (utNew < ladderBuildUT - 1e-6)
                return $"before the build at {ladderBuildUT.ToString("F2", ic)}";
            if (!double.IsNaN(afterUT) && !double.IsInfinity(afterUT)
                && kNew <= StationLadder.GridFloor(afterUT, origin, period))
                return $"not after the previous launch {afterUT.ToString("F2", ic)}";
            if (!onD && !LadderStrictWithin(grid, kNew, laps))
                return "a strict station is out of tolerance under the new reading";
            kept = LadderOnGrid(cycle, grid, kNew, laps, due, pin.Rung, LadderLaunchSource.Commitment);
            return null;
        }

        private void AppendLadderLaunch(in LadderLaunch launch)
        {
            ladderLaunches.Add(launch);
            bool coastRetimed = launch.Laps != 0 && ladder.Coast != null;
            if (coastRetimed || ladderStayCuts != null)
                ladderTimings[launch.Cycle] = ComposeTimingEntry(
                    ladder.Coast?.StartUT ?? double.NaN, ladder.Coast?.EndUT ?? double.NaN,
                    ladder.Coast?.PeriodSeconds ?? 0.0, ladder.Coast?.RecordedLaps ?? 0, ladderStayCuts,
                    ladder.Coast?.SpanSeconds ?? ladder.Stay.SpanSeconds, coastRetimed ? launch.Laps : 0,
                    Math.Abs(launch.DestinationErrorSeconds),
                    Math.Abs(launch.DestinationErrorSeconds) <= ladder.Strict[0].ToleranceSeconds,
                    coastRetimed ? ladder.Coast.HoldUT : double.NaN);
            resolvedStationLaunches.Add(new StationCommittedLaunch
            {
                LaunchUT = launch.LaunchUT,
                ShiftRevs = launch.Laps,
                Cycle = launch.Cycle,
                Rung = launch.Rung,
                GridOriginUT = launch.GridOriginUT,
                GridOriginKnown = !double.IsNaN(launch.GridOriginUT),
                CoastLapSeconds = launch.CoastLapSeconds,
            });
        }

        private void LogLadderLaunch(in LadderLaunch l)
        {
            if (MissionPeriodicity.SuppressLogging)
                return;
            var ic = CultureInfo.InvariantCulture;
            double tol = ladder.Strict[0].ToleranceSeconds;
            string source = l.Source == LadderLaunchSource.Commitment ? "commitment" : "scan";
            ParsekLog.InfoRateLimited("MissionPeriodicity",
                "station-ladder." + ladder.Tag + ".r" + l.Rung.ToString(ic),
                $"Route station ladder: mission={ladder.Tag} cycle={l.Cycle.ToString(ic)} " +
                $"due={l.DueUT.ToString("F2", ic)} rung={l.Rung.ToString(ic)} extraLaps={l.Laps.ToString(ic)} " +
                $"destErr={l.DestinationErrorSeconds.ToString("F2", ic)} tol={tol.ToString("F2", ic)} " +
                (double.IsNaN(l.ReturnErrorSeconds) ? "" : $"returnErr={l.ReturnErrorSeconds.ToString("F2", ic)} ") +
                $"wait={(l.LaunchUT - l.DueUT).ToString("F2", ic)} cap={ladder.CapSeconds.ToString("F0", ic)} " +
                $"launchUT={l.LaunchUT.ToString("F2", ic)} from={source}");
        }

        /// <summary>The seconds ladder cycle <paramref name="cycle"/> runs longer than the
        /// run without extra laps (<see cref="StationLadderCoast"/>; negative with fewer; the docked
        /// waiting every run leaves out is not in it), 0 on every rung-1 and
        /// rung-4 launch, on another schedule and for an unresolved cycle. Everything after the
        /// coast, its docks included, moves by it.</summary>
        internal double LadderExtraSeconds(long cycle)
        {
            return TryGetLadderLaunch(cycle, out LadderLaunch l) ? LadderLapSeconds(l.Laps) : 0.0;
        }

        // The seconds a ladder launch moves a recorded event: its laps for an event at or after
        // the coast's end (the held instant of a direct hop's coast), 0 before it, less the docked
        // waiting left out before the event.
        internal double LadderEventShiftSeconds(in LadderLaunch launch, double eventUT)
        {
            double stay = ladderStayCuts == null
                ? 0.0 : GhostPlaybackLogic.CompressSpanUT(eventUT, ladderStayCuts) - eventUT;
            if (ladder?.Coast == null || launch.Laps == 0)
                return stay;
            double from = ladder.Coast.HoldsClock ? ladder.Coast.HoldUT : ladder.Coast.EndUT - 1e-6;
            return eventUT >= from ? LadderLapSeconds(launch.Laps) + stay : stay;
        }

        // Extends the chain until its tail is after `ut` (or the valve parks it).
        private void LadderCover(double ut)
        {
            while (ladderLaunches.Count > 0 && ladderLaunches[ladderLaunches.Count - 1].LaunchUT <= ut)
                if (!LadderExtendOnce())
                    break;
        }

        /// <summary>
        /// The ladder launch of absolute cycle <paramref name="cycle"/>, extending the chain to
        /// it (lock plan 4.6 item 2: the span clock, the ladder line, the Next cell and the
        /// catch-up instant read it). False on another schedule, for a cycle before the chain's
        /// first one, or past the CPU valve.
        /// </summary>
        internal bool TryGetLadderLaunch(long cycle, out LadderLaunch launch)
        {
            launch = default;
            if (ladder == null || ladderLaunches.Count == 0)
                return false;
            long idx = cycle - ladderFirstCycle;
            if (idx < 0)
                return false;
            while (ladderLaunches.Count <= idx)
                if (!LadderExtendOnce())
                    return false;
            launch = ladderLaunches[(int)idx];
            return true;
        }

        /// <summary>The newest ladder launch at or before <paramref name="ut"/> (what the route
        /// writes as its chain base). False before the chain's first launch.</summary>
        internal bool TryGetLadderLaunchAtOrBefore(double ut, out LadderLaunch launch)
        {
            launch = default;
            if (!LadderTryResolveActive(ut, out _, out long cycle))
                return false;
            return TryGetLadderLaunch(cycle, out launch);
        }

        /// <summary>The first ladder launch strictly after <paramref name="ut"/> (what the route
        /// writes as its next announced launch). False past the CPU valve.</summary>
        internal bool TryGetLadderLaunchAfter(double ut, out LadderLaunch launch)
        {
            launch = default;
            if (ladder == null || ladderLaunches.Count == 0 || double.IsNaN(ut))
                return false;
            if (ut < ladderLaunches[0].LaunchUT)
            {
                launch = ladderLaunches[0];
                return true;
            }
            LadderCover(ut);
            int idx = LadderFirstAfter(ut);
            if (idx < 0)
                return false;
            launch = ladderLaunches[idx];
            return true;
        }

        private int LadderFirstAfter(double ut)
        {
            int lo = 0, hi = ladderLaunches.Count - 1, idx = -1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (ladderLaunches[mid].LaunchUT > ut) { idx = mid; hi = mid - 1; }
                else lo = mid + 1;
            }
            return idx;
        }

        private bool LadderTryResolveActive(double currentUT, out double launchUT, out long cycleIndex)
        {
            launchUT = double.NaN;
            cycleIndex = 0;
            if (ladderLaunches.Count == 0 || double.IsNaN(currentUT) || currentUT < ladderLaunches[0].LaunchUT)
                return false;
            LadderCover(currentUT);
            int lo = 0, hi = ladderLaunches.Count - 1, idx = 0;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (ladderLaunches[mid].LaunchUT <= currentUT) { idx = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            launchUT = ladderLaunches[idx].LaunchUT;
            cycleIndex = ladderLaunches[idx].Cycle;
            return true;
        }

        private bool LadderTryGetLaunchUT(long cycleIndex, out double launchUT)
        {
            launchUT = double.NaN;
            if (!TryGetLadderLaunch(cycleIndex, out LadderLaunch l))
                return false;
            launchUT = l.LaunchUT;
            return true;
        }

        private double LadderNextLaunchAfter(double currentUT)
        {
            if (ladderLaunches.Count == 0)
                return double.NaN;
            if (double.IsNaN(currentUT) || currentUT < ladderLaunches[0].LaunchUT)
                return ladderLaunches[0].LaunchUT;
            LadderCover(currentUT);
            int idx = LadderFirstAfter(currentUT);
            return idx >= 0 ? ladderLaunches[idx].LaunchUT : double.NaN;
        }

        // The destination's signed leftover at a launch: what the approach skew absorbs (0 on
        // rung 4, inside the tolerance on rungs 1 and 2).
        private bool LadderTryGetLeftover(long cycleIndex, out double leftoverSeconds)
        {
            leftoverSeconds = double.NaN;
            if (!TryGetLadderLaunch(cycleIndex, out LadderLaunch l))
                return false;
            leftoverSeconds = l.DestinationErrorSeconds;
            return true;
        }
    }
}
