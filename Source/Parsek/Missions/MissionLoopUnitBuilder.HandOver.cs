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

        /// <summary>Which rules time one build of a unit. The default is today's, from the switch-on.</summary>
        private readonly struct UnitTiming
        {
            private readonly bool earlierReserve;
            private readonly double notBeforeUT;

            private UnitTiming(
                bool earlierRules, bool earlierReserve, double notBeforeUT, GhostPlaybackLogic.EarlierLoopRun earlierRun)
            {
                EarlierRules = earlierRules;
                this.earlierReserve = earlierReserve;
                this.notBeforeUT = notBeforeUT;
                EarlierRun = earlierRun;
            }

            /// <summary>The clock released with 1.0.5, frozen: whole-day launch windows, no room kept for a
            /// landing's wait, no turned departure or arrival, no moon launch, no kept first leg, no path
            /// turned to a moon.
            /// <paramref name="reserve"/> keeps the room, as unreleased builds did for routes.</summary>
            internal static UnitTiming Earlier(bool reserve = false)
                => new UnitTiming(true, reserve, 0.0, null);

            /// <summary>Today's rules with no launch before <paramref name="notBeforeUT"/>.</summary>
            internal static UnitTiming From(double notBeforeUT, GhostPlaybackLogic.EarlierLoopRun earlierRun = null)
                => new UnitTiming(false, false, notBeforeUT, earlierRun);

            internal bool EarlierRules { get; }

            /// <summary>The run the built unit finishes first.</summary>
            internal GhostPlaybackLogic.EarlierLoopRun EarlierRun { get; }

            internal bool ReservesLandingRoom => !EarlierRules || earlierReserve;

            /// <summary>The launches start over at a hand-over, counted from their first.</summary>
            internal bool StartsOver => !EarlierRules && notBeforeUT > 0.0;

            internal double FloorLaunches(double ut) => Math.Max(ut, notBeforeUT);
        }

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
            out GhostPlaybackLogic.LoopUnit unit,
            out int[] memberArray)
        {
            bool Build(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built, out int[] members)
                => TryBuildMissionUnit(
                    mission, trees, committed, indexById, autoLoopIntervalSeconds, bodyInfo,
                    transitedBodyRotationMode, forceFaithful, dockGraph, allMissions, timing, out built, out members);
            bool BuildUnseen(in UnitTiming timing, out GhostPlaybackLogic.LoopUnit built)
            {
                using (ParsekLog.SuppressScope())
                    return Build(timing, out built, out _);
            }

            if (!Build(default, out unit, out memberArray))
                return false;
            double fromUT = mission.LoopTrueWindowsFromUT;
            if (!RanBefore(mission, unit, fromUT) || !TimingRulesMatter(unit)
                || (mission.HasEarlierClock && IsClock(unit, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT))
                || !BuildUnseen(UnitTiming.Earlier(), out GhostPlaybackLogic.LoopUnit earlier))
                return true;
            if (mission.HasEarlierClock && !IsClock(earlier, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT)
                && (!BuildUnseen(UnitTiming.Earlier(reserve: true), out earlier)
                    || !IsClock(earlier, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT)))
                return true;
            if (FliesAlike(unit, earlier))
                return true;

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
                    $"earlierAnchor={earlier.PhaseAnchorUT.ToString("F1", ic)}");
            }
            return Build(
                UnitTiming.From(launchesFromUT, new GhostPlaybackLogic.EarlierLoopRun(earlier, untilUT, launchesFromUT)),
                out unit, out memberArray);
        }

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
                bodyInfo, transitedBodyRotationMode, forceFaithful, null, null, UnitTiming.Earlier(), out unit, out _);

        // The loop was on, and its flight over, before today's timing began: it can have launched on another
        // clock. A loop switched on since carries the switch-on itself.
        private static bool RanBefore(Mission mission, in GhostPlaybackLogic.LoopUnit unit, double fromUT)
            => fromUT > unit.SpanEndUT
                && !(fromUT <= mission.LoopAnchorUT);

        /// <summary>True for a unit whose launches today's rules time differently from the earlier ones: a
        /// flight between planets, and one that turns to a planet's moon. Every other unit keeps the one clock it
        /// has always had. Pure.</summary>
        private static bool TimingRulesMatter(in GhostPlaybackLogic.LoopUnit unit)
            => unit.ReaimPlan.HasValue || TurnsToMoon(unit);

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
