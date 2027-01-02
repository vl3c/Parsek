using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The station ladder mode of MissionRelaunchSchedule (docs/dev/plans/plan-route-destination-lock.md
    // 4.6, step 2b). One schedule owns the mixed chain: rung-1 launches on the start station's
    // grid (rungs 2 and 3 too), rung-4 launches on the destination's, resolved in order from the chain's base. The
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
        // The search of a ladder that can wait after its first dock; null while it cannot (then
        // LadderScan alone picks the launch, and the two agree on every such ladder).
        private readonly WaitPlanInput ladderPlan;
        // A run that flies on to a next station takes no launch that misses it. The chain then
        // ends (parks) and is searched again from the end of the stretch that held none, once the
        // clock gets there. Not a number while a launch was found.
        private double ladderSearchFromUT = double.NaN;
        // The first launch's due time, for the search that finds it late.
        private double ladderFirstDueUT = double.NaN;
        // The loop-clock timing of every launch that changes a wait, by absolute cycle.
        private readonly Dictionary<long, LaunchTimingEntry> ladderTimings =
            new Dictionary<long, LaunchTimingEntry>();

        /// <summary>True when this is a supply route's station ladder schedule.</summary>
        internal bool IsStationLadder => ladder != null;

        /// <summary>The grid a run that is flown turned leaves on; null for every other.</summary>
        internal ITurnedLaunchGrid LadderGrid => ladder?.Overhead;

        /// <summary>The absolute cycle of the chain's first launch (the base launch, or the
        /// first launch after a virtual base). 0 for every other schedule.</summary>
        internal long LadderFirstCycle => ladder != null ? ladderFirstCycle : 0;

        /// <summary>True while no launch after the chain's last one meets the next station.</summary>
        internal bool LadderIsParked => !double.IsNaN(ladderSearchFromUT);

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
        /// <c>u + bias</c>. A ship that flies back to it (<paramref name="dockUT"/> is the return dock or
        /// later) reads it at that dock: the undock changed the station's orbit, so its phase then is
        /// another one. Its bias is not a number when the ship is drawn beside it as it stands
        /// (<see cref="LowOrbitMeeting.StartStationAsItStands"/>). False on every other schedule. Pure.
        /// </summary>
        internal bool TryGetLadderStartStation(
            out uint pid, out double biasSeconds, out double periodSeconds, double dockUT = double.NaN)
        {
            pid = 0u;
            biasSeconds = double.NaN;
            periodSeconds = double.NaN;
            if (LadderMeeting?.StartStation is PhaseConstraint start)
            {
                pid = start.AnchorVesselPid;
                bool asItStands = LadderMeeting.StartStationAsItStands || dockUT >= LadderMeeting.StartStationAsItStandsFromUT - 1.0;
                biasSeconds = asItStands ? double.NaN : start.LivePhaseBiasSeconds;
                periodSeconds = start.PeriodSeconds;
                return true;
            }
            if (ladder == null || ladder.OriginPid == 0u || !IsPositiveFinite(ladder.OriginPeriodSeconds)
                || double.IsNaN(ladder.OriginBiasSeconds) || double.IsInfinity(ladder.OriginBiasSeconds))
                return false;
            pid = ladder.OriginPid;
            bool back = dockUT >= ladder.ReturnUT - 1.0;
            biasSeconds = back ? ladder.ReturnBiasSeconds : ladder.OriginBiasSeconds;
            periodSeconds = back ? ladder.ReturnPeriodSeconds : ladder.OriginPeriodSeconds;
            return true;
        }

        internal MissionRelaunchSchedule(
            StationLadderInput ladderInput, double floorUT, double minSpacingSeconds,
            StationLadderBase ladderBase, IReadOnlyList<StationCommittedLaunch> committed,
            double buildUT = double.NaN, StayCuts stayCuts = null)
        {
            ladder = ladderInput;
            this.stayCuts = stayCuts;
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

            if (ladder.SearchesLater)
                ladderPlan = StationLadder.ToWaitPlan(ladder);
            if (ladder.Overhead is LowOrbitLaunch lowOrbit)
                lowOrbit.LaunchBehind = LadderLaunchBehind;
            ladderBuiltBase = ladderBase;
            if (!LadderInstallFirst(ladderBase))
            {
                MinIntervalSeconds = MaxIntervalSeconds = AverageIntervalSeconds = anchorPeriod;
                return;
            }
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
            GapsMeasured = !double.IsPositiveInfinity(minInterval);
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
            if (IsLoopChain)
                return LoopExtendOnce();
            if (ladderBase.Set && !ladderBase.IsVirtual
                && !double.IsNaN(ladderBase.LaunchUT) && !double.IsInfinity(ladderBase.LaunchUT)
                && ladderBase.Cycle >= 0)
            {
                ladderFirstCycle = ladderBase.Cycle;
                LadderLaunch b = LadderDescribe(ladderBase.Cycle, ladderBase.LaunchUT, double.NaN,
                    ladderBase.Rung, ladderBase.Laps, ladderBase.Later, ladderBase.Circling, LadderLaunchSource.Base);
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
            ladderFirstDueUT = due;
            return LadderResolve(cycle, due, double.NaN);
        }

        // Appends the launch after the chain's tail. False on the CPU valve.
        private bool LadderExtendOnce()
        {
            if (IsLoopChain)
                return LoopExtendOnce();
            if (ladderLaunches.Count == 0 || LadderIsParked)
                return false;
            // Only a route re-bases its chain; a player's loop counts from its anchor for good.
            int cap = ladder.DestinationPid != 0u && !ladder.IsLoop ? StationLadder.MaxLaunchesFromBase : MissionPeriodicity.MaxScheduleSteps;
            if (ladderLaunches.Count >= cap)
            {
                if (!ladderCapWarned)
                {
                    ladderCapWarned = true;
                    ParsekLog.Warn("MissionPeriodicity",
                        $"station ladder: mission={ladder.Tag} reached " +
                        $"{cap.ToString(CultureInfo.InvariantCulture)} launches " +
                        "from its base in one build; parking at the last launch until the route re-bases");
                }
                return false;
            }
            LadderLaunch prev = ladderLaunches[ladderLaunches.Count - 1];
            double due = Math.Max(prev.LaunchUT + LadderSpacingAfter(prev), floorUT);
            return LadderResolve(prev.Cycle + 1, due, prev.LaunchUT);
        }

        // The spacing after a launch: the relaunch spacing (already at least the span), scaled to
        // the run with its later waits (an interval of three runs stays three runs when the docked
        // wait is shorter), and at least the whole run, so the next one never starts over it.
        private double LadderSpacingAfter(in LadderLaunch prev)
        {
            if (prev.Meeting != null)
                return LadderMeeting.SpacingAfter(prev.Meeting, minSpacing, stayCuts?.PlayedSeconds ?? ladder.SpanSeconds);
            double later = LadderLaterSeconds(prev.LaterSteps, prev.CirclingBack, ladder.Later.Length, prev.LaterLaps);
            later += SumOf(prev.TurnedWaits);
            double undocks = LadderUndockSeconds(prev.UndockWaits, double.PositiveInfinity) + LadderWithItsLanding(prev).LandingWaitSeconds;
            if (prev.Laps <= 0 && prev.Circling == null && later == 0.0 && undocks == 0.0)
                return minSpacing;
            double run = ladder.SpanSeconds;
            double spacing = later < 0.0 ? minSpacing * ((run + later) / run) : minSpacing;
            return Math.Max(spacing, run + Math.Max(0.0, LadderFirstLegSeconds(prev.Laps, prev.Circling)) + later + undocks);
        }

        /// <summary>The least time from the launch at <paramref name="launchUT"/> to the next one: that of every launch
        /// (<see cref="MinSpacingSeconds"/>), or less where it leaves docked time out.</summary>
        internal double SpacingAfterLaunchAt(double launchUT)
            => LadderMeeting != null && TryGetLadderLaunchAtOrBefore(launchUT + ClockRoundingSeconds, out LadderLaunch launch)
                && launch.Meeting?.LeavesDockedTimeOut == true ? LadderSpacingAfter(launch) : minSpacing;

        // The seconds the first `count` later places add with these changed laps (null = as
        // recorded), and the circling of the leg after them for whatever lies past a later place.
        private double LadderLaterSeconds(long[] laterSteps, LadderCircling back, int count, double[] laps = null)
        {
            double sum = back != null && count > 0 ? back.Seconds : 0.0;
            for (int i = 0; laterSteps != null && i < count; i++)
                sum += laterSteps[i] * (laps?[i] ?? ladder.Later[i].LapSeconds);
            return sum;
        }

        private double LadderLapOf(in LadderLaunch launch, int place) => launch.LaterLaps?[place] ?? ladder.Later[place].LapSeconds;

        // The seconds `laps` extra laps of the coast add to everything after it.
        private double LadderLapSeconds(long laps)
        {
            return laps == 0 || ladder.Coast == null ? 0.0 : laps * ladder.Coast.PeriodSeconds;
        }

        // The seconds a launch's first leg runs longer than recorded: its changed coast laps or its
        // circling, never both.
        private double LadderFirstLegSeconds(long laps, LadderCircling circling)
            => circling != null ? circling.Seconds : LadderLapSeconds(laps);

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
            if (ladder.Parks)
                return LadderResolveOrPark(cycle, due, due, afterUT);
            double earliest = LadderEarliest(due);
            if (ladder.Circling == null || !LadderTryCircling(cycle, due, earliest, afterUT, out LadderLaunch derived))
            {
                derived = ladderPlan != null
                    ? LadderSearch(cycle, due, earliest, afterUT)
                    : LadderScan(cycle, due, earliest, afterUT);
                LadderCircleBackSooner(ref derived);
            }
            derived = LadderTurnedAfterDock(LadderWithFurtherLegs(derived));
            AppendLadderLaunch(derived);
            LogLadderLaunch(derived);
            return true;
        }

        // The launch of a run that flies on to a next station (one from the ground has its own rule,
        // LadderResolveOverhead): the wait search from `searchFrom`
        // on, and no launch at all where it finds none (the run would dock where no station is).
        // Cargo for the destination waits then too: the run is one flight.
        private bool LadderResolveOrPark(long cycle, double due, double searchFrom, double afterUT)
        {
            ladderSearchFromUT = double.NaN;
            if (LadderMeeting != null)
                return LadderResolveMeeting(cycle, due, searchFrom, afterUT);
            if (ladder.Overhead != null)
                return LadderResolveOverhead(cycle, due, searchFrom, afterUT);
            double earliest = LadderEarliest(searchFrom);
            WaitChoice choice = default;
            if ((ladder.Circling == null || !LadderTryCircling(cycle, due, earliest, afterUT, out LadderLaunch launch))
                && !LadderTrySearch(cycle, due, earliest, earliest, afterUT, out launch, out choice))
            {
                ladderSearchFromUT = earliest + ladder.CapSeconds;
                if (!MissionPeriodicity.SuppressLogging)
                {
                    var ic = CultureInfo.InvariantCulture;
                    ParsekLog.InfoRateLimited("MissionPeriodicity", "wait-plan." + ladder.Tag,
                        $"wait plan: mission={ladder.Tag} cycle={cycle.ToString(ic)} due={due.ToString("F2", ic)} no launch: " +
                        $"{choice.Why} after {choice.Tries.ToString(ic)} tries, the next station is not met; " +
                        $"searched again from {ladderSearchFromUT.ToString("F2", ic)}", 60.0);
                }
                return false;
            }
            LadderCircleBackSooner(ref launch);
            launch = LadderTurnedAfterDock(LadderWithFurtherLegs(launch));
            AppendLadderLaunch(launch);
            LogLadderLaunch(launch);
            return true;
        }

        // The launch of a run that is flown turned (ITurnedLaunchGrid): the first one at or after the
        // due time at which what it meets, a station or the planet's moon, is close enough to its place.
        // A run that flies on to a next station also needs a wait after its first dock that meets that
        // one on this pass; a flight to a moon has no later place to wait at. With no such launch in a
        // stretch the chain parks: the run leaves its launch site for no other reason.
        private bool LadderResolveOverhead(long cycle, double due, double searchFrom, double afterUT)
        {
            double earliest = LadderEarliest(searchFrom);
            long first = LadderFirstStep(earliest, afterUT, ladder.OriginGridUT0, ladder.OriginPeriodSeconds);
            long k = first;
            long last = first + ((ladder.Overhead as MoonTurn)?.StepsPerSearch ?? OverheadStepsPerSearch);
            for (int misses = 0; k < last && misses < OverheadMissesPerSearch; k++)
            {
                if (!LadderStrictWithin(StationLadderGrid.Origin, k, 0.0, null, firstLeg: true))
                    continue;
                long[] later = null;
                LadderCircling back = null;
                if (ladder.SearchesLater && !(LadderCanMeetLater(k)
                    && LadderSearchLeg(StationLadderGrid.Origin, k, 0.0, out later, out back)))
                {
                    misses++;
                    continue;
                }
                LadderLaunch launch = LadderOnGrid(
                    cycle, StationLadderGrid.Origin, k, 0, later, due, 1, LadderLaunchSource.Scan, null, back);
                launch = LadderWithFurtherLegs(launch);
                AppendLadderLaunch(launch);
                LogLadderLaunch(launch);
                return true;
            }
            ladderSearchFromUT = ladder.OriginGridUT0 + k * ladder.OriginPeriodSeconds;
            if (!MissionPeriodicity.SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.InfoRateLimited("MissionPeriodicity", "station-overhead." + ladder.Tag,
                    $"station overhead: mission={ladder.Tag} cycle={cycle.ToString(ic)} due={due.ToString("F2", ic)} no launch: " +
                    (!ladder.MeetsNext ? "what it flies to is too far off"
                        : Array.Exists(ladder.Strict, s => s.Passes == null) ? "the next station is not met"
                        : ladder.FurtherLegs.Length > 0 ? "no pass meets every station" : "no pass meets both stations") +
                    $" [{ladder.Overhead}]; searched again from {ladderSearchFromUT.ToString("F2", ic)}", 60.0);
            }
            return false;
        }

        private const long OverheadStepsPerSearch = 4096;
        // Passes whose later waits were searched in vain.
        private const int OverheadMissesPerSearch = 32;

        // Whether the stations after a later wait pass near enough on the run launched at step k, those of the
        // further legs too when they ever do. Waiting does not change how far off they pass.
        private bool LadderCanMeetLater(long k)
        {
            double offset = k * ladder.OriginPeriodSeconds - ladder.OriginBiasSeconds;
            return !Array.Exists(ladder.Strict, s => s.LaterPlaces > 0 && double.IsNaN(s.BiasAt(offset)))
                && !Array.Exists(ladder.FurtherLegs, leg => leg.EndPlace > leg.FirstPlace && leg.Station.Passes != null
                    && double.IsNaN(leg.Station.BiasAt(offset)));
        }

        /// <summary>How each body draws a schedule whose every launch flies the whole recorded flight
        /// turned (<see cref="ITurnedLaunchGrid"/>), so its orbits are drawn turned too; null when the
        /// launches do not turn.</summary>
        internal LoopPathTurn PathTurn => ladder?.Overhead?.PathTurn ?? LadderAfterDock?.PathTurn ?? ladder?.LandsFromSpace;

        /// <summary>True when every launch's ships are aimed again at the planet's moon on the way.</summary>
        internal bool AimsItsCoasts => LadderMoon?.Bends != null;

        /// <summary>What aims the ships of launch <paramref name="cycle"/> again, and by how much. False when it is flown as recorded.</summary>
        internal bool TryGetAimedLaunch(long cycle, out MoonTurn moon, out MoonLaunch aim)
        {
            moon = AimsItsCoasts ? LadderMoon : null;
            aim = default;
            if (moon == null || !TryGetLadderLaunch(cycle, out LadderLaunch launch))
                return false;
            aim = launch.Meeting?.OfTheMoon ?? new MoonLaunch(launch.LaunchUT - ladder.UT0);
            return true;
        }

        /// <summary>Whether both schedules aim the ships of the launch in the air at <paramref name="ut"/> alike at the planet's moon, or
        /// not at all: how long the way there and back takes goes with the station it is flown to, so with another reading of that one it is
        /// another path. So it is when they are aimed from another place on (<see cref="AimsFromTheSamePlace"/>). Pure.</summary>
        internal static bool AimsAlike(MissionRelaunchSchedule a, MissionRelaunchSchedule b, double ut, double seconds, double radians)
        {
            bool aims = TryGetAimAt(a, ut, out MoonTurn by, out MoonLaunch was), aimsNow = TryGetAimAt(b, ut, out MoonTurn byNow, out MoonLaunch now);
            return aims == aimsNow && (!aims || (MoonBends.KeepTheSameBurns(by.Bends, byNow.Bends) && Alike(was.Out, now.Out) && Alike(was.Home, now.Home)
                && Math.Abs(was.OffsetSeconds - now.OffsetSeconds) <= seconds && Math.Abs(was.LaterSeconds - now.LaterSeconds) <= seconds));

            bool Alike(in MoonLaunch.Way x, in MoonLaunch.Way y)
                => Math.Abs(x.ExtraSeconds - y.ExtraSeconds) <= seconds
                    && Math.Abs(Math.IEEERemainder(x.PlanetSideTurn - y.PlanetSideTurn, 2.0 * Math.PI)) <= radians;
        }

        /// <summary>Whether the ships of the launch in the air at <paramref name="ut"/> keep the same burns soon after the moon by both
        /// schedules, as far as both aim them and some coast of <paramref name="a"/> is still ahead at <paramref name="recordedUT"/>.
        /// Pure.</summary>
        internal static bool AimsFromTheSamePlace(MissionRelaunchSchedule a, MissionRelaunchSchedule b, double ut, double recordedUT)
            => !TryGetAimAt(a, ut, out MoonTurn by, out _) || !TryGetAimAt(b, ut, out MoonTurn byNow, out _)
                || recordedUT >= by.Bends.LastEndUT || MoonBends.KeepTheSameBurns(by.Bends, byNow.Bends);

        private static bool TryGetAimAt(MissionRelaunchSchedule schedule, double ut, out MoonTurn moon, out MoonLaunch aim)
        {
            moon = null;
            aim = default;
            return schedule?.AimsItsCoasts == true && schedule.TryResolveActiveLaunch(ut, out _, out long cycle)
                && schedule.TryGetAimedLaunch(cycle, out moon, out aim);
        }

        // Searches on for a parked chain once the clock is where its last search ended: one
        // stretch per call, so no frame pays for more than one search.
        private void LadderSearchOn(double ut)
        {
            if (IsLoopChain || !(ut >= ladderSearchFromUT))
                return;
            if (ladderLaunches.Count == 0)
            {
                if (LadderResolveOrPark(ladderFirstCycle, ladderFirstDueUT, ladderSearchFromUT, double.NaN))
                    FirstLaunchUT = ladderLaunches[0].LaunchUT;
                return;
            }
            LadderLaunch prev = ladderLaunches[ladderLaunches.Count - 1];
            if (prev.LaunchUT <= ut)
                LadderResolveOrPark(prev.Cycle + 1, Math.Max(prev.LaunchUT + LadderSpacingAfter(prev), floorUT),
                    ladderSearchFromUT, prev.LaunchUT);
        }

        // 4.6 item 4: a cycle re-derived after the base launches at or after the build's clock, or
        // the route owes a delivery, and shows a ship in mid-flight, for a run nobody saw leave.
        // That holds once an announced launch was let go (it and every later one were still to
        // come) and for a chain that knows its base but no announced launch. It does not hold
        // while the announced launches have all flown: the clock then jumped past the whole list
        // in one tick, and the runs that follow it are owed at their own times. A chain that can
        // park has no such list to tell from: past the announced launches it may have stood still
        // for long, and no run is owed for that time. A loop owes nothing: past its announced launches
        // it goes on from the last one, as every later build from its anchor does.
        private double LadderEarliest(double due)
        {
            bool stillToCome = commitmentReleased || (committedLaunches == null && ladderBuiltBase.Set)
                || (ladder.Parks && !ladder.IsLoop && ladderPinIndex >= (committedLaunches?.Count ?? 0));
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
            long k1 = PhaseGrid.Floor(waitFrom + ladder.CapSeconds, ut0S, tS);
            LadderCandidate? gone = null;
            for (long k = LadderFirstStep(waitFrom, afterUT, ut0S, tS); k < k0 && !gone.HasValue; k++)
                LadderFindLaps(k, ut0S + k * tS, ref gone);
            if (gone.HasValue)
                k1 = PhaseGrid.Floor(earliest + ladder.CapSeconds, ut0S, tS);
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
                return LadderOnGrid(cycle, StationLadderGrid.Origin, bestK, best.Value.Laps, null, due,
                    (byte)(best.Value.Laps == 0 ? 1 : 2), LadderLaunchSource.Scan);
            long kD = LadderFirstStep(earliest, afterUT, ladder.DestinationGridUT0, ladder.DestinationPeriodSeconds);
            return LadderOnGrid(cycle, StationLadderGrid.Destination, kD, 0, null, due, 4, LadderLaunchSource.Scan);
        }

        // The launch of a run that can wait after its first dock too: the one search for all its
        // waits (WaitPlanSolver), with the scan's own rungs, cap and order. A search that finds
        // nothing (its budget is spent) flies on the destination's grid as recorded.
        private LadderLaunch LadderSearch(long cycle, double due, double earliest, double afterUT)
        {
            if (!LadderTrySearch(cycle, due, due, earliest, afterUT, out LadderLaunch found, out WaitChoice choice))
            {
                if (!MissionPeriodicity.SuppressLogging)
                    ParsekLog.InfoRateLimited("MissionPeriodicity", "wait-plan." + ladder.Tag,
                        $"wait plan: mission={ladder.Tag} due={due.ToString("F2", CultureInfo.InvariantCulture)} no launch: " +
                        $"{choice.Why} after {choice.Tries.ToString(CultureInfo.InvariantCulture)} tries; timed to the " +
                        "destination, the waits after it as recorded", 60.0);
                long kD = LadderFirstStep(earliest, afterUT, ladder.DestinationGridUT0, ladder.DestinationPeriodSeconds);
                return LadderOnGrid(cycle, StationLadderGrid.Destination, kD, 0, null, due, 4, LadderLaunchSource.Scan);
            }
            return found;
        }

        private bool LadderTrySearch(
            long cycle, double due, double searchFrom, double earliest, double afterUT,
            out LadderLaunch launch, out WaitChoice choice)
        {
            launch = default;
            if (!WaitPlanSolver.TrySolve(ladderPlan, searchFrom, earliest, afterUT, out choice, out _))
                return false;
            ladderProbes += choice.Tries;
            int first = ladder.Coast != null ? 2 : 1;
            long laps = ladder.Coast != null ? choice.Steps[1] : 0;
            var later = new long[ladder.Later.Length];
            // A way back that no wait brings to the start station (on the destination's grid
            // only) is not waited for: the docked laps are all left out.
            for (int i = 0; i < ladder.LegPlaces; i++)
                later[i] = choice.Within || ladder.Later[i].Kind != WaitKind.DockedLaps
                    ? choice.Steps[first + i] : ladder.Later[i].MinSteps;
            launch = choice.OnDestinationGrid
                ? LadderOnGrid(cycle, StationLadderGrid.Destination, choice.Steps[0], laps, later, due, 4, LadderLaunchSource.Scan)
                : LadderOnGrid(cycle, StationLadderGrid.Origin, choice.Steps[0], laps, later, due,
                    (byte)(laps == 0 ? 1 : 2), LadderLaunchSource.Scan);
            return true;
        }

        // The waits after the first dock alone, for a launch and a first leg that stay as they
        // are: the player was shown that departure and that arrival. False when none fits.
        private bool LadderSearchLater(StationLadderGrid grid, long k, double firstLegSeconds, out long[] later)
        {
            later = null;
            bool onD = grid == StationLadderGrid.Destination;
            double step = onD ? ladder.DestinationPeriodSeconds : ladder.OriginPeriodSeconds;
            double launchUT = (onD ? ladder.DestinationGridUT0 : ladder.OriginGridUT0) + k * step;
            WaitPlanInput input = StationLadder.ToLaterWaitPlan(ladder, onD, firstLegSeconds, launchUT - ladder.UT0);
            if (!WaitPlanSolver.TrySolve(input, launchUT, double.NaN, double.NaN, out WaitChoice choice, out _)
                || choice.Steps[0] != k)
                return false;
            ladderProbes += choice.Tries;
            later = new long[ladder.Later.Length];
            Array.Copy(choice.Steps, 1, later, 0, ladder.LegPlaces);
            return true;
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
            if (!LadderStrictWithin(StationLadderGrid.Origin, k, LadderLapSeconds(laps), null))
                return false;
            best = candidate;
            return true;
        }

        // The smallest grid step at or after `due` and strictly after `afterUT` (ignored when NaN).
        private static long LadderFirstStep(double due, double afterUT, double origin, double period)
        {
            long k = PhaseGrid.Ceil(due, origin, period);
            if (!double.IsNaN(afterUT) && !double.IsInfinity(afterUT))
            {
                long kAfter = PhaseGrid.Floor(afterUT, origin, period) + 1;
                if (kAfter > k)
                    k = kAfter;
            }
            return k;
        }

        // True when every strict station is inside its tolerance at step k of a grid with a first leg
        // `firstLegSeconds` longer than recorded and the later waits; with `firstLeg` only those no
        // later wait moves are asked, with `laterOnly` only the others. A launch `announced` before
        // keeps its time inside the whole tolerance.
        private bool LadderStrictWithin(
            StationLadderGrid grid, long k, double firstLegSeconds, long[] later, bool firstLeg = false,
            bool laterOnly = false, LadderCircling back = null, bool announced = false)
        {
            StationLadderStrict[] strict = ladder.Strict;
            for (int j = 0; j < strict.Length; j++)
            {
                if ((firstLeg && strict[j].LaterPlaces > 0) || (laterOnly && strict[j].LaterPlaces == 0))
                    continue;
                ladderProbes++;
                double err = LadderStrictError(grid, k, firstLegSeconds, later, strict[j], back);
                if (!(err <= strict[j].ToleranceSeconds)
                    || !(-err <= (announced ? strict[j].ToleranceSeconds : strict[j].LateLimitSeconds)))
                    return false;
            }
            return true;
        }

        // A strict station's signed error at step k of a grid with a first leg longer than recorded:
        // the schedule's convention, scored relative to the grid's own bias. Every strict dock is
        // after that leg, so it moves all of them alike; a later wait moves only those after it.
        private double LadderStrictError(
            StationLadderGrid grid, long k, double firstLegSeconds, long[] later, in StationLadderStrict s,
            LadderCircling back = null)
        {
            double period = grid == StationLadderGrid.Destination
                ? ladder.DestinationPeriodSeconds : ladder.OriginPeriodSeconds;
            double added = firstLegSeconds + LadderLaterSeconds(later, back, s.LaterPlaces)
                + LadderUndockSeconds(LadderOffset(grid, k), firstLegSeconds, later, back, s.DockUT);
            if (ladder.Overhead != null)
                return LadderGroundError(s, s.Passes?.LeftoverOrNaN(k * period - ladder.OriginBiasSeconds) ?? double.NaN, added);
            double gridBias = grid == StationLadderGrid.Destination
                ? ladder.DestinationBiasSeconds : ladder.OriginBiasSeconds;
            return MissionPeriodicity.SignedPhaseWrap(
                k * period + added + (s.BiasSeconds - gridBias), s.PeriodSeconds);
        }

        // The same on a run from the ground, from the `leftover` of its launch with nothing changed.
        // Waiting docked or coasting does not turn the flight, so each second of it is a second later.
        private static double LadderGroundError(in StationLadderStrict s, double leftover, double added)
            => added == 0.0 ? leftover : MissionPeriodicity.SignedPhaseWrap(leftover + added, s.PeriodSeconds);

        private LadderLaunch LadderOnGrid(
            long cycle, StationLadderGrid grid, long k, long laps, long[] later, double due, byte rung,
            LadderLaunchSource source, LadderCircling circling = null, LadderCircling back = null)
        {
            bool onD = grid == StationLadderGrid.Destination;
            double firstLeg = LadderFirstLegSeconds(laps, circling);
            double origin = onD ? ladder.DestinationGridUT0 : ladder.OriginGridUT0;
            double period = onD ? ladder.DestinationPeriodSeconds : ladder.OriginPeriodSeconds;
            LadderWait[] waits = StationLadder.ToWaits(ladder.Later, later, back);
            var launch = new LadderLaunch
            {
                Cycle = cycle,
                LaunchUT = origin + k * period,
                DueUT = due,
                Rung = rung,
                Laps = laps,
                CoastLapSeconds = LadderCoastLapOf(laps),
                Circling = circling,
                LaterSteps = later != null && Array.Exists(later, n => n != 0) ? later : null,
                CirclingBack = back,
                Later = waits,
                UndockWaits = LadderUndockWaits(LadderOffset(grid, k), firstLeg, later, back),
                Grid = grid,
                GridK = k,
                GridOriginUT = origin,
                DestinationErrorSeconds = onD ? 0.0 : LadderStrictError(grid, k, firstLeg, later, ladder.Strict[0]),
                ReturnErrorSeconds = double.NaN,
                NextErrorSeconds = double.NaN,
                Source = source,
            };
            for (int j = 1; j < ladder.Strict.Length; j++)
            {
                if (ladder.Strict[j].Role == StationRole.Return)
                {
                    launch.ReturnErrorSeconds = LadderStrictError(grid, k, firstLeg, later, ladder.Strict[j], back);
                    break;
                }
                if (ladder.Strict[j].Role == StationRole.Next)
                    launch.NextErrorSeconds = LadderStrictError(grid, k, firstLeg, later, ladder.Strict[j], back);
            }
            return launch;
        }

        // A launch at a UT off this build's grids (the base, recorded under an older reading):
        // its errors are read at its own UT. Laps the coast cannot fly (none recorded, or outside
        // its limits) are dropped with a Warn: the run is then drawn as recorded. A later wait whose
        // place is gone and a circling orbit the recording no longer gives likewise.
        private LadderLaunch LadderDescribe(
            long cycle, double launchUT, double due, byte rung, long laps, IReadOnlyList<LadderWait> savedLater,
            LadderCircling savedCircling, LadderLaunchSource source, double[] savedUndockWaits = null)
        {
            if (LadderMeeting != null)
                return LadderDescribeMeeting(cycle, launchUT, due, savedLater, savedCircling, source);
            LadderCircling circling = LadderRestoreCircling(ladder.Circling, savedCircling, out string noCircling);
            if (noCircling != null)
            {
                rung = 1;
                ParsekLog.WarnRateLimited("MissionPeriodicity", "station-ladder-circling-gone." + ladder.Tag,
                    $"station ladder: mission={ladder.Tag} cycle={cycle.ToString(CultureInfo.InvariantCulture)} cannot fly " +
                    $"its circling orbit [{savedCircling}] ({noCircling}); flown as recorded", 60.0);
            }
            long[] later = StationLadder.ReadWaits(ladder.Later, savedLater, out string problem, out double[] savedLaps);
            if (problem != null)
                ParsekLog.WarnRateLimited("MissionPeriodicity", "station-ladder-waits." + ladder.Tag,
                    $"station ladder: mission={ladder.Tag} cycle={cycle.ToString(CultureInfo.InvariantCulture)} has a " +
                    $"wait it cannot fly ({problem}); that place is flown as recorded", 60.0);
            LadderCircling back = LadderRestoreCircling(
                ladder.CirclingBack, StationLadder.ReadCirclingBack(savedLater), out string noBack);
            if (noBack != null)
                ParsekLog.WarnRateLimited("MissionPeriodicity", "station-ladder-circling-back-gone." + ladder.Tag,
                    $"station ladder: mission={ladder.Tag} cycle={cycle.ToString(CultureInfo.InvariantCulture)} cannot fly " +
                    $"the circling orbit of its way on ({noBack}); that leg is flown as recorded", 60.0);
            if (!LadderLapsAllowed(laps))
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.WarnRateLimited("MissionPeriodicity", "station-ladder-laps." + ladder.Tag,
                    $"station ladder: mission={ladder.Tag} base cycle={cycle.ToString(ic)} has " +
                    $"extraLaps={laps.ToString(ic)} its coast cannot fly " +
                    $"(coast={(ladder.Coast != null ? ladder.Coast.ToString() : "none")}); flown as recorded", 60.0);
                laps = 0;
            }
            double firstLeg = LadderFirstLegSeconds(laps, circling);
            bool onD = rung == 4;
            double origin = onD ? ladder.DestinationGridUT0 : ladder.OriginGridUT0;
            double period = onD ? ladder.DestinationPeriodSeconds : ladder.OriginPeriodSeconds;
            LadderWait[] waits = StationLadder.ToWaits(ladder.Later, later, back, savedLaps);
            PathChange[] turned = StationLadder.ReadTurned(savedLater);
            // A run under way undocks when it was launched to, whatever its stations read now.
            double[] undockWaits = savedUndockWaits?.Length == ladder.Undocks.Length ? savedUndockWaits
                : LadderUndockWaits(launchUT - ladder.UT0, firstLeg, later, back);
            var launch = new LadderLaunch
            {
                Cycle = cycle,
                LaunchUT = launchUT,
                DueUT = due,
                Rung = rung,
                Laps = laps,
                CoastLapSeconds = LadderCoastLapOf(laps),
                Circling = circling,
                LaterSteps = later != null && Array.Exists(later, n => n != 0) ? later : null,
                LaterLaps = savedLaps,
                CirclingBack = back,
                Later = waits,
                UndockWaits = undockWaits,
                Grid = onD ? StationLadderGrid.Destination : StationLadderGrid.Origin,
                GridK = (long)Math.Round((launchUT - origin) / period),
                GridOriginUT = origin,
                DestinationErrorSeconds = ErrorAtUT(launchUT, firstLeg, later, ladder.Strict[0], undockWaits: undockWaits, laps: savedLaps),
                ReturnErrorSeconds = double.NaN,
                NextErrorSeconds = double.NaN,
                Source = source,
            };
            for (int j = 1; j < ladder.Strict.Length; j++)
            {
                if (ladder.Strict[j].Role == StationRole.Return)
                {
                    launch.ReturnErrorSeconds = ErrorAtUT(launchUT, firstLeg, later, ladder.Strict[j], back, undockWaits, savedLaps);
                    break;
                }
                if (ladder.Strict[j].Role == StationRole.Next)
                    launch.NextErrorSeconds = ErrorAtUT(launchUT, firstLeg, later, ladder.Strict[j], back, undockWaits, savedLaps);
            }
            return turned != null ? LadderWithTurnedWaits(launch, turned) : launch;
        }

        private double ErrorAtUT(
            double launchUT, double firstLegSeconds, long[] later, in StationLadderStrict s, LadderCircling back = null,
            double[] undockWaits = null, double[] laps = null)
        {
            double added = firstLegSeconds + LadderLaterSeconds(later, back, s.LaterPlaces, laps)
                + LadderUndockSeconds(undockWaits, s.DockUT);
            if (ladder.Overhead != null)
            {
                double leftover = double.NaN;
                s.Passes?.TryReadPass(launchUT - ladder.UT0, out leftover, out _);
                return LadderGroundError(s, leftover, added);
            }
            return MissionPeriodicity.SignedPhaseWrap(
                launchUT - ladder.UT0 + added + s.BiasSeconds, s.PeriodSeconds);
        }

        // 4.6 item 3: the previous build's launch of this cycle is kept at the nearest point of
        // its rung's grid under this build's reading when (a) it moved by at most that grid's
        // bias change plus 1 ms, (b) it is at or after this build's due time and strictly after
        // the previous launch and (c) its rung still admits it (rungs 1 and 2: every strict station
        // inside its tolerance with the announced laps; rung 3: the same, its lap then timed again to
        // the destination; rung 4: always). When only a dock after a
        // later wait fails, the later waits alone are searched again (LadderSearchLeg). The first launch not kept releases it and every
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
        // base was derived from cursors that counted another clock since. A loop's kept launches are its own
        // by name (StationLaunchCommitment.LoopChain), and its floor can move with the station.
        private bool LadderTryKeepLaunched(
            in StationCommittedLaunch pin, long cycle, double due, double afterUT, out LadderLaunch kept)
        {
            kept = default;
            if (!(pin.LaunchUT <= ladderBuildUT) || pin.Cycle != cycle || ladderBuiltBase.Derived
                || !StationLadder.IsLaunchRung(pin.Rung))
                return false;
            double from = ladder.IsLoop ? double.NegativeInfinity : ladderBuiltBase.IsVirtual && ladderBuiltBase.LaunchUT > floorUT
                ? ladderBuiltBase.LaunchUT : floorUT;
            if (pin.LaunchUT < from - 1e-6 || pin.LaunchUT <= afterUT)
                return false;
            kept = LadderDescribe(cycle, pin.LaunchUT, due, pin.Rung, pin.ShiftRevs, pin.Later, pin.Circling, LadderLaunchSource.Commitment,
                pin.UndockWaits ?? new double[ladder.Undocks.Length]);
            if (pin.UndockWaits == null)
                kept.UndockWaits = null;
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
            if (!StationLadder.IsLaunchRung(pin.Rung))
                return "rung " + pin.Rung.ToString(ic) + " is not built";
            long laps = pin.ShiftRevs;
            if (LadderMeeting != null)
                return LadderEvaluateMeetingPin(pin, cycle, due, afterUT, out kept);
            if (ladder.Overhead != null && pin.Rung != 1)
                return "rung " + pin.Rung.ToString(ic) + " of a run that did not start on the ground";
            if ((pin.Rung == 2) != (laps != 0))
                return "extraLaps=" + laps.ToString(ic) + " on rung " + pin.Rung.ToString(ic);
            if ((pin.Rung == 3) != (pin.Circling != null))
                return "circling=" + LadderCircling.Format(pin.Circling) + " on rung " + pin.Rung.ToString(ic);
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
                && kNew <= PhaseGrid.Floor(afterUT, origin, period))
                return $"not after the previous launch {afterUT.ToString("F2", ic)}";
            // On the destination's grid nothing before the later waits is tested, and the way back
            // is met when it can be.
            LadderCircling circling = null;
            if (pin.Circling != null)
            {
                circling = LadderRetimeCircling(pin.Circling, kNew, out string noCircling);
                if (circling == null)
                    return noCircling;
            }
            double firstLeg = LadderFirstLegSeconds(laps, circling);
            if (!onD && !LadderStrictWithin(grid, kNew, firstLeg, null, firstLeg: true, announced: true)
                && !LoopStaysClosest(kNew, due, afterUT))
                return "a strict station is out of tolerance under the new reading";
            long[] announced = ladder.Later.Length > 0 ? StationLadder.ReadWaits(ladder.Later, pin.Later, out _) : null;
            long[] later = announced;
            LadderCircling back = null;
            if (ladder.LegPlaces > 0)
            {
                LadderCircling announcedBack = StationLadder.ReadCirclingBack(pin.Later);
                if (announcedBack != null)
                    back = LadderRetimeCirclingBack(announcedBack, grid, kNew, firstLeg, later);
                if (announcedBack != null && back == null
                    || !LadderStrictWithin(grid, kNew, firstLeg, later, back: back, announced: true))
                {
                    back = null;
                    if (LadderSearchLeg(grid, kNew, firstLeg, out long[] again, out LadderCircling againBack))
                    {
                        later = again;
                        back = againBack;
                    }
                    else if (ladder.MeetsNext)
                        return "no wait after the first dock meets the next station under the new reading";
                    else if (!onD)
                        return "no wait after the first dock meets the way back under the new reading";
                }
            }
            kept = LadderTurnedAfterDock(LadderWithFurtherLegs(
                LadderOnGrid(cycle, grid, kNew, laps, later, due, pin.Rung, LadderLaunchSource.Commitment, circling, back), announced));
            return null;
        }

        private void AppendLadderLaunch(LadderLaunch launch)
        {
            launch = LadderWithItsLanding(LadderWithItsPath(launch));
            ladderLaunches.Add(launch);
            if (launch.Laps != 0 || launch.Circling != null || launch.Later != null || launch.UndockWaits != null || launch.Meeting?.Changes.Length > 0
                || launch.LandingWaitSeconds > 0.0)
                ladderTimings[launch.Cycle] = LadderTiming(launch);
            resolvedStationLaunches.Add(new StationCommittedLaunch
            {
                LaunchUT = launch.LaunchUT,
                ShiftRevs = launch.Laps,
                Cycle = launch.Cycle,
                Rung = launch.Rung,
                GridOriginUT = launch.GridOriginUT,
                GridOriginKnown = !double.IsNaN(launch.GridOriginUT),
                CoastLapSeconds = launch.CoastLapSeconds,
                Later = launch.Later,
                Circling = launch.Circling,
                UndockWaits = launch.UndockWaits,
            });
        }

        // Every place's changed laps, in recorded order.
        private LaunchTimingEntry LadderTiming(in LadderLaunch launch)
        {
            if (launch.Meeting != null)
                return LadderMeetingTiming(launch);
            // The docked time every launch leaves out stays left out.
            List<GhostPlaybackLogic.LoopCut> cuts = stayCuts != null ? new List<GhostPlaybackLogic.LoopCut>(stayCuts.Cuts) : null;
            List<LoopInsert> inserts = null;
            LadderCircling circling = launch.Circling;
            if (circling != null)
                inserts = new List<LoopInsert> { circling.ToInsert() };
            StationLadderCoast coast = launch.Laps != 0 ? ladder.Coast : null;
            if (coast != null)
                AddLapChange(coast.StartUT, coast.EndUT, coast.PeriodSeconds, coast.HoldUT, launch.Laps, ref cuts, ref inserts);
            for (int i = 0; i <= ladder.Later.Length; i++)
            {
                // The leg after the docked wait flies its coast as recorded when it circles, so its circling
                // stands after its places and before those of the legs that follow.
                if (i == ladder.LegPlaces && launch.CirclingBack != null)
                    (inserts = inserts ?? new List<LoopInsert>()).Add(launch.CirclingBack.ToInsert());
                if (i == ladder.Later.Length || launch.LaterSteps == null || LadderStayHasPlace(launch, i))
                    continue;
                LadderPlace p = ladder.Later[i];
                AddLapChange(p.StartUT, p.EndUT, LadderLapOf(launch, i), p.HoldUT, launch.LaterSteps[i], ref cuts, ref inserts);
            }
            AddStayChanges(launch, ref cuts, ref inserts);
            AddTurnedWaits(launch, ref cuts, ref inserts);
            if (launch.LandingWaitSeconds > 0.0)
                (inserts = inserts ?? new List<LoopInsert>()).Add(ladder.Landing.Wait.ToInsert(launch.LandingWaitSeconds));
            if (stayCuts != null)
                cuts.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            double error = Math.Abs(launch.DestinationErrorSeconds);
            return MakeTimingEntry(
                (ladder.Coast?.RecordedLaps ?? 0) + launch.Laps, error, error <= ladder.Strict[0].ToleranceSeconds,
                cuts, inserts, ladder.SpanSeconds);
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
                (double.IsNaN(l.NextErrorSeconds) ? "" : $"nextErr={l.NextErrorSeconds.ToString("F2", ic)} ") +
                FormatFurtherErrors(l) +
                (l.Circling != null ? $"circling=[{l.Circling}] " : "") +
                (l.LandingSeconds > 0.0 ? $"landingWait={l.LandingSeconds.ToString("F2", ic)} " : "") +
                (l.CirclingBack != null ? $"circlingBack=[{l.CirclingBack}] " : "") +
                l.Meeting?.Words() +
                FormatAfterDock(l) +
                (ladder.Later.Length > 0 || (l.Meeting != null && l.Later != null) ? $"waits=[{StationLadder.FormatWaits(l.Later)}] " : "") +
                (l.UndockWaits != null ? $"undocks=[{string.Join(" ", Array.ConvertAll(l.UndockWaits, x => x.ToString("F2", ic)))}] " : "") +
                $"wait={(l.LaunchUT - l.DueUT).ToString("F2", ic)} cap={ladder.CapSeconds.ToString("F0", ic)} " +
                $"launchUT={l.LaunchUT.ToString("F2", ic)} from={source}");
        }

        /// <summary>The seconds ladder cycle <paramref name="cycle"/> runs longer than recorded,
        /// every wait counted (negative = shorter); 0 for a launch as recorded, on another schedule
        /// and for an unresolved cycle.</summary>
        internal double LadderExtraSeconds(long cycle)
        {
            return TryGetLadderLaunch(cycle, out LadderLaunch l)
                ? l.Meeting != null ? l.Meeting.ExtraSeconds
                : LadderFirstLegSeconds(l.Laps, l.Circling) + LadderLaterSeconds(l.LaterSteps, l.CirclingBack, ladder.Later.Length, l.LaterLaps)
                    + SumOf(l.TurnedWaits) + LadderUndockSeconds(l.UndockWaits, double.PositiveInfinity) + l.LandingWaitSeconds
                : 0.0;
        }

        // The seconds a ladder launch moves a recorded event: the changed laps of every place the
        // event is at or after the end of (the held instant of a coast under one lap, and of a
        // circling orbit).
        internal double LadderEventShiftSeconds(in LadderLaunch launch, double eventUT)
        {
            if (ladder == null)
                return 0.0;
            if (launch.Meeting != null)
            {
                double late = 0.0;
                foreach (PathChange c in launch.Meeting.Changes)
                    late += eventUT >= c.AtUT ? c.Seconds : 0.0;
                return late - StayCutSecondsBefore(eventUT);
            }
            double shift = launch.Circling != null && eventUT >= launch.Circling.AtUT ? launch.Circling.Seconds : 0.0;
            if (ladder.Coast != null && launch.Laps != 0
                && IsPastPlace(eventUT, ladder.Coast.EndUT, ladder.Coast.HoldUT))
                shift = LadderLapSeconds(launch.Laps);
            for (int i = 0; launch.LaterSteps != null && i < launch.LaterSteps.Length; i++)
                if (IsPastPlace(eventUT, ladder.Later[i].EndUT, ladder.Later[i].HoldUT) && !LadderStayHasPlace(launch, i))
                    shift += launch.LaterSteps[i] * LadderLapOf(launch, i);
            if (launch.CirclingBack != null && eventUT >= launch.CirclingBack.AtUT)
                shift += launch.CirclingBack.Seconds;
            return shift + TurnedAfterDock.SecondsBefore(launch.TurnedWaits, eventUT)
                + LadderStayShiftSeconds(launch, eventUT) - StayCutSecondsBefore(eventUT)
                + (launch.LandingWaitSeconds > 0.0 && eventUT >= ladder.Landing.TurnsFromUT ? launch.LandingWaitSeconds : 0.0);
        }

        private static bool IsPastPlace(double eventUT, double endUT, double holdUT)
            => eventUT >= (double.IsNaN(holdUT) ? endUT - 1e-6 : holdUT);

        // Extends the chain until its tail is after `ut` (or the valve parks it).
        private void LadderCover(double ut)
        {
            if (IsLoopChain)
            {
                LoopCover(ut);
                return;
            }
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
            if (IsLoopChain)
                return LoopTryGetLaunch(cycle, out launch);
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
            if (ladder == null || double.IsNaN(ut))
                return false;
            LadderSearchOn(ut);
            if (ladderLaunches.Count == 0)
                return false;
            if (!IsLoopChain && ut < ladderLaunches[0].LaunchUT)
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
            LadderSearchOn(currentUT);
            if (ladderLaunches.Count == 0 || double.IsNaN(currentUT) || currentUT < FirstLaunchUT)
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
            LadderSearchOn(currentUT);
            if (ladderLaunches.Count == 0)
                return double.NaN;
            if (double.IsNaN(currentUT) || currentUT < FirstLaunchUT)
                return FirstLaunchUT;
            LadderCover(currentUT);
            int idx = LadderFirstAfter(currentUT);
            return idx >= 0 ? ladderLaunches[idx].LaunchUT : double.NaN;
        }

        // The destination's signed leftover at a launch: what the approach skew absorbs (0 on
        // rungs 3 and 4, inside the tolerance on rungs 1 and 2).
        private bool LadderTryGetLeftover(long cycleIndex, out double leftoverSeconds)
        {
            leftoverSeconds = double.NaN;
            if (!TryGetLadderLaunch(cycleIndex, out LadderLaunch l))
                return false;
            // A ship on its way when its station was moved round its orbit flies on to where the station
            // would have been: it is not drawn across to a place it does not reach.
            if (LadderMeeting != null
                && !(Math.Abs(l.DestinationErrorSeconds) <= ladder.Strict[0].ToleranceSeconds + LaterDockMetSlackSeconds))
                return false;
            leftoverSeconds = l.DestinationErrorSeconds;
            return true;
        }

        // How far past its tolerance a later dock still counts as met: a station's reading moves
        // by less over a run, so a rebuild on the way there does not drop its approach.
        private const double LaterDockMetSlackSeconds = 1.0;

        /// <summary>
        /// The signed time error of cycle <paramref name="cycleIndex"/> at its later dock number
        /// <paramref name="laterDock"/>: 1 for the one its leg on from the destination ends at (the next
        /// station, else back at the start station), 2 and up for <see cref="StationLadderInput.FurtherLegs"/>.
        /// By the convention of <see cref="TryGetStationLeftoverSeconds"/>. False on every other schedule,
        /// with no such dock timed, for an unresolved cycle, and for a launch that does not meet it
        /// (the destination's grid, where no wait brought the way back in).
        /// </summary>
        internal bool TryGetLaterStationLeftoverSeconds(long cycleIndex, int laterDock, out double leftoverSeconds)
        {
            leftoverSeconds = double.NaN;
            if (!TryGetLadderLaunch(cycleIndex, out LadderLaunch l))
                return false;
            if (laterDock > 1 && l.Meeting != null && ladder.FurtherLegs.Length == 0)
            {
                double late = l.Meeting.LeftoverAtLaterDock(laterDock);
                leftoverSeconds = l.Meeting.MeetsLaterDock(laterDock, late, ladder.Strict[0].ToleranceSeconds + LaterDockMetSlackSeconds) ? late : double.NaN;
                return !double.IsNaN(leftoverSeconds);
            }
            if (laterDock > 1)
                return laterDock - 2 < ladder.FurtherLegs.Length
                    && LadderMeetsFurtherDock(l, laterDock - 2, out leftoverSeconds);
            StationRole role = double.IsNaN(l.NextErrorSeconds) ? StationRole.Return : StationRole.Next;
            double error = role == StationRole.Next ? l.NextErrorSeconds : l.ReturnErrorSeconds;
            for (int j = 1; j < ladder.Strict.Length; j++)
            {
                if (ladder.Strict[j].Role != role)
                    continue;
                double tolerance = ladder.Strict[j].ToleranceSeconds + LaterDockMetSlackSeconds;
                if (!(l.Meeting?.MeetsLaterDock(laterDock, error, tolerance) ?? Math.Abs(error) <= tolerance))
                    return false;
                leftoverSeconds = error;
                return true;
            }
            return false;
        }
    }
}
