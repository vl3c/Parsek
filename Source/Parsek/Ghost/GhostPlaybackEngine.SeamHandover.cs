using System;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    // Chain seams: the ghost of an ended piece becomes the next piece's ghost (todo
    // SEAM-GHOST-HANDOVER), so the seam does not build the same ship a second time.
    internal partial class GhostPlaybackEngine
    {
        /// <summary>The host's answer for the successor at a slot: its direct predecessor and
        /// whether the two recordings allow a hand-over. Asked only for a chain-seam spawn.</summary>
        internal Func<int, GhostSeamPair> ResolveSeamHandoverPair;

        /// <summary>Stands in for the reset and replay of a handed-over ghost in a headless test
        /// (both write Unity objects).</summary>
        internal Action<int, IPlaybackTrajectory, GhostPlaybackState, double> ReplayHandedOverGhostOverrideForTesting;

        // The seam EnsureGhostVisualsLoaded is working on: what the log line of it needs.
        private struct SeamSpawnNote
        {
            public bool open;
            public int predecessorIndex;
            public GhostSeamRefusal refusal;
            public long decideTicks;
        }

        private SeamSpawnNote seamSpawnNote;
        private readonly Stopwatch seamSpawnStopwatch = new Stopwatch();

        /// <summary>
        /// Gives a chain-seam spawn its predecessor's ghost when the pair and both ghosts allow it:
        /// the move, the reset to the look a fresh build starts from, and the new piece's events
        /// up to <paramref name="playbackUT"/>. The object itself is never hidden, so what is drawn
        /// does not blink. False: the caller builds the ghost. A throw on the way destroys the
        /// half-reset object (the predecessor no longer holds it) and also ends in that build, so
        /// the piece is drawn once either way.
        /// </summary>
        internal bool TryHandOverSeamGhost(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT)
        {
            long decidePre = buildSnapshotResolveStopwatch.ElapsedTicks;
            buildSnapshotResolveStopwatch.Start();
            GhostSeamRefusal refusal = DecideSeamHandover(
                index, traj, playbackUT, out int predecessorIndex, out GhostPlaybackState predecessor);
            buildSnapshotResolveStopwatch.Stop();
            lastSpawnSnapshotResolveTicks = buildSnapshotResolveStopwatch.ElapsedTicks - decidePre;

            bool handedOver = false;
            if (refusal == GhostSeamRefusal.None)
            {
                long resetPre = buildDictionariesStopwatch.ElapsedTicks;
                buildDictionariesStopwatch.Start();
                try
                {
                    handedOver = HandOverSeamGhost(index, traj, state, predecessor, playbackUT);
                    if (!handedOver) refusal = GhostSeamRefusal.TransferFailed;
                }
                finally
                {
                    buildDictionariesStopwatch.Stop();
                    lastSpawnDictionariesTicks = buildDictionariesStopwatch.ElapsedTicks - resetPre;
                }
            }

            seamSpawnNote = new SeamSpawnNote
            {
                open = true,
                predecessorIndex = predecessorIndex,
                refusal = refusal,
                decideTicks = lastSpawnSnapshotResolveTicks,
            };
            return handedOver;
        }

        /// <summary>The whole decision at the seam: the host's answer for the pair, then the state
        /// of the two ghosts.</summary>
        internal GhostSeamRefusal DecideSeamHandover(
            int index, IPlaybackTrajectory traj, double playbackUT,
            out int predecessorIndex, out GhostPlaybackState predecessor)
        {
            predecessorIndex = -1;
            predecessor = null;
            if (ResolveSeamHandoverPair == null) return GhostSeamRefusal.NoResolver;
            GhostSeamPair pair = ResolveSeamHandoverPair(index);
            predecessorIndex = pair.predecessorIndex;
            if (pair.refusal != GhostSeamRefusal.None) return pair.refusal;
            if (pair.predecessorIndex == index) return GhostSeamRefusal.NoDirectPredecessor;
            ghostStates.TryGetValue(pair.predecessorIndex, out predecessor);
            return GhostSeamHandover.DecideLive(
                ReadSeamLiveFacts(pair, predecessor, traj, playbackUT));
        }

        private GhostSeamLiveFacts ReadSeamLiveFacts(
            GhostSeamPair pair, GhostPlaybackState predecessor, IPlaybackTrajectory traj, double playbackUT)
        {
            bool built = HasLoadedGhostVisuals(predecessor) && predecessor.pendingVisualBuild == null;
            return new GhostSeamLiveFacts
            {
                predecessorBuilt = built,
                // The predecessor's slot ran first this frame (or a frame before) and found its end.
                predecessorEnded = completedEventFired.Contains(pair.predecessorIndex),
                // The node the object was built from, not only the one the recording carries now.
                predecessorSnapshotCurrent = built && pair.predecessorSnapshot != null
                    && ReferenceEquals(predecessor.decoupleSnapshot, pair.predecessorSnapshot),
                predecessorIsLoopCopy = built && (predecessor.loopCycleIndex != -1
                    || predecessor.recordedEndCopy || predecessor.endedCopyHeld
                    || predecessor.isBoundaryOverlapSecondary
                    || !double.IsNaN(predecessor.fallClockOffsetUT)
                    || (overlapGhosts.TryGetValue(pair.predecessorIndex, out var copies) && copies.Count > 0)),
                predecessorExploded = built && predecessor.explosionFired,
                predecessorSimplified = built
                    && (predecessor.simplified || predecessor.fidelityReduced || predecessor.pauseHidden),
                predecessorLacksParts = built && !GhostVisualBuilder.IsEveryPartGoneAtStart(
                    traj, predecessor.partsLeftOutOfBuild),
                successorHeldHidden = IsSeamSuccessorHeldHidden(traj, playbackUT),
            };
        }

        /// <summary>Whether the successor's own first frames stay hidden (a relative start, a debris
        /// or absolute seed bridge): its ghost would then vanish where the old one was drawn, which
        /// a hand-over is not for. Asked on a throwaway state, because the question counts frames
        /// down on the state it is asked of.</summary>
        internal static bool IsSeamSuccessorHeldHidden(IPlaybackTrajectory traj, double playbackUT)
        {
            var asked = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                spawnedAtChainSeam = true,
            };
            return ShouldHoldInitialActivationHiddenThisFrame(
                traj, asked, ResolveVisiblePlaybackUT(traj, asked, playbackUT), out string _);
        }

        private bool HandOverSeamGhost(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state,
            GhostPlaybackState predecessor, double playbackUT)
        {
            PendingSpawnLifecycle lifecycle = state.pendingSpawnLifecycle;
            TrajectoryPlaybackFlags flags = state.pendingSpawnFlags;
            GhostPlaybackLogic.MoveBuiltGhostForSeam(predecessor, state);
            try
            {
                if (ReplayHandedOverGhostOverrideForTesting != null)
                    ReplayHandedOverGhostOverrideForTesting(index, traj, state, playbackUT);
                else
                    ReplayHandedOverGhost(index, traj, state, playbackUT);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Engine",
                    $"Seam hand-over of ghost #{index} \"{state.vesselName}\" failed and is built instead " +
                    $"({ex.GetType().Name}: {ex.Message})");
                DestroyGhostResourcesWithMetrics(state);
                state.ClearLoadedVisualReferences();
                state.partTree = null;
                state.logicalPartIds = null;
                state.SetDecoupleSnapshot(null);
                state.heldPartVisual = null;
                state.pendingSpawnLifecycle = lifecycle;
                state.pendingSpawnFlags = flags;
                state.spawnedAtChainSeam = true;
                state.audioPaused = ghostAudioPaused;
                return false;
            }

            // The first drawn frame runs the steps a fresh build's first frame runs (the deferred
            // engine, thruster and sound state); the object stays active meanwhile.
            state.deferVisibilityUntilPlaybackSync = true;
            ResetGhostAppearanceTracking(state);
            return true;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void ReplayHandedOverGhost(
            int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT)
        {
            state.vesselName = traj?.VesselName ?? state.vesselName ?? "Unknown";
            UnityEngine.Vector3 pivot = state.cameraPivot != null
                ? state.cameraPivot.localPosition : UnityEngine.Vector3.zero;
            GhostPlaybackLogic.ResetHandedOverGhost(
                state, traj, GhostVisualBuilder.GetGhostSnapshot(traj), $"Parsek_Timeline_{index}");
            // A built effect is kept and never built twice; a ghost without one waits for its
            // first frame in air, as a fresh build does.
            state.reentryFxPendingBuild =
                NeedsReentryFxBuild(state.reentryFxInfo != null, TrajectoryMath.HasReentryPotential(traj));

            double visibleUT = ResolveVisiblePlaybackUT(traj, state, playbackUT);
            PositionLoadedGhostAtPlaybackUT(index, traj, state, visibleUT);
            if (!RelativeAnchorResolution.ShouldSkipPostPositionPipeline(state.anchorRetiredThisFrame))
                ApplyPartStateForFrame(index, traj, state, visibleUT, allowTransientEffects: false);
            GhostPlaybackLogic.SettleHandedOverFx(state);
            // The same parts give the same centre up to rounding; the watch camera hangs on it.
            if (state.cameraPivot != null
                && (state.cameraPivot.localPosition - pivot).sqrMagnitude < SeamPivotNoiseMeters * SeamPivotNoiseMeters)
                state.cameraPivot.localPosition = pivot;
        }

        private const float SeamPivotNoiseMeters = 0.01f;

        /// <summary>Pure: whether a handed-over ghost still waits for its reentry effect. Never when
        /// it came with one: a second build copies the part materials again and the first copies
        /// stay until the ghost is destroyed.</summary>
        internal static bool NeedsReentryFxBuild(bool alreadyBuilt, bool hasReentryPotential)
            => !alreadyBuilt && hasReentryPotential;

        /// <summary>The one line of a chain-seam spawn: handed over or built with the reason, and
        /// what it cost up to the ghost standing ready for its first drawn frame.</summary>
        private void LogSeamSpawn(int index, IPlaybackTrajectory traj, GhostPlaybackState state)
        {
            if (!seamSpawnNote.open) return;
            SeamSpawnNote note = seamSpawnNote;
            seamSpawnNote = default(SeamSpawnNote);
            ParsekLog.Verbose("Engine", FormatSeamSpawnLine(
                note.predecessorIndex, index, traj?.RecordingId, state?.vesselName,
                note.refusal, seamSpawnStopwatch.Elapsed.TotalMilliseconds,
                note.decideTicks * 1000.0 / Stopwatch.Frequency, state?.partTree?.Count ?? 0));
        }

        internal static string FormatSeamSpawnLine(
            int predecessorIndex, int index, string recordingId, string vesselName,
            GhostSeamRefusal refusal, double totalMs, double decideMs, int parts)
        {
            return "Ghost seam #" + predecessorIndex.ToString(CultureInfo.InvariantCulture)
                + "->#" + index.ToString(CultureInfo.InvariantCulture)
                + " rec=" + FormatRecordingIdShort(recordingId)
                + " \"" + (vesselName ?? "?") + "\": "
                + (refusal == GhostSeamRefusal.None
                    ? "handed over"
                    : "built, reason=" + GhostSeamHandover.Token(refusal))
                + " ms=" + totalMs.ToString("F2", CultureInfo.InvariantCulture)
                + " decideMs=" + decideMs.ToString("F2", CultureInfo.InvariantCulture)
                + " parts=" + parts.ToString(CultureInfo.InvariantCulture);
        }
    }
}
