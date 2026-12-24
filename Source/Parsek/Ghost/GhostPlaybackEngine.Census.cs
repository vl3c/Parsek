using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The flight-scene ghost census (docs/dev/done/plans/flight-ghost-census.md): expected against drawn,
    // four times a real second while ghostRenderTracing is on, written on a change and every 10 s.
    internal partial class GhostPlaybackEngine
    {
        private struct CensusNote
        {
            internal FlightGhostCensusState State;
            internal string Reason;
        }

        // Non-null only while a census pass is reading this frame, so every note site costs one
        // null check on the other frames.
        private CensusNote[] censusNotes;
        private CensusNote[] censusNotesBuffer = new CensusNote[0];
        private int censusEntryIndex = -1;
        private float censusNextSampleRealtime = float.NegativeInfinity;
        private float censusLastLineRealtime = float.NegativeInfinity;
        private string censusLastRows;
        private readonly List<FlightGhostCensusRow> censusRows = new List<FlightGhostCensusRow>();
        private readonly Dictionary<int, float> censusUnexplainedSince = new Dictionary<int, float>();
        private readonly Dictionary<int, string> censusNamedRows = new Dictionary<int, string>();

        /// <summary>Arms this frame's reason notes when a census pass is due.</summary>
        private void BeginGhostCensusFrame(int trajectoryCount)
        {
            censusNotes = null;
            censusEntryIndex = -1;
            if (ParsekSettings.Current?.ghostRenderTracing != true)
            {
                if (censusLastRows != null) ResetGhostCensus();
                return;
            }
            float now = ReadRealtimeSinceStartup();
            if (now < censusNextSampleRealtime)
                return;
            censusNextSampleRealtime = now + (float)FlightGhostCensus.SampleSeconds;
            if (censusNotesBuffer.Length < trajectoryCount)
                censusNotesBuffer = new CensusNote[trajectoryCount];
            Array.Clear(censusNotesBuffer, 0, censusNotesBuffer.Length);
            censusNotes = censusNotesBuffer;
        }

        private void ResetGhostCensus()
        {
            censusNextSampleRealtime = float.NegativeInfinity;
            censusLastLineRealtime = float.NegativeInfinity;
            censusLastRows = null;
            censusUnexplainedSince.Clear();
            censusNamedRows.Clear();
        }

        /// <summary>
        /// Notes why the entry being updated draws nothing. The first note of an entry stands: the
        /// later ones of the same frame come from its fall-through paths.
        /// </summary>
        private void NoteCensusReason(FlightGhostCensusState state, string reason)
        {
            CensusNote[] notes = censusNotes;
            int index = censusEntryIndex;
            if (notes == null || index < 0 || index >= notes.Length
                || state == FlightGhostCensusState.None
                || notes[index].State != FlightGhostCensusState.None)
                return;
            notes[index].State = state;
            notes[index].Reason = reason;
        }

        /// <summary>One census pass after the frame's loop; a frame with none due returns at once.</summary>
        private void EmitGhostCensusForFrame(
            IReadOnlyList<IPlaybackTrajectory> trajectories, FrameContext ctx)
        {
            CensusNote[] notes = censusNotes;
            censusNotes = null;
            censusEntryIndex = -1;
            if (notes == null)
                return;

            float now = ReadRealtimeSinceStartup();
            censusRows.Clear();
            for (int i = 0; i < trajectories.Count; i++)
            {
                // The recording that threw in its turn can throw here again: the census must not
                // cost the frame its events (todo GPE2-5).
                try
                {
                    if (TryBuildCensusRow(i, trajectories, ctx, notes[i], now, out FlightGhostCensusRow row))
                        censusRows.Add(row);
                }
                catch (Exception)
                {
                    string id = trajectories[i]?.RecordingId;
                    censusRows.Add(new FlightGhostCensusRow
                    {
                        Index = i, RecordingId = id, ShortId = FormatRecordingIdShort(id), VisibleParts = -1,
                        State = FlightGhostCensusState.Missing, Reason = FlightGhostCensus.ReasonPlaybackFailed
                    });
                }
            }

            string rowsText = FlightGhostCensus.FormatRows(censusRows);
            bool changed = !string.Equals(rowsText, censusLastRows, StringComparison.Ordinal);
            if (!changed && now - censusLastLineRealtime < FlightGhostCensus.HeartbeatSeconds)
                return;
            for (int i = 0; i < censusRows.Count; i++)
                NameCensusRowOnce(censusRows[i], trajectories[censusRows[i].Index]);
            censusLastRows = rowsText;
            censusLastLineRealtime = now;
            ParsekLog.Info(FlightGhostCensus.LogTag, FlightGhostCensus.FormatLine(
                ctx.currentUT, ctx.warpRate, censusRows, rowsText, heartbeat: !changed));
        }

        private void NameCensusRowOnce(FlightGhostCensusRow row, IPlaybackTrajectory traj)
        {
            string id = row.RecordingId ?? string.Empty;
            if (censusNamedRows.TryGetValue(row.Index, out string named)
                && string.Equals(named, id, StringComparison.Ordinal))
                return;
            censusNamedRows[row.Index] = id;
            ParsekLog.Info(FlightGhostCensus.LogTag, FlightGhostCensus.FormatNameLine(
                row, traj != null && traj.IsDebris, traj?.VesselName));
        }

        private bool TryBuildCensusRow(
            int i, IReadOnlyList<IPlaybackTrajectory> trajectories, FrameContext ctx,
            CensusNote note, float now, out FlightGhostCensusRow row)
        {
            IPlaybackTrajectory traj = trajectories[i];
            row = new FlightGhostCensusRow
            {
                Index = i, RecordingId = traj?.RecordingId,
                ShortId = FormatRecordingIdShort(traj?.RecordingId), VisibleParts = -1
            };
            var input = new FlightGhostCensusInput
            {
                Expected = TryResolveCensusExpectedUT(i, trajectories, ctx, out _),
                NotedState = note.State,
                NotedReason = note.Reason,
            };

            GhostPlaybackState primary;
            ghostStates.TryGetValue(i, out primary);
            CountCensusMesh(primary, ref input, ref row);
            if (overlapGhosts.TryGetValue(i, out List<GhostPlaybackState> copies) && copies != null)
            {
                for (int c = 0; c < copies.Count; c++)
                    CountCensusMesh(copies[c], ref input, ref row);
            }
            if (input.NotedState == FlightGhostCensusState.None && input.DrawnMeshes == 0)
                NoteCensusStateReason(i, primary, ref input);

            if (FlightGhostCensus.IsUnexplained(input))
            {
                if (!censusUnexplainedSince.TryGetValue(i, out float since))
                    censusUnexplainedSince[i] = since = now;
                input.UnexplainedSeconds = now - since;
            }
            else
            {
                censusUnexplainedSince.Remove(i);
            }

            row.State = FlightGhostCensus.Classify(input, out string reason);
            row.Reason = reason;
            row.DrawnMeshes = input.DrawnMeshes;
            return row.State != FlightGhostCensusState.None;
        }

        /// <summary>Reads the reasons the ghost's own state carries, for an entry with no noted one.</summary>
        private void NoteCensusStateReason(int i, GhostPlaybackState state, ref FlightGhostCensusInput input)
        {
            string reason = null;
            if (earlyDestroyedDebrisCompleted.Contains(i))
                reason = FlightGhostCensus.ReasonDestroyedEarly;
            else if (state != null && state.pauseHidden)
                reason = FlightGhostCensus.ReasonLoopPause;
            else if (state != null && state.explosionFired)
                reason = FlightGhostCensus.ReasonExploded;
            else if (state != null && state.anchorRetiredThisFrame)
                reason = FlightGhostCensus.ReasonAnchorRetired;
            if (reason == null)
                return;
            input.NotedState = FlightGhostCensusState.Hidden;
            input.NotedReason = reason;
        }

        /// <summary>
        /// Adds one ghost's mesh to the entry's facts. The first drawn mesh gives the row its part
        /// counts. They are read off the scene on every look and never kept: a part can vanish
        /// with no part event behind it, and that is what the census is for.
        /// </summary>
        private void CountCensusMesh(
            GhostPlaybackState state, ref FlightGhostCensusInput input,
            ref FlightGhostCensusRow row)
        {
            if (state == null || state.ghost == null || state.endedCopyHeld || !IsGhostMeshActive(state))
                return;
            int attached = state.logicalPartIds != null ? state.logicalPartIds.Count : 0;
            int visible = CountVisibleGhostParts(state.ghost);
            if (visible == 0)
            {
                input.MeshUpWithoutParts = true;
                return;
            }
            if (input.DrawnMeshes == 0)
            {
                row.VisibleParts = visible;
                row.AttachedParts = attached;
                row.SnapshotParts = state.decoupleSnapshot != null
                    ? state.decoupleSnapshot.GetNodes("PART").Length
                    : attached;
            }
            input.DrawnMeshes++;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int CountVisibleGhostParts(GameObject ghost)
        {
            Transform container = GhostVisualBuilder.GetGhostPartContainer(ghost.transform);
            int visible = 0;
            for (int c = 0; container != null && c < container.childCount; c++)
            {
                Transform child = container.GetChild(c);
                if (child.gameObject.activeInHierarchy
                    && child.name.StartsWith("ghost_part_", StringComparison.Ordinal))
                    visible++;
            }
            return visible;
        }

        /// <summary>
        /// The recorded UT a ghost of entry <paramref name="i"/> should be drawn at now, from the
        /// clocks alone: its own window, its own loop, its mission loop unit, or the looping parent
        /// it rides. It never reads a skip reason or a ghost state, so a ghost the engine leaves out
        /// still counts as expected. Where a schedule has several copies up, only the newest is
        /// asked for.
        /// </summary>
        internal bool TryResolveCensusExpectedUT(
            int i, IReadOnlyList<IPlaybackTrajectory> trajectories, FrameContext ctx, out double sampleUT)
        {
            sampleUT = double.NaN;
            IPlaybackTrajectory traj = trajectories[i];
            if (!HasRenderableGhostData(traj))
                return false;
            double activationStartUT = ResolveGhostActivationStartUT(traj);
            if (ctx.currentUT < activationStartUT)
                return false;

            double endUT = traj.EndUT;
            bool resolved;
            if (currentLoopUnits.TryGetUnitForMember(i, out GhostPlaybackLogic.LoopUnit unit))
            {
                endUT = unit.MemberEndUT(i, endUT);
                resolved = TryResolveCensusUnitMemberUT(i, traj, unit, endUT, ctx.currentUT, out sampleUT);
            }
            else if (ShouldLoopPlayback(traj))
            {
                resolved = TryResolveCensusStandaloneLoopUT(i, traj, ctx, out sampleUT);
            }
            else if (IsRidingLoopingParent(traj, trajectories))
            {
                resolved = TryResolveCensusRiderUT(i, traj, trajectories, ctx, out sampleUT);
            }
            else
            {
                sampleUT = ctx.currentUT;
                resolved = true;
            }
            return resolved && sampleUT >= activationStartUT && sampleUT <= endUT;
        }

        private bool IsRidingLoopingParent(
            IPlaybackTrajectory traj, IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            int parentIdx = traj.LoopSyncParentIdx;
            return parentIdx >= 0 && parentIdx < trajectories.Count
                && (ShouldLoopPlayback(trajectories[parentIdx])
                    || currentLoopUnits.OwnerByIndex.ContainsKey(parentIdx));
        }

        private bool TryResolveCensusUnitMemberUT(
            int i, IPlaybackTrajectory traj, in GhostPlaybackLogic.LoopUnit unit, double memberEndUT,
            double currentUT, out double sampleUT)
        {
            double memberStartUT = unit.MemberStartUT(i, traj.StartUT);
            bool overlaps = GhostPlaybackLogic.UnitMemberOverlaps(unit);
            bool falls = GhostPlaybackLogic.MemberHasLoopFall(unit, memberEndUT);
            if (overlaps || (falls && GhostPlaybackLogic.UnitHasUniformCycles(unit)))
                return IsNewestOverlapCopyInWindow(
                    currentUT,
                    overlaps ? unit.OverlapCadenceSeconds : GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit),
                    memberEndUT - memberStartUT, memberStartUT,
                    GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                        unit.PhaseAnchorUT, unit.SpanStartUT, memberStartUT),
                    keepCadence: falls, out sampleUT);
            // The seam every map surface reads, station approach, descent and fall rules included.
            sampleUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                i, traj.StartUT, traj.EndUT, currentUT, currentLoopUnits, out bool hidden);
            return !hidden;
        }

        private bool TryResolveCensusStandaloneLoopUT(
            int i, IPlaybackTrajectory traj, FrameContext ctx, out double sampleUT)
        {
            sampleUT = double.NaN;
            if (!TryResolveLoopSchedule(
                    traj, ctx.autoLoopIntervalSeconds, i, out double playbackStartUT,
                    out double scheduleStartUT, out double duration, out double intervalSeconds))
                return false;
            if (GhostPlaybackLogic.IsOverlapLoop(intervalSeconds, duration))
                return IsNewestOverlapCopyInWindow(
                    ctx.currentUT, intervalSeconds, duration, playbackStartUT, scheduleStartUT,
                    keepCadence: false, out sampleUT);
            return TryComputeLoopPlaybackUT(
                    traj, ctx.currentUT, ctx.autoLoopIntervalSeconds, out sampleUT, out _,
                    out bool inPauseWindow, i)
                && !inPauseWindow;
        }

        /// <summary>
        /// The clock of debris that rides a looping parent. In a mission loop unit it is asked on
        /// the debris' own window, and only when the debris came off inside the part of the
        /// parent's flight the mission shows.
        /// </summary>
        private bool TryResolveCensusRiderUT(
            int i, IPlaybackTrajectory traj, IReadOnlyList<IPlaybackTrajectory> trajectories, FrameContext ctx,
            out double sampleUT)
        {
            int parentIdx = traj.LoopSyncParentIdx;
            IPlaybackTrajectory parent = trajectories[parentIdx];
            if (!currentLoopUnits.TryGetUnitForMember(parentIdx, out GhostPlaybackLogic.LoopUnit unit))
                return TryComputeLoopPlaybackUT(
                        parent, ctx.currentUT, ctx.autoLoopIntervalSeconds, out sampleUT, out _,
                        out bool inPauseWindow, parentIdx)
                    && !inPauseWindow;

            sampleUT = double.NaN;
            if (traj.StartUT < unit.MemberStartUT(parentIdx, parent.StartUT) - LoopTiming.BoundaryEpsilon
                || traj.StartUT > unit.MemberEndUT(parentIdx, parent.EndUT) + LoopTiming.BoundaryEpsilon)
                return false;
            bool overlaps = GhostPlaybackLogic.UnitMemberOverlaps(unit);
            bool falls = GhostPlaybackLogic.DebrisHasLoopFall(unit, traj);
            if (overlaps || (falls && GhostPlaybackLogic.UnitHasUniformCycles(unit)))
                return IsNewestOverlapCopyInWindow(
                    ctx.currentUT,
                    overlaps ? unit.OverlapCadenceSeconds : GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit),
                    traj.EndUT - traj.StartUT, traj.StartUT,
                    GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                        unit.PhaseAnchorUT, unit.SpanStartUT, traj.StartUT),
                    keepCadence: falls, out sampleUT);
            return GhostPlaybackLogic.DecideUnitMemberRender(
                    ctx.currentUT, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                    traj.StartUT, traj.EndUT, out sampleUT, out long launch, out _, unit.RelaunchSchedule,
                    unit.LoiterCuts, unit.ArrivalHoldSeconds, unit.ArrivalHoldAtUT,
                    unit.ArrivalAlignPeriodSeconds, unit.LaunchBodyRotationPeriodSeconds,
                    unit.LaunchHoldEngaged, unit.RecordedSoiExitUT, unit.ArrivalJointSecondaryPeriodSeconds,
                    unit.ArrivalJointSecondaryToleranceSeconds, unit.ArrivalJointMaxWholeHoldPeriods,
                    unit.ArrivalTurnSource)
                == GhostPlaybackLogic.UnitMemberRenderDecision.Render
                && !GhostPlaybackLogic.LeavesOutDroppedStage(unit, i, launch);
        }

        /// <summary>
        /// Whether the newest copy of an overlapping schedule is still inside its own window. Older
        /// copies may fly on beside or after it; the census asks only for the newest, so a
        /// recording is never expected for a copy the cap ended.
        /// </summary>
        private static bool IsNewestOverlapCopyInWindow(
            double currentUT, double cadenceSeconds, double durationSeconds,
            double playbackStartUT, double scheduleStartUT, bool keepCadence, out double sampleUT)
        {
            sampleUT = double.NaN;
            if (!(durationSeconds > 0.0)
                || !GhostPlaybackLogic.TryComputeNewestOverlapPlaybackUT(
                    currentUT, cadenceSeconds, durationSeconds, playbackStartUT, scheduleStartUT,
                    out double newestUT, out long cycle, keepCadence))
                return false;
            double cycleSeconds = Math.Max(
                GhostPlaybackLogic.ResolveOverlapCadence(cadenceSeconds, durationSeconds, keepCadence),
                LoopTiming.MinCycleDuration);
            if (GhostPlaybackLogic.HasOverlapCopyEnded(
                    currentUT, cycle, scheduleStartUT, cycleSeconds, durationSeconds))
                return false;
            sampleUT = newestUT;
            return true;
        }
    }
}
