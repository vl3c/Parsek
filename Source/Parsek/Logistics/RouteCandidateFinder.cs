using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// A derived (not stored) Supply Run candidate: a committed, fully-sealed
    /// recording tree whose source path carries exactly one eligible
    /// dock-deliver-undock <see cref="RouteConnectionWindow"/>. Candidates are
    /// recomputed on demand from <see cref="RecordingStore.CommittedTrees"/>;
    /// promoting one (player "Create Route") writes a stored <see cref="Route"/>.
    /// </summary>
    internal sealed class RouteCandidate
    {
        internal RecordingTree Tree;

        /// <summary>The eligible analysis: of the whole flight, or of
        /// <see cref="OfferedTrim"/>'s part when that is set.</summary>
        internal RouteAnalysisResult Analysis;

        /// <summary>Set when the whole flight cannot be a route but this part of it can: the
        /// legs the Create Route window opens with ticked. Null for a whole flight.</summary>
        internal RouteTrimChoice OfferedTrim;
    }

    /// <summary>
    /// A committed recording tree that is NOT (yet) a Supply Run candidate, with
    /// the reason surfaced for the M3 near-miss subsection. Two disjoint reason
    /// families:
    /// <list type="bullet">
    ///   <item><b>Not fully sealed</b> (<see cref="NotSealed"/> true): at least one
    ///   member still reads re-flyable through its slot's effective tip
    ///   (<see cref="EffectiveState.ResolveMemberSealState"/> !=
    ///   <see cref="MergeState.Immutable"/>); <see cref="ReflyableCount"/> counts the
    ///   distinct open flights behind them (<see cref="RouteCandidateFinder.CountReflyableFlights"/>).
    ///   <see cref="Status"/> is unused in this case.</item>
    ///   <item><b>Sealed but ineligible</b> (<see cref="NotSealed"/> false):
    ///   <see cref="Status"/> carries the <see cref="RouteAnalysisEngine"/> reject
    ///   status.</item>
    /// </list>
    /// Eligible trees (whether already promoted or still an open candidate) are NOT
    /// near-misses and are excluded by <see cref="RouteCandidateFinder.DeriveCandidatesAndNearMisses(out List{RouteCandidate}, out List{RouteNearMiss})"/>.
    /// </summary>
    internal sealed class RouteNearMiss
    {
        internal RecordingTree Tree;
        internal RouteAnalysisStatus Status;
        internal bool NotSealed;
        internal int ReflyableCount;
        /// <summary>
        /// Optional reject quantifier copied from
        /// <see cref="RouteAnalysisResult.RejectDetail"/> (M2, plan finding
        /// 12) - e.g. the unaccounted <c>UntrackedCargoGain</c> amount. Null
        /// for statuses without one and for the not-sealed family.
        /// </summary>
        internal string RejectDetail;
    }

    /// <summary>
    /// Derives Supply Run candidates from committed recording trees. A tree
    /// becomes a candidate only when it is <b>fully sealed</b> (every recording
    /// reads <see cref="MergeState.Immutable"/> through its slot's effective tip:
    /// committed and slot-closed, so the route proof can no longer drift) AND <see cref="RouteAnalysisEngine"/>
    /// finds it eligible AND its source recording is not already backing a
    /// promoted route.
    /// </summary>
    /// <remarks>
    /// The candidate's sealed / eligible / dedup gates are PROOF gates, unchanged
    /// by the Missions-foundation rebase (design §0). The route's render geometry
    /// (the looped <c>[launch .. undock]</c> Mission segment) is derived separately
    /// by <see cref="RouteBackingMission"/> at creation time from the eligible
    /// window's <c>UndockUT</c>; this finder does not scan trajectory geometry.
    ///
    /// The "fully sealed" gate is deliberate and load-bearing: an open
    /// <see cref="MergeState.CommittedProvisional"/> (re-flyable Unfinished
    /// Flight) or <see cref="MergeState.NotCommitted"/> recording can still be
    /// rewritten, which would flip a route built from it to
    /// <see cref="RouteStatus.SourceChanged"/>. Only sealed trees yield stable
    /// route proof, so candidates never surface from a tree that can still
    /// change underneath the player.
    /// </remarks>
    internal static class RouteCandidateFinder
    {
        private const string Tag = "Route";

        /// <summary>
        /// True when every recording in the tree reads
        /// <see cref="MergeState.Immutable"/> (committed and slot-closed) through
        /// <see cref="EffectiveState.ResolveMemberSealState"/>: a member counts by the
        /// state of its slot's effective chain+supersede tip, because a seal closes
        /// only that tip and leaves a split chain head or a superseded recording at
        /// CommittedProvisional for good (todo SEAL-LEAVES-SPLIT-CHAIN-HEAD-PROVISIONAL).
        /// A tree with no recordings, or any member that reads NotCommitted /
        /// CommittedProvisional, is not fully sealed. Reads the loaded scenario's
        /// supersede rows.
        /// </summary>
        internal static bool IsTreeFullySealed(RecordingTree tree)
        {
            return IsTreeFullySealed(tree, EffectiveState.CurrentSupersedesOrEmpty());
        }

        /// <summary>
        /// <see cref="IsTreeFullySealed(RecordingTree)"/> over explicit supersede rows.
        /// Logs one rate-limited summary when the tree reads sealed only because some
        /// members were read through their tip.
        /// </summary>
        internal static bool IsTreeFullySealed(
            RecordingTree tree, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (tree?.Recordings == null || tree.Recordings.Count == 0)
                return false;

            int readThroughTip = 0;
            foreach (KeyValuePair<string, Recording> kvp in tree.Recordings)
            {
                Recording rec = kvp.Value;
                if (rec == null)
                    continue; // a null slot can't prove un-sealed; the live recordings decide
                if (EffectiveState.ResolveMemberSealState(rec, kvp.Key, tree, supersedes)
                    != MergeState.Immutable)
                    return false;
                if (rec.MergeState != MergeState.Immutable)
                    readThroughTip++;
            }

            // Guarded so a 1 Hz Logistics poll builds no message while verbose is off.
            if (readThroughTip > 0 && ParsekLog.IsVerboseEnabled)
            {
                ParsekLog.VerboseRateLimited(Tag, "tree-sealed-through-tip-" + (tree.Id ?? "<no-id>"),
                    $"IsTreeFullySealed: tree={tree.Id ?? "<no-id>"} reads sealed with " +
                    $"{readThroughTip.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +
                    "member(s) not Immutable themselves, read through their slot's closed effective tip " +
                    "(a split chain head or a superseded recording)");
            }
            return true;
        }

        /// <summary>
        /// Production entry point of the Logistics window, which draws both lists and
        /// re-derives them about once a second: one sweep over the live stores, so each
        /// sealed tree is analysed once. Skips the trees the player dismissed as route
        /// candidates (<see cref="RouteStore.DismissedCandidateTreeIds"/>) from both lists.
        /// </summary>
        internal static void DeriveCandidatesAndNearMisses(
            out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses,
            Func<RecordingTree, RouteAnalysisResult, RouteCandidate> trimOffer = null)
        {
            DeriveCandidatesAndNearMisses(
                RecordingStore.CommittedTrees, RouteStore.CommittedRoutes,
                RouteStore.DismissedCandidateTreeIds, out candidates, out nearMisses, trimOffer);
        }

        /// <summary>
        /// Pure form over the supplied trees and routes. The candidates are those of
        /// <see cref="DeriveCandidates"/>. The near misses are the same walk's other half:
        /// a not-fully-sealed tree yields a <see cref="RouteNearMiss"/> with
        /// <see cref="RouteNearMiss.NotSealed"/> set and a re-flyable count; a
        /// sealed-but-ineligible tree yields one carrying its
        /// <see cref="RouteAnalysisStatus"/>; an eligible tree (already promoted to a route or
        /// still an open candidate) is neither. Gate-safe: reads the members' MergeState
        /// through <see cref="EffectiveState.ResolveMemberSealState"/> (which owns its own
        /// store lookup) and the <see cref="RouteAnalysisEngine"/>, never a raw ledger /
        /// committed read here.
        /// <para><paramref name="trimOffer"/> is asked about each sealed flight that is refused
        /// whole and backs no route: a candidate it returns (a part of the flight that can be a
        /// route) replaces the near miss. Null, as the "This flight qualifies" prompt leaves it,
        /// offers whole flights only.</para>
        /// </summary>
        internal static void DeriveCandidatesAndNearMisses(
            IReadOnlyList<RecordingTree> committedTrees,
            IReadOnlyList<Route> existingRoutes,
            ICollection<string> dismissedTreeIds,
            out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses,
            Func<RecordingTree, RouteAnalysisResult, RouteCandidate> trimOffer = null)
        {
            candidates = new List<RouteCandidate>();
            nearMisses = new List<RouteNearMiss>();
            Sweep(committedTrees, existingRoutes, dismissedTreeIds, candidates, nearMisses, trimOffer);
        }

        /// <summary>
        /// Pure derivation over the supplied trees and existing routes. Exposed
        /// for direct xUnit testing without touching the static stores.
        /// <paramref name="dismissedTreeIds"/> (M6 candidate intent helper) is
        /// an optional id-membership set of player-dismissed trees to skip;
        /// null means nothing is dismissed.
        /// </summary>
        internal static List<RouteCandidate> DeriveCandidates(
            IReadOnlyList<RecordingTree> committedTrees,
            IReadOnlyList<Route> existingRoutes,
            ICollection<string> dismissedTreeIds = null)
        {
            var result = new List<RouteCandidate>();
            Sweep(committedTrees, existingRoutes, dismissedTreeIds, result, null);
            return result;
        }

        // The one walk behind both lists: fills whichever of the two lists is given
        // and logs one summary per list. The engine runs in Quiet mode (the window polls
        // this about once a second), so the per-reason breakdown in the summary is the only
        // diagnostic of a refused tree here; the detailed reason is logged on the one-shot
        // Create Route path (Diagnostic mode).
        private static void Sweep(
            IReadOnlyList<RecordingTree> committedTrees,
            IReadOnlyList<Route> existingRoutes,
            ICollection<string> dismissedTreeIds,
            List<RouteCandidate> candidates,
            List<RouteNearMiss> nearMisses,
            Func<RecordingTree, RouteAnalysisResult, RouteCandidate> trimOffer = null)
        {
            if (committedTrees == null || committedTrees.Count == 0)
            {
                if (candidates != null)
                    ParsekLog.VerboseRateLimited(Tag, "DeriveCandidates|none", "DeriveCandidates: no committed trees");
                if (nearMisses != null)
                    ParsekLog.VerboseRateLimited(Tag, "DeriveNearMisses|none", "DeriveNearMisses: no committed trees");
                return;
            }

            HashSet<string> promotedRecIds = BuildPromotedRecordingIdSet(existingRoutes);
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                EffectiveState.CurrentSupersedesOrEmpty();

            int empty = 0;
            int notSealed = 0;
            int ineligible = 0;
            int alreadyPromoted = 0;
            int dismissed = 0;
            int trimmedOnly = 0;
            // M4a (plan D1): MultipleConnectionWindows is re-purposed to the
            // genuinely-UNORDERABLE case (duplicate / NaN DockUT), not "multi-stop
            // not yet supported" - multi-stop windows are now accepted + ordered.
            int missingProof = 0, unorderableWindows = 0, missingEndpoint = 0,
                mixedPickup = 0, noManifest = 0, undockedStart = 0, untrackedGain = 0,
                flowNotClosed = 0, startTrimUnsupported = 0,
                unsupportedKind = 0;
            for (int i = 0; i < committedTrees.Count; i++)
            {
                RecordingTree tree = committedTrees[i];
                if (tree == null)
                    continue;

                // M6 candidate intent helper: a player-dismissed tree disappears
                // from the whole Candidates section (candidates AND near-misses).
                // Id-membership only; the set lives in RouteStore and persists
                // alongside the routes.
                if (dismissedTreeIds != null && !string.IsNullOrEmpty(tree.Id)
                    && dismissedTreeIds.Contains(tree.Id))
                {
                    dismissed++;
                    continue;
                }

                // An empty tree is not a meaningful near-miss: "not fully sealed (0
                // recordings still re-flyable)" contradicts itself.
                if (tree.Recordings == null || tree.Recordings.Count == 0)
                {
                    empty++;
                    continue;
                }

                if (!IsTreeFullySealed(tree, supersedes))
                {
                    notSealed++;
                    nearMisses?.Add(new RouteNearMiss
                    {
                        Tree = tree,
                        NotSealed = true,
                        ReflyableCount = CountReflyableFlights(tree, supersedes)
                    });
                    continue;
                }

                RouteAnalysisResult analysis =
                    RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
                if (analysis == null || !analysis.IsEligible)
                {
                    if (trimOffer != null && analysis != null)
                    {
                        // One flight backs one route, whatever part of it that route repeats.
                        if (TreeBacksRoute(tree.Id, existingRoutes))
                        {
                            alreadyPromoted++;
                            continue;
                        }
                        RouteCandidate offered = trimOffer(tree, analysis);
                        if (offered != null)
                        {
                            trimmedOnly++;
                            candidates?.Add(offered);
                            continue;
                        }
                    }
                    ineligible++;
                    RouteAnalysisStatus status =
                        analysis?.Status ?? RouteAnalysisStatus.MissingRouteProof;
                    switch (status)
                    {
                        case RouteAnalysisStatus.MissingRouteProof: missingProof++; break;
                        case RouteAnalysisStatus.MultipleConnectionWindows: unorderableWindows++; break;
                        case RouteAnalysisStatus.MissingEndpointProof: missingEndpoint++; break;
                        case RouteAnalysisStatus.MixedPickupDelivery: mixedPickup++; break;
                        case RouteAnalysisStatus.NoDeliveryManifest: noManifest++; break;
                        case RouteAnalysisStatus.UndockedStartOrigin: undockedStart++; break;
                        case RouteAnalysisStatus.UntrackedCargoGain: untrackedGain++; break;
                        case RouteAnalysisStatus.FlowDoesNotClose: flowNotClosed++; break;
                        case RouteAnalysisStatus.MidRecordingStartTrimUnsupported: startTrimUnsupported++; break;
                        case RouteAnalysisStatus.UnsupportedConnectionKind: unsupportedKind++; break;
                    }
                    nearMisses?.Add(new RouteNearMiss
                    {
                        Tree = tree,
                        Status = status,
                        NotSealed = false,
                        // M2 (plan finding 12): carry the reject quantifier so
                        // the near-miss row can name the unaccounted amount.
                        RejectDetail = analysis?.RejectDetail
                    });
                    continue;
                }

                // Eligible from here on: never a near-miss, and a candidate unless a
                // route already runs it.
                string sourceId = analysis.SourceRecording?.RecordingId;
                if (!string.IsNullOrEmpty(sourceId) && promotedRecIds.Contains(sourceId))
                {
                    alreadyPromoted++;
                    continue;
                }

                candidates?.Add(new RouteCandidate { Tree = tree, Analysis = analysis });
            }

            string reasons =
                $"[missingProof={missingProof} unorderableWindows={unorderableWindows} " +
                $"missingEndpoint={missingEndpoint} mixedPickup={mixedPickup} " +
                $"noManifest={noManifest} undockedStart={undockedStart} " +
                $"untrackedGain={untrackedGain} flowNotClosed={flowNotClosed} " +
                $"startTrimUnsupported={startTrimUnsupported} " +
                $"unsupportedKind={unsupportedKind}]";
            // Rate limited on the summary text itself, so a changed count prints at once.
            if (candidates != null)
            {
                string summary =
                    $"DeriveCandidates: trees={committedTrees.Count} candidates={candidates.Count} " +
                    $"notSealed={notSealed + empty} ineligible={ineligible} alreadyPromoted={alreadyPromoted} " +
                    $"dismissed={dismissed} trimmedOnly={trimmedOnly} {reasons}";
                ParsekLog.VerboseRateLimited(Tag, "DeriveCandidates|" + summary, summary);
            }
            if (nearMisses != null)
            {
                string summary =
                    $"DeriveNearMisses: trees={committedTrees.Count} nearMisses={nearMisses.Count} " +
                    $"notSealed={notSealed} ineligible={ineligible} dismissed={dismissed} {reasons}";
                ParsekLog.VerboseRateLimited(Tag, "DeriveNearMisses|" + summary, summary);
            }
        }

        // Number of distinct open flights in the tree: the recordings whose state decides
        // an open member through EffectiveState.ResolveMemberSealState (the read
        // IsTreeFullySealed uses), counted once each. Every member of one slot (a split
        // chain head and its tip, a superseded recording and its open fork) resolves to
        // the same open tip, so the near-miss hover's "N flights can still be re-flown"
        // names the flights the player can re-fly, not the recordings behind them. A
        // NotCommitted member counts as its own flight. Null slots are skipped, as in
        // IsTreeFullySealed.
        internal static int CountReflyableFlights(
            RecordingTree tree, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (tree?.Recordings == null)
                return 0;
            HashSet<string> openFlights = null;
            int unnamed = 0;
            foreach (KeyValuePair<string, Recording> kvp in tree.Recordings)
            {
                Recording rec = kvp.Value;
                if (rec == null)
                    continue;
                if (EffectiveState.ResolveMemberSealState(
                        rec, kvp.Key, tree, supersedes, out string decidingId)
                    == MergeState.Immutable)
                    continue;
                if (string.IsNullOrEmpty(decidingId))
                {
                    unnamed++;
                    continue;
                }
                if (openFlights == null)
                    openFlights = new HashSet<string>(StringComparer.Ordinal);
                openFlights.Add(decidingId);
            }
            return (openFlights?.Count ?? 0) + unnamed;
        }

        /// <summary>True when a stored route repeats the flight <paramref name="treeId"/> or a
        /// part of it. Pure.</summary>
        internal static bool TreeBacksRoute(string treeId, IReadOnlyList<Route> existingRoutes)
        {
            if (string.IsNullOrEmpty(treeId) || existingRoutes == null)
                return false;
            for (int i = 0; i < existingRoutes.Count; i++)
            {
                Route route = existingRoutes[i];
                if (route == null)
                    continue;
                if (string.Equals(route.BackingMissionTreeId, treeId, StringComparison.Ordinal))
                    return true;
                for (int s = 0; route.SourceRefs != null && s < route.SourceRefs.Count; s++)
                    if (string.Equals(route.SourceRefs[s]?.TreeId, treeId, StringComparison.Ordinal))
                        return true;
            }
            return false;
        }

        // Set of recording ids already referenced by a stored route's SourceRefs,
        // so an eligible tree that has already been promoted does not also show as
        // a candidate (no duplicate "Create Route" affordance for a live route).
        private static HashSet<string> BuildPromotedRecordingIdSet(IReadOnlyList<Route> existingRoutes)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (existingRoutes == null)
                return ids;

            for (int i = 0; i < existingRoutes.Count; i++)
            {
                Route route = existingRoutes[i];
                if (route?.SourceRefs == null)
                    continue;
                for (int s = 0; s < route.SourceRefs.Count; s++)
                {
                    string id = route.SourceRefs[s]?.RecordingId;
                    if (!string.IsNullOrEmpty(id))
                        ids.Add(id);
                }
            }
            return ids;
        }
    }
}
