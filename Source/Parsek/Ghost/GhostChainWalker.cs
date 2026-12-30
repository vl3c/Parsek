using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Walks all committed recording trees to compute ghost chains — the set of
    /// pre-existing vessels claimed by ghosting-trigger interactions. Pure static
    /// methods, fully testable without Unity/KSP.
    /// </summary>
    internal static class GhostChainWalker
    {
        private const string Tag = "ChainWalker";

        /// <summary>
        /// The UT arm of the on-load ghost-chain filter: a chain is ghosted only
        /// while its tip spawn is still in the future. At or after the spawn UT the
        /// real vessel exists already, so ghosting it would double it.
        /// Called by ParsekFlight.FilterAndGhostChains; the terminated-chain arm
        /// stays at the call site because it logs its own reason.
        /// </summary>
        internal static bool ShouldGhostChainAtUT(GhostChain chain, double currentUT)
        {
            if (chain == null) return false;
            return currentUT < chain.SpawnUT;
        }

        /// <summary>
        /// Scans all committed trees and builds ghost chains for every pre-existing
        /// vessel claimed by a ghosting-trigger interaction, reading the live scenario's
        /// supersede rows (<see cref="ParsekScenario.RecordingSupersedes"/>) for the claim
        /// scan and the walk. Returns dict of vessel PID -> GhostChain.
        /// </summary>
        internal static Dictionary<uint, GhostChain> ComputeAllGhostChains(
            List<RecordingTree> committedTrees, double rewindUT)
            => ComputeAllGhostChains(committedTrees, rewindUT, CurrentSupersedes());

        /// <summary>
        /// Explicit-rows overload. <paramref name="supersedes"/> are the Re-Fly supersede
        /// rows: a claim made by a recording a row hides from playback is dropped
        /// (<see cref="BuildSupersededClaimantMap"/>), and the tip walk follows the rows
        /// (<see cref="WalkToLeaf"/>). Null or empty reads the trees as they are.
        /// </summary>
        internal static Dictionary<uint, GhostChain> ComputeAllGhostChains(
            List<RecordingTree> committedTrees, double rewindUT,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var ic = CultureInfo.InvariantCulture;

            if (committedTrees == null || committedTrees.Count == 0)
            {
                ParsekLog.VerboseOnChange(Tag,
                    identity: "claims-summary",
                    stateKey: "no-trees",
                    message: "No committed trees — returning empty chain map");
                return new Dictionary<uint, GhostChain>();
            }

            // Step 1: Collect claims per vessel PID
            var claimsByPid = new Dictionary<uint, List<ChainLink>>();

            // Step 2: Scan BranchPoints for claiming events
            int skippedTerminated = 0;
            int skippedSessionSuppressed = 0;
            int skippedSuperseded = 0;
            Dictionary<string, string> supersededClaimants = BuildSupersededClaimantMap(supersedes);
            for (int t = 0; t < committedTrees.Count; t++)
            {
                var tree = committedTrees[t];

                // #174: Skip trees where all leaf recordings are terminated — no ghost
                // can ever be produced from a fully-terminated tree.
                if (IsTreeFullyTerminated(tree))
                {
                    skippedTerminated++;
                    continue;
                }

                ScanBranchPointClaims(tree, claimsByPid, supersededClaimants,
                    ref skippedSessionSuppressed, ref skippedSuperseded);
                ScanBackgroundEventClaims(tree, claimsByPid, supersededClaimants,
                    ref skippedSessionSuppressed, ref skippedSuperseded);
            }

            if (skippedTerminated > 0)
            {
                ParsekLog.VerboseOnChange(Tag,
                    identity: "skipped-terminated",
                    stateKey: skippedTerminated.ToString(ic),
                    message: string.Format(ic,
                        "Skipped {0} fully-terminated tree(s)", skippedTerminated));
            }

            // Phase 7 of Rewind-to-Staging (design §3.3): during an active re-fly
            // session, recordings in the SessionSuppressedSubtree must not claim
            // chain tips — the stripped siblings from the RP are no longer in
            // ERS from the walker's perspective.
            if (skippedSessionSuppressed > 0)
            {
                ParsekLog.VerboseOnChange(Tag,
                    identity: "skipped-session-suppressed",
                    stateKey: skippedSessionSuppressed.ToString(ic),
                    message: string.Format(ic,
                        "Skipped {0} claim(s) from session-suppressed recording(s)",
                        skippedSessionSuppressed));
            }

            // A claim by a recording a Re-Fly superseded: that recording no longer plays.
            if (skippedSuperseded > 0)
            {
                ParsekLog.VerboseOnChange(Tag,
                    identity: "skipped-superseded",
                    stateKey: skippedSuperseded.ToString(ic),
                    message: string.Format(ic,
                        "Skipped {0} claim(s) from superseded recording(s)", skippedSuperseded));
            }

            if (claimsByPid.Count == 0)
            {
                ParsekLog.VerboseOnChange(Tag,
                    identity: "claims-summary",
                    stateKey: string.Format(ic, "no-claims|{0}", committedTrees.Count),
                    message: string.Format(ic,
                        "No claims found in {0} committed trees", committedTrees.Count));
                return new Dictionary<uint, GhostChain>();
            }

            ParsekLog.VerboseOnChange(Tag,
                identity: "claims-summary",
                stateKey: string.Format(ic, "found|{0}|{1}",
                    claimsByPid.Count, committedTrees.Count),
                message: string.Format(ic, "Found claims for {0} vessel(s) across {1} committed trees",
                    claimsByPid.Count, committedTrees.Count));

            // Step 4: Build chains from sorted claims
            var chains = new Dictionary<uint, GhostChain>();
            foreach (var kvp in claimsByPid)
            {
                uint pid = kvp.Key;
                var links = new List<ChainLink>(kvp.Value);
                links.Sort(CompareChainLinks);
                if (links.Count == 0)
                    continue;

                // #976-class: claims for one baked pid may come from two distinct launches of the
                // same craft (different trees, different launch guids). Pooling them into one chain
                // lets a relaunch's later claim reclassify a prior launch's tip recording as an
                // intermediate link (suppressing its spawn). Keep only the links of the LATEST launch
                // (the launch of the last/tip-most link); a conclusive guid mismatch drops the stale
                // launch's links, which then simply spawn normally instead of being suppressed. When
                // all links share a launch (or the guid is unknown) nothing is dropped (unchanged).
                // Guids joined by an identity link row (a spawned or resumed vessel docked under
                // its live guid while its recordings keep the original) are one vessel, not two.
                string launchGuid = links[links.Count - 1].recordedVesselGuid;
                int droppedStaleLaunchLinks = links.RemoveAll(
                    l => VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(l.recordedVesselGuid, launchGuid));
                if (droppedStaleLaunchLinks > 0)
                    ParsekLog.VerboseOnChange(Tag,
                        identity: string.Format(ic, "launch-split|{0}", pid),
                        stateKey: string.Format(ic, "{0}|{1}", droppedStaleLaunchLinks, launchGuid ?? "null"),
                        message: string.Format(ic,
                            "Vessel PID={0} claimed by {1} distinct launch(es); kept latest launch={2}, " +
                            "dropped {3} stale-launch claim(s) so a relaunch does not suppress a prior launch",
                            pid, "multiple", launchGuid ?? "(none)", droppedStaleLaunchLinks));
                if (links.Count == 0)
                    continue;

                var chain = new GhostChain
                {
                    OriginalVesselPid = pid,
                    LaunchGuid = launchGuid,
                    GhostStartUT = links[0].ut
                };
                chain.Links.AddRange(links);
                chain.AddClaimedVessel(pid, launchGuid, links[0].ut);

                chains[pid] = chain;
            }

            // Step 5 + 6: Find chain tips and cross-tree linking
            ResolveTipsAndCrossTreeLinks(chains, committedTrees, supersedes);

            // Step 7: Set IsTerminated and log each chain
            foreach (var kvp in chains)
            {
                var chain = kvp.Value;
                ResolveTermination(chain, committedTrees);

                ParsekLog.VerboseOnChange(Tag,
                    identity: string.Format(ic, "chain|{0}", chain.OriginalVesselPid),
                    stateKey: string.Format(ic, "{0}|{1}|{2:F1}|{3}",
                        chain.Links.Count,
                        chain.TipRecordingId ?? "null", chain.SpawnUT, chain.IsTerminated),
                    message: string.Format(ic,
                        "Chain built: vessel={0} links={1} tip={2} spawnUT={3:F1} terminated={4}",
                        chain.OriginalVesselPid, chain.Links.Count,
                        chain.TipRecordingId ?? "null", chain.SpawnUT, chain.IsTerminated));
            }

            return chains;
        }

        /// <summary>
        /// Returns true if the given recording is an intermediate chain link
        /// (not the final tip) — its spawn should be suppressed.
        /// </summary>
        internal static bool IsIntermediateChainLink(
            Dictionary<uint, GhostChain> chains, Recording rec)
        {
            return FindIntermediateLinkChain(chains, rec) != null;
        }

        /// <summary>
        /// The chain for which the given recording is an intermediate link (its spawn is
        /// suppressed because a later claim continues the vessel), or null. Same test as
        /// <see cref="IsIntermediateChainLink"/>; callers that need the chain's claims use this.
        /// </summary>
        internal static GhostChain FindIntermediateLinkChain(
            Dictionary<uint, GhostChain> chains, Recording rec)
        {
            if (chains == null || chains.Count == 0 || rec == null)
                return null;

            // Check if rec's RecordingId matches any non-final link in any chain
            foreach (var kvp in chains)
            {
                var chain = kvp.Value;
                for (int i = 0; i < chain.Links.Count; i++)
                {
                    if (chain.Links[i].recordingId == rec.RecordingId)
                    {
                        // If this is the last link AND it is the tip, not intermediate
                        if (i == chain.Links.Count - 1 && chain.TipRecordingId == rec.RecordingId)
                            return null;

                        return chain;
                    }
                }

                // Check if rec's VesselPersistentId matches a chain's OriginalVesselPid
                // and the chain's SpawnUT > rec.EndUT (a later recording extends through this vessel).
                // #976-class: the chain's OriginalVesselPid is the craft-baked pid; require the chain
                // to be the SAME launch as rec (its LaunchGuid), so a relaunch's chain does not
                // suppress a prior launch's recording. Null/unknown guid falls back to pid-only.
                // A link row joins a resumed spawned vessel's recording (original guid) to the
                // live guid a later dock stamped on the claim.
                if (rec.VesselPersistentId != 0
                    && rec.VesselPersistentId == chain.OriginalVesselPid
                    && chain.SpawnUT > rec.EndUT
                    && chain.TipRecordingId != rec.RecordingId
                    && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(chain.LaunchGuid, rec.RecordedVesselGuid))
                    return chain;
            }

            return null;
        }

        /// <summary>
        /// Finds the ghost chain that claims the given vessel PID.
        /// Returns null if not claimed.
        /// </summary>
        internal static GhostChain FindChainForVessel(
            Dictionary<uint, GhostChain> chains, uint vesselPid)
        {
            if (chains == null)
                return null;

            GhostChain chain;
            if (chains.TryGetValue(vesselPid, out chain))
                return chain;

            return null;
        }

        // The chains of the live game, walked once for each state of what the walk reads: the committed list, the
        // supersede rows and the Re-Fly session. Lifetime: scripts/arch/lifetimes.toml.
        private static Dictionary<uint, GhostChain> liveChains;
        private static (int store, int trees, int supersedes) liveChainsVersion;
        private static object liveChainsScenario;
        private static object liveChainsMarker;

        /// <summary>
        /// The ghost chain of the live game that holds <paramref name="rec"/>'s ship past its end for a later flight
        /// (<see cref="FindIntermediateLinkChain"/>), or null. Asked for every map vessel on every refresh, so the walk
        /// over all the trees is kept until something it reads changes. Read only.
        /// </summary>
        internal static GhostChain LiveChainHoldingTheEndOf(Recording rec)
        {
            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            if (rec == null || trees == null || trees.Count == 0)
                return null;
            ParsekScenario scenario = ParsekScenario.Instance;
            ReFlySessionMarker marker = SessionSuppressionState.ActiveMarker;
            var version = (RecordingStore.StateVersion, trees.Count,
                object.ReferenceEquals(null, scenario) ? 0 : scenario.SupersedeStateVersion);
            if (liveChains == null || liveChainsVersion != version
                || !object.ReferenceEquals(liveChainsScenario, scenario) || !object.ReferenceEquals(liveChainsMarker, marker))
            {
                // The scenes' own walks log what they find.
                using (ParsekLog.SuppressScope())
                    liveChains = ComputeAllGhostChains(trees, 0.0);
                liveChainsVersion = version;
                liveChainsScenario = scenario;
                liveChainsMarker = marker;
            }
            return FindIntermediateLinkChain(liveChains, rec);
        }

        #region Private Helpers

        // The live scenario's supersede rows, or null outside a scene with a scenario.
        // ReferenceEquals skips Unity's Object == null override (a plain-CLR test fixture
        // has no Unity lifecycle).
        private static IReadOnlyList<RecordingSupersedeRelation> CurrentSupersedes()
        {
            ParsekScenario scenario = ParsekScenario.Instance;
            return object.ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
        }

        /// <summary>
        /// Old recording id -> new recording id for every supersede row that hides its old
        /// recording from playback (<see cref="EffectiveState.IsHidingSupersedeRow"/>; the
        /// first such row per old id, named in the skip line). A claim whose
        /// claiming recording is a key here is dropped: that recording no longer plays, so
        /// its dock or undock no longer happens and the other vessel is not held back for
        /// it. Rows are keyed by recording id, so a row on a recording of another tree, or
        /// one with no new id, never matches a claimant it does not hide.
        /// </summary>
        internal static Dictionary<string, string> BuildSupersededClaimantMap(
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var map = new Dictionary<string, string>(System.StringComparer.Ordinal);
            if (supersedes == null)
                return map;
            for (int i = 0; i < supersedes.Count; i++)
            {
                RecordingSupersedeRelation rel = supersedes[i];
                if (EffectiveState.IsHidingSupersedeRow(rel) && !map.ContainsKey(rel.OldRecordingId))
                    map[rel.OldRecordingId] = rel.NewRecordingId;
            }
            return map;
        }

        /// <summary>
        /// True when <paramref name="claimingRecordingId"/> is superseded (a key of
        /// <paramref name="supersededClaimants"/>); logs the dropped claim once per change.
        /// </summary>
        private static bool SkipSupersededClaim(
            Dictionary<string, string> supersededClaimants, string claimingRecordingId,
            uint pid, string treeId, string via, string identitySuffix)
        {
            string newId;
            if (supersededClaimants == null || supersededClaimants.Count == 0
                || claimingRecordingId == null
                || !supersededClaimants.TryGetValue(claimingRecordingId, out newId))
                return false;

            var ic = CultureInfo.InvariantCulture;
            ParsekLog.VerboseOnChange(Tag,
                identity: string.Format(ic, "claim-superseded|{0}|{1}|{2}", pid, treeId, identitySuffix),
                stateKey: string.Format(ic, "{0}|{1}", claimingRecordingId, newId),
                message: string.Format(ic,
                    "Claim skipped: vessel PID={0} tree={1} via {2} rec={3} superseded by {4} - " +
                    "the claiming recording no longer plays",
                    pid, treeId, via, claimingRecordingId, newId));
            return true;
        }

        /// <summary>
        /// Scans a tree's BranchPoints for claiming events (Dock, Board, Undock, EVA, JointBreak)
        /// with a non-zero TargetVesselPersistentId.
        /// </summary>
        private static void ScanBranchPointClaims(
            RecordingTree tree, Dictionary<uint, List<ChainLink>> claimsByPid,
            Dictionary<string, string> supersededClaimants,
            ref int skippedSessionSuppressed, ref int skippedSuperseded)
        {
            var ic = CultureInfo.InvariantCulture;

            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                var bp = tree.BranchPoints[i];

                if (!GhostingTriggerClassifier.IsClaimingBranchPoint(bp.Type))
                    continue;

                if (bp.TargetVesselPersistentId == 0)
                    continue;

                // Determine interaction type and claiming recording
                string interactionType;
                string claimingRecordingId;

                if (bp.Type == BranchPointType.Dock || bp.Type == BranchPointType.Board)
                {
                    interactionType = "MERGE";
                    claimingRecordingId = bp.ParentRecordingIds.Count > 0
                        ? bp.ParentRecordingIds[0] : null;
                }
                else
                {
                    // Undock, EVA, JointBreak
                    interactionType = "SPLIT";
                    claimingRecordingId = bp.ChildRecordingIds.Count > 0
                        ? bp.ChildRecordingIds[0] : null;
                }

                if (claimingRecordingId == null)
                {
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "BranchPoint {0} has no {1} recording IDs — skipping claim for PID={2}",
                            bp.Id, interactionType == "MERGE" ? "parent" : "child",
                            bp.TargetVesselPersistentId));
                    continue;
                }

                // Phase 7 of Rewind-to-Staging (design §3.3): the claiming
                // recording sits in the stripped sibling subtree during an
                // active re-fly. Skip the claim so the walker doesn't pin a
                // chain tip on a recording that's not playing.
                if (SessionSuppressionState.IsSuppressed(claimingRecordingId))
                {
                    skippedSessionSuppressed++;
                    continue;
                }

                uint pid = bp.TargetVesselPersistentId;

                if (SkipSupersededClaim(supersededClaimants, claimingRecordingId, pid, tree.Id,
                        string.Format(ic, "{0} bp={1}", interactionType, bp.Id), bp.Id))
                {
                    skippedSuperseded++;
                    continue;
                }

                var link = new ChainLink
                {
                    recordingId = claimingRecordingId,
                    treeId = tree.Id,
                    branchPointId = bp.Id,
                    ut = bp.UT,
                    interactionType = interactionType,
                    claimedVesselPid = pid,
                    // The launch the claim pertains to, so two launches of the same craft
                    // (same baked pid, different trees) do not pool into one chain: the
                    // branch point's stamped partner guid first (the only source when the
                    // claimer absorbed the partner), else the pid's guid in the claiming tree.
                    recordedVesselGuid = MissionCrossTreeDock.ResolveClaimLaunchGuid(
                        tree, pid, bp.TargetVesselGuid)
                };

                // Diagnosability for pid-only chains (design-dock-event-graph.md Q3):
                // a claim with no stamped partner guid whose pid resolves no launch guid in
                // the claiming tree can never be guid-dropped downstream (#976 gate needs a
                // guid on at least one side), so a craft-baked pid collision would pool into
                // this chain silently. Leave evidence once per claim.
                if (link.recordedVesselGuid == null)
                    ParsekLog.VerboseOnChange(Tag,
                        identity: string.Format(ic, "claim-noguid|{0}|{1}|{2}", pid, tree.Id, bp.Id),
                        stateKey: "noguid",
                        message: string.Format(ic,
                            "Claim PID={0} tree={1} bp={2} resolved no launch guid; chain is pid-only",
                            pid, tree.Id, bp.Id));

                List<ChainLink> list;
                if (!claimsByPid.TryGetValue(pid, out list))
                {
                    list = new List<ChainLink>();
                    claimsByPid[pid] = list;
                }
                list.Add(link);

                ParsekLog.VerboseOnChange(Tag,
                    identity: string.Format(ic, "claim|{0}|{1}|{2}", pid, tree.Id, bp.Id),
                    stateKey: string.Format(ic, "{0}|{1:F1}", interactionType, bp.UT),
                    message: string.Format(ic,
                        "Vessel PID={0} claimed by tree={1} via {2} at UT={3:F1}",
                        pid, tree.Id, interactionType, bp.UT));
            }
        }

        /// <summary>
        /// Scans a tree's recordings for background vessel recordings that contain
        /// ghosting-trigger events (<see cref="GhostingTriggerClassifier.ChangesTheVessel"/>). A recording is a "background vessel" recording
        /// if its VesselPersistentId differs from the tree's root lineage vessel PID.
        /// </summary>
        private static void ScanBackgroundEventClaims(
            RecordingTree tree, Dictionary<uint, List<ChainLink>> claimsByPid,
            Dictionary<string, string> supersededClaimants,
            ref int skippedSessionSuppressed, ref int skippedSuperseded)
        {
            var ic = CultureInfo.InvariantCulture;

            // Find root lineage vessel PIDs by tracing from the root recording
            var rootLineagePids = GetRootLineageVesselPids(tree);
            int ownLineageWithTriggers = 0;

            foreach (var kvp in tree.Recordings)
            {
                var rec = kvp.Value;
                if (rec.VesselPersistentId == 0)
                    continue;

                // Skip recordings that belong to the tree's own lineage: a vessel the tree
                // made is never claimed by its own tree, however its recording ends.
                if (rootLineagePids.Contains(rec.VesselPersistentId))
                {
                    if (GhostingTriggerClassifier.ChangesTheVessel(rec))
                        ownLineageWithTriggers++;
                    continue;
                }

                if (!GhostingTriggerClassifier.ChangesTheVessel(rec))
                    continue;

                // Phase 7 of Rewind-to-Staging (design §3.3): suppress claims
                // from recordings inside the active session's closure so the
                // stripped siblings cannot reclaim a chain tip.
                if (SessionSuppressionState.IsSuppressed(rec.RecordingId))
                {
                    skippedSessionSuppressed++;
                    continue;
                }

                if (SkipSupersededClaim(supersededClaimants, rec.RecordingId, rec.VesselPersistentId,
                        tree.Id, "BACKGROUND_EVENT", "bg|" + rec.RecordingId))
                {
                    skippedSuperseded++;
                    continue;
                }

                var link = new ChainLink
                {
                    recordingId = rec.RecordingId,
                    treeId = tree.Id,
                    branchPointId = null,
                    ut = rec.StartUT,
                    interactionType = "BACKGROUND_EVENT",
                    claimedVesselPid = rec.VesselPersistentId,
                    recordedVesselGuid = rec.RecordedVesselGuid
                };

                uint pid = rec.VesselPersistentId;
                List<ChainLink> list;
                if (!claimsByPid.TryGetValue(pid, out list))
                {
                    list = new List<ChainLink>();
                    claimsByPid[pid] = list;
                }
                list.Add(link);

                ParsekLog.VerboseOnChange(Tag,
                    identity: string.Format(ic, "claim-bg|{0}|{1}|{2}",
                        pid, tree.Id, rec.RecordingId),
                    stateKey: string.Format(ic, "{0:F1}", rec.StartUT),
                    message: string.Format(ic,
                        "Vessel PID={0} claimed by tree={1} via BACKGROUND_EVENT at UT={2:F1}",
                        pid, tree.Id, rec.StartUT));
            }

            if (ownLineageWithTriggers > 0)
                ParsekLog.VerboseOnChange(Tag,
                    identity: string.Format(ic, "bg-own-lineage|{0}", tree.Id),
                    stateKey: string.Format(ic, "{0}|{1}", ownLineageWithTriggers, rootLineagePids.Count),
                    message: string.Format(ic,
                        "Background-event scan: tree={0} left {1} recording(s) of its own vessels unclaimed " +
                        "(lineage pids={2}); a tree never claims a vessel it made",
                        tree.Id, ownLineageWithTriggers, rootLineagePids.Count));
        }

        /// <summary>
        /// Collects the set of VesselPersistentIds for recordings in the tree's root
        /// lineage: every vessel the tree itself made, traced from the root recording through
        /// every branch point a lineage recording is a parent of (its ChildBranchPointId and
        /// the separations it flew past, <see cref="IsLineageBranchFromParent"/>) and through
        /// optimizer chain links. Any recording with a VesselPersistentId NOT in this set is a
        /// background recording of a vessel that existed before the tree.
        /// </summary>
        internal static HashSet<uint> GetRootLineageVesselPids(RecordingTree tree)
        {
            var pids = new HashSet<uint>();

            if (tree != null
                && !string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording rootRec))
            {
                Dictionary<string, List<BranchPoint>> bpsByParent = IndexBranchPointsByParent(tree);
                TraceLineagePids(tree, rootRec, pids, new HashSet<string>(), bpsByParent);
            }

            return pids;
        }

        /// <summary>
        /// Pure: true when a child of <paramref name="bp"/> is a vessel the tree made from its
        /// parent, so the walk from a lineage parent takes it into the lineage. Every branch
        /// type counts except <see cref="BranchPointType.InventoryTransfer"/>, whose child is a
        /// FOREIGN vessel that joined the tree as a background member and is claimed through
        /// its own transfer event (design section 12.6). A separation the parent flew past
        /// (a parentContinues decouple or breakup, a ground part a kerbal placed) is not its
        /// parent's ChildBranchPointId once a later branch point sets that link, but its
        /// children are still the tree's own vessels (todo TREE-CLAIMS-OWN-PROBE-RESPAWN-WRONG-ORBIT:
        /// the Laythe probe decoupled before the carrier's later switch branch was claimed by
        /// its own tree and despawned).
        /// </summary>
        internal static bool IsLineageBranchFromParent(BranchPoint bp)
        {
            return bp != null && bp.Type != BranchPointType.InventoryTransfer;
        }

        /// <summary>Parent recording id -> the branch points naming it as a parent, in tree order.</summary>
        private static Dictionary<string, List<BranchPoint>> IndexBranchPointsByParent(RecordingTree tree)
        {
            var map = new Dictionary<string, List<BranchPoint>>(System.StringComparer.Ordinal);
            if (tree?.BranchPoints == null)
                return map;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp?.ParentRecordingIds == null)
                    continue;
                for (int p = 0; p < bp.ParentRecordingIds.Count; p++)
                {
                    string parentId = bp.ParentRecordingIds[p];
                    if (string.IsNullOrEmpty(parentId))
                        continue;
                    List<BranchPoint> list;
                    if (!map.TryGetValue(parentId, out list))
                    {
                        list = new List<BranchPoint>();
                        map[parentId] = list;
                    }
                    list.Add(bp);
                }
            }
            return map;
        }

        /// <summary>
        /// Recursively traces from a recording through its ChildBranchPointId and every other
        /// lineage branch point it is a parent of, collecting all VesselPersistentIds in the
        /// lineage. Tracks visited recording IDs to avoid infinite loops.
        /// </summary>
        private static void TraceLineagePids(
            RecordingTree tree, Recording rec,
            HashSet<uint> pids, HashSet<string> visited,
            Dictionary<string, List<BranchPoint>> bpsByParent)
        {
            if (rec == null || visited.Contains(rec.RecordingId))
                return;

            visited.Add(rec.RecordingId);

            if (rec.VesselPersistentId != 0)
                pids.Add(rec.VesselPersistentId);

            // Follow ChildBranchPointId to find child recordings
            if (rec.ChildBranchPointId != null)
            {
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    if (tree.BranchPoints[i].Id == rec.ChildBranchPointId)
                    {
                        var bp = tree.BranchPoints[i];
                        for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                        {
                            if (tree.Recordings.TryGetValue(bp.ChildRecordingIds[c], out Recording childRec))
                                TraceLineagePids(tree, childRec, pids, visited, bpsByParent);
                        }
                        break;
                    }
                }
            }

            // Follow every other branch point this recording is a parent of: a separation it
            // flew past (parentContinues) keeps its children in the tree's own lineage even
            // after a later branch point took the ChildBranchPointId link.
            List<BranchPoint> parentOf;
            if (bpsByParent != null && rec.RecordingId != null
                && bpsByParent.TryGetValue(rec.RecordingId, out parentOf))
            {
                for (int b = 0; b < parentOf.Count; b++)
                {
                    BranchPoint bp = parentOf[b];
                    if (!IsLineageBranchFromParent(bp) || bp.ChildRecordingIds == null)
                        continue;
                    for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                    {
                        string childId = bp.ChildRecordingIds[c];
                        if (childId != null
                            && tree.Recordings.TryGetValue(childId, out Recording childRec))
                            TraceLineagePids(tree, childRec, pids, visited, bpsByParent);
                    }
                }
            }

            // Follow chain links: optimizer splits create chain-linked segments
            // where ChildBranchPointId moves to the last segment. Trace through
            // the next chain member to reach the segment that carries the BP.
            if (!string.IsNullOrEmpty(rec.ChainId))
            {
                int nextIdx = RecordingChainQueries.NextChainIndexAfter(rec, tree.Recordings);
                foreach (var kvp in tree.Recordings)
                {
                    if (kvp.Value.ChainId == rec.ChainId
                        && kvp.Value.ChainIndex == nextIdx
                        && kvp.Value.ChainBranch == rec.ChainBranch)
                    {
                        TraceLineagePids(tree, kvp.Value, pids, visited, bpsByParent);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// For each chain, finds the tip recording by walking from the last link's recording
        /// to its leaf. Also performs cross-tree PID-based linking: if the tip recording's
        /// VesselPersistentId is claimed by another chain, merges the chains.
        /// </summary>
        private static void ResolveTipsAndCrossTreeLinks(
            Dictionary<uint, GhostChain> chains, List<RecordingTree> committedTrees,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            // First pass: resolve tip for each chain
            foreach (var kvp in chains)
            {
                var chain = kvp.Value;
                ResolveChainTip(chain, committedTrees, supersedes);
            }

            // Second pass: cross-tree linking and merge
            MergeCrossTreeLinks(chains, committedTrees);
        }

        /// <summary>
        /// Cross-tree linking: if a chain's tip recording has a VesselPersistentId that
        /// matches another chain's OriginalVesselPid, merges the second chain's links into
        /// the first. Removes absorbed chains from the dictionary.
        /// </summary>
        private static void MergeCrossTreeLinks(
            Dictionary<uint, GhostChain> chains, List<RecordingTree> committedTrees)
        {
            var ic = CultureInfo.InvariantCulture;
            var visited = new HashSet<uint>();
            var pidsToMerge = new List<uint>();

            foreach (var kvp in chains)
            {
                uint originPid = kvp.Key;
                var chain = kvp.Value;

                if (visited.Contains(originPid))
                    continue;
                visited.Add(originPid);

                // Walk cross-tree links
                var current = chain;
                var chainVisited = new HashSet<uint>();
                chainVisited.Add(originPid);
                uint lastMergedPid = 0;

                while (current.TipRecordingId != null)
                {
                    // Find tip recording's VesselPersistentId
                    uint tipVesselPid = FindRecordingVesselPid(
                        current.TipRecordingId, current.TipTreeId, committedTrees);

                    if (tipVesselPid == 0 || tipVesselPid == originPid)
                        break;

                    if (IsMergedChainOwnTipExit(lastMergedPid, tipVesselPid))
                    {
                        // The chain just folded in ends on its own vessel: there is nothing
                        // further to link, so this is the walk's normal end, not a cycle.
                        ParsekLog.VerboseOnChange(Tag,
                            identity: string.Format(ic,
                                "cross-tree-own-tip|{0}|{1}", originPid, tipVesselPid),
                            stateKey: current.TipRecordingId,
                            message: string.Format(ic,
                                "Cross-tree link walk ended: vessel={0} merged chain for vessel={1} " +
                                "ends on its own vessel (tip={2})",
                                originPid, tipVesselPid, current.TipRecordingId));
                        break;
                    }

                    // Check if the tip vessel PID is claimed by another chain
                    GhostChain linkedChain;
                    if (!chains.TryGetValue(tipVesselPid, out linkedChain))
                        break;

                    // The pid is craft-baked: the linked chain may claim a DIFFERENT launch of
                    // the same craft that reused the tip vessel's pid (an absorbed partner frees
                    // its pid while its parts still fly). Merge only when the linked chain's
                    // launch and the tip recording's launch do not conclusively differ (identity
                    // link rows join a re-keyed vessel's guids); an unknown guid on either side
                    // keeps the pid-only merge.
                    string tipGuid = FindRecording(
                        current.TipRecordingId, current.TipTreeId, committedTrees)?.RecordedVesselGuid;
                    if (VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(linkedChain.LaunchGuid, tipGuid))
                    {
                        ParsekLog.VerboseOnChange(Tag,
                            identity: string.Format(ic,
                                "cross-tree-refused|{0}|{1}", originPid, tipVesselPid),
                            stateKey: string.Format(ic, "{0}|{1}|{2}",
                                current.TipRecordingId, tipGuid, linkedChain.LaunchGuid),
                            message: string.Format(ic,
                                "Cross-tree link refused: vessel={0} tip={1} (pid={2} launch={3}) " +
                                "is a different launch than the chain claiming pid={2} (launch={4}); " +
                                "not merging, chains stay separate",
                                originPid, current.TipRecordingId, tipVesselPid,
                                tipGuid, linkedChain.LaunchGuid));
                        break;
                    }

                    if (chainVisited.Contains(tipVesselPid))
                    {
                        ParsekLog.Warn(Tag,
                            string.Format(ic,
                                "Cross-tree link cycle detected: vessel={0} already visited — breaking",
                                tipVesselPid));
                        break;
                    }

                    chainVisited.Add(tipVesselPid);
                    visited.Add(tipVesselPid);

                    // Merge linked chain's links into the current chain
                    for (int i = 0; i < linkedChain.Links.Count; i++)
                        chain.Links.Add(linkedChain.Links[i]);

                    // The folded chain's vessels are still claimed: the merged tip ends them
                    // too, so the chain holds every one of them back, not only its own key.
                    for (int i = 0; i < linkedChain.ClaimedVessels.Count; i++)
                        chain.AddClaimedVessel(
                            linkedChain.ClaimedVessels[i].Pid,
                            linkedChain.ClaimedVessels[i].LaunchGuid,
                            linkedChain.ClaimedVessels[i].FirstClaimUT);

                    // Re-sort after merge
                    chain.Links.Sort(CompareChainLinks);

                    // Update tip from merged chain
                    chain.TipRecordingId = linkedChain.TipRecordingId;
                    chain.TipTreeId = linkedChain.TipTreeId;
                    chain.SpawnUT = linkedChain.SpawnUT;

                    pidsToMerge.Add(tipVesselPid);
                    lastMergedPid = tipVesselPid;

                    ParsekLog.VerboseOnChange(Tag,
                        identity: string.Format(ic,
                            "cross-tree-link|{0}|{1}", originPid, tipVesselPid),
                        stateKey: chain.TipRecordingId ?? "null",
                        message: string.Format(ic,
                            "Cross-tree link: vessel={0} -> merged with chain for vessel={1}, new tip={2} claimedVessels={3}",
                            originPid, tipVesselPid, chain.TipRecordingId, chain.ClaimedVessels.Count));

                    current = linkedChain;
                }
            }

            // Remove merged chains (they were absorbed into the originating chain)
            for (int i = 0; i < pidsToMerge.Count; i++)
            {
                chains.Remove(pidsToMerge[i]);
            }

            if (pidsToMerge.Count > 0)
            {
                ParsekLog.VerboseOnChange(Tag,
                    identity: "cross-tree-merge-summary",
                    stateKey: pidsToMerge.Count.ToString(ic),
                    message: string.Format(ic,
                        "MergeCrossTreeLinks: absorbed {0} chain(s)", pidsToMerge.Count));
            }
        }

        /// <summary>
        /// True when the cross-tree walk reached the tip of the chain it just merged and
        /// that tip is the merged chain's own vessel (its key). That is the normal end of a
        /// merge, not a cycle: a genuine cycle reaches a vessel visited EARLIER in the walk.
        /// </summary>
        internal static bool IsMergedChainOwnTipExit(uint lastMergedPid, uint tipVesselPid)
        {
            return lastMergedPid != 0 && tipVesselPid == lastMergedPid;
        }

        /// <summary>
        /// Resolves the chain tip by finding the last link's recording and walking
        /// from it through ChildBranchPointId to find the leaf.
        /// </summary>
        private static void ResolveChainTip(
            GhostChain chain, List<RecordingTree> committedTrees,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (chain.Links.Count == 0)
                return;

            // Start from the last link
            var lastLink = chain.Links[chain.Links.Count - 1];
            string recId = lastLink.recordingId;
            string treeId = lastLink.treeId;

            // Find the recording in its tree
            Recording rec = FindRecording(recId, treeId, committedTrees);
            if (rec == null)
            {
                ParsekLog.Warn(Tag,
                    string.Format(CultureInfo.InvariantCulture,
                        "Chain tip: recording {0} not found in tree {1}", recId, treeId));
                chain.TipRecordingId = recId;
                chain.TipTreeId = treeId;
                return;
            }

            // Walk to the leaf through ChildBranchPointId, following the CLAIMED vessel.
            RecordingTree tree = FindTree(treeId, committedTrees);
            Recording leaf = WalkToLeaf(
                rec, tree, chain.OriginalVesselPid, lastLink.branchPointId, supersedes);

            chain.TipRecordingId = leaf.RecordingId;
            chain.TipTreeId = treeId;
            chain.SpawnUT = leaf.EndUT;
        }

        /// <summary>
        /// Where the ship that <paramref name="rec"/> records ends: the recording of its flight
        /// whose end state a spawn reads, by the walk a chain tip is found with (docks, undocks,
        /// optimizer splits and committed Re-Flies followed). Null for a null recording.
        /// </summary>
        internal static Recording ResolveVesselEnd(Recording rec, RecordingTree tree)
            => rec == null
                ? null
                : WalkToLeaf(rec, tree, rec.VesselPersistentId, null, CurrentSupersedes());

        /// <summary>
        /// Walks from a recording through ChildBranchPointId to find the leaf recording
        /// (one with no ChildBranchPointId) that continues the CLAIMED vessel
        /// (<paramref name="claimedPid"/>, claimed at <paramref name="claimBranchPointId"/>,
        /// null for a background-event claim). At a split with more than one child the
        /// child is chosen by <see cref="SelectWalkChild"/> against the claimed vessel's
        /// part set, resolved once (<see cref="ResolveClaimedPartIds"/>) at the first such
        /// split so a walk with no multi-child split reads no snapshot. Where the vessel ends
        /// in a recording (no child branch point, or one it flew past) the walk goes on to
        /// the last segment of that recording's optimizer chain
        /// (<see cref="EffectiveState.ResolveChainTerminalRecording(Recording, RecordingTree)"/>),
        /// which holds the vessel snapshot and the terminal state, so the leaf is always the
        /// segment a chain-tip spawn reads.
        /// <para>
        /// Supersede-aware: every hop (the child picked at a branch point and the optimizer
        /// chain hop) lands on the recording a committed Re-Fly replaced it with, when one did
        /// (<see cref="FollowSupersede"/>). A Re-Fly splits the slot's recording into HEAD + TIP
        /// on one chain (<see cref="RecordingTreeSplitter"/>) and its fork supersedes TIP and
        /// TIP's subtree, but no branch point names the fork, so without this hop the walk
        /// lands on TIP: a recording that no longer plays, whose end then suppresses the
        /// fork's spawn as an intermediate link.
        /// </para>
        /// </summary>
        private static Recording WalkToLeaf(
            Recording rec, RecordingTree tree, uint claimedPid, string claimBranchPointId,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var ic = CultureInfo.InvariantCulture;

            if (tree == null)
            {
                ParsekLog.Verbose(Tag,
                    string.Format(ic, "WalkToLeaf: tree is null - returning rec={0}", rec.RecordingId));
                return rec;
            }

            var visited = new HashSet<string>();
            var current = rec;
            int steps = 0;
            var claimed = new ClaimedPartsLookup(rec, tree, claimedPid, claimBranchPointId);

            while (!visited.Contains(current.RecordingId))
            {
                visited.Add(current.RecordingId);

                // Breakup-continuous: the recording flew past its split and no child carries
                // its PID, so the vessel ends in this recording; its children are the stages
                // and debris it dropped, not where the vessel went.
                bool vesselEndsInThisRecording = current.ChildBranchPointId == null;
                BranchPoint continuedPast;
                if (!vesselEndsInThisRecording
                    && GhostPlaybackLogic.TryGetContinuedPastChildBranch(current, tree, out continuedPast))
                {
                    ParsekLog.VerboseOnChange(Tag,
                        identity: string.Format(ic, "walk-continued|{0}", rec.RecordingId),
                        stateKey: string.Format(ic, "{0}|{1}", current.RecordingId, continuedPast.Id),
                        message: string.Format(ic,
                            "WalkToLeaf: rec={0} continued past bp={1} type={2} with no same-PID child - " +
                            "the vessel ends in this recording or a later segment of its chain",
                            current.RecordingId, continuedPast.Id, continuedPast.Type));
                    vesselEndsInThisRecording = true;
                }

                // An optimizer split (environment / body boundary) keeps the recording id on
                // the FIRST segment, which stays the branch point's child, and moves the end
                // state (vessel snapshot, terminal state, the child branch point that closes
                // the recording) to the last one. So where the vessel ends in this recording,
                // go on to the last segment of its chain; it may carry the next branch point.
                if (vesselEndsInThisRecording)
                {
                    Recording lastSegment = EffectiveState.ResolveChainTerminalRecording(current, tree);
                    if (lastSegment == null
                        || ReferenceEquals(lastSegment, current)
                        || string.IsNullOrEmpty(lastSegment.RecordingId)
                        || visited.Contains(lastSegment.RecordingId))
                        break;

                    steps++;
                    ParsekLog.VerboseOnChange(Tag,
                        identity: string.Format(ic,
                            "walk-step|{0}|{1}", rec.RecordingId, steps),
                        stateKey: string.Format(ic,
                            "{0}|{1}|{2}", current.RecordingId, lastSegment.RecordingId, RuleOptimizerChainSegment),
                        message: string.Format(ic,
                            "WalkToLeaf: step {0}: rec={1} -> segment={2} chain={3} index={4}->{5} rule={6}",
                            steps, current.RecordingId, lastSegment.RecordingId, current.ChainId,
                            current.ChainIndex, lastSegment.ChainIndex, RuleOptimizerChainSegment));
                    current = FollowSupersede(
                        lastSegment, tree, supersedes, visited, claimed, rec.RecordingId, steps, "segment");
                    continue;
                }

                BranchPoint bp = null;
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    if (tree.BranchPoints[i].Id == current.ChildBranchPointId)
                    {
                        bp = tree.BranchPoints[i];
                        break;
                    }
                }

                if (bp == null || bp.ChildRecordingIds.Count == 0)
                {
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "WalkToLeaf: no branch point or children for rec={0} bp={1} — stopping",
                            current.RecordingId, current.ChildBranchPointId));
                    break;
                }

                string bestChildId;
                string rule;
                if (bp.ChildRecordingIds.Count == 1)
                {
                    bestChildId = bp.ChildRecordingIds[0];
                    rule = RuleOnlyChild;
                }
                else
                {
                    bestChildId = SelectWalkChild(bp, tree, current, claimed.Get(), out rule);
                }

                Recording child;
                if (bestChildId != null && tree.Recordings.TryGetValue(bestChildId, out child))
                {
                    steps++;
                    ParsekLog.VerboseOnChange(Tag,
                        identity: string.Format(ic,
                            "walk-step|{0}|{1}", rec.RecordingId, steps),
                        stateKey: string.Format(ic,
                            "{0}|{1}|{2}|{3}", current.RecordingId, bestChildId, bp.Id, rule),
                        message: string.Format(ic,
                            "WalkToLeaf: step {0}: rec={1} -> child={2} via bp={3} rule={4}",
                            steps, current.RecordingId, bestChildId, bp.Id, rule));
                    current = FollowSupersede(
                        child, tree, supersedes, visited, claimed, rec.RecordingId, steps, "child");
                }
                else
                {
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "WalkToLeaf: child recording '{0}' not found in tree - stopping",
                            bestChildId ?? "(null)"));
                    break;
                }
            }

            ParsekLog.VerboseOnChange(Tag,
                identity: string.Format(ic, "walk|{0}", rec.RecordingId),
                stateKey: string.Format(ic, "{0}|{1}", current.RecordingId, steps),
                message: string.Format(ic,
                    "WalkToLeaf: reached leaf={0} after {1} steps from start={2}",
                    current.RecordingId, steps, rec.RecordingId));
            return current;
        }

        /// <summary>
        /// The recording a committed Re-Fly replaced <paramref name="candidate"/> with, else
        /// the candidate. Follows the pure supersede walk
        /// (<see cref="EffectiveState.EffectiveRecordingId(string, IReadOnlyList{RecordingSupersedeRelation})"/>,
        /// nested Re-Flies included); a recording nothing supersedes, the fork among them, is
        /// returned as is. The effective recording is followed only when:
        /// <list type="bullet">
        /// <item>it is in the walk's own tree: supersede rows are scoped to the Re-Fly
        /// session's tree (rewind design 5.7) and the chain's tip tree is the walk's tree, so
        /// a row naming a recording of another tree, or one no longer in the store (a
        /// one-sided orphan row), keeps the walk on the candidate as before;</item>
        /// <item>it is not yet visited (cycle guard);</item>
        /// <item>it continues the vessel the walk is following
        /// (<see cref="ForkContinuesWalkedVessel"/>): a Re-Fly writes a row from EVERY
        /// recording of the superseded subtree to its one fork, which continues only the
        /// re-flown vessel, so a row on another vessel of that subtree (a stage it dropped,
        /// the merged vessel of a dock it made) names a fork that does not continue it.</item>
        /// </list>
        /// </summary>
        private static Recording FollowSupersede(
            Recording candidate, RecordingTree tree,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, HashSet<string> visited,
            ClaimedPartsLookup claimed, string walkStartId, int step, string hopLabel)
        {
            if (candidate == null || supersedes == null || supersedes.Count == 0
                || string.IsNullOrEmpty(candidate.RecordingId))
                return candidate;

            string effectiveId = EffectiveState.EffectiveRecordingId(candidate.RecordingId, supersedes);
            if (string.IsNullOrEmpty(effectiveId)
                || string.Equals(effectiveId, candidate.RecordingId, System.StringComparison.Ordinal))
                return candidate;

            var ic = CultureInfo.InvariantCulture;
            Recording effective = null;
            bool inTree = tree != null && tree.Recordings != null
                && tree.Recordings.TryGetValue(effectiveId, out effective) && effective != null;
            string why = null;
            string basis = null;
            if (!inTree)
                why = "not in tree " + (tree != null ? tree.Id : "(null)");
            else if (visited.Contains(effectiveId))
                why = "already visited";
            else if (!ForkContinuesWalkedVessel(candidate, effective, claimed != null ? claimed.Get() : null,
                         out basis))
                why = "does not continue the walked vessel (" + basis + ")";

            if (why != null)
            {
                ParsekLog.VerboseOnChange(Tag,
                    identity: string.Format(ic, "walk-supersede|{0}|{1}", walkStartId, step),
                    stateKey: string.Format(ic, "{0}|{1}|skip|{2}", candidate.RecordingId, effectiveId, why),
                    message: string.Format(ic,
                        "WalkToLeaf: step {0}: {1}={2} superseded by {3}, {4} - not followed, " +
                        "the walk stays on {2}",
                        step, hopLabel, candidate.RecordingId, effectiveId, why));
                return candidate;
            }

            ParsekLog.VerboseOnChange(Tag,
                identity: string.Format(ic, "walk-supersede|{0}|{1}", walkStartId, step),
                stateKey: string.Format(ic, "{0}|{1}|{2}|{3}", candidate.RecordingId, effectiveId, RuleSupersede, basis),
                message: string.Format(ic,
                    "WalkToLeaf: step {0}: {1}={2} superseded -> effective={3} rule={4} identity={5}",
                    step, hopLabel, candidate.RecordingId, effectiveId, RuleSupersede, basis));
            return effective;
        }

        // How a supersede hop decided the fork continues the walked vessel, named in its log line.
        internal const string SupersedeBasisClaimedParts = "claimed-parts";
        internal const string SupersedeBasisSamePid = "same-pid";

        /// <summary>
        /// Whether the recording that superseded <paramref name="candidate"/> continues the
        /// vessel the walk is following. By part identity when it can tell: with the claimed
        /// vessel's part set known and part data on the fork, the fork must hold one of the
        /// claimed parts (<c>claimed-parts</c>; a Re-Fly fork restores the vessel from the
        /// Rewind Point quicksave, so its parts keep their persistentIds). Otherwise by vessel
        /// identity: the fork inherits the replaced vessel's pid and launch guid
        /// (<c>RewindInvoker.CopyInheritedIdentityForFork</c>), so it must carry the
        /// candidate's pid with a launch guid not conclusively different (<c>same-pid</c>).
        /// </summary>
        internal static bool ForkContinuesWalkedVessel(
            Recording candidate, Recording fork, HashSet<uint> claimedParts, out string basis)
        {
            basis = SupersedeBasisSamePid;
            if (candidate == null || fork == null)
                return false;

            if (claimedParts != null && claimedParts.Count > 0)
            {
                HashSet<uint> forkParts = CollectRecordingPartIds(fork);
                if (forkParts.Count > 0)
                {
                    basis = SupersedeBasisClaimedParts;
                    return forkParts.Overlaps(claimedParts);
                }
            }

            return candidate.VesselPersistentId != 0
                && candidate.VesselPersistentId == fork.VesselPersistentId
                && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                    candidate.RecordedVesselGuid, fork.RecordedVesselGuid);
        }

        /// <summary>
        /// The claimed vessel's part set (<see cref="ResolveClaimedPartIds"/>), resolved and
        /// logged at most once per walk, on first use: a walk with no multi-child split and
        /// no supersede hop reads no snapshot.
        /// </summary>
        private sealed class ClaimedPartsLookup
        {
            private readonly Recording start;
            private readonly RecordingTree tree;
            private readonly uint claimedPid;
            private readonly string claimBranchPointId;
            private bool resolved;
            private HashSet<uint> parts;

            internal ClaimedPartsLookup(
                Recording start, RecordingTree tree, uint claimedPid, string claimBranchPointId)
            {
                this.start = start;
                this.tree = tree;
                this.claimedPid = claimedPid;
                this.claimBranchPointId = claimBranchPointId;
            }

            internal HashSet<uint> Get()
            {
                if (resolved)
                    return parts;
                resolved = true;
                var ic = CultureInfo.InvariantCulture;
                string source;
                parts = ResolveClaimedPartIds(start, tree, claimedPid, claimBranchPointId, out source);
                string startId = start != null ? start.RecordingId : "(null)";
                ParsekLog.VerboseOnChange(Tag,
                    identity: string.Format(ic, "walk-identity|{0}", startId),
                    stateKey: string.Format(ic, "{0}|{1}|{2}",
                        claimedPid, source, parts != null ? parts.Count : 0),
                    message: string.Format(ic,
                        "WalkToLeaf: claimed vessel PID={0} part identity source={1} parts={2} (start={3})",
                        claimedPid, source, parts != null ? parts.Count : 0, startId));
                return parts;
            }
        }

        // Child-selection rules, named in the WalkToLeaf step line.
        internal const string RuleOnlyChild = "only-child";
        internal const string RuleClaimedParts = "claimed-parts";
        internal const string RuleClaimedPartsSamePid = "claimed-parts-same-pid";
        internal const string RuleClaimedPartsMost = "claimed-parts-most";
        internal const string RuleSamePid = "same-pid";
        internal const string RuleSamePidNoPartData = "same-pid-no-part-data";
        internal const string RuleFirstChild = "first-child";
        internal const string RuleOptimizerChainSegment = "optimizer-chain";
        internal const string RuleSupersede = "supersede";

        // Where the claimed vessel's part set came from, named in the walk-identity line.
        internal const string ClaimedPartsSourceClaimRecording = "claim-recording";
        internal const string ClaimedPartsSourceMergeParent = "merge-parent";
        internal const string ClaimedPartsSourceMergedMinusPartner = "merged-minus-partner";
        internal const string ClaimedPartsSourceNone = "none";

        /// <summary>
        /// The part persistentIds the claimed vessel owned when it was claimed, or null when
        /// no recorded snapshot can say. The walk needs PART identity because the vessel pid
        /// does not follow the claimed vessel: a dock keeps the DOMINANT vessel's pid
        /// (<c>Vessel.GetDominantVessel</c>: higher vessel type, then mass) and an undock
        /// gives the departing half a new pid, while every part keeps its persistentId
        /// through both. Sources, the first that yields parts wins:
        /// <list type="bullet">
        /// <item><c>claim-recording</c>: the walk's start recording carries the claimed pid
        /// (a background-event claim); its own snapshots.</item>
        /// <item><c>merge-parent</c>: a parent of the claiming Dock / Board carries the
        /// claimed pid (the claimed vessel was recorded in this tree); that parent's
        /// snapshots, whose end state is the vessel as it docked.</item>
        /// <item><c>merged-minus-partner</c>: the claimed vessel was foreign to this tree,
        /// so its parts are the merged child's parts minus every parent's parts. Needs a
        /// parent snapshot: without one the difference would be the whole merged vessel.</item>
        /// </list>
        /// </summary>
        internal static HashSet<uint> ResolveClaimedPartIds(
            Recording start, RecordingTree tree, uint claimedPid, string claimBranchPointId,
            out string source)
        {
            source = ClaimedPartsSourceNone;
            if (claimedPid == 0 || tree == null || tree.Recordings == null)
                return null;

            if (start != null && start.VesselPersistentId == claimedPid)
            {
                HashSet<uint> own = CollectRecordingPartIds(start);
                if (own.Count > 0)
                {
                    source = ClaimedPartsSourceClaimRecording;
                    return own;
                }
            }

            BranchPoint claimBp = FindBranchPoint(tree, claimBranchPointId);
            if (claimBp == null
                || (claimBp.Type != BranchPointType.Dock && claimBp.Type != BranchPointType.Board)
                || claimBp.ChildRecordingIds == null || claimBp.ChildRecordingIds.Count == 0)
                return null;

            var partnerParts = new HashSet<uint>();
            if (claimBp.ParentRecordingIds != null)
            {
                for (int p = 0; p < claimBp.ParentRecordingIds.Count; p++)
                {
                    Recording parent;
                    if (!tree.Recordings.TryGetValue(claimBp.ParentRecordingIds[p], out parent)
                        || parent == null)
                        continue;
                    HashSet<uint> parentParts = CollectRecordingPartIds(parent);
                    if (parent.VesselPersistentId == claimedPid && parentParts.Count > 0)
                    {
                        source = ClaimedPartsSourceMergeParent;
                        return parentParts;
                    }
                    partnerParts.UnionWith(parentParts);
                }
            }

            if (partnerParts.Count == 0)
                return null;

            Recording merged;
            if (!tree.Recordings.TryGetValue(claimBp.ChildRecordingIds[0], out merged) || merged == null)
                return null;

            HashSet<uint> claimed = CollectRecordingPartIds(merged);
            claimed.ExceptWith(partnerParts);
            if (claimed.Count == 0)
                return null;

            source = ClaimedPartsSourceMergedMinusPartner;
            return claimed;
        }

        /// <summary>
        /// Picks the child of a multi-child split that continues the claimed vessel. With a
        /// claimed part set: the only child holding any claimed part (<c>claimed-parts</c>);
        /// when several hold some, the one keeping the current recording's pid if it is among
        /// them (<c>claimed-parts-same-pid</c>: KSP keeps the pid on the side with the root
        /// part, so a vessel shedding a piece of itself continues there), else the one holding
        /// the most (<c>claimed-parts-most</c>, first in child order on a tie). A child keeping
        /// the current pid that has no part snapshot cannot be ruled out, so it is kept
        /// (<c>same-pid-no-part-data</c>) rather than walking past it on another child's parts.
        /// With no part set, or no child holding a claimed part: the child keeping the current
        /// recording's pid (<c>same-pid</c>), else the first child (<c>first-child</c>).
        /// </summary>
        internal static string SelectWalkChild(
            BranchPoint bp, RecordingTree tree, Recording current,
            HashSet<uint> claimedParts, out string rule)
        {
            rule = RuleFirstChild;
            if (bp == null || bp.ChildRecordingIds == null || bp.ChildRecordingIds.Count == 0)
                return null;

            var recordings = tree != null ? tree.Recordings : null;
            uint currentPid = current != null ? current.VesselPersistentId : 0u;
            string samePidChildId = null;
            if (currentPid != 0 && recordings != null)
            {
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    Recording candidate;
                    if (recordings.TryGetValue(bp.ChildRecordingIds[c], out candidate)
                        && candidate != null
                        && candidate.VesselPersistentId == currentPid)
                    {
                        samePidChildId = bp.ChildRecordingIds[c];
                        break;
                    }
                }
            }

            if (claimedParts != null && claimedParts.Count > 0 && recordings != null)
            {
                string mostId = null;
                int mostOverlap = 0;
                int holders = 0;
                bool samePidHolds = false;
                bool samePidHasNoParts = false;
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    string childId = bp.ChildRecordingIds[c];
                    Recording candidate;
                    if (!recordings.TryGetValue(childId, out candidate) || candidate == null)
                        continue;
                    HashSet<uint> candidateParts = CollectRecordingPartIds(candidate);
                    if (childId == samePidChildId && candidateParts.Count == 0)
                        samePidHasNoParts = true;
                    int overlap = 0;
                    foreach (uint partPid in candidateParts)
                    {
                        if (claimedParts.Contains(partPid))
                            overlap++;
                    }
                    if (overlap == 0)
                        continue;
                    holders++;
                    if (childId == samePidChildId)
                        samePidHolds = true;
                    if (overlap > mostOverlap)
                    {
                        mostOverlap = overlap;
                        mostId = childId;
                    }
                }

                if (samePidHasNoParts)
                {
                    rule = RuleSamePidNoPartData;
                    return samePidChildId;
                }
                if (holders == 1)
                {
                    rule = RuleClaimedParts;
                    return mostId;
                }
                if (holders > 1)
                {
                    if (samePidHolds)
                    {
                        rule = RuleClaimedPartsSamePid;
                        return samePidChildId;
                    }
                    rule = RuleClaimedPartsMost;
                    return mostId;
                }
            }

            if (samePidChildId != null)
            {
                rule = RuleSamePid;
                return samePidChildId;
            }
            return bp.ChildRecordingIds[0];
        }

        // Union of the part persistentIds in a recording's ghost (start-state) and vessel
        // (end-state) snapshots; empty when it has neither.
        private static HashSet<uint> CollectRecordingPartIds(Recording rec)
        {
            var parts = new HashSet<uint>();
            if (rec == null)
                return parts;
            parts.UnionWith(VesselSnapshotOps.CollectPartPersistentIds(rec.GhostVisualSnapshot));
            parts.UnionWith(VesselSnapshotOps.CollectPartPersistentIds(rec.VesselSnapshot));
            return parts;
        }

        private static BranchPoint FindBranchPoint(RecordingTree tree, string branchPointId)
        {
            if (tree == null || tree.BranchPoints == null || string.IsNullOrEmpty(branchPointId))
                return null;
            for (int i = 0; i < tree.BranchPoints.Count; i++)
            {
                if (tree.BranchPoints[i] != null && tree.BranchPoints[i].Id == branchPointId)
                    return tree.BranchPoints[i];
            }
            return null;
        }

        /// <summary>
        /// Sets IsTerminated on a chain if the tip recording has a non-spawnable terminal state.
        /// </summary>
        /// <summary>
        /// Terminal states that end a chain: the physical object is gone, so the chain has
        /// no live successor to walk to. Disassembled ends it exactly as Destroyed and
        /// Recovered do. Never a spawnable terminal
        /// (<see cref="GhostPlaybackLogic.IsSpawnableTerminal"/>): the spawn decision relies
        /// on that to refuse a terminated chain's tip by its own terminal.
        /// </summary>
        internal static bool IsChainTerminatingTerminal(TerminalState ts)
        {
            return ts == TerminalState.Destroyed
                || ts == TerminalState.Recovered
                || ts == TerminalState.Disassembled;
        }

        private static void ResolveTermination(
            GhostChain chain, List<RecordingTree> committedTrees)
        {
            var ic = CultureInfo.InvariantCulture;

            if (chain.TipRecordingId == null)
            {
                ParsekLog.Verbose(Tag,
                    string.Format(ic, "ResolveTermination: vessel={0} has null tip — skipping",
                        chain.OriginalVesselPid));
                return;
            }

            Recording tipRec = FindRecording(
                chain.TipRecordingId, chain.TipTreeId, committedTrees);

            if (tipRec == null)
            {
                ParsekLog.Verbose(Tag,
                    string.Format(ic, "ResolveTermination: tip recording '{0}' not found — skipping",
                        chain.TipRecordingId));
                return;
            }

            if (tipRec.TerminalStateValue.HasValue)
            {
                var ts = tipRec.TerminalStateValue.Value;
                if (IsChainTerminatingTerminal(ts))
                {
                    chain.IsTerminated = true;
                    ParsekLog.VerboseOnChange(Tag,
                        identity: string.Format(ic, "terminate|{0}", chain.OriginalVesselPid),
                        stateKey: string.Format(ic, "{0}|{1}", chain.TipRecordingId, ts),
                        message: string.Format(ic,
                            "ResolveTermination: vessel={0} tip={1} terminalState={2} — marked terminated",
                            chain.OriginalVesselPid, chain.TipRecordingId, ts));
                }
            }
        }

        /// <summary>
        /// Finds a recording by ID, searching within the specified tree first,
        /// then falling back to all trees.
        /// </summary>
        private static Recording FindRecording(
            string recordingId, string treeId, List<RecordingTree> committedTrees)
        {
            // Try specified tree first
            if (treeId != null)
            {
                RecordingTree tree = FindTree(treeId, committedTrees);
                if (tree != null)
                {
                    Recording rec;
                    if (tree.Recordings.TryGetValue(recordingId, out rec))
                        return rec;
                }
            }

            // Fallback: search all trees
            for (int t = 0; t < committedTrees.Count; t++)
            {
                Recording rec;
                if (committedTrees[t].Recordings.TryGetValue(recordingId, out rec))
                    return rec;
            }

            return null;
        }

        /// <summary>
        /// Finds a tree by ID.
        /// </summary>
        private static RecordingTree FindTree(
            string treeId, List<RecordingTree> committedTrees)
        {
            for (int t = 0; t < committedTrees.Count; t++)
            {
                if (committedTrees[t].Id == treeId)
                    return committedTrees[t];
            }
            return null;
        }

        /// <summary>
        /// Looks up a recording's VesselPersistentId by recording ID and tree ID.
        /// </summary>
        private static uint FindRecordingVesselPid(
            string recordingId, string treeId, List<RecordingTree> committedTrees)
        {
            Recording rec = FindRecording(recordingId, treeId, committedTrees);
            return rec != null ? rec.VesselPersistentId : 0;
        }

        #endregion

        private static int CompareChainLinks(ChainLink a, ChainLink b)
        {
            int cmp = a.ut.CompareTo(b.ut);
            if (cmp != 0)
                return cmp;

            cmp = string.CompareOrdinal(a.treeId ?? "", b.treeId ?? "");
            if (cmp != 0)
                return cmp;

            cmp = string.CompareOrdinal(a.recordingId ?? "", b.recordingId ?? "");
            if (cmp != 0)
                return cmp;

            cmp = string.CompareOrdinal(a.branchPointId ?? "", b.branchPointId ?? "");
            if (cmp != 0)
                return cmp;

            return string.CompareOrdinal(a.interactionType ?? "", b.interactionType ?? "");
        }

        /// <summary>
        /// Returns true if every leaf recording in the tree has a terminal state of
        /// Destroyed, Recovered or Disassembled. Such trees can never produce a
        /// ghost (#174).
        /// </summary>
        internal static bool IsTreeFullyTerminated(RecordingTree tree)
        {
            if (tree.Recordings.Count == 0)
                return true;

            foreach (var kvp in tree.Recordings)
            {
                var rec = kvp.Value;
                // Only check leaves: no child branch point, or one the recording flew past
                // with no same-PID continuation (its own terminal is the vessel's ending).
                if (rec.ChildBranchPointId != null
                    && !GhostPlaybackLogic.RecordingContinuesPastChildBranch(rec, tree))
                    continue;
                // An optimizer chain segment followed by a later one is not a leaf: the
                // split moved its terminal state to the last segment.
                if (RecordingTree.HasNextChainSegment(rec, tree.Recordings))
                    continue;

                if (!rec.TerminalStateValue.HasValue)
                    return false;

                var ts = rec.TerminalStateValue.Value;
                if (ts != TerminalState.Destroyed && ts != TerminalState.Recovered
                    && ts != TerminalState.Disassembled)
                    return false;
            }

            return true;
        }
    }
}
