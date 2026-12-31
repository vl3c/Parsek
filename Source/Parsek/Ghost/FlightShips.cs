using System;
using System.Collections.Generic;

namespace Parsek
{
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The loop units of one flight that has several ships under way at once, one unit per ship
        /// (docs/dev/done/plans/plan-ships-at-every-window.md). Every unit has one ship at a time and launches
        /// every <see cref="Count"/>-th time; together they launch at every window they may. The launch
        /// numbers of the whole flight run over all of them: unit s flies the launches whose number leaves
        /// its own remainder. Immutable.
        /// </summary>
        internal sealed class FlightShips
        {
            /// <summary>The first launch of the clocks before the hand-over, by which such a flight's numbers go on; NaN on
            /// every other flight.</summary>
            internal double PhaseAnchorBeforeUT => lastBefore < 0L ? double.NaN : units[Count].PhaseAnchorUT;

            // The ships, then, on a flight that was handed over, the clocks they flew on before (older ships first to last).
            private readonly LoopUnit[] units;
            private readonly long[] firstLaunch;
            // The last launch of the flight on the clocks before; -1 on a flight that never had others.
            private readonly long lastBefore = -1L;

            /// <param name="units">Unit 0 is the recorded flight's own.</param>
            /// <param name="firstLaunch">Per unit the flight's number of its launch 0; the remainders by
            /// the unit count are all different. Below 0 for a ship that leaves while the recorded flight
            /// still finishes a run on an earlier clock.</param>
            internal FlightShips(LoopUnit[] units, long[] firstLaunch)
            {
                this.units = units;
                this.firstLaunch = firstLaunch;
                Count = units.Length;
            }

            /// <summary>
            /// A supply route's flight whose timing changed while it ran: launch <paramref name="lastBefore"/> and those before
            /// it are the ones of <paramref name="before"/>, the later ones are this flight's, all under one row of numbers. So
            /// whoever counts them counts on, and each window has its one ship. Both have as many ships.
            /// </summary>
            internal FlightShips(LoopUnit[] units, long[] firstLaunch, FlightShips before, long lastBefore)
                : this(units, firstLaunch)
            {
                this.units = new LoopUnit[2 * Count];
                this.firstLaunch = new long[2 * Count];
                units.CopyTo(this.units, 0);
                firstLaunch.CopyTo(this.firstLaunch, 0);
                Array.Copy(before.units, 0, this.units, Count, Count);
                Array.Copy(before.firstLaunch, 0, this.firstLaunch, Count, Count);
                this.lastBefore = lastBefore;
            }

            /// <summary>How many ships fly, each every so many launches.</summary>
            internal int Count { get; }

            /// <summary>The clocks the launches are counted on: one for each ship, and as many again on a flight that was
            /// handed over. A number at or past <see cref="Count"/> is a clock from before.</summary>
            internal int Clocks => units.Length;

            internal LoopUnit this[int ship] => units[ship];

            /// <summary>The flight's number of launch <paramref name="cycle"/> of a ship's unit.</summary>
            internal long LaunchOf(int ship, long cycle) => firstLaunch[ship] + cycle * Count;

            /// <summary>Whether that launch of a clock is flown: none after the hand-over is on a clock from before.</summary>
            internal bool Flies(int clock, long launch) => clock < Count || launch <= lastBefore;

            /// <summary>The last launch a clock from before flies, by its own number.</summary>
            internal long LastCycleOf(int clock)
                => clock < Count ? long.MaxValue : FloorDiv(lastBefore - firstLaunch[clock], Count);

            private static long FloorDiv(long a, long b) => a >= 0L ? a / b : -((b - 1L - a) / b);

            /// <summary>The unit that flies launch <paramref name="launch"/> of the flight and that unit's
            /// own number of it; false for a launch before its unit's first.</summary>
            internal bool TryGetShip(long launch, out int ship, out long cycle)
            {
                for (ship = 0; ship < units.Length; ship++)
                {
                    long behind = launch - firstLaunch[ship];
                    if (behind % Count != 0 || behind < 0L || !Flies(ship, launch))
                        continue;
                    cycle = behind / Count;
                    return true;
                }
                ship = -1;
                cycle = -1;
                return false;
            }

            // Two ships that reach a station in one lap of it come within this.
            private const double TogetherSeconds = 60.0;
            private readonly Dictionary<long, bool> overtaken = new Dictionary<long, bool>();

            /// <summary>Whether a ship that leaves later comes to one of the stations before launch <paramref name="launch"/>
            /// does, where ships wait docked for the next moon and its station: a wait of years for one is a day's for the
            /// next. The launch that arrives first is flown (docs/dev/route-and-loop-rules.md, G4), so a supply route, whose
            /// cargo is handed over in the order of its launches, does not send the other.</summary>
            internal bool IsOvertaken(long launch) => IsOvertaken(launch, 0);

