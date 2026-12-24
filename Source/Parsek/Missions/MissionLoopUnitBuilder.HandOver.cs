using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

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

        /// <summary>
        /// The one door to <see cref="TryBuildMissionUnit"/>: today's timing, and for a loop that already ran
        /// when that timing began (<see cref="Mission.LoopTrueWindowsFromUT"/> after its first possible
        /// launch) also the run it finishes first (<see cref="GhostPlaybackLogic.LoopUnit.EarlierRun"/>).
        /// Both are worked out from saved data alone, so every scene and the route clock hand over at the
        /// same instant, on every load. When no run is under way the earlier clock's next launch still
        /// flies if today's timing has none near it: a launch the player saw announced is not lost.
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
            bool Build(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
                => TryBuildMissionUnit(
                    mission, trees, committed, indexById, autoLoopIntervalSeconds, bodyInfo,
                    transitedBodyRotationMode, forceFaithful, dockGraph, allMissions, supersedes, timing, out built, out members);
            bool BuildUnseen(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built)
            {
                using (ParsekLog.SuppressScope())
                    return Build(timing.AsTrial(), out built, out _);
            }

            // Which of the builds below is the last one is known only here, so a loop's chain of launches is
            // announced here: one counted from another start would take the kept launches of the last one's place.
            bool Settled(in GhostPlaybackLogic.LoopUnit last)
            {
                last.RelaunchSchedule?.AnnounceLoopChain(mission.Id);
                return true;
            }

            if (!Build(default, out unit, out memberArray))
                return false;
            double fromUT = mission.LoopTrueWindowsFromUT;
            if (!RanBefore(mission, unit, fromUT) || !TimingRulesMatter(unit)
                || (mission.HasEarlierClock && IsClock(unit, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT)))
                return Settled(unit);
            if (!BuildUnseen(UnitTiming.Earlier(), out GhostPlaybackLogic.LoopUnit earlier))
                // The station readings a rebuild is asked by (StationLockMemo) are then those of the refused build.
                return (!IsTimedByItsStations(unit) || Build(default, out unit, out memberArray)) && Settled(unit);
            if (mission.HasEarlierClock && !IsClock(earlier, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT)
                && (!BuildUnseen(UnitTiming.Earlier(reserve: true), out earlier)
                    || !IsClock(earlier, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT)))
                return Settled(unit);
            if (FliesAlike(unit, earlier))
                return Settled(unit);

            bool underWay = GhostPlaybackLogic.TryGetRunUnderWay(
                earlier, fromUT, out double lastLaunchUT, out double untilUT);
            if (!underWay)
                untilUT = fromUT;
            string finishes = underWay ? "run-under-way" : "none";
            double nearSeconds = 0.5 * Math.Min(WindowSeconds(unit), WindowSeconds(earlier));
            double launchesFromUT = LaunchesFrom(untilUT, lastLaunchUT, nearSeconds);
            if (!underWay)
            {
                double announcedUT = GhostPlaybackLogic.NextLoopLaunchUT(earlier, fromUT);
                if (BuildUnseen(UnitTiming.From(launchesFromUT), out GhostPlaybackLogic.LoopUnit next)
                    && GhostPlaybackLogic.NextLoopLaunchUT(next, launchesFromUT) - announcedUT > nearSeconds
                    && GhostPlaybackLogic.TryGetRunUnderWay(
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
            // The run under way is worked out again at every build: its launches are kept as a loop's always were.
            if (earlier.RelaunchSchedule?.IsStationLocked == true)
                StationLaunchCommitment.Publish(
                    LaunchesKeyOf(mission, true), earlier.RelaunchSchedule.MinSpacingSeconds,
                    earlier.RelaunchSchedule.ResolvedStationLaunches);
            return Build(
                UnitTiming.From(launchesFromUT, new GhostPlaybackLogic.EarlierLoopRun(earlier, untilUT, launchesFromUT)),
                out unit, out memberArray) && Settled(unit);
        }

        // The two clocks of a loop keep their launches apart (StationLaunchCommitment).
        private static string LaunchesKeyOf(Mission mission, bool earlierRules)
            => earlierRules ? mission.Id + "|earlier" : mission.Id;

        /// <summary>Test-only: every unit keeps the pad snap's whole-day windows and turns nothing in place,
        /// as a unit with no room for the true windows does (<see cref="TryFlyTrueWindows"/>).</summary>
        internal static bool KeepsWholeDaysForTesting;

        /// <summary>Test-only: <see cref="TryBuildLoopUnitForSelection"/> on the earlier rules alone, the
        /// clock a run under way at the hand-over is finished on.</summary>
        internal static bool TryBuildEarlierLoopUnitForTesting(
            Mission mission, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> committed,
            double autoLoopIntervalSeconds, IBodyInfo bodyInfo, TransitedBodyRotationMode transitedBodyRotationMode,
            bool forceFaithful, out GhostPlaybackLogic.LoopUnit unit)
            => TryBuildMissionUnit(
                mission, trees, committed, MissionMemberWindows.BuildIndexById(committed), autoLoopIntervalSeconds,
                bodyInfo, transitedBodyRotationMode, forceFaithful, null, null, null, UnitTiming.Earlier().AsTrial(), out unit, out _);

        // The loop was on, and its flight over, before today's timing began: it can have launched on another
        // clock. A loop switched on since carries the switch-on itself.
        private static bool RanBefore(Mission mission, in GhostPlaybackLogic.LoopUnit unit, double fromUT)
            => fromUT > unit.SpanEndUT
                && !(fromUT <= mission.LoopAnchorUT);

        /// <summary>True for a unit whose launches today's rules time differently from the earlier ones: a
        /// flight between planets, one that turns to a planet's moon, a loop its stations time, and one whose
        /// changed laps are followed by a landing. Every other unit keeps the one clock it has always had. Pure.</summary>
        private static bool TimingRulesMatter(in GhostPlaybackLogic.LoopUnit unit)
            => unit.ReaimPlan.HasValue || TurnsToMoon(unit) || IsTimedByItsStations(unit) || IsTimedForItsLanding(unit);

        // Its run waits before the way down, or flies its recorded laps alone; the earlier rules do neither.
        private static bool IsTimedForItsLanding(in GhostPlaybackLogic.LoopUnit unit)
            => unit.RelaunchSchedule != null
                && (unit.RelaunchSchedule.Landing != null || unit.RelaunchSchedule.KeepsLapsForItsLanding);

        // Its launches are not evenly spaced, so one equal launch and spacing never makes it another clock's equal.
        private static bool IsTimedByItsStations(in GhostPlaybackLogic.LoopUnit unit)
            => unit.RelaunchSchedule?.IsLoopChain == true;

        private static bool TurnsToMoon(in GhostPlaybackLogic.LoopUnit unit)
            => unit.RelaunchSchedule?.LadderGrid is MoonTurn;

        private static bool IsClock(in GhostPlaybackLogic.LoopUnit unit, double cadenceSeconds, double anchorUT)
            => Math.Abs(unit.CadenceSeconds - cadenceSeconds) <= SameClockSeconds
                && Math.Abs(unit.PhaseAnchorUT - anchorUT) <= SameClockSeconds;

        // The same launches flown the same way: on one lattice a window that turns to the planet still leaves
        // the pad hours from the untimed one, and a run under way would start over.
        private static bool FliesAlike(in GhostPlaybackLogic.LoopUnit unit, in GhostPlaybackLogic.LoopUnit earlier)
            => IsClock(unit, earlier.CadenceSeconds, earlier.PhaseAnchorUT)
                && unit.ArrivalTurnSource == null && unit.MoonLaunch == null && !TurnsToMoon(unit)
                && !IsTimedByItsStations(unit) && !IsTimedForItsLanding(unit)
                && unit.ReaimPlan?.KeptLeg == null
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

        // Half a window clear of the last earlier launch: the two clocks name the same window up to days
        // apart, and a window that has flown must not fly again.
        private static double LaunchesFrom(double untilUT, double lastLaunchUT, double nearSeconds)
            => double.IsNaN(lastLaunchUT) ? untilUT : Math.Max(untilUT, lastLaunchUT + nearSeconds);

        // What the hand-over reads, folded only where a loop ran before it, so every other mission keeps
        // its signature byte-identical.
        private static void AppendTimingStart(StringBuilder sb, Mission m)
        {
            if (double.IsNaN(m.LoopTrueWindowsFromUT) || m.LoopTrueWindowsFromUT <= m.LoopAnchorUT)
                return;
            var ic = CultureInfo.InvariantCulture;
            sb.Append("TF:").Append(m.LoopTrueWindowsFromUT.ToString("R", ic));
            if (m.HasEarlierClock)
                sb.Append('/').Append(m.EarlierCadenceSeconds.ToString("R", ic))
                    .Append('/').Append(m.EarlierPhaseAnchorUT.ToString("R", ic));
            sb.Append('|');
        }
    }
}
