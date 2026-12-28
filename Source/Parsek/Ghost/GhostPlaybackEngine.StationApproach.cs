using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Looped station dock step 5 (LoopStationAnchor): the engine side of a station-locked mission
    // unit's approach. The carrier member is drawn at a skewed recorded UT (lead stretch) and,
    // inside its foreign-anchored section, blended onto the live station (hand-over) and held on
    // it to the dock (final) and, docked, to its undock (GhostPlaybackEngine.StationDockedHold.cs);
    // the members after the dock stay undrawn while the live station exists. A unit with no
    // StationApproach plan never reaches any of this.
    // The watch hand-off and the end of a watched line read the same hide
    // (IsUnitMemberHiddenByStationApproach): a member the rule hides is not live for the camera, so
    // a watch on the docking ship stays on it while it is held docked, and takes the ordinary end
    // hold where the hold ends with no drawn piece of the ship after it.
    internal partial class GhostPlaybackEngine : IStationApproachLiveQuery
    {
        /// <summary>Per carrier recording: the stretch and measures of the cycle being drawn.</summary>
        internal sealed class StationApproachRuntime
        {
            /// <summary>The composed rate-limit key of the carrier's frame line (built once).</summary>
            internal string FrameLogKey;
            internal int FrameLogIndex = -1;
            internal long Cycle = long.MinValue;
            /// <summary>The launch UT of <see cref="Cycle"/>: a rebuild that moves the launch at
            /// that index starts the cycle's runtime afresh.</summary>
            internal double LaunchUT = double.NaN;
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
            /// <summary>The docked hold of this cycle (GhostPlaybackEngine.StationDockedHold.cs).</summary>
            internal bool HoldActive;
            internal bool HoldRefusalLogged;
            internal double HoldLingerUntilUT = double.NaN;

            internal void ResetForCycle(long cycle, double launchUT)
            {
                Cycle = cycle;
                LaunchUT = launchUT;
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
                HoldActive = false;
                HoldRefusalLogged = false;
                HoldLingerUntilUT = double.NaN;
            }

            /// <summary>True when this runtime belongs to cycle <paramref name="cycle"/> of the
            /// launch at <paramref name="launchUT"/>.</summary>
            internal bool IsCycleOf(long cycle, double launchUT)
                => Cycle == cycle
                    && (LaunchUT == launchUT || (double.IsNaN(LaunchUT) && double.IsNaN(launchUT)));
        }

        // Keyed by the carrier's recording id, never by its committed index, so an insert or a
        // removal in the committed list (which shifts every index above it) cannot hand one
        // recording's cycle state (a lost station, the dock line) to another.
        private readonly Dictionary<string, StationApproachRuntime> stationApproachRuntime =
            new Dictionary<string, StationApproachRuntime>(StringComparer.Ordinal);

        // The composed rate-limit keys of the after-dock hide line, one per member index, built
        // once so a hidden member's per-frame call allocates nothing.
        private readonly Dictionary<int, string> afterDockHideLogKeys = new Dictionary<int, string>();

        // Set only around the carrier's (6) render call: the frame the relative-section dispatch
        // routes to the station approach positioner, and what that positioner measured.
        private bool stationApproachDrawActive;
        // What the engine was given to draw, before a launch borrows its recording's samples.
        private IPlaybackTrajectory stationApproachDrawFlown;
        private int stationApproachDrawIndex = -1;
        private LoopStationApproachFrame stationApproachDrawFrame;
        private bool stationApproachDrawMeasured;
        private StationApproachMeasure stationApproachDrawMeasure;
        private bool stationApproachDrawStationLost;

        // One live-station read per frame for the after-dock hide (keyed on the raw frame UT), in
        // three places so the stations of one run do not push each other out within a frame.
        private struct StationLiveReading
        {
            internal double UT;
            internal uint Pid;
            internal string Guid;
            internal bool Live;
        }

        private readonly StationLiveReading[] stationLiveCache =
        {
            // The start station, the destination and the later docks; those past the end share the last one.
            new StationLiveReading { UT = double.NaN }, new StationLiveReading { UT = double.NaN },
            new StationLiveReading { UT = double.NaN }, new StationLiveReading { UT = double.NaN },
            new StationLiveReading { UT = double.NaN }, new StationLiveReading { UT = double.NaN },
        };

        internal IReadOnlyDictionary<string, StationApproachRuntime> StationApproachRuntimeForTesting
            => stationApproachRuntime;

        private void ResetStationApproachRuntime()
        {
            stationApproachRuntime.Clear();
            ResetStationApproachDrawState();
        }

        private void ResetStationApproachDrawState()
        {
            stationApproachDrawActive = false;
            stationApproachDrawFlown = null;
            stationApproachDrawIndex = -1;
            stationApproachDrawMeasured = false;
            stationApproachDrawStationLost = false;
            for (int i = 0; i < stationLiveCache.Length; i++)
                stationLiveCache[i].UT = double.NaN;
        }

        /// <summary>
        /// A unit rebuild (<see cref="SetLoopUnits"/> with a new set): keeps the runtime of each
        /// carrier whose approach the new set draws the same way
        /// (<see cref="LoopStationApproachPlan.IsSameApproach"/> on the plans naming it in both
        /// sets) and drops the rest. A rebuild mid-approach (a station re-read, a released later
        /// launch) then keeps its stretch, its dock line, a station lost this cycle and the seam
        /// witness instead of starting the stretch again; a launch the rebuild moved resets at
        /// the next frame (<see cref="StationApproachRuntime.IsCycleOf"/>).
        /// </summary>
        private void RetainStationApproachRuntime(
            GhostPlaybackLogic.LoopUnitSet previous, GhostPlaybackLogic.LoopUnitSet current)
        {
            ResetStationApproachDrawState();
            if (stationApproachRuntime.Count == 0)
                return;
            int kept = 0;
            int dropped = 0;
            List<string> drop = null;
            string firstDrop = null;
            foreach (KeyValuePair<string, StationApproachRuntime> kv in stationApproachRuntime)
            {
                LoopStationApproachPlan before = FindApproachPlanForCarrier(previous, kv.Key);
                LoopStationApproachPlan after = FindApproachPlanForCarrier(current, kv.Key);
                if (before != null && before.IsSameApproach(after))
                {
                    kept++;
                    continue;
                }
                if (drop == null)
                    drop = new List<string>();
                drop.Add(kv.Key);
                firstDrop = firstDrop
                    ?? (before == null ? "no plan before" : before.FirstDifference(after));
                dropped++;
            }
            if (drop != null)
                for (int i = 0; i < drop.Count; i++)
                    stationApproachRuntime.Remove(drop[i]);
            ParsekLog.Verbose(LoopStationAnchor.Tag,
                "unit set replaced: kept " + kept.ToString(CultureInfo.InvariantCulture)
                    + " station approach runtime(s) whose approach is unchanged, dropped "
                    + dropped.ToString(CultureInfo.InvariantCulture)
                    + (firstDrop != null ? " (" + firstDrop + ")" : ""));
        }

        /// <summary>The station approach plan whose carrier is <paramref name="carrierId"/> in
        /// <paramref name="set"/>, or null. Pure.</summary>
        internal static LoopStationApproachPlan FindApproachPlanForCarrier(
            GhostPlaybackLogic.LoopUnitSet set, string carrierId)
        {
            if (set == null || string.IsNullOrEmpty(carrierId))
                return null;
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit> kv in set.UnitsByOwner)
            {
                for (LoopStationApproachPlan plan = kv.Value.StationApproach; plan != null; plan = plan.Next)
                    if (string.Equals(plan.CarrierRecordingId, carrierId, StringComparison.Ordinal))
                        return plan;
            }
            return null;
        }

        /// <summary>The runtime key of a carrier: its recording id (the plan's when the
        /// trajectory names none).</summary>
        private static string StationApproachKey(IPlaybackTrajectory traj, LoopStationApproachPlan plan)
            => traj?.RecordingId ?? plan?.CarrierRecordingId ?? string.Empty;

        /// <summary>
        /// True when the station approach rule hides member <paramref name="memberIndex"/> of
        /// <paramref name="unit"/> this frame, whatever its window says: a member after the dock
        /// while the live station exists, or the carrier of a timing-only plan whose skewed clock
        /// reached the dock while the live station exists (it docked early and is hidden for the
        /// rest of its window). The watch
        /// hand-off and the end of a watched line read it, so the camera never moves to (or waits
        /// on) a member that is not drawn. False on a unit with no plan and on an overlapping unit
        /// (its members never take the approach). Reads the live station once per frame.
        /// </summary>
        internal bool IsUnitMemberHiddenByStationApproach(
            in GhostPlaybackLogic.LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT)
            => GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(unit, memberIndex, currentUT, spanLoopUT, this);

        bool IStationApproachLiveQuery.IsStationLive(LoopStationApproachPlan plan, double frameUT)
            => IsStationLiveThisFrame(plan, frameUT);

        /// <summary>
        /// True when the watched carrier's line ends at the station dock this frame: the station
        /// approach rule hides it (timing only, docked early), or the loop clock reached the dock
        /// while the live station exists (asked once no docked hold draws it any more). Its end hold
        /// then keeps the ship undrawn with the camera where the ship was last drawn, instead of redrawing it at
        /// the recorded dock spot, which the live station need not be near.
        /// </summary>
        internal bool IsWatchedLineEndAtStationDock(
            in GhostPlaybackLogic.LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(memberIndex);
            if (plan == null || GhostPlaybackLogic.UnitMemberOverlaps(unit)
                || !GhostPlaybackLogic.LaunchMeetsStation(unit, plan, currentUT))
                return false;
            if (IsUnitMemberHiddenByStationApproach(unit, memberIndex, currentUT, spanLoopUT))
                return true;
            return !double.IsNaN(plan.DockUT)
                && spanLoopUT >= plan.DockUT - LoopTiming.BoundaryEpsilon
                && IsStationLiveThisFrame(plan, currentUT);
        }

        /// <summary>
        /// The body-fixed shift of a ship drawn at an approach frame's recorded instant, with
        /// <paramref name="knobShiftSeconds"/> the member's own at the span clock. A path that turns with a station takes
        /// the skew at that station's rate and not at the planet's, so it is read at the drawn instant itself, as the map
        /// does (<see cref="GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds"/>). Pure.
        /// </summary>
        internal static double ResolveApproachShiftSeconds(
            in GhostPlaybackLogic.LoopUnit unit, int memberIndex, double currentUT, double knobShiftSeconds,
            ref LoopStationApproachFrame frame)
        {
            LoopPathTurn turn = unit.TakesLaunchCut ? null : unit.Launches.PathTurn;
            if (turn != null && !ReferenceEquals(turn, LoopPathTurn.WithGround) && unit.Launches.TurnsItsPathAt(currentUT))
                knobShiftSeconds = frame.SkewSeconds + frame.WrapSeconds
                    + unit.Launches.PlanetTurnSeconds(currentUT, frame.PositionUT, onStationClock: true, member: memberIndex);
            frame.KnobShiftSeconds = knobShiftSeconds;
            return frame.BodyFixedShiftSeconds;
        }

        /// <summary>
        /// The approach frame of member <paramref name="memberIndex"/> at shared loop time
        /// <paramref name="spanLoopUT"/>: <see cref="StationApproachStretch.None"/> (skew 0,
        /// PositionUT = loopUT) unless the unit carries a plan, the member is its carrier, and the
        /// schedule resolves the active launch's stored leftover. Pure over the unit.
        /// </summary>
        internal static LoopStationApproachFrame ResolveStationApproachFrame(
            in GhostPlaybackLogic.LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT)
            => ResolveStationApproachFrame(unit, memberIndex, currentUT, spanLoopUT, out _);

        /// <summary>
        /// <see cref="ResolveStationApproachFrame(in GhostPlaybackLogic.LoopUnit, int, double, double)"/>,
        /// plus the active launch's UT (NaN when the frame is None for want of a launch). The
        /// frame is read on the launch's own timeline
        /// (<see cref="GhostPlaybackLogic.ResolveLaunchApproachTimeline"/>), so a knob launch whose
        /// last parking rev plays d more times runs its lead once, on the pass that meets the
        /// station.
        /// </summary>
        internal static LoopStationApproachFrame ResolveStationApproachFrame(
            in GhostPlaybackLogic.LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT,
            out double launchUT)
        {
            launchUT = double.NaN;
            LoopStationApproachPlan plan = unit.StationApproachOf(memberIndex);
            var none = new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.None,
                PositionUT = spanLoopUT,
                LeftoverSeconds = double.NaN,
                AppliedLeftoverSeconds = double.NaN,
                SectionIndex = -1,
                LastSectionIndex = -1,
                DockUT = double.NaN,
            };
            if (plan == null)
                return none;
            if (!unit.Launches.TryGetActiveStationLeftover(
                    currentUT, plan.LaterDock, out long launch, out double leftover))
                return none;
            if (plan.IsStartDock || GhostPlaybackLogic.CoastArrivesOnTime(unit, plan, launch))
                leftover = 0.0;
            launchUT = unit.Launches.LaunchUT(launch);
            GhostPlaybackLogic.LoopApproachTimeline timeline = GhostPlaybackLogic.ResolveLaunchApproachTimeline(
                unit.Launches, currentUT, unit.SpanStartUT, unit.SpanEndUT, spanLoopUT,
                GhostPlaybackLogic.ComputeUnitCoastLeadSeconds(unit, currentUT, spanLoopUT));
            return GhostPlaybackLogic.ComputeStationApproachFrame(
                plan, spanLoopUT, leftover, timeline, unit.Launches.ComesTurnedToDock(currentUT, plan.DockUT));
        }

        /// <summary>
        /// The start station a station approach carrier's in-tree Relative sections are drawn
        /// against where the recording had it (<see cref="StartStationPhase"/>): the unit's
        /// station ladder start station when the unit carries a plan and
        /// <paramref name="memberIndex"/> is its carrier, on every frame of the carrier's flight
        /// (from its departure, so the ship never jumps when its lead starts), else unset (a
        /// mission loop's plan, which has no ladder, keeps the live station as it is). The carrier
        /// of a later dock too, read as the station was at that dock (the dock it flies to picks the
        /// reading): on the way back the approach's hand-over closes from that place onto the live start station, and a launch that does not meet the dock leaves it unset.
        /// Pure over the unit.
        /// </summary>
        internal static StartStationPhase ResolveCarrierStartStationPhase(
            in GhostPlaybackLogic.LoopUnit unit, int memberIndex, double currentUT = double.NaN)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(memberIndex);
            if (plan == null
                || !GhostPlaybackLogic.LaunchMeetsStation(unit, plan, currentUT)
                || !unit.Launches.TryGetStartStation(
                    out uint pid, out double bias, out double period, plan.DockUT))
                return default(StartStationPhase);
            return new StartStationPhase(pid, unit.Launches.ComesTurnedToDock(currentUT, plan.DockUT) ? double.NaN : bias, period);
        }

        /// <summary>
        /// Before step (3): the carrier's frame (a timing-only ship whose skewed clock reached the
        /// dock hides as docked), the dock line when the carrier's window closes, the docked hold
        /// after it (<see cref="TryHoldOnStation"/>: the carrier renders on at its dock instant, which
        /// <paramref name="spanLoopUT"/> then reads), and the after-dock hide of the members that
        /// descend from the dock while the live station exists, and of a station of another mission past the
        /// end of its recording. Leaves <paramref name="decision"/> untouched on a unit with neither.
        /// </summary>
        private LoopStationApproachFrame ApplyStationApproachBeforeHide(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, FrameContext ctx,
            long unitCycle, ref double spanLoopUT,
            ref GhostPlaybackLogic.UnitMemberRenderDecision decision)
        {
            var frame = new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.None,
                PositionUT = spanLoopUT,
                SectionIndex = -1,
                LastSectionIndex = -1,
                DockUT = double.NaN,
            };
            // The start station's own piece once the ship circles away from it, whatever the plan.
            if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render
                && !GhostPlaybackLogic.UnitMemberOverlaps(unit)
                && GhostPlaybackLogic.IsStartStationPieceHiddenByCircling(unit, i, ctx.currentUT, spanLoopUT))
            {
                decision = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
                return frame;
            }
            // Another mission's station past the end of its recording, while the real one is there.
            if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render
                && GhostPlaybackLogic.IsStationTailHidden(unit, i, ctx.currentUT, spanLoopUT, this, out LoopStationApproachPlan standing))
            {
                decision = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
                LogAfterDockHide(i, traj, standing, unitCycle, spanLoopUT);
                return frame;
            }
            if (unit.StationApproach == null)
                return frame;

            LoopStationApproachPlan plan = unit.StationApproachOf(i);
            if (plan != null)
            {
                StationApproachRuntime rt = GetStationApproachRuntime(StationApproachKey(traj, plan));
                if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render)
                {
                    frame = ResolveStationApproachFrame(unit, i, ctx.currentUT, spanLoopUT, out double launchUT);
                    EndDockedHold(i, traj, plan, rt, spanLoopUT);
                    if (!rt.IsCycleOf(unitCycle, launchUT))
                        rt.ResetForCycle(unitCycle, launchUT);
                    // Docked early (timing only): hidden while the live station exists; with the
                    // station gone the ship holds at its recorded dock spot (PositionUT = dock)
                    // to its window end, where the members after the dock take over as recorded.
                    if (frame.Stretch == StationApproachStretch.Docked
                        && IsStationLiveThisFrame(plan, ctx.currentUT))
                    {
                        if (rt.Stretch != StationApproachStretch.Docked)
                            LogStationApproachTransition(i, traj, plan, rt, frame, spanLoopUT, double.NaN);
                        rt.Stretch = StationApproachStretch.Docked;
                        LogStationDockReached(i, traj, plan, rt, "skewed-clock");
                        decision = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
                    }
                }
                else if (TryHoldOnStation(i, traj, unit, plan, rt, ctx, unitCycle, spanLoopUT, decision, ref frame, out double heldUT))
                {
                    spanLoopUT = heldUT;
                    decision = GhostPlaybackLogic.UnitMemberRenderDecision.Render;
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

            if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render)
                plan = GhostPlaybackLogic.FindAfterDockApproach(unit, i, ctx.currentUT);
            if (GhostPlaybackLogic.IsAfterDockMemberHiddenByStation(plan, i, ctx.currentUT, this))
            {
                decision = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
                LogAfterDockHide(i, traj, plan, unitCycle, spanLoopUT);
            }
            return frame;
        }

        private void LogAfterDockHide(
            int i, IPlaybackTrajectory traj, LoopStationApproachPlan plan, long unitCycle, double spanLoopUT)
        {
            if (ParsekLog.IsVerboseEnabled)
                ParsekLog.VerboseRateLimitedComposed(LoopStationAnchor.Tag, AfterDockHideLogKey(i),
                    new AfterDockHideLine
                    {
                        Index = i,
                        VesselName = traj?.VesselName,
                        Cycle = unitCycle,
                        LoopUT = spanLoopUT,
                        StationPid = plan.StationPid,
                    },
                    AfterDockHideLine.Format, 5.0);
        }

        private struct AfterDockHideLine
        {
            internal int Index;
            internal string VesselName;
            internal long Cycle;
            internal double LoopUT;
            internal uint StationPid;

            internal static readonly Func<AfterDockHideLine, string> Format = s =>
                "after-dock hide: member=#" + s.Index.ToString(CultureInfo.InvariantCulture)
                    + " \"" + (s.VesselName ?? "?") + "\" cycle="
                    + s.Cycle.ToString(CultureInfo.InvariantCulture)
                    + " loopUT=" + s.LoopUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " station pid=" + s.StationPid.ToString(CultureInfo.InvariantCulture)
                    + " is live (the docked ship and the station after the dock stay undrawn)";
        }

        private string AfterDockHideLogKey(int i)
        {
            if (!afterDockHideLogKeys.TryGetValue(i, out string key))
            {
                key = ParsekLog.ComposeKey(LoopStationAnchor.Tag,
                    "after-dock-hide-" + i.ToString(CultureInfo.InvariantCulture));
                afterDockHideLogKeys[i] = key;
            }
            return key;
        }

        private StationApproachRuntime GetStationApproachRuntime(string key)
        {
            if (!stationApproachRuntime.TryGetValue(key, out StationApproachRuntime rt))
            {
                rt = new StationApproachRuntime();
                stationApproachRuntime[key] = rt;
            }
            return rt;
        }

        private bool IsStationLiveThisFrame(LoopStationApproachPlan plan, double frameUT)
        {
            ref StationLiveReading reading = ref stationLiveCache[
                plan.IsStartDock ? 0 : Math.Min(1 + plan.LaterDock, stationLiveCache.Length - 1)];
            if (reading.UT == frameUT && reading.Pid == plan.StationPid
                && string.Equals(reading.Guid, plan.StationGuid, StringComparison.Ordinal))
                return reading.Live;
            var sap = positioner as IStationApproachPositioner;
            reading.Live = sap != null && sap.IsStationLive(plan.StationPid, plan.StationGuid);
            reading.UT = frameUT;
            reading.Pid = plan.StationPid;
            reading.Guid = plan.StationGuid;
            return reading.Live;
        }

        /// <summary>Arms the relative-section dispatch for the carrier's render call.</summary>
        private void BeginStationApproachDraw(int i, IPlaybackTrajectory flown, string runtimeKey, in LoopStationApproachFrame frame)
        {
            stationApproachDrawActive = true;
            stationApproachDrawFlown = flown;
            stationApproachDrawIndex = i;
            stationApproachDrawFrame = frame;
            stationApproachDrawMeasured = false;
            stationApproachDrawMeasure = default;
            stationApproachDrawStationLost = runtimeKey != null
                && stationApproachRuntime.TryGetValue(runtimeKey, out StationApproachRuntime rt) && rt.StationLost;
            if (stationApproachDrawStationLost)
                stationApproachDrawFrame.Weight = 0.0;
        }

        private void EndStationApproachDraw()
        {
            stationApproachDrawActive = false;
            stationApproachDrawFlown = null;
            stationApproachDrawIndex = -1;
            stationApproachDrawStationLost = false;
        }

        /// <summary>
        /// The section a hand-over or final frame of the carrier is drawn against: the piece of
        /// the plan's approach run (its sections <see cref="LoopStationApproachFrame.SectionIndex"/>
        /// to <see cref="LoopStationApproachFrame.RunLastSectionIndex"/>, one approach the recorder
        /// split at environment changes) that holds <paramref name="playbackUT"/>
        /// (<see cref="LoopStationAnchor.ResolveRunSectionAt"/>: a UT in a small gap between two
        /// pieces stays with the earlier one), and also the last piece past the run's end up to
        /// the dock (a run the plan builder accepted ends up to
        /// <see cref="LoopStationAnchor.SectionReachesDockToleranceSeconds"/> before the dock; the
        /// last recorded offset then holds the ship on the port). Past the end only while the
        /// station was not lost this cycle (a lost station leaves those frames to the recorded
        /// track). False for any other frame. Pure.
        /// </summary>
        internal static bool TryResolveStationApproachTarget(
            IPlaybackTrajectory traj, in LoopStationApproachFrame frame, double playbackUT, bool stationLost,
            out RelativeSectionPlaybackTarget target)
        {
            target = default;
            int last = frame.RunLastSectionIndex;
            if (!frame.IsLiveStretch || traj?.TrackSections == null || double.IsNaN(playbackUT)
                || frame.SectionIndex < 0 || last >= traj.TrackSections.Count)
                return false;
            TrackSection first = traj.TrackSections[frame.SectionIndex];
            if (playbackUT < first.startUT - LoopTiming.BoundaryEpsilon)
                return false;
            if (playbackUT > traj.TrackSections[last].endUT)
            {
                if (stationLost || double.IsNaN(frame.DockUT)
                    || playbackUT > frame.DockUT + LoopTiming.BoundaryEpsilon)
                    return false;
            }
            int pieceIndex = LoopStationAnchor.ResolveRunSectionAt(
                traj.TrackSections, frame.SectionIndex, last, playbackUT);
            if (pieceIndex < 0)
                return false;
            TrackSection piece = traj.TrackSections[pieceIndex];
            if (piece.referenceFrame != (frame.IsTurnedRound ? ReferenceFrame.Absolute : ReferenceFrame.Relative))
                return false;
            target = new RelativeSectionPlaybackTarget(traj.RecordingId, pieceIndex, piece);
            return true;
        }

        /// <summary>True when the carrier's render call is armed and its drawn UT belongs to the
        /// station approach (so the orbit-tail dispatch must not take it).</summary>
        private bool IsStationApproachDrawAt(int index, IPlaybackTrajectory traj, double playbackUT)
            => stationApproachDrawActive && stationApproachDrawIndex == index
                && TryResolveStationApproachTarget(
                    traj, stationApproachDrawFrame, playbackUT, stationApproachDrawStationLost, out _);

        /// <summary>
        /// The relative-section dispatch's station approach route: a hand-over or final frame of
        /// the carrier whose drawn UT is inside the plan's approach run goes to the positioner's
        /// station approach (body-fixed sample blended onto the live station). False leaves the
        /// ordinary chain (the foreign section's body-fixed frames).
        /// </summary>
        private bool TryPositionStationApproachSection(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            RelativeSectionPlaybackTarget target)
        {
            if (!stationApproachDrawActive || stationApproachDrawIndex != index
                || !stationApproachDrawFrame.IsLiveStretch
                || target.SectionIndex < stationApproachDrawFrame.SectionIndex
                || target.SectionIndex > stationApproachDrawFrame.RunLastSectionIndex
                || !IsForeignAnchoredRelativeDraw(traj, target.Section))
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
        /// The relative-section dispatch's route for a re-anchored plan (todo
        /// ROUTE-APPROACH-ANCHORED-TO-START-STATION): the run is recorded against another vessel,
        /// so the ordinary chain draws it first (disarmed, so it takes the path it takes outside
        /// the approach and the ship leaves the hand-over from where the lead drew it), then the
        /// positioner blends that pose onto the live station through the plan's re-anchored
        /// frames. Inside the approach where the ordinary draw finds no section (the run's last
        /// piece may end up to 1 s before the dock, two pieces may have a gap of up to 1 s) the
        /// blend still runs from the ghost's last drawn pose, so a final frame stays on the live
        /// port. A run turned round (<see cref="LoopStationApproachFrame.IsTurnedRound"/>) is recorded
        /// on the ship's own path, so that is the pose the blend starts from. True when the ship was
        /// drawn (the ordinary draw, or the blend onto a live station).
        /// </summary>
        private bool TryPositionReanchoredStationApproach(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT,
            bool suppressFx, out bool usedBodyFixedPrimary)
        {
            bool drawn;
            stationApproachDrawActive = false;
            try
            {
                drawn = TryPositionRelativeSectionAtPlaybackUT(
                    index, traj, state, playbackUT, suppressFx, out usedBodyFixedPrimary);
            }
            finally
            {
                stationApproachDrawActive = true;
            }
            if (!drawn && stationApproachDrawFrame.IsTurnedRound && traj.Points != null && traj.Points.Count >= 2)
            {
                if (!TryPositionAcrossShortHole(index, stationApproachDrawFlown, state, playbackUT))
                    positioner.InterpolateAndPosition(index, traj, state, playbackUT, suppressFx);
                drawn = true;
            }
            var sap = positioner as IStationApproachPositioner;
            if (sap != null
                && sap.TryBlendReanchoredStationApproach(
                    index, traj, state, stationApproachDrawFrame, out StationApproachMeasure measure))
            {
                stationApproachDrawMeasured = true;
                stationApproachDrawMeasure = measure;
                if (!drawn && measure.StationLive)
                {
                    ParsekLog.VerboseRateLimited(LoopStationAnchor.Tag, "reanchored-hole-" + index.ToString(CultureInfo.InvariantCulture),
                        "re-anchored approach drawn across a hole in its run: member=#" + index.ToString(CultureInfo.InvariantCulture)
                        + " ut=" + playbackUT.ToString("F2", CultureInfo.InvariantCulture)
                        + " weight=" + stationApproachDrawFrame.Weight.ToString("F3", CultureInfo.InvariantCulture)
                        + " (blended from the last drawn pose)");
                    return true;
                }
            }
            return drawn;
        }

        // Frames that belong to no section of the recording: the ship is drawn on its own path first,
        // whatever that is there (samples or a coast), and is taken towards the live station from it.
        private void TakeToTheStation(
            int i, IPlaybackTrajectory traj, GhostPlaybackState state, in LoopStationApproachFrame frame)
        {
            if (!(positioner is IStationApproachPositioner sap)
                || !sap.TryBlendReanchoredStationApproach(i, traj, state, frame, out StationApproachMeasure measure))
                return;
            stationApproachDrawMeasured = true;
            stationApproachDrawMeasure = measure;
        }

        /// <summary>
        /// After the carrier's render: reads the ghost against the live station (the positioner's
        /// own measure on a live frame, a separate read on a lead frame), marks a station lost
        /// mid-cycle, tracks the seam-continuity witness and the final stretch's step check, and
        /// logs a stretch transition.
        /// </summary>
        private void ObserveStationApproachAfterRender(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, FrameContext ctx,
            double spanLoopUT, in LoopStationApproachFrame frame, GhostPlaybackState state, bool rendered)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(i);
            if (plan == null
                || !stationApproachRuntime.TryGetValue(StationApproachKey(traj, plan), out StationApproachRuntime rt))
                return;
            if (rendered && frame.IsBesideNoSection && frame.IsLiveStretch && !rt.StationLost)
                TakeToTheStation(i, traj, state, frame);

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

            // Lost for the rest of the cycle only when the station itself is gone: a pose that could not be read on one
            // frame is read again on the next.
            if (frame.IsLiveStretch && stationApproachDrawMeasured && !measure.StationLive && !rt.StationLost
                && !IsStationLiveThisFrame(plan, ctx.currentUT))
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

            if (ParsekLog.IsVerboseEnabled)
            {
                if (rt.FrameLogKey == null || rt.FrameLogIndex != i)
                {
                    rt.FrameLogKey = ParsekLog.ComposeKey(LoopStationAnchor.Tag,
                        "frame-" + i.ToString(CultureInfo.InvariantCulture));
                    rt.FrameLogIndex = i;
                }
                ParsekLog.VerboseRateLimitedComposed(LoopStationAnchor.Tag, rt.FrameLogKey,
                    new FrameLine
                    {
                        Index = i,
                        Stretch = frame.Stretch,
                        LoopUT = spanLoopUT,
                        PositionUT = frame.PositionUT,
                        Skew = frame.SkewSeconds,
                        Weight = frame.Weight,
                        Distance = measured && measure.StationLive ? measure.DistanceMeters : double.NaN,
                        HandOverGap = measured ? measure.HandOverGapMeters : double.NaN,
                        StationLost = rt.StationLost,
                    },
                    FrameLine.Format, 2.0);
            }
        }

        private struct FrameLine
        {
            internal int Index;
            internal StationApproachStretch Stretch;
            internal double LoopUT;
            internal double PositionUT;
            internal double Skew;
            internal double Weight;
            internal double Distance;
            internal double HandOverGap;
            internal bool StationLost;

            internal static readonly Func<FrameLine, string> Format = s =>
                "frame member=#" + s.Index.ToString(CultureInfo.InvariantCulture)
                    + " stretch=" + s.Stretch.ToString()
                    + " loopUT=" + s.LoopUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " positionUT=" + s.PositionUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " skew=" + s.Skew.ToString("F3", CultureInfo.InvariantCulture)
                    + " weight=" + s.Weight.ToString("F3", CultureInfo.InvariantCulture)
                    + " distance=" + FormatMeters(s.Distance)
                    + " handOverGap=" + FormatMeters(s.HandOverGap)
                    + (s.StationLost ? " stationLost" : "");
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
                    + (rt.StationLost ? " stationLost" : "")
                    + (plan.IsLaterDock ? " station=" + plan.StationPid.ToString(ic) : ""));
        }

        /// <summary>
        /// The carrier's station approach steps of <see cref="UpdateUnitMemberPlayback"/> around a
        /// render, with the relative-section dispatch standing in for the whole render (no ghost
        /// build headless): the frame and the before-hide step (2d), the armed dispatch at the
        /// frame's drawn UT, then the after-render observation. True when the dispatch drew the
        /// frame (a false live frame is left to the recorded track). Tests only.
        /// </summary>
        internal bool DrawStationApproachCarrierForTesting(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, FrameContext ctx,
            long unitCycle, double spanLoopUT, GhostPlaybackState state, out LoopStationApproachFrame frame)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(i);
            var decision = plan != null && spanLoopUT > plan.DockUT && spanLoopUT < plan.DockedHoldEndUT
                ? GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow
                : GhostPlaybackLogic.UnitMemberRenderDecision.Render;
            frame = ApplyStationApproachBeforeHide(i, traj, unit, ctx, unitCycle, ref spanLoopUT, ref decision);
            if (decision != GhostPlaybackLogic.UnitMemberRenderDecision.Render || !frame.IsActive)
                return false;
            bool drawn;
            BeginStationApproachDraw(i, traj, StationApproachKey(traj, unit.StationApproachOf(i)), frame);
            try
            {
                drawn = TryPositionRelativeSectionAtPlaybackUT(i, traj, state, frame.PositionUT, true, out _);
            }
            finally
            {
                EndStationApproachDraw();
            }
            ObserveStationApproachAfterRender(i, traj, unit, ctx, spanLoopUT, frame, state, rendered: true);
            return drawn;
        }

        private static string FormatMeters(double v)
            => double.IsNaN(v) || double.IsInfinity(v) ? "n/a" : v.ToString("F2", CultureInfo.InvariantCulture) + "m";

        private static string FormatSeconds(double v)
            => double.IsNaN(v) || double.IsInfinity(v) ? "n/a" : v.ToString("F3", CultureInfo.InvariantCulture);
    }
}
