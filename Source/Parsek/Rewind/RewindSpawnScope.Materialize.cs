using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class RewindSpawnScope
    {
        /// <summary>
        /// What a restored save holds (a plain rewind's launch save, or a rewind point's
        /// quicksave for Re-Fly start and Discard Re-fly), read before anything is stripped
        /// from it: its vessels by (persistentId, launch guid), the ids of the recordings its
        /// own Parsek scenario held, which are the recordings committed before the save was
        /// written in real time, and the chains those recordings belong to. A recording the
        /// save does not know was flown after the save was written, at a game time the player
        /// had gone back to, so the save holds none of its results.
        /// </summary>
        internal sealed class RewindSaveInventory
        {
            /// <summary>Every VESSEL of the save's FLIGHTSTATE: (persistentId, launch guid or null).</summary>
            internal readonly List<(uint pid, string guid)> Vessels = new List<(uint pid, string guid)>();

            /// <summary>
            /// The ships an earlier hold brings over this load although the save's world lacks them
            /// (<see cref="NoteHeldShips"/>).
            /// </summary>
            internal readonly List<(uint pid, string guid)> HeldShips = new List<(uint pid, string guid)>();

            /// <summary>The clock of the landing <see cref="HeldShips"/> was read for (NaN: none noted).</summary>
            internal double HeldShipsLandingUT = double.NaN;

            internal void NoteHeldShips(IEnumerable<(uint pid, string guid)> ships, double landingUT)
            {
                HeldShips.Clear();
                HeldShips.AddRange(ships);
                HeldShipsLandingUT = landingUT;
            }

            /// <summary>
            /// The root part's flightID of each vessel of a rewind save, by pid: what matches a dock
            /// recorded without its partner's launch id (<see cref="CollectWaitingShipClaims"/>). Empty
            /// for a rewind point's world, which nothing asks.
            /// </summary>
            internal readonly Dictionary<uint, uint> RootPartUids = new Dictionary<uint, uint>();

            /// <summary>The recording ids the save's Parsek scenario holds.</summary>
            internal readonly HashSet<string> KnownRecordingIds = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// The (tree, chain, vessel pid) keys of the save's chained recordings
            /// (<see cref="ChainKey"/>). A recording unknown to the save on one of these chains
            /// is a later cut of history the save already holds (an optimizer split re-ids its
            /// tail), not a flight the save never saw.
            /// </summary>
            internal readonly HashSet<string> KnownChainKeys = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// The spawn stamp each of the save's recordings carried when the save was written
            /// (its <c>spawnedPid</c>, nonzero only), with the recording's own vessel pid so an
            /// adoption-shaped stamp (spawned pid == vessel pid, craft-baked) can be told apart.
            /// Keyed by recording id. The stamp in memory can name a later spawn of the same
            /// recording than the one the save holds (a respawn after an earlier rewind or load),
            /// so the strip scope reads this one too (todo RESPAWN-DUP-SAVE-STAMP).
            /// </summary>
            internal readonly Dictionary<string, (uint spawnedPid, uint vesselPid)> SavedSpawnStamps =
                new Dictionary<string, (uint spawnedPid, uint vesselPid)>(StringComparer.Ordinal);

            /// <summary>
            /// The recordings that carried a terminal spawn supersede mark when the save was
            /// written: a mark of memory missing here is newer than the save's world (todo
            /// DOCK-MARK-SURVIVES-UNDONE-DOCK).
            /// </summary>
            internal readonly HashSet<string> SupersedeMarkedRecordingIds =
                new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// False when the save carries no Parsek scenario: what it knew cannot be told, so no
            /// recording is brought back on its account.
            /// </summary>
            internal bool HasParsekScenario;

            /// <summary>
            /// The save's own clock as written, before the lead-time wind-back: the moment its world
            /// stands at. NaN when unknown (a rewind point's world, whose landing is its own clock).
            /// </summary>
            internal double ClockUT = double.NaN;

            /// <summary>
            /// The ships the strip left in the save for the vessel hold (pid to launch guid,
            /// <see cref="RewindSpawnStripScope.WaitingShips"/>). The load removes any of them the
            /// hold did not take, so none is ever left live.
            /// </summary>
            internal readonly Dictionary<uint, string> LeftForHold = new Dictionary<uint, string>();

            /// <summary>Replaces <see cref="LeftForHold"/> with <paramref name="ships"/>.</summary>
            internal void NoteLeftForHold(IEnumerable<WaitingShip> ships)
            {
                LeftForHold.Clear();
                foreach (WaitingShip ship in ships)
                    LeftForHold[ship.Pid] = ship.LaunchGuid;
            }

            /// <summary>
            /// True when the save holds a vessel with <paramref name="pid"/>; gives its launch
            /// guid (null when unknown).
            /// </summary>
            internal bool TryGetVessel(uint pid, out string guid)
            {
                guid = null;
                if (pid == 0)
                    return false;
                for (int i = 0; i < Vessels.Count; i++)
                {
                    if (Vessels[i].pid != pid)
                        continue;
                    guid = Vessels[i].guid;
                    return true;
                }
                return false;
            }

            /// <summary>True when the save's Parsek scenario held <paramref name="recordingId"/>.</summary>
            internal bool KnowsRecording(string recordingId)
            {
                return !string.IsNullOrEmpty(recordingId) && KnownRecordingIds.Contains(recordingId);
            }

            /// <summary>True when the save held a recording of <paramref name="rec"/>'s chain (same tree, chain and vessel pid).</summary>
            internal bool KnowsChainOf(Recording rec)
            {
                if (rec == null)
                    return false;
                string key = ChainKey(rec.TreeId, rec.ChainId, rec.VesselPersistentId);
                return key != null && KnownChainKeys.Contains(key);
            }

            /// <summary>The chain key of a recording; null without a tree id or chain id.</summary>
            internal static string ChainKey(string treeId, string chainId, uint vesselPid)
            {
                if (string.IsNullOrEmpty(treeId) || string.IsNullOrEmpty(chainId))
                    return null;
                return treeId + "|" + chainId + "|" + vesselPid.ToString(CultureInfo.InvariantCulture);
            }

            /// <summary>
            /// The SCENARIO name of the Parsek scenario module. A literal, not a nameof, so this
            /// plain data type names no scenario type (it would join the architecture type knot).
            /// </summary>
            internal const string ParsekScenarioNodeName = "ParsekScenario";

            internal string Describe()
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "vessels={0} savedRecordings={1} parsekScenario={2} savedSpawnStamps={3}",
                    Vessels.Count, KnownRecordingIds.Count, HasParsekScenario, SavedSpawnStamps.Count);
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
                        if (!inventory.RootPartUids.ContainsKey(pid)
                            && VesselSnapshotOps.TryReadRootPartFlightId(vessels[i], out uint rootUid))
                            inventory.RootPartUids[pid] = rootUid;
                    }
                }

                ConfigNode[] scenarios = gameNode != null ? gameNode.GetNodes("SCENARIO") : new ConfigNode[0];
                for (int i = 0; i < scenarios.Length; i++)
                {
                    if (!string.Equals(scenarios[i].GetValue("name"), ParsekScenarioNodeName, StringComparison.Ordinal))
                        continue;
                    inventory.HasParsekScenario = true;
                    inventory.CollectRecordings(scenarios[i]);
                    break;
                }
                return inventory;
            }

            /// <summary>
            /// Builds the inventory of a rewind point's world: the recordings of the Parsek
            /// scenario node it loaded with (<paramref name="parsekScenarioNode"/>, the module's
            /// own data node; null means the save carried none) and the vessels of the loaded
            /// world (<paramref name="vessels"/>). Copies everything, so the node may change after.
            /// </summary>
            internal static RewindSaveInventory FromScenarioNode(
                ConfigNode parsekScenarioNode, IEnumerable<(uint pid, string guid)> vessels)
            {
                var inventory = new RewindSaveInventory();
                if (vessels != null)
                {
                    foreach (var v in vessels)
                        inventory.Vessels.Add((v.pid, VesselLaunchIdentity.NormalizeGuid(v.guid)));
                }
                if (parsekScenarioNode != null)
                {
                    inventory.HasParsekScenario = true;
                    inventory.CollectRecordings(parsekScenarioNode);
                }
                return inventory;
            }

            private void CollectRecordings(ConfigNode scenario)
            {
                ConfigNode[] trees = scenario.GetNodes("RECORDING_TREE");
                for (int t = 0; t < trees.Length; t++)
                    AddRecordings(trees[t].GetNodes("RECORDING"), trees[t].GetValue("id"));
                AddRecordings(scenario.GetNodes("RECORDING"), null);
            }

            private void AddRecordings(ConfigNode[] recordingNodes, string treeIdFallback)
            {
                for (int r = 0; r < recordingNodes.Length; r++)
                {
                    string id = recordingNodes[r].GetValue("recordingId");
                    if (!string.IsNullOrEmpty(id))
                    {
                        KnownRecordingIds.Add(id);
                        if (!string.IsNullOrEmpty(recordingNodes[r].GetValue("terminalSpawnSupersededBy")))
                            SupersedeMarkedRecordingIds.Add(id);
                    }
                    string treeId = recordingNodes[r].GetValue("treeId");
                    if (string.IsNullOrEmpty(treeId))
                        treeId = treeIdFallback;
                    uint pid;
                    if (!uint.TryParse(recordingNodes[r].GetValue("vesselPersistentId"), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out pid))
                        pid = 0;
                    string key = ChainKey(treeId, recordingNodes[r].GetValue("chainId"), pid);
                    if (key != null)
                        KnownChainKeys.Add(key);
                    uint spawnedPid;
                    if (!string.IsNullOrEmpty(id)
                        && uint.TryParse(recordingNodes[r].GetValue("spawnedPid"), NumberStyles.Integer,
                            CultureInfo.InvariantCulture, out spawnedPid)
                        && spawnedPid != 0)
                        SavedSpawnStamps[id] = (spawnedPid, pid);
                }
            }
        }

        /// <summary>
        /// True when a vessel of <paramref name="inventory"/> holds the recording's spawn stamp
        /// (<see cref="VesselLaunchIdentity.SpawnStampHeldBy"/>, the one spawn-stamp test, which
        /// follows the link rows so a resumed spawned vessel with a fresh guid still counts), or
        /// is the vessel the recording flew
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
                if (VesselLaunchIdentity.SpawnStampHeldBy(rec, pid, guid)
                    || VesselLaunchIdentity.LiveVesselIsRecordedLaunch(rec, pid, guid))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// True when an earlier hold brings the end vessel of <paramref name="rec"/> over this load
        /// (<see cref="RewindSaveInventory.HeldShips"/>):
        /// the landed world lacks it, but its end spawn must not bring it back as well. The hold keeps
        /// the ship until its later flight, or puts it back itself when no flight uses it any more. A
        /// recording still under way at the landing is not answered for: its ghost plays on.
        /// </summary>
        internal static bool HoldBringsVesselOf(RewindSaveInventory inventory, Recording rec)
        {
            if (inventory == null || rec == null || !(rec.EndUT <= inventory.HeldShipsLandingUT))
                return false;
            for (int i = 0; i < inventory.HeldShips.Count; i++)
                if (VesselLaunchIdentity.SpawnStampHeldBy(rec, inventory.HeldShips[i].pid, inventory.HeldShips[i].guid)
                    || VesselLaunchIdentity.LiveVesselIsRecordedLaunch(
                        rec, inventory.HeldShips[i].pid, inventory.HeldShips[i].guid))
                    return true;
            return false;
        }

        /// <summary>
        /// True when a vessel of <paramref name="inventory"/> is positively the vessel the
        /// recording flew: pid equal and both launch guids known and equal
        /// (<see cref="VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch"/>). A pid
        /// alone, or an unknown guid on either side, is never enough.
        /// </summary>
        internal static bool SaveHoldsPositivelyRecordedLaunchOf(RewindSaveInventory inventory, Recording rec)
        {
            if (inventory == null || rec == null)
                return false;
            for (int i = 0; i < inventory.Vessels.Count; i++)
                if (VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch(
                        rec, inventory.Vessels[i].pid, inventory.Vessels[i].guid))
                    return true;
            return false;
        }

        /// <summary>
        /// Pure: true when <paramref name="rec"/> is historical at the landing UT: its activation
        /// start lies behind <paramref name="landingUT"/> (outside the replay-scope tolerance),
        /// so the replay-scope gate refuses it unless something latches it. Reads no latch: the
        /// reconcile's answer comes from the save inventory and committed history alone, never
        /// from what this process session happened to see earlier. An unknown landing UT
        /// answers false.
        /// </summary>
        internal static bool IsHistoricalAtLanding(Recording rec, double landingUT)
        {
            if (rec == null || double.IsNaN(landingUT) || double.IsInfinity(landingUT))
                return false;
            double activationStartUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec);
            return landingUT > activationStartUT + PlaybackScopeTracker.ActivationToleranceSeconds;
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
            if (holder == null || inventory == null || SaveHoldsVesselOf(inventory, holder)
                || HoldBringsVesselOf(inventory, holder))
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

        /// <summary>
        /// What the restored-world reconcile does with a committed recording the restored save
        /// does not know (<see cref="ClassifyUnknownHistory"/>).
        /// </summary>
        internal enum UnknownHistoryVerdict
        {
            /// <summary>Known to the save, timeline-inactive, or it replays from its start anyway.</summary>
            NotCandidate,
            /// <summary>Ended before the landing UT in a vessel that spawns, with no spawn claim: latch it so its end vessel spawns.</summary>
            MaterializeOriginal,
            /// <summary>The same with a spawn claim (a Parsek-spawned vessel) the restored world lacks.</summary>
            MaterializeSpawnedHolder,
            /// <summary>Still under way at the landing UT: latch it so its ghost plays from there and its end spawn runs.</summary>
            LatchSpanning,
            /// <summary>Ended with no vessel to spawn, but holds flag plants or pick-ups: latch it for the flag catch-up.</summary>
            LatchFlags,
            /// <summary>The restored save holds a vessel of the same launch: nothing to bring back (never a duplicate).</summary>
            SkippedPresent,
            /// <summary>The save knew a recording of the same chain: a later cut of history the save already holds.</summary>
            SkippedKnownChain,
            /// <summary>The vessel was recovered, terminated or destroyed: nothing comes back.</summary>
            SkippedRecoveredOrTerminated,
            /// <summary>Ended with nothing left to show (no spawnable end, no flags).</summary>
            NothingToRestore,
        }

        /// <summary>Pure: the recording's terminal is one an end spawn turns into a vessel (an escape candidate included).</summary>
        internal static bool EndsInSpawnableVessel(Recording rec)
        {
            return rec != null
                && rec.TerminalStateValue.HasValue
                && (GhostPlaybackLogic.IsSpawnableTerminal(rec.TerminalStateValue.Value)
                    || Recording.IsEscapeTrajectoryTerminalCandidate(rec));
        }

        /// <summary>
        /// Pure: decides a committed recording against the restored world (owner rule: committed
        /// history must exist on the timeline). Only a recording the restored save does not know
        /// (it was flown after the save was written, at a game time before the landing), that is
        /// timeline-active and historical at <paramref name="landingUT"/>
        /// (<see cref="IsHistoricalAtLanding"/>) is a candidate. Then, in order: a vessel of the
        /// same launch in the save means nothing comes back (no duplicate), except a recording
        /// still under way at the landing whose save copy is positively its launch
        /// (<see cref="SaveHoldsPositivelyRecordedLaunchOf"/>): it replays from the landing point
        /// and the vessel holds take the stale copy; a chain the save
        /// knew means a later cut of held history; a recording still under way replays from the
        /// landing point; an ended one whose end spawn would run and that no recovery,
        /// termination or destruction ended spawns its end vessel; anything else comes back
        /// only for its flags. A spawn claim (Parsek-spawned vessel) or none (the original
        /// craft) is decided alike; the claim only names the outcome. The end spawn itself
        /// still runs through every ordinary gate.
        /// </summary>
        internal static UnknownHistoryVerdict ClassifyUnknownHistory(
            Recording rec,
            IReadOnlyList<Recording> recordings,
            double landingUT,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            Func<Recording, bool> isRecoveredByLedger,
            Func<Recording, bool> isTerminatedByLedger,
            out string reason)
        {
            reason = null;
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return UnknownHistoryVerdict.NotCandidate;
            if (inventory == null || !inventory.HasParsekScenario || inventory.KnowsRecording(rec.RecordingId))
                return UnknownHistoryVerdict.NotCandidate;
            if (IsInSet(timelineInactiveIds, rec.RecordingId))
                return UnknownHistoryVerdict.NotCandidate;
            if (!IsHistoricalAtLanding(rec, landingUT))
                return UnknownHistoryVerdict.NotCandidate;

            bool flags = ReplayedFlagCatchUp.HasFlagHistory(rec);
            if (SaveHoldsVesselOf(inventory, rec))
            {
                // Still flying at the landing UT and the save's copy is positively this launch
                // (pid and a known equal guid): the copy is a stale state of a vessel committed
                // history has under way, so the recording replays from the landing point (its
                // ghost, then its end spawn) and the vessel holds take the stale copy out of the
                // world. Left as present, the hold of a Re-Fly start removed the copy while
                // nothing replayed the flight, and the vessel was lost (gap b).
                if (rec.EndUT > landingUT && !inventory.KnowsChainOf(rec)
                    && SaveHoldsPositivelyRecordedLaunchOf(inventory, rec))
                {
                    reason = "under-way" + (flags ? "+flags" : "") +
                        "; the restored save's copy of its vessel is stale (the vessel holds take it)";
                    return UnknownHistoryVerdict.LatchSpanning;
                }
                reason = "the restored save holds a vessel of the same launch";
                return UnknownHistoryVerdict.SkippedPresent;
            }
            if (HoldBringsVesselOf(inventory, rec))
            {
                reason = "a hold from before this load brings its vessel over";
                return UnknownHistoryVerdict.SkippedPresent;
            }
            if (inventory.KnowsChainOf(rec))
            {
                reason = "the restored save knew a recording of its chain (a later cut of history it holds)";
                return UnknownHistoryVerdict.SkippedKnownChain;
            }
            if (rec.EndUT > landingUT)
            {
                reason = "under-way" + (flags ? "+flags" : "");
                return UnknownHistoryVerdict.LatchSpanning;
            }

            string ended = DescribeEnding(rec, isRecoveredByLedger, isTerminatedByLedger);
            bool refused = IsEndSpawnRefusedRegardless(rec, recordings, out string refusal);
            if (!refused && EndsInSpawnableVessel(rec))
            {
                if (ended != null)
                {
                    reason = (flags ? "ended+flags (" : "ended (") + ended + ")";
                    return flags ? UnknownHistoryVerdict.LatchFlags : UnknownHistoryVerdict.SkippedRecoveredOrTerminated;
                }
                reason = "ended " + rec.TerminalStateValue.Value.ToString();
                return rec.SpawnedVesselPersistentId != 0
                    ? UnknownHistoryVerdict.MaterializeSpawnedHolder
                    : UnknownHistoryVerdict.MaterializeOriginal;
            }
            if (!refused)
            {
                // No recorded ending (an un-finalized recording): its end spawn would decide from
                // the snapshot alone, so it is not latched, flags or not.
                reason = "no recorded ending; its end spawn is left alone";
                return UnknownHistoryVerdict.NothingToRestore;
            }
            if (flags)
            {
                reason = "ended+flags (" + refusal + ")";
                return UnknownHistoryVerdict.LatchFlags;
            }
            if (ended != null)
            {
                reason = "ended (" + ended + ")";
                return UnknownHistoryVerdict.SkippedRecoveredOrTerminated;
            }
            reason = "ended (" + refusal + "), nothing left to show";
            return UnknownHistoryVerdict.NothingToRestore;
        }

        /// <summary>
        /// Pure: how the recording's vessel left the world, when it did: recovered (terminal or
        /// ledger row), terminated by the player (ledger row) or destroyed. Null when nothing
        /// says it left.
        /// </summary>
        internal static string DescribeEnding(
            Recording rec, Func<Recording, bool> isRecoveredByLedger, Func<Recording, bool> isTerminatedByLedger)
        {
            if (rec == null)
                return null;
            if (rec.TerminalStateValue == TerminalState.Recovered)
                return "recovered";
            if (isRecoveredByLedger != null && isRecoveredByLedger(rec))
                return "recovered (ledger row)";
            if (isTerminatedByLedger != null && isTerminatedByLedger(rec))
                return "terminated (ledger row)";
            if (rec.TerminalStateValue == TerminalState.Destroyed || rec.VesselDestroyed)
                return "destroyed";
            return null;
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

        /// <summary>Pure: a child of the recording's branch point flies the same vessel on.</summary>
        internal static bool HasSamePidContinuationIn(Recording rec, IReadOnlyList<Recording> recordings)
        {
            if (rec == null || recordings == null || string.IsNullOrEmpty(rec.ChildBranchPointId)
                || rec.VesselPersistentId == 0)
                return false;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording other = recordings[i];
                if (!ReferenceEquals(other, rec) && RecordingTree.ChildFliesVesselOn(rec, other))
                    return true;
            }
            return false;
        }

        private static bool IsInSet(ICollection<string> ids, string id)
        {
            return ids != null && !string.IsNullOrEmpty(id) && ids.Contains(id);
        }

        /// <summary>
        /// The recordings a restore brings back although they are historical, the kept holders
        /// a plain rewind stops keeping, and the counts of every outcome
        /// (<see cref="ResolveRewindMaterializePlan"/>, <see cref="ResolveRestoredWorldPlan"/>).
        /// </summary>
        internal sealed class RewindMaterializePlan
        {
            /// <summary>Ids to latch into replay scope after the load.</summary>
            internal readonly HashSet<string> LatchRecordingIds = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>Recordings with a spawn claim whose vessel the restored world lacks: their spawn state resets and they spawn again.</summary>
            internal readonly HashSet<string> MaterializedHolderIds = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>Recordings with no spawn claim (the original craft) whose end vessel the restored world lacks.</summary>
            internal readonly HashSet<string> MaterializedOriginalIds = new HashSet<string>(StringComparer.Ordinal);

            internal int KeptPresent;
            internal int KeptAbsentKnownToSave;
            internal int KeptAbsentExcluded;
            internal int ChainMembersLatched;
            /// <summary>Recordings still under way at the landing UT, latched to replay from there.</summary>
            internal readonly HashSet<string> SpanningIds = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>
            /// Recordings whose flags alone are planted again: the restored save lacks them, but the
            /// ship stands there already, a hold brings it over, or it left the world since. Never
            /// latched into replay scope, which would also run their end spawn.
            /// </summary>
            internal readonly HashSet<string> FlagsOwedIds = new HashSet<string>(StringComparer.Ordinal);

            internal int LatchFlags;
            internal int WithFlags;
            internal int SkippedPresent;
            internal int SkippedKnownChain;
            internal int SkippedRecoveredOrTerminated;
            internal int NothingToRestore;

            /// <summary>The inventory the reconcile read (null when it skipped), for the stale-world pass after the holds.</summary>
            internal RewindSaveInventory Inventory;

            /// <summary>The Re-Fly session's tree the reconcile left alone (null when none).</summary>
            internal string ExemptTreeId;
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
        /// load: the remaining ghost plays and the chain tip spawns at its end. Every other
        /// committed recording with no spawn claim is decided by <see cref="ClassifyUnknownHistory"/>
        /// (the original craft that never was a Parsek spawn, recordings still under way at the
        /// landing UT, flag planters). A vessel of the save that committed history says left
        /// before the landing is decided after the load, by the stale-world pass
        /// (<see cref="ResolveStaleWorldPlan"/>), once the vessel holds have run. Mutates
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
            const string context = RestoredWorldContextPlainRewind;
            var plan = new RewindMaterializePlan();
            if (recordings == null || scope == null
                || !CanReconcile(inventory, adjustedUT, context))
                return plan;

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

            // A recording with a spawn claim is the strip scope's: stripped (its replay
            // re-produces the vessel), kept (decided above) or a foreign adoption.
            seen.Clear();
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null || rec.SpawnedVesselPersistentId != 0 || !seen.Add(rec))
                    continue;
                DecideUnknownHistory(rec, recordings, adjustedUT, inventory, timelineInactiveIds,
                    isRecoveredByLedger, isTerminatedByLedger, plan);
            }
            OweFlagsOfUnseenFlights(recordings, adjustedUT, inventory, timelineInactiveIds, plan);

            LogRestoredWorldSummary(context, adjustedUT, inventory, plan);
            return plan;
        }

        /// <summary>The context name of the plain rewind's reconcile in its log lines.</summary>
        internal const string RestoredWorldContextPlainRewind = "plain-rewind";

        /// <summary>The context name of the Re-Fly start's reconcile in its log lines.</summary>
        internal const string RestoredWorldContextReFlyStart = "refly-start";

        /// <summary>The context name of the Discard Re-fly load's reconcile in its log lines.</summary>
        internal const string RestoredWorldContextDiscardReFly = "discard-refly";

        /// <summary>
        /// The rewind-point flavour of the reconcile (Re-Fly start, Discard Re-fly): the rewind
        /// point's quicksave is the restored world, and it was written once, when the split
        /// happened, so anything committed later in real time at an earlier game time is absent
        /// from it, exactly as after a plain rewind. There is no strip scope here: every
        /// committed recording (with or without a spawn claim) is decided by
        /// <see cref="ClassifyUnknownHistory"/>, except the Re-Fly session's own tree
        /// (<paramref name="exemptTreeId"/>), which the replay gate exempts anyway. Pure over its
        /// arguments; the caller resets the spawn state of the brought back holders and latches
        /// the plan, and decides the world's stale vessels after the holds
        /// (<see cref="ResolveStaleWorldPlan"/>).
        /// </summary>
        internal static RewindMaterializePlan ResolveRestoredWorldPlan(
            IReadOnlyList<Recording> recordings,
            double landingUT,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            Func<Recording, bool> isRecoveredByLedger,
            Func<Recording, bool> isTerminatedByLedger,
            string exemptTreeId,
            string context)
        {
            var plan = new RewindMaterializePlan { Inventory = inventory, ExemptTreeId = exemptTreeId };
            if (recordings == null || !CanReconcile(inventory, landingUT, context))
                return plan;

            var seen = new HashSet<Recording>();
            int exempt = 0;
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null || !seen.Add(rec))
                    continue;
                if (!string.IsNullOrEmpty(exemptTreeId)
                    && string.Equals(rec.TreeId, exemptTreeId, StringComparison.Ordinal))
                {
                    exempt++;
                    continue;
                }
                DecideUnknownHistory(rec, recordings, landingUT, inventory, timelineInactiveIds,
                    isRecoveredByLedger, isTerminatedByLedger, plan);
            }

            if (exempt > 0 && !RecordingStore.SuppressLogging)
                ParsekLog.Verbose("Rewind",
                    string.Format(CultureInfo.InvariantCulture,
                        "Restored-world reconcile ({0}): {1} recording(s) of the Re-Fly session's tree {2} left to the session",
                        context, exempt, exemptTreeId));
            OweFlagsOfUnseenFlights(recordings, landingUT, inventory, timelineInactiveIds, plan);
            LogRestoredWorldSummary(context, landingUT, inventory, plan);
            return plan;
        }

        /// <summary>
        /// True when the reconcile can run: a usable landing UT and an inventory whose save
        /// carried a Parsek scenario. Logs the skip otherwise.
        /// </summary>
        private static bool CanReconcile(RewindSaveInventory inventory, double landingUT, string context)
        {
            if (inventory != null && inventory.HasParsekScenario
                && !double.IsNaN(landingUT) && !double.IsInfinity(landingUT))
                return true;
            if (!RecordingStore.SuppressLogging)
                ParsekLog.Info("Rewind",
                    "Restored-world reconcile (" + context + "): skipped (" +
                    (inventory == null ? "no restored save inventory"
                        : !inventory.HasParsekScenario ? "restored save has no Parsek scenario"
                        : "landing UT unknown") + "); committed history stays as the load left it");
            return false;
        }

        private static void LogRestoredWorldSummary(
            string context, double landingUT, RewindSaveInventory inventory, RewindMaterializePlan plan)
        {
            if (RecordingStore.SuppressLogging)
                return;
            ParsekLog.Info("Rewind",
                string.Format(CultureInfo.InvariantCulture,
                    "Restored-world reconcile ({0}): landingUT={1} materializeOriginal={2} " +
                    "materializeSpawnedHolder={3} latchSpanning={4} latchFlags={5} withFlags={6} " +
                    "chainMembersLatched={7} skippedPresent={8} skippedKnownChain={9} " +
                    "skippedRecoveredOrTerminated={10} keptPresent={11} keptAbsentKnownToSave={12} " +
                    "keptAbsentExcluded={13} nothingToRestore={14} latchTotal={15} flagsOwed={16} save=[{17}]",
                    context, landingUT.ToString("F1", CultureInfo.InvariantCulture),
                    plan.MaterializedOriginalIds.Count, plan.MaterializedHolderIds.Count,
                    plan.SpanningIds.Count, plan.LatchFlags, plan.WithFlags, plan.ChainMembersLatched,
                    plan.SkippedPresent, plan.SkippedKnownChain, plan.SkippedRecoveredOrTerminated,
                    plan.KeptPresent, plan.KeptAbsentKnownToSave, plan.KeptAbsentExcluded,
                    plan.NothingToRestore, plan.LatchRecordingIds.Count, plan.FlagsOwedIds.Count,
                    inventory.Describe()));
        }

        /// <summary>
        /// Applies <see cref="ClassifyUnknownHistory"/>'s verdict for <paramref name="rec"/> to
        /// <paramref name="plan"/>, with one log line (Info for what comes back, Verbose for a
        /// skip). A recording already latched (a materialized holder's chain member) is not
        /// decided twice.
        /// </summary>
        private static void DecideUnknownHistory(
            Recording rec,
            IReadOnlyList<Recording> recordings,
            double landingUT,
            RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds,
            Func<Recording, bool> isRecoveredByLedger,
            Func<Recording, bool> isTerminatedByLedger,
            RewindMaterializePlan plan)
        {
            if (string.IsNullOrEmpty(rec.RecordingId) || plan.LatchRecordingIds.Contains(rec.RecordingId))
                return;
            UnknownHistoryVerdict verdict = ClassifyUnknownHistory(
                rec, recordings, landingUT, inventory, timelineInactiveIds,
                isRecoveredByLedger, isTerminatedByLedger, out string reason);
            if (verdict == UnknownHistoryVerdict.NotCandidate)
                return;

            var ic = CultureInfo.InvariantCulture;
            string name = rec.VesselName ?? "<unnamed>";
            bool log = !RecordingStore.SuppressLogging;
            bool flags = ReplayedFlagCatchUp.HasFlagHistory(rec);
            switch (verdict)
            {
                case UnknownHistoryVerdict.MaterializeOriginal:
                case UnknownHistoryVerdict.MaterializeSpawnedHolder:
                {
                    bool holder = verdict == UnknownHistoryVerdict.MaterializeSpawnedHolder;
                    (holder ? plan.MaterializedHolderIds : plan.MaterializedOriginalIds).Add(rec.RecordingId);
                    plan.LatchRecordingIds.Add(rec.RecordingId);
                    if (flags) plan.WithFlags++;
                    int chainLatched = LatchHistoricalChainMembers(
                        rec, recordings, landingUT, timelineInactiveIds, plan.LatchRecordingIds);
                    plan.ChainMembersLatched += chainLatched;
                    if (log && holder)
                        LogBringBackHolder(rec, landingUT, chainLatched);
                    else if (log)
                        ParsekLog.Info("Rewind",
                            string.Format(ic,
                                "Rewind materialize: bring back original '{0}' (id={1}) vesselPid={2} {3} endUT={4} " +
                                "landingUT={5} flags={6} chainMembersLatched={7}: committed history the restored save " +
                                "does not hold (no spawn claim; flown after the save was written); it replays to its end " +
                                "and its end vessel spawns there",
                                name, rec.RecordingId, rec.VesselPersistentId, reason,
                                rec.EndUT.ToString("F1", ic), landingUT.ToString("F1", ic),
                                flags ? "yes" : "no", chainLatched));
                    return;
                }
                case UnknownHistoryVerdict.LatchSpanning:
                    plan.LatchRecordingIds.Add(rec.RecordingId);
                    plan.SpanningIds.Add(rec.RecordingId);
                    if (flags) plan.WithFlags++;
                    if (log)
                        ParsekLog.Info("Rewind",
                            string.Format(ic,
                                "Rewind materialize: replay under-way '{0}' (id={1}) startUT={2} endUT={3} " +
                                "landingUT={4} flags={5}: committed history the restored save does not hold; its " +
                                "ghost plays from the landing point and its end runs as recorded",
                                name, rec.RecordingId, rec.StartUT.ToString("F1", ic), rec.EndUT.ToString("F1", ic),
                                landingUT.ToString("F1", ic), flags ? "yes" : "no"));
                    return;
                case UnknownHistoryVerdict.LatchFlags:
                    plan.LatchRecordingIds.Add(rec.RecordingId);
                    plan.LatchFlags++;
                    plan.WithFlags++;
                    if (log)
                        ParsekLog.Info("Rewind",
                            string.Format(ic,
                                "Rewind materialize: re-plant flags of '{0}' (id={1}) flagEvents={2} landingUT={3}: {4}; " +
                                "its flags come back through the flag catch-up, no vessel spawns",
                                name, rec.RecordingId, rec.FlagEvents != null ? rec.FlagEvents.Count : 0,
                                landingUT.ToString("F1", ic), reason));
                    return;
                case UnknownHistoryVerdict.SkippedPresent:
                    plan.SkippedPresent++;
                    break;
                case UnknownHistoryVerdict.SkippedKnownChain:
                    plan.SkippedKnownChain++;
                    break;
                case UnknownHistoryVerdict.SkippedRecoveredOrTerminated:
                    plan.SkippedRecoveredOrTerminated++;
                    break;
                default:
                    plan.NothingToRestore++;
                    break;
            }
            if (log)
                ParsekLog.Verbose("Rewind",
                    string.Format(ic,
                        "Rewind materialize: leave '{0}' (id={1}) {2}: {3}",
                        name, rec.RecordingId, verdict, reason ?? "?"));
        }

        /// <summary>
        /// The flags of every recording the restored save was written before, that is over at the
        /// landing and that the plan does not bring back itself: a hold brings its ship over, the save
        /// has the ship as it was before that flight, or the ship left the world since. Planting is left
        /// to the flag catch-up, which leaves a standing flag and one the player removed alone. A later
        /// cut of a flight the save knew has its flags there already.
        /// </summary>
        private static void OweFlagsOfUnseenFlights(
            IReadOnlyList<Recording> recordings, double landingUT, RewindSaveInventory inventory,
            ICollection<string> timelineInactiveIds, RewindMaterializePlan plan)
        {
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (!ReplayedFlagCatchUp.HasFlagHistory(rec) || string.IsNullOrEmpty(rec.RecordingId)
                    || plan.LatchRecordingIds.Contains(rec.RecordingId)
                    || (!string.IsNullOrEmpty(plan.ExemptTreeId)
                        && string.Equals(rec.TreeId, plan.ExemptTreeId, StringComparison.Ordinal))
                    || inventory.KnowsRecording(rec.RecordingId) || inventory.KnowsChainOf(rec)
                    || IsInSet(timelineInactiveIds, rec.RecordingId)
                    || !IsHistoricalAtLanding(rec, landingUT) || rec.EndUT > landingUT
                    || !plan.FlagsOwedIds.Add(rec.RecordingId) || RecordingStore.SuppressLogging)
                    continue;
                ParsekLog.Info("Rewind", string.Format(CultureInfo.InvariantCulture,
                    "Rewind materialize: re-plant only the flags of '{0}' (id={1}) flagEvents={2} landingUT={3:F1}: " +
                    "flown after the restored save was written, and its own replay does not bring its ship back",
                    rec.VesselName ?? "<unnamed>", rec.RecordingId, rec.FlagEvents?.Count ?? 0, landingUT));
            }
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
                if (inventory != null && !inventory.KnowsRecording(holder.RecordingId))
                    plan.SkippedPresent++;
                return;
            }
            if (verdict != KeptHolderVerdict.Materialize)
            {
                if (verdict == KeptHolderVerdict.KnownToSave)
                    plan.KeptAbsentKnownToSave++;
                else
                    plan.KeptAbsentExcluded++;
                if (verdict == KeptHolderVerdict.Recovered || verdict == KeptHolderVerdict.Terminated)
                    plan.SkippedRecoveredOrTerminated++;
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
            if (ReplayedFlagCatchUp.HasFlagHistory(holder))
                plan.WithFlags++;
            int chainLatched = LatchHistoricalChainMembers(
                holder, recordings, adjustedUT, timelineInactiveIds, plan.LatchRecordingIds);
            plan.ChainMembersLatched += chainLatched;
            if (!RecordingStore.SuppressLogging)
                LogBringBackHolder(holder, adjustedUT, chainLatched);
        }

        private static void LogBringBackHolder(Recording holder, double landingUT, int chainLatched)
        {
            ParsekLog.Info("Rewind",
                string.Format(CultureInfo.InvariantCulture,
                    "Rewind materialize: bring back '{0}' (id={1}) pid={2} endUT={3} {4} landingUT={5} " +
                    "chainMembersLatched={6}: committed history the rewind save does not hold " +
                    "(flown after the save was written); spawn state resets and it replays to its end",
                    holder.VesselName ?? "<unnamed>", holder.RecordingId, holder.SpawnedVesselPersistentId,
                    holder.EndUT.ToString("F1", CultureInfo.InvariantCulture),
                    holder.EndUT > landingUT ? "under-way" : "ended",
                    landingUT.ToString("F1", CultureInfo.InvariantCulture), chainLatched));
        }

        /// <summary>
        /// Adds every historical primary segment of <paramref name="holder"/>'s chain (same chain
        /// and tree) to <paramref name="latchIds"/>, so the chain tip, which owns the end spawn,
        /// replays even when the spawn fields sit on an earlier segment. A segment that starts
        /// after the landing replays anyway and is skipped. Returns how many it added.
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
                if (IsInSet(timelineInactiveIds, other.RecordingId) || !IsHistoricalAtLanding(other, adjustedUT))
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