            private bool IsOvertaken(long launch, int asked)
            {
                if (!TryGetDocks(launch, out double[] docks))
                    return false;
                if (overtaken.TryGetValue(launch, out bool known))
                    return known;
                Parsek.Reaim.IMoonDocksInOrder aim = AimOf(launch, out double arrives);
                // One that is under way stays sent or not sent: a push of a station changes nothing of it.
                bool? was = aim.WasOvertaken(arrives);
                bool found = was ?? false;
                if (was.HasValue)
                    return overtaken[launch] = found;
                // The cargo of a ship under way comes first, so one that would be there before it is not sent.
                for (long earlier = Math.Max(0L, launch - Count + 1); earlier < launch && !found; earlier++)
                    found = TryGetDocks(earlier, out double[] first) && AimOf(earlier, out double shift).WasOvertaken(shift) == false
                        && IsAnywhereFirst(docks, first);
                // Its own ship's next launch comes after its run. A later ship that is not sent itself overtakes nobody.
                for (long later = launch + 1; later < launch + Count && !found; later++)
                    found = TryGetDocks(later, out double[] others) && IsAnywhereFirst(others, docks) && !LeavesOut(later)
                        && (asked >= MostAsked || !IsOvertaken(later, asked + 1));
                aim.NoteOvertaken(arrives, found);
                return overtaken[launch] = found;

                bool LeavesOut(long other) => TryGetShip(other, out int s, out long own) && units[s].Launches.LeavesOut(own);
            }

            private Parsek.Reaim.IMoonDocksInOrder AimOf(long launch, out double arrivalShiftSeconds)
            {
                TryGetShip(launch, out int ship, out long own);
                Parsek.Reaim.ReaimMissionPlan plan = units[ship].ReaimPlan.Value;
                arrivalShiftSeconds = plan.LandingHold.ArrivalShiftSeconds(own);
                return (Parsek.Reaim.IMoonDocksInOrder)plan.MoonAim;
            }

            private const int MostAsked = 100;

            private static bool IsAnywhereFirst(double[] later, double[] docks)
            {
                for (int i = 0; i < docks.Length; i++)
                    if (later[i] < docks[i] - TogetherSeconds)
                        return true;
                return false;
            }

            private readonly Dictionary<long, double[]> docksOf = new Dictionary<long, double[]>();

            // When that launch comes to each of those stations. None for a ship from before a hand-over: it is under way.
            private bool TryGetDocks(long launch, out double[] liveUTs)
            {
                liveUTs = null;
                if (launch < 0L || !TryGetShip(launch, out int ship, out long own) || ship >= Count
                    || units[ship].ReaimPlan?.SkipsMissedStations != true
                    || !((units[ship].ReaimPlan?.MoonAim as Parsek.Reaim.IMoonDocksInOrder)?.DockUTsAfterWaits is IReadOnlyList<double> docks))
                    return false;
                if (docksOf.TryGetValue(launch, out liveUTs))
                    return liveUTs != null;
                liveUTs = new double[docks.Count];
                for (int i = 0; i < docks.Count && liveUTs != null; i++)
                    if (!TryResolveLiveUTOfLaunch(units[ship], own, docks[i], out liveUTs[i]))
                        liveUTs = null;
                docksOf[launch] = liveUTs;
                return liveUTs != null;
            }

            /// <summary>The first launch of any ship at or after <paramref name="nowUT"/>.</summary>
            internal double NextLaunchUT(double nowUT)
            {
                double next = double.NaN;
                for (int s = 0; s < units.Length; s++)
                {
                    // On a flight that was handed over each clock is asked for its own launches alone.
                    double own = lastBefore < 0L ? NextLoopLaunchUT(units[s], nowUT) : units[s].Launches.NextLaunchUT(nowUT);
                    if (s >= Count && !(own <= units[s].Launches.LaunchUT(LastCycleOf(s)) + 1.0))
                        continue;
                    if (!double.IsNaN(own) && !(own >= next))
                        next = own;
                }
                return next;
            }
        }

        /// <summary>What a <see cref="LoopUnitSet"/> knows about flights with several ships.</summary>
        internal sealed class ShipUnits
        {
            private readonly Dictionary<int, FlightShips> byOwner;

            internal ShipUnits(ShipRows rows, Dictionary<int, FlightShips> byOwner)
            {
                Rows = rows;
                this.byOwner = byOwner;
            }

            /// <summary>The rows of the further ships, which the scene publishes
            /// (<see cref="PlaybackRows.Publish"/>) together with the units that name them.</summary>
            internal ShipRows Rows { get; }

            internal bool TryGet(int recordedOwnerIndex, out FlightShips ships)
                => byOwner.TryGetValue(recordedOwnerIndex, out ships);
        }

        /// <summary>The live UT the run <paramref name="unit"/> plays at <paramref name="nowUT"/> was
        /// launched at, an earlier run being finished included; NaN before the first.</summary>
        internal static double LastLoopLaunchUT(in LoopUnit unit, double nowUT)
        {
            if (unit.EarlierRun != null && nowUT < unit.EarlierRun.UntilUT)
                return LastLoopLaunchUT(unit.EarlierRun.Unit, nowUT);
            return unit.Launches.TryGetActive(nowUT, out long launch) ? unit.Launches.LaunchUT(launch) : double.NaN;
        }

        /// <summary>
        /// True for the row of a further ship that no loop unit drives now: its ship has not left for the
        /// first time yet, or it is a stage nothing carries. Such a row is not drawn at all, where a
        /// recording would play its first run.
        /// </summary>
        internal static bool IsIdleShipRow(
            Recording row, int index, IReadOnlyList<Recording> rows, LoopUnitSet units)
            => row?.ShipRowOf != null && !ResolveLoopingLike(row, index, rows, units, out bool _);
    }
}
