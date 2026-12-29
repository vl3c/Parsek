using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The crew half of the interaction seal (owner ruling 2026-12-29, rule 10 of design section
    /// 1.8 in <c>docs/parsek-rewind-to-separation-design.md</c>): a kerbal who was aboard a Re-Fly
    /// slot's vessel at the separation and has been on a saved flight since closes that slot, or a
    /// Re-Fly that saves him would put him in two places. He is the kerbal who really sat there
    /// (<see cref="EffectiveState.WhoFlew"/>): a stand-in neither closes the flight of the
    /// kerbal he stands in for, nor the other way round.
    /// <para>
    /// Computed on every read and never written into a MergeState.
    /// </para>
    /// </summary>
    internal static partial class SlotInteractionSeal
    {
        /// <summary>Classifier / log reason code for a kerbal of the slot who has flown since.</summary>
        internal const string CrewReasonCode = "crewFlewAgain";

        /// <summary>Kind of a crew seal.</summary>
        internal const string KindCrew = "crew";

        /// <summary>The Fly button tooltip and the refused-invoke message of a crew seal.</summary>
        internal static string CrewPlayerReason(string kerbalName)
            => kerbalName + " has flown again since - this flight is sealed";

        /// <summary>
        /// Pure: the earliest saved flight after <paramref name="rewindUT"/> with a kerbal of the
        /// slot aboard (<see cref="ReadSlotCrew"/>). A flight counts when it starts after the
        /// rewind point, is not debris, is saved (not <see cref="MergeState.NotCommitted"/>) and
        /// lies outside the slot's own re-fly closure (<see cref="BuildOwnClosure"/>: the slot
        /// vessel's own EVAs, docks and stagings, and its Re-Fly forks).
        /// <para>
        /// A superseded recording never happened any more, so it does not count, unlike a
        /// superseded use of the vessel: the kerbal's part of a re-flown mission is carried by its
        /// fork, and the flight he left the ground on is never superseded, so the seal still never
        /// opens again.
        /// </para>
        /// <para>
        /// A later chain segment carries a copy of the first segment's start crew. A kerbal the
        /// chain already had aboard at or before the rewind point was in the slot's vessel by
        /// then, so his name in such a copy is no flight of his (<see cref="WasAboardChainBefore"/>).
        /// </para>
        /// </summary>
        /// <param name="slotRecordings">The slot's recordings, looked up already.</param>
        /// <param name="originRecordingId">The slot's origin recording: its start crew, less the
        /// kerbals who had left by the separation, is the slot's crew.</param>
        /// <param name="fliersOf">The kerbals aboard at a recording's start.</param>
        internal static bool TryFindCrewClaim(
            double rewindUT,
            IReadOnlyList<Recording> slotRecordings,
            string originRecordingId,
            string slotTreeId,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            string rewindBranchPointId,
            ICollection<string> excludedRecordingIds,
            Func<Recording, IReadOnlyList<string>> fliersOf,
            out SealingClaim claim)
        {
            claim = null;
            if (slotRecordings == null || slotRecordings.Count == 0 || trees == null || fliersOf == null
                || double.IsNaN(rewindUT) || double.IsInfinity(rewindUT))
                return false;

            Recording origin = slotRecordings[0];
            for (int i = 0; i < slotRecordings.Count; i++)
                if (string.Equals(slotRecordings[i].RecordingId, originRecordingId, StringComparison.Ordinal))
                    origin = slotRecordings[i];
            RecordingTree slotTree = FindTree(trees, slotTreeId);
            HashSet<string> slotCrew = ReadSlotCrew(origin, slotTree, rewindUT, rewindBranchPointId, fliersOf);
            if (slotCrew.Count == 0)
                return false;

            HashSet<string> superseded = SupersededIds(supersedes);
            HashSet<string> ownClosure = null;
            for (int t = 0; t < trees.Count; t++)
            {
                RecordingTree tree = trees[t];
                if (tree?.Recordings == null || tree.Id == null) continue;
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec == null || rec.IsDebris || string.IsNullOrEmpty(rec.RecordingId)) continue;
                    if (rec.MergeState == MergeState.NotCommitted) continue;
                    double startUT = rec.StartUT;
                    if (!(startUT > rewindUT) || !IsEarlierClaim(startUT, claim)) continue;
                    if (excludedRecordingIds != null && excludedRecordingIds.Contains(rec.RecordingId)) continue;
                    if (superseded.Contains(rec.RecordingId)) continue;
                    string kerbal = FirstOfTheSlot(fliersOf(rec), slotCrew, tree, rec, rewindUT, fliersOf);
                    if (kerbal == null) continue;
                    if (ReferenceEquals(tree, slotTree)
                        && OwnClosureOf(ref ownClosure, tree, slotRecordings, supersedes, rewindUT,
                            rewindBranchPointId).Contains(rec.RecordingId))
                        continue;
                    claim = new SealingClaim
                    {
                        ReasonCode = CrewReasonCode,
                        PlayerReason = CrewPlayerReason(kerbal),
                        CrewName = kerbal,
                        TreeId = tree.Id,
                        Kind = KindCrew,
                        UT = startUT,
                        ClaimantRecordingId = rec.RecordingId,
                        Pid = rec.VesselPersistentId,
                        SlotRecordingId = origin.RecordingId,
                    };
                }
            }
            return claim != null;
        }

        /// <summary>
        /// Pure: the kerbals aboard the slot's vessel at the rewind point: the start crew of its
        /// origin recording, less everyone a separation or an EVA at or before the rewind point
        /// took off it. The half of a breakup that flew on keeps the recording it had before, whose
        /// start crew still names the kerbals of the pieces that broke off.
        /// </summary>
        internal static HashSet<string> ReadSlotCrew(
            Recording origin, RecordingTree slotTree, double rewindUT, string rewindBranchPointId,
            Func<Recording, IReadOnlyList<string>> fliersOf)
        {
            var crew = new HashSet<string>(StringComparer.Ordinal);
            if (origin == null || origin.IsDebris) return crew;
            IReadOnlyList<string> aboard = fliersOf(origin);
            for (int i = 0; aboard != null && i < aboard.Count; i++)
                if (!string.IsNullOrEmpty(aboard[i])) crew.Add(aboard[i]);
            if (crew.Count == 0 || slotTree?.BranchPoints == null || slotTree.Recordings == null)
                return crew;

            for (int b = 0; b < slotTree.BranchPoints.Count; b++)
            {
                BranchPoint bp = slotTree.BranchPoints[b];
                if (bp?.ParentRecordingIds == null || bp.ChildRecordingIds == null
                    || !BranchPoint.IsSplit(bp.Type))
                    continue;
                bool ownSeparation = !string.IsNullOrEmpty(rewindBranchPointId)
                    && string.Equals(bp.Id, rewindBranchPointId, StringComparison.Ordinal);
                if (!ownSeparation && !(bp.UT <= rewindUT)) continue;
                if (!IsParentOnOwnChain(bp, origin, slotTree)) continue;
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    string childId = bp.ChildRecordingIds[c];
                    Recording child;
                    if (string.IsNullOrEmpty(childId)
                        || string.Equals(childId, origin.RecordingId, StringComparison.Ordinal)
                        || !slotTree.Recordings.TryGetValue(childId, out child) || child == null
                        || AreOnOneChain(child, origin))
                        continue;
                    IReadOnlyList<string> left = fliersOf(child);
                    for (int i = 0; left != null && i < left.Count; i++)
                        crew.Remove(left[i]);
                }
            }
            return crew;
        }

        /// <summary><see cref="ReadSlotCrew"/> of a committed slot, on the live state.</summary>
        internal static HashSet<string> ReadCurrentSlotCrew(RewindPoint rp, ChildSlot slot)
        {
            Recording origin = Lookup(slot.OriginChildRecordingId, null);
            return ReadSlotCrew(origin, FindTree(
                (IReadOnlyList<RecordingTree>)RecordingStore.CommittedTrees ?? Array.Empty<RecordingTree>(),
                origin?.TreeId), rp.UT, rp.BranchPointId, CurrentFliers);
        }

        /// <summary>The split's parent is the origin or another segment of its chain. A later one
        /// counts too: when the optimizer cuts the origin's recording before the separation, the
        /// separation's parent link moves to the later piece and the slot keeps the first one's id.
        /// </summary>
        private static bool IsParentOnOwnChain(BranchPoint bp, Recording origin, RecordingTree tree)
        {
            for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
            {
                string parentId = bp.ParentRecordingIds[p];
                if (string.IsNullOrEmpty(parentId)) continue;
                if (string.Equals(parentId, origin.RecordingId, StringComparison.Ordinal)) return true;
                Recording parent;
                if (tree.Recordings.TryGetValue(parentId, out parent)
                    && AreOnOneChain(parent, origin))
                    return true;
            }
            return false;
        }

        private static bool AreOnOneChain(Recording a, Recording b)
            => Recording.IsEarlierChainSegment(a, b) || Recording.IsEarlierChainSegment(b, a);

        private static string FirstOfTheSlot(
            IReadOnlyList<string> aboard, HashSet<string> slotCrew, RecordingTree tree, Recording rec,
            double rewindUT, Func<Recording, IReadOnlyList<string>> fliersOf)
        {
            for (int i = 0; aboard != null && i < aboard.Count; i++)
                if (aboard[i] != null && slotCrew.Contains(aboard[i])
                    && !WasAboardChainBefore(aboard[i], tree, rec, rewindUT, fliersOf))
                    return aboard[i];
            return null;
        }

        /// <summary>Pure: an earlier segment of <paramref name="rec"/>'s chain that began at or
        /// before <paramref name="rewindUT"/> names the kerbal in its start crew.</summary>
        private static bool WasAboardChainBefore(
            string kerbalName, RecordingTree tree, Recording rec, double rewindUT,
            Func<Recording, IReadOnlyList<string>> fliersOf)
        {
            if (string.IsNullOrEmpty(rec.ChainId)) return false;
            foreach (Recording other in tree.Recordings.Values)
            {
                if (!Recording.IsEarlierChainSegment(other, rec) || other.StartUT > rewindUT) continue;
                IReadOnlyList<string> aboard = fliersOf(other);
                for (int i = 0; aboard != null && i < aboard.Count; i++)
                    if (string.Equals(aboard[i], kerbalName, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static RecordingTree FindTree(IReadOnlyList<RecordingTree> trees, string treeId)
        {
            for (int t = 0; !string.IsNullOrEmpty(treeId) && t < trees.Count; t++)
                if (trees[t] != null && string.Equals(trees[t].Id, treeId, StringComparison.Ordinal))
                    return trees[t];
            return null;
        }

        private static HashSet<string> SupersededIds(IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; supersedes != null && i < supersedes.Count; i++)
                if (!string.IsNullOrEmpty(supersedes[i]?.OldRecordingId))
                    ids.Add(supersedes[i].OldRecordingId);
            return ids;
        }

        // ---------------------------------------------------------------- who was aboard

        // Dropped with the verdict cache (EnsureCacheCurrent). Crew names rewritten in place in
        // between (a stand-in's seat given back to its owner) keep the answer: the seat record
        // names the stand-in either way.
        private static readonly Dictionary<Recording, IReadOnlyList<string>> fliersCache
            = new Dictionary<Recording, IReadOnlyList<string>>();
        private static readonly RecordingCrewNameCache crewNames = new RecordingCrewNameCache();

        /// <summary><see cref="EffectiveState.WhoFlew"/>, kept while the verdict cache is.</summary>
        private static IReadOnlyList<string> CurrentFliers(Recording rec)
        {
            EnsureCacheCurrent();
            IReadOnlyList<string> fliers;
            if (fliersCache.TryGetValue(rec, out fliers)) return fliers;
            fliers = EffectiveState.WhoFlew(rec, crewNames.Get(rec));
            // A recording whose snapshot is not read yet gets it with no version moving.
            if ((rec.GhostVisualSnapshot ?? rec.VesselSnapshot) != null)
                fliersCache[rec] = fliers;
            return fliers;
        }
    }
}
