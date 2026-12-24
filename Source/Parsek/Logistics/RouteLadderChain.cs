using System;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The route side of the station ladder chain's base (docs/dev/plans/plan-route-destination-lock.md
    /// 4.6 item 4). A supply route between two orbiting stations counts its cursors in the
    /// absolute cycles of one ladder chain, which starts at a base the route stores
    /// (<see cref="Route.LadderBaseCycle"/> and its siblings). This class decides the base a build
    /// starts from (<see cref="ResolveForBuild"/>: the route's own, or, on the first ladder build of
    /// a route that has none, one derived from its cursors) and the base and announced launch a
    /// tick records from a built chain (<see cref="ComputeRecord"/>). Pure.
    /// </summary>
    internal static class RouteLadderChain
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>How <see cref="ResolveForBuild"/> found the base.</summary>
        internal enum BaseSource
        {
            /// <summary>No base: the route has consumed no cycle (a fresh or reset route); the
            /// chain starts at the floor with cycle 0.</summary>
            None = 0,

            /// <summary>The route's stored base.</summary>
            Route = 1,

            /// <summary>Derived from a cursor counted on a stamped clock whose launch for the
            /// next cycle has passed: that launch is the base (a run in flight).</summary>
            StampedRunInFlight = 2,

            /// <summary>Derived from a cursor counted on a stamped clock whose next launch has
            /// not passed: a virtual base at the cursor, the first ladder launch at or after the
            /// build UT.</summary>
            StampedVirtual = 3,

            /// <summary>Derived from a cursor with no clock stamp (a 1.0.5 save, or a scheduled
            /// unit before): a virtual base at the cursor, the first ladder launch at or after
            /// the build UT.</summary>
            UnstampedVirtual = 4,

            /// <summary>The route's cursors need a base but the UT is not usable yet (NaN, the
            /// cold-load UT &lt;= 0): the build keeps the unit off the ladder until it is.</summary>
            Deferred = 5,
        }

        /// <summary>
        /// The newest cycle every cursor of <paramref name="route"/> has consumed: the smallest of
        /// the route's <see cref="Route.LastObservedLoopCycleIndex"/> and each stop's
        /// <see cref="RouteStop.LastFiredCycleIndex"/> that is at least 0 (a cursor that never
        /// fired is not counted), -1 when none is. A cycle after it is not consumed by every
        /// window, so the chain must still hold its launch. Pure.
        /// </summary>
        internal static long ConsumedCursor(Route route)
        {
            if (route == null)
                return -1L;
            long min = long.MaxValue;
            if (route.LastObservedLoopCycleIndex >= 0)
                min = route.LastObservedLoopCycleIndex;
            int stops = route.Stops?.Count ?? 0;
            for (int i = 0; i < stops; i++)
            {
                RouteStop s = route.Stops[i];
                if (s != null && s.LastFiredCycleIndex >= 0 && s.LastFiredCycleIndex < min)
                    min = s.LastFiredCycleIndex;
            }
            return min == long.MaxValue ? -1L : min;
        }

        /// <summary>The stored base of <paramref name="route"/> as the schedule reads it (unset
        /// when the route has none). Pure.</summary>
        internal static StationLadderBase StoredBase(Route route)
        {
            if (route == null || !route.HasLadderBase)
                return default;
            return new StationLadderBase
            {
                Set = true,
                Cycle = route.LadderBaseCycle,
                LaunchUT = route.LadderBaseUT,
                Rung = route.LadderBaseRung,
                Laps = route.LadderBaseLaps,
                CoastLapSeconds = route.LadderBaseCoastLapSeconds,
                Later = route.LadderBaseWaits,
                Circling = route.LadderBaseCircling,
            };
        }

        /// <summary>
        /// The base a build of <paramref name="route"/>'s ladder chain starts from at
        /// <paramref name="currentUT"/> (4.6 item 4). The route's stored base, unless it is a real
        /// launch later than <paramref name="currentUT"/> (time went back without the cursors:
        /// dropped, <paramref name="droppedFutureBase"/> set, and the rule below applies). With
        /// no stored base and a consumed cursor <c>c</c> (<see cref="ConsumedCursor"/>): when the
        /// cursors carry a clock stamp and that clock's launch of cycle <c>c + 1</c>
        /// (<see cref="StampedLaunchUT"/>) is at or before <paramref name="currentUT"/>, that
        /// launch is the base (rung 1, no laps: a run in flight keeps its launch); otherwise the
        /// base is virtual at <c>c</c> with <paramref name="currentUT"/> as its floor, so the
        /// first ladder launch is cycle <c>c + 1</c> at or after the build. Either way the route
        /// owes at most one run after the switch and never delivers a consumed cycle again. No
        /// cursor consumed: no base. A cursor with no usable UT: <see cref="BaseSource.Deferred"/>.
        /// Pure.
        /// </summary>
        internal static StationLadderBase ResolveForBuild(
            Route route, double currentUT, out BaseSource source, out bool droppedFutureBase)
        {
            source = BaseSource.None;
            droppedFutureBase = false;
            if (route == null)
                return default;
            bool utUsable = IsUsableUT(currentUT);
            if (route.HasLadderBase)
            {
                bool future = route.LadderBaseRung != 0 && utUsable
                    && route.LadderBaseUT > currentUT + 1e-6;
                if (!future)
                {
                    source = BaseSource.Route;
                    return StoredBase(route);
                }
                droppedFutureBase = true;
            }

            long c = ConsumedCursor(route);
            if (c < 0)
                return default;
            if (!utUsable)
            {
                source = BaseSource.Deferred;
                return default;
            }
            if (route.HasBackingClock)
            {
                double launch = StampedLaunchUT(route, c + 1);
                if (!double.IsNaN(launch) && !double.IsInfinity(launch) && launch <= currentUT)
                {
                    source = BaseSource.StampedRunInFlight;
                    return new StationLadderBase
                    {
                        Set = true,
                        Cycle = c + 1,
                        LaunchUT = launch,
                        Rung = 1,
                        Laps = 0,
                        Derived = true,
                    };
                }
                source = BaseSource.StampedVirtual;
            }
            else
            {
                source = BaseSource.UnstampedVirtual;
            }
            return new StationLadderBase
            {
                Set = true,
                Cycle = c,
                LaunchUT = currentUT,
                Rung = 0,
                Laps = 0,
                Derived = true,
            };
        }

        /// <summary>When cycle <paramref name="cycle"/> of the clock <paramref name="route"/>'s cursors count
        /// really left: on its step, or up to a day before it on a flight between planets that leaves
        /// early, whose run is under way from then on. After a load only the step is known. Pure.</summary>
        internal static double StampedLaunchUT(Route route, long cycle)
        {
            double left = route.BackingLaunches != null ? route.BackingLaunches.LaunchUT(cycle) : double.NaN;
            return double.IsNaN(left) ? route.BackingPhaseAnchorUT + cycle * route.BackingCadenceSeconds : left;
        }

        /// <summary>False for a UT that is no clock reading: NaN, infinite, or the 0 of a cold
        /// load. Pure.</summary>
        internal static bool IsUsableUT(double ut)
            => !double.IsNaN(ut) && !double.IsInfinity(ut) && ut > 0.0;

        /// <summary>
        /// What a tick on a ladder unit records on its route (4.6 item 4): the base is the launch
        /// of the newest cycle that has launched at <paramref name="currentUT"/>, but never past
        /// the first cycle a cursor has not consumed (<c>ConsumedCursor + 1</c>), so every owed run
        /// stays in the chain a rebuild derives; before the chain's first launch the base the chain
        /// was built from (a virtual base, or none). The announced launch is the first one after
        /// <paramref name="currentUT"/>, kept only when it is later than the base. False when the
        /// chain gives nothing (not a ladder). Pure.
        /// </summary>
        internal static bool ComputeRecord(
            Route route, MissionRelaunchSchedule schedule, double currentUT,
            out StationLadderBase recordBase, out bool haveNext, out LadderLaunch next)
        {
            recordBase = default;
            haveNext = false;
            next = default;
            if (route == null || schedule == null || !schedule.IsStationLadder)
                return false;
            if (double.IsNaN(currentUT) || double.IsInfinity(currentUT))
                return false;

            if (schedule.TryGetLadderLaunchAtOrBefore(currentUT, out LadderLaunch newest))
            {
                long cap = ConsumedCursor(route) + 1;
                long cycle = Math.Max(schedule.LadderFirstCycle, Math.Min(newest.Cycle, cap));
                if (cycle != newest.Cycle && !schedule.TryGetLadderLaunch(cycle, out newest))
                    return false;
                // A circling this build could not fly stays the run's.
                StationLadderBase built = schedule.LadderBuiltBase;
                bool sameRun = built.Set && built.Cycle == newest.Cycle;
                bool notFlown = sameRun && built.Circling != null && newest.Circling == null;
                bool backNotFlown = sameRun && newest.CirclingBack == null && StationLadder.ReadCirclingBack(built.Later) != null;
                recordBase = new StationLadderBase
                {
                    Set = true,
                    Cycle = newest.Cycle,
                    LaunchUT = newest.LaunchUT,
                    Rung = notFlown ? built.Rung : newest.Rung,
                    Laps = newest.Laps,
                    CoastLapSeconds = newest.CoastLapSeconds,
                    Later = backNotFlown ? built.Later : newest.Later,
                    Circling = notFlown ? built.Circling : newest.Circling,
                };
            }
            else
            {
                recordBase = schedule.LadderBuiltBase;
            }

            if (schedule.TryGetLadderLaunchAfter(currentUT, out LadderLaunch after)
                && (!recordBase.Set || after.Cycle > recordBase.Cycle))
            {
                haveNext = true;
                next = after;
            }
            return true;
        }

        /// <summary>One base for a log line.</summary>
        internal static string Format(long cycle, byte rung, long laps, double ut)
        {
            if (cycle < 0)
                return "none";
            return "cycle=" + cycle.ToString(IC) + " rung=" + rung.ToString(IC)
                + " laps=" + laps.ToString(IC) + " ut=" + ut.ToString("R", IC);
        }
    }
}
