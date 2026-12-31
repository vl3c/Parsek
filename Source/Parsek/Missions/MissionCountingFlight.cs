using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>One merged Re-Fly inside a mission tree: the recording that flies on now, and what
    /// it flies on from.</summary>
    internal sealed class MissionReflight
    {
        public string ForkHeadId;      // the first leg of the attempt that counts
        public string ReplacedLegId;   // the earliest replaced leg it took over
        public string KeptBeforeId;    // the kept leg of the same run before the Re-Fly, null when none
        public double UT;              // where the new attempt starts
    }

    /// <summary>
    /// The flight that counts of a mission tree after its merged Re-Flies: the tree without the
    /// recordings a supersede row replaced, each new attempt joined to what it flies on from. The
    /// one filter step of every reader that times or tells a mission (the loop unit builder, the
    /// Missions tab, the mission Log, the event digest).
    ///
    /// <see cref="MissionStructureBuilder.Build"/> and the composition's interval keys stay raw:
    /// missions and routes store those keys, so nothing here renumbers one, and
    /// <see cref="RowRoots"/> keeps the raw key on every interval it shows. Only merged rows count
    /// (<see cref="EffectiveState.IsHidingSupersedeRow"/>, the predicate playback hides by); a
    /// running Re-Fly has none yet. Pure.
    /// </summary>
    internal sealed class MissionCountingFlight
    {
        /// <summary>The event word at a Re-Fly's start, on every mission surface.</summary>
        internal const string FlownAgainText = "Flown again from here";

        internal readonly HashSet<string> ReplacedIds = new HashSet<string>(StringComparer.Ordinal);
        internal readonly List<MissionReflight> Reflights = new List<MissionReflight>();

        /// <summary>The tree without the replaced recordings; the given tree itself when nothing
        /// in it was replaced. A view: the recordings are the tree's own objects.</summary>
        internal RecordingTree Tree { get; private set; }

        /// <summary><see cref="Tree"/> as loops and routes time it
        /// (<see cref="RecordingTree.WithoutUndockedHalves"/>).</summary>
        internal RecordingTree TimedTree => timedTree ?? (timedTree = Tree?.WithoutUndockedHalves());

        private RecordingTree timedTree;
        private OwnShips ownShips;

        /// <summary>The ships that came with the flight, read when first asked for.</summary>
        internal OwnShips OwnShips => ownShips ?? (ownShips = MissionTripReader.ReadOwnShips(TimedTree));

        /// <summary>The legs of <see cref="Tree"/>, each new attempt linked behind what it flies
        /// on from; the given structure itself when nothing was replaced.</summary>
        internal MissionStructure Structure { get; private set; }

        /// <summary>The structure of the whole tree, replaced legs included; null when nothing was
        /// replaced.</summary>
        internal MissionStructure RawStructure { get; private set; }

        internal bool AnyReplaced => ReplacedIds.Count > 0;

        private readonly Dictionary<string, MissionReflight> reflightByForkHead =
            new Dictionary<string, MissionReflight>(StringComparer.Ordinal);

        private RecordingTree rawTree;

        private MissionCountingFlight() { }

        internal MissionReflight ReflightAt(string legId)
            => legId != null && reflightByForkHead.TryGetValue(legId, out MissionReflight r) ? r : null;

        /// <summary>
        /// The recording whose launch <paramref name="legId"/> still tells: the replaced one, when a
        /// Re-Fly took over a launched ship with no kept piece before it. The ship was launched
        /// then, however late in its flight the new attempt starts. Null for every other leg.
        /// </summary>
        internal Recording ReplacedLaunchOf(string legId)
        {
            MissionReflight r = ReflightAt(legId);
            return r != null && r.KeptBeforeId == null
                && Structure.LegsById.TryGetValue(legId, out MissionLeg fork) && fork.IsRoot
                && rawTree.Recordings.TryGetValue(r.ReplacedLegId, out Recording replaced) ? replaced : null;
        }

        /// <summary>
        /// The counting flight of <paramref name="tree"/>. <paramref name="structure"/> is the raw
        /// structure of the same tree.
        /// </summary>
        internal static MissionCountingFlight Of(
            RecordingTree tree, MissionStructure structure,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var flight = new MissionCountingFlight { Tree = tree, Structure = structure };
            if (tree?.Recordings == null || structure == null || supersedes == null || supersedes.Count == 0)
                return flight;
            flight.ReplacedIds.UnionWith(EffectiveState.ComputeSupersededRecordingIdsByRelation(
                new List<Recording>(tree.Recordings.Values), supersedes));
            if (!flight.AnyReplaced)
                return flight;
            flight.RawStructure = structure;
            flight.rawTree = tree;
            flight.FindReflights(structure, supersedes);
            flight.BuildTreeAndStructure(tree, structure);
            return flight;
        }

        /// <summary>
        /// The committed id -&gt; index map of the recordings that count: what the member windows
        /// (<see cref="MissionMemberWindows.ComputeTrimmedMemberWindows"/>) may take a member from.
        /// The committed list itself stays whole, because a kept recording can still name a
        /// replaced one as its anchor. Pure.
        /// </summary>
        internal static Dictionary<string, int> BuildIndexById(
            IReadOnlyList<Recording> committed, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            Dictionary<string, int> indexById = MissionMemberWindows.BuildIndexById(committed);
            foreach (string id in EffectiveState.ComputeSupersededRecordingIdsByRelation(committed, supersedes))
                indexById.Remove(id);
            return indexById;
        }

        /// <summary>
        /// The build signature's part for the rows: the version and the pairs that touch a
        /// recording of <paramref name="tree"/>. Appends nothing when no row does, so a tree
        /// without a merged Re-Fly keeps its signature. Pure.
        /// </summary>
        internal static void AppendSignature(
            StringBuilder sb, RecordingTree tree, IReadOnlyList<RecordingSupersedeRelation> supersedes, int version)
        {
            if (tree?.Recordings == null || supersedes == null)
                return;
            bool any = false;
            for (int i = 0; i < supersedes.Count; i++)
            {
                RecordingSupersedeRelation row = supersedes[i];
                if (!EffectiveState.IsHidingSupersedeRow(row) || !tree.Recordings.ContainsKey(row.OldRecordingId))
                    continue;
                if (!any)
                    sb.Append("RF:").Append(version.ToString(CultureInfo.InvariantCulture)).Append(':');
                any = true;
                sb.Append(row.OldRecordingId).Append('>').Append(row.NewRecordingId).Append(',');
            }
            if (any)
                sb.Append('#');
        }

        /// <summary><see cref="AppendSignature"/> as a string, empty without a row.</summary>
        internal static string Signature(
            RecordingTree tree, IReadOnlyList<RecordingSupersedeRelation> supersedes, int version)
        {
            if (supersedes == null || supersedes.Count == 0)
                return "";
            var sb = new StringBuilder();
            AppendSignature(sb, tree, supersedes, version);
            return sb.ToString();
        }

        // ---- the Re-Flies ---------------------------------------------------------------------

        private void FindReflights(MissionStructure raw, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var replacedLegs = new List<MissionLeg>();
            foreach (MissionLeg leg in raw.LegsById.Values)
                if (ReplacedIds.Contains(leg.RecordingId))
                    replacedLegs.Add(leg);
            // The earliest leg first: a merge writes one row per recording of the replaced part
            // (its later segments, its kerbals), all to the same new attempt. An attempt that was
            // itself a Re-Fly goes last: nothing in the tree says what it flew on from, the leg it
            // replaced does. A vessel goes ahead of a kerbal that left it in the same instant.
            var forkIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (RecordingSupersedeRelation row in supersedes)
                if (EffectiveState.IsHidingSupersedeRow(row))
                    forkIds.Add(row.NewRecordingId);
            replacedLegs.Sort((a, b) =>
            {
                int cmp = forkIds.Contains(a.RecordingId).CompareTo(forkIds.Contains(b.RecordingId));
                if (cmp != 0) return cmp;
                cmp = a.StartUT.CompareTo(b.StartUT);
                if (cmp != 0) return cmp;
                cmp = (string.IsNullOrEmpty(a.EvaCrewName) ? 0 : 1).CompareTo(string.IsNullOrEmpty(b.EvaCrewName) ? 0 : 1);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.RecordingId, b.RecordingId);
            });
            foreach (MissionLeg replaced in replacedLegs)
            {
                string to = EffectiveState.EffectiveRecordingId(replaced.RecordingId, supersedes);
                if (to == null || ReplacedIds.Contains(to) || !raw.LegsById.TryGetValue(to, out MissionLeg fork))
                    continue;
                while (fork.SequencePrevId != null && !ReplacedIds.Contains(fork.SequencePrevId)
                       && raw.LegsById.TryGetValue(fork.SequencePrevId, out MissionLeg earlier))
                    fork = earlier;
                if (reflightByForkHead.ContainsKey(fork.RecordingId))
                    continue;
                var reflight = new MissionReflight
                {
                    ForkHeadId = fork.RecordingId,
                    ReplacedLegId = replaced.RecordingId,
                    KeptBeforeId = replaced.SequencePrevId,
                    UT = fork.StartUT,
                };
                Reflights.Add(reflight);
                reflightByForkHead[fork.RecordingId] = reflight;
            }
        }

        private static string ForkFor(string replacedId, IDictionary<string, string> forkByReplaced)
            => replacedId != null && forkByReplaced.TryGetValue(replacedId, out string fork) ? fork : null;

        private void BuildTreeAndStructure(RecordingTree tree, MissionStructure raw)
        {
            var forkByReplaced = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (MissionReflight r in Reflights)
                forkByReplaced[r.ReplacedLegId] = r.ForkHeadId;

            Tree = CopyWithout(tree, tree.RootRecordingId != null && ReplacedIds.Contains(tree.RootRecordingId)
                ? ForkFor(tree.RootRecordingId, forkByReplaced) ?? tree.RootRecordingId
                : tree.RootRecordingId);
            var legTree = CopyWithout(tree, Tree.RootRecordingId);

            // A vessel that left the replaced attempt and still counts (it was not flown again)
            // keeps its branch point. In the tree it hangs under the attempt that took over, so its
            // origin still reads as this mission's ship; the legs have no such edge, because the
            // new attempt never let it go.
            var adopted = new List<string>();
            foreach (BranchPoint bp in tree.BranchPoints ?? new List<BranchPoint>())
            {
                if (bp == null)
                    continue;
                if (!TouchesReplaced(bp))
                {
                    Tree.BranchPoints.Add(bp);
                    legTree.BranchPoints.Add(bp);
                    continue;
                }
                List<string> parents = Without(bp.ParentRecordingIds);
                var children = new List<string>();
                foreach (string id in bp.ChildRecordingIds ?? new List<string>())
                {
                    string kept = id != null && ReplacedIds.Contains(id) ? ForkFor(id, forkByReplaced) : id;
                    if (kept != null && !children.Contains(kept))
                        children.Add(kept);
                }
                if (children.Count == 0 && (bp.ChildRecordingIds?.Count ?? 0) > 0)
                    continue; // an event of the replaced attempt, though a kept vessel took part
                if (parents.Count > 0 || (bp.ParentRecordingIds?.Count ?? 0) == 0)
                {
                    BranchPoint copy = CopyBranchPoint(bp, parents, children);
                    Tree.BranchPoints.Add(copy);
                    legTree.BranchPoints.Add(copy);
                    continue;
                }
                if (children.Count == 0)
                    continue; // an event of the replaced attempt alone
                string adopter = AdopterOf(raw, bp.ParentRecordingIds, forkByReplaced);
                Tree.BranchPoints.Add(CopyBranchPoint(bp,
                    adopter != null ? new List<string> { adopter } : new List<string>(), children));
                legTree.BranchPoints.Add(CopyBranchPoint(bp, new List<string>(), children));
                if (adopter != null)
                    adopted.AddRange(children);
            }

            bool prevSuppress = MissionStructureBuilder.SuppressLogging;
            MissionStructureBuilder.SuppressLogging = true;
            try
            {
                Structure = MissionStructureBuilder.Build(legTree, raw.WhoSatIn);
            }
            finally
            {
                MissionStructureBuilder.SuppressLogging = prevSuppress;
            }
            foreach (MissionReflight r in Reflights)
                LinkReflight(r, raw);
            foreach (string id in adopted)
                Unroot(id);
            foreach (MissionLeg leg in Structure.LegsById.Values)
                leg.ContinuesAsVessel = MissionThroughLineBuilder.ContinuationSuccessor(Structure, leg) != null;
        }

        private void LinkReflight(MissionReflight r, MissionStructure raw)
        {
            if (!Structure.LegsById.TryGetValue(r.ForkHeadId, out MissionLeg fork))
                return;
            // The new attempt separated the way the replaced one did: without this a re-flown side
            // vessel would read as its parent flying on.
            if (raw.LegsById.TryGetValue(r.ReplacedLegId, out MissionLeg replaced))
                fork.IsAnchoredOffshoot = replaced.IsAnchoredOffshoot;
            if (r.KeptBeforeId == null || fork.SequencePrevId != null
                || !Structure.LegsById.TryGetValue(r.KeptBeforeId, out MissionLeg before)
                || before.SequenceNextId != null)
                return;
            before.SequenceNextId = fork.RecordingId;
            fork.SequencePrevId = before.RecordingId;
            Unroot(fork.RecordingId);
        }

        private void Unroot(string legId)
        {
            if (Structure.RootLegIds.Remove(legId))
                Structure.LegsById[legId].IsRoot = false;
        }

        // The kept attempt that took over the leg a branch point left from: the leg's own, else the
        // one of an earlier leg of its run or of what that run came from.
        private string AdopterOf(MissionStructure raw, List<string> parentIds, IDictionary<string, string> forkByReplaced)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>(parentIds);
            while (queue.Count > 0)
            {
                string id = queue.Dequeue();
                if (id == null || !seen.Add(id))
                    continue;
                string fork = ForkFor(id, forkByReplaced);
                if (fork != null)
                    return fork;
                if (!raw.LegsById.TryGetValue(id, out MissionLeg leg))
                    continue;
                if (!ReplacedIds.Contains(id))
                    return id;
                if (leg.SequencePrevId != null)
                    queue.Enqueue(leg.SequencePrevId);
                foreach (string parent in leg.BranchParentIds)
                    queue.Enqueue(parent);
            }
            return null;
        }

        private bool TouchesReplaced(BranchPoint bp)
            => AnyReplacedIn(bp.ParentRecordingIds) || AnyReplacedIn(bp.ChildRecordingIds);

        private bool AnyReplacedIn(List<string> ids)
            => ids != null && ids.Exists(id => id != null && ReplacedIds.Contains(id));

        private List<string> Without(List<string> ids)
            => ids == null ? new List<string>() : ids.FindAll(id => id == null || !ReplacedIds.Contains(id));

        private RecordingTree CopyWithout(RecordingTree tree, string rootRecordingId)
        {
            var copy = new RecordingTree
            {
                Id = tree.Id,
                TreeName = tree.TreeName,
                RootRecordingId = rootRecordingId,
                ActiveRecordingId = tree.ActiveRecordingId,
                AutoGeneratedRootGroupName = tree.AutoGeneratedRootGroupName,
                AutoGeneratedDebrisGroupName = tree.AutoGeneratedDebrisGroupName,
                AutoGeneratedCrewGroupName = tree.AutoGeneratedCrewGroupName,
                TreeFormatVersion = tree.TreeFormatVersion,
                BackgroundMap = tree.BackgroundMap,
                RecordedVesselPids = tree.RecordedVesselPids,
                MergePartnerCoastEvidence = tree.MergePartnerCoastEvidence,
                Ship = tree.Ship,
            };
            foreach (KeyValuePair<string, Recording> kv in tree.Recordings)
                if (!ReplacedIds.Contains(kv.Key))
                    copy.Recordings[kv.Key] = kv.Value;
            return copy;
        }

        private static BranchPoint CopyBranchPoint(BranchPoint bp, List<string> parents, List<string> children)
        {
            BranchPoint copy = RecordingTree.DeepCloneBranchPoint(bp);
            copy.ParentRecordingIds = parents;
            copy.ChildRecordingIds = children;
            return copy;
        }

        // ---- the Missions tab's intervals -----------------------------------------------------

        /// <summary>
        /// The raw composition <paramref name="rawRoots"/> as the Missions tab shows it: intervals
        /// of the replaced attempt gone, the last kept one cut where the Re-Fly starts, and the new
        /// attempt's intervals behind it in the same vessel row. Every interval keeps its raw
        /// <see cref="MissionCompositionNode.HeadLegId"/> (the key a mission stores). The same list
        /// when nothing was replaced. Pure.
        /// </summary>
        internal List<MissionCompositionNode> RowRoots(List<MissionCompositionNode> rawRoots)
        {
            if (!AnyReplaced || rawRoots == null)
                return rawRoots;
            return new MissionCountingRows(this).Build(rawRoots);
        }
    }
}
