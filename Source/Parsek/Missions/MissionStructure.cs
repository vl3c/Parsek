using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Phase 1 read model for the Missions feature (the controlled-leg fork-tree).
    // See docs/dev/design-mission-abstractions.md. This derives, from a
    // RecordingTree, the directed graph of controlled legs the Missions window
    // renders and a Mission selection operates over. It is a pure projection:
    // no Unity calls, no shared mutable state, no recording mutation.

    /// <summary>
    /// One controlled leg: a single post-optimizer recording with
    /// <c>IsDebris == false</c>. Debris never becomes a leg; it rides along its
    /// parent at playback and is not represented here.
    /// </summary>
    internal sealed class MissionLeg
    {
        public string RecordingId;
        public string VesselName;
        public string ChainId;
        public int ChainBranch;
        public int ChainIndex;
        public double StartUT;
        public double EndUT;
        // The last recorded UT (PredictedEndingTakeover.ResolveRecordedEndUT), EndUT when the leg carries no predicted tail, NaN when
        // it holds predicted data only. Route timing reads it; playback reads EndUT.
        public double RecordedEndUT = double.NaN;
        public TerminalState? TerminalStateValue;
        // A SubOrbital ending whose path ahead leaves its body (EscapingEnding).
        public bool EndsEscaping;

        // Crew name if this leg is an EVA kerbal (its own controllable craft); null
        // for vessels. IsAnchoredOffshoot = this leg separated and is anchored to a
        // parent (a probe / lander / decoupled or broken-off child) rather than being
        // the continuing primary vessel. ContinuesAsVessel = the same vessel keeps
        // going past this leg (an env-split continuation, or a branch child that is
        // the vessel itself rather than a crew/offshoot).
        public string EvaCrewName;
        public bool IsAnchoredOffshoot;
        public bool ContinuesAsVessel;

        // Within-run (env-split) sequence links: same (ChainId, ChainBranch),
        // adjacent ChainIndex, no branch point between them. Null at run head/tail.
        // The UI stacks a run's legs (no indent) by walking SequenceNextId.
        public string SequencePrevId;
        public string SequenceNextId;

        // Cross-run links via a BranchPoint (fork / merge / continuation). The UI
        // indents at these. BranchParentIds.Count > 1 means a same-tree merge
        // (Dock/Board) converges on this leg.
        public readonly List<string> BranchParentIds = new List<string>();
        public readonly List<string> BranchChildIds = new List<string>();

        // The branch point this leg's run ENDS at (set on the run-tail leg) and the
        // branch point this leg's run STARTED from (set on the run-head leg). Used
        // for labeling rows by their end / origin event.
        public BranchPointType? EndBranchPointType;
        public BranchPointType? OriginBranchPointType;

        // The cause string of the origin / end branch point (BranchPoint.SplitCause, e.g.
        // "DECOUPLE" / "UNDOCK", or BranchPoint.BreakupCause, e.g. "CRASH"). Lets the event
        // label distinguish a deliberate decouple from a structural joint break (both are
        // BranchPointType.JointBreak). Null when the branch carries no cause.
        public string OriginCause;
        public string EndCause;

        // A leg with no run-predecessor and no branch-parent: a launch root or a
        // disconnected continuation root (ParentBranchPointId == null).
        public bool IsRoot;

        // The recording began on a ship already under way (Recording.StartsWithoutLaunch): a root
        // that no launch created.
        public bool StartsWithoutLaunch;

        // True when this leg is the CONTINUING vessel of its origin branch point: the
        // recorder lists the continuing vessel first in BranchPoint.ChildRecordingIds (the
        // active vessel a split follows, or the single merged child of a Dock/Board). Set
        // on ChildRecordingIds[0]. Lets ContinuationSuccessor follow the controlled vessel
        // deterministically at a split where several children survive (an Undock fork has
        // two non-anchored, non-EVA children at the same UT, so without this the "main line"
        // vs offshoot assignment was an arbitrary GUID/StartUT tiebreak). Derived, not
        // serialized: recomputed from the (serialized) child order on every Build.
        public bool IsBranchContinuation;

        // Branch children of this leg that are never its vessel continuation: the children of
        // a branch point a split moved onto this later chain segment that the vessel flew on
        // past (SplitParentLinks.IsFlownPastOnLaterSegment). The composition reads such a child
        // as a peel of the run: a split used to leave every such branch point on the run's
        // first segment, whose sequence link always wins the continuation, and the interval
        // keys missions store were cut that way, so no key moves. An unsplit leg, a run's first
        // segment, and the branch point a segment ends at read as before.
        // Consulted by ContinuesAsVessel and MissionThroughLineBuilder.ContinuationSuccessor.
        public readonly HashSet<string> NonContinuingChildIds = new HashSet<string>(StringComparer.Ordinal);

        // Composition at this leg's start, derived from the recording's Controllers list
        // (classified by ControllerInfo.type) and StartCrew manifest. Drives the Missions
        // window "vessel composition over time" view: a controlled leg is rendered with
        // these counts (pod x1, probe x1, crew x3), and the composition tree branches
        // wherever the counts change between continuation legs. An EVA-kerbal leg
        // (EvaCrewName != null) carries no pod/probe/seat and is labeled by its kerbal name.
        public int PodCount;     // CrewedPod controllers (crewed command parts)
        public int ProbeCount;   // ProbeCore controllers (uncrewed command parts)
        public int SeatCount;    // ExternalSeat controllers
        public int CrewCount;    // total crew aboard at start (sum of StartCrew counts)

        // Crew kerbal NAMES aboard this leg (from Recording.CrewEndStates keys, sorted, each read
        // as the kerbal who sat there when the build was given MissionStructure.WhoSatIn), used
        // to render named crew leaves in the composition roster. Empty when names are not
        // recorded (legacy / uncrewed) - the renderer then falls back to a "crew xN" count.
        public readonly List<string> CrewNames = new List<string>();
    }

    /// <summary>
    /// The derived controlled-leg fork-tree for one mission tree. A DAG: forks
    /// split lines, same-tree Dock/Board merges join them.
    /// </summary>
    internal sealed class MissionStructure
    {
        public string TreeId;
        public readonly Dictionary<string, MissionLeg> LegsById =
            new Dictionary<string, MissionLeg>();
        public readonly List<string> RootLegIds = new List<string>();

        /// <summary>
        /// Who sat in a seat of a recording: (recording, the name its crew end states carry) to the
        /// kerbals who flew it. The end states are keyed by the owner of the seat, also when a
        /// stand-in flew (S4-G5). The windows hand in the crew module's answer, which the mission
        /// model may not ask for itself; null (loops, routes) leaves the owners' names.
        /// </summary>
        public Func<Recording, string, List<string>> WhoSatIn;

        // The seats somebody else than their owner sat in: recording id, then who sat there, to the
        // owner, whose name finds the end state.
        public readonly Dictionary<string, Dictionary<string, string>> SeatOwners =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
    }

    internal static class MissionStructureBuilder
    {
        // Set true to silence the per-build Verbose summary. Set by the per-tick /
        // per-frame callers that rebuild the structure as a pure derivation on every
        // call (the route delivery clock via RouteOrchestrator.ResolveLoopUnit) so the
        // diagnostic line does not flood - mirrors MissionLoopUnitBuilder.SuppressLogging
        // / MissionPeriodicity.SuppressLogging.
        internal static bool SuppressLogging;

        /// <summary>
        /// Per-frame display rebuild used by the Missions window (GetMissionView): builds
        /// the same structure as <see cref="Build"/> with the per-build summary line and the
        /// periodicity lines silenced, then restores both flags to their PRIOR values so a
        /// caller that already had a flag set keeps it, and one that did not is not left
        /// silenced for later frames.
        /// </summary>
        internal static MissionStructure BuildForDisplay(
            RecordingTree tree, Func<Recording, string, List<string>> whoSatIn = null)
        {
            bool prevStructSuppress = SuppressLogging;
            bool prevPeriodicitySuppress = MissionPeriodicity.SuppressLogging;
            SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            try
            {
                return Build(tree, whoSatIn);
            }
            finally
            {
                SuppressLogging = prevStructSuppress;
                MissionPeriodicity.SuppressLogging = prevPeriodicitySuppress;
            }
        }

        /// <summary>
        /// Derives the controlled-leg fork-tree from a recording tree. Pure.
        /// Nodes = controlled recordings (debris excluded). Within-run sequence
        /// edges group env-split legs by (ChainId, ChainBranch) ordered by
        /// ChainIndex; cross-run fork/merge/continuation edges come from
        /// RecordingTree.BranchPoints. Roots are legs with no predecessor.
        /// </summary>
        internal static MissionStructure Build(RecordingTree tree) => Build(tree, null);

        internal static MissionStructure Build(
            RecordingTree tree, Func<Recording, string, List<string>> whoSatIn)
        {
            var structure = new MissionStructure { TreeId = tree?.Id, WhoSatIn = whoSatIn };
            if (tree == null || tree.Recordings == null || tree.Recordings.Count == 0)
            {
                if (!SuppressLogging)
                    ParsekLog.Verbose("Mission",
                        $"BuildMissionStructure: empty tree={tree?.Id ?? "<null>"}");
                return structure;
            }

            // 1. Controlled legs only. Debris rides along its parent at playback.
            int debrisExcluded = 0;
            foreach (var rec in tree.Recordings.Values)
            {
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                    continue;
                if (rec.IsDebris)
                {
                    debrisExcluded++;
                    continue;
                }
                var leg = new MissionLeg
                {
                    RecordingId = rec.RecordingId,
                    VesselName = rec.VesselName,
                    ChainId = rec.ChainId,
                    ChainBranch = rec.ChainBranch,
                    ChainIndex = rec.ChainIndex,
                    StartUT = rec.StartUT,
                    EndUT = rec.EndUT,
                    RecordedEndUT = PredictedEndingTakeover.ResolveRecordedEndUT(rec),
                    // A predicted crash another ship called off is no ending.
                    TerminalStateValue = PredictedTouchdownStockFate.IsMergedAwayCrash(rec) ? null : rec.TerminalStateValue,
                    EndsEscaping = EscapingEnding.Is(rec),
                    StartsWithoutLaunch = rec.StartsWithoutLaunch,
                    EvaCrewName = rec.EvaCrewName,
                    IsAnchoredOffshoot = !string.IsNullOrEmpty(rec.ParentAnchorRecordingId)
                };
                PopulateComposition(structure, leg, rec);
                structure.LegsById[rec.RecordingId] = leg;
            }

            // 2. Within-run sequence links.
            int sequenceEdges = BuildSequenceLinks(structure);

            // 3. Cross-run branch links (forks / merges / continuations).
            int branchEdges = BuildBranchLinks(tree, structure);

            // 3b. ContinuesAsVessel: the same vessel keeps going past this leg, via an
            // env-split continuation or a branch child that is the vessel itself (not a
            // crew EVA or an anchored offshoot). Used to label "Continues" vs a terminal.
            foreach (var leg in structure.LegsById.Values)
            {
                bool continues = leg.SequenceNextId != null;
                if (!continues)
                {
                    for (int i = 0; i < leg.BranchChildIds.Count; i++)
                    {
                        if (structure.LegsById.TryGetValue(leg.BranchChildIds[i], out MissionLeg child)
                            && !child.IsAnchoredOffshoot
                            && string.IsNullOrEmpty(child.EvaCrewName)
                            && !leg.NonContinuingChildIds.Contains(child.RecordingId))
                        {
                            continues = true;
                            break;
                        }
                    }
                }
                leg.ContinuesAsVessel = continues;
            }

            // 4. Roots: no run-predecessor and no branch-parent.
            int merges = 0;
            foreach (var leg in structure.LegsById.Values)
            {
                if (leg.BranchParentIds.Count > 1)
                    merges++;
                if (leg.SequencePrevId == null && leg.BranchParentIds.Count == 0)
                {
                    leg.IsRoot = true;
                    structure.RootLegIds.Add(leg.RecordingId);
                }
            }

            // Deterministic output ordering.
            SortLegIds(structure.RootLegIds, structure);
            foreach (var leg in structure.LegsById.Values)
            {
                SortLegIds(leg.BranchChildIds, structure);
                SortLegIds(leg.BranchParentIds, structure);
            }

            if (!SuppressLogging)
                ParsekLog.Verbose("Mission",
                    $"BuildMissionStructure: tree={structure.TreeId ?? "<null>"} " +
                    $"legs={structure.LegsById.Count} debrisExcluded={debrisExcluded} " +
                    $"sequenceEdges={sequenceEdges} branchEdges={branchEdges} " +
                    $"merges={merges} roots={structure.RootLegIds.Count}");
            return structure;
        }

        // Fills a leg's controller/crew composition from the recording. Controllers are
        // classified by ControllerInfo.type (KerbalEVA contributes nothing here - an EVA
        // kerbal leg is labeled by EvaCrewName, not a controller count). Crew is the sum of
        // the per-trait StartCrew manifest. Both are null-safe (legacy / uncrewed recordings).
        private static void PopulateComposition(MissionStructure structure, MissionLeg leg, Recording rec)
        {
            if (rec.Controllers != null)
            {
                for (int i = 0; i < rec.Controllers.Count; i++)
                {
                    string t = rec.Controllers[i].type;
                    if (t == "CrewedPod") leg.PodCount++;
                    else if (t == "ProbeCore") leg.ProbeCount++;
                    else if (t == "ExternalSeat") leg.SeatCount++;
                    // "KerbalEVA": the leg IS an EVA kerbal (EvaCrewName set); no command count.
                }
            }
            if (rec.StartCrew != null)
            {
                foreach (var kv in rec.StartCrew)
                    leg.CrewCount += kv.Value;
            }
            // Crew NAMES: CrewEndStates is keyed by kerbal name (the roster aboard this leg);
            // the per-name value is its end state, which we do not need here. Sorted for a
            // deterministic roster order.
            if (rec.CrewEndStates != null && rec.CrewEndStates.Count > 0)
            {
                foreach (var name in rec.CrewEndStates.Keys)
                    if (!string.IsNullOrEmpty(name))
                        AddWhoSatIn(structure, leg, rec, name);
                leg.CrewNames.Sort(System.StringComparer.Ordinal);
            }
            // Many recordings carry no per-trait StartCrew manifest but DO carry the named
            // CrewEndStates roster, so fall back to the name count for the crew total (otherwise
            // a crewed pod would show no crew at all). The names remain the authoritative roster.
            if (leg.CrewCount == 0 && leg.CrewNames.Count > 0)
                leg.CrewCount = leg.CrewNames.Count;
        }

        private static void AddWhoSatIn(MissionStructure structure, MissionLeg leg, Recording rec, string owner)
        {
            List<string> fliers = structure.WhoSatIn?.Invoke(rec, owner);
            if (fliers == null || fliers.Count == 0)
            {
                if (!leg.CrewNames.Contains(owner)) leg.CrewNames.Add(owner);
                return;
            }
            foreach (string flier in fliers)
            {
                if (!leg.CrewNames.Contains(flier)) leg.CrewNames.Add(flier);
                if (string.Equals(flier, owner, StringComparison.Ordinal)) continue;
                if (!structure.SeatOwners.TryGetValue(rec.RecordingId, out Dictionary<string, string> owners))
                    structure.SeatOwners[rec.RecordingId] = owners = new Dictionary<string, string>(StringComparer.Ordinal);
                owners[flier] = owner;
            }
        }

        private static int BuildSequenceLinks(MissionStructure structure)
        {
            // Group controlled legs by (ChainId, ChainBranch). A null/empty ChainId
            // is a singleton run with no intra-run links.
            var runs = new Dictionary<string, List<MissionLeg>>();
            foreach (var leg in structure.LegsById.Values)
            {
                if (string.IsNullOrEmpty(leg.ChainId))
                    continue;
                string key = leg.ChainId + "|"
                    + leg.ChainBranch.ToString(CultureInfo.InvariantCulture);
                if (!runs.TryGetValue(key, out var list))
                {
                    list = new List<MissionLeg>();
                    runs[key] = list;
                }
                list.Add(leg);
            }

            int edges = 0;
            foreach (var list in runs.Values)
            {
                if (list.Count < 2)
                    continue;
                list.Sort(CompareLegSequence);
                for (int i = 0; i + 1 < list.Count; i++)
                {
                    list[i].SequenceNextId = list[i + 1].RecordingId;
                    list[i + 1].SequencePrevId = list[i].RecordingId;
                    edges++;
                }
            }
            return edges;
        }

        private static int CompareLegSequence(MissionLeg a, MissionLeg b)
        {
            // Single transitive key: (ChainIndex, StartUT, RecordingId). An unset
            // ChainIndex (-1) sorts after valid ones. Mixing index- and UT-based
            // comparisons in one comparer can violate transitivity and make
            // List.Sort throw, so this collapses to one lexicographic key.
            int ai = a.ChainIndex >= 0 ? a.ChainIndex : int.MaxValue;
            int bi = b.ChainIndex >= 0 ? b.ChainIndex : int.MaxValue;
            int cmp = ai.CompareTo(bi);
            if (cmp != 0)
                return cmp;
            cmp = a.StartUT.CompareTo(b.StartUT);
            if (cmp != 0)
                return cmp;
            return string.CompareOrdinal(a.RecordingId, b.RecordingId);
        }

        // Stable ordering for output collections whose build order follows
        // non-deterministic Dictionary / BranchPoint enumeration. Orders by
        // StartUT then RecordingId so the UI outline and positional assertions
        // are reproducible across loads.
        private static void SortLegIds(List<string> ids, MissionStructure structure)
        {
            if (ids.Count < 2)
                return;
            ids.Sort((x, y) =>
            {
                structure.LegsById.TryGetValue(x, out MissionLeg lx);
                structure.LegsById.TryGetValue(y, out MissionLeg ly);
                double sx = lx != null ? lx.StartUT : 0.0;
                double sy = ly != null ? ly.StartUT : 0.0;
                int cmp = sx.CompareTo(sy);
                if (cmp != 0)
                    return cmp;
                return string.CompareOrdinal(x, y);
            });
        }

        private static int BuildBranchLinks(RecordingTree tree, MissionStructure structure)
        {
            if (tree.BranchPoints == null)
                return 0;

            int edges = 0;
            var controlledParents = new List<MissionLeg>();
            foreach (var bp in tree.BranchPoints)
            {
                if (bp == null)
                    continue;

                controlledParents.Clear();
                if (bp.ParentRecordingIds != null)
                {
                    foreach (var pid in bp.ParentRecordingIds)
                    {
                        if (pid != null && structure.LegsById.TryGetValue(pid, out var pleg))
                        {
                            pleg.EndBranchPointType = bp.Type;
                            pleg.EndCause = bp.SplitCause ?? bp.BreakupCause;
                            controlledParents.Add(pleg);
                        }
                    }
                }

                if (bp.ChildRecordingIds == null)
                    continue;

                // A later segment of a split run continues only through the branch point it
                // ends at; any other branch point's children peel off the run.
                foreach (var pleg in controlledParents)
                {
                    Recording parentRec = null;
                    tree.Recordings?.TryGetValue(pleg.RecordingId, out parentRec);
                    if (!SplitParentLinks.IsFlownPastOnLaterSegment(parentRec, bp))
                        continue;
                    foreach (var cid in bp.ChildRecordingIds)
                        if (cid != null) pleg.NonContinuingChildIds.Add(cid);
                }

                // A kerbal's recording does not end at a placed ground part or a foreign
                // inventory transfer: the child is another vessel, never the kerbal going on.
                // Without this the first such child (child[0], so IsBranchContinuation) became
                // the kerbal's through-line, and its own end (a placed part Landed seconds
                // later) read as the kerbal's end (a Mission Rewatch ended there).
                if (IsMidRecordingOffshoot(bp.Type))
                {
                    foreach (var pleg in controlledParents)
                        foreach (var cid in bp.ChildRecordingIds)
                            if (cid != null) pleg.NonContinuingChildIds.Add(cid);
                }

                // The recorder lists the CONTINUING vessel first in ChildRecordingIds (the
                // active vessel a split follows, or the single merged child of a Dock/Board),
                // so mark it as the branch continuation. ContinuationSuccessor consults this
                // only among children that already pass its non-anchored / non-EVA filter, so
                // flagging an anchored peel that happens to be child[0] (a decouple BP with a
                // single anchored child) is harmless.
                if (bp.ChildRecordingIds.Count > 0
                    && bp.ChildRecordingIds[0] != null
                    && structure.LegsById.TryGetValue(bp.ChildRecordingIds[0], out var contLeg))
                {
                    contLeg.IsBranchContinuation = true;
                }

                foreach (var cid in bp.ChildRecordingIds)
                {
                    // Debris children (twigs) and foreign/missing ids are not legs.
                    if (cid == null || !structure.LegsById.TryGetValue(cid, out var cleg))
                        continue;
                    cleg.OriginBranchPointType = bp.Type;
                    cleg.OriginCause = bp.SplitCause ?? bp.BreakupCause;

                    foreach (var pleg in controlledParents)
                    {
                        if (!pleg.BranchChildIds.Contains(cid))
                            pleg.BranchChildIds.Add(cid);
                        if (!cleg.BranchParentIds.Contains(pleg.RecordingId))
                            cleg.BranchParentIds.Add(pleg.RecordingId);
                        edges++;
                    }
                }
            }
            return edges;
        }

        /// <summary>
        /// A branch point whose parent recording goes on past it (BranchPoint.cs): its
        /// children are never the parent's continuation.
        /// </summary>
        internal static bool IsMidRecordingOffshoot(BranchPointType type)
            => type == BranchPointType.GroundPartPlaced || type == BranchPointType.InventoryTransfer;
    }
}
