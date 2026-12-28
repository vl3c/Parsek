using System;
using System.Collections.Generic;

namespace Parsek
{
    internal sealed partial class MissionRelaunchSchedule
    {
        /// <summary>
        /// A supply route's or looped mission's docked time on the ground, as every launch of a relaunch schedule leaves it
        /// out (docs/dev/plans/plan-one-wait-schedule.md 4.5). The time left out before the run leaves the
        /// ground (<see cref="LeadSeconds"/>) is taken off the front: the run starts that much later, so
        /// the flight and every meeting keep the instants the schedule computes without it.
        /// </summary>
        internal sealed class StayCuts
        {
            internal const string RefusalInvalid = "invalid-cuts";
            internal const string RefusalLadder = "station-ladder";
            internal const string RefusalTimedLater = "timed-event-after-cut";

            /// <summary>Sorted, apart, inside the run.</summary>
            internal readonly IReadOnlyList<GhostPlaybackLogic.LoopCut> Cuts;
            internal readonly double LeadSeconds;
            internal readonly double SpanSeconds;

            internal StayCuts(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts, double spanSeconds)
            {
                Cuts = cuts;
                LeadSeconds = LeadOf(cuts, leadCuts);
                SpanSeconds = spanSeconds;
            }

            /// <summary>How long one launch plays without a changed lap.</summary>
            internal double PlayedSeconds => SpanSeconds - GhostPlaybackLogic.TotalCutLength(Cuts);

            /// <summary>The seconds of the first <paramref name="leadCuts"/> cuts. Pure.</summary>
            internal static double LeadOf(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts)
            {
                double lead = 0.0;
                for (int i = 0; i < leadCuts && i < cuts.Count; i++)
                    lead += cuts[i].LengthSeconds;
                return lead;
            }

            /// <summary>The origin of the launch grid, later by the lead; untouched without cuts. Pure.</summary>
            internal static double StartLater(double ut0, StayCuts stayCuts)
                => stayCuts == null ? ut0 : ut0 + stayCuts.LeadSeconds;

            /// <summary>Joins the docked time to the cuts every launch of <paramref name="knob"/> makes,
            /// in recorded order (the clock walks them so). No-op without a knob or without cuts.</summary>
            internal static void MergeInto(PhasingKnobConfig knob, StayCuts stayCuts)
            {
                if (knob == null || stayCuts == null)
                    return;
                var merged = new List<GhostPlaybackLogic.LoopCut>(stayCuts.Cuts);
                if (knob.StaticCuts != null)
                    merged.AddRange(knob.StaticCuts);
                merged.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
                knob.StaticCuts = merged;
            }

            /// <summary>The recorded instant of the last event <paramref name="constraints"/> time: a
            /// schedule may leave out docked time after it without moving anything timed. Negative
            /// infinity for none, NaN when one is no number. Pure.</summary>
            internal static double LastTimedEventUT(IReadOnlyList<PhaseConstraint> constraints, double ut0)
            {
                double last = double.NegativeInfinity;
                for (int i = 0; constraints != null && i < constraints.Count; i++)
                    last = Math.Max(last, ut0 + constraints[i].PhaseOffsetSeconds);
                return last;
            }

            /// <summary>
            /// Why a relaunch schedule cannot leave these cuts out of every launch, or null when it can.
            /// A cut after the flight must lie after everything the schedule times
            /// (<paramref name="lastTimedEventUT"/>): it moves whatever comes after it. Asked before the
            /// schedule is built with them, and by <c>RouteStaySwitch</c> of the unit that runs without
            /// them, which may not be built dry. Pure.
            /// </summary>
            internal static string Refuse(
                IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts, bool ladder, double lastTimedEventUT,
                double spanStartUT, double spanEndUT)
            {
                if (ladder)
                    return RefusalLadder;
                string invalid = RefuseInvalid(cuts, spanStartUT, spanEndUT);
                if (invalid != null)
                    return invalid;
                // False for a NaN, so an unknown event refuses.
                return leadCuts >= cuts.Count || lastTimedEventUT <= cuts[leadCuts].StartUT
                    ? null : RefusalTimedLater;
            }

            // The cuts must be sorted, apart, inside the span and leave something to play: the span
            // clock walks them in order.
            internal static string RefuseInvalid(
                IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, double spanStartUT, double spanEndUT)
            {
                double from = spanStartUT;
                for (int i = 0; i < cuts.Count; i++)
                {
                    // Each test is false for a NaN, so an unknown number refuses.
                    if (!(cuts[i].LengthSeconds > 0.0) || !(cuts[i].StartUT >= from) || !(cuts[i].EndUT <= spanEndUT))
                        return RefusalInvalid;
                    from = cuts[i].EndUT;
                }
                return GhostPlaybackLogic.TotalCutLength(cuts) < spanEndUT - spanStartUT ? null : RefusalInvalid;
            }
        }

        private readonly StayCuts stayCuts;

        /// <summary>True for a schedule that can never leave docked time out: it times what comes
        /// after a docked wait by the wait itself. A flight to a moon has no such wait, nor has one from a station down
        /// to the ground alone.</summary>
        internal bool RefusesStayCuts => ladder != null && !(ladder.Overhead is MoonTurn)
            && LadderMeeting?.LetsDockedTimeOut != true;

        /// <summary>True when every launch leaves out a supply route's or looped mission's docked time.</summary>
        internal bool CarriesStayCuts => stayCuts != null;

        /// <summary><see cref="StayCuts.LastTimedEventUT"/> of the constraints the schedule
        /// was built from; NaN when it does not know them (a station ladder, a lone station).</summary>
        internal double LastTimedEventUT { get; set; } = double.NaN;

        /// <summary>The recorded instants by which a ship under way is on its way to a stop or docked there: the undock from its
        /// first station (NaN: none), then the dock and the undock of each stop. Null when they were not read.</summary>
        internal double[] StopUTs { get; set; }

        /// <summary>The docked time left out before the recorded instant <paramref name="ut"/>;
        /// 0 for a schedule without any. Pure.</summary>
        internal double StayCutSecondsBefore(double ut)
        {
            double before = 0.0;
            for (int i = 0; stayCuts != null && i < stayCuts.Cuts.Count; i++)
            {
                GhostPlaybackLogic.LoopCut cut = stayCuts.Cuts[i];
                if (ut > cut.StartUT)
                    before += Math.Min(ut - cut.StartUT, cut.LengthSeconds);
            }
            return before;
        }

        // Without a knob every launch is flown alike: one entry for all of them.
        private bool TryGetStayCutTiming(long cycleIndex, out LaunchTimingEntry entry)
        {
            entry = default;
            if (stayCuts == null || cycleIndex < 0 || (ladder == null && cycleIndex >= launches.Count))
                return false;
            entry = MakeTimingEntry(0, 0.0, true, stayCuts.Cuts, null, stayCuts.SpanSeconds);
            return true;
        }
    }
}
