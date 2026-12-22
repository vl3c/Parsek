using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Why the map's ghost line of a committed recording is not drawn now (todo
    /// MAP-FORWARD-LINE-OF-LIVE-VESSEL). <see cref="None"/> means the recording plays a ghost the
    /// player could see, so its line draws as before.
    /// </summary>
    internal enum MapLineGhostHideReason
    {
        None = 0,
        // BUG-B: a committed recording the playhead only ever moved forward through: no replay,
        // so no ghost and no line.
        HistoricalNotReplayed,
        // The flight engine's external-vessel suppression: the real vessel is its own visual.
        ExternalVesselSuppressed,
        // Owner ruling Q1b: past the last real sample, on the predicted tail, while the vessel
        // the tail predicts is in the world. Its real orbit line is the truth.
        PredictedTailLiveVessel,
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The one decision the map's ghost line (the polyline Driver walk in FLIGHT and the
        /// Tracking Station: its traced legs, forward runs, forward arcs and the leg-less run
        /// entry) reads for "does this committed recording play a ghost the player could see
        /// now". It composes the same predicates the flight engine's playback flags read
        /// (<see cref="ResolveHistoricalNeverReplayed"/> over
        /// <see cref="PlaybackScopeTracker.IsHistoricalNeverReplayed"/>,
        /// <see cref="ShouldSkipExternalVesselGhost(Recording, bool)"/>,
        /// <see cref="ShouldHidePredictedTailGhostForScene"/>), in the engine's order.
        /// A loop (its own loop, a looping chain, a mission loop unit member, a loop-synced
        /// child) replays on its own clock and keeps every line it draws today, so it is never
        /// hidden here; the active Re-Fly session's own tree is exempt from the historical gate
        /// exactly as in the engine. Pure.
        /// </summary>
        internal static MapLineGhostHideReason ResolveMapLineGhostHideReason(
            bool loopingLike,
            bool inReFlySessionTree,
            bool scopeHistorical,
            bool externalVesselSuppressed,
            bool predictedTailLiveVessel)
        {
            if (loopingLike)
                return MapLineGhostHideReason.None;
            if (ResolveHistoricalNeverReplayed(
                    loopingLike, inReFlySessionTree, scopeHistorical, forSpawn: false))
                return MapLineGhostHideReason.HistoricalNotReplayed;
            if (externalVesselSuppressed)
                return MapLineGhostHideReason.ExternalVesselSuppressed;
            if (predictedTailLiveVessel)
                return MapLineGhostHideReason.PredictedTailLiveVessel;
            return MapLineGhostHideReason.None;
        }

        /// <summary>
        /// <see cref="ResolveMapLineGhostHideReason(bool, bool, bool, bool, bool)"/> for
        /// committed recording <paramref name="rec"/> at index <paramref name="index"/>, with its
        /// inputs read the way the flight engine reads them. The cheap loop test runs first, and
        /// the full loop-membership term (a chain walk) only for a recording a gate would hide.
        /// Reads, never notes, the replay-scope latch: the flight and Tracking Station sweeps
        /// own it. <paramref name="realVesselExists"/> is the launch-gated existence check
        /// (<see cref="RealVesselExistsForRecording"/> in production). A pass over every recording
        /// passes <paramref name="loopingChainIds"/> (<see cref="CollectLoopingChainIds"/>, taken
        /// at its start), so the chain walk runs once per pass instead of once per chain piece.
        /// </summary>
        internal static MapLineGhostHideReason ResolveMapLineGhostHideReasonForRecording(
            Recording rec,
            int index,
            IReadOnlyList<Recording> committed,
            LoopUnitSet loopUnits,
            double currentUT,
            ReFlySessionMarker activeReFlyMarker,
            Func<Recording, bool> realVesselExists,
            HashSet<string> loopingChainIds = null)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return MapLineGhostHideReason.None;
            if (rec.LoopPlayback || (loopUnits != null && loopUnits.IsMember(index)))
                return MapLineGhostHideReason.None;

            double activationStartUT = GhostPlaybackEngine.ResolveGhostActivationStartUT(rec);
            bool scopeHistorical = PlaybackScopeTracker.IsHistoricalNeverReplayed(
                rec.RecordingId, currentUT, activationStartUT);
            bool inReFlySessionTree = IsInReFlySessionTree(activeReFlyMarker, rec);
            bool externalVesselSuppressed = ShouldSkipExternalVesselGhost(
                rec, IsCommittedTreeActiveRecording(rec));
            bool predictedTailLiveVessel = ShouldHidePredictedTailGhostForScene(
                rec, currentUT, loopingLike: false, realVesselExists: realVesselExists);

            MapLineGhostHideReason reason = ResolveMapLineGhostHideReason(
                loopingLike: false, inReFlySessionTree, scopeHistorical,
                externalVesselSuppressed, predictedTailLiveVessel);
            if (reason == MapLineGhostHideReason.None)
                return reason;

            bool chainLooping = rec.IsChainRecording
                && (loopingChainIds != null
                    ? loopingChainIds.Contains(rec.ChainId)
                    : RecordingChainQueries.IsChainLooping(rec.ChainId));
            bool loopingLike = ResolveLoopingLike(
                rec, index, chainLooping, committed, loopUnits, out _);
            return ResolveMapLineGhostHideReason(
                loopingLike, inReFlySessionTree, scopeHistorical,
                externalVesselSuppressed, predictedTailLiveVessel);
        }

        /// <summary>
        /// The chain ids <see cref="RecordingChainQueries.IsChainLooping"/> answers true for over
        /// <paramref name="committed"/>, into <paramref name="into"/> (cleared first): one walk for
        /// a whole pass (todo PER-FRAME-COSTS-2026-12-22). Good for that pass only: a loop toggle
        /// moves no version.
        /// </summary>
        internal static void CollectLoopingChainIds(
            IReadOnlyList<Recording> committed, HashSet<string> into)
        {
            into.Clear();
            if (committed == null) return;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec != null && rec.LoopPlayback && rec.ChainBranch == 0
                    && !string.IsNullOrEmpty(rec.ChainId))
                    into.Add(rec.ChainId);
            }
        }

        /// <summary>
        /// True when a Re-Fly session-suppressed recording may still render as the origin's
        /// pre-rewind companion debris (<see cref="GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris"/>
        /// decides the rest): a committed recording with an id.
        /// </summary>
        internal static bool IsSessionSuppressedRenderCarveOutEligible(Recording rec)
        {
            return rec != null
                && rec.MergeState != MergeState.NotCommitted
                && !string.IsNullOrWhiteSpace(rec.RecordingId);
        }

        /// <summary>
        /// True when <paramref name="rec"/> is the active recording of its committed tree (the
        /// vessel the player flew when the tree was committed). The flight engine passes it to
        /// <see cref="ShouldSkipExternalVesselGhost(Recording, bool)"/> as the player's own
        /// vessel, which is never skipped there.
        /// </summary>
        internal static bool IsCommittedTreeActiveRecording(Recording rec)
        {
            if (rec == null || !rec.IsTreeRecording) return false;
            RecordingTree tree = RecordingStore.FindCommittedTreeOf(rec);
            return tree != null && tree.ActiveRecordingId != null
                && tree.ActiveRecordingId == rec.RecordingId;
        }
    }
}
