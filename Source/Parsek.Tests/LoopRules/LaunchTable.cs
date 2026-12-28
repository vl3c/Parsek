using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>When a loop unit launches, and the parts one launch leaves out. Every test of these rules reads the product's
    /// loop clock here and nowhere else, so a new clock changes this class alone.</summary>
    internal static class LaunchTable
    {
        internal struct Launch
        {
            internal long Cycle;
            /// <summary>When the copy starts, and when nothing of it is shown any more at the latest.</summary>
            internal double UT, EndUT;
        }

        /// <summary>The first <paramref name="count"/> launches after <paramref name="afterUT"/>, fewer when the unit has no
        /// more.</summary>
        internal static List<Launch> First(GhostPlaybackLogic.LoopUnit unit, int count, double afterUT = double.NegativeInfinity)
        {
            List<Launch> all = unit.RelaunchSchedule == null ? Even(unit, count, afterUT) : Scheduled(unit, count, afterUT);
            if (GhostPlaybackLogic.UnitMemberOverlaps(unit))
                for (int k = 0; k < all.Count; k++)
                    all[k] = new Launch { Cycle = all[k].Cycle, UT = all[k].UT, EndUT = all[k].UT + unit.SpanEndUT - unit.SpanStartUT + 1.0 };
            if (all.Count > count)
                all.RemoveAt(count);
            return all;
        }

        /// <summary>A time after which <see cref="First"/> begins with launch <paramref name="from"/>, counted from 0.</summary>
        internal static double JustBefore(GhostPlaybackLogic.LoopUnit unit, int from)
            => from == 0 ? double.NegativeInfinity : First(unit, from)[from - 1].UT + 1.0;

        // One launch more than asked: a launch lasts until the next.
        private static List<Launch> Even(GhostPlaybackLogic.LoopUnit unit, int count, double afterUT)
        {
            bool overlaps = GhostPlaybackLogic.UnitMemberOverlaps(unit);
            double UT(long k) => overlaps ? unit.PhaseAnchorUT + k * unit.OverlapCadenceSeconds : unit.LaunchUTForCycle(k);
            var at = new List<Launch>();
            long first = 0;
            while (UT(first) <= afterUT)
                first++;
            // A supply route sends no ship on a launch that would miss one of its stations.
            for (long k = first; at.Count < count && k < first + 10 * count; k++)
                if (!unit.Launches.LeavesOut(k))
                    at.Add(new Launch { Cycle = k, UT = UT(k), EndUT = UT(k + 1) });
            return at;
        }

        private static List<Launch> Scheduled(GhostPlaybackLogic.LoopUnit unit, int count, double afterUT)
        {
            var at = new List<Launch>();
            double ut = double.IsNegativeInfinity(afterUT) ? unit.RelaunchSchedule.FirstLaunchUT
                : Math.Max(unit.RelaunchSchedule.FirstLaunchUT, unit.RelaunchSchedule.NextLaunchAfter(afterUT));
            if (double.IsNaN(ut)) // a searched schedule knows no launch before it is asked for one
                ut = unit.RelaunchSchedule.NextLaunchAfter(Math.Max(afterUT, unit.PhaseAnchorUT));
            while (at.Count <= count && !double.IsNaN(ut) && !double.IsInfinity(ut)
                && unit.RelaunchSchedule.TryResolveActiveLaunch(ut + 1e-3, out double launchUT, out long cycle))
            {
                if (at.Count > 0)
                    at[at.Count - 1] = new Launch { Cycle = at[at.Count - 1].Cycle, UT = at[at.Count - 1].UT, EndUT = launchUT };
                at.Add(new Launch { Cycle = cycle, UT = launchUT, EndUT = launchUT + unit.CadenceSeconds });
                double next = unit.RelaunchSchedule.NextLaunchAfter(launchUT + 1.0);
                if (!(next > launchUT + 1.0))
                    break;
                // To ask a searched schedule who flies at the next launch is to search for the one after it, and where 20 ships
                // take turns that is 20 windows.
                if (at.Count == count && unit.RelaunchSchedule.DrawsEachLaunch)
                {
                    at[count - 1] = new Launch { Cycle = cycle, UT = launchUT, EndUT = next };
                    break;
                }
                ut = next;
            }
            return at;
        }

        /// <summary>How far before its slot a copy can lift off, and how long after the next slot it can still be shown: up to
        /// one turn of the launch body when the launch waits for the ground under it.</summary>
        internal static double SlotSlackSeconds(GhostPlaybackLogic.LoopUnit unit)
            => unit.LaunchHoldEngaged ? unit.LaunchBodyRotationPeriodSeconds : 0.0;

        /// <summary>The parts of the recording launch <paramref name="cycle"/> leaves out.</summary>
        internal static IEnumerable<GhostPlaybackLogic.LoopCut> Cuts(GhostPlaybackLogic.LoopUnit unit, long cycle)
        {
            // A launch's own cuts hold the unit's among them.
            if (unit.RelaunchSchedule != null && unit.RelaunchSchedule.TryGetLaunchTiming(cycle, out LaunchTimingEntry own) && own.Cuts != null)
                return own.Cuts;
            IEnumerable<GhostPlaybackLogic.LoopCut> cuts = unit.LoiterCuts ?? new List<GhostPlaybackLogic.LoopCut>();
            // A way between two planets shorter than the recorded one is over before the recorded time of it is.
            double later = unit.PathClock?.ArrivesLaterSeconds(cycle) ?? 0.0;
            return later < 0.0
                ? cuts.Concat(new[] { new GhostPlaybackLogic.LoopCut { StartUT = unit.AimedArrivalUT + later, LengthSeconds = -later } })
                : cuts;
        }

        /// <summary>The rule the unit is timed by, for a log line.</summary>
        internal static string Kind(GhostPlaybackLogic.LoopUnit unit)
            => unit.IsReaim ? "reaim" : unit.RelaunchSchedule == null ? "plain" : unit.RelaunchSchedule.IsStationLadder ? "ladder"
                : unit.RelaunchSchedule.IsStationLocked ? "station" : "schedule";
    }
}
