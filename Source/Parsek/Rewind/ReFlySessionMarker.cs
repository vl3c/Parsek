using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Result of <see cref="ReFlySessionMarker.ResolveInPlaceContinuationTarget"/>.
    /// Pure data carrier for the swap decision so unit tests can pin the
    /// decision without touching live KSP state.
    /// </summary>
    internal struct InPlaceContinuationTarget
    {
        public bool ShouldSwap;
        public string TargetRecordingId;
        public string TargetVesselName;
        public uint TargetVesselPersistentId;
        public string Reason;
    }

    /// <summary>
    /// A player recovery of a real vessel that the live predicted-ending conversion
    /// (owner ruling Q13 / Q13b) skipped because this Re-Fly session was running. It is held
    /// on the session marker and written to the ledger only when the session MERGES
    /// (<see cref="SupersedeCommit.CommitSkippedRecoveriesOnMerge"/>); a Discard drops it
    /// with the marker, because the Discard reloads a world in which the recovery never
    /// happened. Persisted as <see cref="NodeName"/> children of the marker node (additive).
    /// </summary>
    internal sealed class ReFlySkippedRecovery
    {
        internal const string NodeName = "SKIPPED_RECOVERY";

        public string LaunchGuid;
        public double RecoveryUT;
        public string VesselName;
        public uint VesselPersistentId;
    }

    /// <summary>
    /// Singleton ScenarioModule entry marking that a re-fly session is live
    /// (design doc section 5.7). Written atomically in the same synchronous
    /// code path that creates the provisional re-fly recording; cleared on
    /// merge, return-to-Space-Center, quit-without-merge, retry (with a fresh
    /// session id), full-revert, and load-time validation failure.
    ///
    /// <para>Persisted as a single <c>REFLY_SESSION_MARKER</c> ConfigNode on
    /// ParsekScenario. This Phase 1 type defines only the shape; behavior
    /// wiring (validation, spare-set, zombie cleanup) lands in later phases.</para>
    /// </summary>
    public class ReFlySessionMarker
    {
        /// <summary>Unique GUID per invocation/retry (design §5.7).</summary>
        public string SessionId;

        /// <summary>RecordingTree this re-fly belongs to (design §5.7).</summary>
        public string TreeId;

        /// <summary>
        /// The NotCommitted provisional re-fly recording created at §6.3 step 1 (design §5.7).
        /// </summary>
        public string ActiveReFlyRecordingId;

        /// <summary>Supersede target — the child recording being re-flown (design §5.7).</summary>
        public string OriginChildRecordingId;

        /// <summary>
        /// Supersede target at invocation time: the slot's current effective
        /// recording id before this re-fly appends any new relation. Legacy
        /// markers load with null and merge falls back to
        /// <see cref="OriginChildRecordingId"/>.
        /// </summary>
        public string SupersedeTargetId;

        /// <summary>Invoked RewindPoint (design §5.7).</summary>
        public string RewindPointId;

        /// <summary>
        /// Root part persistentId for the selected Re-Fly slot at invocation
        /// time. When present, playback uses this live part position as the
        /// active Re-Fly anchor instead of the vessel-level world position.
        /// </summary>
        public uint SelectedRootPartPersistentId;

        /// <summary>Planetarium UT at which the session was invoked (design §5.7).</summary>
        public double InvokedUT;

        /// <summary>
        /// Rewind-point UT captured from <c>rp.UT</c> in
        /// <c>RewindInvoker.AtomicMarkerWrite</c>. Stable, exact cutoff for
        /// gates that need "before the rewind moment" semantics — unlike
        /// <see cref="InvokedUT"/>, this is NOT advanced by post-load
        /// Planetarium init, deferred <c>onFlightReady</c> dispatch, or the
        /// quicksave-load step. Used by the engine's render-only
        /// session-suppressed companion-debris carve-out
        /// (<c>GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris</c>)
        /// to separate kept pre-rewind history from the replaced-future
        /// portion of an origin-parented debris chain.
        /// <para>
        /// Defaults to <see cref="double.NaN"/>. Consumers MUST treat
        /// <see cref="double.NaN"/> AND any non-positive value (<c>&lt;= 0.0</c>)
        /// as the same "unset / no cutoff available" sentinel and fall
        /// back to whatever conservative default the gate prescribes
        /// (typically "hide the suppressed row"). NaN exists on legacy
        /// markers that pre-date this field; non-positive values are not
        /// produced by <c>AtomicMarkerWrite</c> today but are defended
        /// against because Planetarium UTs are by contract non-negative
        /// and zero / negative would itself indicate a corrupt marker.
        /// </para>
        /// </summary>
        public double RewindPointUT = double.NaN;

        /// <summary>Wall-clock timestamp at invocation (ISO 8601 UTC; design §5.7).</summary>
        public string InvokedRealTime;

        /// <summary>
        /// True when the Re-Fly session was invoked in the in-place
        /// continuation case: the player keeps flying the same physical
        /// vessel as the slot's origin recording, so
        /// <see cref="OriginChildRecordingId"/> and the strip-selected
        /// vessel pid match. The active attempt is forked into a separate
        /// <see cref="ActiveReFlyRecordingId"/> recording that supersedes
        /// origin at commit; before this flag, in-place sessions pointed
        /// the marker at the origin id directly and mutated the origin
        /// recording in flight (issue #734).
        /// </summary>
        public bool InPlaceContinuation;

        /// <summary>
        /// Snapshot of <see cref="BranchPoint.Id"/>s that already existed
        /// in the marker's tree at session-creation time. Used by
        /// <see cref="SupersedeCommit.HasReFlySessionStructuralMutation"/>
        /// as a session-local baseline so structural-mutation auto-seal
        /// fires only on branch points authored DURING this Re-Fly —
        /// pre-existing BPs that the load-time
        /// <c>SpliceMissingCommittedRecordingsIntoLoadedTree</c> path
        /// re-grafts back into the loaded tree are excluded. Stored as
        /// repeated <c>preSessionBranchPointId</c> values; absent on
        /// markers created before this field shipped, in which case the
        /// structural-mutation gate is conservatively skipped.
        /// </summary>
        public List<string> PreSessionBranchPointIds;

        /// <summary>
        /// The vessels this session's invoke held back for the committed future (design
        /// section 2.12 Rule 3, <see cref="ReFlyInvokeHold"/>). The hold despawns them, so a
        /// save written during the session no longer holds them; the flight scene redraws
        /// their hold ghosts from this list after every reload
        /// (<c>ParsekFlight.RestoreReFlyInvokeHoldsFromMarker</c>). Stored as
        /// <see cref="ReFlyInvokeHold.EntryNodeName"/> children; empty when nothing was held.
        /// </summary>
        internal List<ReFlyHoldEntry> InvokeHolds = new List<ReFlyHoldEntry>();

        /// <summary>
        /// Recoveries of real vessels the live predicted-ending conversion skipped while this
        /// session ran (<see cref="ReFlySkippedRecovery"/>): one entry per recovered launch,
        /// the earliest recovery kept. Written to the ledger on Merge, dropped on Discard.
        /// </summary>
        internal List<ReFlySkippedRecovery> SkippedRecoveries = new List<ReFlySkippedRecovery>();

        /// <summary>
        /// True only on a marker read back by <see cref="LoadFrom"/>; never saved. The invoke
        /// scene's marker is built in memory, so this tells the hold restore apart on the
        /// invoke scene (where the deferred invoke can finish before flight-ready) and after
        /// a load of a save written during the session.
        /// </summary>
        internal bool LoadedFromSave;

        internal const string NodeName = "REFLY_SESSION_MARKER";

        /// <summary>
        /// Returns true when <paramref name="marker"/> represents an
        /// in-place Re-Fly continuation: <see cref="InPlaceContinuation"/>
        /// is set by <c>RewindInvoker.AtomicMarkerWrite</c> when it forks
        /// the attempt off the same physical vessel as origin (issue #734).
        /// All in-place gating across the codebase routes through this
        /// helper so call sites cannot drift to ad-hoc shape checks.
        /// </summary>
        public static bool IsInPlaceContinuation(ReFlySessionMarker marker)
        {
            if (marker == null || !marker.InPlaceContinuation)
                return false;
            return !string.IsNullOrEmpty(marker.ActiveReFlyRecordingId)
                && !string.IsNullOrEmpty(marker.OriginChildRecordingId);
        }

        /// <summary>Saves into a dedicated child node on the parent.</summary>
        public void SaveInto(ConfigNode parent)
        {
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            var ic = CultureInfo.InvariantCulture;
            ConfigNode node = parent.AddNode(NodeName);
            node.AddValue("sessionId", SessionId ?? "");
            node.AddValue("treeId", TreeId ?? "");
            node.AddValue("activeReFlyRecordingId", ActiveReFlyRecordingId ?? "");
            node.AddValue("originChildRecordingId", OriginChildRecordingId ?? "");
            node.AddValue("supersedeTargetId", SupersedeTargetId ?? "");
            node.AddValue("rewindPointId", RewindPointId ?? "");
            if (SelectedRootPartPersistentId != 0u)
                node.AddValue("selectedRootPartPersistentId", SelectedRootPartPersistentId.ToString(ic));
            node.AddValue("invokedUT", InvokedUT.ToString("R", ic));
            if (!double.IsNaN(RewindPointUT))
                node.AddValue("rewindPointUT", RewindPointUT.ToString("R", ic));
            if (!string.IsNullOrEmpty(InvokedRealTime))
                node.AddValue("invokedRealTime", InvokedRealTime);
            if (InPlaceContinuation)
                node.AddValue("inPlaceContinuation", "true");
            if (PreSessionBranchPointIds != null)
            {
                // Always emit the sentinel so absent-vs-empty round-trips
                // safely. Round-trip readers distinguish "field present,
                // empty list" (post-fix marker on a tree with no BPs at
                // invocation) from "field absent" (legacy marker, gate
                // conservatively skipped).
                node.AddValue("preSessionBranchPointIdsPresent", "true");
                for (int i = 0; i < PreSessionBranchPointIds.Count; i++)
                {
                    string id = PreSessionBranchPointIds[i];
                    if (!string.IsNullOrEmpty(id))
                        node.AddValue("preSessionBranchPointId", id);
                }
            }
            if (InvokeHolds != null)
            {
                for (int i = 0; i < InvokeHolds.Count; i++)
                    ReFlyInvokeHold.SaveEntry(node, InvokeHolds[i]);
            }
            if (SkippedRecoveries != null)
            {
                for (int i = 0; i < SkippedRecoveries.Count; i++)
                {
                    ReFlySkippedRecovery r = SkippedRecoveries[i];
                    if (r == null || string.IsNullOrEmpty(r.LaunchGuid)) continue;
                    ConfigNode child = node.AddNode(ReFlySkippedRecovery.NodeName);
                    child.AddValue("guid", r.LaunchGuid);
                    child.AddValue("ut", r.RecoveryUT.ToString("R", ic));
                    if (!string.IsNullOrEmpty(r.VesselName))
                        child.AddValue("vessel", r.VesselName);
                    if (r.VesselPersistentId != 0u)
                        child.AddValue("pid", r.VesselPersistentId.ToString(ic));
                }
            }
        }

        /// <summary>Loads from a single <see cref="NodeName"/> node (caller supplies the node directly).</summary>
        public static ReFlySessionMarker LoadFrom(ConfigNode node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            var ic = CultureInfo.InvariantCulture;
            var m = new ReFlySessionMarker { LoadedFromSave = true };

            string sid = node.GetValue("sessionId");
            m.SessionId = string.IsNullOrEmpty(sid) ? null : sid;

            string tid = node.GetValue("treeId");
            m.TreeId = string.IsNullOrEmpty(tid) ? null : tid;

            string active = node.GetValue("activeReFlyRecordingId");
            m.ActiveReFlyRecordingId = string.IsNullOrEmpty(active) ? null : active;

            string origin = node.GetValue("originChildRecordingId");
            m.OriginChildRecordingId = string.IsNullOrEmpty(origin) ? null : origin;

            string supersedeTarget = node.GetValue("supersedeTargetId");
            m.SupersedeTargetId = string.IsNullOrEmpty(supersedeTarget) ? null : supersedeTarget;

            string rp = node.GetValue("rewindPointId");
            m.RewindPointId = string.IsNullOrEmpty(rp) ? null : rp;

            string selectedRootPartPidStr = node.GetValue("selectedRootPartPersistentId");
            uint selectedRootPartPid;
            if (!string.IsNullOrEmpty(selectedRootPartPidStr)
                && uint.TryParse(
                    selectedRootPartPidStr,
                    NumberStyles.Integer,
                    ic,
                    out selectedRootPartPid))
            {
                m.SelectedRootPartPersistentId = selectedRootPartPid;
            }

            string utStr = node.GetValue("invokedUT");
            double ut;
            if (!string.IsNullOrEmpty(utStr) && double.TryParse(utStr, NumberStyles.Float, ic, out ut))
                m.InvokedUT = ut;

            // Legacy markers without `rewindPointUT` stay at the NaN default.
            // Gates that consume RewindPointUT must treat NaN as "no cutoff
            // available" and apply their own conservative fallback.
            string rpUtStr = node.GetValue("rewindPointUT");
            double rpUt;
            if (!string.IsNullOrEmpty(rpUtStr) && double.TryParse(rpUtStr, NumberStyles.Float, ic, out rpUt))
                m.RewindPointUT = rpUt;

            m.InvokedRealTime = node.GetValue("invokedRealTime");

            string inPlaceFlag = node.GetValue("inPlaceContinuation");
            m.InPlaceContinuation = string.Equals(
                inPlaceFlag, "true", StringComparison.OrdinalIgnoreCase);

            string presentFlag = node.GetValue("preSessionBranchPointIdsPresent");
            if (string.Equals(presentFlag, "true", StringComparison.OrdinalIgnoreCase))
            {
                m.PreSessionBranchPointIds = new List<string>();
                string[] ids = node.GetValues("preSessionBranchPointId");
                if (ids != null)
                {
                    for (int i = 0; i < ids.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(ids[i]))
                            m.PreSessionBranchPointIds.Add(ids[i]);
                    }
                }
            }

            ConfigNode[] holds = node.GetNodes(ReFlyInvokeHold.EntryNodeName);
            if (holds != null)
            {
                for (int i = 0; i < holds.Length; i++)
                {
                    ReFlyHoldEntry entry = ReFlyInvokeHold.LoadEntry(holds[i]);
                    if (entry != null)
                        m.InvokeHolds.Add(entry);
                }
            }

            ConfigNode[] skipped = node.GetNodes(ReFlySkippedRecovery.NodeName);
            if (skipped != null)
            {
                for (int i = 0; i < skipped.Length; i++)
                {
                    string guid = skipped[i].GetValue("guid");
                    double recUt;
                    if (string.IsNullOrEmpty(guid)
                        || !double.TryParse(skipped[i].GetValue("ut"), NumberStyles.Float, ic, out recUt))
                        continue;
                    uint recPid;
                    uint.TryParse(skipped[i].GetValue("pid"), NumberStyles.Integer, ic, out recPid);
                    m.SkippedRecoveries.Add(new ReFlySkippedRecovery
                    {
                        LaunchGuid = guid,
                        RecoveryUT = recUt,
                        VesselName = skipped[i].GetValue("vessel"),
                        VesselPersistentId = recPid,
                    });
                }
            }

            return m;
        }

        /// <summary>
        /// The live recovery handler skipped the predicted-ending conversion for the launch
        /// <paramref name="launchGuid"/> because this session runs: remember it (one entry per
        /// launch, the earliest recovery kept). False when nothing was added.
        /// </summary>
        internal bool NoteSkippedRecovery(
            string launchGuid, double recoveryUT, string vesselName, uint vesselPersistentId)
        {
            string guid = VesselLaunchIdentity.NormalizeGuid(launchGuid);
            if (guid == null || double.IsNaN(recoveryUT) || double.IsInfinity(recoveryUT))
                return false;
            if (SkippedRecoveries == null)
                SkippedRecoveries = new List<ReFlySkippedRecovery>();
            for (int i = 0; i < SkippedRecoveries.Count; i++)
            {
                ReFlySkippedRecovery existing = SkippedRecoveries[i];
                if (existing == null
                    || !string.Equals(existing.LaunchGuid, guid, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (recoveryUT < existing.RecoveryUT)
                    existing.RecoveryUT = recoveryUT;
                return false;
            }
            SkippedRecoveries.Add(new ReFlySkippedRecovery
            {
                LaunchGuid = guid,
                RecoveryUT = recoveryUT,
                VesselName = vesselName,
                VesselPersistentId = vesselPersistentId,
            });
            return true;
        }

        /// <summary>
        /// In-place continuation Re-Fly marker carve-out for
        /// <c>RestoreActiveTreeFromPending</c>. When the marker represents
        /// an in-place continuation (<see cref="InPlaceContinuation"/>=true)
        /// and the marker's recording id is present in the freshly-popped
        /// tree, the restore coroutine MUST resolve the expected active
        /// vessel from the marker's recording -- NOT from the tree's stale
        /// <c>ActiveRecordingId</c> (which still points at the pre-rewind
        /// active vessel, just stripped). Returns
        /// <c>ShouldSwap=true</c> with the new target identity when the swap
        /// applies; otherwise <c>ShouldSwap=false</c> with a Reason describing
        /// why the carve-out was skipped (telemetry).
        /// <para>
        /// Pure static so unit tests can drive every branch without a live
        /// KSP scene or a running coroutine.
        /// </para>
        /// </summary>
        /// <param name="marker">Live marker from <c>ParsekScenario.Instance.ActiveReFlySessionMarker</c>, or null.</param>
        /// <param name="treeId">Freshly-popped tree's id.</param>
        /// <param name="treeActiveRecordingId">Tree's stale <c>ActiveRecordingId</c> (read from the rewind quicksave's .sfs).</param>
        /// <param name="resolveRecording">Function that maps a recording id to its <c>(name, pid)</c> pair from the tree's <c>Recordings</c> map. Returns null when the id is not in the tree.</param>
        internal static InPlaceContinuationTarget ResolveInPlaceContinuationTarget(
            ReFlySessionMarker marker,
            string treeId,
            string treeActiveRecordingId,
            Func<string, (string vesselName, uint persistentId)?> resolveRecording)
        {
            if (marker == null)
            {
                return new InPlaceContinuationTarget
                {
                    ShouldSwap = false,
                    Reason = "no-marker",
                };
            }
            if (string.IsNullOrEmpty(marker.ActiveReFlyRecordingId)
                || string.IsNullOrEmpty(marker.OriginChildRecordingId))
            {
                return new InPlaceContinuationTarget
                {
                    ShouldSwap = false,
                    Reason = "marker-fields-empty",
                };
            }
            if (!IsInPlaceContinuation(marker))
            {
                // Placeholder pattern (no InPlaceContinuation flag) -- the
                // tree's ActiveRecordingId still points at the live
                // pre-rewind vessel which is what we want; no swap.
                return new InPlaceContinuationTarget
                {
                    ShouldSwap = false,
                    Reason = "placeholder-pattern",
                };
            }
            if (!string.IsNullOrEmpty(marker.TreeId)
                && !string.IsNullOrEmpty(treeId)
                && !string.Equals(marker.TreeId, treeId, StringComparison.Ordinal))
            {
                // Tree id mismatch -- a previous session's stale marker, or a
                // different tree being restored. Don't swap.
                return new InPlaceContinuationTarget
                {
                    ShouldSwap = false,
                    Reason = "marker-tree-id-mismatch",
                };
            }
            if (string.Equals(
                    marker.ActiveReFlyRecordingId,
                    treeActiveRecordingId,
                    StringComparison.Ordinal))
            {
                // Already pointing at the marker's recording (e.g., the rewind
                // quicksave was authored mid-session, after the previous Re-Fly).
                // No swap needed; existing wait-on-PID path is correct.
                return new InPlaceContinuationTarget
                {
                    ShouldSwap = false,
                    Reason = "already-pointing-at-marker",
                };
            }
            if (resolveRecording == null)
            {
                return new InPlaceContinuationTarget
                {
                    ShouldSwap = false,
                    Reason = "no-resolver",
                };
            }
            var resolved = resolveRecording(marker.ActiveReFlyRecordingId);
            if (!resolved.HasValue)
            {
                // Marker's recording is not in the freshly-popped tree --
                // either the tree was scoped down by sidecar hydration
                // failures, or this is a stale marker. Don't swap; the
                // existing wait-on-PID path will time out and the merge
                // dialog will surface the Limbo state.
                return new InPlaceContinuationTarget
                {
                    ShouldSwap = false,
                    Reason = "marker-recording-missing-from-tree",
                };
            }
            return new InPlaceContinuationTarget
            {
                ShouldSwap = true,
                TargetRecordingId = marker.ActiveReFlyRecordingId,
                TargetVesselName = resolved.Value.vesselName,
                TargetVesselPersistentId = resolved.Value.persistentId,
                Reason = "in-place-continuation",
            };
        }
    }
}
