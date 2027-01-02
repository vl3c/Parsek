using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Reaim;

namespace Parsek
{
    // Loops and routes that already ran when their timing rules changed (owner ruling 2026-12-23): the run
    // under way is finished as it was started, the launches after it follow today's rules, and one transfer
    // window never flies twice.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Why a unit built by the earlier rules has none of the later alignments.</summary>
        internal const string DeclineEarlierRun = "finishes-earlier-run";

        // Two clocks launch together when their spacing and their first launch agree this closely.
        private const double SameClockSeconds = 1.0;

        // One launch read twice: past this the ship would be seen to jump.
        private const double SameLaunchSeconds = 0.01;

        private delegate bool UnitBuild(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members);

        /// <summary>
        /// The one door to <see cref="TryBuildMissionUnit"/>: the unit on its own clock
        /// (<see cref="TryBuildWithShorterStays"/>), after the run of a loop that was under way when its
        /// stations changed its launches (<see cref="FinishesItsRun"/>).
        /// </summary>
        private static bool TryBuildMissionUnitHandingOver(
            Mission mission,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> committed,
            Dictionary<string, int> indexById,
            double autoLoopIntervalSeconds,
            IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode,
            bool forceFaithful,
            DockEventGraph dockGraph,
            IReadOnlyList<Mission> allMissions,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            out GhostPlaybackLogic.LoopUnit unit,
            out int[] memberArray)
        {
            GhostPlaybackLogic.LoopUnit onItsOwnClock = default;
            bool BuildOnce(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
            {
                if (!TryBuildMissionUnit(
                        mission, trees, committed, indexById, autoLoopIntervalSeconds, bodyInfo,
                        transitedBodyRotationMode, forceFaithful, dockGraph, allMissions, supersedes, timing, out built, out members))
                    return false;
                if (!timing.StartsOver && !timing.IsTrial)
                    onItsOwnClock = built;
                return true;
            }
            // The even steps count from the first after the switch-on. Where the window before it is still open, the
            // loop starts with that one: it would wait a whole window for nothing.
            bool Build(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
            {
                if (!BuildOnce(timing, out built, out members))
                    return false;
                WindowPaths paths = built.PathClock != null ? built.ReaimSchedule?.Paths : null;
                if (paths == null || !paths.WindowBeforeIsOpen())
                    return true;
                if (!SuppressLogging && !timing.IsTrial)
                    ParsekLog.Info("Reaim",
                        $"MissionLoopUnit: mission='{mission.Name}' the window before the first is still open: " +
                        "built again from it, the lines above are not flown");
                if (BuildOnce(timing.FromTheWindowBefore(paths.Terms.SynodicSeconds), out GhostPlaybackLogic.LoopUnit sooner, out int[] same)
                    && sooner.PathClock != null && sooner.Launches.LaunchUT(0) < built.Launches.LaunchUT(0)
                    // How the parking orbit at the target is cut hangs on the first arrival: an earlier start is not
                    // worth a landing that no longer comes down on its place.
                    && (sooner.ReaimPlan.Value.LandingTurnEligible || !built.ReaimPlan.Value.LandingTurnEligible))
                {
                    built = sooner;
                    members = same;
                }
                return true;
            }

            // As a saved run was built (MissionLoopUnitBuilder.SavedRuns), by what its stations answered then.
            int[] membersAsSaved = null;
            bool BuildAsSaved(StationReadings by, double buildUT, double fromUT, double roomSeconds, out GhostPlaybackLogic.LoopUnit built)
            {
                IBodyInfo now = bodyInfo;
                double nowUT = mission.RouteLadderBuildUT;
                (StationLadderBase from, bool deferred, bool nextSet) = (mission.RouteLadderBase, mission.RouteLadderBaseDeferred, mission.RouteLadderNextSet);
                KeptWindows windows = mission.KeptWindows;
                try
                {
                    bodyInfo = by;
                    mission.KeptWindows = by.Windows;
                    // Its next launch is among the kept ones.
                    (mission.RouteLadderBase, mission.RouteLadderBaseDeferred, mission.RouteLadderNextSet) = (by.CountedFrom, by.CountedFromIsDeferred, false);
                    if (!double.IsNaN(nowUT))
                        mission.RouteLadderBuildUT = buildUT;
                    using (ParsekLog.SuppressScope())
                        return fromUT > 0.0 ? Build(UnitTiming.From(fromUT), out built, out membersAsSaved) : TryBuildWithShorterStays(mission, Build, out built, out membersAsSaved);
                }
                finally
                {
                    bodyInfo = now;
                    mission.KeptWindows = windows;
                    mission.RouteLadderBuildUT = nowUT;
                    (mission.RouteLadderBase, mission.RouteLadderBaseDeferred, mission.RouteLadderNextSet) = (from, deferred, nextSet);
                }
            }

            bodyInfo = StationReadings.Noting(bodyInfo);
            void CountBy(in KeptWindows windows)
            {
                mission.KeptWindows = windows;
                if (bodyInfo is StationReadings readings)
                    readings.Windows = windows;
            }
            // After a run that is finished first: the first of its windows, `stepSeconds` apart, whose ship leaves after that. The longest
            // wait there can be would leave out windows whose own wait is shorter.
            bool BuildFromItsNextWindow(in UnitTiming timing, double stepSeconds, double notBeforeUT, out GhostPlaybackLogic.LoopUnit built, out int[] members)
            {
                GhostPlaybackLogic.LoopUnit ownClock = onItsOwnClock;
                built = default;
                members = null;
                for (int window = 0; window < 4; window++)
                {
                    CountBy(mission.KeptWindows.AtWindow(ItsOwnWindowAfter(ownClock, timing.FloorLaunches(0.0), stepSeconds) + window * stepSeconds));
                    if (!BuildOnce(timing, out built, out members))
                        return false;
                    if (!(built.Launches.LaunchUT(0) < notBeforeUT))
                        break;
                }
                return true;
            }
            if (bodyInfo is StationReadings asked)
                (asked.CountedFrom, asked.CountedFromIsDeferred) = (mission.RouteLadderBase, mission.RouteLadderBaseDeferred);
            CountBy(StationLaunchCommitment.WindowsOf(mission.Id, BuildClock(mission, bodyInfo)));
            bool isLoop = !TripTiming.KnowsItsStations(mission);
            // First, so that the launches it announces are those the next build keeps to.
            List<SavedRun> saved = TakeUpSavedRuns(mission, bodyInfo as StationReadings, BuildAsSaved, out GhostPlaybackLogic.LoopUnit? waitsAs);
            if (waitsAs.HasValue)
            {
                (unit, memberArray) = (waitsAs.Value, membersAsSaved);
                return true;
            }
            // A wait of the build before is over when this one does not wait again; one whose launches are known stays in the signature.
            if (mission.AwaitsRunOf106.Launches?.IsWorkingOutAfter(mission.AwaitsRunOf106.UntilUT) == true)
                mission.AwaitsRunOf106 = default;
            bool isBuilt = TryBuildWithShorterStays(mission, Build, out unit, out memberArray);
            if (isBuilt && mission.KeptWindows.Count > 0 && !StationLaunchCommitment.AreWindowsOf(mission.Id, FlightHash(FlightKey(mission, unit, committed))))
            {
                CountBy(default);
                isBuilt = TryBuildWithShorterStays(mission, Build, out unit, out memberArray);
            }
            if (!isBuilt)
            {
                if (isLoop)
                    StationLaunchCommitment.ForgetRun(mission.Id);
                return false;
            }
            KeepSavedRuns(mission, unit, committed, bodyInfo as StationReadings, saved);
            if (WaitsForAMoon(onItsOwnClock))
                StationLaunchCommitment.KeepWindows(
                    mission.Id, FlightHash(FlightKey(mission, unit, committed)),
                    new KeptWindows { Count = WindowsPerLaunch(onItsOwnClock), FirstDepartureUT = WindowStartUT(onItsOwnClock) },
                    // A push may put the first launch off once more, and its ship has left by then.
                    mission.KeptWindows.Count > 0 ? 0.0 : onItsOwnClock.PhaseAnchorUT);
            // A loop that waits for its launches of 1.0.6 has not changed them.
            bool waits = mission.AwaitsRunOf106.Launches?.IsWorkingOutAfter(mission.AwaitsRunOf106.UntilUT) == true;
            if (isLoop && !waits && FinishesItsRun(mission, unit, committed, bodyInfo as IStationGeometrySource, out UnitTiming finishing))
            {
                // The window before its own next one is another ship's of the same flight.
                bool ok = WaitsForAMoon(onItsOwnClock)
                    ? BuildFromItsNextWindow(finishing, onItsOwnClock.CadenceSeconds, finishing.EarlierRun?.UntilUT ?? double.NegativeInfinity, out unit, out memberArray)
                    : WindowsPerLaunch(unit) > 1
                    ? BuildOnce(finishing, out unit, out memberArray) : Build(finishing, out unit, out memberArray);
                if (!ok)
                    return false;
                // The next change of its stations is judged by the launches the player sees, not by the first build's.
                StationLaunchCommitment.KeepDrawnUnit(mission.Id, unit);
            }
            if (!isLoop && FinishesItsLostRun(mission, unit, committed, bodyInfo as IStationGeometrySource, out UnitTiming ending)
                && !(WaitsForAMoon(onItsOwnClock)
                    ? BuildFromItsNextWindow(ending, onItsOwnClock.ReaimSchedule.Value.SynodicPeriodSeconds, ending.FloorLaunches(0.0), out unit, out memberArray)
                    : BuildOnce(ending, out unit, out memberArray)))
                return false;
            if (!isLoop)
            {
                MoveShipsToTheirRows(mission, unit, committed, bodyInfo as StationReadings, BuildAsSaved);
                unit = KeepsShipOnItsWay(mission, unit, committed, bodyInfo as IStationGeometrySource);
            }
            // Which build is the last one is known only here, so a loop's chain of launches is announced here:
            // one counted from another start would take the kept launches of the last one's place.
            unit.RelaunchSchedule?.AnnounceLoopChain(mission.Id);
            StationLaunchCommitment.NoteKept(mission.Id);
            StationLaunchCommitment.KeepDockedShips(mission.Id, unit, BuildClock(mission, bodyInfo));
            return true;
        }

        /// <summary>
        /// The unit on today's timing (<see cref="TryBuildOnItsClock"/>), and for a loop that already ran when the rules of
        /// 1.0.7 changed its launches (<see cref="Mission.LoopRules107FromUT"/>) also the run it finishes first, as it left:
        /// all of its ships where several were under way (<see cref="TryFinishAllShips"/>). Every launch after that is a
        /// fresh loop's. One from station to station may then turn its path where this one waited for its stations at their
        /// recorded places. A launch announced for later is not flown: it would stay docked for all of the recorded time,
        /// or leave with its moon somewhere else. Both are worked out from saved data alone.
        /// </summary>
        private static bool TryBuildWithShorterStays(
            Mission mission, UnitBuild Build, out GhostPlaybackLogic.LoopUnit unit, out int[] memberArray)
        {
            if (TryBuildRouteOfSeveralShips(mission, Build, out unit, out memberArray))
                return true;
            if (!TryBuildOnItsClock(mission, Build, out unit, out memberArray))
                return false;
            double fromUT = mission.LoopRules107FromUT;
            bool byStations = IsTimedByItsStations(unit);
            // With one date for both, the run at it was on the clock before 1.0.6, and is finished already. So is that of a
            // loop which leaves laps out before it lands or turns a landing that did not turn.
            if (fromUT <= mission.LoopTrueWindowsFromUT || !RanBefore(mission, unit, fromUT) || unit.LapsLeftOutSeconds > 0.0 || TurnsItsLandingSince107(unit))
                return true;
            bool BuildAsBefore(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
                => Build(timing.AsOf106().AsTrial(), out built, out members);
            bool ran;
            GhostPlaybackLogic.LoopUnit before;
            using (ParsekLog.SuppressScope())
                ran = TryBuildOnItsClock(mission, BuildAsBefore, out before, out _);
            if (!ran)
                // The station readings a rebuild is asked by (StationLockMemo) are then those of the refused build.
                return TryBuildOnItsClock(mission, Build, out unit, out memberArray);
            // A tour's launches hand over by themselves, where 1.0.6 flew them as a tour too. Where it did not, the run they finish is one
            // that never flew, and the one that did is finished below.
            if (unit.RelaunchSchedule?.FinishesRunsOf(before.RelaunchSchedule) == true)
                return true;
            // Its launches may take a search, which after a load is far from done. Which ship is under way is then not known, and none would be
            // finished: the loop goes on as 1.0.6 flew it, whose ships are seen as they are found, and is built again once they are.
            if (!mission.IsRouteOwned && before.RelaunchSchedule != null && unit.RelaunchSchedule?.IsTheTourOf(before.RelaunchSchedule) != true
                && !before.RelaunchSchedule.KnowsWhatFollows(fromUT))
            {
                mission.AwaitsRunOf106 = (before.RelaunchSchedule, fromUT);
                if (!SuppressLogging)
                    ParsekLog.Info("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' launches hand-over from={fromUT.ToString("F1", CultureInfo.InvariantCulture)} waits: the launches of 1.0.6 are being worked out");
                bool BuildOf106(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
                    => Build(timing.AsOf106(), out built, out members);
                return TryBuildOnItsClock(mission, BuildOf106, out unit, out memberArray);
            }
            // The windows that open while that one ship is under way have their ships too, so the launches themselves finish it.
            // A loop that was no tour then has ships of another kind in the air, which are finished below.
            if (unit.RelaunchSchedule?.FlightOfSeveralShips != null && before.RelaunchSchedule?.IsATourOfOneShip == true
                && unit.RelaunchSchedule.IsTheTourOf(before.RelaunchSchedule))
            {
                bool BuildFinishing(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
                    => Build(timing.FinishingOneShip(), out built, out members);
                if (!SuppressLogging)
                    ParsekLog.Info("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' a ship in every window hand-over from={fromUT.ToString("F1", CultureInfo.InvariantCulture)} finishes=run-under-way");
                return TryBuildOnItsClock(mission, BuildFinishing, out unit, out memberArray);
            }
            // Other limits may move the launches of a loop its stations time too.
            bool sameLaunches = (byStations && unit.Limits.AreStock) || SameLaunchesFrom(before.At(fromUT), unit.At(fromUT), fromUT);
            // The same launches may meet a station again on the way home, which they did not before.
            if (sameLaunches && FliesTheSameShips(before, unit) && MeetsTheSameDocks(before, unit) && (!byStations || (SameTiming(before, unit) && TurnedWithStations(unit)?.LetsDockedStaysOut != true)))
            {
                // Asked again as it was above: a loop updated twice also counts its launches from its first update.
                bool BuildOnItsClock(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
                {
                    bool stockLimits = timing.StockLimits;
                    bool BuildSo(in UnitTiming with, out GhostPlaybackLogic.LoopUnit one, out int[] rows)
                        => Build(stockLimits ? with.WithStockLimits() : with, out one, out rows);
                    return TryBuildOnItsClock(mission, BuildSo, out built, out members);
                }
                return KeepsTheLaunches(mission, BuildOnItsClock, before.At(fromUT), before, fromUT, ref unit, ref memberArray);
            }
            // Today's timing may send several at once too, on other days: those under way fly to their end first all the same.
            if (GhostPlaybackLogic.OverlapsItself(before.At(fromUT)))
            {
                bool BuildAsOf106(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
                    => Build(timing.AsOf106(), out built, out members);
                bool TryKeepEarlier(out GhostPlaybackLogic.LoopUnit kept, out int[] members)
                    => TryBuildOnItsClock(mission, BuildAsOf106, out kept, out members);
                return TryFinishAllShips(mission, Build, TryKeepEarlier, before.At(fromUT), fromUT, out unit, out memberArray);
            }
            return TryFinishTheRun(mission, Build, before, fromUT, ref unit, out memberArray, isOf106: true);
        }

        /// <summary>
        /// The loop launches as it did before the update at <paramref name="fromUT"/>, so nothing is handed over. Only where the
        /// speed limits have grown with the home planet (<see cref="Reaim.SpeedLimits"/>) may it be aimed another way: the ship
        /// that is up is then drawn as it left (<see cref="GhostPlaybackLogic.LoopUnit.ShipOnItsWay"/>) until the next one leaves.
        /// Copies that follow each other share one path, so a loop that sends those keeps the limits it had until it is
        /// switched on again.
        /// </summary>
        private static bool KeepsTheLaunches(
            Mission mission, UnitBuild Build, in GhostPlaybackLogic.LoopUnit flying, GhostPlaybackLogic.LoopUnit? loopOf106, double fromUT,
            ref GhostPlaybackLogic.LoopUnit unit, ref int[] memberArray)
        {
            if (unit.Limits.AreStock)
                return true;
            bool several = GhostPlaybackLogic.OverlapsItself(flying);
            if (!SuppressLogging)
                ParsekLog.Info("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' same launches by other speed limits [{unit.Limits}] " +
                    $"from={fromUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                    (several ? "keeps=stock-limits (its copies share one path)" : "keeps=ship-under-way"));
            if (several)
                return Build(default(UnitTiming).WithStockLimits(), out unit, out memberArray);
            unit = WithShipThatIsUp(unit, flying, loopOf106, fromUT);
            return true;
        }

        // `unit` with the ship of `flying`, which launches at the same times, until the next one leaves.
        private static GhostPlaybackLogic.LoopUnit WithShipThatIsUp(
            in GhostPlaybackLogic.LoopUnit unit, in GhostPlaybackLogic.LoopUnit flying, GhostPlaybackLogic.LoopUnit? loopOf106, double fromUT)
        {
            double untilUT = GhostPlaybackLogic.NextLoopLaunchUT(unit, fromUT);
            if (double.IsNaN(untilUT))
                TryGetRunUnderWay(flying, fromUT, out _, out untilUT);
            var run = new GhostPlaybackLogic.EarlierLoopRun(flying, untilUT, untilUT);
            return unit.WithShipOnItsWay(loopOf106.HasValue ? run.OfLoopOf106(loopOf106.Value) : run);
        }

        // One ship at most is under way at `fromUT` on the clock of `before`: it flies to its end, and then `unit`'s launches begin.
        private static bool TryFinishTheRun(
            Mission mission, UnitBuild Build, in GhostPlaybackLogic.LoopUnit before, double fromUT,
            ref GhostPlaybackLogic.LoopUnit unit, out int[] memberArray, bool isOf106 = false)
        {
            bool byStations = IsTimedByItsStations(unit);
            GhostPlaybackLogic.LoopUnit flying = before.At(fromUT);
            bool underWay = TryGetRunUnderWay(flying, fromUT, out double lastLaunchUT, out double untilUT);
            if (!underWay)
                untilUT = fromUT;
            // An interval the player has set runs from the last launch before it.
            double launchesFromUT = flying.RelaunchSchedule?.MinSpacingSeconds > 0.0
                ? LaunchesFrom(untilUT, lastLaunchUT, flying.RelaunchSchedule.SpacingAfterLaunchAt(lastLaunchUT))
                : byStations || IsUntouchedInterval(mission) ? untilUT : LaunchesFrom(untilUT, lastLaunchUT, mission.LoopIntervalSeconds);
            if (isOf106)
                launchesFromUT = Math.Max(launchesFromUT, FromItsOwnWindowAfter(mission, unit, flying, lastLaunchUT));
            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' {(byStations ? "docked stays" : "launches")} hand-over from={fromUT.ToString("F1", ic)} " +
                    $"finishes={(underWay ? "run-under-way" : "none")} lastEarlierLaunch={lastLaunchUT.ToString("F1", ic)} " +
                    $"until={untilUT.ToString("F1", ic)} newLaunchesFrom={launchesFromUT.ToString("F1", ic)} " +
                    $"turnedBefore={TurnsWithStations(flying)} turnedNow={TurnsWithStations(unit)}");
            }
            before.RelaunchSchedule?.AnnounceLoopChain(mission.Id, ChainOf106);
            var run = new GhostPlaybackLogic.EarlierLoopRun(flying, untilUT, launchesFromUT);
            return Build(
                UnitTiming.From(launchesFromUT, isOf106 ? run.OfLoopOf106(before) : run),
                out unit, out memberArray);
        }

        // The launches of a loop as it was before its docked stays were cut are kept apart from its own.
        private const string ChainOf106 = "1.0.6";

        private static string ChainOf(in LaunchSettings settings) => settings.FollowsTimingOf106 ? ChainOf106 : null;

        /// <summary>
        /// Today's timing, and for a loop that already ran when that timing began
        /// (<see cref="Mission.LoopTrueWindowsFromUT"/>, or <see cref="Mission.LoopRules107FromUT"/> for one that leaves laps
        /// out before it lands or turns a landing it did not turn, after its first possible launch) also the run it finishes first (<see cref="GhostPlaybackLogic.LoopUnit.EarlierRun"/>).
        /// Both are worked out from saved data alone, so every scene and the route clock hand over at the
        /// same instant, on every load. When no run is under way the earlier clock's next launch still
        /// flies if today's timing has none near it: a launch the player saw announced is not lost.
        /// </summary>
        private static bool TryBuildOnItsClock(
            Mission mission, UnitBuild Build, out GhostPlaybackLogic.LoopUnit unit, out int[] memberArray)
        {
            bool BuildUnseen(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built)
            {
                using (ParsekLog.SuppressScope())
                    return Build(timing.AsTrial(), out built, out _);
            }

            if (!Build(default, out unit, out memberArray))
                return false;
            double fromUT = mission.LoopTrueWindowsFromUT;
            // The laps before a landing are left out, and a landing past a moon or with a probe is turned, since later than the rest of today's timing.
            bool since107 = (unit.LapsLeftOutSeconds > 0.0 || TurnsItsLandingSince107(unit)) && !double.IsNaN(mission.LoopRules107FromUT)
                && !(mission.LoopRules107FromUT <= fromUT);
            if (since107)
                fromUT = mission.LoopRules107FromUT;
            // An update from 1.0.5 begins both. The rules of 1.0.7 also time a loop anew that none of the others does, and
            // say how many of its ships fly at once: an own ship that was read as a station, an interval nobody set.
            bool rulesOf107Too = mission.LoopRules107FromUT <= fromUT;
            bool timedBy106 = TimingRulesMatter(unit);
            if (!RanBefore(mission, unit, fromUT) || !(rulesOf107Too || timedBy106)
                // A path changed since 1.0.7 may leave on the very clock a route saved with 1.0.6.
                || (!since107 && IsSavedClock(mission, unit)))
                return true;
            // The loop as 1.0.6 had it, with the run of 1.0.5 it was finishing itself if that one is still in the air.
            bool BuildAsOf106(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
                => Build(timing.AsOf106(), out built, out members);
            bool TryBuildEarlier(out GhostPlaybackLogic.LoopUnit built)
            {
                if (!since107)
                    return BuildUnseen(UnitTiming.Earlier(), out built);
                bool BuildTrial(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit trial, out int[] members)
                    => BuildAsOf106(timing.AsTrial(), out trial, out members);
                using (ParsekLog.SuppressScope())
                    return TryBuildOnItsClock(mission, BuildTrial, out built, out _);
            }
            if (!TryBuildEarlier(out GhostPlaybackLogic.LoopUnit earlier))
                // The station readings a rebuild is asked by (StationLockMemo) are then those of the refused build.
                return !IsTimedByItsStations(unit) || Build(default, out unit, out memberArray);
            GhostPlaybackLogic.LoopUnit loopOf106 = earlier;
            bool finishesOlder = since107 && earlier.EarlierRun != null;
            if (since107)
                earlier = earlier.At(fromUT);
            // A run of 1.0.5 was held against the saved clock as the loop of 1.0.6 was built.
            if (mission.HasEarlierClock && !finishesOlder && !IsClock(earlier, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT)
                && (!BuildUnseen(UnitTiming.Earlier(reserve: true), out earlier)
                    || !IsClock(earlier, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT)))
                return true;
            if (timedBy106
                ? FliesAlike(unit, earlier) && (!rulesOf107Too || AsManyAtOnce(earlier, unit))
                : SameLaunchesFrom(earlier, unit, fromUT))
                return KeepsTheLaunches(mission, Build, earlier, since107 ? loopOf106 : (GhostPlaybackLogic.LoopUnit?)null, fromUT, ref unit, ref memberArray);
            bool TryKeepEarlier(out GhostPlaybackLogic.LoopUnit kept, out int[] members)
                => since107 ? TryBuildOnItsClock(mission, BuildAsOf106, out kept, out members)
                    : Build(UnitTiming.Earlier(), out kept, out members);
            bool several = GhostPlaybackLogic.OverlapsItself(earlier);
            // One that the player gave its interval keeps launching while the ships before it land.
            if (several && unit.LapsLeftOutSeconds > 0.0 && !IsUntouchedInterval(mission) && fromUT >= earlier.PhaseAnchorUT)
                return TryFinishSeveralRuns(mission, Build, TryKeepEarlier, earlier, fromUT, ref unit, ref memberArray);
            // An update from 1.0.5 to 1.0.6 finished no such ships, and the launches it counted from then on are kept.
            if (several && mission.LoopRules107FromUT <= fromUT)
                return TryFinishAllShips(mission, Build, TryKeepEarlier, earlier, fromUT, out unit, out memberArray);
            if (!timedBy106)
            {
                KeepLaunchesOf(mission, earlier);
                return TryFinishTheRun(mission, Build, earlier, fromUT, ref unit, out memberArray);
            }

            bool underWay = TryGetRunUnderWay(earlier, fromUT, out double lastLaunchUT, out double untilUT);
            if (!underWay)
                untilUT = fromUT;
            string finishes = underWay ? "run-under-way" : "none";
            double nearSeconds = SameWindowSeconds(unit, earlier);
            double launchesFromUT = LaunchesFrom(untilUT, lastLaunchUT, nearSeconds);
            // 1.0.5 sent one ship, 1.0.6 one for every window.
            if (since107)
                launchesFromUT = Math.Max(launchesFromUT, FromItsOwnWindowAfter(mission, unit, earlier, lastLaunchUT));
            if (!underWay)
            {
                double announcedUT = GhostPlaybackLogic.NextLoopLaunchUT(earlier, fromUT);
                if (BuildUnseen(UnitTiming.From(launchesFromUT), out GhostPlaybackLogic.LoopUnit next)
                    // The launches of a tour take a search, so whether one is near is not known: it flies what it announced.
                    && (next.DrawsEachLaunch
                        || GhostPlaybackLogic.NextLoopLaunchUT(next, launchesFromUT) - announcedUT > nearSeconds)
                    && TryGetRunUnderWay(
                        earlier, announcedUT + SameClockSeconds, out lastLaunchUT, out double announcedEndUT))
                {
                    untilUT = announcedEndUT;
                    launchesFromUT = LaunchesFrom(untilUT, lastLaunchUT, nearSeconds);
                    finishes = "announced-launch";
                }
            }

            if (!SuppressLogging)
            {
                var ic = CultureInfo.InvariantCulture;
                ParsekLog.Info("Reaim",
                    $"MissionLoopUnit: mission='{mission.Name}' timing hand-over from={fromUT.ToString("F1", ic)} " +
                    $"finishes={finishes} lastEarlierLaunch={lastLaunchUT.ToString("F1", ic)} " +
                    $"until={untilUT.ToString("F1", ic)} newLaunchesFrom={launchesFromUT.ToString("F1", ic)} " +
                    $"earlierCadence={earlier.CadenceSeconds.ToString("F1", ic)}s " +
                    $"earlierAnchor={earlier.PhaseAnchorUT.ToString("F1", ic)} " +
                    $"earlierParking={earlier.ReaimPlan?.DepartedFromHeliocentricPark ?? false}");
            }
            KeepLaunchesOf(mission, earlier);
            var run = new GhostPlaybackLogic.EarlierLoopRun(earlier, untilUT, launchesFromUT);
            return Build(
                UnitTiming.From(launchesFromUT, since107 ? run.OfLoopOf106(loopOf106) : run),
                out unit, out memberArray);
        }

        /// <summary>
        /// Whether a loop whose launches changed since its last build because of its stations is built once
        /// more. A real station that leaves its orbit, or is on it again, hardly ever does that: the recorded
        /// one it is read as then stands at the same place (<see cref="StationsAsFlown"/>). One that was on
        /// its orbit but out of step with the recording does, and so does one that cannot be read at all:
        /// <paramref name="timing"/> finishes the run under way as it was started and launches nothing
        /// before it is over. Every later build of the session keeps that date, so the launches stay put, and so
        /// does a loaded save (<see cref="SaveRuns"/>).
        /// </summary>
        private static bool FinishesItsRun(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> committed,
            IStationGeometrySource source, out UnitTiming timing)
        {
            timing = default;
            string flight = FlightKey(mission, unit, committed);
            StationLaunchCommitment.LoopRun last = StationLaunchCommitment.RunOf(mission.Id, flight)?.OnRowsOf(unit.OwnerIndex);
            bool betweenPlanets = MeetsAStationInItsWindows(unit) || (last != null && MeetsAStationInItsWindows(last.Unit));
            // Pushed, its station may no longer time its launches, or time them for the first time.
            if (unit.RelaunchSchedule?.IsStationLocked != true && !betweenPlanets && unit.StationApproach == null && last?.Unit.StationApproach == null)
            {
                StationLaunchCommitment.ForgetRun(mission.Id);
                return false;
            }
            uint[] asRecorded = StationsAsFlown.ReadAsRecorded(mission.Id);
            var now = new StationLaunchCommitment.LoopRun
            {
                Flight = flight, Unit = unit, OwnClock = unit, StationsAsRecorded = asRecorded,
                LaunchesFromUT = last?.LaunchesFromUT ?? 0.0, Finishing = last?.Finishing,
                Stations = ReadStations(unit, source), FinishingStations = last?.FinishingStations,
                By = source as StationReadings, FinishingBy = last?.FinishingBy, FinishingKept = last?.FinishingKept, FinishingFromUT = last?.FinishingFromUT ?? 0.0,
            };
            bool moved = last != null && (!SameTiming(last.Unit, unit) || !SameStations(last.StationsAsRecorded, asRecorded));
            // A station that was pushed goes round in another time, so its launches may all be others while it is still in place.
            bool changed = last != null;
            double nowUT = changed ? ReadClock(MeetsAStationInItsWindows(unit) ? unit : last.Unit, source) : double.NaN;
            GhostPlaybackLogic.LoopUnit flying = default;
            Dictionary<uint, StationLiveOrbit> leftBy = null;
            if (nowUT > 0.0)
            {
                flying = last.Finishing != null && nowUT < last.Finishing.UntilUT ? last.Finishing.Unit : last.Unit.At(nowUT);
                changed = !SameTiming(last.Unit, unit) || !SameRunAt(flying, unit.At(nowUT), nowUT) || !SameTurnAt(flying, unit.At(nowUT), nowUT)
                    || (betweenPlanets && !SameArrivalStation(flying, unit)) || LeavesItsDock(flying, unit, nowUT)
                    || MissesADock(flying, unit.At(nowUT), nowUT);
                if (TryGetRunUnderWay(flying, nowUT, out double leftUT, out _))
                {
                    now.StationsAtLaunch = last.StationsAtLaunch != null && Math.Abs(last.InTheAirFromUT - leftUT) <= SameLaunchSeconds
                        ? last.StationsAtLaunch : last.Stations;
                    now.InTheAirFromUT = leftUT;
                    if (!changed && LeftBehindByAStation(flying, unit, now.StationsAtLaunch, now.Stations, nowUT))
                    {
                        changed = true;
                        leftBy = now.StationsAtLaunch;
                    }
                }
            }
            else
                changed = betweenPlanets ? changed && !SameArrivalStation(last.Unit, unit) : moved;
            // With no ship in the air by either build there is nothing to finish, and a date to launch from would take
            // the next launch with it: from the ground it goes up to a day before the best time its window is counted by.
            double untilUT = double.NaN, launchUT = double.NaN;
            bool underWay = changed && nowUT > 0.0 && TryGetRunUnderWay(flying, nowUT, out launchUT, out untilUT);
            if (underWay || (changed && nowUT > 0.0 && TryGetRunUnderWay(unit, nowUT, out launchUT, out _)))
            {
                // The same run is still being finished: its end, worked out again, is the one the launches are counted from.
                if (last.Finishing == null || !underWay || Math.Abs(untilUT - last.Finishing.UntilUT) > SameLaunchSeconds)
                {
                    // A run that was being finished already keeps the stations it left by.
                    if (last.Finishing == null || !(nowUT < last.Finishing.UntilUT))
                    {
                        now.FinishingStations = leftBy ?? last.Stations;
                        now.FinishingBy = last.By;
                        now.FinishingKept = last.Kept;
                        now.FinishingFromUT = last.LaunchesFromUT;
                    }
                    double overUT = underWay ? untilUT : nowUT;
                    now.LaunchesFromUT = FromItsNextOwnWindow(unit, underWay ? flying : unit, nowUT, launchUT, overUT);
                    // An interval the player has set runs from the launch of the run that is finished.
                    if (underWay && flying.RelaunchSchedule?.MinSpacingSeconds > 0.0)
                        now.LaunchesFromUT = Math.Max(now.LaunchesFromUT, launchUT + flying.RelaunchSchedule.SpacingAfterLaunchAt(launchUT));
                    now.Finishing = new GhostPlaybackLogic.EarlierLoopRun(flying, overUT, Math.Max(overUT, now.LaunchesFromUT));
                }
                if (!SuppressLogging)
                    ParsekLog.Info("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' its launches changed with its stations " +
                        $"({(MeetsAStationInItsWindows(unit) ? "a flight between planets" : IsTimedByItsStations(unit) ? "timed by both" : "timed by its destination")}), new ones" +
                        (underWay ? " after the run under way, over at " : ", none under way at ") +
                        now.LaunchesFromUT.ToString("F1", CultureInfo.InvariantCulture));
            }
            else if (changed && !(nowUT > 0.0) && !SuppressLogging)
                ParsekLog.InfoRateLimited("Mission", "station-loop-no-clock|" + mission.Id,
                    $"MissionLoopUnit: mission='{mission.Name}' changes its clock at once: the time cannot be read", 60.0);
            now.Finishing = MarkStations(now.Finishing, mission, source, now.FinishingStations, nowUT);
            StationLaunchCommitment.KeepRun(mission.Id, now);
            if (!(now.LaunchesFromUT > 0.0))
                return false;
            timing = UnitTiming.From(now.LaunchesFromUT, now.Finishing);
            return true;
        }

        /// <summary>
        /// The unit of a supply route, with its ship under way on the path it left on where a station has gone from its place
        /// since (rules file section 6: it flies on to the place it left for), until it comes to its next dock. The way from a
        /// station, or the part of a flight at a moon, turns with that station, so every reading of it would carry a ship
        /// along that has left. Docked, the ship is at the real station and leaves with it: from each dock on this unit's own
        /// path counts (<see cref="TryGetWayUnderWay"/>). The launches keep their times and numbers by themselves
        /// (<c>MissionRelaunchSchedule</c>), what is held is read off this unit as before, and a dock is paid when the ship as it is drawn comes to it. A reading that moves
        /// the path by less than <see cref="SameTurnRadians"/> or <see cref="SameWayRadians"/> is followed. What the ship left
        /// by is saved with it (<see cref="SaveRuns"/>). While the route is held because a station left its orbit, no ship is drawn and none is forgotten.
        /// </summary>
        private static GhostPlaybackLogic.LoopUnit KeepsShipOnItsWay(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> committed, IStationGeometrySource source)
        {
            double nowUT = mission.RouteLadderBuildUT;
            if (WindowsPerLaunch(unit) > 1 && !double.IsNaN(mission.RouteShipsFromUT))
                return KeepsShipOfSeveral(mission, unit, committed, nowUT, source);
            if (!TurnsWithStations(unit) && unit.MoonLaunch?.Station != null && nowUT > 0.0 && unit.EarlierRun == null && unit.ShipOnItsWay == null)
                return KeepsTheWayOut(mission, unit, committed, nowUT, source as StationReadings);
            if (!TurnsWithStations(unit) || !(nowUT > 0.0) || unit.EarlierRun != null)
                return unit;
            string flight = RowsKey(mission, unit, committed);
            StationLaunchCommitment.LoopRun last = StationLaunchCommitment.RunOf(mission.Id, flight);
            var now = new StationLaunchCommitment.LoopRun
            {
                Flight = flight, Unit = unit, OwnClock = unit, Stations = ReadStations(unit, source), By = source as StationReadings,
            };
            if (TryGetRunUnderWay(unit, nowUT, out double launchUT, out _) && TryGetWayUnderWay(unit, nowUT, out WayUnderWay way))
            {
                bool FliesIt(StationLaunchCommitment.LoopRun run, out double overUT)
                {
                    overUT = double.NaN;
                    return run != null && TryGetRunUnderWay(run.Unit, nowUT, out double leftUT, out overUT)
                        && Math.Abs(leftUT - launchUT) <= SameLaunchSeconds;
                }
                // What the ship set off by on an earlier way, or an earlier ship, is over with.
                bool sameWay = last?.LeftBy != null && Math.Abs(last.WayFromUT - way.FromUT) <= SameLaunchSeconds;
                StationLaunchCommitment.LoopRun left = sameWay ? last.LeftBy : null;
                if (!FliesIt(left, out double untilUT))
                {
                    sameWay = false;
                    left = FliesIt(last, out untilUT) ? last : null;
                    if (left != null)
                        left.LeftBy = null;
                }
                now.LeftBy = left;
                now.WayFromUT = way.FromUT;
                bool kept = sameWay && last.Finishing != null;
                if (left != null && (kept || !SameWayAlike(left.Unit, unit, way, nowUT)))
                {
                    untilUT = kept ? last.Finishing.UntilUT
                        : Math.Min(Math.Min(untilUT, way.DocksUT), GhostPlaybackLogic.NextLoopLaunchUT(unit, nowUT));
                    now.Finishing = MarkStations(
                        new GhostPlaybackLogic.EarlierLoopRun(left.Unit.At(nowUT), untilUT, untilUT), mission, source, left.Stations, double.NaN);
                    if (!kept)
                        ParsekLog.Info("Mission",
                            $"MissionLoopUnit: mission='{mission.Name}' a station moved while its ship is on its way: the ship launched at " +
                            $"{launchUT.ToString("F1", CultureInfo.InvariantCulture)} flies on as it left, until " +
                            untilUT.ToString("F1", CultureInfo.InvariantCulture));
                }
            }
            StationLaunchCommitment.KeepRun(mission.Id, now);
            return now.Finishing != null ? unit.WithShipOnItsWay(now.Finishing) : unit;
        }

        /// <summary>
        /// The same for a route that leaves a station for another planet: its launch and its whole way there are read off that
        /// station, so a move of it would carry a ship along that left weeks before. From its undock on the ship is drawn as it
        /// left, to the end of its run. A station it is still to dock with is followed as it is now, since the ship is aimed at
        /// it on the way: where one of those has moved too, the ship is drawn by this unit.
        /// </summary>
        private static GhostPlaybackLogic.LoopUnit KeepsTheWayOut(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> committed, double nowUT, StationReadings by)
        {
            string flight = RowsKey(mission, unit, committed);
            StationLaunchCommitment.LoopRun last = StationLaunchCommitment.RunOf(mission.Id, flight);
            var now = new StationLaunchCommitment.LoopRun { Flight = flight, Unit = unit, OwnClock = unit, By = by };
            GhostPlaybackLogic.LoopUnit read = unit;
            double windowSeconds = WindowSeconds(unit);
            double launchUT = double.NaN, untilUT = double.NaN;
            // The ship in the air by both, which left the station before now and comes to the same stations.
            bool FliesIt(StationLaunchCommitment.LoopRun run)
                => run?.Unit.MoonLaunch?.Station != null
                    && TryGetRunUnderWay(run.Unit, nowUT, out launchUT, out untilUT, out double recordedUT)
                    && TryGetRunUnderWay(read, nowUT, out double readUT, out _)
                    && Math.Abs(launchUT - readUT) < 0.5 * windowSeconds
                    && recordedUT > run.Unit.MoonLaunch.Station.UndockUT
                    && SameArrivalStation(run.Unit, read);
            // What an earlier ship left by is over with.
            bool sameShip = FliesIt(last?.LeftBy) && Math.Abs(launchUT - last.WayFromUT) <= SameLaunchSeconds;
            StationLaunchCommitment.LoopRun left = sameShip ? last.LeftBy : last;
            if (sameShip || FliesIt(left))
            {
                now.LeftBy = left;
                now.WayFromUT = launchUT;
                left.LeftBy = null;
                if (!SameStartStation(left.Unit, unit))
                {
                    now.Finishing = new GhostPlaybackLogic.EarlierLoopRun(left.Unit, untilUT, untilUT);
                    if (!sameShip || last.Finishing == null)
                        ParsekLog.Info("Mission",
                            $"MissionLoopUnit: mission='{mission.Name}' the station it left was moved while its ship is on its way: the ship " +
                            $"launched at {launchUT.ToString("F1", CultureInfo.InvariantCulture)} flies on as it left, until " +
                            untilUT.ToString("F1", CultureInfo.InvariantCulture));
                }
            }
            StationLaunchCommitment.KeepRun(mission.Id, now);
            return now.Finishing != null ? unit.WithShipOnItsWay(now.Finishing) : unit;
        }

        // Both leave the same station on the same orbit at the same time of its lap.
        private static bool SameStartStation(in GhostPlaybackLogic.LoopUnit a, in GhostPlaybackLogic.LoopUnit b)
        {
            Parsek.Reaim.LaunchStation x = a.MoonLaunch?.Station, y = b.MoonLaunch?.Station;
            return x == null || y == null ? x == y
                : x.Pid == y.Pid && Parsek.Reaim.StationLap.Same(x.Lap, y.Lap) && Math.Abs(x.LateSeconds - y.LateSeconds) <= SameLaunchSeconds;
        }

        // The way of a ship from one stop to the next: the recorded instant it left at, and when it did and docks next on the
        // launch in the air. Its first way from the ground begins with the launch and has neither of the two.
        private struct WayUnderWay
        {
            public double LeftUT, FromUT, DocksUT;
        }

        // The run ends within this of its last undock: the ship leaves on no way.
        private const double EndsAtItsUndockSeconds = 1.0;

        private static double[] StopUTsOf(MissionTrip trip, double spanEndUT)
            => trip == null ? null : new[] { trip.StartUndockUT }.Concat(trip.Stops.SelectMany(s => new[]
                { s.DockUT, s.UndockUT > spanEndUT - EndsAtItsUndockSeconds ? double.NaN : s.UndockUT })).ToArray();

        // False while the ship is docked, or has not left its first station yet: nothing is on its way then.
        private static bool TryGetWayUnderWay(in GhostPlaybackLogic.LoopUnit unit, double nowUT, out WayUnderWay way)
        {
            way = new WayUnderWay { LeftUT = double.NegativeInfinity, DocksUT = double.PositiveInfinity };
            MissionRelaunchSchedule schedule = unit.RelaunchSchedule;
            double[] stops = schedule?.StopUTs;
            if (stops == null || !schedule.TryResolveActiveLaunch(nowUT, out _, out long launch))
                return true;
            if (unit.Launches.TryGetEventUT(launch, stops[0], out double leavesUT))
            {
                if (nowUT < leavesUT)
                    return false;
                way.LeftUT = stops[0];
                way.FromUT = leavesUT;
            }
            for (int i = 1; i < stops.Length; i += 2)
            {
                if (!unit.Launches.TryGetEventUT(launch, stops[i], out double docksUT) || nowUT < docksUT)
                {
                    way.DocksUT = docksUT > nowUT ? docksUT : double.PositiveInfinity;
                    return true;
                }
                if (!unit.Launches.TryGetEventUT(launch, stops[i + 1], out leavesUT) || nowUT < leavesUT)
                    return false;
                way.LeftUT = stops[i + 1];
                way.FromUT = leavesUT;
            }
            return true;
        }

        // The same for a way between two docks (some 10 m): one that is kept ends at the real station all the same.
        private const double SameWayRadians = 1e-5;

        // Whether the ship is drawn on the same way by both. After its first dock a path turns with the station it left alone; the
        // station it comes to is met by the approach, whatever it reads.
        private static bool SameWayAlike(
            in GhostPlaybackLogic.LoopUnit left, in GhostPlaybackLogic.LoopUnit unit, in WayUnderWay way, double nowUT)
        {
            TurnedAfterDock was = left.RelaunchSchedule?.LadderAfterDock, now = unit.RelaunchSchedule?.LadderAfterDock;
            if (was == null || now == null)
                return was == now && SameTurnAt(left, unit, nowUT);
            bool turned = left.Launches.TurnsItsPathAt(nowUT);
            return turned == unit.Launches.TurnsItsPathAt(nowUT)
                && (!turned || TurnedAfterDock.LeavesAlike(was, now, way.LeftUT, way.FromUT, SameWayRadians));
        }

        // The window of the launch of `was` at launchUT, whose own path may have left days before or after it.
        private static double WindowOfLaunchUT(in GhostPlaybackLogic.LoopUnit was, double launchUT)
            => WindowStartUT(was) + Math.Round((launchUT - was.PhaseAnchorUT) / was.CadenceSeconds) * was.CadenceSeconds;

        // From when the recorded flight's ship of `unit` leaves after its launch at launchUT on the clock of `was`, which had other
        // ships in the windows between: half a window before its own next one, as its own path may leave early. NegativeInfinity
        // where nothing holds it.
        private static double FromItsOwnWindowAfter(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, in GhostPlaybackLogic.LoopUnit was, double launchUT)
        {
            int windows = WindowsPerLaunch(unit);
            if (windows <= 1 || WindowsPerLaunch(was) <= 1 || double.IsNaN(launchUT) || LaunchSettings.For(mission).ShipsFollowTheFirst)
                return double.NegativeInfinity;
            return WindowOfLaunchUT(was, launchUT) + (windows - 0.5) * (unit.CadenceSeconds / windows)
                - (WindowStartUT(unit) - unit.PhaseAnchorUT);
        }

        // One of several ships of a flight leaves again at its own next window, the one its launch at launchUT is
        // followed by: the windows between are the other ships'. Half a window before it, as its own path may leave early.
        // Where a ship waits docked for a moon that may be for longer than a window is long, so its departures say which is which.
        private static double FromItsNextOwnWindow(
            in GhostPlaybackLogic.LoopUnit unit, in GhostPlaybackLogic.LoopUnit flying, double nowUT, double launchUT, double overUT)
        {
            int windows = WindowsPerLaunch(unit);
            if (windows <= 1 || double.IsNaN(launchUT))
                return overUT;
            double window = unit.CadenceSeconds / windows, startUT = WindowStartUT(unit);
            return startUT + (Math.Round((WindowOfRunUT(flying, nowUT, launchUT) - startUT) / unit.CadenceSeconds) + 1.0) * unit.CadenceSeconds
                - 0.5 * window;
        }

        // Which window the run in the air at nowUT, launched at launchUT, flies, as WindowStartUT counts them.
        private static double WindowOfRunUT(in GhostPlaybackLogic.LoopUnit unit, double nowUT, double launchUT)
            => WaitsForAMoon(unit) && unit.Launches.TryGetActive(nowUT, out long launch) ? WindowStartUT(unit) + launch * unit.CadenceSeconds : launchUT;

        private static bool WaitsForAMoon(in GhostPlaybackLogic.LoopUnit unit) => unit.MoonLaunch?.Climb?.Moon != null;

        /// <summary>A supply route whose loop starts over at the launches of <paramref name="unit"/> leaves in the same windows: a start at
        /// that date alone would leave out the first ones, whose own wait is shorter than the longest one.</summary>
        internal static void CountOnFromItsFirstWindow(string missionId, in GhostPlaybackLogic.LoopUnit unit)
        {
            if (WaitsForAMoon(unit))
                StationLaunchCommitment.KeepWindows(
                    missionId, StationLaunchCommitment.NextFlight, new KeptWindows { Count = WindowsPerLaunch(unit), FirstDepartureUT = WindowStartUT(unit) }, 0.0);
        }

        // The first window of a ship that leaves from then on: fromUT is what FromItsNextOwnWindow said.
        private static double ItsOwnWindowAfter(in GhostPlaybackLogic.LoopUnit ownClock, double fromUT, double stepSeconds)
            => WindowStartUT(ownClock) + Math.Ceiling((fromUT - WindowStartUT(ownClock)) / stepSeconds) * stepSeconds;

        private static bool SameStations(uint[] a, uint[] b)
            => (a == null && b == null) || (a != null && b != null && a.SequenceEqual(b));

        // A flight between planets that leaves a real station or arrives at one, each window timed to it.
        private static bool MeetsAStationInItsWindows(in GhostPlaybackLogic.LoopUnit unit)
            => unit.ReaimPlan?.ArrivesAtStations == true || unit.MoonLaunch?.Station != null;

        // Both arrive at the same station on the same orbit at the same time of its lap, or at none.
        private static bool SameArrivalStation(in GhostPlaybackLogic.LoopUnit a, in GhostPlaybackLogic.LoopUnit b)
            => (a.ReaimPlan?.ArrivalStationPid ?? 0u) == (b.ReaimPlan?.ArrivalStationPid ?? 0u)
                && Parsek.Reaim.StationLap.Same(a.ReaimPlan?.ArrivalLap, b.ReaimPlan?.ArrivalLap)
                && Math.Abs((a.ReaimPlan?.ArrivalStationLateSeconds ?? 0.0) - (b.ReaimPlan?.ArrivalStationLateSeconds ?? 0.0)) <= SameLaunchSeconds
                && Parsek.Reaim.StationMetNext.Same(a.ReaimPlan?.NextStation, b.ReaimPlan?.NextStation, SameLaunchSeconds)
                && SameMoonStations(a.ReaimPlan?.MoonStations, b.ReaimPlan?.MoonStations);

        private static bool SameMoonStations(Parsek.Reaim.StationMetNext[] a, Parsek.Reaim.StationMetNext[] b)
        {
            if (a?.Length != b?.Length)
                return false;
            for (int i = 0; a != null && i < a.Length; i++)
                if (!Parsek.Reaim.StationMetNext.Same(a[i], b[i], SameLaunchSeconds))
                    return false;
            return true;
        }

        // Past this a ship stands somewhere else by the clock of another build (some 200 m in a low orbit round Kerbin).
        private const double SameClockAtSeconds = 0.1;

        // The run in the air now is on the same launch by both builds and as far on, or none is by either: nothing to finish.
        private static bool SameRunAt(in GhostPlaybackLogic.LoopUnit flying, in GhostPlaybackLogic.LoopUnit unit, double nowUT)
        {
            bool flew = TryGetRunUnderWay(flying, nowUT, out double launchUT, out _, out double wasAtUT);
            bool flies = TryGetRunUnderWay(unit, nowUT, out double nextUT, out _, out double isAtUT);
            return flew == flies && (!flew || (Math.Abs(launchUT - nextUT) <= SameLaunchSeconds && Math.Abs(wasAtUT - isAtUT) <= SameClockAtSeconds));
        }

        // Past this one path read twice is another one (radians, some 300 m in a low orbit round Kerbin).
        private const double SameTurnRadians = 3e-4;

        // The run in the air is turned alike by both builds: a path that goes with its stations is read off their orbits,
        // so one that was pushed since would carry a ship along that is on its way already.
        private static bool SameTurnAt(in GhostPlaybackLogic.LoopUnit flying, in GhostPlaybackLogic.LoopUnit unit, double nowUT)
        {
            if (!MissionRelaunchSchedule.AimsAlike(flying.RelaunchSchedule, unit.RelaunchSchedule, nowUT, SameClockAtSeconds, SameWayRadians))
                return false;
            if (!TurnsWithStations(flying) || !TurnsWithStations(unit) || !TryGetRunUnderWay(flying, nowUT, out double launchUT, out _))
                return true;
            // Docked, it is at the real station and leaves with it as it is then, while it still comes to its next docks so. A
            // station read as recorded is no real one.
            if (TurnedWithStations(flying) != null && TurnedWithStations(unit) != null && !MeetsAsRecorded(flying) && !MeetsAsRecorded(unit)
                && !TryGetWayUnderWay(unit, nowUT, out _) && MeetsDocksAhead(unit, nowUT))
                return true;
            double offsetSeconds = launchUT - flying.SpanStartUT;
            TurnedStationsLaunch flew = TurnedWithStations(flying), flies = TurnedWithStations(unit);
            return flew != null && flies != null ? TurnedStationsLaunch.TurnAlike(flew, flies, offsetSeconds, SameTurnRadians)
                : flew == null && flies == null && MoonTurn.TurnAlike(MoonOf(flying), MoonOf(unit), offsetSeconds, SameTurnRadians);
        }

        private static bool MeetsAsRecorded(in GhostPlaybackLogic.LoopUnit unit)
        {
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (plan.AsRecorded)
                    return true;
            return false;
        }

        // Whether the run in the air is on time, by today's orbits, at every station it has not docked with yet.
        private static bool MeetsDocksAhead(in GhostPlaybackLogic.LoopUnit unit, double nowUT)
        {
            if (!unit.Launches.TryGetActive(nowUT, out long launch))
                return false;
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (unit.Launches.TryGetEventUT(launch, plan.DockUT, out double docksUT) && docksUT > nowUT
                    && !unit.Launches.TryGetActiveStationLeftover(nowUT, plan.LaterDock, out _, out _))
                    return false;
            return true;
        }

        // How far (metres) a station may be from the place a ship left for and still be docked with: up to here the ship's last
        // minutes take it there, at no more than about the speed of a low orbit. Past it a looped ship flies on to that place, and
        // the ship of a route goes over to the station as it docks.
        private const double StationWithinReachMeters = 50e3;

        // The ship is docked with a real station that `unit` flies as recorded: it would be at a copy of it at once.
        private static bool LeavesItsDock(in GhostPlaybackLogic.LoopUnit flying, in GhostPlaybackLogic.LoopUnit unit, double nowUT)
        {
            if (!TryGetRunUnderWay(flying, nowUT, out _, out _, out double recordedUT))
                return false;
            LoopStationApproachPlan at = LastDockBefore(flying, recordedUT);
            if (at == null || at.AsRecorded)
                return false;
            return SameDockOf(unit, at)?.AsRecorded == true;
        }

        // A path aimed once, for the launch, leads to where the station was then: nothing aims the last coast at the real one, as
        // between planets and on a tour. True when the ship is still to dock with one that has left its place since. Where the loop
        // as built now docks with a copy of the station, the same launch flies on to that copy, and there is nothing to finish.
        // A tour, and a flight to another planet that stops near home, goes over to the station before the dock: where it is while the
        // ship is there counts (at the end of the run, years later, a nudged station may be anywhere on its orbit).
        private static bool LeftBehindByAStation(
            in GhostPlaybackLogic.LoopUnit flying, in GhostPlaybackLogic.LoopUnit unit,
            Dictionary<uint, StationLiveOrbit> was, Dictionary<uint, StationLiveOrbit> now, double nowUT)
        {
            if (was == null || now == null || !TryGetRunUnderWay(flying, nowUT, out _, out double untilUT, out double recordedUT))
                return false;
            for (LoopStationApproachPlan plan = flying.StationApproach; plan != null; plan = plan.Next)
                if (!plan.AsRecorded && plan.Coast == null && plan.DockUT > recordedUT
                    && was.TryGetValue(plan.StationPid, out StationLiveOrbit then) && now.TryGetValue(plan.StationPid, out StationLiveOrbit at)
                    && HasLeftItsPlace(then, at, GoesOverBeforeItDocks(unit) ? AtStationUntilUT(flying, plan, nowUT, untilUT) : untilUT)
                    && SameDockOf(unit, plan)?.AsRecorded != true)
                    return true;
            return false;
        }

        // The run being finished is drawn by its stations as they are now, not as they were at its launch: one
        // that was moved since is no place to dock at, and the ship flies on to the recorded one. A ship that has docked is at the
        // real one, wherever a push takes it: it leaves with it, and no copy of the station takes its place.
        private static GhostPlaybackLogic.EarlierLoopRun MarkStations(
            GhostPlaybackLogic.EarlierLoopRun run, Mission mission, IStationGeometrySource source,
            Dictionary<uint, StationLiveOrbit> timedBy, double nowUT)
        {
            if (run?.Unit.StationApproach == null)
                return run;
            if (!(nowUT > 0.0) || !TryGetRunUnderWay(run.Unit, nowUT, out _, out _, out double recordedUT))
                recordedUT = double.NegativeInfinity;
            LoopStationApproachPlan marked = LoopStationApproachPlan.Marked(run.Unit.StationApproach,
                plan => StationLockMemo.IsReadAsRecorded(mission.Id, plan.StationPid, plan.StationGuid, source)
                    || (recordedUT >= plan.DockUT ? plan.AsRecorded
                        : source != null && timedBy != null && timedBy.TryGetValue(plan.StationPid, out StationLiveOrbit was)
                        && HasLeftItsPlace(was, source.ReadStationOrbit(plan.StationPid, plan.StationGuid),
                            GoesOverBeforeItDocks(run.Unit) ? AtStationUntilUT(run.Unit, plan, nowUT, run.UntilUT) : LeavesStationUT(run, plan))));
            return ReferenceEquals(marked, run.Unit.StationApproach) ? run
                : new GhostPlaybackLogic.EarlierLoopRun(WithDocksMarked(run.Unit, marked, mission), run.UntilUT, run.LaunchesFromUT);
        }

        private static GhostPlaybackLogic.LoopUnit WithDocksMarked(in GhostPlaybackLogic.LoopUnit unit, LoopStationApproachPlan marked, Mission mission)
        {
            GhostPlaybackLogic.LoopUnit with = unit.WithStationApproach(marked);
            // The ship of a route is at the real station from the dock on, wherever that is.
            if (mission.IsRouteOwned)
                return with;
            uint[] stations = StationsMetAsRecorded(marked, unit.StationsAsRecorded, out uint[] atOneDock);
            return with.WithVesselsAsRecorded(stations, unit.OwnShips, atOneDock);
        }

        // The stations a run meets only as recorded: no ghost of it is drawn beside the real one. One it had so before, that it can
        // dock with again, is not. One that it docks with twice, and only once as recorded, is in `atOneDock` instead.
        private static uint[] StationsMetAsRecorded(LoopStationApproachPlan plans, uint[] had, out uint[] atOneDock)
        {
            var pids = new SortedSet<uint>(had ?? Array.Empty<uint>());
            var recorded = new SortedSet<uint>();
            var real = new SortedSet<uint>();
            for (LoopStationApproachPlan plan = plans; plan != null; plan = plan.Next)
                (plan.AsRecorded ? recorded : real).Add(plan.StationPid);
            pids.UnionWith(recorded);
            pids.ExceptWith(real);
            recorded.IntersectWith(real);
            atOneDock = recorded.Count == 0 ? null : recorded.ToArray();
            return pids.Count == 0 ? null : pids.ToArray();
        }

        private static bool GoesOverBeforeItDocks(in GhostPlaybackLogic.LoopUnit unit)
            => unit.RelaunchSchedule?.IsATour == true || MeetsAStationInItsWindows(unit);

        // When the ship on its way now is at the station of `plan` for the last time: as it undocks again, for it leaves on the path of
        // its launch and would jump there from a station that has drifted off, or as it docks where its flight ends there. The launches
        // of a tour have no moment for either (TryGetEventUT), so its replay is asked.
        private static double AtStationUntilUT(in GhostPlaybackLogic.LoopUnit flying, LoopStationApproachPlan plan, double nowUT, double untilUT)
            => flying.Launches.TryGetActive(nowUT, out long launch)
                && GhostPlaybackLogic.TryResolveLiveUTOfLaunch(
                    flying, launch, plan.DockedHoldNextIndex >= 0 ? plan.DockedHoldEndUT : plan.DockUT, out double atUT) ? atUT : untilUT;

        // When the ship of the run undocks from the station of `plan` again, or the run is over.
        private static double LeavesStationUT(GhostPlaybackLogic.EarlierLoopRun run, LoopStationApproachPlan plan)
            => run.Unit.Launches.TryGetActive(run.UntilUT - SameLaunchSeconds, out long launch)
                && run.Unit.Launches.TryGetEventUT(launch, plan.DockedHoldEndUT, out double leavesUT)
                ? Math.Min(leavesUT, run.UntilUT) : run.UntilUT;

        private static Dictionary<uint, StationLiveOrbit> ReadStations(in GhostPlaybackLogic.LoopUnit unit, IStationGeometrySource source)
        {
            Dictionary<uint, StationLiveOrbit> stations = null;
            for (LoopStationApproachPlan plan = source == null ? null : unit.StationApproach; plan != null; plan = plan.Next)
                (stations = stations ?? new Dictionary<uint, StationLiveOrbit>())[plan.StationPid] = source.ReadStationOrbit(plan.StationPid, plan.StationGuid);
            return stations;
        }

        /// <summary>Whether a station read twice is somewhere else at <paramref name="atUT"/> by the second reading. Pure.</summary>
        internal static bool HasLeftItsPlace(in StationLiveOrbit was, in StationLiveOrbit now, double atUT)
            => was.Found && !was.OnSurface && now.Found
                && (now.OnSurface || now.Elements.bodyName != was.Elements.bodyName
                    || (TryPlaceAt(was, atUT, out Vector3d before) && TryPlaceAt(now, atUT, out Vector3d after)
                        && (after - before).magnitude > StationWithinReachMeters));

        private static bool TryPlaceAt(in StationLiveOrbit station, double ut, out Vector3d position)
        {
            position = default;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    station.Elements, station.BodyGravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit))
                return false;
            orbit.GetStateAtUT(ut, out position, out _);
            return true;
        }

        // The builder's one question to the ghost clock about a run in the air.
        private static bool TryGetRunUnderWay(
            in GhostPlaybackLogic.LoopUnit unit, double atUT, out double launchUT, out double endUT)
            => TryGetRunUnderWay(unit, atUT, out launchUT, out endUT, out _);

        private static bool TryGetRunUnderWay(
            in GhostPlaybackLogic.LoopUnit unit, double atUT, out double launchUT, out double endUT, out double recordedUT)
            => GhostPlaybackLogic.TryGetRunUnderWay(unit, atUT, out launchUT, out endUT, out recordedUT);

        // The game's clock as the unit's destination station is read with it (a build is handed none); NaN when
        // that station cannot be read.
        private static double ReadClock(in GhostPlaybackLogic.LoopUnit unit, IStationGeometrySource source)
        {
            uint atTheWindows = unit.ReaimPlan?.MoonStations?[0].Pid ?? unit.ReaimPlan?.ArrivalStationPid ?? 0u;
            if (source != null && (atTheWindows != 0u || unit.MoonLaunch?.Station != null))
                return source.ReadStationOrbit(atTheWindows != 0u ? atTheWindows : unit.MoonLaunch.Station.Pid, null).ReadUT;
            LoopStationApproachPlan plan = unit.StationApproach;
            while (plan != null && plan.IsStartDock)
                plan = plan.Next;
            // A flight that meets no station after the one it leaves has none to read it with.
            return source == null ? double.NaN
                : plan != null ? source.ReadStationOrbit(plan.StationPid, plan.StationGuid).ReadUT
                : source is ILaunchClock clock ? clock.NowUT : double.NaN;
        }

        // What makes a loop's next build the same flight: the player's settings, and which part of which
        // recording is drawn. A list that moved under the kept unit makes its indices another flight's.
        private static string FlightKey(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> committed)
        {
            var ic = CultureInfo.InvariantCulture;
            return mission.LoopAnchorUT.ToString("R", ic)
                // Of a flight that waits docked for a moon the interval picks among its windows, and moves none of them.
                + (WaitsForAMoon(unit) ? "" : "|" + mission.LoopTimeUnit + "|" + mission.LoopIntervalSeconds.ToString("R", ic)) + RowsKey(mission, unit, committed);
        }

        private static string RowsKey(Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> committed)
        {
            var sb = new StringBuilder();
            var ic = CultureInfo.InvariantCulture;
            // The rows of a further ship follow the committed list: a recording merged since moves them all alike, which
            // makes it no other flight.
            int from = ShipRowId.ShipOf(mission.Id) > 0 ? unit.OwnerIndex : 0;
            foreach (int i in unit.MemberIndices)
                sb.Append('|').Append(i - from).Append(':').Append(committed[i].RecordingId)
                    .Append(':').Append(unit.MemberStartUT(i, double.NaN).ToString("R", ic))
                    .Append(':').Append(unit.MemberEndUT(i, double.NaN).ToString("R", ic));
            return sb.ToString();
        }

        // The run under way is worked out again at every build: its launches are kept as a loop's always were.
        private static void KeepLaunchesOf(Mission mission, in GhostPlaybackLogic.LoopUnit earlier)
        {
            if (earlier.RelaunchSchedule?.IsStationLocked == true)
                StationLaunchCommitment.Publish(
                    LaunchesKeyOf(mission, true), earlier.RelaunchSchedule.MinSpacingSeconds,
                    earlier.RelaunchSchedule.ResolvedStationLaunches);
        }

        // The two clocks of a loop keep their launches apart (StationLaunchCommitment).
        private static string LaunchesKeyOf(Mission mission, bool earlierRules)
            => earlierRules ? StationLaunchCommitment.EarlierRulesKey(mission.Id) : mission.Id;

        /// <summary>Test-only: every unit keeps the pad snap's whole-day windows and turns nothing in place,
        /// as a unit with no room for the true windows does (<see cref="TryFlyTrueWindows"/>).</summary>
        internal static bool KeepsWholeDaysForTesting;

        /// <summary>Test-only: <see cref="TryBuildLoopUnitForSelection"/> on the earlier rules alone, the
        /// clock a run under way at the hand-over is finished on: those of 1.0.5, or of 1.0.6.</summary>
        internal static bool TryBuildEarlierLoopUnitForTesting(
            Mission mission, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> committed,
            double autoLoopIntervalSeconds, IBodyInfo bodyInfo, TransitedBodyRotationMode transitedBodyRotationMode,
            bool forceFaithful, out GhostPlaybackLogic.LoopUnit unit, bool of106 = false)
            => TryBuildMissionUnit(
                mission, trees, committed, MissionMemberWindows.BuildIndexById(committed), autoLoopIntervalSeconds,
                bodyInfo, transitedBodyRotationMode, forceFaithful, null, null, null, (of106 ? default(UnitTiming).AsOf106() : UnitTiming.Earlier()).AsTrial(), out unit, out _);

        // The loop was on, and its flight over, before today's timing began: it can have launched on another
        // clock. A loop switched on since carries the switch-on itself.
        private static bool RanBefore(Mission mission, in GhostPlaybackLogic.LoopUnit unit, double fromUT)
            => fromUT > unit.SpanEndUT
                && !(fromUT <= mission.LoopAnchorUT);

        /// <summary>True for a unit whose launches today's rules time differently from the earlier ones: a
        /// flight between planets or past several of them, one that turns to a planet's moon, one that meets a
        /// base, a loop its stations time, one that leaves laps out
        /// before it lands, and one whose changed laps are followed by a landing. Every other unit keeps the one clock it has always had. Pure.</summary>
        private static bool TimingRulesMatter(in GhostPlaybackLogic.LoopUnit unit)
            => unit.ReaimPlan.HasValue || unit.DrawsEachLaunch || TurnsToMoon(unit) || unit.LeavesOutBases
                || unit.LapsLeftOutSeconds > 0.0 || IsTimedByItsStations(unit) || IsTimedForItsLanding(unit);

        // Its run waits before the way down, or flies its recorded laps alone; the earlier rules do neither.
        private static bool IsTimedForItsLanding(in GhostPlaybackLogic.LoopUnit unit)
            => unit.RelaunchSchedule != null
                && (unit.RelaunchSchedule.Landing != null || unit.RelaunchSchedule.KeepsLapsForItsLanding);

        // It turns onto its landing place where the flight waited at the edge until 1.0.6: one that passes a moon on the way in,
        // or lands or stays in orbit with a probe or stage that kept it from turning then.
        private static bool TurnsItsLandingSince107(in GhostPlaybackLogic.LoopUnit unit)
            => unit.ReaimPlan?.PassedMoons != null || unit.ReaimPlan?.LandsWithItsProbes == true;

        // Its launches are not evenly spaced, so one equal launch and spacing never makes it another clock's equal.
        private static bool IsTimedByItsStations(in GhostPlaybackLogic.LoopUnit unit)
            => unit.RelaunchSchedule?.IsLoopChain == true;

        // Both launch when their stations are back at their recorded places, or both turn the path with them, and wait for as many docks:
        // 1.0.6 did not time one back at the same station after a trip to a moon.
        private static bool SameTiming(in GhostPlaybackLogic.LoopUnit a, in GhostPlaybackLogic.LoopUnit b)
            => IsTimedByItsStations(a) == IsTimedByItsStations(b) && TurnsWithStations(a) == TurnsWithStations(b)
                && MeetsTheSameDocks(a, b) && WaitsAfterItsStations(a) == WaitsAfterItsStations(b);

        // 1.0.6 let no landing after two stations wait for its place.
        private static bool WaitsAfterItsStations(in GhostPlaybackLogic.LoopUnit unit) => unit.RelaunchSchedule?.LandsAfterItsStations == true;

        // The recordings of a flight whose ships part (LoopUnit.Parted) go to the same ship by both.
        private static bool FliesTheSameShips(in GhostPlaybackLogic.LoopUnit a, in GhostPlaybackLogic.LoopUnit b)
        {
            if (a.Parted.Count != b.Parted.Count)
                return false;
            for (int i = 0; i < a.Parted.Count; i++)
                if (!new HashSet<int>(a.Parted[i].MemberIndices).SetEquals(b.Parted[i].MemberIndices))
                    return false;
            return true;
        }

        // On a flight to a moon: the laps there and on the way home are those that the docks it is timed to need.
        private static bool MeetsTheSameDocks(in GhostPlaybackLogic.LoopUnit a, in GhostPlaybackLogic.LoopUnit b)
        {
            var one = a.RelaunchSchedule?.LadderGrid as MoonMeeting;
            var other = b.RelaunchSchedule?.LadderGrid as MoonMeeting;
            return (one?.LaterDocks ?? 0) == (other?.LaterDocks ?? 0) && one?.DocksAt == other?.DocksAt;
        }

        private static TurnedStationsLaunch TurnedWithStations(in GhostPlaybackLogic.LoopUnit unit)
            => unit.RelaunchSchedule?.LadderGrid as TurnedStationsLaunch;

        // Whether the path of its launches, or the part of it at a moon, goes with the stations it meets.
        private static bool TurnsWithStations(in GhostPlaybackLogic.LoopUnit unit)
            => TurnedWithStations(unit) != null || unit.RelaunchSchedule?.LadderAfterDock != null || MoonOf(unit)?.MeetsStations == true;

        private static MoonTurn MoonOf(in GhostPlaybackLogic.LoopUnit unit)
            => unit.RelaunchSchedule?.LadderGrid as MoonTurn ?? (unit.RelaunchSchedule?.LadderGrid as LowOrbitMeeting)?.Moon;

        private static bool TurnsToMoon(in GhostPlaybackLogic.LoopUnit unit) => MoonOf(unit) != null;

        private static bool IsClock(in GhostPlaybackLogic.LoopUnit unit, double cadenceSeconds, double anchorUT)
            => Math.Abs(unit.CadenceSeconds - cadenceSeconds) <= SameClockSeconds
                && Math.Abs(unit.PhaseAnchorUT - anchorUT) <= SameClockSeconds;

        // The same launches flown the same way: on one lattice a window that turns to the planet still leaves
        // the pad hours from the untimed one, and a run under way would start over.
        private static bool FliesAlike(in GhostPlaybackLogic.LoopUnit unit, in GhostPlaybackLogic.LoopUnit earlier)
            => IsClock(unit, earlier.CadenceSeconds, earlier.PhaseAnchorUT)
                && unit.ArrivalTurnSource == null && unit.MoonLaunch == null && unit.PathClock == null && !unit.DrawsEachLaunch && !TurnsToMoon(unit)
                && !IsTimedByItsStations(unit) && !IsTimedForItsLanding(unit) && !(unit.LapsLeftOutSeconds > 0.0)
                && !TurnsItsLandingSince107(unit) && unit.ReaimPlan?.KeptLeg == null
                && unit.LaunchHoldEngaged == earlier.LaunchHoldEngaged
                && unit.HasDescentTrigger == earlier.HasDescentTrigger
                && Math.Abs(unit.ArrivalHoldSeconds - earlier.ArrivalHoldSeconds) <= SameClockSeconds
                && Math.Abs(unit.SpanEndUT - earlier.SpanEndUT) <= SameClockSeconds;

        // The spacing of the windows a unit may launch in: a run longer than one flies only every second or
        // third of them.
        private static double WindowSeconds(in GhostPlaybackLogic.LoopUnit unit)
        {
            double synodic = unit.ReaimSchedule.HasValue ? unit.ReaimSchedule.Value.SynodicPeriodSeconds : double.NaN;
            return synodic > 0.0 && synodic < unit.CadenceSeconds ? synodic : unit.CadenceSeconds;
        }

        // How far apart a launch of each clock may be and still be the same window's: half a window. A flight that
        // now leaves whole turns round the Sun out has windows of its own, so none of them is an earlier one's.
        private static double SameWindowSeconds(in GhostPlaybackLogic.LoopUnit unit, in GhostPlaybackLogic.LoopUnit earlier)
            => unit.ReaimPlan?.KeptLeg?.LeftOutSeconds > 0.0
                ? 0.0
                : 0.5 * Math.Min(WindowSeconds(unit), WindowSeconds(earlier));

        // Half a window clear of the last earlier launch: the two clocks name the same window up to days
        // apart, and a window that has flown must not fly again.
        private static double LaunchesFrom(double untilUT, double lastLaunchUT, double nearSeconds)
            => double.IsNaN(lastLaunchUT) ? untilUT : Math.Max(untilUT, lastLaunchUT + nearSeconds);

        // What the hand-over reads, folded only where a loop ran before it, so every other mission keeps
        // its signature byte-identical.
        private static void AppendTimingStart(StringBuilder sb, Mission m)
        {
            if (!double.IsNaN(m.RouteShipsFromUT))
                sb.Append("SU:").Append(m.RouteShipsFromUT.ToString("R", CultureInfo.InvariantCulture)).Append('|');
            var ic = CultureInfo.InvariantCulture;
            if (m.IsRouteOwned && double.IsNaN(m.LoopRules107FromUT))
                sb.Append("R7:none|");
            if (m.AwaitsRunOf106.Launches?.IsWorkingOutAfter(m.AwaitsRunOf106.UntilUT) == false)
                sb.Append("R7:known|");
            if (m.AwaitsSavedRun.Launches?.IsWorkingOutAfter(m.AwaitsSavedRun.UntilUT) == false)
                sb.Append("SR:known|");
            if (m.LoopRules107FromUT > m.LoopAnchorUT)
                sb.Append("R7:").Append(m.LoopRules107FromUT.ToString("R", ic)).Append('|');
            if (double.IsNaN(m.LoopTrueWindowsFromUT) || m.LoopTrueWindowsFromUT <= m.LoopAnchorUT)
                return;
            sb.Append("TF:").Append(m.LoopTrueWindowsFromUT.ToString("R", ic));
            if (m.HasEarlierClock)
                sb.Append('/').Append(m.EarlierCadenceSeconds.ToString("R", ic))
                    .Append('/').Append(m.EarlierPhaseAnchorUT.ToString("R", ic));
            sb.Append('|');
        }
    }
}
