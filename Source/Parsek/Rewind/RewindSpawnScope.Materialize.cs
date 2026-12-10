using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RewindSpawnScope
    {
        /// <summary>
        /// What a plain rewind's save itself holds, read from the file before the strip runs:
        /// its vessels by (persistentId, launch guid) and the ids of the recordings its own Parsek
        /// scenario held, which are the recordings committed before the save was written in real
        /// time. A recording the save does not know was flown after the save was written, at a
        /// game time the player had gone back to, so the save holds none of its results.
        /// </summary>
        internal sealed class RewindSaveInventory
        {
            /// <summary>Every VESSEL of the save's FLIGHTSTATE: (persistentId, launch guid or null).</summary>
            internal readonly List<(uint pid, string guid)> Vessels = new List<(uint pid, string guid)>();

            /// <summary>The recording ids the save's Parsek scenario holds.</summary>
            internal readonly HashSet<string> KnownRecordingIds = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// False when the save carries no Parsek scenario: what it knew cannot be told, so no
            /// recording is brought back on its account.
            /// </summary>
            internal bool HasParsekScenario;

            /// <summary>True when the save's Parsek scenario held <paramref name="recordingId"/>.</summary>
            internal bool KnowsRecording(string recordingId)
            {
                return !string.IsNullOrEmpty(recordingId) && KnownRecordingIds.Contains(recordingId);
            }

            /// <summary>
            /// The SCENARIO name of the Parsek scenario module. A literal, not a nameof, so this
            /// plain data type names no scenario type (it would join the architecture type knot).
            /// </summary>
            internal const string ParsekScenarioNodeName = "ParsekScenario";

            internal string Describe()
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "vessels={0} savedRecordings={1} parsekScenario={2}",
                    Vessels.Count, KnownRecordingIds.Count, HasParsekScenario);
            }

            /// <summary>
            /// Reads the inventory of a rewind save: <paramref name="flightState"/>'s VESSEL nodes
            /// and the <c>recordingId</c> of every RECORDING under the ParsekScenario SCENARIO of
            /// <paramref name="gameNode"/> (committed and inert trees alike). Either node may be null.
            /// </summary>
            internal static RewindSaveInventory Read(ConfigNode gameNode, ConfigNode flightState)
            {
                var inventory = new RewindSaveInventory();
                if (flightState != null)
                {
                    ConfigNode[] vessels = flightState.GetNodes("VESSEL");
                    for (int i = 0; i < vessels.Length; i++)
                    {
                        uint pid;
                        if (!uint.TryParse(vessels[i].GetValue("persistentId"), NumberStyles.Integer,
                                CultureInfo.InvariantCulture, out pid))
                            continue;
                        inventory.Vessels.Add((pid, VesselLaunchIdentity.TryReadVesselGuid(vessels[i])));
                    }
                }

                ConfigNode[] scenarios = gameNode != null ? gameNode.GetNodes("SCENARIO") : new ConfigNode[0];
                for (int i = 0; i < scenarios.Length; i++)
                {
                    if (!string.Equals(scenarios[i].GetValue("name"), ParsekScenarioNodeName, StringComparison.Ordinal))
                        continue;
                    inventory.HasParsekScenario = true;
                    CollectRecordingIds(scenarios[i], inventory.KnownRecordingIds);
                    break;
                }
                return inventory;
            }

            private static void CollectRecordingIds(ConfigNode scenario, HashSet<string> ids)
            {
                ConfigNode[] trees = scenario.GetNodes("RECORDING_TREE");
                for (int t = 0; t < trees.Length; t++)
                    AddRecordingIds(trees[t].GetNodes("RECORDING"), ids);
                AddRecordingIds(scenario.GetNodes("RECORDING"), ids);
            }

            private static void AddRecordingIds(ConfigNode[] recordingNodes, HashSet<string> ids)
            {
                for (int r = 0; r < recordingNodes.Length; r++)
                {
                    string id = recordingNodes[r].GetValue("recordingId");
                    if (!string.IsNullOrEmpty(id))
                        ids.Add(id);
                }
            }
        }

        /// <summary>
        /// True when a vessel of <paramref name="inventory"/> is the recording's spawn / adoption
        /// endpoint (<see cref="VesselLaunchIdentity.LiveVesselIsRecordedSpawn"/>, the post-load
        /// reconcile's own test), or the vessel the recording flew
        /// (<see cref="VesselLaunchIdentity.LiveVesselIsRecordedLaunch"/>).
        /// </summary>
        internal static bool SaveHoldsVesselOf(RewindSaveInventory inventory, Recording rec)
        {
            if (inventory == null || rec == null)
                return false;
            for (int i = 0; i < inventory.Vessels.Count; i++)
            {
                uint pid = inventory.Vessels[i].pid;
                string guid = inventory.Vessels[i].guid;
                if (VesselLaunchIdentity.LiveVesselIsRecordedSpawn(rec, pid, guid)
                    || VesselLaunchIdentity.LiveVesselIsRecordedLaunch(rec, pid, guid))
                    return true;
            }
            return false;
        }

        /// <summary>Why a kept holder whose vessel the rewind save may lack is or is not brought back.</summary>
        internal enum KeptHolderVerdict
        {
            /// <summary>The rewind save holds the vessel: committed history kept in place.</summary>
            Present,
            /// <summary>The save knew the recording and still lacks the vessel: it left the world before the save.</summary>
            KnownToSave,
            /// <summary>A later continuation owns the vessel's end spawn.</summary>
            SupersededSpawn,
            /// <summary>A Re-Fly supersede relation or a rewind retirement hides the recording.</summary>
            TimelineInactive,
            /// <summary>The player recovered the vessel after the commit.</summary>
            Recovered,
            /// <summary>The player terminated the vessel after the commit.</summary>
            Terminated,
            /// <summary>The recording does not end in a vessel that spawns.</summary>
            NotSpawnable,
            /// <summary>Committed history the rewind save does not hold: bring it back.</summary>
            Materialize,
        }

        /// <summary>
        /// Pure: decides a kept holder (a committed recording whose spawned vessel the strip kept
        /// as committed history, <see cref="ResolveRewindSpawnStripScope"/>). The holder is
        /// brought back only when the rewind save neither holds its vessel nor knew the recording
        /// (the save predates the flight in real time), and nothing on the timeline says the
        /// vessel ended: a superseded end spawn, an inactive timeline, a recovery or termination
        /// row, or an ending that never spawns.
        /// </summary>
        internal static KeptHolderVerdict ClassifyKeptHolder(
            Recording holder,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            Func<Recording, bool> isRecoveredByLedger,
            Func<Recording, bool> isTerminatedByLedger)
        {
            if (holder == null || inventory == null || SaveHoldsVesselOf(inventory, holder))
                return KeptHolderVerdict.Present;
            if (!inventory.HasParsekScenario || inventory.KnowsRecording(holder.RecordingId))
                return KeptHolderVerdict.KnownToSave;
            if (!string.IsNullOrEmpty(holder.TerminalSpawnSupersededByRecordingId))
                return KeptHolderVerdict.SupersededSpawn;
            if (IsInSet(timelineInactiveIds, holder.RecordingId))
                return KeptHolderVerdict.TimelineInactive;
            if (holder.TerminalStateValue == TerminalState.Recovered
                || (isRecoveredByLedger != null && isRecoveredByLedger(holder)))
                return KeptHolderVerdict.Recovered;
            if (isTerminatedByLedger != null && isTerminatedByLedger(holder))
                return KeptHolderVerdict.Terminated;
            if (holder.VesselDestroyed || HasNonSpawnableTerminal(holder))
                return KeptHolderVerdict.NotSpawnable;
            return KeptHolderVerdict.Materialize;
        }

        /// <summary>Why a recording that holds no spawned vessel is or is not replayed with the history it belongs to.</summary>
        internal enum CompanionVerdict
        {
            /// <summary>Nothing to bring back, or the recording replays or is kept anyway.</summary>
            NotCandidate,
            /// <summary>Its remaining ghost, flags or both come back: latch it.</summary>
            Latch,
            /// <summary>Its end spawn would run with no claim to show the vessel still exists: left alone.</summary>
            SpawnRisk,
        }

        /// <summary>
        /// Pure: decides a committed recording that holds no spawned vessel (pid 0). It is
        /// replayed alongside the history the rewind brings back when it is historical at the
        /// landing UT, timeline-active, unknown to the rewind save, its vessel is not in the
        /// save, and it has something left to show: it is still under way at the landing UT (its
        /// ghost) or it holds flag plants or pick-ups (its flags). Its replay must not spawn a
        /// vessel (a gate refuses its end spawn whatever its spawn fields say,
        /// <see cref="IsEndSpawnRefusedRegardless"/>): a spawnable recording with no claim may be
        /// one whose vessel died after its end, and that is history too.
        /// </summary>
        internal static CompanionVerdict ClassifyCompanion(
            Recording rec,
            IReadOnlyList<Recording> recordings,
            double adjustedUT,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            out string reason)
        {
            reason = null;
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || rec.SpawnedVesselPersistentId != 0)
                return CompanionVerdict.NotCandidate;
            if (inventory == null || !inventory.HasParsekScenario || inventory.KnowsRecording(rec.RecordingId))
                return CompanionVerdict.NotCandidate;
            if (IsInSet(timelineInactiveIds, rec.RecordingId))
                return CompanionVerdict.NotCandidate;
            if (WillReplayAfterRewind(rec, adjustedUT))
                return CompanionVerdict.NotCandidate;
            bool underWay = rec.EndUT > adjustedUT;
            bool flags = ReplayedFlagCatchUp.HasFlagHistory(rec);
            if (!underWay && !flags)
                return CompanionVerdict.NotCandidate;
            if (SaveHoldsVesselOf(inventory, rec))
                return CompanionVerdict.NotCandidate;
            if (!IsEndSpawnRefusedRegardless(rec, recordings, out reason))
            {
                reason = "end spawn not refused without a claim";
                return CompanionVerdict.SpawnRisk;
            }
            reason = (underWay ? "under-way" : "ended") + (flags ? "+flags" : "") + " (" + reason + ")";
            return CompanionVerdict.Latch;
        }

        /// <summary>
        /// Pure: true when a gate of the end-spawn decision refuses the recording whatever its
        /// spawn fields say: a superseded end spawn, a parallel chain branch, a non-tip chain
        /// segment, a non-leaf whose vessel goes on in the tree, or an ending that never spawns.
        /// <paramref name="reason"/> names the gate.
        /// </summary>
        internal static bool IsEndSpawnRefusedRegardless(
            Recording rec, IReadOnlyList<Recording> recordings, out string reason)
        {
            reason = null;
            if (rec == null)
            {
                reason = "no recording";
                return true;
            }
            if (!string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId))
                reason = "terminal spawn superseded";
            else if (rec.ChainBranch > 0)
                reason = "chain branch";
            else if (IsChainMidSegmentIn(rec, recordings))
                reason = "chain mid-segment";
            else if (HasNonSpawnableTerminal(rec))
                reason = "terminal " + rec.TerminalStateValue.Value.ToString();
            else if (HasSamePidContinuationIn(rec, recordings))
                reason = "non-leaf";
            return reason != null;
        }

        /// <summary>Pure: the recording has a terminal state that is neither spawnable nor an escape candidate.</summary>
        internal static bool HasNonSpawnableTerminal(Recording rec)
        {
            return rec != null
                && rec.TerminalStateValue.HasValue
                && !GhostPlaybackLogic.IsSpawnableTerminal(rec.TerminalStateValue.Value)
                && !Recording.IsEscapeTrajectoryTerminalCandidate(rec);
        }

        /// <summary>Pure: a later primary segment of the recording's chain exists in <paramref name="recordings"/>.</summary>
        internal static bool IsChainMidSegmentIn(Recording rec, IReadOnlyList<Recording> recordings)
        {
            if (rec == null || recordings == null || string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0
                || rec.ChainBranch > 0)
                return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording other = recordings[i];
                if (other != null && other.ChainId == rec.ChainId && other.ChainBranch == 0
                    && other.ChainIndex > rec.ChainIndex)
                    return true;
            }
            return false;
        }

        /// <summary>Pure: a child of the recording's branch point flies the same vessel.</summary>
        internal static bool HasSamePidContinuationIn(Recording rec, IReadOnlyList<Recording> recordings)
        {
            if (rec == null || recordings == null || string.IsNullOrEmpty(rec.ChildBranchPointId)
                || rec.VesselPersistentId == 0)
                return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording other = recordings[i];
                if (other != null && !ReferenceEquals(other, rec)
                    && other.ParentBranchPointId == rec.ChildBranchPointId
                    && other.VesselPersistentId == rec.VesselPersistentId)
                    return true;
            }
            return false;
        }

        private static bool IsInSet(ICollection<string> ids, string id)
        {
            return ids != null && !string.IsNullOrEmpty(id) && ids.Contains(id);
        }

        /// <summary>
        /// The recordings a plain rewind brings back although they are historical, and the kept
        /// holders it stops keeping (<see cref="ResolveRewindMaterializePlan"/>).
        /// </summary>
        internal sealed class RewindMaterializePlan
        {
            /// <summary>Ids to latch into replay scope after the load.</summary>
            internal readonly HashSet<string> LatchRecordingIds = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>Kept holders whose vessel the save lacks: their spawn state resets and they spawn again.</summary>
            internal readonly HashSet<string> MaterializedHolderIds = new HashSet<string>(StringComparer.Ordinal);

            internal int KeptPresent;
            internal int KeptAbsentKnownToSave;
            internal int KeptAbsentExcluded;
            internal int ChainMembersLatched;
            internal int CompanionsLatched;
            internal int CompanionsSpawnRisk;
        }

        /// <summary>
        /// Owner rule: committed history must exist on the timeline. A plain rewind keeps an
        /// earlier tree's spawned vessel as committed history (<see cref="ResolveRewindSpawnStripScope"/>),
        /// which assumes the rewind save holds it. When the save was written before that flight
        /// in real time (the player went back to an earlier point and flew it), the vessel is
        /// not in the save, and the historical replay gate then refused its re-spawn, so it was
        /// lost. Each such holder (<see cref="ClassifyKeptHolder"/> answers Materialize) leaves
        /// the keep set of <paramref name="scope"/>, so the OnLoad reset clears its spawn state,
        /// and it and its chain's historical segments are latched into replay scope after the
        /// load: the remaining ghost plays and the chain tip spawns at its end. The recordings of
        /// that later-flown history that hold no vessel (<see cref="ClassifyCompanion"/>) are
        /// latched too, so their remaining ghost and their flags come back. Mutates
        /// <paramref name="scope"/> (KeptHolderRecordingIds, KeptPids). No inventory (or one
        /// with no Parsek scenario) keeps the old behaviour and plans nothing.
        /// </summary>
        internal static RewindMaterializePlan ResolveRewindMaterializePlan(
            IReadOnlyList<Recording> recordings,
            double adjustedUT,
            RewindSpawnStripScope scope,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            Func<Recording, bool> isRecoveredByLedger,
            Func<Recording, bool> isTerminatedByLedger)
        {
            var plan = new RewindMaterializePlan();
            if (recordings == null || scope == null || inventory == null || !inventory.HasParsekScenario
                || double.IsNaN(adjustedUT) || double.IsInfinity(adjustedUT))
            {
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Info("Rewind",
                        "Rewind materialize plan: skipped (" +
                        (inventory == null ? "no rewind save inventory"
                            : !inventory.HasParsekScenario ? "rewind save has no Parsek scenario"
                            : "landing UT unknown") + "); kept history stays as the strip scoped it");
                return plan;
            }

            var keptHolders = new List<Recording>();
            var seen = new HashSet<Recording>();
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec != null && rec.SpawnedVesselPersistentId != 0 && seen.Add(rec)
                    && IsInSet(scope.KeptHolderRecordingIds, rec.RecordingId))
                    keptHolders.Add(rec);
            }

            for (int i = 0; i < keptHolders.Count; i++)
                DecideKeptHolder(keptHolders[i], recordings, adjustedUT, scope, inventory,
                    timelineInactiveIds, isRecoveredByLedger, isTerminatedByLedger, plan);

            RecomputeKeptPids(scope, keptHolders);

            seen.Clear();
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null || !seen.Add(rec) || plan.LatchRecordingIds.Contains(rec.RecordingId ?? ""))
                    continue;
                CompanionVerdict verdict = ClassifyCompanion(
                    rec, recordings, adjustedUT, inventory, timelineInactiveIds, out string reason);
                if (verdict == CompanionVerdict.NotCandidate)
                    continue;
                if (verdict == CompanionVerdict.SpawnRisk)
                    plan.CompanionsSpawnRisk++;
                else if (plan.LatchRecordingIds.Add(rec.RecordingId))
                    plan.CompanionsLatched++;
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Verbose("Rewind",
                        string.Format(CultureInfo.InvariantCulture,
                            "Rewind materialize: {0} '{1}' (id={2}) with the history the save lacks: {3}",
                            verdict == CompanionVerdict.Latch ? "replay" : "leave",
                            rec.VesselName ?? "<unnamed>", rec.RecordingId, reason ?? "?"));
            }

            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    string.Format(CultureInfo.InvariantCulture,
                        "Rewind materialize plan: adjustedUT={0} keptPresent={1} materializedHolders={2} " +
                        "chainMembersLatched={3} companionsLatched={4} companionsSpawnRisk={5} " +
                        "keptAbsentKnownToSave={6} keptAbsentExcluded={7} latchTotal={8} save=[{9}]",
                        adjustedUT.ToString("F1", CultureInfo.InvariantCulture),
                        plan.KeptPresent, plan.MaterializedHolderIds.Count, plan.ChainMembersLatched,
                        plan.CompanionsLatched, plan.CompanionsSpawnRisk, plan.KeptAbsentKnownToSave,
                        plan.KeptAbsentExcluded, plan.LatchRecordingIds.Count, inventory.Describe()));
            return plan;
        }

        private static void DecideKeptHolder(
            Recording holder,
            IReadOnlyList<Recording> recordings,
            double adjustedUT,
            RewindSpawnStripScope scope,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            Func<Recording, bool> isRecoveredByLedger,
            Func<Recording, bool> isTerminatedByLedger,
            RewindMaterializePlan plan)
        {
            KeptHolderVerdict verdict = ClassifyKeptHolder(
                holder, inventory, timelineInactiveIds, isRecoveredByLedger, isTerminatedByLedger);
            if (verdict == KeptHolderVerdict.Present)
            {
                plan.KeptPresent++;
                return;
            }
            if (verdict != KeptHolderVerdict.Materialize)
            {
                if (verdict == KeptHolderVerdict.KnownToSave)
                    plan.KeptAbsentKnownToSave++;
                else
                    plan.KeptAbsentExcluded++;
                if (!RecordingStore.SuppressLogging)
                    ParsekLog.Verbose("Rewind",
                        string.Format(CultureInfo.InvariantCulture,
                            "Rewind materialize: kept holder '{0}' (id={1}) pid={2} is not in the rewind save, " +
                            "not brought back: {3}",
                            holder.VesselName ?? "<unnamed>", holder.RecordingId ?? "<no-id>",
                            holder.SpawnedVesselPersistentId, verdict));
                return;
            }

            scope.KeptHolderRecordingIds.Remove(holder.RecordingId);
            plan.MaterializedHolderIds.Add(holder.RecordingId);
            plan.LatchRecordingIds.Add(holder.RecordingId);
            int chainLatched = LatchHistoricalChainMembers(
                holder, recordings, adjustedUT, timelineInactiveIds, plan.LatchRecordingIds);
            plan.ChainMembersLatched += chainLatched;
            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    string.Format(CultureInfo.InvariantCulture,
                        "Rewind materialize: bring back '{0}' (id={1}) pid={2} endUT={3} {4} landingUT={5} " +
                        "chainMembersLatched={6}: committed history the rewind save does not hold " +
                        "(flown after the save was written); spawn state resets and it replays to its end",
                        holder.VesselName ?? "<unnamed>", holder.RecordingId, holder.SpawnedVesselPersistentId,
                        holder.EndUT.ToString("F1", CultureInfo.InvariantCulture),
                        holder.EndUT > adjustedUT ? "under-way" : "ended",
                        adjustedUT.ToString("F1", CultureInfo.InvariantCulture), chainLatched));
        }

        /// <summary>
        /// Adds every historical primary segment of <paramref name="holder"/>'s chain (same chain
        /// and tree) to <paramref name="latchIds"/>, so the chain tip, which owns the end spawn,
        /// replays even when the spawn fields sit on an earlier segment. Returns how many it added.
        /// </summary>
        internal static int LatchHistoricalChainMembers(
            Recording holder,
            IReadOnlyList<Recording> recordings,
            double adjustedUT,
            ICollection<string> timelineInactiveIds,
            HashSet<string> latchIds)
        {
            if (holder == null || recordings == null || latchIds == null || string.IsNullOrEmpty(holder.ChainId))
                return 0;
            int added = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording other = recordings[i];
                if (other == null || ReferenceEquals(other, holder) || string.IsNullOrEmpty(other.RecordingId))
                    continue;
                if (!string.Equals(other.ChainId, holder.ChainId, StringComparison.Ordinal)
                    || !string.Equals(other.TreeId, holder.TreeId, StringComparison.Ordinal)
                    || other.ChainBranch != 0)
                    continue;
                if (IsInSet(timelineInactiveIds, other.RecordingId) || WillReplayAfterRewind(other, adjustedUT))
                    continue;
                if (latchIds.Add(other.RecordingId))
                    added++;
            }
            return added;
        }

        /// <summary>
        /// Drops from <see cref="RewindSpawnStripScope.KeptPids"/> the pid of each materialized
        /// holder that no holder still kept shares.
        /// </summary>
        private static void RecomputeKeptPids(RewindSpawnStripScope scope, List<Recording> keptHolders)
        {
            for (int i = 0; i < keptHolders.Count; i++)
            {
                Recording dropped = keptHolders[i];
                if (IsInSet(scope.KeptHolderRecordingIds, dropped.RecordingId))
                    continue;
                bool stillKept = false;
                for (int j = 0; j < keptHolders.Count && !stillKept; j++)
                    stillKept = keptHolders[j].SpawnedVesselPersistentId == dropped.SpawnedVesselPersistentId
                        && IsInSet(scope.KeptHolderRecordingIds, keptHolders[j].RecordingId);
                if (!stillKept)
                    scope.KeptPids.Remove(dropped.SpawnedVesselPersistentId);
            }
        }
    }
}
