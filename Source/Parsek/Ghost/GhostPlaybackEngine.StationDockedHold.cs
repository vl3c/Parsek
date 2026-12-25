using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // The docked hold in the flight scene (GhostPlaybackLogic.StationDockedHold.cs): the carrier of a
    // station approach renders on at its dock instant, all on the live station, after its own window
    // is over; one that is late flies the last seconds of its approach first (DockedHoldUT). Its effects are off and its part events stay at the dock, so it is the ship as it
    // docked; its window's end (the teardown, the end of a watched line) comes when the hold is over.
    internal partial class GhostPlaybackEngine
    {
        /// <summary>How long (game seconds) a held ship may outstay its undock while the ghost of its own
        /// next piece is still being built (a build is spread over frames).</summary>
        internal const double DockedHoldLingerSeconds = 2.0;

        // The hold of the entry being driven (null for every other entry): stamped on its state, and on
        // one created inside the entry, before the first position read.
        private LoopStationApproachPlan dockedHoldScope;

        /// <summary>Whether the watch and the unit's hand-off count member <paramref name="idx"/> as drawn
        /// on its station: the hold itself, not the frames a held ship waits for its next piece, so the
        /// camera is asked over at the undock.</summary>
        private bool IsInDockedHold(in GhostPlaybackLogic.LoopUnit unit, int idx, double currentUT, double loopUT)
            => GhostPlaybackLogic.TryGetStationDockedHold(unit, idx, currentUT, loopUT, this, out _);

        /// <summary>Whether member <paramref name="idx"/> stands on its station now, that wait included, and
        /// the recorded time it is drawn at.</summary>
        internal bool IsHeldOnStation(
            in GhostPlaybackLogic.LoopUnit unit, int idx, double currentUT, double loopUT,
            bool betweenLaunches, out double heldAtUT)
        {
            LoopStationApproachPlan plan = null;
            if (!betweenLaunches
                && !GhostPlaybackLogic.TryGetStationDockedHold(unit, idx, currentUT, loopUT, this, out plan)
                && ghostStates.TryGetValue(idx, out GhostPlaybackState state))
                plan = state?.dockedHold;
            heldAtUT = plan == null ? double.NaN
                : GhostPlaybackLogic.DockedHoldUT(unit, idx, plan, currentUT, loopUT);
            return plan != null;
        }

        /// <summary>
        /// The carrier's step once its own window is over: true, with the frame to draw it with, while it
        /// is held docked on the live station, and for the few frames after its undock in which its next
        /// piece has no ghost yet. Logs the hold's start and end, and once per cycle why a docked ship the
        /// station hides is not held.
        /// </summary>
        private bool TryHoldOnStation(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, LoopStationApproachPlan plan,
            StationApproachRuntime rt, FrameContext ctx, long unitCycle, double loopUT,
            GhostPlaybackLogic.UnitMemberRenderDecision decision, ref LoopStationApproachFrame frame, out double heldUT)
        {
            heldUT = double.NaN;
            bool held = decision == GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow
                && (GhostPlaybackLogic.TryGetStationDockedHold(unit, i, ctx.currentUT, loopUT, this, out _)
                    || WaitsForNextPiece(unit, plan, rt, ctx.currentUT, unitCycle, loopUT));
            if (!held)
            {
                EndDockedHold(i, traj, plan, rt, loopUT);
                LogDockedHoldRefusal(i, traj, unit, plan, rt, ctx.currentUT, unitCycle, loopUT, decision);
                return false;
            }
            unit.Launches.TryGetActiveStationLeftover(
                ctx.currentUT, plan.LaterDock, out long launch, out double leftover);
            if (plan.IsStartDock)
                leftover = 0.0;
            double launchUT = unit.Launches.LaunchUT(launch);
            if (!rt.IsCycleOf(unitCycle, launchUT))
            {
                EndDockedHold(i, traj, plan, rt, loopUT);
                rt.ResetForCycle(unitCycle, launchUT);
            }
            if (!rt.HoldActive)
            {
                if (rt.Stretch != StationApproachStretch.None)
                    LogStationDockReached(i, traj, plan, rt, "window-end");
                rt.HoldActive = true;
                rt.StationLost = false;
                LogDockedHold("start", i, traj, plan, rt, loopUT);
            }
            heldUT = GhostPlaybackLogic.DockedHoldUT(unit, i, plan, ctx.currentUT, loopUT);
            frame = GhostPlaybackLogic.DockedHoldFrame(plan, leftover, heldUT);
            dockedHoldScope = plan;
            return true;
        }

        // Past the undock with the ship's own piece due but not drawn. The wait is a few seconds of game
        // time from its first frame, so a piece that never gets a ghost leaves no ship on the station.
        private bool WaitsForNextPiece(
            in GhostPlaybackLogic.LoopUnit unit, LoopStationApproachPlan plan, StationApproachRuntime rt,
            double currentUT, long unitCycle, double loopUT)
        {
            int next = plan.DockedHoldNextIndex;
            if (!rt.HoldActive || rt.Cycle != unitCycle || next < 0 || loopUT < plan.DockedHoldEndUT
                || IsGhostDrawn(next) || !IsStationLiveThisFrame(plan, currentUT)
                || IsUnitMemberHiddenByStationApproach(unit, next, currentUT, loopUT))
                return false;
            if (double.IsNaN(rt.HoldLingerUntilUT))
                rt.HoldLingerUntilUT = currentUT + DockedHoldLingerSeconds;
            return currentUT <= rt.HoldLingerUntilUT;
        }

        private bool IsGhostDrawn(int index)
            => ghostStates.TryGetValue(index, out GhostPlaybackState state)
                && state != null && state.ghost != null && IsGhostMeshActive(state);

        /// <summary>Member <paramref name="i"/> was just drawn: a carrier held for it goes in the same frame,
        /// when it was driven before this member (one driven after it reads <see cref="IsGhostDrawn"/>).
        /// Its teardown is its own next frame's.</summary>
        private void ReleaseDockedHoldTo(int i, in GhostPlaybackLogic.LoopUnit unit)
        {
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (plan.DockedHoldNextIndex == i && IsGhostDrawn(i) && IsGhostDrawn(plan.CarrierIndex)
                    && ghostStates[plan.CarrierIndex].dockedHold != null)
                    DeactivateGhostMesh(ghostStates[plan.CarrierIndex]);
        }

        private static void EndDockedHold(
            int i, IPlaybackTrajectory traj, LoopStationApproachPlan plan, StationApproachRuntime rt, double loopUT)
        {
            if (!rt.HoldActive)
                return;
            LogDockedHold("end", i, traj, plan, rt, loopUT);
            rt.HoldActive = false;
            rt.Stretch = StationApproachStretch.None;
        }

        private static void LogDockedHold(
            string what, int i, IPlaybackTrajectory traj, LoopStationApproachPlan plan, StationApproachRuntime rt, double loopUT)
        {
            var ic = CultureInfo.InvariantCulture;
            bool have = GhostPlaybackLogic.TryGetDockOffset(plan, traj, out Vector3d offset, out Quaternion _);
            ParsekLog.Info(LoopStationAnchor.Tag,
                "docked hold " + what + ": member=#" + i.ToString(ic) + " \"" + (traj?.VesselName ?? "?") + "\""
                    + " cycle=" + rt.Cycle.ToString(ic)
                    + " from=" + plan.DockUT.ToString("F2", ic) + " to=" + plan.DockedHoldEndUT.ToString("F2", ic)
                    + " loopUT=" + loopUT.ToString("F2", ic)
                    + " station pid=" + plan.StationPid.ToString(ic)
                    + " offset=" + FormatMeters(have ? offset.magnitude : double.NaN)
                    + " next=#" + plan.DockedHoldNextIndex.ToString(ic));
        }

        // The merged recording is hidden for the live station from the dock on, and nothing stands there.
        private void LogDockedHoldRefusal(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, LoopStationApproachPlan plan,
            StationApproachRuntime rt, double currentUT, long unitCycle, double loopUT,
            GhostPlaybackLogic.UnitMemberRenderDecision decision)
        {
            if (rt.HoldRefusalLogged || rt.Cycle != unitCycle || plan.HiddenAfterDockMembers.Length == 0
                || decision != GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow
                || !(loopUT > plan.DockUT) || loopUT >= plan.DockedHoldEndUT || !IsStationLiveThisFrame(plan, currentUT))
                return;
            rt.HoldRefusalLogged = true;
            ParsekLog.Info(LoopStationAnchor.Tag,
                "docked hold refused: member=#" + i.ToString(CultureInfo.InvariantCulture)
                    + " \"" + (traj?.VesselName ?? "?") + "\" cycle=" + rt.Cycle.ToString(CultureInfo.InvariantCulture)
                    + " reason=" + (plan.Mode == StationApproachMode.TimingOnly ? "no recorded place on the live station (timing only)"
                        : double.IsNaN(plan.DockedHoldEndUT) ? "no docked piece of the run holds the ship"
                        : !GhostPlaybackLogic.MayStandOnStation(unit, i, plan, currentUT) ? "the launch does not meet the station"
                        : "outside the hold")
                    + " (nothing is drawn while the ship is docked)");
        }
    }
}
