using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Load-time repair of saves a build before todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9 left
    // behind. An optimizer split moved the end snapshot to the chain's second half in memory,
    // but the head kept its _vessel.craft; a later load handed it back, and a completion
    // that first fired past the chain end spawned a second copy of the vessel from the head.
    // Two passes over the committed recordings, run in the shared OnLoad tail:
    // 1. Stale head snapshot: a non-tip chain segment whose vessel snapshot is the
    // same node as a later segment's of its chain gave it away; memory drops it and the next
    // sidecar write deletes the file (Recording.VesselSnapshotGivenAway).
    // 2. Duplicate head vessel: a non-tip chain segment that records a spawned
    // vessel; that vessel is the duplicate. It is removed from the loaded world (crew set
    // Available, never killed, through ClaimedVesselRemoval) and the head's spawn
    // bookkeeping is cleared. Every guard that fails keeps the vessel and logs why.
    // The world is edited only when the load does not land in FLIGHT: stock focuses the
    // flight's vessel by its index in the list after OnLoad, so a removal there could move
    // the focus (the same rule as StockRevertStripsWorld); a flight load
    // leaves the duplicate for the next Space Center or Tracking Station load.
    public partial class ParsekScenario
    {
        internal const string ChainHeadRepairTag = "ChainHeadRepair";

        /// <summary>
        /// Runs <see cref="RunChainHeadDuplicateRepair"/> over the loaded world. The world is
        /// edited only when the load does not land in FLIGHT (stock focuses the flight's vessel
        /// by its index in the list, <see cref="StockRevertStripsWorld"/>).
        /// </summary>
        private static void RunChainHeadDuplicateRepairOnLoad(IReadOnlyList<Recording> recordings)
        {
            var flightState = HighLogic.CurrentGame?.flightState;
            GameScenes scene = HighLogic.LoadedScene;
            RunChainHeadDuplicateRepair(
                recordings,
                flightState?.protoVessels,
                flightState != null ? flightState.activeVesselIdx : -1,
                worldEditAllowed: StockRevertStripsWorld(scene),
                scene: scene.ToString());
        }

        /// <summary>What the duplicate pass does with one head that records a spawned vessel.</summary>
        internal enum ChainHeadDuplicateDecision
        {
            /// <summary>Remove the vessel and clear the head's spawn bookkeeping.</summary>
            Remove,
            /// <summary>No vessel with the pid is in the world: clear the bookkeeping only.</summary>
            ClearBookkeepingOnly,
            /// <summary>The load lands in FLIGHT: leave everything for a later load.</summary>
            SkipFlightScene,
            /// <summary>The pid is the head's own recorded vessel: an adoption, not a spawn.</summary>
            SkipAdoptedSource,
            /// <summary>Another committed recording claims the pid (a chain tip's spawn, a source).</summary>
            SkipClaimedElsewhere,
            /// <summary>The vessel is the save's active vessel.</summary>
            SkipActiveVessel,
            /// <summary>The vessel is a ghost map ProtoVessel.</summary>
            SkipGhostMap,
            /// <summary>The vessel's name is not the head's: it is not what the head spawned.</summary>
            SkipNameMismatch,
            /// <summary>A kerbal aboard is also aboard another vessel of the world.</summary>
            SkipCrewAboardElsewhere,
            /// <summary>
            /// No later segment of the chain holds its own spawned vessel in the world, so the
            /// head's vessel may be the flight's only real copy (a save the older head-stamp bug
            /// left with the tip marked spawned at pid 0): never a proven duplicate.
            /// </summary>
            SkipNoLaterSegmentVessel,
        }

        /// <summary>The facts about the world vessel that carries the head's spawned pid.</summary>
        internal struct ChainHeadWorldVesselFacts
        {
            internal bool Present;
            internal string Name;
            internal bool IsActiveVessel;
            internal bool IsGhostMap;
            internal bool CrewAboardElsewhere;
        }

        internal struct ChainHeadRepairSummary
        {
            internal int StaleSnapshotsDropped;
            internal int StaleSnapshotsKept;
            internal int DuplicatesRemoved;
            internal int BookkeepingCleared;
            internal int DuplicatesKept;
            internal int CrewReleased;
        }

        /// <summary>
        /// True when <paramref name="rec"/> is a branch-0 chain segment with a later branch-0
        /// segment of its chain in <paramref name="committed"/>. Pure.
        /// </summary>
        internal static bool IsNonTipChainHeadSegment(Recording rec, IReadOnlyList<Recording> committed)
        {
            return GhostMapPresence.IsChainMidSegmentIn(rec, committed);
        }

        /// <summary>
        /// The later branch-0 segment of <paramref name="head"/>'s chain whose vessel snapshot is
        /// the same node as the head's, or null. Such a head gave its snapshot away (an optimizer
        /// split moves it to the second half). Pure.
        /// </summary>
        internal static Recording FindSegmentHoldingSameSnapshot(Recording head, IReadOnlyList<Recording> committed)
        {
            if (head == null || head.VesselSnapshot == null || committed == null
                || !IsNonTipChainHeadSegment(head, committed))
                return null;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording other = committed[i];
                if (other == null || ReferenceEquals(other, head) || other.VesselSnapshot == null
                    || other.ChainBranch != 0 || other.ChainIndex <= head.ChainIndex
                    || !string.Equals(other.ChainId, head.ChainId, StringComparison.Ordinal))
                    continue;
                if (RecordingSidecarStore.ConfigNodesEquivalent(head.VesselSnapshot, other.VesselSnapshot))
                    return other;
            }
            return null;
        }

        /// <summary>
        /// The duplicate decision for a non-tip chain segment <paramref name="head"/> that records
        /// spawned pid <paramref name="pid"/>, in guard order. Pure.
        /// </summary>
        internal static ChainHeadDuplicateDecision DecideChainHeadDuplicate(
            Recording head, uint pid, IReadOnlyList<Recording> committed,
            ChainHeadWorldVesselFacts world, bool worldEditAllowed, bool laterSegmentVesselPresent)
        {
            if (head != null && pid == head.VesselPersistentId)
                return ChainHeadDuplicateDecision.SkipAdoptedSource;
            if (committed != null)
            {
                for (int i = 0; i < committed.Count; i++)
                {
                    Recording other = committed[i];
                    if (other == null || ReferenceEquals(other, head))
                        continue;
                    if (other.VesselPersistentId == pid)
                        return ChainHeadDuplicateDecision.SkipClaimedElsewhere;
                    if (other.SpawnedVesselPersistentId == pid && !IsNonTipChainHeadSegment(other, committed))
                        return ChainHeadDuplicateDecision.SkipClaimedElsewhere;
                }
            }
            if (!worldEditAllowed)
                return ChainHeadDuplicateDecision.SkipFlightScene;
            if (!world.Present)
                return ChainHeadDuplicateDecision.ClearBookkeepingOnly;
            if (world.IsGhostMap)
                return ChainHeadDuplicateDecision.SkipGhostMap;
            if (world.IsActiveVessel)
                return ChainHeadDuplicateDecision.SkipActiveVessel;
            if (!string.Equals(world.Name ?? "", head?.VesselName ?? "", StringComparison.Ordinal))
                return ChainHeadDuplicateDecision.SkipNameMismatch;
            if (world.CrewAboardElsewhere)
                return ChainHeadDuplicateDecision.SkipCrewAboardElsewhere;
            if (!laterSegmentVesselPresent)
                return ChainHeadDuplicateDecision.SkipNoLaterSegmentVessel;
            return ChainHeadDuplicateDecision.Remove;
        }

        /// <summary>
        /// The spawned pid of a later branch-0 segment of <paramref name="head"/>'s chain that is
        /// neither 0 nor <paramref name="headPid"/>, or 0 when no later segment spawned its own
        /// vessel. Pure.
        /// </summary>
        internal static uint FindLaterSegmentSpawnedPid(Recording head, uint headPid, IReadOnlyList<Recording> committed)
        {
            if (head == null || committed == null || string.IsNullOrEmpty(head.ChainId))
                return 0;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording other = committed[i];
                if (other == null || ReferenceEquals(other, head) || other.ChainBranch != 0
                    || other.ChainIndex <= head.ChainIndex
                    || !string.Equals(other.ChainId, head.ChainId, StringComparison.Ordinal))
                    continue;
                uint p = other.SpawnedVesselPersistentId;
                if (p != 0 && p != headPid)
                    return p;
            }
            return 0;
        }

        /// <summary>
        /// Both passes over <paramref name="committed"/> against the loaded world
        /// <paramref name="protoVessels"/> (null: no world, only the snapshot pass runs).
        /// <paramref name="activeVesselIdx"/> is the flight state's active vessel index.
        /// </summary>
        internal static ChainHeadRepairSummary RunChainHeadDuplicateRepair(
            IReadOnlyList<Recording> committed,
            List<ProtoVessel> protoVessels,
            int activeVesselIdx,
            bool worldEditAllowed,
            string scene)
        {
            var summary = new ChainHeadRepairSummary();
            if (committed == null || committed.Count == 0)
                return summary;

            for (int i = 0; i < committed.Count; i++)
            {
                Recording head = committed[i];
                if (head == null || !IsNonTipChainHeadSegment(head, committed))
                    continue;

                if (head.VesselSnapshot != null)
                    DropStaleChainHeadSnapshot(head, i, committed, ref summary);

                if (head.SpawnedVesselPersistentId != 0)
                    RepairChainHeadDuplicate(head, i, committed, protoVessels, activeVesselIdx,
                        worldEditAllowed, ref summary);
            }

            string line = string.Format(CultureInfo.InvariantCulture,
                "Chain head repair: scene={0} worldEdit={1} staleSnapshotsDropped={2} staleSnapshotsKept={3} " +
                "duplicatesRemoved={4} bookkeepingCleared={5} duplicatesKept={6} crewReleased={7}",
                scene ?? "(none)", worldEditAllowed, summary.StaleSnapshotsDropped, summary.StaleSnapshotsKept,
                summary.DuplicatesRemoved, summary.BookkeepingCleared, summary.DuplicatesKept,
                summary.CrewReleased);
            // A kept snapshot is a head's own end, the common case: Info only when the pass
            // changed something or left a duplicate standing.
            if (summary.StaleSnapshotsDropped > 0 || summary.DuplicatesRemoved > 0
                || summary.BookkeepingCleared > 0 || summary.DuplicatesKept > 0)
                ParsekLog.Info(ChainHeadRepairTag, line);
            else
                ParsekLog.Verbose(ChainHeadRepairTag, line);
            return summary;
        }

        private static void DropStaleChainHeadSnapshot(
            Recording head, int index, IReadOnlyList<Recording> committed, ref ChainHeadRepairSummary summary)
        {
            Recording holder = FindSegmentHoldingSameSnapshot(head, committed);
            if (holder == null)
            {
                // Not proven given away: an older chain's segment may carry its own end
                // snapshot. The spawn decision refuses a non-tip segment anyway.
                summary.StaleSnapshotsKept++;
                ParsekLog.Verbose(ChainHeadRepairTag, string.Format(CultureInfo.InvariantCulture,
                    "Head snapshot kept: #{0} \"{1}\" id={2} chain={3} idx={4} - no later segment holds the same snapshot",
                    index, head.VesselName, head.RecordingId, head.ChainId, head.ChainIndex));
                return;
            }
            if (head.GhostVisualSnapshot == null)
            {
                // The ghost would lose its look with the vessel file: keep both.
                summary.StaleSnapshotsKept++;
                ParsekLog.Info(ChainHeadRepairTag, string.Format(CultureInfo.InvariantCulture,
                    "Head snapshot kept: #{0} \"{1}\" id={2} - given away to {3} but the head has no ghost snapshot",
                    index, head.VesselName, head.RecordingId, holder.RecordingId));
                return;
            }
            head.VesselSnapshot = null;
            head.VesselSnapshotGivenAway = true;
            head.FilesDirty = true;
            summary.StaleSnapshotsDropped++;
            ParsekLog.Info(ChainHeadRepairTag, string.Format(CultureInfo.InvariantCulture,
                "Head snapshot dropped: #{0} \"{1}\" id={2} chain={3} idx={4} - it is {5}'s end snapshot " +
                "(given away by a split); the next sidecar write deletes the file",
                index, head.VesselName, head.RecordingId, head.ChainId, head.ChainIndex, holder.RecordingId));
        }

        private static void RepairChainHeadDuplicate(
            Recording head, int index, IReadOnlyList<Recording> committed,
            List<ProtoVessel> protoVessels, int activeVesselIdx, bool worldEditAllowed,
            ref ChainHeadRepairSummary summary)
        {
            uint pid = head.SpawnedVesselPersistentId;
            int worldIndex = FindChainHeadWorldIndex(protoVessels, pid);
            ProtoVessel proto = worldIndex >= 0 ? protoVessels[worldIndex] : null;
            ChainHeadWorldVesselFacts facts = ReadChainHeadWorldFacts(protoVessels, worldIndex, activeVesselIdx);
            // A world-less load (no flight state) cannot tell a missing vessel from an unread one.
            bool canEdit = worldEditAllowed && protoVessels != null;
            uint laterPid = FindLaterSegmentSpawnedPid(head, pid, committed);
            bool laterPresent = laterPid != 0 && FindChainHeadWorldIndex(protoVessels, laterPid) >= 0;
            ChainHeadDuplicateDecision decision = DecideChainHeadDuplicate(
                head, pid, committed, facts, canEdit, laterPresent);

            switch (decision)
            {
                case ChainHeadDuplicateDecision.Remove:
                    ClaimedVesselRemovalResult removed = ClaimedVesselRemoval.Remove(
                        new LiveClaimedVesselRemovalTarget(null, proto, protoVessels),
                        "chain-head-duplicate #" + index.ToString(CultureInfo.InvariantCulture));
                    ClearChainHeadSpawnBookkeeping(head);
                    summary.DuplicatesRemoved++;
                    summary.CrewReleased += removed.ReleasedCrew;
                    ParsekLog.Info(ChainHeadRepairTag, string.Format(CultureInfo.InvariantCulture,
                        "Duplicate removed: #{0} \"{1}\" id={2} chain={3} idx={4} spawnedPid={5} " +
                        "crew={6} released={7} - a non-tip chain segment's spawn; the chain tip owns the vessel",
                        index, head.VesselName, head.RecordingId, head.ChainId, head.ChainIndex, pid,
                        removed.DetachedCrew != null ? removed.DetachedCrew.Count : 0, removed.ReleasedCrew));
                    return;
                case ChainHeadDuplicateDecision.ClearBookkeepingOnly:
                    ClearChainHeadSpawnBookkeeping(head);
                    summary.BookkeepingCleared++;
                    ParsekLog.Info(ChainHeadRepairTag, string.Format(CultureInfo.InvariantCulture,
                        "Head spawn bookkeeping cleared: #{0} \"{1}\" id={2} spawnedPid={3} - no such vessel in the world",
                        index, head.VesselName, head.RecordingId, pid));
                    return;
                case ChainHeadDuplicateDecision.SkipFlightScene:
                    summary.DuplicatesKept++;
                    ParsekLog.Info(ChainHeadRepairTag, string.Format(CultureInfo.InvariantCulture,
                        "Duplicate kept for now: #{0} \"{1}\" id={2} spawnedPid={3} inWorld={4} - a flight load keeps " +
                        "the vessel list (stock focuses by index); the next Space Center or Tracking Station load removes it",
                        index, head.VesselName, head.RecordingId, pid, facts.Present));
                    return;
                case ChainHeadDuplicateDecision.SkipAdoptedSource:
                case ChainHeadDuplicateDecision.SkipClaimedElsewhere:
                    // Not a duplicate: an adoption stamp, or a pid a tip or a source owns.
                    ParsekLog.Verbose(ChainHeadRepairTag, string.Format(CultureInfo.InvariantCulture,
                        "Head spawn pid left alone: #{0} \"{1}\" id={2} spawnedPid={3} reason={4}",
                        index, head.VesselName, head.RecordingId, pid, decision));
                    return;
                default:
                    summary.DuplicatesKept++;
                    ParsekLog.Info(ChainHeadRepairTag, string.Format(CultureInfo.InvariantCulture,
                        "Duplicate kept: #{0} \"{1}\" id={2} chain={3} idx={4} spawnedPid={5} worldName=\"{6}\" reason={7}",
                        index, head.VesselName, head.RecordingId, head.ChainId, head.ChainIndex, pid,
                        facts.Name ?? "(none)", decision));
                    return;
            }
        }

        private static void ClearChainHeadSpawnBookkeeping(Recording head)
        {
            head.SpawnedVesselPersistentId = 0;
            head.VesselSpawned = false;
        }

        private static int FindChainHeadWorldIndex(List<ProtoVessel> protoVessels, uint pid)
        {
            if (protoVessels == null || pid == 0)
                return -1;
            for (int i = 0; i < protoVessels.Count; i++)
            {
                if (protoVessels[i] != null && protoVessels[i].persistentId == pid)
                    return i;
            }
            return -1;
        }

        private static ChainHeadWorldVesselFacts ReadChainHeadWorldFacts(List<ProtoVessel> protoVessels, int worldIndex, int activeVesselIdx)
        {
            var facts = new ChainHeadWorldVesselFacts();
            if (worldIndex < 0)
                return facts;
            ProtoVessel pv = protoVessels[worldIndex];
            facts.Present = true;
            facts.Name = pv.vesselName;
            facts.IsActiveVessel = worldIndex == activeVesselIdx;
            facts.IsGhostMap = GhostMapPresence.IsGhostMapVessel(pv.persistentId)
                || (pv.vesselName != null && pv.vesselName.StartsWith(GhostMapPresence.GhostVesselNamePrefix, StringComparison.Ordinal));
            List<string> crew = ChainHeadCrewNames(pv);
            if (crew.Count > 0)
            {
                var elsewhere = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < protoVessels.Count; i++)
                {
                    if (i == worldIndex || protoVessels[i] == null)
                        continue;
                    List<string> other = ChainHeadCrewNames(protoVessels[i]);
                    for (int c = 0; c < other.Count; c++)
                        elsewhere.Add(other[c]);
                }
                for (int c = 0; c < crew.Count; c++)
                {
                    if (elsewhere.Contains(crew[c]))
                    {
                        facts.CrewAboardElsewhere = true;
                        break;
                    }
                }
            }
            return facts;
        }

        private static List<string> ChainHeadCrewNames(ProtoVessel pv)
        {
            var names = new List<string>();
            List<ProtoCrewMember> crew = null;
            try { crew = pv.GetVesselCrew(); }
            catch (Exception) { crew = null; }
            if (crew == null)
                return names;
            for (int c = 0; c < crew.Count; c++)
            {
                if (crew[c] != null && !string.IsNullOrEmpty(crew[c].name))
                    names.Add(crew[c].name);
            }
            return names;
        }
    }
}
