// [ERS-exempt] Phase 2 anchor builder reads marker.OriginChildRecordingId
// (NotCommitted) and its sibling recordings from CommittedRecordings to
// compute the recorded offset (design doc §7.1). ERS would filter
// NotCommitted provisionals, hiding the active re-fly target by
// construction. See scripts/ers-els-audit-allowlist.txt for the matching
// rationale entry.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Rendering
{
    /// <summary>
    /// Read-only context handed to <see cref="RenderSessionState.RebuildFromMarker"/>'s
    /// test overload. Pairs a recording's owning <see cref="RecordingTree"/> with
    /// the <see cref="BranchPoint"/> whose <c>ChildRecordingIds</c> include the
    /// origin recording — i.e. the split point where the live and ghost siblings
    /// diverged. The test seam lets unit tests inject a synthetic tree without
    /// standing up <see cref="RecordingStore.CommittedTrees"/>.
    /// </summary>
    internal readonly struct RecordingTreeContext
    {
        public readonly RecordingTree Tree;
        public readonly BranchPoint ParentBranchPoint;

        public RecordingTreeContext(RecordingTree tree, BranchPoint parentBranchPoint)
        {
            Tree = tree;
            ParentBranchPoint = parentBranchPoint;
        }
    }

    /// <summary>
    /// In-memory store of Phase 2 <see cref="AnchorCorrection"/>s computed at
    /// re-fly session entry (design doc §6.3 / §7.1 / §18 Phase 2).
    /// <see cref="RebuildFromMarker"/> reads the live vessel's spawn-time world
    /// position EXACTLY ONCE (HR-15) and freezes it; every ghost sibling's ε is
    /// then computed as <c>target − P_smoothed_world</c> where target is
    /// <c>live_world_at_spawn + recordedOffset</c>.
    ///
    /// <para>
    /// Lifetime: scene-scoped. <see cref="Clear"/> on scene transitions and
    /// re-fly session end. <see cref="RebuildFromMarker"/> overwrites any prior
    /// state — there is no stale-data leak between sessions (HR-9).
    /// </para>
    ///
    /// <para>
    /// Subsystem tags (design doc §19.1 / §19.2):
    /// <list type="bullet">
    ///   <item><description><c>Pipeline-Session</c> for rebuild start / complete
    ///   / clear lifecycle (L12 / L13 / L16).</description></item>
    ///   <item><description><c>Pipeline-Anchor</c> for per-anchor ε emission
    ///   (L17 / L18 / L20).</description></item>
    /// </list>
    /// </para>
    /// </summary>
    internal static class RenderSessionState
    {
        // --- bubble-radius sanity check -------------------------------------
        // KSP physics bubble is 2.5 km — anchors with ε exceeding this are
        // almost certainly a frame mismatch or DAG-propagation bug, not a
        // real recorded offset. HR-9 says emit Warn but keep the value (do
        // not silently zero it) so the visible failure is the next render.
        private const double BubbleRadiusMetres = 2500.0;

        private static readonly object Lock = new object();
        private static readonly Dictionary<AnchorKey, AnchorCorrection> Anchors
            = new Dictionary<AnchorKey, AnchorCorrection>();
        private static string s_currentSessionId;

        // Phase 3 (design doc §6.4 / §8 / §19.2 Stage 4): per-session dedup
        // sets so the Pipeline-Lerp Warn / Verbose lines fire once per
        // (recordingId, sectionIndex) instead of per-frame. The keys cover
        // four distinct events:
        //   - DegenerateLerpSpans:   Warn    "degenerate-span"
        //   - DivergentLerpKeys:     Warn    "epsilon-divergence"
        //   - SingleAnchorLerpKeys:  Verbose "Single-anchor case"
        //   - ClampOutLerpKeys:      Verbose "EvaluateAt-clamp-out" (HR-7
        //     boundary should never trigger in production; this surfaces
        //     unexpected clamp-outs once per session per key for diagnosis).
        // All four are cleared by Clear(), ResetForTesting(), and every
        // RebuildFromMarker entry (via ResetSessionDedupSetsLocked) so a
        // new session starts with a fresh emission budget.
        private static readonly HashSet<AnchorKey> DegenerateLerpSpans
            = new HashSet<AnchorKey>();
        private static readonly HashSet<AnchorKey> DivergentLerpKeys
            = new HashSet<AnchorKey>();
        private static readonly HashSet<AnchorKey> SingleAnchorLerpKeys
            = new HashSet<AnchorKey>();
        private static readonly HashSet<AnchorKey> ClampOutLerpKeys
            = new HashSet<AnchorKey>();

        // Phase 6 (design doc §19.2 Stage 3 / Stage 3b): per-session dedup
        // sets so the Pipeline-Anchor priority-resolution Verbose line and
        // the AnchorPropagator's edge-propagated / suppressed-predecessor
        // Verbose lines fire once per (recordingId, sectionIndex, side) /
        // per edge / per cause — never per-frame. Cleared by
        // ResetSessionDedupSetsLocked alongside the Phase 3 sets.
        private static readonly HashSet<AnchorKey> PriorityResolutionLogged
            = new HashSet<AnchorKey>();

        /// <summary>Number of anchors in the current session map.</summary>
        internal static int Count
        {
            get { lock (Lock) { return Anchors.Count; } }
        }

        /// <summary>Session id of the marker that produced the current map (null when cleared).</summary>
        internal static string CurrentSessionId
        {
            get { lock (Lock) { return s_currentSessionId; } }
        }

        /// <summary>Whether any section of this recording is drawn moved by an anchor. Walks the map: for a
        /// caller that keeps the answer.</summary>
        internal static bool HasAnchors(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) return false;
            recordingId = ShipRowId.Recorded(recordingId);
            lock (Lock)
            {
                foreach (AnchorKey key in Anchors.Keys)
                    if (string.Equals(key.RecordingId, recordingId, StringComparison.Ordinal))
                        return true;
                return false;
            }
        }

        /// <summary>
        /// Looks up an anchor by recordingId / sectionIndex / side. Returns
        /// false when no entry exists; callers must NOT inject phantom
        /// translations on miss (HR-9).
        /// </summary>
        internal static bool TryLookup(
            string recordingId, int sectionIndex, AnchorSide side, out AnchorCorrection ac)
        {
            ac = default;
            if (string.IsNullOrEmpty(recordingId)) return false;
            recordingId = ShipRowId.Recorded(recordingId);
            lock (Lock)
            {
                return Anchors.TryGetValue(
                    new AnchorKey(recordingId, sectionIndex, side), out ac);
            }
        }

        /// <summary>
        /// Convenience wrapper kept for backward compatibility with Phase 2
        /// callers and tests — returns the start-side correction or null.
        /// New rendering code should prefer
        /// <see cref="LookupForSegmentInterval"/> which handles the §6.4
        /// multi-anchor lerp case.
        /// </summary>
        internal static AnchorCorrection? LookupForSegmentStart(string recordingId, int sectionIndex)
        {
            if (TryLookup(recordingId, sectionIndex, AnchorSide.Start, out AnchorCorrection ac))
                return ac;
            return null;
        }

        /// <summary>
        /// Phase 3 lookup (design doc §6.4 / §8 / §18 Phase 3). Returns the
        /// <see cref="AnchorCorrectionInterval"/> for a segment by combining
        /// the start- and end-side anchors stored in the map. Returns null
        /// when neither side is present (the renderer's gate then falls
        /// through with no ε correction — HR-9: a missing anchor is normal
        /// state, not failure).
        ///
        /// <para>
        /// Three result shapes (matching §6.4):
        /// <list type="bullet">
        ///   <item><description>Start present, End absent →
        ///   <see cref="AnchorCorrectionInterval.StartOnly"/>.</description></item>
        ///   <item><description>Start absent, End present →
        ///   <see cref="AnchorCorrectionInterval.EndOnly"/>.</description></item>
        ///   <item><description>Both present →
        ///   <see cref="AnchorCorrectionInterval.Both"/>.</description></item>
        ///   <item><description>Neither present → null.</description></item>
        /// </list>
        /// </para>
        ///
        /// <para>
        /// Phase 3 production code never produces an End anchor — that work
        /// belongs to Phase 6 anchor types (dock, RELATIVE boundary, orbital
        /// checkpoint, SOI, bubble exit). The Phase 3 unit tests use
        /// <see cref="PutAnchorForTesting"/> to inject end-side anchors and
        /// prove the lerp math works end-to-end.
        /// </para>
        /// </summary>
        internal static AnchorCorrectionInterval? LookupForSegmentInterval(
            string recordingId, int sectionIndex)
        {
            if (string.IsNullOrEmpty(recordingId) || sectionIndex < 0)
                return null;
            // Filled per recording; every ship of the flight is corrected alike.
            recordingId = ShipRowId.Recorded(recordingId);

            bool hasStart;
            bool hasEnd;
            AnchorCorrection start;
            AnchorCorrection end;
            lock (Lock)
            {
                hasStart = Anchors.TryGetValue(
                    new AnchorKey(recordingId, sectionIndex, AnchorSide.Start), out start);
                hasEnd = Anchors.TryGetValue(
                    new AnchorKey(recordingId, sectionIndex, AnchorSide.End), out end);
            }

            if (hasStart && hasEnd)
                return AnchorCorrectionInterval.Both(start, end);
            if (hasStart)
                return AnchorCorrectionInterval.StartOnly(start);
            if (hasEnd)
                return AnchorCorrectionInterval.EndOnly(end);
            return null;
        }

        /// <summary>
        /// Test-only seam (design doc §18 Phase 3 task list — "test seam to
        /// inject both start AND end anchors"). Phase 3 production code only
        /// emits start-side LiveSeparation anchors; the lerp math, however,
        /// requires both sides to exist for the §6.4 "Both" case. Unit tests
        /// call this to populate either side directly without standing up the
        /// full <see cref="RebuildFromMarker"/> pipeline. Visibility is
        /// <c>internal</c> so only <c>Parsek.Tests</c> sees it.
        /// </summary>
        /// <remarks>
        /// Does NOT change <see cref="CurrentSessionId"/> — tests that need a
        /// session id should call <see cref="SetSessionIdForTesting"/> or
        /// drive a real <see cref="RebuildFromMarker"/> first. Cleared by
        /// <see cref="ResetForTesting"/> and <see cref="Clear"/>.
        /// </remarks>
        internal static void PutAnchorForTesting(AnchorCorrection ac)
        {
            if (string.IsNullOrEmpty(ac.RecordingId)) return;
            lock (Lock)
            {
                Anchors[new AnchorKey(ac.RecordingId, ac.SectionIndex, ac.Side)] = ac;
            }
        }

        /// <summary>
        /// Empties the anchor map. Always emits a Pipeline-Session Info line
        /// (L16) with the supplied reason — silent clears would let stale
        /// state escape detection (HR-9).
        /// </summary>
        internal static void Clear(string reason)
        {
            int count;
            string sessionId;
            lock (Lock)
            {
                count = Anchors.Count;
                sessionId = s_currentSessionId;
                Anchors.Clear();
                s_currentSessionId = null;
                ResetSessionDedupSetsLocked();
            }
            ParsekLog.Info("Pipeline-Session",
                $"Clear: reason={reason ?? "<unspecified>"} previousSessionId={sessionId ?? "<none>"} clearedCount={count}");
        }

        /// <summary>
        /// Drops every anchor (and its per-session dedup marks) belonging to one
        /// recording, leaving other recordings' session state intact.
        ///
        /// <para>
        /// The anchor map is keyed by (recordingId, sectionIndex, side) — the SAME
        /// ordinal <see cref="SectionAnnotationStore"/> uses — and it is POPULATED
        /// from the anchor candidates that store holds (see
        /// <see cref="AnchorPropagator"/>). The two must therefore be invalidated
        /// together: dropping only the candidates would leave a stale ε bound to a
        /// section index that now names a DIFFERENT section, and the flight-scene
        /// positioning path keeps applying that ε every frame. Called from
        /// <c>OrbitSegmentCheckpointBridge.InvalidateSectionAnnotationsForOrdinalShift</c>
        /// whenever a bridge pass renumbers a recording's TrackSections.
        /// </para>
        ///
        /// <para>
        /// Returns the number of anchors removed. Unlike <see cref="Clear"/> this is
        /// scoped and silent: the bridge emits one combined <c>Pipeline-Smoothing</c>
        /// invalidation line that already names this count, so a second Info line
        /// here would double-report the same event.
        /// </para>
        /// </summary>
        internal static int RemoveRecording(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return 0;

            lock (Lock)
            {
                int removed = RemoveAnchorKeysForRecordingLocked(recordingId);
                RemoveDedupKeysForRecordingLocked(DegenerateLerpSpans, recordingId);
                RemoveDedupKeysForRecordingLocked(DivergentLerpKeys, recordingId);
                RemoveDedupKeysForRecordingLocked(SingleAnchorLerpKeys, recordingId);
                RemoveDedupKeysForRecordingLocked(ClampOutLerpKeys, recordingId);
                RemoveDedupKeysForRecordingLocked(PriorityResolutionLogged, recordingId);
                return removed;
            }
        }

        private static int RemoveAnchorKeysForRecordingLocked(string recordingId)
        {
            List<AnchorKey> doomed = null;
            foreach (AnchorKey key in Anchors.Keys)
            {
                if (!string.Equals(key.RecordingId, recordingId, StringComparison.Ordinal))
                    continue;
                if (doomed == null) doomed = new List<AnchorKey>();
                doomed.Add(key);
            }
            if (doomed == null) return 0;
            for (int i = 0; i < doomed.Count; i++)
                Anchors.Remove(doomed[i]);
            return doomed.Count;
        }

        private static void RemoveDedupKeysForRecordingLocked(
            HashSet<AnchorKey> set, string recordingId)
        {
            List<AnchorKey> doomed = null;
            foreach (AnchorKey key in set)
            {
                if (!string.Equals(key.RecordingId, recordingId, StringComparison.Ordinal))
                    continue;
                if (doomed == null) doomed = new List<AnchorKey>();
                doomed.Add(key);
            }
            if (doomed == null) return;
            for (int i = 0; i < doomed.Count; i++)
                set.Remove(doomed[i]);
        }

        /// <summary>Test-only: clears state silently (no log) for harness setup/teardown.</summary>
        internal static void ResetForTesting()
        {
            lock (Lock)
            {
                Anchors.Clear();
                s_currentSessionId = null;
                ResetSessionDedupSetsLocked();
            }
            SurfaceLookupOverrideForTesting = null;
        }

        /// <summary>
        /// Drop the per-session Pipeline-Lerp dedup sets so the next session
        /// emits its single Verbose / Warn lines afresh. Caller must hold
        /// <see cref="Lock"/>. Reused from Clear, ResetForTesting, and every
        /// RebuildFromMarker entry path so a stale session (orphan, no
        /// siblings, live-vessel-missing, normal rebuild) does not poison
        /// diagnostics in the next session.
        /// </summary>
        private static void ResetSessionDedupSetsLocked()
        {
            DegenerateLerpSpans.Clear();
            DivergentLerpKeys.Clear();
            SingleAnchorLerpKeys.Clear();
            ClampOutLerpKeys.Clear();
            PriorityResolutionLogged.Clear();
        }

        /// <summary>
        /// Phase 6 §7.11 priority-aware insert. Writes the supplied anchor
        /// to the session map iff no existing entry holds the slot OR the
        /// existing entry's source loses the priority comparison
        /// (<see cref="AnchorPriority.ShouldReplace"/>). Returns true on
        /// insert. Emits a per-session-deduped Pipeline-Anchor Verbose
        /// line on contention so a developer can attribute the chosen
        /// source from KSP.log.
        /// </summary>
        internal static bool PutAnchorWithPriority(AnchorCorrection candidate)
        {
            if (string.IsNullOrEmpty(candidate.RecordingId)) return false;
            var key = new AnchorKey(candidate.RecordingId, candidate.SectionIndex, candidate.Side);

            bool inserted;
            bool contention = false;
            AnchorSource existingSource = default;
            lock (Lock)
            {
                if (Anchors.TryGetValue(key, out AnchorCorrection existing))
                {
                    contention = true;
                    existingSource = existing.Source;
                    if (AnchorPriority.ShouldReplace(existing.Source, candidate.Source))
                    {
                        Anchors[key] = candidate;
                        inserted = true;
                    }
                    else
                    {
                        inserted = false;
                    }
                }
                else
                {
                    Anchors[key] = candidate;
                    inserted = true;
                }
            }

            if (contention)
            {
                bool logFirst;
                lock (Lock) { logFirst = PriorityResolutionLogged.Add(key); }
                if (logFirst)
                {
                    AnchorSource winner = inserted ? candidate.Source : existingSource;
                    AnchorSource loser  = inserted ? existingSource : candidate.Source;
                    ParsekLog.Verbose("Pipeline-Anchor", string.Format(CultureInfo.InvariantCulture,
                        "Anchor source priority resolution: recordingId={0} sectionIndex={1} side={2} " +
                        "candidates=[{3}@rank{4},{5}@rank{6}] winner={7}",
                        candidate.RecordingId, candidate.SectionIndex, candidate.Side,
                        existingSource, AnchorPriority.RankOf(existingSource),
                        candidate.Source, AnchorPriority.RankOf(candidate.Source),
                        winner));
                }
            }
            // HR-9: the magnitude check guards every anchor source, not only
            // LiveSeparation. Checked on the value that LANDS, so a candidate
            // that lost the priority comparison stays silent.
            if (inserted)
                WarnIfEpsilonExceedsBubbleRadius(candidate);
            return inserted;
        }

        /// <summary>
        /// Pure HR-9 predicate: true when an anchor epsilon is larger than the
        /// KSP physics bubble, which no real recorded offset can be (a frame
        /// mismatch or a propagation bug). NaN / infinity read true too: a
        /// non-finite epsilon is the same failure, louder.
        /// </summary>
        internal static bool EpsilonExceedsBubbleRadius(double epsilonMagnitudeM)
        {
            if (double.IsNaN(epsilonMagnitudeM) || double.IsInfinity(epsilonMagnitudeM))
                return true;
            return epsilonMagnitudeM > BubbleRadiusMetres;
        }

        /// <summary>
        /// HR-9 visible-failure Warn for an oversized anchor epsilon. Keeps the
        /// value (never zeroes it) so the next render shows the misalignment
        /// instead of silently masking it. Called once per anchor write (session
        /// rebuild time, never per frame).
        /// </summary>
        private static void WarnIfEpsilonExceedsBubbleRadius(AnchorCorrection ac)
        {
            double epsilonMagnitudeM = ac.Epsilon.magnitude;
            if (!EpsilonExceedsBubbleRadius(epsilonMagnitudeM))
                return;
            ParsekLog.Warn("Pipeline-Anchor",
                string.Format(CultureInfo.InvariantCulture,
                    "Anchor \u03b5 exceeds bubble radius: recordingId={0} sectionIndex={1} side={2} " +
                    "anchorSource={3} epsilonMagnitudeM={4} bubbleRadiusM={5}",
                    ac.RecordingId, ac.SectionIndex, ac.Side, ac.Source,
                    epsilonMagnitudeM.ToString("R", CultureInfo.InvariantCulture),
                    BubbleRadiusMetres.ToString("F0", CultureInfo.InvariantCulture)));
        }

        // -------------------------------------------------------------------
        //  Production overload — resolves recordings + tree + live position
        //  from the live game state. Writes the in-memory anchor map.
        //
        //  ERS-exempt rationale (file-level comment at top of file):
        //  the marker's OriginChildRecordingId points at the active re-fly
        //  target which is NotCommitted by construction; ERS would filter
        //  it out by definition.
        // -------------------------------------------------------------------

        /// <summary>
        /// Test-only override for the body-surface-position lookup used inside
        /// <see cref="RebuildFromMarker"/>. xUnit cannot construct real
        /// <see cref="CelestialBody"/> instances, so tests inject a closure
        /// returning a precomputed world position keyed by (bodyName, lat, lon,
        /// alt). Production code reads <c>null</c> here and falls through to
        /// <see cref="CelestialBody.GetWorldSurfacePosition"/>.
        /// </summary>
        internal static Func<string, double, double, double, Vector3d> SurfaceLookupOverrideForTesting;

        /// <summary>
        /// Production entry point invoked from <c>RewindInvoker.ConsumePostLoad</c>
        /// and <c>ParsekScenario.OnLoad</c> (design doc §17.2). Resolves
        /// recordings via <see cref="RecordingStore.CommittedRecordings"/>,
        /// trees via <see cref="RecordingStore.CommittedTrees"/>, and the live
        /// vessel's world position via <see cref="FlightGlobals.Vessels"/>.
        /// </summary>
        internal static void RebuildFromMarker(ReFlySessionMarker marker)
        {
            // Snapshot the committed list once so the test overload sees a
            // stable view even if the live store is mutated mid-rebuild.
            var recordings = new List<Recording>();
            try
            {
                IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
                if (committed != null)
                {
                    for (int i = 0; i < committed.Count; i++)
                        recordings.Add(committed[i]);
                }
            }
            catch (Exception ex)
            {
                // Should not happen — RecordingStore.CommittedRecordings is a
                // simple property — but if a race ever surfaces, log Warn and
                // bail out cleanly. HR-9.
                ParsekLog.Warn("Pipeline-Session",
                    $"RebuildFromMarker: snapshot failed ex={ex.GetType().Name}:{ex.Message}");
                Clear("snapshot-failed");
                return;
            }

            Func<string, RecordingTreeContext> treeLookup = recordingId =>
                ResolveTreeContextFromCommittedTrees(recordingId);

            Func<string, Vector3d?> liveProvider = recordingId =>
                ResolveLiveWorldPositionForRecording(recordingId, recordings);

            RebuildFromMarker(marker, recordings, treeLookup, liveProvider);
        }

        private static RecordingTreeContext ResolveTreeContextFromCommittedTrees(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return new RecordingTreeContext(null, null);

            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            if (trees == null) return new RecordingTreeContext(null, null);

            for (int i = 0; i < trees.Count; i++)
            {
                RecordingTree tree = trees[i];
                if (tree == null || tree.Recordings == null) continue;
                if (!tree.Recordings.ContainsKey(recordingId)) continue;

                BranchPoint parent = null;
                if (tree.BranchPoints != null)
                {
                    for (int b = 0; b < tree.BranchPoints.Count; b++)
                    {
                        BranchPoint bp = tree.BranchPoints[b];
                        if (bp == null || bp.ChildRecordingIds == null) continue;
                        if (bp.ChildRecordingIds.Contains(recordingId))
                        {
                            parent = bp;
                            break;
                        }
                    }
                }
                return new RecordingTreeContext(tree, parent);
            }
            return new RecordingTreeContext(null, null);
        }

        /// <summary>
        /// Resolve the persistent-vessel-id to use when looking up a live
        /// KSP <see cref="Vessel"/> for the named recording. The active
        /// re-fly recording (<see cref="ReFlySessionMarker.ActiveReFlyRecordingId"/>)
        /// is the *live* vessel being flown — BuildProvisionalRecording
        /// writes the live PID into <see cref="Recording.VesselPersistentId"/>.
        /// <see cref="Recording.SpawnedVesselPersistentId"/> is set only for
        /// Parsek-spawned ghost vessels and stays 0 on the provisional. So
        /// prefer <c>VesselPersistentId</c>; fall back to
        /// <c>SpawnedVesselPersistentId</c> for any non-active resolver
        /// caller that asks for a ghost recording's live position (rare —
        /// the anchor builder only ever passes the active id today).
        /// Returns 0 when neither field is set or the recording is missing.
        /// </summary>
        internal static uint ResolveLiveVesselPidForRecording(
            string recordingId, IReadOnlyList<Recording> recordings)
        {
            if (string.IsNullOrEmpty(recordingId) || recordings == null) return 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording r = recordings[i];
                if (r == null) continue;
                if (string.Equals(r.RecordingId, recordingId, StringComparison.Ordinal))
                {
                    if (r.VesselPersistentId != 0) return r.VesselPersistentId;
                    return r.SpawnedVesselPersistentId; // fallback (may be 0)
                }
            }
            return 0;
        }

        private static Vector3d? ResolveLiveWorldPositionForRecording(
            string recordingId, IReadOnlyList<Recording> recordings)
        {
            uint pid = ResolveLiveVesselPidForRecording(recordingId, recordings);
            if (pid == 0) return null;

            try
            {
                if (!FlightGlobals.ready) return null;
                var vessels = FlightGlobals.Vessels;
                if (vessels == null) return null;
                for (int i = 0; i < vessels.Count; i++)
                {
                    Vessel v = vessels[i];
                    if (v == null) continue;
                    if (v.persistentId == pid)
                        return v.GetWorldPos3D();
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Pipeline-Anchor",
                    $"ResolveLiveWorldPositionForRecording: ex={ex.GetType().Name}:{ex.Message}");
            }
            return null;
        }

        // -------------------------------------------------------------------
        //  Test overload — fully injectable so unit tests don't need KSP.
        // -------------------------------------------------------------------

        /// <summary>
        /// Test-friendly overload. Computes ε per ghost sibling using the
        /// supplied recordings list, tree-lookup function, and frozen-once
        /// live-position provider. Production code calls into this via the
        /// no-param overload.
        /// </summary>
        internal static void RebuildFromMarker(
            ReFlySessionMarker marker,
            IReadOnlyList<Recording> recordings,
            Func<string, RecordingTreeContext> treeLookup,
            Func<string, Vector3d?> liveWorldPositionProvider)
        {
            // L12 — Pipeline-Session Info line, fired at the START of every
            // rebuild attempt (success or failure). Bookended by L13 on
            // success or by an explicit Warn/Info on the early-out paths.
            string sessionId = marker?.SessionId ?? "<null>";
            string activeReFly = marker?.ActiveReFlyRecordingId ?? "<null>";
            string originChild = marker?.OriginChildRecordingId ?? "<null>";
            ParsekLog.Info("Pipeline-Session",
                $"RebuildFromMarker start: sessionId={sessionId} " +
                $"activeReFlyRecordingId={activeReFly} originChildRecordingId={originChild}");

            // Guard 1: marker null OR origin id empty → clear and bail. We
            // never want stale anchors leaking into a non-session render.
            if (TryHandleNullOrEmptyMarker(marker))
                return;

            if (TryHandleNoRecordings(marker, recordings))
                return;

            // Guard 2: resolve R_origin by id from the committed list.
            if (TryHandleOriginMissing(marker, recordings, out Recording rOrigin))
                return;

            // Guard 3: resolve the parent BranchPoint via the supplied tree
            // lookup. Launch-root in-place continuations intentionally have no
            // parent BP; other missing-parent markers are the orphan-marker
            // case described in §15 / log L14, so we Warn (HR-9) and bail.
            if (TryHandleParentBranchPointMissing(
                    marker, rOrigin, recordings, treeLookup, out BranchPoint bp))
                return;

            // Sibling enumeration.
            var siblingIds = new List<string>();
            if (bp.ChildRecordingIds != null)
            {
                for (int i = 0; i < bp.ChildRecordingIds.Count; i++)
                {
                    string id = bp.ChildRecordingIds[i];
                    if (string.IsNullOrEmpty(id)) continue;
                    if (string.Equals(id, marker.OriginChildRecordingId, StringComparison.Ordinal)) continue;
                    siblingIds.Add(id);
                }
            }
            if (TryHandleNoSiblings(marker, rOrigin, bp, siblingIds, recordings, treeLookup))
                return;

            // Live world read — HR-15 frozen single-shot. Key off
            // ActiveReFlyRecordingId, not OriginChildRecordingId: the
            // marker's OriginChildRecordingId is the supersede target (the
            // recording the player chose to re-fly). AtomicMarkerWrite
            // creates a NotCommitted provisional recording for the active
            // live vessel and stores its id in ActiveReFlyRecordingId. The
            // origin recording has been retired and its persistent-vessel-id
            // no longer resolves to a live KSP Vessel; only the provisional
            // does. Branch and sibling lookup still key off
            // OriginChildRecordingId — that is where the canonical
            // pre-re-fly trajectory and the parent BranchPoint live.
            if (TryHandleLiveVesselMissing(
                    marker, bp, liveWorldPositionProvider, out Vector3d live_world_at_spawn))
                return;
            // L18 — pin the frozen live position once per session. Tests
            // assert exactly one of these lines per session (HR-15 audit).
            // Both ids are logged so the audit trail captures which provider
            // key was used and which origin / parent BranchPoint drove the
            // sibling enumeration.
            ParsekLog.Verbose("Pipeline-Anchor",
                string.Format(CultureInfo.InvariantCulture,
                    "Live anchor read: sessionId={0} activeReFlyRecordingId={1} originChildRecordingId={2} " +
                    "anchorUT={3} frozenWorldPos=({4},{5},{6})",
                    marker.SessionId ?? "<no-id>",
                    marker.ActiveReFlyRecordingId ?? "<none>",
                    marker.OriginChildRecordingId,
                    bp.UT.ToString("R", CultureInfo.InvariantCulture),
                    live_world_at_spawn.x.ToString("R", CultureInfo.InvariantCulture),
                    live_world_at_spawn.y.ToString("R", CultureInfo.InvariantCulture),
                    live_world_at_spawn.z.ToString("R", CultureInfo.InvariantCulture)));

            // Resolve the live recording's section that owns bp.UT once. We
            // need it for the RELATIVE-frame guard on the live side; if it's
            // RELATIVE we cannot compute a world-space recordedOffset for
            // any sibling and must skip every one of them.
            int liveSectionIdx = TrajectoryMath.FindTrackSectionForUT(rOrigin.TrackSections, bp.UT);
            ReferenceFrame liveFrame = ReferenceFrame.Absolute;
            if (liveSectionIdx >= 0 && rOrigin.TrackSections != null)
                liveFrame = rOrigin.TrackSections[liveSectionIdx].referenceFrame;

            // Begin a fresh anchor map for this session.
            int anchorsWritten = 0;
            int skippedNoGhostPoint = 0;
            int skippedNoLivePoint = 0;
            int skippedRelative = 0;
            int skippedBodyMissing = 0;
            int skippedSplineSection = 0;

            lock (Lock)
            {
                Anchors.Clear();
                s_currentSessionId = marker.SessionId;
                ResetSessionDedupSetsLocked();
            }

            // Resolve liveFirstPoint once — every sibling pairs against the
            // same live boundary point.
            if (TryHandleLiveNoPoint(marker, rOrigin, bp, siblingIds, out TrajectoryPoint liveFirst))
                return;

            // Capture the surface-lookup once per rebuild so production and
            // test paths share one closure. Test override wins when set.
            Func<string, double, double, double, Vector3d> surfaceLookup =
                SurfaceLookupOverrideForTesting ?? DefaultSurfaceLookup;

            // Validate live body resolves before iterating siblings — a null
            // body up here means every sibling would be skipped for the same
            // reason; surface the failure once.
            Vector3d liveProbe;
            bool liveBodyOk = TryLookupSurfacePosition(
                surfaceLookup, liveFirst.bodyName, liveFirst.latitude, liveFirst.longitude, liveFirst.altitude, out liveProbe);
            if (!liveBodyOk)
            {
                ParsekLog.Verbose("Pipeline-Anchor",
                    $"RebuildFromMarker: live-body-resolve-failed bodyName={liveFirst.bodyName ?? "<null>"}");
            }

            for (int s = 0; s < siblingIds.Count; s++)
            {
                string sibId = siblingIds[s];
                Recording rSib = FindRecordingById(recordings, sibId);
                if (rSib == null)
                {
                    ParsekLog.Verbose("Pipeline-Anchor",
                        $"RebuildFromMarker: sibling-not-in-recordings sibId={sibId}");
                    skippedNoGhostPoint++;
                    continue;
                }

                if (!TryFindFirstPointAtOrAfter(rSib.Points, bp.UT, out TrajectoryPoint ghostFirst))
                {
                    ParsekLog.Verbose("Pipeline-Anchor",
                        $"RebuildFromMarker: ghost-no-point-after-bpUT sibId={sibId} " +
                        $"bpUT={bp.UT.ToString("R", CultureInfo.InvariantCulture)}");
                    skippedNoGhostPoint++;
                    continue;
                }

                // RELATIVE-frame guard. The pipeline cannot resolve
                // metres-along-anchor-axes to a world-space offset without
                // dispatching through TryResolveRelativeOffsetWorldPosition,
                // which is a Phase 4+ concern. For Phase 2 we skip the
                // section entirely and emit a Verbose line that grep gates
                // pin (L22).
                int sibSectionIdx = TrajectoryMath.FindTrackSectionForUT(rSib.TrackSections, bp.UT);
                ReferenceFrame sibFrame = ReferenceFrame.Absolute;
                if (sibSectionIdx >= 0 && rSib.TrackSections != null)
                    sibFrame = rSib.TrackSections[sibSectionIdx].referenceFrame;

                if (sibFrame == ReferenceFrame.Relative
                    || sibFrame == ReferenceFrame.OrbitalCheckpoint
                    || liveFrame == ReferenceFrame.Relative
                    || liveFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    ParsekLog.Verbose("Pipeline-Anchor",
                        $"RebuildFromMarker: section-relative-skip sibId={sibId} " +
                        $"sibFrame={sibFrame} liveFrame={liveFrame} bpUT={bp.UT.ToString("R", CultureInfo.InvariantCulture)}");
                    skippedRelative++;
                    continue;
                }

                Vector3d ghost_abs_world;
                bool ghostBodyOk = TryLookupSurfacePosition(
                    surfaceLookup, ghostFirst.bodyName, ghostFirst.latitude, ghostFirst.longitude, ghostFirst.altitude, out ghost_abs_world);
                if (!ghostBodyOk || !liveBodyOk)
                {
                    ParsekLog.Verbose("Pipeline-Anchor",
                        $"RebuildFromMarker: body-resolve-failed sibId={sibId} " +
                        $"liveBody={liveFirst.bodyName ?? "<null>"} ghostBody={ghostFirst.bodyName ?? "<null>"}");
                    skippedBodyMissing++;
                    continue;
                }

                if (sibSectionIdx < 0)
                {
                    ParsekLog.Warn("Pipeline-Anchor",
                        $"RebuildFromMarker: sibling-section-not-found sibId={sibId} " +
                        $"bpUT={bp.UT.ToString("R", CultureInfo.InvariantCulture)}");
                    skippedSplineSection++;
                    continue;
                }

                Vector3d live_abs_world = liveProbe;

                Vector3d recordedOffset = ghost_abs_world - live_abs_world;
                Vector3d target = live_world_at_spawn + recordedOffset;

                // Resolve P_smoothed_world. If a Phase 1 spline is available
                // for the sibling section, evaluate at bp.UT; otherwise fall
                // back to the raw boundary sample.
                Vector3d pSmoothedWorld;
                bool splineHit = false;
                if (SectionAnnotationStore.TryGetSmoothingSpline(rSib.RecordingId, sibSectionIdx, out SmoothingSpline spline)
                    && spline.IsValid)
                {
                    if (spline.FrameTag != 0)
                    {
                        // P1 review fix: Phase 2/3 anchor builder operates in
                        // body-fixed world space — the surfaceLookup seam is
                        // GetWorldSurfacePosition, which interprets longitude as
                        // body-fixed. Phase 4 inertial splines (FrameTag=1) emit
                        // inertial-longitude controls; passing them straight to
                        // surfaceLookup would offset ε by the body's rotation
                        // phase between recordedUT and bp.UT. A frame-aware
                        // dispatch via FrameTransform.LowerFromInertialToWorld
                        // would require composing the existing surfaceLookup
                        // seam with a rotation-phase resolver — out of scope
                        // for the seam shape this overload exposes. Skip and
                        // use the raw boundary sample as P_smoothed_world. The
                        // sub-mm precision loss for inertial-section anchors
                        // is acceptable; Phase 6 may revisit if EXO_* anchors
                        // become a precision concern. (HR-9: visible failure,
                        // HR-15: still no live state read, recordedOffset still
                        // common-mode clean.)
                        ParsekLog.Verbose("Pipeline-Anchor",
                            $"RebuildFromMarker: skipping inertial spline for anchor (FrameTag={spline.FrameTag}) " +
                            $"sibId={sibId} sectionIdx={sibSectionIdx} -- using raw boundary sample");
                        pSmoothedWorld = ghost_abs_world;
                    }
                    else
                    {
                        Vector3d posLatLonAlt = TrajectoryMath.CatmullRomFit.Evaluate(spline, bp.UT);
                        if (!TryLookupSurfacePosition(
                                surfaceLookup, ghostFirst.bodyName, posLatLonAlt.x, posLatLonAlt.y, posLatLonAlt.z,
                                out pSmoothedWorld))
                        {
                            ParsekLog.Verbose("Pipeline-Anchor",
                                $"RebuildFromMarker: smoothed-body-resolve-failed sibId={sibId} sectionIdx={sibSectionIdx}");
                            pSmoothedWorld = ghost_abs_world;
                        }
                        else
                        {
                            splineHit = true;
                        }
                    }
                }
                else
                {
                    ParsekLog.Verbose("Pipeline-Anchor",
                        $"RebuildFromMarker: no-spline-using-raw sibId={sibId} sectionIdx={sibSectionIdx}");
                    pSmoothedWorld = ghost_abs_world;
                }

                Vector3d epsilon = target - pSmoothedWorld;
                double epsilonMagnitudeM = epsilon.magnitude;

                var ac = new AnchorCorrection(
                    recordingId: rSib.RecordingId,
                    sectionIndex: sibSectionIdx,
                    side: AnchorSide.Start,
                    ut: bp.UT,
                    epsilon: epsilon,
                    source: AnchorSource.LiveSeparation);

                // L20: HR-9 visible-failure Warn, shared with every other
                // anchor writer (PutAnchorWithPriority).
                WarnIfEpsilonExceedsBubbleRadius(ac);

                lock (Lock)
                {
                    Anchors[new AnchorKey(rSib.RecordingId, sibSectionIdx, AnchorSide.Start)] = ac;
                }
                anchorsWritten++;

                ParsekLog.Info("Pipeline-Anchor",
                    string.Format(CultureInfo.InvariantCulture,
                        "Anchor ε computed: recordingId={0} sectionIndex={1} side={2} source={3} " +
                        "epsilonMagnitudeM={4} splineHit={5} bpUT={6}",
                        rSib.RecordingId, sibSectionIdx, AnchorSide.Start,
                        AnchorSource.LiveSeparation,
                        epsilonMagnitudeM.ToString("R", CultureInfo.InvariantCulture),
                        splineHit ? "true" : "false",
                        bp.UT.ToString("R", CultureInfo.InvariantCulture)));
            }

            // L13 — Pipeline-Session Info summary close-out. Bookends L12.
            ParsekLog.Info("Pipeline-Session",
                $"RebuildFromMarker complete: sessionId={marker.SessionId ?? "<no-id>"} " +
                $"siblingsConsidered={siblingIds.Count} anchorsWritten={anchorsWritten} " +
                $"skippedNoLivePoint={skippedNoLivePoint} skippedNoGhostPoint={skippedNoGhostPoint} " +
                $"skippedRelativeFrame={skippedRelative} skippedBodyMissing={skippedBodyMissing} " +
                $"skippedSplineSection={skippedSplineSection}");

            // Phase 6 (design doc §18 Phase 6, §19.2 Stage 3b): immediately
            // after the Phase-2 LiveSeparation anchors land, walk the DAG to
            // emit the remaining §7.2 — §7.10 anchor types and propagate ε
            // along BranchPoint edges per §9.1.
            RunAnchorPropagator(marker, recordings, treeLookup);
        }

        // -------------------------------------------------------------------
        //  RebuildFromMarker guard cascade (phase extract). Each helper lifts
        //  one ordered guard block verbatim — same conditions, same
        //  Clear(reason) + log — and returns true when it handled the case so
        //  the caller stops (the original `return;`). Out params carry the
        //  values a non-handled guard produced for the rest of the rebuild.
        // -------------------------------------------------------------------

        private static bool TryHandleNullOrEmptyMarker(ReFlySessionMarker marker)
        {
            if (marker == null || string.IsNullOrEmpty(marker.OriginChildRecordingId))
            {
                Clear("marker-null");
                return true;
            }
            return false;
        }

        private static bool TryHandleNoRecordings(
            ReFlySessionMarker marker, IReadOnlyList<Recording> recordings)
        {
            if (recordings == null || recordings.Count == 0)
            {
                ParsekLog.Warn("Pipeline-Anchor",
                    $"RebuildFromMarker: no recordings supplied " +
                    $"sessionId={marker.SessionId ?? "<no-id>"}");
                Clear("no-recordings");
                return true;
            }
            return false;
        }

        private static bool TryHandleOriginMissing(
            ReFlySessionMarker marker, IReadOnlyList<Recording> recordings, out Recording rOrigin)
        {
            rOrigin = FindRecordingById(recordings, marker.OriginChildRecordingId);
            if (rOrigin == null)
            {
                ParsekLog.Warn("Pipeline-Anchor",
                    $"RebuildFromMarker: marker-orphan-origin-missing " +
                    $"originChildRecordingId={marker.OriginChildRecordingId} sessionId={marker.SessionId ?? "<no-id>"}");
                Clear("marker-orphan-origin-missing");
                return true;
            }
            return false;
        }

        private static bool TryHandleParentBranchPointMissing(
            ReFlySessionMarker marker,
            Recording rOrigin,
            IReadOnlyList<Recording> recordings,
            Func<string, RecordingTreeContext> treeLookup,
            out BranchPoint bp)
        {
            RecordingTreeContext context = treeLookup != null
                ? treeLookup(rOrigin.RecordingId)
                : default;
            if (context.ParentBranchPoint == null)
            {
                if (IsInPlaceContinuationMarker(marker))
                {
                    InstallEmptyInPlaceContinuationSession(
                        marker, rOrigin, recordings, treeLookup);
                    bp = null;
                    return true;
                }

                ParsekLog.Warn("Pipeline-Anchor",
                    $"RebuildFromMarker: orphan-marker-no-parent-branchpoint " +
                    $"originRecordingId={rOrigin.RecordingId} sessionId={marker.SessionId ?? "<no-id>"}");
                Clear("orphan-marker-no-parent-branchpoint");
                bp = null;
                return true;
            }

            bp = context.ParentBranchPoint;
            return false;
        }

        private static bool TryHandleNoSiblings(
            ReFlySessionMarker marker,
            Recording rOrigin,
            BranchPoint bp,
            List<string> siblingIds,
            IReadOnlyList<Recording> recordings,
            Func<string, RecordingTreeContext> treeLookup)
        {
            if (siblingIds.Count == 0)
            {
                ParsekLog.Verbose("Pipeline-Anchor",
                    $"RebuildFromMarker: no-siblings " +
                    $"branchPointId={bp.Id ?? "<no-id>"} originRecordingId={rOrigin.RecordingId} sessionId={marker.SessionId ?? "<no-id>"}");
                // Replace any prior session's anchors with an empty map for
                // this session's id, so subsequent lookups don't return stale
                // values.
                lock (Lock)
                {
                    Anchors.Clear();
                    s_currentSessionId = marker.SessionId;
                    ResetSessionDedupSetsLocked();
                }
                ParsekLog.Info("Pipeline-Session",
                    $"RebuildFromMarker complete: sessionId={marker.SessionId ?? "<no-id>"} " +
                    $"siblingsConsidered=0 anchorsWritten=0 skippedNoLivePoint=0 " +
                    $"skippedNoGhostPoint=0 skippedRelativeFrame=0 skippedBodyMissing=0 skippedSplineSection=0");
                // Phase 6: even without LiveSeparation seeds, the propagator
                // still emits non-LiveSeparation candidates from the per-
                // recording .pann into the session map.
                RunAnchorPropagator(marker, recordings, treeLookup);
                return true;
            }
            return false;
        }

        private static bool TryHandleLiveVesselMissing(
            ReFlySessionMarker marker,
            BranchPoint bp,
            Func<string, Vector3d?> liveWorldPositionProvider,
            out Vector3d live_world_at_spawn)
        {
            Vector3d? maybeLive = liveWorldPositionProvider != null
                ? liveWorldPositionProvider(marker.ActiveReFlyRecordingId)
                : (Vector3d?)null;
            if (!maybeLive.HasValue)
            {
                ParsekLog.Warn("Pipeline-Anchor",
                    $"RebuildFromMarker: live-vessel-missing " +
                    $"activeReFlyRecordingId={marker.ActiveReFlyRecordingId ?? "<none>"} " +
                    $"originChildRecordingId={marker.OriginChildRecordingId} sessionId={marker.SessionId ?? "<no-id>"} " +
                    $"branchPointId={bp.Id ?? "<no-id>"}");
                Clear("live-vessel-missing");
                live_world_at_spawn = default;
                return true;
            }
            live_world_at_spawn = maybeLive.Value;
            return false;
        }

        private static bool TryHandleLiveNoPoint(
            ReFlySessionMarker marker,
            Recording rOrigin,
            BranchPoint bp,
            List<string> siblingIds,
            out TrajectoryPoint liveFirst)
        {
            bool liveHasPoint = TryFindFirstPointAtOrAfter(rOrigin.Points, bp.UT, out liveFirst);
            if (!liveHasPoint)
            {
                ParsekLog.Verbose("Pipeline-Anchor",
                    $"RebuildFromMarker: skipping-all-siblings reason=live-no-point " +
                    $"originRecordingId={rOrigin.RecordingId} bpUT={bp.UT.ToString("R", CultureInfo.InvariantCulture)}");
                ParsekLog.Info("Pipeline-Session",
                    $"RebuildFromMarker complete: sessionId={marker.SessionId ?? "<no-id>"} " +
                    $"siblingsConsidered={siblingIds.Count} anchorsWritten=0 skippedNoLivePoint={siblingIds.Count} " +
                    $"skippedNoGhostPoint=0 skippedRelativeFrame=0 skippedBodyMissing=0 skippedSplineSection=0");
                return true;
            }
            return false;
        }

        private static bool IsInPlaceContinuationMarker(ReFlySessionMarker marker)
        {
            // Centralised gate accepts both legacy (active == origin) and
            // post-#734 fork shapes; the rendering pipeline's anchor-rebuild
            // path needs to recognise both so the empty-in-place install fires
            // for fork-mode markers too.
            return ReFlySessionMarker.IsInPlaceContinuation(marker);
        }

        private static void InstallEmptyInPlaceContinuationSession(
            ReFlySessionMarker marker, Recording rOrigin,
            IReadOnlyList<Recording> recordings,
            Func<string, RecordingTreeContext> treeLookup)
        {
            lock (Lock)
            {
                Anchors.Clear();
                s_currentSessionId = marker.SessionId;
                ResetSessionDedupSetsLocked();
            }

            ParsekLog.Verbose("Pipeline-Anchor",
                $"RebuildFromMarker: in-place continuation: parent BP intentionally null " +
                $"originRecordingId={rOrigin?.RecordingId ?? "<no-id>"} sessionId={marker.SessionId ?? "<no-id>"}");
            ParsekLog.Info("Pipeline-Session",
                $"RebuildFromMarker complete: sessionId={marker.SessionId ?? "<no-id>"} " +
                $"siblingsConsidered=0 anchorsWritten=0 skippedNoLivePoint=0 " +
                $"skippedNoGhostPoint=0 skippedRelativeFrame=0 skippedBodyMissing=0 skippedSplineSection=0");

            // Phase 6: re-flying the launch root has no parent BranchPoint and
            // therefore no LiveSeparation seeds, but the AnchorPropagator still
            // walks the tree DAG from the provisional fork and propagates
            // recorded anchors down BranchPoint edges to child recordings (e.g.
            // a side booster recorded ref=Absolute by the BgRecorder). Without
            // this, those child ghosts play back at stale absolute coordinates
            // and drift away from the re-flown root. Mirrors the no-siblings
            // path above so every RebuildFromMarker exit runs the propagator.
            RunAnchorPropagator(marker, recordings, treeLookup);
        }

        /// <summary>
        /// Phase 6 shared tail for every <see cref="RebuildFromMarker"/> exit
        /// that installs a session: walk the DAG via
        /// <see cref="AnchorPropagator.Run"/> to emit the §7.2–§7.10 anchor
        /// types and propagate ε along BranchPoint edges. HR-9: the
        /// propagator's output is a regenerable cache, so a throw degrades
        /// to Phase-2-only behaviour rather than aborting the session-entry
        /// path.
        /// </summary>
        private static void RunAnchorPropagator(
            ReFlySessionMarker marker,
            IReadOnlyList<Recording> recordings,
            Func<string, RecordingTreeContext> treeLookup)
        {
            try
            {
                List<RecordingTree> trees = ResolveTreesForPropagator(treeLookup, recordings);
                AnchorPropagator.Run(marker, recordings, trees,
                    SurfaceLookupOverrideForTesting ?? DefaultSurfaceLookup,
                    resolver: AnchorPropagator.ResolverOverrideForTesting
                        ?? new ProductionAnchorWorldFrameResolver());
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Pipeline-AnchorPropagate",
                    $"AnchorPropagator.Run threw {ex.GetType().Name}: {ex.Message} — falling back to Phase 2 behaviour");
            }
        }

        private static List<RecordingTree> ResolveTreesForPropagator(
            Func<string, RecordingTreeContext> treeLookup,
            IReadOnlyList<Recording> recordings)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<RecordingTree>();
            if (treeLookup == null || recordings == null) return result;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording r = recordings[i];
                if (r == null || string.IsNullOrEmpty(r.RecordingId)) continue;
                RecordingTreeContext ctx = treeLookup(r.RecordingId);
                if (ctx.Tree == null) continue;
                string key = ctx.Tree.Id ?? ("<no-id>" + i);
                if (seen.Add(key))
                    result.Add(ctx.Tree);
            }
            return result;
        }

        /// <summary>
        /// Phase 6 §9.1 helper. Evaluates both <c>recorded_world(ut)</c>
        /// (the selected recorded sample's world-frame position) and
        /// <c>smoothed_world(ut)</c> (the spline + frame-tag dispatch
        /// output at <paramref name="ut"/>) for a given
        /// <c>(recordingId, sectionIndex, ut)</c>.
        /// Used by both the Phase 2 LiveSeparation path (inline) and the
        /// Phase 6 <see cref="AnchorPropagator"/> §9.1 propagation rule
        /// to compute <c>recordedOffset_at_event</c> and
        /// <c>smoothedOffset_at_event</c> on each side of a propagated edge.
        ///
        /// <para>
        /// Returns <see langword="false"/> when:
        /// <list type="bullet">
        ///   <item>The section is not <see cref="ReferenceFrame.Absolute"/>
        ///   — RELATIVE / OrbitalCheckpoint sections need a frame-aware
        ///   resolver that does not compose with <paramref name="surfaceLookup"/>'s
        ///   body-fixed semantics.</item>
        ///   <item>No recorded sample exists at or after <paramref name="ut"/>.</item>
        ///   <item>Outlier annotations exist but no clean same-section sample
        ///   exists at or after <paramref name="ut"/>.</item>
        ///   <item>The selected recorded sample's body cannot be resolved via
        ///   <paramref name="surfaceLookup"/> (production: the test
        ///   override is null and KSP can't find the body; xUnit:
        ///   the seam threw).</item>
        /// </list>
        /// On success, <paramref name="recordedWorld"/> is the selected sample's
        /// world position. Phase 9 flagged samples at the event UT win; otherwise
        /// Phase 8 outlier annotations can advance to the next clean same-section
        /// frame, while legacy/no-flags recordings keep the flat-list first-at-or-after
        /// fallback. <paramref name="smoothedWorld"/> is
        /// either the spline-evaluated world position (when a Phase 1
        /// spline is cached for the section) OR a copy of
        /// <paramref name="recordedWorld"/> with <paramref name="splineHit"/>
        /// = <see langword="false"/> (the §9.1 caller treats that as
        /// "smoothed component is the raw sample" — the offset delta is
        /// then zero and propagation degrades to identity).
        /// </para>
        ///
        /// <para>
        /// Inertial-longitude splines (FrameTag != 0) require a
        /// CelestialBody handle to lower the inertial position back to
        /// world-frame. The optional <paramref name="bodyResolver"/>
        /// supplies one — production callers pass a closure backed by
        /// <see cref="FlightGlobals.Bodies"/>; xUnit tests pass a closure
        /// backed by <c>TestBodyRegistry</c>. When the resolver is null OR
        /// returns null for the section's body name, inertial splines
        /// fall through to <paramref name="splineHit"/> = false (raw
        /// sample). Body-fixed splines (FrameTag == 0) succeed via the
        /// <paramref name="surfaceLookup"/> path even without a resolver.
        /// </para>
        /// </summary>
        internal static bool TryEvaluatePerSegmentWorldPositions(
            Recording rec,
            int sectionIndex,
            double ut,
            Func<string, double, double, double, Vector3d> surfaceLookup,
            out Vector3d recordedWorld,
            out Vector3d smoothedWorld,
            out bool splineHit,
            out string failureReason,
            Func<string, CelestialBody> bodyResolver = null)
        {
            recordedWorld = default;
            smoothedWorld = default;
            splineHit = false;
            failureReason = null;

            if (rec == null)
            {
                failureReason = "rec-null";
                return false;
            }
            if (rec.TrackSections == null || sectionIndex < 0
                || sectionIndex >= rec.TrackSections.Count)
            {
                failureReason = "section-out-of-range";
                return false;
            }
            TrackSection section = rec.TrackSections[sectionIndex];
            if (section.referenceFrame != ReferenceFrame.Absolute)
            {
                failureReason = "section-not-absolute";
                return false;
            }
            // Phase 9 (design doc §12, §15.17, §18 Phase 9): prefer a
            // StructuralEventSnapshot-flagged sample at the exact event UT over
            // the legacy closest-at-or-after path. The flagged sample carries the
            // recorder's physics-precision capture at the structural event UT, so
            // anchor ε at re-fly merge points lands at meter-scale instead of
            // tens-of-meters tick-interpolation noise. Recordings without the
            // flag (format <= v9) miss every flagged-sample lookup and fall through
            // to TryFindFirstPointAtOrAfter — exactly today's behaviour. The flagged
            // lookup is intentionally scoped to this TrackSection's frames: the flat
            // Points list can contain same-UT samples from adjacent sections, including
            // RELATIVE-frame points whose lat/lon/alt fields are anchor-local metres.
            // Tolerance: 1.0s — conservative, well above a single physics tick;
            // production candidate UTs come straight from BranchPoint.UT which
            // matches the flagged sample's UT to physics precision, so the
            // tolerance just guards against round-trip jitter.
            const double Phase9FlaggedTolerance = 1.0;
            int flaggedIdx = AnchorCandidateBuilder.TryFindFlaggedSampleAtUT(
                section.frames, ut, Phase9FlaggedTolerance);
            TrajectoryPoint sample;
            if (flaggedIdx >= 0)
            {
                sample = section.frames[flaggedIdx];
                ParsekLog.Verbose("Pipeline-Smoothing", string.Format(CultureInfo.InvariantCulture,
                    "anchor sample selected: recordingId={0} sectionIndex={1} ut={2} " +
                    "flagged=true sampleUT={3} delta={4}",
                    rec.RecordingId, sectionIndex,
                    ut.ToString("R", CultureInfo.InvariantCulture),
                    sample.ut.ToString("R", CultureInfo.InvariantCulture),
                    (sample.ut - ut).ToString("R", CultureInfo.InvariantCulture)));
            }
            else
            {
                OutlierFlags outlierFlags;
                if (SectionAnnotationStore.TryGetOutlierFlags(
                        rec.RecordingId, sectionIndex, out outlierFlags)
                    && outlierFlags != null
                    && outlierFlags.RejectedCount > 0)
                {
                    if (!TryFindFirstNonRejectedFrameAtOrAfter(
                            section.frames, ut, outlierFlags,
                            out int sampleIndex, out sample, out int rejectedSkipped))
                    {
                        failureReason = "no-clean-sample";
                        ParsekLog.Verbose("Pipeline-Smoothing", string.Format(CultureInfo.InvariantCulture,
                            "anchor sample skipped: recordingId={0} sectionIndex={1} ut={2} " +
                            "reason=no-clean-sample rejectedCount={3}",
                            rec.RecordingId, sectionIndex,
                            ut.ToString("R", CultureInfo.InvariantCulture),
                            outlierFlags.RejectedCount));
                        return false;
                    }

                    ParsekLog.Verbose("Pipeline-Smoothing", string.Format(CultureInfo.InvariantCulture,
                        "anchor sample selected: recordingId={0} sectionIndex={1} ut={2} " +
                        "flagged=false outlierAware=true sampleIndex={3} sampleUT={4} delta={5} rejectedSkipped={6}",
                        rec.RecordingId, sectionIndex,
                        ut.ToString("R", CultureInfo.InvariantCulture),
                        sampleIndex,
                        sample.ut.ToString("R", CultureInfo.InvariantCulture),
                        (sample.ut - ut).ToString("R", CultureInfo.InvariantCulture),
                        rejectedSkipped));
                }
                else if (!TryFindFirstPointAtOrAfter(rec.Points, ut, out sample))
                {
                    failureReason = "no-sample";
                    return false;
                }
                else
                {
                    ParsekLog.Verbose("Pipeline-Smoothing", string.Format(CultureInfo.InvariantCulture,
                        "anchor sample selected: recordingId={0} sectionIndex={1} ut={2} " +
                        "flagged=false outlierAware=false sampleUT={3} delta={4}",
                        rec.RecordingId, sectionIndex,
                        ut.ToString("R", CultureInfo.InvariantCulture),
                        sample.ut.ToString("R", CultureInfo.InvariantCulture),
                        (sample.ut - ut).ToString("R", CultureInfo.InvariantCulture)));
                }
            }
            if (!TryLookupSurfacePosition(
                    surfaceLookup, sample.bodyName,
                    sample.latitude, sample.longitude, sample.altitude,
                    out recordedWorld))
            {
                failureReason = "body-resolve-failed";
                return false;
            }

            // Spline branch — body-fixed (FrameTag=0) routes through the
            // surfaceLookup directly; inertial (FrameTag=1, ExoPropulsive /
            // ExoBallistic) routes through DispatchSplineWorldByFrameTag
            // which lowers the inertial-longitude controls back to world
            // space using the body's rotation phase. Without the inertial
            // dispatch, every burn / coast edge degraded to identity
            // propagation in §9.1 (ultrareview P1-B fix).
            smoothedWorld = recordedWorld;
            if (SectionAnnotationStore.TryGetSmoothingSpline(rec.RecordingId, sectionIndex, out SmoothingSpline spline)
                && spline.IsValid)
            {
                Vector3d posLatLonAlt = TrajectoryMath.CatmullRomFit.Evaluate(spline, ut);
                if (spline.FrameTag == 0)
                {
                    if (TryLookupSurfacePosition(
                            surfaceLookup, sample.bodyName,
                            posLatLonAlt.x, posLatLonAlt.y, posLatLonAlt.z,
                            out Vector3d smoothed))
                    {
                        smoothedWorld = smoothed;
                        splineHit = true;
                    }
                }
                else
                {
                    // FrameTag = 1 (inertial). Need a CelestialBody handle
                    // to drive LowerFromInertialToWorld. xUnit injects via
                    // bodyResolver + FrameTransform.RotationPeriodForTesting
                    // + FrameTransform.WorldSurfacePositionForTesting;
                    // production resolves through FlightGlobals. Compare
                    // via object.ReferenceEquals so a TestBodyRegistry-built
                    // CelestialBody (uninitialised Unity object) is not
                    // treated as null by Unity's overloaded `==`.
                    CelestialBody body = bodyResolver != null
                        ? bodyResolver(sample.bodyName) : null;
                    if (!object.ReferenceEquals(body, null))
                    {
                        Vector3d worldPos = TrajectoryMath.FrameTransform.DispatchSplineWorldByFrameTag(
                            spline.FrameTag,
                            posLatLonAlt.x, posLatLonAlt.y, posLatLonAlt.z,
                            body, ut, rec.RecordingId, sectionIndex);
                        if (!double.IsNaN(worldPos.x)
                            && !double.IsNaN(worldPos.y)
                            && !double.IsNaN(worldPos.z))
                        {
                            smoothedWorld = worldPos;
                            splineHit = true;
                        }
                    }
                }
            }
            return true;
        }

        // -------------------------------------------------------------------
        //  helpers
        // -------------------------------------------------------------------

        private static Recording FindRecordingById(IReadOnlyList<Recording> recordings, string id)
        {
            if (recordings == null || string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording r = recordings[i];
                if (r == null) continue;
                if (string.Equals(r.RecordingId, id, StringComparison.Ordinal))
                    return r;
            }
            return null;
        }

        /// <summary>
        /// Linear scan for the first <see cref="TrajectoryPoint"/> with
        /// <c>ut &gt;= ut</c>. Recordings store points in monotonically
        /// increasing UT order so a binary search would also work; the
        /// list is small enough at re-fly entry that linear is acceptable
        /// and matches existing patterns in <see cref="TrajectoryMath"/>.
        /// </summary>
        private static bool TryFindFirstPointAtOrAfter(
            List<TrajectoryPoint> points, double ut, out TrajectoryPoint pt)
        {
            pt = default;
            if (points == null || points.Count == 0) return false;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].ut >= ut)
                {
                    pt = points[i];
                    return true;
                }
            }
            return false;
        }

        internal static bool TryFindFirstNonRejectedFrameAtOrAfter(
            IList<TrajectoryPoint> frames,
            double ut,
            OutlierFlags rejected,
            out int selectedIndex,
            out TrajectoryPoint pt,
            out int rejectedSkipped)
        {
            selectedIndex = -1;
            pt = default;
            rejectedSkipped = 0;
            if (frames == null || frames.Count == 0) return false;

            int firstAtOrAfter = -1;
            for (int i = 0; i < frames.Count; i++)
            {
                if (frames[i].ut >= ut)
                {
                    firstAtOrAfter = i;
                    break;
                }
            }
            if (firstAtOrAfter < 0) return false;

            if (rejected == null || rejected.RejectedCount <= 0)
            {
                selectedIndex = firstAtOrAfter;
                pt = frames[firstAtOrAfter];
                return true;
            }

            for (int i = firstAtOrAfter; i < frames.Count; i++)
            {
                if (rejected.IsRejected(i))
                {
                    rejectedSkipped++;
                    continue;
                }

                selectedIndex = i;
                pt = frames[i];
                return true;
            }

            return false;
        }

        /// <summary>
        /// Resolves <c>(bodyName, lat, lon, alt)</c> to a world-space position
        /// via either the test override or KSP's <see cref="CelestialBody"/>
        /// API. Returns false when the body cannot be resolved (xUnit, missing
        /// body name, or transient KSP state).
        /// </summary>
        private static bool TryLookupSurfacePosition(
            Func<string, double, double, double, Vector3d> lookup,
            string bodyName,
            double lat, double lon, double alt,
            out Vector3d worldPos)
        {
            worldPos = default;
            if (lookup == null || string.IsNullOrEmpty(bodyName)) return false;
            try
            {
                worldPos = lookup(bodyName, lat, lon, alt);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static Vector3d DefaultSurfaceLookup(string bodyName, double lat, double lon, double alt)
        {
            CelestialBody body = string.IsNullOrEmpty(bodyName)
                ? null
                : FlightGlobals.GetBodyByName(bodyName);
            if (body == null)
                throw new InvalidOperationException($"CelestialBody '{bodyName}' not resolvable");
            return body.GetWorldSurfacePosition(lat, lon, alt);
        }

        // -------------------------------------------------------------------
        //  Phase 3 (design doc §6.4 / §8 / §19.2 Stage 4) Pipeline-Lerp
        //  notification entry points. The renderer does NOT log per-frame
        //  for the lerp path; instead the math evaluator + the consumer hook
        //  call these once per (recordingId, sectionIndex) per session, and
        //  RenderSessionState owns the dedup set. This keeps L4 (the
        //  Pipeline-frame-summary VerboseRateLimited line — owned by the
        //  engine) as the only per-frame surface for lerp counts.
        // -------------------------------------------------------------------

        /// <summary>
        /// Called by <see cref="AnchorCorrectionInterval.EvaluateAt"/> when a
        /// Both-end interval has <c>End.UT &lt;= Start.UT</c>. Emits a
        /// <c>[Pipeline-Lerp]</c> Warn ONCE per session per
        /// <c>(recordingId, sectionIndex, End-side)</c>; subsequent calls
        /// with the same key are dropped silently. HR-9: the Warn is the
        /// visible-failure surface for the degenerate-span case.
        /// </summary>
        internal static void NotifyDegenerateLerpSpan(
            string recordingId, int sectionIndex, double evalUT, double startUT, double endUT)
        {
            if (string.IsNullOrEmpty(recordingId)) return;
            var key = new AnchorKey(recordingId, sectionIndex, AnchorSide.End);
            bool first;
            lock (Lock) { first = DegenerateLerpSpans.Add(key); }
            if (!first) return;
            ParsekLog.Warn("Pipeline-Lerp",
                string.Format(CultureInfo.InvariantCulture,
                    "degenerate-span recordingId={0} sectionIndex={1} ut={2} startUT={3} endUT={4}",
                    recordingId, sectionIndex,
                    evalUT.ToString("F3", CultureInfo.InvariantCulture),
                    startUT.ToString("F3", CultureInfo.InvariantCulture),
                    endUT.ToString("F3", CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// Called by the consumer hook once per evaluation when the interval
        /// is a <see cref="AnchorIntervalKind.Both"/>. Emits a
        /// <c>[Pipeline-Lerp]</c> Warn ONCE per session per
        /// <c>(recordingId, sectionIndex)</c> when
        /// <see cref="AnchorCorrectionInterval.HasSignificantDivergence"/>
        /// returns true. Per design doc §8 the lerp still proceeds (HR-9: keep
        /// the value, log the Warn) so the player sees the smoothed result
        /// but the developer can investigate.
        /// </summary>
        internal static void NotifyLerpDivergenceCheck(in AnchorCorrectionInterval interval)
        {
            if (interval.Kind != AnchorIntervalKind.Both) return;
            if (!interval.HasSignificantDivergence(out double magnitudeM)) return;
            if (string.IsNullOrEmpty(interval.Start.RecordingId)) return;

            var key = new AnchorKey(
                interval.Start.RecordingId, interval.Start.SectionIndex, AnchorSide.Start);
            bool first;
            lock (Lock) { first = DivergentLerpKeys.Add(key); }
            if (!first) return;

            double segmentLengthS = interval.End.UT - interval.Start.UT;
            ParsekLog.Warn("Pipeline-Lerp",
                string.Format(CultureInfo.InvariantCulture,
                    "epsilon-divergence recordingId={0} sectionIndex={1} divergenceM={2} segmentLengthS={3}",
                    interval.Start.RecordingId, interval.Start.SectionIndex,
                    magnitudeM.ToString("F1", CultureInfo.InvariantCulture),
                    segmentLengthS.ToString("F1", CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// Called by the consumer hook once per evaluation when the interval
        /// is <see cref="AnchorIntervalKind.StartOnly"/> or
        /// <see cref="AnchorIntervalKind.EndOnly"/>. Emits a
        /// <c>[Pipeline-Lerp]</c> Verbose ONCE per session per
        /// <c>(recordingId, sectionIndex, side)</c>. Per §19.2 Stage 4 the
        /// "single-anchor → constant ε" line is the diagnostic that proves
        /// the segment had no end-side anchor available.
        /// </summary>
        internal static void NotifySingleAnchorLerpCase(in AnchorCorrectionInterval interval)
        {
            string recId;
            int sectionIdx;
            AnchorSide side;
            switch (interval.Kind)
            {
                case AnchorIntervalKind.StartOnly:
                    recId = interval.Start.RecordingId;
                    sectionIdx = interval.Start.SectionIndex;
                    side = AnchorSide.Start;
                    break;
                case AnchorIntervalKind.EndOnly:
                    recId = interval.End.RecordingId;
                    sectionIdx = interval.End.SectionIndex;
                    side = AnchorSide.End;
                    break;
                default:
                    return;
            }
            if (string.IsNullOrEmpty(recId)) return;

            var key = new AnchorKey(recId, sectionIdx, side);
            bool first;
            lock (Lock) { first = SingleAnchorLerpKeys.Add(key); }
            if (!first) return;

            ParsekLog.Verbose("Pipeline-Lerp",
                string.Format(CultureInfo.InvariantCulture,
                    "Single-anchor case recordingId={0} sectionIndex={1} side={2}",
                    recId, sectionIdx, side));
        }

        /// <summary>
        /// Called by <see cref="AnchorCorrectionInterval.EvaluateAt"/> when a
        /// Both-end interval is queried with <c>ut</c> outside
        /// <c>[Start.UT, End.UT]</c> and the lerp's <c>tNorm</c> clamps to 0
        /// or 1. Per HR-7 the consumer never queries outside the section's
        /// range in production; if a clamp does fire, surface it once per
        /// session per <c>(recordingId, sectionIndex)</c> so a boundary bug
        /// does not silently mask itself. Verbose level (not Warn) — the
        /// math is still sound (clamped, not extrapolated).
        /// </summary>
        internal static void NotifyLerpClampOut(
            string recordingId, int sectionIndex, double evalUT, double startUT, double endUT)
        {
            if (string.IsNullOrEmpty(recordingId)) return;
            var key = new AnchorKey(recordingId, sectionIndex, AnchorSide.Start);
            bool first;
            lock (Lock) { first = ClampOutLerpKeys.Add(key); }
            if (!first) return;
            ParsekLog.Verbose("Pipeline-Lerp",
                string.Format(CultureInfo.InvariantCulture,
                    "EvaluateAt-clamp-out recordingId={0} sectionIndex={1} ut={2} startUT={3} endUT={4}",
                    recordingId, sectionIndex,
                    evalUT.ToString("F3", CultureInfo.InvariantCulture),
                    startUT.ToString("F3", CultureInfo.InvariantCulture),
                    endUT.ToString("F3", CultureInfo.InvariantCulture)));
        }
    }
}
