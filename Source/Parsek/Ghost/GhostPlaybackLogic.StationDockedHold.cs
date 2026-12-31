using System;
using UnityEngine;

namespace Parsek
{
    // The docked hold: while the live station a looped or route ship docked with exists, the merged
    // recording of the two is undrawn (it would show the station twice), and the ship's own ghost
    // stands on the live station's port instead, from its dock to its undock; a ship that is late flies the last
    // seconds of its approach first (DockedHoldUT). One predicate for the
    // draw, the watch and the reads of the place. The map, the Tracking Station and the Space Center
    // never ask it: they draw a ship on its recorded path, and the live station has its own icon.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// True when member <paramref name="memberIndex"/> of <paramref name="unit"/> is held docked on
        /// <paramref name="plan"/>'s live station at shared loop time <paramref name="loopUT"/>: its own
        /// window is over at the dock, the hold is not (<see cref="LoopStationApproachPlan.DockedHoldEndUT"/>,
        /// exclusive when the ship's next piece starts there), the active launch meets that station, and
        /// the station lives, which is what hides the merged recording in the same frame. False on an
        /// overlapping unit. The caller leaves out the wait between two launches, whose clock is pinned at
        /// the span end. Pure over <paramref name="live"/>.
        /// </summary>
        internal static bool TryGetStationDockedHold(
            in LoopUnit unit, int memberIndex, double currentUT, double loopUT,
            IStationApproachLiveQuery live, out LoopStationApproachPlan plan)
        {
            plan = unit.StationApproachOf(memberIndex);
            if (plan != null && live != null && !double.IsNaN(plan.DockedHoldEndUT)
                && loopUT > unit.MemberEndUT(memberIndex, plan.DockUT)
                && (plan.DockedHoldNextIndex >= 0 ? loopUT < plan.DockedHoldEndUT : loopUT <= plan.DockedHoldEndUT)
                && MayStandOnStation(unit, memberIndex, plan, currentUT)
                && live.IsStationLive(plan, currentUT))
                return true;
            plan = null;
            return false;
        }

        /// <summary>Whether the launch active at <paramref name="currentUT"/> draws the carrier against
        /// the live station at all: it has a time error for that dock (the approach frame needs one too),
        /// its copies do not overlap, and no landing trigger drives it. Pure over the unit.</summary>
        internal static bool MayStandOnStation(
            in LoopUnit unit, int memberIndex, LoopStationApproachPlan plan, double currentUT)
            => !UnitMemberOverlaps(unit)
                && !(unit.HasDescentTrigger && unit.IsDescentMember(memberIndex))
                && TryGetStationLeftover(unit, plan, currentUT, out _, out _);

        /// <summary>The time error of the launch active at <paramref name="currentUT"/> at <paramref name="plan"/>'s station
        /// (<see cref="LaunchTimings.TryGetActiveStationLeftover"/>). A launch of a list that always meets it has
        /// none once it has docked: with the station pushed since, its orbit of today says nothing about where it was then,
        /// and the ship is docked to it. Pure over the unit.</summary>
        internal static bool TryGetStationLeftover(
            in LoopUnit unit, LoopStationApproachPlan plan, double currentUT, out long launch, out double leftoverSeconds)
        {
            if (unit.Launches.TryGetActiveStationLeftover(currentUT, plan.LaterDock, out launch, out leftoverSeconds))
                return true;
            leftoverSeconds = 0.0;
            return unit.Launches.MeetsAlways(plan.LaterDock) && unit.Launches.TryGetActive(currentUT, out launch)
                && unit.Launches.TryGetEventUT(launch, plan.DockUT, out double docksUT) && currentUT >= docksUT;
        }

        /// <summary>Whether member <paramref name="memberIndex"/>'s docked hold reaches the ship's own next
        /// piece on the launch active now, so a watch on it goes on past the dock. Pure over the unit.</summary>
        internal static bool DockedHoldLeadsOn(in LoopUnit unit, int memberIndex, double currentUT)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(memberIndex);
            return plan != null && plan.DockedHoldNextIndex >= 0
                && MayStandOnStation(unit, memberIndex, plan, currentUT);
        }

        /// <summary>The ship's last recorded place on the station, in the station's own frame: what the
        /// approach's last frame is drawn with; its place at <paramref name="heldUT"/> for a held ship that is still
        /// on its way to the port (<see cref="DockedHoldUT"/>). False when the plan has none (timing only). Pure.</summary>
        internal static bool TryGetDockOffset(
            LoopStationApproachPlan plan, IPlaybackTrajectory carrier, out Vector3d offset, out Quaternion rotation,
            double heldUT = double.NaN)
        {
            offset = Vector3d.zero;
            rotation = Quaternion.identity;
            if (plan == null || plan.Mode != StationApproachMode.LiveApproach)
                return false;
            double ut = heldUT > plan.MeetingUT && heldUT < plan.DockUT ? heldUT : plan.DockUT;
            return plan.IsReanchored
                ? LoopStationAnchor.TryInterpolateRelativeOffset(
                    plan.BesideFrames ?? plan.ReanchoredFrames, ut, out offset, out rotation)
                : LoopStationAnchor.TryInterpolateRunOffset(
                    carrier?.TrackSections, plan.SectionIndex, plan.RunLastSectionIndex, ut,
                    out offset, out rotation);
        }

        /// <summary>The recorded time a held ship is drawn at: its dock, or the last seconds before it while a ship
        /// that is late at the station (<see cref="MissionPeriodicity.LateLimitSecondsFor"/>) has not reached the port
        /// yet. The clock is past the dock by then, so the end of the approach runs into the docked stay. Pure over the
        /// unit.</summary>
        internal static double DockedHoldUT(
            in LoopUnit unit, int memberIndex, LoopStationApproachPlan plan, double currentUT, double loopUT)
        {
            LoopStationApproachFrame atDock =
                GhostPlaybackEngine.ResolveStationApproachFrame(unit, memberIndex, currentUT, plan.DockUT);
            if (!atDock.IsLiveStretch || !(atDock.PositionUT < plan.DockUT))
                return plan.DockUT;
            // Counted on the launch's own timeline: the clock can stand still in the docked stay, the ship does not.
            LoopApproachTimeline timeline = ResolveLaunchApproachTimeline(
                unit.Launches, currentUT, unit.SpanStartUT, unit.SpanEndUT, loopUT,
                ComputeUnitCoastLeadSeconds(unit, currentUT, loopUT));
            double sinceDock = timeline.Active ? timeline.NowUT - timeline.ToTimelineUT(plan.DockUT) : loopUT - plan.DockUT;
            return Math.Min(plan.DockUT, atDock.PositionUT + Math.Max(0.0, sinceDock));
        }

        /// <summary>The approach frame of a held ship: the final stretch at <paramref name="heldUT"/>
        /// (<see cref="DockedHoldUT"/>), all on the live station. Pure.</summary>
        internal static LoopStationApproachFrame DockedHoldFrame(
            LoopStationApproachPlan plan, double leftoverSeconds, double heldUT)
            => new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.Final,
                Weight = 1.0,
                PositionUT = heldUT,
                LeftoverSeconds = leftoverSeconds,
                AppliedLeftoverSeconds = double.NaN,
                StationPid = plan.StationPid,
                StationGuid = plan.StationGuid,
                SectionIndex = plan.SectionIndex,
                LastSectionIndex = plan.RunLastSectionIndex,
                DockUT = plan.DockUT,
                ReanchoredFrames = plan.BesideFrames ?? plan.ReanchoredFrames,
                IsTurnedRound = plan.IsTurnedRound,
                Port = plan.Port,
            };
    }
}
