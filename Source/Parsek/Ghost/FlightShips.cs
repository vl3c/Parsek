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
            private readonly LoopUnit[] units;
            private readonly long[] firstLaunch;

            /// <param name="units">Unit 0 is the recorded flight's own.</param>
            /// <param name="firstLaunch">Per unit the flight's number of its launch 0; the remainders by
            /// the unit count are all different. Below 0 for a ship that leaves while the recorded flight
            /// still finishes a run on an earlier clock.</param>
            internal FlightShips(LoopUnit[] units, long[] firstLaunch)
            {
                this.units = units;
                this.firstLaunch = firstLaunch;
            }

            internal int Count => units.Length;

            internal LoopUnit this[int ship] => units[ship];

            /// <summary>The flight's number of launch <paramref name="cycle"/> of a ship's unit.</summary>
            internal long LaunchOf(int ship, long cycle) => firstLaunch[ship] + cycle * Count;

            /// <summary>The unit that flies launch <paramref name="launch"/> of the flight and that unit's
            /// own number of it; false for a launch before its unit's first.</summary>
            internal bool TryGetShip(long launch, out int ship, out long cycle)
            {
                for (ship = 0; ship < units.Length; ship++)
                {
                    long behind = launch - firstLaunch[ship];
                    if (behind % Count != 0)
                        continue;
                    cycle = behind / Count;
                    return cycle >= 0;
                }
                ship = -1;
                cycle = -1;
                return false;
            }

            /// <summary>The first launch of any ship at or after <paramref name="nowUT"/>.</summary>
            internal double NextLaunchUT(double nowUT)
            {
                double next = double.NaN;
                for (int s = 0; s < units.Length; s++)
                {
                    double own = NextLoopLaunchUT(units[s], nowUT);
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
