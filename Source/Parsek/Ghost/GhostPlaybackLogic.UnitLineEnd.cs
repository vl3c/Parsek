using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>What the engine does with the watched member of a one-copy mission loop unit whose line
    /// is over (todo FAR-WATCH-CHAIN-LOOP-END-TRAP).</summary>
    internal enum WatchedLineEndStep
    {
        /// <summary>Not the end of the watched line (or a handoff to a next row is pending): keep the
        /// watched ghost alive hidden, as before, until the camera moves.</summary>
        KeepAlive,
        /// <summary>The line just ended: ask the watch for the end hold, ghost drawn at its end.</summary>
        AskHold,
        /// <summary>The watch holds at the end: keep the ghost drawn at its end spot.</summary>
        HoldVisible,
        /// <summary>The hold is over and the camera has left the ghost: end it like any hidden member.</summary>
        EndGhost,
        /// <summary>The hold was asked but the watch never held: keep the ghost hidden (logged as a fault).</summary>
        HoldRefused,
    }

    // The end of the watched line in a mission loop unit that draws one copy at a time (cadence at least
    // the span). Without it the watched member's ghost was kept alive hidden through the whole wait
    // between cycles, so a watch that followed a mission to a quiet end (a landing) stayed on a hidden
    // ghost with no end hold and no mission-copy decision.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// True when the watched member's line is over this frame: the unit is in the wait between
        /// cycles (the whole copy is over), or the shared clock is past the member's own window end (or
        /// the station approach rule hid the member inside it), the hide is not the descent handoff,
        /// and no later row of the same vessel goes on. Pure.
        /// </summary>
        internal static bool IsWatchedUnitLineOver(
            UnitMemberRenderDecision decision, bool hiddenForDescentHandoff,
            double spanLoopUT, double memberEndUT, bool sameVesselRowContinues,
            bool hiddenByStationApproach = false)
        {
            if (decision == UnitMemberRenderDecision.HiddenInterCycleTail)
                return true;
            if (decision != UnitMemberRenderDecision.HiddenOutsideWindow)
                return false;
            if (hiddenForDescentHandoff || sameVesselRowContinues)
                return false;
            // A ship the station approach rule hides inside its window (it docked early with the
            // live station) is over for the watch now, not at its window end.
            return hiddenByStationApproach || spanLoopUT > memberEndUT + LoopTiming.BoundaryEpsilon;
        }

        /// <summary>
        /// True when another member of the unit is the watched member's vessel
        /// (<see cref="IsSameWatchedVessel"/>) and its window ends later than the watched member's: the
        /// watch moves on to that row, so the watched line is not over. A member
        /// <paramref name="excluded"/> names (one that is not drawn) does not count. Pure.
        /// </summary>
        internal static bool HasLaterSameVesselRow(
            in LoopUnit unit, IReadOnlyList<IPlaybackTrajectory> trajectories, int watchedIndex,
            double watchedMemberEndUT, System.Predicate<int> excluded = null)
        {
            int[] members = unit.MemberIndices;
            if (members == null || trajectories == null || watchedIndex < 0
                || watchedIndex >= trajectories.Count || trajectories[watchedIndex] == null)
                return false;
            IPlaybackTrajectory watched = trajectories[watchedIndex];
            for (int m = 0; m < members.Length; m++)
            {
                int idx = members[m];
                if (idx == watchedIndex || idx < 0 || idx >= trajectories.Count || trajectories[idx] == null)
                    continue;
                IPlaybackTrajectory member = trajectories[idx];
                if (!IsSameWatchedVessel(watched.RecordedVesselGuid, watched.VesselName,
                        member.RecordedVesselGuid, member.VesselName))
                    continue;
                if (unit.MemberEndUT(idx, member.EndUT) > watchedMemberEndUT + LoopTiming.BoundaryEpsilon
                    && (excluded == null || !excluded(idx)))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The step for the watched member of a one-copy unit while it is hidden. <paramref name="asked"/>
        /// is whether the end hold was already asked for this member and cycle,
        /// <paramref name="holdSeen"/> whether the watch was seen holding since, and
        /// <paramref name="watchHolding"/> whether the watch holds at an end this frame. A pending handoff
        /// to a next row always wins: the camera is about to move there. Pure.
        /// </summary>
        internal static WatchedLineEndStep DecideWatchedLineEnd(
            bool lineOver, bool handoffPending, bool asked, bool holdSeen, bool watchHolding)
        {
            if (!lineOver || handoffPending)
                return WatchedLineEndStep.KeepAlive;
            if (!asked)
                return WatchedLineEndStep.AskHold;
            if (watchHolding)
                return WatchedLineEndStep.HoldVisible;
            if (holdSeen)
                return WatchedLineEndStep.EndGhost;
            return WatchedLineEndStep.HoldRefused;
        }

        /// <summary>The one line of the end of a watched line. Invariant culture.</summary>
        internal static string FormatWatchedLineEndLine(
            int ownerIndex, int memberIndex, string recordingId, long cycle, TerminalState? terminal,
            double spanLoopUT, double memberEndUT, bool interCycleWait, bool anchorUnresolved,
            bool atStationDock = false)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "unit watch: the watched line ended, holding at its end owner={0} member #{1} id={2} cycle={3} terminal={4} loopUT={5:F2} endUT={6:F2} wait={7}{8}{9}",
                ownerIndex, memberIndex, recordingId ?? "?", cycle,
                terminal.HasValue ? terminal.Value.ToString() : "none", spanLoopUT, memberEndUT,
                interCycleWait ? "inter-cycle" : "past-window",
                anchorUnresolved ? " anchor=unresolved" : string.Empty,
                atStationDock ? " end=station-dock" : string.Empty);
        }
    }
}
