using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The pure half of a plain rewind's spawn scope (RecordingStore services plan, service M):
    /// which spawned vessels a rewind strips or keeps, the owner-vessel strip and the
    /// stable-situation predicate. Reads the committed list through
    /// <see cref="RecordingStore.CommittedRecordings"/>; logs keep their own tags.
    /// </summary>
    internal static partial class RewindSpawnScope
    {

        /// <summary>
        /// Result of scoping a plain rewind's spawned-vessel PID strip.
        /// </summary>
        internal sealed class RewindSpawnStripScope
        {
            /// <summary>Spawned pids a replaying recording re-produces: strip them.</summary>
            internal readonly HashSet<uint> StripPids = new HashSet<uint>();

            /// <summary>Spawned pids of committed history no replaying recording re-produces: keep.</summary>
            internal readonly HashSet<uint> KeptPids = new HashSet<uint>();

            /// <summary>Ids of the recordings holding a kept pid (their spawn state is preserved).</summary>
            internal readonly HashSet<string> KeptHolderRecordingIds = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// Pids of foreign vessels a tree adopted (inventory transfer, or a board / dock onto
            /// the vessel, <see cref="ForeignInventoryTransfer.CollectForeignAdoptedVesselMemberRecordingIds"/>): never stripped by
            /// their holder, and their holder's spawn state resets so the chain re-spawns the tip.
            /// </summary>
            internal readonly HashSet<uint> ForeignAdoptedPids = new HashSet<uint>();
        }

        /// <summary>
        /// True when <paramref name="rec"/> will replay (ghost and terminal spawn) after a
        /// rewind whose playhead lands on <paramref name="adjustedUT"/>: it is already in
        /// replay scope, or its activation start lies at or after the landing UT (within the
        /// scope tolerance). A recording that answers false is historical: the replay-scope
        /// gate (<see cref="PlaybackScopeTracker.IsHistoricalNeverReplayed"/>) suppresses both
        /// its ghost and its terminal spawn after the rewind. An unknown landing UT (NaN /
        /// infinite) answers true, so an unscoped call keeps the strip-everything behavior.
        /// </summary>
        internal static bool WillReplayAfterRewind(Recording rec, double adjustedUT)
        {
            if (rec == null)
                return false;
            if (double.IsNaN(adjustedUT) || double.IsInfinity(adjustedUT))
                return true;
            double activationStartUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec);
            return !PlaybackScopeTracker.IsHistoricalNeverReplayed(
                rec.RecordingId, adjustedUT, activationStartUT);
        }

        /// <summary>
        /// Whether a recording that replays after the rewind will re-produce the vessel
        /// <paramref name="holder"/> spawned (its <c>SpawnedVesselPersistentId</c>). The
        /// candidates, in order: the holder itself (<see cref="HolderReplayReproducesItsSpawn"/>:
        /// a superseded holder only when the rewind lands before its flight); the continuation its terminal spawn was
        /// handed to; any other member of its chain (the chain tip owns the terminal spawn,
        /// and an optimizer split can leave the spawn fields on an earlier segment); and any
        /// recording that flies that same vessel. The last route matches a KSP-unique spawn
        /// pid by pid alone, and an adoption-stamped (craft-baked) pid only when the launch
        /// guids do not conclusively differ, so a later relaunch of the same craft does not
        /// count as re-producing an earlier launch's vessel. A recording that flies a vessel its
        /// own tree adopted by inventory transfer (<see cref="FliesTransferAdoptedVessel"/>)
        /// never counts on the continuation route or that last route: the vessel existed before
        /// its tree, and its replay ghosts that vessel rather than producing a second one, so a
        /// rewind save that holds the vessel keeps it for the chain walker to claim and hold.
        /// </summary>
        internal static bool IsSpawnedVesselReproducedByRewindReplay(
            Recording holder,
            IReadOnlyList<Recording> recordings,
            double adjustedUT,
            out string via,
            ICollection<string> transferMemberIds = null)
        {
            via = null;
            if (holder == null || holder.SpawnedVesselPersistentId == 0)
                return false;

            if (HolderReplayReproducesItsSpawn(holder, adjustedUT))
            {
                via = "holder-replays";
                return true;
            }

            if (recordings == null)
                return false;

            uint pid = holder.SpawnedVesselPersistentId;
            bool uniqueSpawnPid = pid != holder.VesselPersistentId;
            string supersededBy = holder.TerminalSpawnSupersededByRecordingId;

            for (int i = 0; i < recordings.Count; i++)
            {
                Recording other = recordings[i];
                if (IsHolderOrNoCandidate(holder, other))
                    continue;

                bool fliesAdoptedVessel = FliesTransferAdoptedVessel(other, recordings, transferMemberIds);
                string reason = ClassifyReproductionRoute(
                    holder, other, pid, uniqueSpawnPid, supersededBy, fliesAdoptedVessel,
                    out bool adoptedContinuation);
                if (adoptedContinuation)
                {
                    if (!RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: spawned pid={0} of '{1}' (id={2}) is not re-produced by " +
                                "its superseding continuation '{3}': it flies the vessel its tree adopted by " +
                                "inventory transfer, so its replay ghosts the real vessel",
                                pid, holder.VesselName ?? "<unnamed>",
                                holder.RecordingId ?? "<no-id>", other.RecordingId ?? "<no-id>"));
                    continue;
                }

                if (reason == null)
                    continue;
                if (!WillReplayAfterRewind(other, adjustedUT))
                    continue;

                via = reason + ":" + (other.RecordingId ?? "<no-id>");
                return true;
            }

            return false;
        }

        /// <summary>
        /// The holder route: true when <paramref name="holder"/> replays after the rewind and
        /// that replay re-produces its spawned vessel. A holder whose terminal spawn a later
        /// continuation superseded never spawns on its own replay
        /// (<see cref="GhostPlaybackLogic.TryRejectSpawnForRecordingState"/> refuses it first),
        /// so it counts only when the rewind lands before its flight (activation start at or
        /// after <paramref name="adjustedUT"/>, within the scope tolerance): the rewind save
        /// then predates the vessel. A superseded holder that is merely still in replay scope
        /// behind the landing UT (latched earlier in the session) re-produces nothing, and the
        /// continuation, chain and same-vessel routes decide.
        /// </summary>
        internal static bool HolderReplayReproducesItsSpawn(Recording holder, double adjustedUT)
        {
            if (!WillReplayAfterRewind(holder, adjustedUT))
                return false;
            if (string.IsNullOrEmpty(holder.TerminalSpawnSupersededByRecordingId))
                return true;
            if (double.IsNaN(adjustedUT) || double.IsInfinity(adjustedUT))
                return true;
            double activationStartUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(holder);
            return adjustedUT <= activationStartUT + PlaybackScopeTracker.ActivationToleranceSeconds;
        }

        /// <summary>
        /// True when <paramref name="other"/> is no reproduction candidate for
        /// <paramref name="holder"/>: null, the holder itself, or a recording carrying the
        /// holder's (non-empty) id.
        /// </summary>
        internal static bool IsHolderOrNoCandidate(Recording holder, Recording other)
        {
            if (other == null || ReferenceEquals(other, holder))
                return true;
            return !string.IsNullOrEmpty(holder.RecordingId)
                && string.Equals(other.RecordingId, holder.RecordingId, StringComparison.Ordinal);
        }

        /// <summary>
        /// The route by which <paramref name="other"/>, if it replays, would re-produce the
        /// vessel <paramref name="holder"/> spawned (pid <paramref name="pid"/>): the holder's
        /// superseding continuation, a member of its chain in the same tree, or a recording
        /// flying the same vessel (by pid alone for a unique spawn pid, else unless the launch
        /// guids conclusively differ; never one flying a transfer-adopted vessel). Null when no
        /// route applies. <paramref name="adoptedContinuation"/> is true (and the route null)
        /// when <paramref name="other"/> is the superseding continuation but flies a
        /// transfer-adopted vessel.
        /// </summary>
        internal static string ClassifyReproductionRoute(
            Recording holder, Recording other, uint pid, bool uniqueSpawnPid,
            string supersededBy, bool fliesAdoptedVessel, out bool adoptedContinuation)
        {
            adoptedContinuation = false;
            if (!string.IsNullOrEmpty(supersededBy)
                && string.Equals(other.RecordingId, supersededBy, StringComparison.Ordinal))
            {
                if (fliesAdoptedVessel)
                {
                    adoptedContinuation = true;
                    return null;
                }
                return "superseding-continuation-replays";
            }
            if (!string.IsNullOrEmpty(holder.ChainId)
                && string.Equals(other.ChainId, holder.ChainId, StringComparison.Ordinal)
                && string.Equals(other.TreeId, holder.TreeId, StringComparison.Ordinal))
            {
                return "chain-member-replays";
            }
            if (other.VesselPersistentId == pid
                && !fliesAdoptedVessel
                && (uniqueSpawnPid
                    || !VesselLaunchIdentity.GuidsConclusivelyDiffer(
                        other.RecordedVesselGuid, holder.RecordedVesselGuid)))
            {
                return "same-vessel-recording-replays";
            }
            return null;
        }

        /// <summary>
        /// Splits the committed recordings' spawned-vessel pids into the ones a plain rewind
        /// strips (a replaying recording re-produces the vessel) and the ones it keeps
        /// (committed history: the vessel exists at the rewind target and nothing that replays
        /// will spawn it again, so stripping it would lose it for good). A pid is stripped when
        /// ANY holder's vessel is re-produced. A holder whose spawn is a foreign vessel its tree
        /// adopted by inventory transfer, a board / dock onto it or a switch to it
        /// (<see cref="ForeignInventoryTransfer.FindAdoptedForeignVesselMember"/>) neither strips nor keeps its pid: that vessel existed before the tree, so the rewind
        /// save holds its pre-adoption self, which the chain walker claims and ghosts, and the
        /// holder's spawn state resets so the chain tip spawns again at its end.
        /// </summary>
        internal static RewindSpawnStripScope ResolveRewindSpawnStripScope(
            IReadOnlyList<Recording> recordings, double adjustedUT,
            ICollection<string> transferMemberIds = null)
        {
            var scope = new RewindSpawnStripScope();
            if (recordings == null)
                return scope;

            var keptHolders = new List<Recording>();
            // The committed list and the committed trees hold the same recording objects
            // (RecordingStore.CollectAllCommittedRecordings returns both), so each holder is
            // decided once; Recording keeps reference equality.
            var decidedHolders = new HashSet<Recording>();
            int duplicateHolders = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording holder = recordings[i];
                if (holder == null || holder.SpawnedVesselPersistentId == 0)
                    continue;
                if (!decidedHolders.Add(holder))
                {
                    duplicateHolders++;
                    continue;
                }
                uint pid = holder.SpawnedVesselPersistentId;
                Recording adoptedMember = ForeignInventoryTransfer.FindAdoptedForeignVesselMember(
                    holder, recordings, transferMemberIds);
                if (adoptedMember != null)
                {
                    if (scope.ForeignAdoptedPids.Add(pid) && !RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: leave spawned pid={0} of '{1}' (id={2}) in the rewind save: " +
                                "a foreign vessel its tree adopted by inventory transfer, a board / dock or a switch (member={3}), " +
                                "so its chain ghosts the real vessel and spawns the tip again",
                                pid, holder.VesselName ?? "<unnamed>",
                                holder.RecordingId ?? "<no-id>",
                                adoptedMember.RecordingId ?? "<no-id>"));
                    continue;
                }
                if (IsSpawnedVesselReproducedByRewindReplay(
                        holder, recordings, adjustedUT, out string via, transferMemberIds))
                {
                    if (scope.StripPids.Add(pid) && !RecordingStore.SuppressLogging)
                        ParsekLog.Verbose("Rewind",
                            string.Format(CultureInfo.InvariantCulture,
                                "Rewind strip scope: strip spawned pid={0} of '{1}' (id={2}) via {3}",
                                pid, holder.VesselName ?? "<unnamed>",
                                holder.RecordingId ?? "<no-id>", via ?? "unknown"));
                }
                else
                {
                    keptHolders.Add(holder);
                }
            }

            RecordKeptHolders(scope, keptHolders, adjustedUT);

            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    string.Format(CultureInfo.InvariantCulture,
                        "Rewind strip scope: adjustedUT={0} stripPids={1} keptHistoryPids={2} keptHolders={3} foreignAdoptedPids={4} duplicateHolderEntries={5}",
                        adjustedUT.ToString("F1", CultureInfo.InvariantCulture),
                        scope.StripPids.Count, scope.KeptPids.Count, scope.KeptHolderRecordingIds.Count,
                        scope.ForeignAdoptedPids.Count, duplicateHolders));
            return scope;
        }

        /// <summary>
        /// Records the holders no replay re-produces as committed history: their pids (unless
        /// another holder of the same pid is stripped) and their ids, one log line each.
        /// </summary>
        internal static void RecordKeptHolders(
            RewindSpawnStripScope scope, List<Recording> keptHolders, double adjustedUT)
        {
            for (int i = 0; i < keptHolders.Count; i++)
            {
                Recording holder = keptHolders[i];
                uint pid = holder.SpawnedVesselPersistentId;
                // Another holder of the same pid is re-produced: the vessel is stripped and
                // this holder's spawn state is reset with everyone else's.
                if (scope.StripPids.Contains(pid))
                    continue;
                scope.KeptPids.Add(pid);
                if (!string.IsNullOrEmpty(holder.RecordingId))
                    scope.KeptHolderRecordingIds.Add(holder.RecordingId);
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Verbose("Rewind",
                        string.Format(CultureInfo.InvariantCulture,
                            "Rewind strip scope: keep spawned pid={0} of '{1}' (id={2}) as committed history " +
                            "(no recording that replays after adjustedUT={3} re-produces it)",
                            pid, holder.VesselName ?? "<unnamed>",
                            holder.RecordingId ?? "<no-id>",
                            adjustedUT.ToString("F1", CultureInfo.InvariantCulture)));
            }
        }

        internal static bool IsTransferMemberId(Recording rec, ICollection<string> transferMemberIds)
        {
            return rec != null && transferMemberIds != null
                && !string.IsNullOrEmpty(rec.RecordingId)
                && transferMemberIds.Contains(rec.RecordingId);
        }

        /// <summary>
        /// True when <paramref name="rec"/> flies a vessel its own tree adopted by inventory
        /// transfer: it is an InventoryTransfer member (<paramref name="transferMemberIds"/>),
        /// or another recording of the same tree that flies a member's vessel (the member's
        /// chain continuation). False when no member ids are given.
        /// </summary>
        internal static bool FliesTransferAdoptedVessel(
            Recording rec, IReadOnlyList<Recording> recordings, ICollection<string> transferMemberIds)
        {
            if (rec == null || transferMemberIds == null || transferMemberIds.Count == 0)
                return false;
            if (IsTransferMemberId(rec, transferMemberIds))
                return true;
            if (rec.VesselPersistentId == 0 || recordings == null)
                return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording member = recordings[i];
                if (member == null || ReferenceEquals(member, rec)
                    || !IsTransferMemberId(member, transferMemberIds))
                    continue;
                if (member.VesselPersistentId == rec.VesselPersistentId
                    && string.Equals(member.TreeId, rec.TreeId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The plain rewind's PID-strip resolver (passed to <see cref="PreProcessRewindSave(string, HashSet{string}, Func{double, HashSet{uint}}, double)"/>):
        /// scopes the strip over every committed recording at the save's adjusted UT and
        /// records the kept holders for the OnLoad playback reset.
        /// </summary>
        internal static HashSet<uint> ResolveRewindStripSpawnedPids(double adjustedUT)
        {
            var recordings = RecordingStore.CollectAllCommittedRecordings();
            RewindSpawnStripScope scope = ResolveRewindSpawnStripScope(
                recordings, adjustedUT,
                ForeignInventoryTransfer.CollectForeignAdoptedVesselMemberRecordingIds(RecordingStore.CommittedTrees));
            // A kept holder whose vessel the rewind save lacks (the save predates that flight in
            // real time) is not kept: the plan drops it from the keep set and names what the
            // OnLoad reset latches into replay scope so it comes back.
            RewindMaterializePlan plan = ResolveRewindMaterializePlan(
                recordings, adjustedUT, scope, RewindContext.RewindSaveInventory,
                EffectiveState.ComputeLiveTimelineInactiveRecordingIds(recordings).Keys,
                EffectiveState.IsRecoveredByLedgerRowLive,
                EffectiveState.IsTerminatedByLedgerRowLive);
            RewindContext.SetHistoricalSpawnKeepRecordingIds(scope.KeptHolderRecordingIds);
            RewindContext.SetRewindMaterializeRecordingIds(plan.LatchRecordingIds);
            return scope.StripPids;
        }

        /// <summary>
        /// The plain rewind's claimed-vessel resolver: every vessel a ghost chain over the
        /// committed trees holds back at the save's adjusted UT (chain keys and folded claims),
        /// whose rewind-save copy the hold ghost draws until the claim. Null when the UT is
        /// unknown.
        /// </summary>
        internal static HashSet<uint> ResolveRewindClaimedVesselPids(double adjustedUT)
        {
            if (double.IsNaN(adjustedUT) || RecordingStore.CommittedTrees == null || RecordingStore.CommittedTrees.Count == 0)
                return null;
            return CollectHeldBackVesselPids(GhostChainWalker.ComputeAllGhostChains(RecordingStore.CommittedTrees, adjustedUT));
        }

        /// <summary>Pure: the pid of every vessel the chains hold back.</summary>
        internal static HashSet<uint> CollectHeldBackVesselPids(Dictionary<uint, GhostChain> chains)
        {
            var pids = new HashSet<uint>();
            if (chains == null)
                return pids;
            foreach (var kv in chains)
            {
                if (kv.Value == null) continue;
                List<ChainClaimedVessel> held = kv.Value.HeldBackVessels();
                for (int i = 0; i < held.Count; i++)
                    if (held[i].Pid != 0)
                        pids.Add(held[i].Pid);
            }
            return pids;
        }
    }
}
