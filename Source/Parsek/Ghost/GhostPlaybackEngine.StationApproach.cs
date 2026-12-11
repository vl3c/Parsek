using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Looped station dock step 5 (LoopStationAnchor): the engine side of a station-locked mission
    // unit's approach. The carrier member is drawn at a skewed recorded UT (lead stretch) and,
    // inside its foreign-anchored section, blended onto the live station (hand-over) and held on
    // it to the dock (final); the members after the dock stay undrawn while the live station
    // exists. A unit with no StationApproach plan never reaches any of this.
    internal partial class GhostPlaybackEngine
    {
        /// <summary>Per carrier member: the stretch and measures of the cycle being drawn.</summary>
        internal sealed class StationApproachRuntime
        {
            internal long Cycle = long.MinValue;
            internal StationApproachStretch Stretch = StationApproachStretch.None;
            internal bool StationLost;
            internal bool DockLogged;
            internal int Samples;
            internal Vector3d R0, R1;
            internal double T0, T1;
            internal double MaxSeamJumpMeters;
            internal double LastDistanceMeters = double.NaN;
            internal double LastRecordedOffsetMeters = double.NaN;
            internal double LastPositionUT = double.NaN;
            internal double LastSkewSeconds;
            internal double LastLeftoverSeconds = double.NaN;
            internal double LastAppliedLeftoverSeconds = double.NaN;
            internal bool HavePrevStep;
            internal Vector3d PrevRelative;
            internal Vector3d PrevOffset;
            internal double MaxFinalStepExcessMeters = double.NaN;
            internal int FinalStepFrames;

            internal void ResetForCycle(long cycle)
            {
                Cycle = cycle;
                Stretch = StationApproachStretch.None;
                StationLost = false;
                DockLogged = false;
                Samples = 0;
                MaxSeamJumpMeters = 0.0;
                LastDistanceMeters = double.NaN;
                LastRecordedOffsetMeters = double.NaN;
                LastPositionUT = double.NaN;
                LastSkewSeconds = 0.0;
                LastLeftoverSeconds = double.NaN;
                LastAppliedLeftoverSeconds = double.NaN;
                HavePrevStep = false;
                MaxFinalStepExcessMeters = double.NaN;
                FinalStepFrames = 0;
            }
        }

        private readonly Dictionary<int, StationApproachRuntime> stationApproachRuntime =
            new Dictionary<int, StationApproachRuntime>();

        // Set only around the carrier's (6) render call: the frame the relative-section dispatch
        // routes to the station approach positioner, and what that positioner measured.
        private bool stationApproachDrawActive;
        private int stationApproachDrawIndex = -1;
        private LoopStationApproachFrame stationApproachDrawFrame;
        private bool stationApproachDrawMeasured;
        private StationApproachMeasure stationApproachDrawMeasure;

        // One live-station read per frame for the after-dock hide (keyed on the raw frame UT).
        private double stationLiveCacheUT = double.NaN;
        private uint stationLiveCachePid;
        private string stationLiveCacheGuid;
        private bool stationLiveCacheValue;

        internal IReadOnlyDictionary<int, StationApproachRuntime> StationApproachRuntimeForTesting
            => stationApproachRuntime;

        private void ResetStationApproachRuntime()
        {
            stationApproachRuntime.Clear();
            stationApproachDrawActive = false;
            stationApproachDrawIndex = -1;
            stationApproachDrawMeasured = false;
            stationLiveCacheUT = double.NaN;
        }

        /// <summary>
        /// The approach frame of member <paramref name="memberIndex"/> at shared loop time
        /// <paramref name="spanLoopUT"/>: <see cref="StationApproachStretch.None"/> (skew 0,
        /// PositionUT = loopUT) unless the unit carries a plan, the member is its carrier, and the
        /// schedule resolves the active launch's stored leftover. Pure over the unit.
        /// </summary>
        internal static LoopStationApproachFrame ResolveStationApproachFrame(
            in GhostPlaybackLogic.LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT)
        {
            LoopStationApproachPlan plan = unit.StationApproach;
            var none = new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.None,
                PositionUT = spanLoopUT,
                LeftoverSeconds = double.NaN,
                AppliedLeftoverSeconds = double.NaN,
                SectionIndex = -1,
            };
            if (plan == null || plan.CarrierIndex != memberIndex)
                return none;
            MissionRelaunchSchedule schedule = unit.RelaunchSchedule;
            if (schedule == null
                || !schedule.TryResolveActiveLaunch(currentUT, out _, out long cycleIndex)
                || !schedule.TryGetStationLeftoverSeconds(cycleIndex, out double leftover))
                return none;
            return LoopStationAnchor.ComputeFrame(plan, spanLoopUT, leftover);
        }

        /// <summary>
        /// Before step (3): the carrier's frame (a timing-only ship whose skewed clock reached the
        /// dock hides as docked), the dock line when the carrier's window closes, and the
        /// after-dock hide of the members that descend from the dock while the live station
        /// exists. Leaves <paramref name="decision"/> untouched on a unit with no plan.
        /// </summary>
        private LoopStationApproachFrame ApplyStationApproachBeforeHide(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, FrameContext ctx,
            long unitCycle, double spanLoopUT,
            ref GhostPlaybackLogic.UnitMemberRenderDecision decision)
        {
            LoopStationApproachPlan plan = unit.StationApproach;
            var frame = new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.None,
                PositionUT = spanLoopUT,
                SectionIndex = -1,
            };
            if (plan == null)
                return frame;

            if (i == plan.CarrierIndex)
            {
                StationApproachRuntime rt = GetStationApproachRuntime(i);
                if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render)
                {
                    if (rt.Cycle != unitCycle)
                        rt.ResetForCycle(unitCycle);
                    frame = ResolveStationApproachFrame(unit, i, ctx.currentUT, spanLoopUT);
                    if (frame.Stretch == StationApproachStretch.Docked)
                    {
                        if (rt.Stretch != StationApproachStretch.Docked)
                            LogStationApproachTransition(i, traj, plan, rt, frame, spanLoopUT, double.NaN);
                        rt.Stretch = StationApproachStretch.Docked;
                        LogStationDockReached(i, traj, plan, rt, "skewed-clock");
                        decision = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
                    }
                }
                else if (rt.Cycle == unitCycle && !rt.DockLogged
                         && rt.Stretch != StationApproachStretch.None
                         && !double.IsNaN(plan.DockUT)
                         && spanLoopUT >= plan.DockUT - LoopTiming.BoundaryEpsilon)
                {
                    LogStationDockReached(i, traj, plan, rt, "window-end");
                    rt.Stretch = StationApproachStretch.None;
                }
                return frame;
            }

            if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render
                && plan.IsHiddenAfterDock(i)
                && IsStationLiveThisFrame(plan, ctx.currentUT))
            {
                decision = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
                ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag,
                    "after-dock-hide-" + i.ToString(CultureInfo.InvariantCulture),
                    "after-dock hide: member=#" + i.ToString(CultureInfo.InvariantCulture)
                        + " \"" + (traj?.VesselName ?? "?") + "\" cycle="
                        + unitCycle.ToString(CultureInfo.InvariantCulture)
                        + " loopUT=" + spanLoopUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " station pid=" + plan.StationPid.ToString(CultureInfo.InvariantCulture)
                        + " is live (the docked ship and the station after the dock stay undrawn)",
                    5.0);
            }
            return frame;
        }

        private StationApproachRuntime GetStationApproachRuntime(int i)
        {
            if (!stationApproachRuntime.TryGetValue(i, out StationApproachRuntime rt))
            {
                rt = new StationApproachRuntime();
                stationApproachRuntime[i] = rt;
            }
            return rt;
        }

        private bool IsStationLiveThisFrame(LoopStationApproachPlan plan, double frameUT)
        {
            if (stationLiveCacheUT == frameUT && stationLiveCachePid == plan.StationPid
                && string.Equals(stationLiveCacheGuid, plan.StationGuid, StringComparison.Ordinal))
                return stationLiveCacheValue;
            var sap = positioner as IStationApproachPositioner;
            bool live = sap != null && sap.IsStationLive(plan.StationPid, plan.StationGuid);
            stationLiveCacheUT = frameUT;
            stationLiveCachePid = plan.StationPid;
            stationLiveCacheGuid = plan.StationGuid;
            stationLiveCacheValue = live;
            return live;
        }

        /// <summary>Arms the relative-section dispatch for the carrier's render call.</summary>
        private void BeginStationApproachDraw(int i, in LoopStationApproachFrame frame)
        {
            stationApproachDrawActive = true;
            stationApproachDrawIndex = i;
            stationApproachDrawFrame = frame;
            stationApproachDrawMeasured = false;
            stationApproachDrawMeasure = default;
            if (stationApproachRuntime.TryGetValue(i, out StationApproachRuntime rt) && rt.StationLost)
                stationApproachDrawFrame.Weight = 0.0;
        }

        private void EndStationApproachDraw()
        {
            stationApproachDrawActive = false;
            stationApproachDrawIndex = -1;
        }

        /// <summary>
        /// The relative-section dispatch's station approach route: a hand-over or final frame of
        /// the carrier whose drawn UT is inside the plan's section goes to the positioner's
        /// station approach (body-fixed sample blended onto the live station). False leaves the
        /// ordinary chain (the foreign section's body-fixed frames).
        /// </summary>
        private bool TryPositionStationApproachSection(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            RelativeSectionPlaybackTarget target)
        {
            if (!stationApproachDrawActive || stationApproachDrawIndex != index
                || !stationApproachDrawFrame.IsLiveStretch
                || target.SectionIndex != stationApproachDrawFrame.SectionIndex)
                return false;
            var sap = positioner as IStationApproachPositioner;
            if (sap == null)
                return false;
            if (!sap.TryPositionStationApproach(
                    index, traj, state, stationApproachDrawFrame, target.SectionIndex, target.Section,
                    out StationApproachMeasure measure))
                return false;
            stationApproachDrawMeasured = true;
            stationApproachDrawMeasure = measure;
            return true;
        }

        /// <summary>
        /// After the carrier's render: reads the ghost against the live station (the positioner's
        /// own measure on a live frame, a separate read on a lead frame), marks a station lost
        /// mid-cycle, tracks the seam-continuity witness and the final stretch's step check, and
        /// logs a stretch transition.
        /// </summary>
        private void ObserveStationApproachAfterRender(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, FrameContext ctx,
            double spanLoopUT, in LoopStationApproachFrame frame, GhostPlaybackState state)
        {
            LoopStationApproachPlan plan = unit.StationApproach;
            if (plan == null || !stationApproachRuntime.TryGetValue(i, out StationApproachRuntime rt))
                return;

            bool measured = false;
            StationApproachMeasure measure = default;
            if (stationApproachDrawMeasured)
            {
                measured = true;
                measure = stationApproachDrawMeasure;
            }
            else if (state?.ghost != null && positioner is IStationApproachPositioner sap
                     && sap.TryMeasureStation(plan.StationPid, plan.StationGuid, state, out measure))
            {
                measured = true;
            }

            if (frame.IsLiveStretch && stationApproachDrawMeasured && !measure.StationLive && !rt.StationLost)
            {
                rt.StationLost = true;
                ParsekLog.Info(LoopStationAnchor.Tag,
                    "station lost mid-cycle: member=#" + i.ToString(CultureInfo.InvariantCulture)
                        + " \"" + (traj?.VesselName ?? "?") + "\" cycle="
                        + rt.Cycle.ToString(CultureInfo.InvariantCulture)
                        + " station pid=" + plan.StationPid.ToString(CultureInfo.InvariantCulture)
                        + " loopUT=" + spanLoopUT.ToString("F2", CultureInfo.InvariantCulture)
                        + "; body-fixed frames for the rest of this cycle");
            }

            double seamJump = double.NaN;
            if (measured && measure.StationLive)
            {
                Vector3d rel = measure.RelativeToStation;
                if (rt.Samples >= 2 && frame.Stretch != rt.Stretch)
                {
                    seamJump = LoopStationAnchor.ExtrapolationJumpMeters(
                        rt.R0, rt.T0, rt.R1, rt.T1, rel, ctx.currentUT);
                    if (!double.IsNaN(seamJump) && seamJump > rt.MaxSeamJumpMeters)
                        rt.MaxSeamJumpMeters = seamJump;
                }
                if (rt.Samples == 0 || ctx.currentUT > rt.T1)
                {
                    rt.R0 = rt.R1; rt.T0 = rt.T1;
                    rt.R1 = rel; rt.T1 = ctx.currentUT;
                    if (rt.Samples < 2) rt.Samples++;
                }
                rt.LastDistanceMeters = measure.DistanceMeters;
                rt.LastRecordedOffsetMeters = measure.RecordedOffsetMeters;

                if (frame.Stretch == StationApproachStretch.Final && measure.HasRecordedOffset)
                {
                    if (rt.HavePrevStep)
                    {
                        double step = (rel - rt.PrevRelative).magnitude;
                        double allowed = (measure.RecordedOffset - rt.PrevOffset).magnitude * 1.05 + 0.5;
                        double excess = step - allowed;
                        if (double.IsNaN(rt.MaxFinalStepExcessMeters) || excess > rt.MaxFinalStepExcessMeters)
                            rt.MaxFinalStepExcessMeters = excess;
                        rt.FinalStepFrames++;
                    }
                    rt.HavePrevStep = true;
                    rt.PrevRelative = rel;
                    rt.PrevOffset = measure.RecordedOffset;
                }
                else
                {
                    rt.HavePrevStep = false;
                }
            }
            else
            {
                rt.LastDistanceMeters = double.NaN;
                rt.HavePrevStep = false;
            }

            rt.LastPositionUT = frame.PositionUT;
            rt.LastSkewSeconds = frame.SkewSeconds;
            rt.LastLeftoverSeconds = frame.LeftoverSeconds;
            rt.LastAppliedLeftoverSeconds = frame.AppliedLeftoverSeconds;

            if (frame.Stretch != rt.Stretch)
            {
                LogStationApproachTransition(i, traj, plan, rt, frame, spanLoopUT, seamJump);
                rt.Stretch = frame.Stretch;
            }

            ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag,
                "frame-" + i.ToString(CultureInfo.InvariantCulture),
                "frame member=#" + i.ToString(CultureInfo.InvariantCulture)
                    + " stretch=" + frame.Stretch.ToString()
                    + " loopUT=" + spanLoopUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " positionUT=" + frame.PositionUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " skew=" + frame.SkewSeconds.ToString("F3", CultureInfo.InvariantCulture)
                    + " weight=" + frame.Weight.ToString("F3", CultureInfo.InvariantCulture)
                    + " distance=" + FormatMeters(measured && measure.StationLive ? measure.DistanceMeters : double.NaN)
                    + " handOverGap=" + FormatMeters(measured ? measure.HandOverGapMeters : double.NaN)
                    + (rt.StationLost ? " stationLost" : ""),
                2.0);
        }

        private static void LogStationApproachTransition(
            int i, IPlaybackTrajectory traj, LoopStationApproachPlan plan, StationApproachRuntime rt,
            in LoopStationApproachFrame frame, double spanLoopUT, double seamJump)
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(LoopStationAnchor.Tag,
                "stretch " + rt.Stretch.ToString() + "->" + frame.Stretch.ToString()
                    + " member=#" + i.ToString(ic)
                    + " \"" + (traj?.VesselName ?? "?") + "\""
                    + " cycle=" + rt.Cycle.ToString(ic)
                    + " mode=" + plan.Mode.ToString()
                    + " loopUT=" + spanLoopUT.ToString("F2", ic)
                    + " positionUT=" + frame.PositionUT.ToString("F2", ic)
                    + " skew=" + frame.SkewSeconds.ToString("F3", ic)
                    + " leftover=" + FormatSeconds(frame.LeftoverSeconds)
                    + " applied=" + FormatSeconds(frame.AppliedLeftoverSeconds)
                    + (frame.LeftoverClamped ? " clamped" : "")
                    + " seamJump=" + FormatMeters(seamJump)
                    + " distance=" + FormatMeters(rt.LastDistanceMeters));
        }

        private static void LogStationDockReached(
            int i, IPlaybackTrajectory traj, LoopStationApproachPlan plan, StationApproachRuntime rt, string origin)
        {
            if (rt.DockLogged)
                return;
            rt.DockLogged = true;
            var ic = CultureInfo.InvariantCulture;
            double delta = !double.IsNaN(rt.LastDistanceMeters) && !double.IsNaN(rt.LastRecordedOffsetMeters)
                ? rt.LastDistanceMeters - rt.LastRecordedOffsetMeters
                : double.NaN;
            ParsekLog.Info(LoopStationAnchor.Tag,
                "dock reached: member=#" + i.ToString(ic)
                    + " \"" + (traj?.VesselName ?? "?") + "\""
                    + " cycle=" + rt.Cycle.ToString(ic)
                    + " mode=" + plan.Mode.ToString()
                    + " origin=" + origin
                    + " dockUT=" + plan.DockUT.ToString("F2", ic)
                    + " positionUT=" + FormatSeconds(rt.LastPositionUT)
                    + " ghostToStation=" + FormatMeters(rt.LastDistanceMeters)
                    + " recorded=" + FormatMeters(rt.LastRecordedOffsetMeters)
                    + " delta=" + FormatMeters(delta)
                    + " maxSeamJump=" + FormatMeters(rt.MaxSeamJumpMeters)
                    + " maxFinalStepExcess=" + FormatMeters(rt.MaxFinalStepExcessMeters)
                    + " finalStepFrames=" + rt.FinalStepFrames.ToString(ic)
                    + " leftover=" + FormatSeconds(rt.LastLeftoverSeconds)
                    + " applied=" + FormatSeconds(rt.LastAppliedLeftoverSeconds)
                    + " skewAtEnd=" + rt.LastSkewSeconds.ToString("F3", ic)
                    + (rt.StationLost ? " stationLost" : ""));
        }

        private static string FormatMeters(double v)
            => double.IsNaN(v) || double.IsInfinity(v) ? "n/a" : v.ToString("F2", CultureInfo.InvariantCulture) + "m";

        private static string FormatSeconds(double v)
            => double.IsNaN(v) || double.IsInfinity(v) ? "n/a" : v.ToString("F3", CultureInfo.InvariantCulture);
    }
}
